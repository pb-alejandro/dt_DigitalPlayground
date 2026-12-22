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
    /// Drives the E3D ASRS Crane model (used only for its 3D model) in one aisle. It stores
    /// boxes from the infeed conveyor in the rack and retrieves them onto the outfeed
    /// conveyor, which carries them to the machine.
    ///
    ///   Local frame, seen from above (x to the right here, z up; the infeed comes from +X).
    ///   In the model the whole warehouse is placed and turned with Origin / DirX / DirZ below:
    ///
    ///        z
    ///        ▲   StorageRack (x 0.9 .. 1.5)
    ///   4.2  │   ┌──────┐  bay 5  z = 3.9
    ///        │   │      │  ...      aisle x = 2
    ///   1.2  │   └──────┘  bay 1  z = 1.5
    ///     0  │ ◀ Outfeed [drop]  crane  [pick] ◀ Infeed (from the dock)
    ///        └──────────────────────────────────────────▶ x
    ///
    /// Pick-up and drop are both at the crane home (z 0), on opposite sides of the aisle.
    /// Store: forks under the waiting infeed box (+X), lift, pull in, drive to the first
    /// free cell (bottom level first, nearest bay first), reach in (-X), set down.
    /// Retrieve: take the oldest stored box (first in, first out), drive back to z 0,
    /// reach out (-X) and set it on the outfeed belt.
    /// When both are possible the crane alternates; otherwise it does whichever it can.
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

        [DefaultValue(0), Category("Crane"), Description("Boxes taken out of the rack and put on the outfeed since reset")]
        [Auto] SimplePropertyValue<int> LoadsRetrieved;

        [DefaultValue(0), Category("Crane"), Description("Boxes in the rack now")]
        [Auto] SimplePropertyValue<int> InStock;

        [DefaultValue(""), Category("Crane"), Description("What the crane is doing")]
        [Auto] SimplePropertyValue<string> Status;

        // ---- Layout. The numbers below are written in the warehouse's own frame (the
        // frame the crane was first built in). Origin and DirX/DirZ place that frame in the
        // world: world = Origin + (DirX * localX, y, DirZ * localZ). Moving or turning the
        // whole warehouse only needs these three lines changed. ----
        static readonly Vector3 Origin = new Vector3(-1.5f, 0f, -5.4f);
        const float DirX = -1f;                // -1 = warehouse turned 180 degrees (infeed from -X)
        const float DirZ = -1f;
        static float WX(float lx) { return Origin.X + DirX * lx; }
        static float WZ(float lz) { return Origin.Z + DirZ * lz; }
        static Vector3 P(float lx, float y, float lz) { return new Vector3(WX(lx), y, WZ(lz)); }
        // Lower and upper corner of a zone given by two opposite corners (the turned frame can swap them).
        static Vector3 Lo(Vector3 a, Vector3 b) { return new Vector3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)); }
        static Vector3 Hi(Vector3 a, Vector3 b) { return new Vector3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)); }
        static float LX(Visual v) { return (v.WorldLocation.X - Origin.X) * DirX; }   // box position in the local frame

        static readonly Vector3 CraneHome = P(2f, 0.045f, 0f);   // pickup and drop point, aisle centre
        const float CraneYaw = 90f;
        const float LiftHomeLocalY = 0.745f;   // lift height above the crane origin at home
        const float ForkTopOffset = 0.051f;    // fork top above the lift origin

        // Infeed (local frame): comes from the dock (+X) and runs in -X; its stop blade is at x 2.74.
        const float ConveyorTopY = 0.83f;      // infeed and outfeed belts are at the same height
        static readonly Vector3 PickupZoneMin = Lo(P(2.55f, 0.85f, -0.35f), P(3.30f, 1.60f, 0.35f));
        static readonly Vector3 PickupZoneMax = Hi(P(2.55f, 0.85f, -0.35f), P(3.30f, 1.60f, 0.35f));
        const float PickupMaxCentreX = 3.05f;  // local x: front box centre must be below this (it rests at about 2.94)

        // Outfeed (local frame): starts at x 1.4 on the production side of the aisle and runs in -X.
        static readonly float OutfeedZ = WZ(0.0f);   // outfeed centre line; the crane drives here to drop
        static readonly float DropX = WX(1.05f);     // where a retrieved box is set on the outfeed
        static readonly Vector3 DropZoneMin = Lo(P(0.55f, 0.85f, -0.35f), P(1.50f, 1.60f, 0.35f));
        static readonly Vector3 DropZoneMax = Hi(P(0.55f, 0.85f, -0.35f), P(1.50f, 1.60f, 0.35f));

        const float CellX = 1.2f;              // centre of the rack depth (local)
        static readonly float CellXW = WX(CellX);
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

        static float CellZ(int cell)        { return WZ(FirstBayZ + (cell % Bays) * BayPitch); }   // world z
        static float CellShelfTop(int cell) { return ShelfTopY[cell / Bays]; }

        [Auto] void OnReset(Visual sender) {
            LoadsStored.Value = 0;
            LoadsRetrieved.Value = 0;
            InStock.Value = 0;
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
            var cells = new Visual[capacity];      // box in each cell, null = free
            var stored = new Queue<int>();         // cells in the order they were filled (oldest first)
            bool lastWasStore = false;

            // Forks ready just below a box on the conveyor.
            foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY - Clearance)) yield return w;

            while (true) {
                Visual box = BoxAtPickup();
                int freeCell = Array.IndexOf(cells, null);
                bool canStore = box != null && freeCell >= 0;
                bool canRetrieve = stored.Count > 0 && DropZoneClear();

                if (!canStore && !canRetrieve) {
                    if (Math.Abs(crane.WorldLocation.Z - CraneHome.Z) > 0.0005f) {
                        Status.Value = "Returning to pickup";
                        foreach (var w in TravelTo(crane, lift, CraneHome.Z, ConveyorTopY - Clearance)) yield return w;
                        continue;
                    }
                    if (freeCell < 0) Status.Value = "Rack full (" + capacity + " boxes), waiting for outfeed space";
                    else if (stored.Count > 0) Status.Value = "Waiting for a box or outfeed space";
                    else Status.Value = "Waiting for a box";
                    yield return Wait.ForSeconds(0.25);
                    continue;
                }

                bool doStore = canStore && (!canRetrieve || !lastWasStore);
                lastWasStore = doStore;

                if (doStore) {
                    // --- Pick from the infeed ---
                    Status.Value = "Picking " + box.Name;
                    foreach (var w in TravelTo(crane, lift, CraneHome.Z, ConveyorTopY - Clearance)) yield return w;
                    box.PhysicsEnabled = false;
                    foreach (var w in ForksTo(lift, forks, box.WorldLocation.X)) yield return w;
                    foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY)) yield return w;
                    box.Reparent(forks);
                    foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY + LiftUp)) yield return w;
                    foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                    // --- Drive and lift to the cell, put the box in the rack ---
                    int cell = freeCell;
                    float cellZ = CellZ(cell);
                    float shelfTop = CellShelfTop(cell);
                    Status.Value = "Storing " + box.Name + " in bay " + (cell % Bays + 1) + ", level " + (cell / Bays + 1);
                    foreach (var w in TravelTo(crane, lift, cellZ, shelfTop + LiftUp)) yield return w;
                    foreach (var w in ForksTo(lift, forks, CellXW)) yield return w;
                    box.Reparent(rack);
                    box.MoveTo(new Vector3(CellXW, shelfTop + BoxHalfHeight, cellZ), 0.2);
                    foreach (var w in LiftForkTopTo(crane, lift, shelfTop - Clearance)) yield return w;
                    yield return Wait.ForSeconds(0.01);
                    foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                    cells[cell] = box;
                    stored.Enqueue(cell);
                    LoadsStored.Value = LoadsStored.Value + 1;
                    InStock.Value = stored.Count;
                } else {
                    // --- Take the oldest box out of the rack ---
                    int cell = stored.Dequeue();
                    box = cells[cell];
                    cells[cell] = null;
                    InStock.Value = stored.Count;
                    if (box == null || box.IsDeleted()) continue;

                    float cellZ = CellZ(cell);
                    float shelfTop = CellShelfTop(cell);
                    Status.Value = "Retrieving " + box.Name + " from bay " + (cell % Bays + 1) + ", level " + (cell / Bays + 1);
                    foreach (var w in TravelTo(crane, lift, cellZ, shelfTop - Clearance)) yield return w;
                    foreach (var w in ForksTo(lift, forks, CellXW)) yield return w;
                    foreach (var w in LiftForkTopTo(crane, lift, shelfTop)) yield return w;
                    box.Reparent(forks);
                    foreach (var w in LiftForkTopTo(crane, lift, shelfTop + LiftUp)) yield return w;
                    foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                    // --- Drive to the outfeed and set the box on the belt ---
                    Status.Value = "Putting " + box.Name + " on the outfeed";
                    foreach (var w in TravelTo(crane, lift, OutfeedZ, ConveyorTopY + LiftUp)) yield return w;
                    foreach (var w in ForksTo(lift, forks, DropX)) yield return w;
                    box.Reparent(document.Scene);
                    double tBox = box.MoveTo(new Vector3(DropX, ConveyorTopY + BoxHalfHeight, OutfeedZ), 0.2);
                    double tForks = StartLift(crane, lift, ConveyorTopY - Clearance);
                    yield return Wait.ForSeconds(Math.Max(Math.Max(tBox, tForks), 0.01));
                    box.PhysicsEnabled = true;     // the belt takes it to the machine
                    foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                    LoadsRetrieved.Value = LoadsRetrieved.Value + 1;
                }
            }
        }

        // The front box resting at the infeed stop blade, or null. The zone also touches the
        // next box in the queue, so take the one furthest along (the infeed runs in local -X, so the
        // lowest local x) and only when it is close to the blade (centre about x 2.94).
        Visual BoxAtPickup() {
            var zone = BBox.FromPoints(new[] { PickupZoneMin, PickupZoneMax });
            Visual front = null;
            foreach (Visual load in document.FindLoads(zone)) {
                if (load == null || !load.PhysicsEnabled) continue;
                if (front == null || LX(load) < LX(front)) front = load;
            }
            if (front != null && LX(front) > PickupMaxCentreX) return null;
            return front;
        }

        // True when no box is at the start of the outfeed, so the crane can drop one there.
        bool DropZoneClear() {
            var zone = BBox.FromPoints(new[] { DropZoneMin, DropZoneMax });
            foreach (Visual load in document.FindLoads(zone)) {
                if (load != null) return false;
            }
            return true;
        }

        // Drive along the aisle to z and move the lift so the fork top ends at forkTopY, at the same time.
        IEnumerable TravelTo(Visual crane, Visual lift, float z, float forkTopY) {
            double tTravel = 0;
            if (Math.Abs(crane.WorldLocation.Z - z) > 0.0005f)
                tTravel = crane.MoveTo(new Vector3(CraneHome.X, CraneHome.Y, z), TravelSpeed.Value, TravelAcceleration.Value, TravelAcceleration.Value);
            double tLift = StartLift(crane, lift, forkTopY);
            yield return Wait.ForSeconds(Math.Max(Math.Max(tTravel, tLift), 0.01));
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
