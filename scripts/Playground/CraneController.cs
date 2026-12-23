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
    /// boxes from the infeed conveyor in the racks and retrieves them onto the outfeed
    /// conveyor, which carries them to the machine.
    ///
    ///   Local frame, seen from above (x to the right here, z up; the infeed comes from +X).
    ///   In the model the whole warehouse is placed and turned with Origin / DirX / DirZ below:
    ///
    ///        z
    ///        ▲  rack side A (x 0.9..1.5)      rack side B (x 2.5..3.3)
    ///   7.2  │   ┌──────┐   bays 6-10   aisle   ┌──────┐
    ///   4.2  │   └──────┘               x = 2   └──────┘
    ///   4.2  │   ┌──────┐   bays 1-5            ┌──────┐
    ///   1.2  │   └──────┘                       └──────┘
    ///     0  │ ◀ Outfeed [drop]  crane  [pick] ◀ Infeed (from the dock)
    ///        └──────────────────────────────────────────▶ x
    ///
    /// Racks: RackName is a comma list. Racks 1 and 2 stand on side A (x 1.2), nearest first;
    /// racks 3 and 4 face them on side B (x 2.9). Each rack has 5 bays and 3 levels.
    /// Cells are filled nearest bay first, bottom level first, side A before side B.
    ///
    /// Pick-up and drop are both at the crane home (z 0), on opposite sides of the aisle.
    /// Store: forks under the waiting infeed box (+X), lift, pull in, drive to the first
    /// free cell, reach in (to the rack's side), set down.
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

        [DefaultValue("StorageRack,StorageRack2,StorageRack3,StorageRack4"), Category("Crane"), Description("Rack visuals, comma separated: 1-2 on side A, 3-4 on side B; stored boxes become their children")]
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

        [DefaultValue(0), Category("Crane"), Description("Boxes stored in the racks since reset")]
        [Auto] SimplePropertyValue<int> LoadsStored;

        [DefaultValue(0), Category("Crane"), Description("Boxes taken out of the racks and put on the outfeed since reset")]
        [Auto] SimplePropertyValue<int> LoadsRetrieved;

        [DefaultValue(0), Category("Crane"), Description("Boxes in the racks now")]
        [Auto] SimplePropertyValue<int> InStock;

        [DefaultValue(""), Category("Crane"), Description("What the crane is doing")]
        [Auto] SimplePropertyValue<string> Status;

        // ---- Layout. The numbers below are written in the warehouse's own frame (the
        // frame the crane was first built in). Origin and DirX/DirZ place that frame in the
        // world: world = Origin + (DirX * localX, y, DirZ * localZ). Moving or turning the
        // whole warehouse only needs these three lines changed. ----
        static readonly Vector3 Origin = new Vector3(7.5f, 0f, -11.9f);   // infeed row at the north end of the aisle
        const float DirX = 1f;                 // +1 = warehouse on the east side, infeed from +X (boxes brought by the AGV)
        const float DirZ = 1f;                 // racks run south (+Z) from the infeed at the north end
        static float WX(float lx) { return Origin.X + DirX * lx; }
        static float WZ(float lz) { return Origin.Z + DirZ * lz; }
        static Vector3 P(float lx, float y, float lz) { return new Vector3(WX(lx), y, WZ(lz)); }
        // Lower and upper corner of a zone given by two opposite corners (the turned frame can swap them).
        static Vector3 Lo(Vector3 a, Vector3 b) { return new Vector3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)); }
        static Vector3 Hi(Vector3 a, Vector3 b) { return new Vector3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)); }
        static float LX(Visual v) { return (v.WorldLocation.X - Origin.X) * DirX; }   // box position in the local frame

        // Pickup and drop are both on the west side of the aisle (x 1.05) at different z:
        // the infeed belt is at local z 0 (north), the outfeed at z -1 (south). The crane waits at the pickup.
        const float PickupLz = 0f;
        static readonly Vector3 CraneHome = P(2f, 0.045f, PickupLz);   // idle and pick-up point, aisle centre
        const float CraneYaw = 90f;
        const float LiftHomeLocalY = 0.745f;   // lift height above the crane origin at home
        const float ForkTopOffset = 0.051f;    // fork top above the lift origin

        // Infeed (local frame): comes from the dock (+X) and runs in -X; its stop blade is at x 2.74.
        const float ConveyorTopY = 0.83f;      // infeed and outfeed belts are at the same height
        static readonly Vector3 PickupZoneMin = Lo(P(0.60f, 0.85f, PickupLz - 0.35f), P(1.50f, 1.60f, PickupLz + 0.35f));
        static readonly Vector3 PickupZoneMax = Hi(P(0.60f, 0.85f, PickupLz - 0.35f), P(1.50f, 1.60f, PickupLz + 0.35f));
        const float PickupMinCentreX = 0.95f;  // local x: front box centre must be above this (it rests at about 1.05)

        // Outfeed (local frame): starts at x 1.4 on the production side of the aisle and runs in -X.
        const float DropLz = 7.5f;                      // local z of the outfeed belt (world z -4.4, south end of the aisle)
        static readonly float OutfeedZ = WZ(DropLz);    // outfeed centre line; the crane drives here to drop
        static readonly float DropX = WX(1.05f);        // where a retrieved box is set on the outfeed
        static readonly Vector3 DropZoneMin = Lo(P(0.55f, 0.85f, DropLz - 0.35f), P(1.50f, 1.60f, DropLz + 0.35f));
        static readonly Vector3 DropZoneMax = Hi(P(0.55f, 0.85f, DropLz - 0.35f), P(1.50f, 1.60f, DropLz + 0.35f));

        // Racks: side A is on the outfeed side of the aisle (x 1.2), side B faces it (x 2.9).
        const float CellXA = 1.2f;             // centre of the rack depth, side A (local)
        const float CellXB = 2.9f;             // centre of the rack depth, side B (local)
        static readonly float CellXAW = WX(CellXA);
        static readonly float CellXBW = WX(CellXB);
        const float FirstBayZ = 1.5f;
        const float BayPitch = 0.6f;
        const int Bays = 5;                    // bays per rack
        const int RacksPerSide = 2;            // racks one after the other along the aisle
        static readonly float[] ShelfTopY = { 0.83f, 1.43f, 2.03f };

        const float BoxHalfHeight = 0.2f;      // Cardboard Box is 0.4 m, origin at its centre
        const float Clearance = 0.03f;         // fork top below a box before lifting it
        const float LiftUp = 0.10f;            // how far a box is lifted off a surface (clears the conveyor's stop blade)

        // One storage place: where the crane puts a box and which rack visual owns it.
        class Cell {
            public int Rack;        // index in the rack list
            public int Bay;         // 1-based position along the aisle (1..Bays*RacksPerSide)
            public int Level;       // 1-based
            public float X, Z;      // world position of the box centre
            public float ShelfTop;  // world y of the shelf surface
            public Visual Box;      // box in the cell, null = free
        }

        Visual Crane()  { return document.FindVisual(CraneName.Value); }
        Visual Lift(Visual crane)  { return crane == null ? null : crane.FindChild("Lift"); }
        Visual Forks(Visual crane) { return crane == null ? null : crane.FindChild("Extend"); }

        // The rack visuals in RackName order, or null (and Status set) when one is missing.
        List<Visual> Racks() {
            var racks = new List<Visual>();
            foreach (var name in (RackName.Value ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                var rack = document.FindVisual(name.Trim());
                if (rack == null) { Status.Value = "Rack '" + name.Trim() + "' not found"; return null; }
                racks.Add(rack);
            }
            if (racks.Count == 0) { Status.Value = "No rack set"; return null; }
            return racks;
        }

        // All storage cells, nearest bay first, bottom level first, side A before side B.
        static List<Cell> BuildCells(int rackCount) {
            var cells = new List<Cell>();
            for (int pos = 0; pos < Bays * RacksPerSide; pos++)
                for (int level = 0; level < ShelfTopY.Length; level++)
                    for (int side = 0; side < 2; side++) {
                        int rack = pos / Bays + RacksPerSide * side;
                        if (rack >= rackCount) continue;
                        cells.Add(new Cell {
                            Rack = rack, Bay = pos + 1, Level = level + 1,
                            X = side == 0 ? CellXAW : CellXBW,
                            Z = WZ(FirstBayZ + pos * BayPitch),
                            ShelfTop = ShelfTopY[level]
                        });
                    }
            return cells;
        }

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
            var racks = Racks();
            var lift = Lift(crane);
            var forks = Forks(crane);
            if (crane == null || lift == null || forks == null) { Status.Value = "Crane '" + CraneName.Value + "' (with Lift/Extend) not found"; yield break; }
            if (racks == null) yield break;

            // The conveyor sets ReleaseEnabled to true when the run starts, so wait a moment,
            // then switch it off: boxes then wait at the conveyor end for the crane.
            var conveyor = document.FindVisual(ConveyorName.Value);
            if (conveyor == null) { Status.Value = "Conveyor '" + ConveyorName.Value + "' not found"; yield break; }
            yield return Wait.ForSeconds(0.1);
            conveyor.SetProperty("ReleaseEnabled", false);

            var cells = BuildCells(racks.Count);
            int capacity = cells.Count;
            var stored = new Queue<Cell>();        // cells in the order they were filled (oldest first)
            bool lastWasStore = false;

            // Forks ready just below a box on the conveyor.
            foreach (var w in LiftForkTopTo(crane, lift, ConveyorTopY - Clearance)) yield return w;

            while (true) {
                Visual box = BoxAtPickup();
                Cell freeCell = cells.FirstOrDefault(c => c.Box == null);
                bool canStore = box != null && freeCell != null;
                bool canRetrieve = stored.Count > 0 && DropZoneClear();

                if (!canStore && !canRetrieve) {
                    if (Math.Abs(crane.WorldLocation.Z - CraneHome.Z) > 0.0005f) {
                        Status.Value = "Returning to pickup";
                        foreach (var w in TravelTo(crane, lift, CraneHome.Z, ConveyorTopY - Clearance)) yield return w;
                        continue;
                    }
                    if (freeCell == null) Status.Value = "Racks full (" + capacity + " boxes), waiting for outfeed space";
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
                    var cell = freeCell;
                    Status.Value = "Storing " + box.Name + " in rack " + (cell.Rack + 1) + ", bay " + cell.Bay + ", level " + cell.Level;
                    foreach (var w in TravelTo(crane, lift, cell.Z, cell.ShelfTop + LiftUp)) yield return w;
                    foreach (var w in ForksTo(lift, forks, cell.X)) yield return w;
                    box.Reparent(racks[cell.Rack]);
                    box.MoveTo(new Vector3(cell.X, cell.ShelfTop + BoxHalfHeight, cell.Z), 0.2);
                    foreach (var w in LiftForkTopTo(crane, lift, cell.ShelfTop - Clearance)) yield return w;
                    yield return Wait.ForSeconds(0.01);
                    foreach (var w in ForksTo(lift, forks, CraneHome.X)) yield return w;

                    cell.Box = box;
                    stored.Enqueue(cell);
                    LoadsStored.Value = LoadsStored.Value + 1;
                    InStock.Value = stored.Count;
                } else {
                    // --- Take the oldest box out of the racks ---
                    var cell = stored.Dequeue();
                    box = cell.Box;
                    cell.Box = null;
                    InStock.Value = stored.Count;
                    if (box == null || box.IsDeleted()) continue;

                    Status.Value = "Retrieving " + box.Name + " from rack " + (cell.Rack + 1) + ", bay " + cell.Bay + ", level " + cell.Level;
                    foreach (var w in TravelTo(crane, lift, cell.Z, cell.ShelfTop - Clearance)) yield return w;
                    foreach (var w in ForksTo(lift, forks, cell.X)) yield return w;
                    foreach (var w in LiftForkTopTo(crane, lift, cell.ShelfTop)) yield return w;
                    box.Reparent(forks);
                    foreach (var w in LiftForkTopTo(crane, lift, cell.ShelfTop + LiftUp)) yield return w;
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
                if (front == null || LX(load) > LX(front)) front = load;   // the infeed now runs towards +X
            }
            if (front != null && LX(front) < PickupMinCentreX) return null;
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
