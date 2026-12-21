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
    /// Vehicle shuttle on a one-way loop shared by several vehicles:
    ///
    ///   WestNorth (-2.5, 2.5) ◀── Drop (0, 2.5) ◀── EastNorth (2.5, 2.5)
    ///        │                                          ▲
    ///        ▼                                          │
    ///   WestSouth (-2.5,-2.5) ──▶ Pickup (0,-2.5) ──▶ EastSouth (2.5,-2.5)
    ///
    /// At Pickup the vehicle takes the front box of the infeed queue (ConveyorQueue.FrontBox),
    /// at Drop it puts the box on the outfeed. Before moving to the next point a vehicle must
    /// reserve it (ConveyorQueue.TryReserve), so vehicles never share a point or a stretch.
    /// The same script is used for every vehicle; settings are per vehicle.
    /// </summary>
    [Auto] public class AGVShuttle {
        [Auto] IBuilder app;
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("AGV"), Category("Vehicle")]
        [Auto] SimplePropertyValue<string> AgvName;

        [DefaultValue("Pickup"), Category("Vehicle"), Description("Loop point where the vehicle starts: Pickup, EastSouth, EastNorth, Drop, WestNorth or WestSouth")]
        [Auto] SimplePropertyValue<string> StartPoint;

        [DefaultValue(0.83), Category("Vehicle"), Description("Height of the vehicle deck top (m)")]
        [Auto] SimplePropertyValue<double> DeckHeight;

        [DefaultValue(0.0), Category("Vehicle"), Description("Extra distance kept from the conveyors at Pickup/Drop (m)")]
        [Auto] SimplePropertyValue<double> DockClearance;

        [DefaultValue(1.2), Category("Vehicle")]
        [Auto] SimplePropertyValue<double> TravelSpeed;      // m/s

        [DefaultValue(0.6), Category("Vehicle")]
        [Auto] SimplePropertyValue<double> Acceleration;     // m/s^2

        [DefaultValue(1.5), Category("Vehicle")]
        [Auto] SimplePropertyValue<double> TurnDuration;     // s per 90 deg turn

        [DefaultValue(1.5), Category("Vehicle")]
        [Auto] SimplePropertyValue<double> TransferDuration; // s to move a box on/off the deck

        [DefaultValue("ConveyorLogic"), Category("Vehicle")]
        [Auto] SimplePropertyValue<string> QueueLogicName;

        [DefaultValue(0), Category("Vehicle")]
        [Auto] SimplePropertyValue<int> LoadsDelivered;

        [DefaultValue(""), Category("Vehicle")]
        [Auto] SimplePropertyValue<string> Status;

        const float VehicleY = 0.005f;
        const float BoxHalf = 0.2f;
        const float BeltBoxY = 1.03f;       // box centre when sitting on a belt (top 0.83)
        const float LiftHeight = 0.25f;     // clearance over end stops / rails during handover
        const float OutfeedDropZ = 3.65f;   // where boxes are put on the outfeed

        // One-way loop and the heading (yaw, deg) used to travel from each point to the next
        static readonly string[] Loop = { "Pickup", "EastSouth", "EastNorth", "Drop", "WestNorth", "WestSouth" };
        static readonly float[] HeadingToNext = { 0f, 90f, 0f, 0f, 90f, 0f };

        Vector3 PointLocation(string point) {
            float c = (float)DockClearance.Value;
            switch (point) {
                case "Pickup":    return new Vector3(0f,   VehicleY, -2.5f + c);
                case "EastSouth": return new Vector3(2.5f, VehicleY, -2.5f);
                case "EastNorth": return new Vector3(2.5f, VehicleY,  2.5f);
                case "Drop":      return new Vector3(0f,   VehicleY,  2.5f - c);
                case "WestNorth": return new Vector3(-2.5f, VehicleY, 2.5f);
                default:          return new Vector3(-2.5f, VehicleY, -2.5f); // WestSouth
            }
        }

        int StartIndex() {
            int i = Array.IndexOf(Loop, StartPoint.Value);
            return i < 0 ? 0 : i;
        }

        [Auto] void OnReset(Visual sender) {
            LoadsDelivered.Value = 0;
            Status.Value = "Reset";
            var v = Vehicle();
            if (v != null) {
                v.CancelAnimators();
                v.WorldLocation = PointLocation(Loop[StartIndex()]);
                v.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
            }
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var v = Vehicle();
            if (v == null) { Status.Value = "Vehicle '" + AgvName.Value + "' not found"; yield break; }

            int i = StartIndex();
            while (!Reserve(Loop[i], v)) {
                Status.Value = "Start point " + Loop[i] + " is taken";
                yield return Wait.ForSeconds(0.5);
            }
            Visual load = null;

            while (true) {
                string here = Loop[i];

                // --- Work at this point ---
                if (here == "Pickup" && load == null) {
                    while (load == null) {
                        load = QueueFrontBox();
                        if (load == null) {
                            Status.Value = "Waiting at Pickup for a box";
                            yield return Wait.ForSeconds(0.25);
                        }
                    }
                    Status.Value = "Loading " + load.Name;
                    load.PhysicsEnabled = false;
                    load.Reparent(v);
                    var c = v.WorldLocation;
                    float deckY = (float)DeckHeight.Value + BoxHalf;
                    yield return Move(load, new Vector3(load.WorldLocation.X, BeltBoxY + LiftHeight, load.WorldLocation.Z), TransferDuration.Value * 0.25);
                    yield return Move(load, new Vector3(c.X, BeltBoxY + LiftHeight, c.Z), TransferDuration.Value * 0.5);
                    yield return Move(load, new Vector3(c.X, deckY, c.Z), TransferDuration.Value * 0.25);
                }
                else if (here == "Drop" && load != null) {
                    Status.Value = "Unloading " + load.Name;
                    load.Reparent(document.Scene);
                    yield return Move(load, new Vector3(load.WorldLocation.X, BeltBoxY + LiftHeight, load.WorldLocation.Z), TransferDuration.Value * 0.25);
                    yield return Move(load, new Vector3(0f, BeltBoxY + LiftHeight, OutfeedDropZ), TransferDuration.Value * 0.5);
                    yield return Move(load, new Vector3(0f, BeltBoxY + 0.01f, OutfeedDropZ), TransferDuration.Value * 0.25);
                    load.PhysicsEnabled = true;
                    load = null;
                    LoadsDelivered.Value = LoadsDelivered.Value + 1;
                }

                // --- Move on to the next point of the loop ---
                int next = (i + 1) % Loop.Length;
                yield return Turn(v, HeadingToNext[i]);
                while (!Reserve(Loop[next], v)) {
                    Status.Value = "Waiting for " + Loop[next] + " to be free";
                    yield return Wait.ForSeconds(0.2);
                }
                Status.Value = (load != null ? "Carrying " + load.Name + " to " : "Driving to ") + Loop[next];
                yield return Drive(v, PointLocation(Loop[next]));
                Release(here, v);
                i = next;
            }
        }

        Visual Vehicle() { return document.FindVisual(AgvName.Value); }

        object QueueLogic() {
            var logic = document.FindVisual(QueueLogicName.Value);
            return logic == null ? null : logic.NativeObject;
        }

        // The box at the front of the infeed queue, as reported by the ConveyorQueue script.
        Visual QueueFrontBox() {
            var q = QueueLogic();
            if (q == null) return null;
            try { return (Visual)((dynamic)q).FrontBox; } catch { return null; }
        }

        bool Reserve(string point, Visual v) {
            var q = QueueLogic();
            if (q == null) return true;
            try { return (bool)((dynamic)q).TryReserve(point, v); } catch { return true; }
        }

        void Release(string point, Visual v) {
            var q = QueueLogic();
            if (q == null) return;
            try { ((dynamic)q).Release(point, v); } catch { }
        }

        object Drive(Visual v, Vector3 target) {
            double speed = TravelSpeed.Value, acc = Acceleration.Value;
            double t = v.MoveTo(target, speed, acc, acc);
            return Wait.ForSeconds(Math.Max(t, 0.01));
        }

        object Turn(Visual v, double yawDegrees) {
            if (Math.Abs(v.WorldRotationDegrees.Y - yawDegrees) < 1.0) return Wait.ForSeconds(0.01);
            var rad = new Vector3(0f, (float)(yawDegrees * Math.PI / 180.0), 0f);
            double t = v.TurnTo(rad, TurnDuration.Value);
            return Wait.ForSeconds(Math.Max(t, 0.01));
        }

        object Move(Visual v, Vector3 target, double duration) {
            double dist = (target - v.WorldLocation).Length();
            double speed = Math.Max(dist / Math.Max(duration, 0.1), 0.05);
            double t = v.MoveTo(target, speed);
            return Wait.ForSeconds(Math.Max(t, 0.01));
        }
    }
}
