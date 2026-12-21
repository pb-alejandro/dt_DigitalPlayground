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
    /// Drives one AGV around the track loop (a visual guide on the floor):
    ///
    ///          OutfeedConveyor (+Z)
    ///                 |
    ///      (-2, 2) ── Drop (0, 2) ──▶ (2, 2)
    ///      ▲                              │
    ///   curve, centre (-2, 0)    curve, centre (2, 0)   radius 2
    ///      │                              ▼
    ///      (-2,-2) ◀── Pickup (0,-2) ◀── (2,-2)
    ///                 |
    ///          InfeedConveyor (-Z)
    ///
    /// At Pickup the AGV waits for a box at the end of the infeed, slides it onto its deck,
    /// drives the loop to Drop and slides the box onto the outfeed. The outfeed carries it
    /// to the Load Deleter. Conveyor tops and the AGV deck are all at 0.83 m, so the box is
    /// moved sideways with physics off and gets physics back on the outfeed.
    /// </summary>
    [Auto] public class AGVShuttle {
        [Auto] IBuilder app;
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("AGV"), Category("AGV"), Description("Name of the AGV visual to drive")]
        [Auto] SimplePropertyValue<string> AgvName;

        [DefaultValue(1.0), Category("AGV"), Description("Travel speed (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(0.5), Category("AGV"), Description("Acceleration and deceleration (m/s²)")]
        [Auto] SimplePropertyValue<double> Acceleration;

        [DefaultValue(1.0), Category("AGV"), Description("Time to turn 90 degrees (s)")]
        [Auto] SimplePropertyValue<double> TurnTime90;

        [DefaultValue(1.5), Category("AGV"), Description("Time to slide a box on or off the deck (s)")]
        [Auto] SimplePropertyValue<double> TransferTime;

        [DefaultValue(0), Category("AGV"), Description("Boxes put on the outfeed since reset")]
        [Auto] SimplePropertyValue<int> LoadsDelivered;

        [DefaultValue(""), Category("AGV"), Description("What the AGV is doing")]
        [Auto] SimplePropertyValue<string> Status;

        const float FloorY = 0.005f;

        // Where boxes wait at the end of the infeed (infeed end is at z = -2.8).
        static readonly Vector3 PickupZoneMin = new Vector3(-0.35f, 0.85f, -3.5f);
        static readonly Vector3 PickupZoneMax = new Vector3( 0.35f, 1.60f, -2.7f);

        // Where boxes are put on the outfeed (outfeed starts at z = 2.8).
        const float OutfeedDropZ = 3.2f;

        // The route, in driving order (x, z). Index 0 is Pickup, DropIndex is Drop.
        // Straights at z = -2 and z = 2, half circles of radius 2 around (-2, 0) and (2, 0).
        static readonly float[,] Route = {
            {  0.000f, -2.000f },   // 0  Pickup (beside the infeed end)
            { -2.000f, -2.000f },
            { -3.414f, -1.414f },
            { -4.000f,  0.000f },
            { -3.414f,  1.414f },
            { -2.000f,  2.000f },
            {  0.000f,  2.000f },   // 6  Drop (beside the outfeed start)
            {  2.000f,  2.000f },
            {  3.414f,  1.414f },
            {  4.000f,  0.000f },
            {  3.414f, -1.414f },
            {  2.000f, -2.000f },
        };
        const int DropIndex = 6;

        Vector3 Point(int i) { return new Vector3(Route[i, 0], FloorY, Route[i, 1]); }

        Visual Agv() { return document.FindVisual(AgvName.Value); }

        [Auto] void OnReset(Visual sender) {
            LoadsDelivered.Value = 0;
            Status.Value = "Reset";
            var agv = Agv();
            if (agv == null) return;
            agv.CancelAnimators();
            agv.WorldLocation = Point(0);
            agv.WorldRotationDegrees = new Vector3(0f, 180f, 0f);  // facing -X, the driving direction at Pickup
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var agv = Agv();
            if (agv == null) { Status.Value = "AGV '" + AgvName.Value + "' not found"; yield break; }

            int count = Route.GetLength(0);
            while (true) {
                // --- Pickup ---
                Visual box = null;
                while ((box = BoxAtPickup()) == null) {
                    Status.Value = "Waiting at Pickup for a box";
                    yield return Wait.ForSeconds(0.25);
                }
                Status.Value = "Loading " + box.Name;
                box.PhysicsEnabled = false;
                var deck = agv.WorldLocation;
                yield return Slide(box, new Vector3(deck.X, box.WorldLocation.Y, deck.Z), TransferTime.Value);
                box.Reparent(agv);

                // --- Drive to Drop ---
                for (int i = 0; i < DropIndex; i++) {
                    Status.Value = "Carrying " + box.Name + " to Drop";
                    foreach (var w in DriveTo(agv, Point(i + 1))) yield return w;
                }

                // --- Drop ---
                Status.Value = "Unloading " + box.Name;
                box.Reparent(document.Scene);
                var p = box.WorldLocation;
                yield return Slide(box, new Vector3(p.X, p.Y, OutfeedDropZ), TransferTime.Value);
                box.PhysicsEnabled = true;
                LoadsDelivered.Value = LoadsDelivered.Value + 1;

                // --- Drive back to Pickup ---
                for (int i = DropIndex; i < count; i++) {
                    Status.Value = "Returning to Pickup";
                    foreach (var w in DriveTo(agv, Point((i + 1) % count))) yield return w;
                }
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

        // Turn towards the target, then drive to it.
        IEnumerable DriveTo(Visual agv, Vector3 target) {
            var d = target - agv.WorldLocation;
            if (d.Length() < 0.001f) yield break;

            // Yaw 0 faces +X; positive yaw turns clockwise seen from above.
            double targetYaw = Math.Atan2(-d.Z, d.X) * 180.0 / Math.PI;
            double currentYaw = agv.WorldRotationDegrees.Y;
            double delta = targetYaw - currentYaw;
            while (delta > 180.0) delta -= 360.0;
            while (delta < -180.0) delta += 360.0;
            if (Math.Abs(delta) > 1.0) {
                double yaw = (currentYaw + delta) * Math.PI / 180.0;
                double turnTime = TurnTime90.Value * Math.Abs(delta) / 90.0;
                double t = agv.TurnTo(new Vector3(0f, (float)yaw, 0f), Math.Max(turnTime, 0.1));
                yield return Wait.ForSeconds(Math.Max(t, 0.01));
            }

            double moveTime = agv.MoveTo(target, TravelSpeed.Value, Acceleration.Value, Acceleration.Value);
            yield return Wait.ForSeconds(Math.Max(moveTime, 0.01));
        }

        // Move a box to a point in a given time (used for loading and unloading).
        object Slide(Visual box, Vector3 target, double duration) {
            double dist = (target - box.WorldLocation).Length();
            double speed = Math.Max(dist / Math.Max(duration, 0.1), 0.05);
            double t = box.MoveTo(target, speed);
            return Wait.ForSeconds(Math.Max(t, 0.01));
        }
    }
}
