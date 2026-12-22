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
    /// Palletizer: a 6-axis robot model takes the processed box at the end of the outfeed conveyor
    /// and stacks it on a pallet. The script solves the arm angles itself (yaw J1, shoulder J2,
    /// elbow J3, wrist J5 keeps the tool pointing down) and sets them as joint rotations.
    /// Pattern: BoxesX x BoxesZ (2 x 2) per layer, Layers layers (3) = 12 boxes. Stacked boxes become
    /// children of the pallet, so moving the pallet moves its boxes.
    /// When the pallet is full the palletizer waits until the pallet has been taken away.
    /// </summary>
    [Auto] public class PalletizerController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Palletizer1"), Category("Palletizer"), Description("Robot visual to drive (its child J6 is moved)")]
        [Auto] SimplePropertyValue<string> RobotName;

        [DefaultValue("MachineOutfeed"), Category("Palletizer"), Description("Conveyor whose end the robot picks from")]
        [Auto] SimplePropertyValue<string> PickConveyor;

        [DefaultValue("Pallet1"), Category("Palletizer"), Description("Pallet visual the boxes are stacked on")]
        [Auto] SimplePropertyValue<string> PalletName;

        [DefaultValue(2), Category("Palletizer"), Description("Boxes along the pallet's X axis per layer")]
        [Auto] SimplePropertyValue<int> BoxesX;

        [DefaultValue(2), Category("Palletizer"), Description("Boxes along the pallet's Z axis per layer")]
        [Auto] SimplePropertyValue<int> BoxesZ;

        [DefaultValue(3), Category("Palletizer"), Description("Layers per pallet")]
        [Auto] SimplePropertyValue<int> Layers;

        [DefaultValue(1.0), Category("Palletizer"), Description("Tool speed (m/s)")]
        [Auto] SimplePropertyValue<double> ToolSpeed;

        [DefaultValue(0.25), Category("Palletizer"), Description("Distance from the tool point (J6) down to the box centre while carrying (m)")]
        [Auto] SimplePropertyValue<double> ToolDrop;

        [DefaultValue(0), Category("Palletizer"), Description("Boxes on the current pallet")]
        [Auto] SimplePropertyValue<int> BoxesOnPallet;

        [DefaultValue(0), Category("Palletizer"), Description("Pallets completed since reset")]
        [Auto] SimplePropertyValue<int> PalletsDone;

        [DefaultValue(""), Category("Palletizer"), Description("What the palletizer is doing")]
        [Auto] SimplePropertyValue<string> Status;

        [DefaultValue(""), Category("Palletizer"), Description("Where the pallet stands, 'x,z' in world metres. Empty = where the pallet is when the model starts")]
        [Auto] SimplePropertyValue<string> PalletHome;

        [DefaultValue(false), Category("Palletizer"), Description("True while a full pallet waits to be collected")]
        [Auto] SimplePropertyValue<bool> PalletReady;

        [DefaultValue(""), Category("Palletizer"), Description("Name of the pallet being filled now (changes after each collection)")]
        [Auto] SimplePropertyValue<string> CurrentPallet;

        const float BoxSize = 0.4f;
        const float BoxGap = 0.02f;
        const float PalletTopOffset = 0.0719f;   // half the pallet height: origin to deck top
        const float Hover = 0.5f;                // travel height above the work (m)
        const double UpperArm = 1.3912;          // J2 -> J3 (m)
        const double ForeArm = 1.76;             // J3 -> J5 (m)
        const double WristLen = 0.28;            // J5 -> J6 tool point (m)

        static bool TryHome(string text, out float x, out float z) {
            x = 0f; z = 0f;
            if (string.IsNullOrEmpty(text)) return false;
            var parts = text.Split(',');
            if (parts.Length != 2) return false;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, ci, out x) &&
                   float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, ci, out z);
        }

        [Auto] void OnReset(Visual sender) {
            BoxesOnPallet.Value = 0;
            PalletsDone.Value = 0;
            PalletReady.Value = false;
            CurrentPallet.Value = PalletName.Value;
            Status.Value = "Reset";
            // The original pallet comes back to its spot, empty (a collected one is somewhere in the warehouse).
            var pallet = document.FindVisual(PalletName.Value);
            if (pallet != null) {
                foreach (Visual c in pallet.ChildrenAsList()) {
                    if (c != null && c.IsA(typeof(PhysicsObject)) && c.Name.StartsWith("CardboardBox")) c.Delete();
                }
                float hx, hz;
                if (TryHome(PalletHome.Value, out hx, out hz)) {
                    pallet.WorldLocation = new Vector3(hx, pallet.WorldLocation.Y, hz);
                    pallet.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
                }
            }
        }

        static float Len(Vector3 v) { return (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z); }

        // Put the tool point (J6) at 'tool' with the tool pointing straight down.
        // Joint conventions (measured on this robot): J1 yaw 0 faces local +X, positive turns it by
        // forward = (-sin, -cos) in world (x, z); J2/J3/J5 positive tilt the link up from forward.
        // J2 positive leans the upper arm backwards, so its angle from forward is 90 + J2.
        void SolveArm(Visual robot, Vector3 tool) {
            var j1 = robot.Find("J1"); var j2 = robot.Find("J2"); var j3 = robot.Find("J3"); var j5 = robot.Find("J5");
            var sh = j2.WorldLocation;
            double dx = tool.X - sh.X, dz = tool.Z - sh.Z;
            double d = Math.Sqrt(dx * dx + dz * dz);
            double h = tool.Y + WristLen - sh.Y;                 // wrist (J5) height above the shoulder
            double yaw = Math.Atan2(-dx, -dz) * 180.0 / Math.PI;
            double r = Math.Sqrt(d * d + h * h);
            r = Math.Max(Math.Abs(UpperArm - ForeArm) + 0.02, Math.Min(UpperArm + ForeArm - 0.02, r));
            double tau = Math.Atan2(h, d);
            double delta = Math.Acos(Math.Max(-1.0, Math.Min(1.0, (UpperArm * UpperArm + r * r - ForeArm * ForeArm) / (2 * UpperArm * r))));
            double beta = tau + delta;                           // upper arm angle from forward (elbow up)
            double ax = UpperArm * Math.Cos(beta), ay = UpperArm * Math.Sin(beta);
            double alpha = Math.Atan2(r * Math.Sin(tau) - ay, r * Math.Cos(tau) - ax);   // forearm angle from forward
            double th2 = beta * 180.0 / Math.PI - 90.0;
            double th3 = alpha * 180.0 / Math.PI - th2;
            double th5 = -90.0 - alpha * 180.0 / Math.PI;
            j1.RotationDegrees = new Vector3(0f, (float)yaw, 0f);
            j2.RotationDegrees = new Vector3(0f, 0f, (float)th2);
            j3.RotationDegrees = new Vector3(0f, 0f, (float)th3);
            j5.RotationDegrees = new Vector3(0f, 0f, (float)th5);
        }

        // Move the tool point in a straight line, optionally dragging the box with it.
        IEnumerable MoveTool(Visual robot, Visual tcp, Vector3 target, Visual carried) {
            var start = tcp.WorldLocation;
            float dist = Len(target - start);
            double speed = Math.Max(ToolSpeed.Value, 0.05);
            int steps = Math.Max(1, (int)Math.Ceiling(dist / speed / 0.05));
            for (int i = 1; i <= steps; i++) {
                float t = (float)i / steps;
                SolveArm(robot, start + (target - start) * t);
                if (carried != null) carried.WorldLocation = tcp.WorldLocation - new Vector3(0f, (float)ToolDrop.Value, 0f);
                yield return Wait.ForSeconds(dist / speed / steps);
            }
        }

        // The box resting at the end of the pick conveyor, or null.
        Visual BoxAtEnd(Visual conv) {
            float len = Convert.ToSingle(conv.GetProperty("Length"));
            var start = conv.WorldLocation;
            var dir = conv.TransformToWorld(new Vector3(1f, 0f, 0f)) - start;
            dir = new Vector3(dir.X, 0f, dir.Z);
            dir = dir * (1f / Len(dir));
            var end = start + dir * len;
            var lat = new Vector3(-dir.Z, 0f, dir.X) * 0.4f;
            var from = end - dir * 0.9f;
            var pts = new List<Vector3>();
            foreach (var p in new[] { from + lat, from - lat, end + lat, end - lat }) {
                pts.Add(new Vector3(p.X, start.Y + 0.02f, p.Z));
                pts.Add(new Vector3(p.X, start.Y + 0.8f, p.Z));
            }
            var zone = BBox.FromPoints(pts.ToArray());
            Visual best = null;
            float bestAlong = float.MinValue;
            foreach (Visual load in document.FindLoads(zone)) {
                if (load == null || !load.PhysicsEnabled) continue;
                var d = load.WorldLocation - start;
                float along = d.X * dir.X + d.Z * dir.Z;
                if (along > bestAlong) { bestAlong = along; best = load; }
            }
            if (best == null || Len(best.Velocity) > 0.05f) return null;
            return best;
        }

        Vector3 SlotLocation(Visual pallet, int k) {
            int perLayer = Math.Max(1, BoxesX.Value * BoxesZ.Value);
            int layer = k / perLayer;
            int idx = k % perLayer;
            int ix = idx % BoxesX.Value, iz = idx / BoxesX.Value;
            float pitch = BoxSize + BoxGap;
            float dx = (ix - (BoxesX.Value - 1) / 2f) * pitch;
            float dz = (iz - (BoxesZ.Value - 1) / 2f) * pitch;
            var p = pallet.WorldLocation;
            float deckTop = p.Y + PalletTopOffset;
            return new Vector3(p.X + dx, deckTop + BoxSize / 2f + layer * BoxSize + 0.005f, p.Z + dz);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var robot = document.FindVisual(RobotName.Value);
            var conv = document.FindVisual(PickConveyor.Value);
            var pallet = document.FindVisual(PalletName.Value);
            if (robot == null || conv == null || pallet == null) {
                Status.Value = "Missing robot, conveyor or pallet (" + RobotName.Value + ", " + PickConveyor.Value + ", " + PalletName.Value + ")";
                yield break;
            }
            var tcp = robot.Find("J6");
            if (tcp == null) { Status.Value = "Robot has no J6"; yield break; }
            int capacity = Math.Max(1, BoxesX.Value * BoxesZ.Value * Layers.Value);
            var homePose = tcp.WorldLocation;
            float homeX, homeZ;
            var home = TryHome(PalletHome.Value, out homeX, out homeZ) ? new Vector3(homeX, pallet.WorldLocation.Y, homeZ) : pallet.WorldLocation;
            var template = pallet.Clone();   // an empty pallet to copy when a full one has been collected
            CurrentPallet.Value = pallet.Name;

            while (true) {
                if (BoxesOnPallet.Value >= capacity) {
                    PalletReady.Value = true;
                    var away = pallet.WorldLocation - home;
                    if (Len(new Vector3(away.X, 0f, away.Z)) > 1.0f) {
                        // The full pallet has been collected: put a fresh one in its place.
                        var np = template.Clone();
                        np.SetProperty("DeleteOnReset", true);
                        document.AddVisual(np);
                        np.Name = PalletName.Value + "_" + PalletsDone.Value;
                        np.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
                        np.WorldLocation = home;
                        np.PhysicsEnabled = true;
                        pallet = np;
                        CurrentPallet.Value = np.Name;
                        BoxesOnPallet.Value = 0;
                        PalletReady.Value = false;
                        continue;
                    }
                    Status.Value = "Pallet full: waiting for it to be collected";
                    yield return Wait.ForSeconds(1.0);
                    continue;
                }

                var box = BoxAtEnd(conv);
                if (box == null) {
                    Status.Value = "Waiting for a box on " + PickConveyor.Value;
                    yield return Wait.ForSeconds(0.5);
                    continue;
                }

                // --- Pick ---
                var above = box.WorldLocation + new Vector3(0f, (float)ToolDrop.Value + Hover, 0f);
                var grip = box.WorldLocation + new Vector3(0f, (float)ToolDrop.Value, 0f);
                Status.Value = "Going to " + box.Name;
                foreach (var w in MoveTool(robot, tcp, above, null)) yield return w;
                foreach (var w in MoveTool(robot, tcp, grip, null)) yield return w;
                box.PhysicsEnabled = false;
                foreach (var w in MoveTool(robot, tcp, above, box)) yield return w;

                // --- Place ---
                var slot = SlotLocation(pallet, BoxesOnPallet.Value);
                var slotAbove = slot + new Vector3(0f, Hover, 0f);
                var tool = new Vector3(0f, (float)ToolDrop.Value, 0f);
                Status.Value = "Stacking " + box.Name + " (" + (BoxesOnPallet.Value + 1) + "/" + capacity + ")";
                foreach (var w in MoveTool(robot, tcp, slotAbove + tool, box)) yield return w;
                foreach (var w in MoveTool(robot, tcp, slot + tool, box)) yield return w;
                box.Reparent(pallet);   // the box rides with the pallet from now on
                BoxesOnPallet.Value = BoxesOnPallet.Value + 1;
                foreach (var w in MoveTool(robot, tcp, slotAbove + tool, null)) yield return w;

                if (BoxesOnPallet.Value >= capacity) {
                    PalletsDone.Value = PalletsDone.Value + 1;
                    Status.Value = "Pallet full";
                    PalletReady.Value = true;
                    foreach (var w in MoveTool(robot, tcp, homePose, null)) yield return w;
                }
            }
        }
    }
}
