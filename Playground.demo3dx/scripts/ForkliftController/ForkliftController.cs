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
    /// Drives one AGV E3D Forklift (used only for its 3D model) between two queue conveyors:
    /// it takes the front box off the end of PickConveyor and sets it on the start of
    /// DropConveyor (or, with several names, the next free one of them). One script host per forklift.
    /// Optional pallet job (PalletHosts): a full pallet at a palletizer is carried to a free slot in the
    /// warehouse (PalletSlots), through the way points in PalletWaypoints. It has priority over boxes.
    /// Optional inbound job (InboundTrailer): full pallets from the trailer to the back of the depalletizer's
    /// pallet line, empty pallets from the depalletizer spot to a stack.
    ///
    /// All positions come from the conveyors themselves (location, direction, Length) at the
    /// moment they are needed, so conveyors can be moved without changing this script. Each
    /// forklift needs a clear straight path between its two stations.
    ///
    /// Moves (seen from above):
    ///   pick:  drive to a point Standoff metres in front of the pick conveyor end, turn to face
    ///          it, lower the forks under the box, drive in, lift, back out;
    ///   drop:  drive to a point Standoff metres behind the drop conveyor start, turn to face
    ///          along the belt, wait until the belt start is clear, drive in, set the box
    ///          down, lower the forks, back out.
    /// The truck turns on the spot (a simplification); forks pass through the belt surface.
    /// </summary>
    [Auto] public class ForkliftController {
        [Auto] IBuilder app;
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Forklift1"), Category("Forklift"), Description("Name of the forklift visual to drive (AGV E3D Forklift)")]
        [Auto] SimplePropertyValue<string> ForkliftName;

        [DefaultValue("DockQueue"), Category("Forklift"), Description("Conveyor the forklift takes boxes from (front box at its end)")]
        [Auto] SimplePropertyValue<string> PickConveyor;

        [DefaultValue("InQueue"), Category("Forklift"), Description("Conveyor the forklift puts boxes on (at its start). Several names separated by commas: the forklift serves them in turn, and skips one that is full")]
        [Auto] SimplePropertyValue<string> DropConveyor;

        [DefaultValue(1.2), Category("Forklift"), Description("Travel speed between stations (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(0.5), Category("Forklift"), Description("Speed when driving in and out of a station (m/s)")]
        [Auto] SimplePropertyValue<double> DockingSpeed;

        [DefaultValue(0.8), Category("Forklift"), Description("Acceleration and deceleration (m/s²)")]
        [Auto] SimplePropertyValue<double> Acceleration;

        [DefaultValue(60.0), Category("Forklift"), Description("Turning speed on the spot (degrees/s)")]
        [Auto] SimplePropertyValue<double> TurnSpeed;

        [DefaultValue(0.3), Category("Forklift"), Description("Fork lift speed (m/s)")]
        [Auto] SimplePropertyValue<double> LiftSpeed;

        [DefaultValue(1.5), Category("Forklift"), Description("Distance from a station at which the forklift turns (m)")]
        [Auto] SimplePropertyValue<double> Standoff;

        [DefaultValue(""), Category("Forklift"), Description("Optional way points 'x,z;x,z' (world metres) the forklift drives through, in order, between the pick and the drop station (and back in reverse). Use them to pass through a door")]
        [Auto] SimplePropertyValue<string> Waypoints;

        [DefaultValue(0), Category("Forklift"), Description("Boxes moved since reset")]
        [Auto] SimplePropertyValue<int> BoxesMoved;

        [DefaultValue(""), Category("Forklift"), Description("What the forklift is doing")]
        [Auto] SimplePropertyValue<string> Status;
        [DefaultValue(""), Category("Forklift"), Description("Optional park point 'x,z,yaw' (world metres, yaw degrees). The forklift starts there and goes back there after IdleParkDelay seconds without a box. Empty = wait at the pick station")]
        [Auto] SimplePropertyValue<string> ParkPoint;

        [DefaultValue(8.0), Category("Forklift"), Description("Seconds without a box before the forklift drives to ParkPoint")]
        [Auto] SimplePropertyValue<double> IdleParkDelay;

        bool ParkSpot(out Vector3 pos, out float yaw) {
            pos = new Vector3(0f, 0f, 0f); yaw = 0f;
            var text = ParkPoint.Value;
            if (string.IsNullOrEmpty(text)) return false;
            var p = text.Split(',');
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var ns = System.Globalization.NumberStyles.Float;
            float x, z, a = 0f;
            if (p.Length < 2 || !float.TryParse(p[0].Trim(), ns, ci, out x) || !float.TryParse(p[1].Trim(), ns, ci, out z)) return false;
            if (p.Length > 2) float.TryParse(p[2].Trim(), ns, ci, out a);
            pos = new Vector3(x, 0f, z); yaw = a;
            return true;
        }

        [DefaultValue(""), Category("Pallets"), Description("Palletizer script hosts whose full pallets this forklift collects, separated by commas. Empty = no pallet job")]
        [Auto] SimplePropertyValue<string> PalletHosts;

        [DefaultValue(""), Category("Pallets"), Description("Way points 'x,z;x,z' from the palletizers to the warehouse door, in that order (the forklift drives them in reverse on the way back)")]
        [Auto] SimplePropertyValue<string> PalletWaypoints;

        [DefaultValue(""), Category("Pallets"), Description("Pallet slots in the warehouse 'x,z;x,z' (world centres of the pallet, filled in this order)")]
        [Auto] SimplePropertyValue<string> PalletSlots;

        [DefaultValue("0,-1"), Category("Pallets"), Description("Direction the forks point when picking up and setting down a pallet 'x,z'")]
        [Auto] SimplePropertyValue<string> PalletFacing;

        [DefaultValue(0), Category("Pallets"), Description("Pallets moved since reset")]
        [Auto] SimplePropertyValue<int> PalletsMoved;

        [DefaultValue(true), Category("Forklift"), Description("Move boxes between the pick and drop conveyors. Off for a forklift that only carries pallets")]
        [Auto] SimplePropertyValue<bool> BoxJob;

        [DefaultValue(""), Category("Inbound"), Description("Trailer the forklift unloads full pallets from. Empty = no inbound job")]
        [Auto] SimplePropertyValue<string> InboundTrailer;

        [DefaultValue("TruckLogic"), Category("Inbound"), Description("Truck script host: pallets are taken only while its Parked is true")]
        [Auto] SimplePropertyValue<string> InboundTruckHost;

        [DefaultValue("InPallet"), Category("Inbound"), Description("Pallets on the trailer have names starting with this")]
        [Auto] SimplePropertyValue<string> InboundPrefix;

        [DefaultValue("-1,0"), Category("Inbound"), Description("Direction the forks point when taking a pallet off the trailer 'x,z'")]
        [Auto] SimplePropertyValue<string> InboundFacing;

        [DefaultValue(""), Category("Inbound"), Description("Way points 'x,z;x,z' between the trailer and the depalletizer (optional)")]
        [Auto] SimplePropertyValue<string> InboundWaypoints;

        [DefaultValue("DepalletizerLogic"), Category("Inbound"), Description("Depalletizer script host (PalletSpot, PalletEmpty, CurrentPallet and the Line* properties are read from it)")]
        [Auto] SimplePropertyValue<string> DepalHost;

        [DefaultValue("0,-1"), Category("Inbound"), Description("Direction the forks point at the depalletizer pallet line 'x,z'")]
        [Auto] SimplePropertyValue<string> DepalFacing;

        [DefaultValue(""), Category("Inbound"), Description("Where empty pallets are stacked 'x,z' (world centre of the bottom pallet). Empty = empties stay at the depalletizer")]
        [Auto] SimplePropertyValue<string> StackSpot;

        [DefaultValue("1,0"), Category("Inbound"), Description("Direction the forks point when stacking an empty pallet 'x,z'")]
        [Auto] SimplePropertyValue<string> StackFacing;

        [DefaultValue(8), Category("Inbound"), Description("Most empty pallets in the stack")]
        [Auto] SimplePropertyValue<int> StackMax;

        [DefaultValue(0), Category("Inbound"), Description("Full pallets taken from the trailer to the depalletizer since reset")]
        [Auto] SimplePropertyValue<int> InboundMoved;

        [DefaultValue(0), Category("Inbound"), Description("Empty pallets in the stack")]
        [Auto] SimplePropertyValue<int> EmptiesStacked;

        [DefaultValue(""), Category("Outbound"), Description("Shipping slots 'x,z;x,z' (world centres of the pallets waiting to go on the truck, first one is used first). Empty = no outbound job")]
        [Auto] SimplePropertyValue<string> ShipSlots;

        [DefaultValue("0,-1"), Category("Outbound"), Description("Direction the forks point when taking a pallet from a shipping slot 'x,z'")]
        [Auto] SimplePropertyValue<string> ShipFacing;

        [DefaultValue("-1,0"), Category("Outbound"), Description("Direction the forks point when loading a pallet on the trailer 'x,z'")]
        [Auto] SimplePropertyValue<string> OutboundFacing;

        [DefaultValue(0), Category("Outbound"), Description("Pallets loaded on the trailer since reset")]
        [Auto] SimplePropertyValue<int> OutboundMoved;


        const float PalletHalf = 0.0721f;     // pallet origin to its bottom

        const float PalletSlideTop = 0.06f;   // fork top height when sliding into the pallet pockets
        const float PalletPocketTop = 0.09f;  // fork top height touching the pallet deck from below
        const float PalletCarryTop = 0.30f;   // fork top height while carrying a pallet


        const float BoxRestFromEnd = 0.34f;   // box centre from the belt end when it rests at the stop blade
        const float PickZoneLength = 1.0f;    // how far back from the belt end to look for the front box
        const float PickMaxFromEnd = 0.45f;   // front box must be this close to the end (it is resting)
        const float DropOffset = 0.35f;       // box centre from the belt start when it is set down
        const float DropZoneLength = 0.9f;    // belt start must be free of boxes over this length
        const float ZoneHalfWidth = 0.35f;
        const float BoxHalfHeight = 0.2f;     // Cardboard Box is 0.4 m
        const float Clearance = 0.03f;        // fork top below the belt when sliding under a box
        const float LiftUp = 0.10f;           // box carried this high above the belt
        const float TurnStep = 0.05f;         // seconds per turning animation step

        class Station {
            public Vector3 Load;      // box centre on the belt (y ignored)
            public Vector3 Facing;    // direction the forks point while at the station
            public Vector3 Stop;      // truck origin with the forks under the box
            public Vector3 Approach;  // truck origin where it turns before driving in
        }

        Visual Truck() { return document.FindVisual(ForkliftName.Value); }

        List<Vector3> WaypointList() {
            var list = new List<Vector3>();
            var text = Waypoints.Value;
            if (string.IsNullOrEmpty(text)) return list;
            foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) {
                var xz = part.Split(',');
                if (xz.Length != 2) continue;
                float x, z;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                if (float.TryParse(xz[0].Trim(), System.Globalization.NumberStyles.Float, ci, out x) &&
                    float.TryParse(xz[1].Trim(), System.Globalization.NumberStyles.Float, ci, out z))
                    list.Add(new Vector3(x, 0f, z));
            }
            return list;
        }
        static Visual ForkBase(Visual t)  { return t == null ? null : t.FindChild("ForkLHD"); }
        static Visual Lift(Visual t)      { return t == null ? null : t.FindChild("LiftV"); }
        static Visual LoadPlace(Visual t) { return t == null ? null : t.FindChild("LoadPlaceV"); }

        // ---- geometry helpers (horizontal plane) ----
        static Vector3 Flat(Vector3 v) { return new Vector3(v.X, 0f, v.Z); }
        static float Len(Vector3 v) { return (float)Math.Sqrt(v.X * v.X + v.Z * v.Z); }
        static Vector3 Unit(Vector3 v) { float l = Len(v); return l < 1e-6f ? new Vector3(1f, 0f, 0f) : new Vector3(v.X / l, 0f, v.Z / l); }
        static float Dot(Vector3 a, Vector3 b) { return a.X * b.X + a.Z * b.Z; }
        static Vector3 Neg(Vector3 v) { return new Vector3(-v.X, -v.Y, -v.Z); }
        // Yaw (degrees) that points the truck's local +X (the forks) along f. Checked in the model:
        // yaw 90 points the forks to -Z.
        static float YawOf(Vector3 f) { return (float)(Math.Atan2(-f.Z, f.X) * 180.0 / Math.PI); }
        static float Wrap(float a) { while (a > 180f) a -= 360f; while (a < -180f) a += 360f; return a; }

        static Vector3 BeltDir(Visual conv) { return Unit(conv.TransformToWorldNormal(new Vector3(1f, 0f, 0f))); }
        static float BeltLength(Visual conv) { return Convert.ToSingle(conv.GetProperty("Length")); }

        // Horizontal distance from the truck origin to the load place on the forks.
        static float Reach(Visual truck, Visual loadPlace) { return truck.TransformFromWorld(loadPlace.WorldLocation).X; }

        Station PickStation(Visual conv, float reach, Visual box, float truckY) {
            var dir = BeltDir(conv);
            var start = conv.WorldLocation;
            var end = start + dir * BeltLength(conv);
            var s = new Station();
            s.Load = box != null ? box.WorldLocation : end - dir * BoxRestFromEnd;
            s.Facing = Neg(dir);                               // forks point back up the belt
            s.Stop = Flat(s.Load) - s.Facing * reach + new Vector3(0f, truckY, 0f);
            s.Approach = s.Stop - s.Facing * (float)Standoff.Value;
            return s;
        }

        Station DropStation(Visual conv, float reach, float truckY) {
            var dir = BeltDir(conv);
            var s = new Station();
            s.Load = conv.WorldLocation + dir * DropOffset;
            s.Facing = dir;                                    // forks point along the belt
            s.Stop = Flat(s.Load) - s.Facing * reach + new Vector3(0f, truckY, 0f);
            s.Approach = s.Stop - s.Facing * (float)Standoff.Value;
            return s;
        }

        // Axis-aligned box around a stretch of belt from 'from' along dir for 'length' metres.
        static BBox BeltZone(Visual conv, Vector3 from, Vector3 dir, float length) {
            var to = from + dir * length;
            var lat = new Vector3(-dir.Z, 0f, dir.X) * ZoneHalfWidth;
            float y0 = conv.WorldLocation.Y + 0.02f, y1 = conv.WorldLocation.Y + 0.8f;
            var pts = new List<Vector3>();
            foreach (var p in new[] { from + lat, from - lat, to + lat, to - lat }) {
                pts.Add(new Vector3(p.X, y0, p.Z));
                pts.Add(new Vector3(p.X, y1, p.Z));
            }
            return BBox.FromPoints(pts.ToArray());
        }

        // The front box resting at the end of the pick conveyor, or null.
        Visual BoxAtEnd(Visual conv) {
            var dir = BeltDir(conv);
            var start = conv.WorldLocation;
            float len = BeltLength(conv);
            var zone = BeltZone(conv, start + dir * (len - PickZoneLength), dir, PickZoneLength);
            Visual front = null;
            float best = float.MinValue;
            foreach (Visual load in document.FindLoads(zone)) {
                if (load == null || !load.PhysicsEnabled) continue;
                float along = Dot(load.WorldLocation - start, dir);
                if (along > best) { best = along; front = load; }
            }
            if (front == null || best < len - PickMaxFromEnd) return null;
            return front;
        }

        // True when the start of the drop conveyor is free.
        bool DropZoneClear(Visual conv) {
            var zone = BeltZone(conv, conv.WorldLocation, BeltDir(conv), DropZoneLength);
            foreach (Visual load in document.FindLoads(zone)) {
                if (load != null) return false;
            }
            return true;
        }

        [Auto] void OnReset(Visual sender) {
            BoxesMoved.Value = 0;
            PalletsMoved.Value = 0;
            InboundMoved.Value = 0;
            EmptiesStacked.Value = 0;
            OutboundMoved.Value = 0;
            Status.Value = "Reset";
            var truck = Truck();
            if (truck == null) return;
            truck.CancelAnimators();
            var lift = Lift(truck);
            if (lift != null) lift.CancelAnimators();
            var conv = document.FindVisual(PickConveyor.Value);
            var loadPlace = LoadPlace(truck);
            if (loadPlace == null) return;
            Vector3 parkPos; float parkYaw;
            if (ParkSpot(out parkPos, out parkYaw)) {
                truck.WorldLocation = new Vector3(parkPos.X, truck.WorldLocation.Y, parkPos.Z);
                truck.WorldRotationDegrees = new Vector3(0f, parkYaw, 0f);
                return;
            }
            if (conv == null) return;
            // Park at the pick station's turning point, facing the pick conveyor.
            var s = PickStation(conv, Reach(truck, loadPlace), null, truck.WorldLocation.Y);
            truck.WorldLocation = s.Approach;
            truck.WorldRotationDegrees = new Vector3(0f, YawOf(s.Facing), 0f);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var truck = Truck();
            var forkBase = ForkBase(truck);
            var lift = Lift(truck);
            var loadPlace = LoadPlace(truck);
            if (truck == null || forkBase == null || lift == null || loadPlace == null) {
                Status.Value = "Forklift '" + ForkliftName.Value + "' (with ForkLHD/LiftV/LoadPlaceV) not found"; yield break;
            }
            Visual pickConv = null;
            var dropConvs = new List<Visual>();
            if (BoxJob.Value) {
                pickConv = document.FindVisual(PickConveyor.Value);
                if (pickConv == null) { Status.Value = "Conveyor '" + PickConveyor.Value + "' not found"; yield break; }
                foreach (var name in (DropConveyor.Value ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                    var c = document.FindVisual(name.Trim());
                    if (c == null) { Status.Value = "Conveyor '" + name.Trim() + "' not found"; yield break; }
                    dropConvs.Add(c);
                }
                if (dropConvs.Count == 0) { Status.Value = "No DropConveyor set"; yield break; }
            }
            var via = WaypointList();
            int nextDrop = 0;
            double idleTime = 0;
            var palletHosts = new List<string>();
            foreach (var n in (PalletHosts.Value ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) palletHosts.Add(n.Trim());
            var palletVia = ParsePoints(PalletWaypoints.Value);
            var palletSlots = ParsePoints(PalletSlots.Value);

            float truckY = truck.WorldLocation.Y;
            float reach = Reach(truck, loadPlace);
            float forkTopOffset = loadPlace.WorldLocation.Y - lift.WorldLocation.Y;   // fork top relative to the lift origin
            float pickTop = pickConv != null ? pickConv.WorldLocation.Y : 0f;
            float dropTop = dropConvs.Count > 0 ? dropConvs[0].WorldLocation.Y : 0f;

            while (true) {
                // --- A full pallet waiting at a palletizer has priority over boxes ---
                var pj = FindPalletTask(palletHosts, palletSlots);
                if (pj != null) {
                    foreach (var w in PalletJob(truck, forkBase, lift, forkTopOffset, reach, truckY, pj, palletVia)) yield return w;
                    continue;
                }
                // --- Inbound pallets: trailer -> depalletizer line, empty pallet -> stack ---
                var ij = FindInboundTask();
                if (ij != null) {
                    idleTime = 0;
                    foreach (var w in InboundJob(truck, forkBase, lift, forkTopOffset, reach, truckY, ij)) yield return w;
                    continue;
                }
                // --- Outbound pallets: shipping slot -> trailer, when the truck is waiting to be loaded ---
                var oj = FindOutboundTask();
                if (oj != null) {
                    idleTime = 0;
                    foreach (var w in OutboundJob(truck, forkBase, lift, forkTopOffset, reach, truckY, oj)) yield return w;
                    continue;
                }

                // --- Wait for a box at the end of the pick conveyor ---
                Visual box = pickConv != null ? BoxAtEnd(pickConv) : null;
                if (box == null) {
                    Vector3 parkPos; float parkYaw;
                    if (ParkSpot(out parkPos, out parkYaw)) {
                        // A park point is set: stay where the last job ended, go there after IdleParkDelay seconds without a box.
                        if (idleTime >= IdleParkDelay.Value && Len(parkPos - Flat(truck.WorldLocation)) > 0.05f) {
                            Status.Value = "Parking";
                            foreach (var w in GoToPoint(truck, new Vector3(parkPos.X, truckY, parkPos.Z))) yield return w;
                            foreach (var w in TurnTo(truck, parkYaw)) yield return w;
                            continue;
                        }
                        Status.Value = BoxJob.Value ? "Waiting for a box on " + PickConveyor.Value : "Waiting for a pallet job";
                        idleTime += 0.5;
                        yield return Wait.ForSeconds(0.5);
                        continue;
                    }
                    if (pickConv != null) {
                        var home = PickStation(pickConv, reach, null, truckY);
                        if (Len(home.Approach - truck.WorldLocation) > 0.01f) {
                            Status.Value = "Returning to " + PickConveyor.Value;
                            foreach (var w in GoTo(truck, home)) yield return w;
                            continue;
                        }
                    }
                    Status.Value = BoxJob.Value ? "Waiting for a box on " + PickConveyor.Value : "Waiting for a pallet job";
                    yield return Wait.ForSeconds(0.5);
                    continue;
                }

                idleTime = 0;
                // --- Pick ---
                var pick = PickStation(pickConv, reach, box, truckY);
                Status.Value = "Driving to " + box.Name + " on " + PickConveyor.Value;
                foreach (var w in GoTo(truck, pick)) yield return w;
                foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickTop - Clearance)) yield return w;
                Status.Value = "Picking " + box.Name;
                foreach (var w in Drive(truck, pick.Stop, DockingSpeed.Value)) yield return w;
                box.PhysicsEnabled = false;
                foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickTop)) yield return w;
                box.Reparent(loadPlace);
                foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, Math.Max(pickTop, dropTop) + LiftUp)) yield return w;
                foreach (var w in Drive(truck, pick.Approach, DockingSpeed.Value)) yield return w;

                // --- Carry and drop ---
                // Next conveyor in turn; if it is full, the first free one of the others.
                int di = nextDrop % dropConvs.Count;
                if (!DropZoneClear(dropConvs[di])) {
                    for (int k = 1; k < dropConvs.Count; k++) {
                        int c = (nextDrop + k) % dropConvs.Count;
                        if (DropZoneClear(dropConvs[c])) { di = c; break; }
                    }
                }
                nextDrop = di + 1;
                var dropConv = dropConvs[di];
                var drop = DropStation(dropConv, reach, truckY);
                Status.Value = "Carrying " + box.Name + " to " + dropConv.Name;
                foreach (var p in via) foreach (var w in GoToPoint(truck, p)) yield return w;
                foreach (var w in GoTo(truck, drop)) yield return w;
                while (!DropZoneClear(dropConv)) {
                    Status.Value = "Waiting for space on " + dropConv.Name;
                    yield return Wait.ForSeconds(0.5);
                }
                Status.Value = "Dropping " + box.Name + " on " + dropConv.Name;
                foreach (var w in Drive(truck, drop.Stop, DockingSpeed.Value)) yield return w;
                box.Reparent(document.Scene);
                double tBox = box.MoveTo(new Vector3(drop.Load.X, dropTop + BoxHalfHeight, drop.Load.Z), 0.2);
                double tLift = StartForkTop(forkBase, lift, forkTopOffset, dropTop - Clearance);
                yield return Wait.ForSeconds(Math.Max(Math.Max(tBox, tLift), 0.01));
                box.PhysicsEnabled = true;     // the belt takes it from here
                foreach (var w in Drive(truck, drop.Approach, DockingSpeed.Value)) yield return w;
                for (int i = via.Count - 1; i >= 0; i--) foreach (var w in GoToPoint(truck, via[i])) yield return w;
                BoxesMoved.Value = BoxesMoved.Value + 1;
            }
        }

        // ---- pallet job: full pallet from a palletizer to a free slot in the warehouse ----
        class PalletTask { public Visual Host; public Visual Pallet; public Vector3 Slot; }

        static List<Vector3> ParsePoints(string text) {
            var list = new List<Vector3>();
            if (string.IsNullOrEmpty(text)) return list;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) {
                var xz = part.Split(',');
                float x, z;
                if (xz.Length == 2 &&
                    float.TryParse(xz[0].Trim(), System.Globalization.NumberStyles.Float, ci, out x) &&
                    float.TryParse(xz[1].Trim(), System.Globalization.NumberStyles.Float, ci, out z))
                    list.Add(new Vector3(x, 0f, z));
            }
            return list;
        }

        bool SlotFree(Vector3 c) {
            var zone = BBox.FromPoints(new[] { new Vector3(c.X - 0.75f, 0.02f, c.Z - 0.5f), new Vector3(c.X + 0.75f, 0.9f, c.Z + 0.5f) });
            foreach (Visual l in document.FindLoads(zone)) { if (l != null) return false; }
            return true;
        }

        PalletTask FindPalletTask(List<string> hosts, List<Vector3> slots) {
            foreach (var hn in hosts) {
                var host = document.FindVisual(hn);
                if (host == null) continue;
                bool ready = false;
                try { ready = Convert.ToBoolean(host.GetProperty("PalletReady")); } catch (Exception) { }
                if (!ready) continue;
                var pallet = document.FindVisual(Convert.ToString(host.GetProperty("CurrentPallet")));
                if (pallet == null) continue;
                foreach (var s in slots) {
                    if (SlotFree(s)) return new PalletTask { Host = host, Pallet = pallet, Slot = s };
                }
            }
            return null;
        }

        Station PalletStation(Vector3 load, Vector3 facing, float reach, float truckY) {
            var s = new Station();
            s.Load = load;
            s.Facing = facing;
            s.Stop = Flat(load) - facing * reach + new Vector3(0f, truckY, 0f);
            s.Approach = s.Stop - facing * (float)Standoff.Value;
            return s;
        }

        IEnumerable PalletJob(Visual truck, Visual forkBase, Visual lift, float forkTopOffset, float reach, float truckY, PalletTask t, List<Vector3> via) {
            var facingList = ParsePoints(PalletFacing.Value);
            var facing = facingList.Count > 0 ? Unit(facingList[0]) : new Vector3(0f, 0f, -1f);
            var pallet = t.Pallet;
            var loadPlace = LoadPlace(truck);
            float palletY = pallet.WorldLocation.Y;
            var pick = PalletStation(pallet.WorldLocation, facing, reach, truckY);

            Status.Value = "Driving to " + pallet.Name;
            for (int i = via.Count - 1; i >= 0; i--) foreach (var w in GoToPoint(truck, via[i])) yield return w;
            foreach (var w in GoTo(truck, pick)) yield return w;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, PalletSlideTop)) yield return w;
            Status.Value = "Picking " + pallet.Name;
            foreach (var w in Drive(truck, pick.Stop, DockingSpeed.Value)) yield return w;
            pallet.PhysicsEnabled = false;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, PalletPocketTop)) yield return w;
            pallet.Reparent(loadPlace);
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, PalletCarryTop)) yield return w;
            foreach (var w in Drive(truck, pick.Approach, DockingSpeed.Value)) yield return w;

            Status.Value = "Carrying " + pallet.Name + " to the warehouse";
            foreach (var p in via) foreach (var w in GoToPoint(truck, p)) yield return w;
            var drop = PalletStation(new Vector3(t.Slot.X, palletY, t.Slot.Z), facing, reach, truckY);
            foreach (var w in GoTo(truck, drop)) yield return w;
            Status.Value = "Setting down " + pallet.Name;
            foreach (var w in Drive(truck, drop.Stop, DockingSpeed.Value)) yield return w;
            pallet.Reparent(document.Scene);
            pallet.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
            double tPallet = pallet.MoveTo(new Vector3(t.Slot.X, palletY, t.Slot.Z), 0.2);
            double tLift = StartForkTop(forkBase, lift, forkTopOffset, PalletSlideTop);
            yield return Wait.ForSeconds(Math.Max(Math.Max(tPallet, tLift), 0.01));
            pallet.PhysicsEnabled = true;
            foreach (var w in Drive(truck, drop.Approach, DockingSpeed.Value)) yield return w;
            if (via.Count > 0) foreach (var w in GoToPoint(truck, via[via.Count - 1])) yield return w;
            PalletsMoved.Value = PalletsMoved.Value + 1;
        }
        // ---- inbound pallets: full pallet from the trailer to the depalletizer line, empty pallet to the stack ----
        class InboundTask { public int Kind; public Visual Pallet; public Vector3 Drop; }

        static Vector3 FacingOf(string text, Vector3 fallback) {
            var l = ParsePoints(text);
            return l.Count > 0 ? Unit(l[0]) : fallback;
        }

        InboundTask FindInboundTask() {
            if (string.IsNullOrEmpty(InboundTrailer.Value)) return null;
            var host = document.FindVisual(DepalHost.Value);
            if (host == null) return null;
            bool empty = false;
            string cur = "";
            string spotText = "";
            try {
                empty = Convert.ToBoolean(host.GetProperty("PalletEmpty"));
                cur = Convert.ToString(host.GetProperty("CurrentPallet"));
                spotText = Convert.ToString(host.GetProperty("PalletSpot"));
            } catch (Exception) { return null; }
            var spots = ParsePoints(spotText);
            if (spots.Count == 0) return null;
            var spot = spots[0];

            // 1. An empty pallet at the depalletizer goes to the stack.
            var stack = ParsePoints(StackSpot.Value);
            if (empty && !string.IsNullOrEmpty(cur) && stack.Count > 0 && EmptiesStacked.Value < StackMax.Value) {
                var ep = document.FindVisual(cur);
                if (ep != null) {
                    float y = PalletHalf + EmptiesStacked.Value * 0.144f;
                    return new InboundTask { Kind = 2, Pallet = ep, Drop = new Vector3(stack[0].X, y, stack[0].Z) };
                }
            }
            // 2. A place is free at the back of the pallet line: bring the next full pallet from the rear of the trailer.
            {
                bool busy = false;
                string dirText = "-1,0";
                int slots = 1;
                float pitch = 1.35f, lineH = 0f;
                try {
                    busy = Convert.ToBoolean(host.GetProperty("LineBusy"));
                    dirText = Convert.ToString(host.GetProperty("LineDirection"));
                    slots = Convert.ToInt32(host.GetProperty("LineSlots"));
                    pitch = Convert.ToSingle(host.GetProperty("LinePitch"));
                    lineH = Convert.ToSingle(host.GetProperty("LineHeight"));
                } catch (Exception) { }
                if (busy) return null;
                var away = FacingOf(dirText, new Vector3(-1f, 0f, 0f));
                var trailer = document.FindVisual(InboundTrailer.Value);
                var truckHost = document.FindVisual(InboundTruckHost.Value);
                if (trailer == null || truckHost == null) return null;
                bool parked = false;
                try { parked = Convert.ToBoolean(truckHost.GetProperty("Parked")); } catch (Exception) { }
                if (!parked) return null;
                // New pallets go only on the far end of the line (the end next to the trucks); that place must be free.
                int free = slots - 1;
                for (int i = 1; i <= 60; i++) {
                    var q = document.FindVisual(InboundPrefix.Value + i);
                    if (q == null || (q.Parent != null && q.Parent.Name == trailer.Name)) continue;
                    float rx = q.WorldLocation.X - spot.X, rz = q.WorldLocation.Z - spot.Z;
                    float along = rx * away.X + rz * away.Z;
                    float lat = Math.Abs(rx * away.Z - rz * away.X);
                    if (lat > 0.8f || Math.Abs(along - pitch * free) > 0.8f) continue;
                    return null;
                }
                var back = Neg(FacingOf(InboundFacing.Value, new Vector3(-1f, 0f, 0f)));
                Visual best = null;
                float bestDot = float.MinValue;
                for (int i = 1; i <= 60; i++) {
                    var p = document.FindVisual(InboundPrefix.Value + i);
                    if (p == null || p.Parent == null || p.Parent.Name != trailer.Name) continue;
                    float d = Dot(p.WorldLocation, back);
                    if (d > bestDot) { bestDot = d; best = p; }
                }
                if (best != null) return new InboundTask { Kind = 1, Pallet = best, Drop = new Vector3(spot.X + away.X * pitch * free, PalletHalf + lineH, spot.Z + away.Z * pitch * free) };
            }
            return null;
        }

        IEnumerable InboundJob(Visual truck, Visual forkBase, Visual lift, float forkTopOffset, float reach, float truckY, InboundTask t) {
            var pallet = t.Pallet;
            var loadPlace = LoadPlace(truck);
            bool fromTrailer = t.Kind == 1;
            var pickFacing = fromTrailer ? FacingOf(InboundFacing.Value, new Vector3(-1f, 0f, 0f)) : FacingOf(DepalFacing.Value, new Vector3(0f, 0f, -1f));
            var dropFacing = fromTrailer ? FacingOf(DepalFacing.Value, new Vector3(0f, 0f, -1f)) : FacingOf(StackFacing.Value, new Vector3(1f, 0f, 0f));
            var via = fromTrailer ? ParsePoints(InboundWaypoints.Value) : new List<Vector3>();
            float pickBottom = pallet.WorldLocation.Y - PalletHalf;
            float dropBottom = t.Drop.Y - PalletHalf;
            var pick = PalletStation(pallet.WorldLocation, pickFacing, reach, truckY);

            Status.Value = "Driving to " + pallet.Name;
            foreach (var w in GoTo(truck, pick)) yield return w;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletSlideTop)) yield return w;
            Status.Value = "Picking " + pallet.Name;
            foreach (var w in Drive(truck, pick.Stop, DockingSpeed.Value)) yield return w;
            pallet.PhysicsEnabled = false;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletPocketTop)) yield return w;
            pallet.Reparent(loadPlace);
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletCarryTop)) yield return w;
            foreach (var w in Drive(truck, pick.Approach, DockingSpeed.Value)) yield return w;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, dropBottom + PalletCarryTop)) yield return w;

            Status.Value = fromTrailer ? "Carrying " + pallet.Name + " to the pallet line" : "Carrying " + pallet.Name + " to the empty stack";
            foreach (var p in via) foreach (var w in GoToPoint(truck, p)) yield return w;
            var drop = PalletStation(t.Drop, dropFacing, reach, truckY);
            foreach (var w in GoTo(truck, drop)) yield return w;
            Status.Value = "Setting down " + pallet.Name;
            foreach (var w in Drive(truck, drop.Stop, DockingSpeed.Value)) yield return w;
            pallet.Reparent(document.Scene);
            float yaw = Math.Abs(dropFacing.X) > Math.Abs(dropFacing.Z) ? 90f : 0f;
            pallet.WorldRotationDegrees = new Vector3(0f, yaw, 0f);
            double tPallet = pallet.MoveTo(t.Drop, 0.2);
            double tLift = StartForkTop(forkBase, lift, forkTopOffset, dropBottom + PalletSlideTop);
            yield return Wait.ForSeconds(Math.Max(Math.Max(tPallet, tLift), 0.01));
            pallet.PhysicsEnabled = true;
            foreach (var w in Drive(truck, drop.Approach, DockingSpeed.Value)) yield return w;
            if (fromTrailer) InboundMoved.Value = InboundMoved.Value + 1; else EmptiesStacked.Value = EmptiesStacked.Value + 1;
        }

        // ---- outbound pallets: from a shipping slot onto the trailer ----
        class OutboundTask { public Visual Pallet; public Visual Trailer; public Vector3 Drop; }

        OutboundTask FindOutboundTask() {
            if (string.IsNullOrEmpty(InboundTrailer.Value)) return null;
            var slots = ParsePoints(ShipSlots.Value);
            if (slots.Count == 0) return null;
            var trailer = document.FindVisual(InboundTrailer.Value);
            var truckHost = document.FindVisual(InboundTruckHost.Value);
            if (trailer == null || truckHost == null) return null;
            bool loading = false;
            string next = "";
            try {
                loading = Convert.ToBoolean(truckHost.GetProperty("Loading"));
                next = Convert.ToString(truckHost.GetProperty("OutboundNext"));
            } catch (Exception) { return null; }
            if (!loading || string.IsNullOrEmpty(next)) return null;
            var xyz = next.Split(',');
            float dx, dy, dz;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var ns = System.Globalization.NumberStyles.Float;
            if (xyz.Length != 3 || !float.TryParse(xyz[0], ns, ci, out dx) || !float.TryParse(xyz[1], ns, ci, out dy) || !float.TryParse(xyz[2], ns, ci, out dz)) return null;
            foreach (var s in slots) {
                var zone = BBox.FromPoints(new[] { new Vector3(s.X - 0.75f, 0.02f, s.Z - 0.6f), new Vector3(s.X + 0.75f, 0.5f, s.Z + 0.6f) });
                foreach (Visual l in document.FindLoads(zone)) {
                    if (l == null || l.Name == null || !l.Name.StartsWith("Pallet")) continue;
                    if (l.Parent != null && l.Parent.Name == trailer.Name) continue;
                    return new OutboundTask { Pallet = l, Trailer = trailer, Drop = new Vector3(dx, dy, dz) };
                }
            }
            return null;
        }

        IEnumerable OutboundJob(Visual truck, Visual forkBase, Visual lift, float forkTopOffset, float reach, float truckY, OutboundTask t) {
            var pallet = t.Pallet;
            var loadPlace = LoadPlace(truck);
            var pickFacing = FacingOf(ShipFacing.Value, new Vector3(0f, 0f, -1f));
            var dropFacing = FacingOf(OutboundFacing.Value, new Vector3(-1f, 0f, 0f));
            float pickBottom = pallet.WorldLocation.Y - PalletHalf;
            float dropBottom = t.Drop.Y - PalletHalf;
            var pick = PalletStation(pallet.WorldLocation, pickFacing, reach, truckY);

            Status.Value = "Driving to " + pallet.Name + " (shipping)";
            foreach (var w in GoTo(truck, pick)) yield return w;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletSlideTop)) yield return w;
            Status.Value = "Picking " + pallet.Name;
            foreach (var w in Drive(truck, pick.Stop, DockingSpeed.Value)) yield return w;
            pallet.PhysicsEnabled = false;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletPocketTop)) yield return w;
            pallet.Reparent(loadPlace);
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, pickBottom + PalletCarryTop)) yield return w;
            foreach (var w in Drive(truck, pick.Approach, DockingSpeed.Value)) yield return w;
            foreach (var w in ForkTopTo(forkBase, lift, forkTopOffset, dropBottom + PalletCarryTop)) yield return w;

            Status.Value = "Carrying " + pallet.Name + " to the trailer";
            var drop = PalletStation(t.Drop, dropFacing, reach, truckY);
            foreach (var w in GoTo(truck, drop)) yield return w;
            Status.Value = "Loading " + pallet.Name;
            foreach (var w in Drive(truck, drop.Stop, DockingSpeed.Value)) yield return w;
            pallet.Reparent(document.Scene);
            float yaw = Math.Abs(dropFacing.X) > Math.Abs(dropFacing.Z) ? 90f : 0f;
            pallet.WorldRotationDegrees = new Vector3(0f, yaw, 0f);
            double tPallet = pallet.MoveTo(t.Drop, 0.2);
            double tLift = StartForkTop(forkBase, lift, forkTopOffset, dropBottom + PalletSlideTop);
            yield return Wait.ForSeconds(Math.Max(Math.Max(tPallet, tLift), 0.01));
            pallet.Reparent(t.Trailer);          // rides with the trailer from now on (physics stays off)
            foreach (var w in Drive(truck, drop.Approach, DockingSpeed.Value)) yield return w;
            OutboundMoved.Value = OutboundMoved.Value + 1;
        }


        // Drive (turning on the spot first) to the station's turning point, then face the station.
        IEnumerable GoTo(Visual truck, Station s) {
            var d = Flat(s.Approach - truck.WorldLocation);
            if (Len(d) > 0.01f) {
                foreach (var w in TurnTo(truck, YawOf(d))) yield return w;
                foreach (var w in Drive(truck, s.Approach, TravelSpeed.Value)) yield return w;
            }
            foreach (var w in TurnTo(truck, YawOf(s.Facing))) yield return w;
        }

        // Turn towards p and drive there (a way point).
        IEnumerable GoToPoint(Visual truck, Vector3 p) {
            var d = Flat(p - truck.WorldLocation);
            if (Len(d) < 0.01f) yield break;
            foreach (var w in TurnTo(truck, YawOf(d))) yield return w;
            foreach (var w in Drive(truck, p, TravelSpeed.Value)) yield return w;
        }

        // Straight move (forwards or backwards) to p, keeping the heading.
        IEnumerable Drive(Visual truck, Vector3 p, double speed) {
            var target = new Vector3(p.X, truck.WorldLocation.Y, p.Z);
            if (Len(target - truck.WorldLocation) < 0.001f) yield break;
            double t = truck.MoveTo(target, speed, Acceleration.Value, Acceleration.Value);
            yield return Wait.ForSeconds(Math.Max(t, 0.01));
        }

        // Turn on the spot to yaw (degrees), the short way round.
        IEnumerable TurnTo(Visual truck, float yaw) {
            float start = YawOf(truck.TransformToWorldNormal(new Vector3(1f, 0f, 0f)));
            float diff = Wrap(yaw - start);
            if (Math.Abs(diff) < 0.5f) { truck.WorldRotationDegrees = new Vector3(0f, yaw, 0f); yield break; }
            double turnSpeed = Math.Max(TurnSpeed.Value, 1.0);
            int steps = (int)Math.Ceiling(Math.Abs(diff) / (turnSpeed * TurnStep));
            for (int i = 1; i <= steps; i++) {
                truck.WorldRotationDegrees = new Vector3(0f, start + diff * i / steps, 0f);
                yield return Wait.ForSeconds(TurnStep);
            }
        }

        // Start moving the forks so the fork top ends at forkTopY (world). Returns the move time.
        double StartForkTop(Visual forkBase, Visual lift, float forkTopOffset, float forkTopY) {
            var cur = forkBase.TransformFromWorld(lift.WorldLocation);
            var p = lift.WorldLocation;
            var target = forkBase.TransformFromWorld(new Vector3(p.X, forkTopY - forkTopOffset, p.Z));
            float dy = Math.Abs(target.Y - cur.Y);
            if (dy < 0.0005f) return 0;
            lift.MoveTo(forkBase, new Vector3(cur.X, target.Y, cur.Z), LiftSpeed.Value);
            return dy / LiftSpeed.Value;
        }

        IEnumerable ForkTopTo(Visual forkBase, Visual lift, float forkTopOffset, float forkTopY) {
            double t = StartForkTop(forkBase, lift, forkTopOffset, forkTopY);
            if (t > 0) yield return Wait.ForSeconds(t);
        }
    }
}
