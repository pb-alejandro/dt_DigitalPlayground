#region Namespaces
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using Demo3D.Common;
using Demo3D.Gui;
using Demo3D.Native;
using Demo3D.Utilities;
using Demo3D.Visuals;
using Microsoft.DirectX;
#endregion

namespace Demo3D.Components {
    /// <summary>
    /// Drives the E3D ASRS Crane model (used only for its 3D model) in one aisle and stores
    /// boxes from the infeed conveyor in the rack.
    ///
    ///   seen from above (x to the right here, z up):
    ///
    ///        z
    ///        ▲          StorageRack (x 0.5 .. 1.1)
    ///   4.2  │   aisle  ┌──────┐  bay 4  z = 3.9
    ///        │   x = 0  │      │  ...
    ///   1.2  │          └──────┘  bay 0  z = 1.5
    ///     0  │ Infeed ▶ [P&D]  crane home (pickup point)
    ///        └─────────────────────────▶ x
    ///
    /// Cycle: wait for a box at the infeed end, put the forks under it (-X), lift it,
    /// pull it in, drive to the bay while lifting to the level, reach into the rack (+X),
    /// set the box down, pull the forks back and return to the pickup point.
    /// Fill order: bottom level first, nearest bay first.
    /// </summary>
    [Auto] public class CraneController {
        [Auto] IBuilder app;
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Crane"), Category("Crane"), Description("Name of the crane visual to drive")]
        [Auto] SimplePropertyValue<string> CraneName;

        [DefaultValue("StorageRack"), Category("Crane"), Description("Name of the rack visual; stored boxes become its children")]
        [Auto] SimplePropertyValue<string> RackName;

        [DefaultValue("Infeed"), Category("Crane"), Description("Conveyor the crane picks from; its ReleaseEnabled is switched off at run start so boxes wait at its end")]
        [Auto] SimplePropertyValue<string> ConveyorName;

        [DefaultValue(1.5), Category("Crane"), Description("Travel speed along the aisle (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(0.8), Category("Crane"), Description("Travel acceleration and deceleration (m/s²)")]
        [Auto] SimplePropertyValue<double> TravelAcceleration;

        [DefaultValue(0.6), Category("Crane"), Description("Lift speed (m/s)")]
        [Auto] SimplePropertyValue<double> LiftSpeed;

        [DefaultValue(0.5), Category("Crane"), Description("Fork speed (m/s)")]
        [Auto] SimplePropertyValue<double> ForkSpeed;

        [DefaultValue(0), Category("Crane"), Description("Boxes stored in the rack since reset")]
        [Auto] SimplePropertyValue<int> LoadsStored;

        [DefaultValue(""), Category("Crane"), Description("What the crane is doing")]
        [Auto] SimplePropertyValue<string> Status;

        // ---- Layout (world metres). Change these if the conveyor or rack moves. ----
        static readonly Vector3 CraneHome = new Vector3(0f, 0.045f, 0f);   // pickup point, aisle centre
        const float CraneYaw = 90f;
        const float LiftHomeLocalY = 0.745f;   // lift height above the crane origin at home
        const float ForkTopOffset = 0.051f;    // fork top above the lift origin

        const float ConveyorTopY = 0.83f;
        static readonly Vector3 PickupZoneMin = new Vector3(-1.30f, 0.85f, -0.35f);
        static readonly Vector3 PickupZoneMax = new Vector3(-0.55f, 1.60f,  0.35f);

        const float CellX = 0.8f;              // centre of the rack depth
        const float FirstBayZ = 1.5f;
        const float BayPitch = 0.6f;
        const int Bays = 5;
        static readonly float[] ShelfTopY = { 0.83f, 1.43f, 2.03f };

        const float BoxHalfHeight = 0.2f;      // Cardboard Box is 0.4 m, origin at its centre
        const float Clearance = 0.03f;         // fork top below a box before lifting it
        const float LiftUp = 0.10f;            // how far a box is lifted off a surface (clears the conveyor's stop blade)

        Visual Crane()  { return document.FindVisual(CraneName.Value); }
        Visual Rack()   { return document.FindVisual(RackName.Value); }
        Visual Lift(Visual crane)  { return crane == null ? null : crane.FindChild("Lift"); }
        Visual Forks(Visual crane) { return crane == null ? null : crane.FindChild("Extend"); }

        [Auto] void OnReset(Visual sender) {
            LoadsStored.Value = 0;
            Status.Value = "Reset";
            var crane = Crane();
            if (crane == null) return;
            var lift = Lift(crane);
            var forks = Forks(crane);
            crane.CancelAnimators();
            if (lift != null) lift.CancelAnimators();
            if (forks != null) forks.CancelAnimators();
            crane.WorldLocation = CraneHome;
            crane.WorldRotationDegrees = new Vector3(0f, CraneYaw, 0f);
            if (lift != null) lift.WorldLocation = CraneHome + new Vector3(0f, LiftHomeLocalY, 0f);
            if (forks != null && lift != null) forks.WorldLocation = lift.WorldLocation;
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var crane = Crane();
            var rack = Rack();
            var lift = Lift(crane);
            var forks = Forks(crane);
            if (crane == null || lift == null || forks == null) { Status.Value = "Crane '" + CraneName.Value + "' (with Lift/Extend) not found"; yield break; }
            if (rack == null) { Status.Value = "Rack '" + RackName.Value + "' not found"; yield break; }

            // The conveyor sets ReleaseEnabled to true when the run starts, so wait a moment,
            // then switch it off: boxes then wait at the conveyor end for the crane.
            var conveyor = document.FindVisual(ConveyorName.Value);
            if (conveyor == null) { Status.Value = "Conveyor '" + ConveyorName.Value + "' not found"; yield break; }
            yield return Wait.ForSeconds(0.1);
            conveyor.SetProperty("ReleaseEnabled", false);

            int capacity = Bays * ShelfTopY.Length;
            int cell = 0;

            // Forks ready just below a box on the conveyor.
            foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY - Clearance)) yield return w;

            while (true) {
                if (cell >= capacity) { Status.Value = "Rack full (" + capacity + " boxes)"; yield break; }

                // --- Pick from the conveyor ---
                Visual box = null;
                while ((box = BoxAtPickup()) == null) {
                    Status.Value = "Waiting for a box";
                    yield return Wait.ForSeconds(0.25);
                }
                Status.Value = "Picking " + box.Name;
                box.PhysicsEnabled = false;
                foreach (var w in ForksTo(lift, forks, box.WorldLocation.X)) yield return w;
                foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY)) yield return w;
                box.Reparent(forks);
                foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY + LiftUp)) yield return w;
                foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                // --- Drive and lift to the cell at the same time ---
                int bay = cell % Bays;
                int level = cell / Bays;
                float cellZ = FirstBayZ + bay * BayPitch;
                float shelfTop = ShelfTopY[level];
                Status.Value = "Storing " + box.Name + " in bay " + (bay + 1) + ", level " + (level + 1);
                double tTravel = crane.MoveTo(new Vector3(CraneHome.X, CraneHome.Y, cellZ), TravelSpeed.Value, TravelAcceleration.Value, TravelAcceleration.Value);
                double tLift = StartLift(crane, lift, shelfTop + LiftUp);
                yield return Wait.ForSeconds(Math.Max(Math.Max(tTravel, tLift), 0.01));

                // --- Put the box in the rack ---
                foreach (var w in ForksTo(lift, forks, CellX)) yield return w;
                box.Reparent(rack);
                double tBox = box.MoveTo(new Vector3(CellX, shelfTop + BoxHalfHeight, cellZ), 0.2);
                foreach (var w in LiftForkTopTo(crane, lift, shelfTop - Clearance)) yield return w;
                yield return Wait.ForSeconds(0.01);
                foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;
                LoadsStored.Value = LoadsStored.Value + 1;
                cell++;

                // --- Back to the pickup point, forks ready below conveyor level ---
                Status.Value = "Returning to pickup";
                tTravel = crane.MoveTo(CraneHome, TravelSpeed.Value, TravelAcceleration.Value, TravelAcceleration.Value);
                tLift = StartLift(crane, lift, ConveyorTopY - Clearance);
                yield return Wait.ForSeconds(Math.Max(Math.Max(tTravel, tLift), 0.01));
            }
        }

        // The first box waiting at the end of the infeed, or null.
        Visual BoxAtPickup() {
            var zone = BBox.FromPoints(new[] { PickupZoneMin, PickupZoneMax });
            foreach (Visual load in document.FindLoads(zone)) {
                if (load != null && load.PhysicsEnabled) return load;
            }
            return null;
        }

        // Start moving the lift so the fork top ends at forkTopY (world). Returns the move time.
        double StartLift(Visual crane, Visual lift, float forkTopY) {
            float localY = forkTopY - ForkTopOffset - crane.WorldLocation.Y;
            float dy = Math.Abs(localY - (lift.WorldLocation.Y - crane.WorldLocation.Y));
            if (dy < 0.0005f) return 0;
            lift.MoveTo(crane, new Vector3(0f, localY, 0f), LiftSpeed.Value);
            return dy / LiftSpeed.Value;
        }

        IEnumerable LiftForkTopTo(Visual crane, Visual lift, float forkTopY) {
            double t = StartLift(crane, lift, forkTopY);
            if (t > 0) yield return Wait.ForSeconds(t);
        }

        // Move the forks sideways so their centre is at world x.
        IEnumerable ForksTo(Visual lift, Visual forks, float worldX) {
            var p = forks.WorldLocation;
            var target = new Vector3(worldX, p.Y, p.Z);
            float d = Math.Abs(worldX - p.X);
            if (d < 0.0005f) yield break;
            forks.MoveTo(lift, lift.TransformFromWorld(target), ForkSpeed.Value);
            yield return Wait.ForSeconds(d / ForkSpeed.Value);
        }
    }
}
