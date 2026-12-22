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
    /// Scripted AGV (the Vehicles library does not work in this model, so it only moves a
    /// visual). It carries one box at a time from the end of PickConveyor (the truck queue,
    /// outside the warehouse) to the start of DropConveyor (the crane infeed, inside it).
    /// The AGV drives along StandZ, beside both conveyors, and slides the box sideways
    /// onto its top and off again. The AGV top is at the belt height, so the box only moves sideways.
    /// </summary>
    [Auto] public class AgvController {
        [Auto] IBuilder app;
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("AGV"), Category("AGV"), Description("Name of the AGV visual")]
        [Auto] SimplePropertyValue<string> AgvName;

        [DefaultValue("InQueue"), Category("AGV"), Description("Conveyor the AGV takes boxes from (its end)")]
        [Auto] SimplePropertyValue<string> PickConveyor;

        [DefaultValue("CraneInfeed"), Category("AGV"), Description("Conveyor the AGV puts boxes on (its start)")]
        [Auto] SimplePropertyValue<string> DropConveyor;

        [DefaultValue(-4.4), Category("AGV"), Description("World z the AGV drives along (beside the conveyors)")]
        [Auto] SimplePropertyValue<double> StandZ;

        [DefaultValue(0.83), Category("AGV"), Description("Height of the AGV top (the belt height)")]
        [Auto] SimplePropertyValue<double> TopY;

        [DefaultValue(0.4), Category("AGV"), Description("Distance from the drop conveyor start where the box is put (m)")]
        [Auto] SimplePropertyValue<double> DropOffset;

        [DefaultValue(2.0), Category("AGV"), Description("Travel speed (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(1.0), Category("AGV"), Description("Acceleration and deceleration (m/s²)")]
        [Auto] SimplePropertyValue<double> Acceleration;

        [DefaultValue(0), Category("AGV"), Description("Boxes carried since reset")]
        [Auto] SimplePropertyValue<int> BoxesMoved;

        [DefaultValue(""), Category("AGV"), Description("What the AGV is doing")]
        [Auto] SimplePropertyValue<string> Status;

        const float BoxHalfHeight = 0.2f;
        const float SlideTime = 0.5f;
        const float PickZoneLength = 0.7f;     // box must rest within this of the belt end
        const float PickMaxFromEnd = 0.5f;
        const float DropZoneLength = 1.0f;

        static Vector3 Unit(Vector3 v) {
            float l = (float)Math.Sqrt(v.X * v.X + v.Z * v.Z);
            return l < 1e-6f ? new Vector3(1f, 0f, 0f) : new Vector3(v.X / l, 0f, v.Z / l);
        }
        static Vector3 BeltDir(Visual c) { return Unit(c.TransformToWorldNormal(new Vector3(1f, 0f, 0f))); }
        static float BeltLength(Visual c) { return Convert.ToSingle(c.GetProperty("Length")); }

        static BBox Zone(Visual conv, Vector3 from, Vector3 dir, float length) {
            var to = from + dir * length;
            var lat = new Vector3(-dir.Z, 0f, dir.X) * 0.35f;
            float y0 = conv.WorldLocation.Y + 0.02f, y1 = conv.WorldLocation.Y + 0.8f;
            var pts = new List<Vector3>();
            foreach (var p in new[] { from + lat, from - lat, to + lat, to - lat }) {
                pts.Add(new Vector3(p.X, y0, p.Z));
                pts.Add(new Vector3(p.X, y1, p.Z));
            }
            return BBox.FromPoints(pts.ToArray());
        }

        Visual BoxAtEnd(Visual conv) {
            var dir = BeltDir(conv);
            var start = conv.WorldLocation;
            float len = BeltLength(conv);
            var zone = Zone(conv, start + dir * (len - PickZoneLength), dir, PickZoneLength);
            Visual front = null;
            float best = float.MinValue;
            foreach (Visual load in document.FindLoads(zone)) {
                if (load == null || !load.PhysicsEnabled) continue;
                float along = (load.WorldLocation.X - start.X) * dir.X + (load.WorldLocation.Z - start.Z) * dir.Z;
                if (along > best) { best = along; front = load; }
            }
            if (front == null || best < len - PickMaxFromEnd) return null;
            return front;
        }

        bool DropZoneClear(Visual conv) {
            var zone = Zone(conv, conv.WorldLocation, BeltDir(conv), DropZoneLength);
            foreach (Visual load in document.FindLoads(zone)) {
                if (load != null) return false;
            }
            return true;
        }

        Vector3 PickStand(Visual conv, float boxX, float y) { return new Vector3(boxX, y, (float)StandZ.Value); }

        [Auto] void OnReset(Visual sender) {
            BoxesMoved.Value = 0;
            Status.Value = "Reset";
            var agv = document.FindVisual(AgvName.Value);
            var conv = document.FindVisual(PickConveyor.Value);
            if (agv == null || conv == null) return;
            agv.CancelAnimators();
            var dir = BeltDir(conv);
            var rest = conv.WorldLocation + dir * (BeltLength(conv) - 0.34f);
            agv.WorldLocation = PickStand(conv, rest.X, (float)TopY.Value / 2f);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var agv = document.FindVisual(AgvName.Value);
            var pickConv = document.FindVisual(PickConveyor.Value);
            var dropConv = document.FindVisual(DropConveyor.Value);
            if (agv == null) { Status.Value = "AGV '" + AgvName.Value + "' not found"; yield break; }
            if (pickConv == null) { Status.Value = "Conveyor '" + PickConveyor.Value + "' not found"; yield break; }
            if (dropConv == null) { Status.Value = "Conveyor '" + DropConveyor.Value + "' not found"; yield break; }

            float y = (float)TopY.Value / 2f;                       // AGV origin is its centre
            float boxY = (float)TopY.Value + BoxHalfHeight;         // box centre on the AGV and on the belts
            float z = (float)StandZ.Value;

            while (true) {
                Visual box = BoxAtEnd(pickConv);
                if (box == null) {
                    Status.Value = "Waiting for a box on " + PickConveyor.Value;
                    yield return Wait.ForSeconds(0.25);
                    continue;
                }

                // --- Drive beside the box and slide it onto the AGV ---
                float bx = box.WorldLocation.X;
                Status.Value = "Driving to " + box.Name;
                foreach (var w in DriveTo(agv, new Vector3(bx, y, z))) yield return w;
                box.PhysicsEnabled = false;
                double t = box.MoveTo(new Vector3(bx, boxY, z), SlideTime);
                yield return Wait.ForSeconds(Math.Max(t, 0.01));
                box.Reparent(agv);

                // --- Wait for room on the crane infeed ---
                while (!DropZoneClear(dropConv)) {
                    Status.Value = "Waiting for space on " + DropConveyor.Value;
                    yield return Wait.ForSeconds(0.5);
                }

                // --- Drive to the crane infeed and slide the box onto it ---
                var dd = BeltDir(dropConv);
                var put = dropConv.WorldLocation + dd * (float)DropOffset.Value;
                Status.Value = "Carrying " + box.Name + " to " + DropConveyor.Value;
                foreach (var w in DriveTo(agv, new Vector3(put.X, y, z))) yield return w;
                box.Reparent(document.Scene);
                t = box.MoveTo(new Vector3(put.X, boxY, put.Z), SlideTime);
                yield return Wait.ForSeconds(Math.Max(t, 0.01));
                box.PhysicsEnabled = true;                          // the belt takes it to the crane
                BoxesMoved.Value = BoxesMoved.Value + 1;

                // --- Back to the pick position ---
                Status.Value = "Returning to " + PickConveyor.Value;
                var pd = BeltDir(pickConv);
                var rest = pickConv.WorldLocation + pd * (BeltLength(pickConv) - 0.34f);
                foreach (var w in DriveTo(agv, new Vector3(rest.X, y, z))) yield return w;
            }
        }

        IEnumerable DriveTo(Visual agv, Vector3 target) {
            float d = Math.Abs(target.X - agv.WorldLocation.X) + Math.Abs(target.Z - agv.WorldLocation.Z);
            if (d < 0.001f) yield break;
            double t = agv.MoveTo(target, TravelSpeed.Value, Acceleration.Value, Acceleration.Value);
            yield return Wait.ForSeconds(Math.Max(t, 0.01));
        }
    }
}
