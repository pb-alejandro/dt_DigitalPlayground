#region Namespaces
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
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
    /// Truck arrival. At the start of the run the truck (tractor + trailer) waits ArrivalDelay
    /// seconds, then drives from StartPoint along the road to ParkPoint (x,z in world metres)
    /// and stops there. FacingYaw is the heading of the tractor (degrees): 180 = the tractor
    /// points to -X (away from the bay), so the rig reverses in and the trailer's rear ends up at
    /// the bay. The trailer is kept TrailerOffset metres behind the tractor along its heading.
    /// The motion is scripted: the vehicle library does not work in this model.
    ///
    /// CreatorName is the load creator that stands in for the cargo: it is switched off
    /// (ReleaseEnabled = false) on reset and at the start of the run, and switched on when the
    /// truck has parked. Empty = the creator is not touched. In PalletMode the creator always stays off
    /// and the trailer carries PalletCount full pallets instead.
    /// </summary>
    [Auto] public class TruckController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Truck"), Category("Truck"), Description("Name of the tractor visual")]
        [Auto] SimplePropertyValue<string> TruckName;

        [DefaultValue("Trailer"), Category("Truck"), Description("Name of the trailer visual. Empty = tractor only")]
        [Auto] SimplePropertyValue<string> TrailerName;

        [DefaultValue("BoxCreator"), Category("Truck"), Description("Load creator that starts only when the truck has parked. Empty = not used")]
        [Auto] SimplePropertyValue<string> CreatorName;

        [DefaultValue(-3.056), Category("Truck"), Description("Trailer origin along the tractor's heading, relative to the tractor (m). Negative = behind")]
        [Auto] SimplePropertyValue<double> TrailerOffset;

        [DefaultValue("-38,-5.4"), Category("Truck"), Description("Where the tractor starts, x,z in world metres")]
        [Auto] SimplePropertyValue<string> StartPoint;

        [DefaultValue("-20.94,-5.4"), Category("Truck"), Description("Where the tractor parks (centre of the tractor), x,z in world metres")]
        [Auto] SimplePropertyValue<string> ParkPoint;

        [DefaultValue(180.0), Category("Truck"), Description("Heading of the tractor (degrees). 180 = pointing to -X, so the rig reverses into the bay")]
        [Auto] SimplePropertyValue<double> FacingYaw;

        [DefaultValue(5.0), Category("Truck"), Description("Driving speed (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(2.0), Category("Truck"), Description("Acceleration and braking (m/s2)")]
        [Auto] SimplePropertyValue<double> Acceleration;

        [DefaultValue(0.0), Category("Truck"), Description("Seconds after the run starts before the truck drives in")]
        [Auto] SimplePropertyValue<double> ArrivalDelay;

        [DefaultValue(false), Category("Truck"), Description("True while the truck is parked at the bay")]
        [Auto] SimplePropertyValue<bool> Parked;

        [DefaultValue(""), Category("Truck"), Description("What the truck is doing")]
        [Auto] SimplePropertyValue<string> Status;

        [DefaultValue(true), Category("Pallets"), Description("The truck brings full pallets: the load creator stays off and the trailer is loaded with PalletCount pallets of boxes")]
        [Auto] SimplePropertyValue<bool> PalletMode;

        [DefaultValue(6), Category("Pallets"), Description("Full pallets on the trailer")]
        [Auto] SimplePropertyValue<int> PalletCount;

        [DefaultValue("InboundPalletTemplate"), Category("Pallets"), Description("Hidden empty pallet that is copied for each pallet on the trailer")]
        [Auto] SimplePropertyValue<string> PalletTemplate;

        [DefaultValue("InboundBoxTemplate"), Category("Pallets"), Description("Hidden cardboard box that is copied for each box on a pallet")]
        [Auto] SimplePropertyValue<string> BoxTemplate;

        [DefaultValue(2), Category("Pallets"), Description("Boxes along the pallet's X axis per layer")]
        [Auto] SimplePropertyValue<int> BoxesX;

        [DefaultValue(2), Category("Pallets"), Description("Boxes along the pallet's Z axis per layer")]
        [Auto] SimplePropertyValue<int> BoxesZ;

        [DefaultValue(3), Category("Pallets"), Description("Layers per pallet")]
        [Auto] SimplePropertyValue<int> Layers;

        [DefaultValue(1.254), Category("Pallets"), Description("Height of the trailer deck (m)")]
        [Auto] SimplePropertyValue<double> DeckHeight;

        [DefaultValue(11.94), Category("Pallets"), Description("Distance from the tractor centre back to the rear edge of the trailer (m)")]
        [Auto] SimplePropertyValue<double> RearOffset;

        [DefaultValue(0), Category("Pallets"), Description("Pallets still on the trailer")]
        [Auto] SimplePropertyValue<int> PalletsLeft;

        [DefaultValue(6), Category("Outbound"), Description("Pallets the trailer is loaded with before the truck leaves")]
        [Auto] SimplePropertyValue<int> OutboundCount;

        [DefaultValue(900.0), Category("Outbound"), Description("Seconds the truck waits for its outbound pallets (counted from the moment the inbound pallets are all off) before it leaves with what it has")]
        [Auto] SimplePropertyValue<double> LoadTimeout;

        [DefaultValue("-47,-5.4"), Category("Outbound"), Description("Where the tractor drives to when it leaves, x,z in world metres")]
        [Auto] SimplePropertyValue<string> LeavePoint;

        [DefaultValue(false), Category("Outbound"), Description("True while the trailer is empty of inbound pallets and waiting to be loaded; the dock forklift loads only then")]
        [Auto] SimplePropertyValue<bool> Loading;

        [DefaultValue(""), Category("Outbound"), Description("World position 'x,y,z' where the next outbound pallet goes on the trailer; empty = none")]
        [Auto] SimplePropertyValue<string> OutboundNext;

        [DefaultValue(0), Category("Outbound"), Description("Outbound pallets on the trailer")]
        [Auto] SimplePropertyValue<int> OutboundLoaded;

        [DefaultValue(false), Category("Outbound"), Description("True after the truck has left with its outbound pallets")]
        [Auto] SimplePropertyValue<bool> Departed;


        const float PalletHalfHeight = 0.0719f;
        const float BoxSize = 0.4f;
        const float BoxGap = 0.02f;
        const float RowPitch = 0.85f;      // pallet depth 0.8 + gap
        const float RearMargin = 0.55f;    // rear edge to the centre of the first pallet row
        const float ColOffset = 0.62f;     // pallet centre from the trailer centre line (pallet is 1.2 m across)

        readonly List<Visual> pallets = new List<Visual>();
        int boxSeq = 0;

        static bool TryPoint(string text, out float x, out float z) {
            x = 0f; z = 0f;
            var parts = (text ?? "").Split(',');
            if (parts.Length != 2) return false;
            return float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                && float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        }

        // Unit vector the tractor points along for a yaw (local +X; see the ForkliftController).
        static Vector3 Forward(double yawDeg) {
            double r = yawDeg * Math.PI / 180.0;
            return new Vector3((float)Math.Cos(r), 0f, (float)(-Math.Sin(r)));
        }

        // Where the trailer origin goes when the tractor is at (x, z).
        Vector3 TrailerSpot(float x, float z, float y) {
            var f = Forward(FacingYaw.Value);
            float o = (float)TrailerOffset.Value;
            return new Vector3(x + f.X * o, y, z + f.Z * o);
        }

        Visual Trailer() {
            return string.IsNullOrEmpty(TrailerName.Value) ? null : document.FindVisual(TrailerName.Value);
        }

        // Switch the load creator on or off (it stands in for the truck's cargo).
        void SetCreator(bool on) {
            if (PalletMode.Value) on = false;   // pallet mode: no loose boxes, the cargo is on the trailer
            if (string.IsNullOrEmpty(CreatorName.Value)) return;
            var creator = document.FindVisual(CreatorName.Value);
            if (creator != null) creator.SetProperty("ReleaseEnabled", on);
        }

        // World position of pallet slot 'index' on the deck for a tractor standing at (tx, tz).
        // Slots fill from the rear edge: two pallets side by side per row, rows going forward.
        Vector3 SlotPos(float tx, float tz, int index) {
            var f = Forward(FacingYaw.Value);
            var lat = new Vector3(-f.Z, 0f, f.X);
            float back = (float)RearOffset.Value - RearMargin - (index / 2) * RowPitch;
            float side = (index % 2 == 0 ? -1f : 1f) * ColOffset;
            float y = (float)DeckHeight.Value + PalletHalfHeight;
            return new Vector3(tx - f.X * back + lat.X * side, y, tz - f.Z * back + lat.Z * side);
        }

        // Full pallets on the trailer: PalletCount copies of the template pallet, each with its boxes.
        // They are children of the trailer, so they ride with it. Everything is deleted on reset.
        bool SpawnPallets(Visual trailer, float tx, float tz) {
            pallets.Clear();
            slotOf = null;
            var pt = document.FindVisual(PalletTemplate.Value);
            var bt = document.FindVisual(BoxTemplate.Value);
            if (pt == null || bt == null) { Status.Value = "Template '" + PalletTemplate.Value + "' or '" + BoxTemplate.Value + "' not found"; return false; }
            int bx = Math.Max(1, BoxesX.Value), bz = Math.Max(1, BoxesZ.Value), layers = Math.Max(1, Layers.Value);
            float pitch = BoxSize + BoxGap;
            for (int i = 0; i < PalletCount.Value; i++) {
                var p = pt.Clone();
                document.AddVisual(p);
                p.Name = "InPallet" + (i + 1);
                p.SetProperty("Visible", true);
                p.SetProperty("DeleteOnReset", true);
                p.PhysicsEnabled = false;
                p.WorldRotationDegrees = new Vector3(0f, (float)FacingYaw.Value + 90f, 0f);
                var c = SlotPos(tx, tz, i);
                p.WorldLocation = c;
                p.Reparent(trailer);
                for (int k = 0; k < bx * bz * layers; k++) {
                    int layer = k / (bx * bz), idx = k % (bx * bz);
                    int ix = idx % bx, iz = idx / bx;
                    float dx = (ix - (bx - 1) / 2f) * pitch, dz = (iz - (bz - 1) / 2f) * pitch;
                    var b = bt.Clone();
                    document.AddVisual(b);
                    boxSeq++;
                    b.Name = "CardboardBox_in" + boxSeq;
                    b.SetProperty("Visible", true);
                    b.SetProperty("DeleteOnReset", true);
                    b.PhysicsEnabled = false;
                    b.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
                    b.WorldLocation = new Vector3(c.X + dx, c.Y + PalletHalfHeight + BoxSize / 2f + layer * BoxSize + 0.005f, c.Z + dz);
                    b.Reparent(p);
                }
                pallets.Add(p);
            }
            PalletsLeft.Value = pallets.Count;
            return true;
        }

        bool OnTrailer(Visual p, Visual trailer) {
            return p != null && p.Parent != null && p.Parent.Name == trailer.Name;
        }

        // Keep the rear row full: a pallet takes the free slot nearest the rear when one opens up.
        IEnumerable AdvancePallets(Visual trailer, float px, float pz) {
            int n = pallets.Count;
            var slotOf = new int[n];
            for (int i = 0; i < n; i++) slotOf[i] = i;
            while (true) {
                var occupied = new bool[n];
                int left = 0;
                for (int i = 0; i < n; i++) if (OnTrailer(pallets[i], trailer)) { occupied[slotOf[i]] = true; left++; }
                PalletsLeft.Value = left;
                for (int s = 0; s < n; s++) {
                    if (occupied[s]) continue;
                    int best = -1;
                    for (int i = 0; i < n; i++)
                        if (OnTrailer(pallets[i], trailer) && slotOf[i] > s && (best < 0 || slotOf[i] < slotOf[best])) best = i;
                    if (best < 0) break;
                    occupied[slotOf[best]] = false;
                    slotOf[best] = s;
                    occupied[s] = true;
                    pallets[best].MoveTo(SlotPos(px, pz, s), 0.5);
                }
                yield return Wait.ForSeconds(2.0);
            }
        }

        // Outbound pallets on the trailer: children that are not the inbound pallets (those are called InPallet..).
        int CountOutbound(Visual trailer) {
            int n = 0;
            foreach (Visual c in trailer.ChildrenAsList())
                if (c != null && c.Name != null && c.Name.StartsWith("Pallet")) n++;
            return n;
        }

        // Outbound pallets are loaded from the front of the trailer to the rear (rows 2, 1, 0).
        static readonly int[] OutboundOrder = { 4, 5, 2, 3, 0, 1 };

        // Put the rig at the start of the road with its heading.
        bool PlaceAtStart(Visual truck) {
            float x, z;
            if (!TryPoint(StartPoint.Value, out x, out z)) { Status.Value = "StartPoint must be x,z"; return false; }
            var rot = new Vector3(0f, (float)FacingYaw.Value, 0f);
            float y = truck.WorldLocation.Y;
            truck.WorldLocation = new Vector3(x, y, z);
            truck.WorldRotationDegrees = rot;
            var trailer = Trailer();
            if (trailer != null) {
                trailer.WorldLocation = TrailerSpot(x, z, trailer.WorldLocation.Y);
                trailer.WorldRotationDegrees = rot;
            }
            return true;
        }

        [Auto] void OnReset(Visual sender) {
            Parked.Value = false;
            Loading.Value = false;
            Departed.Value = false;
            OutboundNext.Value = "";
            OutboundLoaded.Value = 0;
            Status.Value = "Reset";
            SetCreator(false);
            var tr = Trailer();
            if (tr != null) {
                // Shipped pallets (the palletizers' own) go back to the scene before the trailer is moved.
                foreach (Visual c in tr.ChildrenAsList())
                    if (c != null && c.Name != null && c.Name.StartsWith("Pallet")) c.Reparent(document.Scene);
            }
            var truck = document.FindVisual(TruckName.Value);
            if (truck != null) PlaceAtStart(truck);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            // No cargo until the truck has parked. On any set-up error the creator is released again
            // so a wrong name here never leaves the factory without boxes.
            SetCreator(false);
            var truck = document.FindVisual(TruckName.Value);
            if (truck == null) { Status.Value = "Truck '" + TruckName.Value + "' not found"; SetCreator(true); yield break; }
            if (!string.IsNullOrEmpty(TrailerName.Value) && Trailer() == null) { Status.Value = "Trailer '" + TrailerName.Value + "' not found"; SetCreator(true); yield break; }
            float px, pz;
            if (!TryPoint(ParkPoint.Value, out px, out pz)) { Status.Value = "ParkPoint must be x,z"; SetCreator(true); yield break; }
            if (!PlaceAtStart(truck)) { SetCreator(true); yield break; }
            Parked.Value = false;
            PalletsLeft.Value = 0;
            if (PalletMode.Value && Trailer() != null) {
                float sx, sz;
                TryPoint(StartPoint.Value, out sx, out sz);
                if (!SpawnPallets(Trailer(), sx, sz)) yield break;
            }

            if (ArrivalDelay.Value > 0.0) {
                Status.Value = "Waiting to arrive";
                yield return Wait.ForSeconds(ArrivalDelay.Value);
            }

            Status.Value = "Reversing into the bay";
            double speed = Math.Max(TravelSpeed.Value, 0.1);
            double acc = Math.Max(Acceleration.Value, 0.1);
            var truckTarget = new Vector3(px, truck.WorldLocation.Y, pz);
            double t = truck.MoveTo(truckTarget, speed, acc, acc);
            var trailer = Trailer();
            if (trailer != null) {
                double t2 = trailer.MoveTo(TrailerSpot(px, pz, trailer.WorldLocation.Y), speed, acc, acc);
                if (t2 > t) t = t2;
            }
            yield return Wait.ForSeconds(Math.Max(t, 0.01));

            Parked.Value = true;
            Status.Value = "Parked at the bay";
            SetCreator(true);
            if (PalletMode.Value && trailer != null && pallets.Count > 0) {
                foreach (var w in RunBay(truck, trailer, px, pz)) yield return w;
            }
        }

        // While parked: keep the rear row full, then (all inbound pallets off) load the outbound pallets and leave.
        IEnumerable RunBay(Visual truck, Visual trailer, float px, float pz) {
            double waited = 0;
            bool inboundDone = false;
            int tick = 0;
            while (true) {
                if (tick % 8 == 0) AdvanceOnce(trailer, px, pz);
                tick++;
                int left = 0;
                for (int i = 0; i < pallets.Count; i++) if (OnTrailer(pallets[i], trailer)) left++;
                PalletsLeft.Value = left;
                int loaded = CountOutbound(trailer);
                OutboundLoaded.Value = loaded;
                if (left == 0 && !inboundDone) { inboundDone = true; Status.Value = "Unloaded, waiting for outbound pallets"; }
                if (inboundDone) {
                    Loading.Value = loaded < OutboundCount.Value;
                    OutboundNext.Value = "";
                    if (loaded < OutboundCount.Value && loaded < OutboundOrder.Length) {
                        var sp = SlotPos(px, pz, OutboundOrder[loaded]);
                        OutboundNext.Value = sp.X.ToString("0.###", CultureInfo.InvariantCulture) + "," + sp.Y.ToString("0.###", CultureInfo.InvariantCulture) + "," + sp.Z.ToString("0.###", CultureInfo.InvariantCulture);
                    }
                    waited += 0.25;
                    if (loaded >= OutboundCount.Value || waited >= LoadTimeout.Value) break;
                }
                yield return Wait.ForSeconds(0.25);
            }
            // Leave: the pallets on the trailer ride along.
            Loading.Value = false;
            OutboundNext.Value = "";
            Status.Value = "Leaving with " + OutboundLoaded.Value + " pallets";
            float lx, lz;
            if (!TryPoint(LeavePoint.Value, out lx, out lz)) yield break;
            double speed = Math.Max(TravelSpeed.Value, 0.1);
            double acc = Math.Max(Acceleration.Value, 0.1);
            double t = truck.MoveTo(new Vector3(lx, truck.WorldLocation.Y, lz), speed, acc, acc);
            double t2 = trailer.MoveTo(TrailerSpot(lx, lz, trailer.WorldLocation.Y), speed, acc, acc);
            if (t2 > t) t = t2;
            Parked.Value = false;
            yield return Wait.ForSeconds(Math.Max(t, 0.01));
            Departed.Value = true;
            Status.Value = "Departed";
        }

        // One pass of the old rear-row advance.
        void AdvanceOnce(Visual trailer, float px, float pz) {
            int n = pallets.Count;
            if (slotOf == null || slotOf.Length != n) { slotOf = new int[n]; for (int i = 0; i < n; i++) slotOf[i] = i; }
            var occupied = new bool[n];
            for (int i = 0; i < n; i++) if (OnTrailer(pallets[i], trailer)) occupied[slotOf[i]] = true;
            for (int s = 0; s < n; s++) {
                if (occupied[s]) continue;
                int best = -1;
                for (int i = 0; i < n; i++)
                    if (OnTrailer(pallets[i], trailer) && slotOf[i] > s && (best < 0 || slotOf[i] < slotOf[best])) best = i;
                if (best < 0) break;
                occupied[slotOf[best]] = false;
                slotOf[best] = s;
                occupied[s] = true;
                pallets[best].MoveTo(SlotPos(px, pz, s), 0.5);
            }
        }
        int[] slotOf;
    }
}
