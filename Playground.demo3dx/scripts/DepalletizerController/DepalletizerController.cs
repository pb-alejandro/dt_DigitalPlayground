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
    /// Depalletizer: a 6-axis robot model takes the boxes off a full pallet standing at PalletSpot
    /// (top layer first) and sets them one by one on the start of DropConveyor. When the pallet is
    /// empty it raises PalletEmpty and waits until the forklift has taken it away.
    /// Pallet line: the spot is place 0 of a short pallet conveyor with LineSlots places, LinePitch apart,
    /// running from the spot in direction LineDirection. The forklift puts new pallets on the far end
    /// only (the end next to the trucks); the line moves every pallet one place forward whenever the
    /// place in front of it is free, so pallets queue up at the spot.
    /// Same arm solver as PalletizerController (yaw J1, shoulder J2, elbow J3, wrist J5 keeps the
    /// tool pointing down); MoveIKImmediate does not work on this robot.
    /// A pallet counts when its name starts with PalletPrefix and it stands within 0.6 m of PalletSpot;
    /// its boxes are its children whose name starts with BoxPrefix.
    /// </summary>
    [Auto] public class DepalletizerController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Depalletizer"), Category("Depalletizer"), Description("Robot visual to drive (its child J6 is moved)")]
        [Auto] SimplePropertyValue<string> RobotName;

        [DefaultValue("InQueue"), Category("Depalletizer"), Description("Conveyor the boxes are set down on (at its start)")]
        [Auto] SimplePropertyValue<string> DropConveyor;

        [DefaultValue("-8.1,-9.2"), Category("Depalletizer"), Description("Where the full pallet stands, 'x,z' in world metres")]
        [Auto] SimplePropertyValue<string> PalletSpot;

        [DefaultValue("InPallet"), Category("Depalletizer"), Description("Pallets whose name starts with this are unloaded")]
        [Auto] SimplePropertyValue<string> PalletPrefix;

        [DefaultValue("CardboardBox"), Category("Depalletizer"), Description("Boxes on the pallet have names starting with this")]
        [Auto] SimplePropertyValue<string> BoxPrefix;

        [DefaultValue(0.5), Category("Depalletizer"), Description("Where on the belt the box is set down: metres from the belt start")]
        [Auto] SimplePropertyValue<double> DropOffset;

        [DefaultValue(1.0), Category("Depalletizer"), Description("Tool speed (m/s)")]
        [Auto] SimplePropertyValue<double> ToolSpeed;

        [DefaultValue(0.25), Category("Depalletizer"), Description("Distance from the tool point (J6) down to the box centre while carrying (m)")]
        [Auto] SimplePropertyValue<double> ToolDrop;

        [DefaultValue(0), Category("Depalletizer"), Description("Boxes taken off since reset")]
        [Auto] SimplePropertyValue<int> BoxesMoved;

        [DefaultValue(0), Category("Depalletizer"), Description("Boxes still on the pallet being unloaded")]
        [Auto] SimplePropertyValue<int> BoxesOnPallet;

        [DefaultValue(0), Category("Depalletizer"), Description("Pallets emptied since reset")]
        [Auto] SimplePropertyValue<int> PalletsDone;

        [DefaultValue(false), Category("Depalletizer"), Description("True while an empty pallet waits to be taken away")]
        [Auto] SimplePropertyValue<bool> PalletEmpty;

        [DefaultValue(""), Category("Depalletizer"), Description("Name of the pallet being unloaded")]
        [Auto] SimplePropertyValue<string> CurrentPallet;

        [DefaultValue(""), Category("Depalletizer"), Description("What the depalletizer is doing")]
        [Auto] SimplePropertyValue<string> Status;

        [DefaultValue("-1,0"), Category("Pallet line"), Description("Direction from the pallet spot back along the pallet line 'x,z' (towards the trucks, where the forklift puts new pallets)")]
        [Auto] SimplePropertyValue<string> LineDirection;

        [DefaultValue(4), Category("Pallet line"), Description("Pallet places on the line, the pallet spot included")]
        [Auto] SimplePropertyValue<int> LineSlots;

        [DefaultValue(1.35), Category("Pallet line"), Description("Distance between pallet places (m)")]
        [Auto] SimplePropertyValue<double> LinePitch;

        [DefaultValue(0.15), Category("Pallet line"), Description("Height of the line surface above the floor (m); the forklift reads it")]
        [Auto] SimplePropertyValue<double> LineHeight;

        [DefaultValue(0.3), Category("Pallet line"), Description("Speed of the pallet line (m/s)")]
        [Auto] SimplePropertyValue<double> LineSpeed;

        [DefaultValue(false), Category("Pallet line"), Description("True while pallets are moving on the line")]
        [Auto] SimplePropertyValue<bool> LineBusy;

        const float Hover = 0.5f;                // travel height above the work (m)
        const double UpperArm = 1.3912;          // J2 -> J3 (m)
        const double ForeArm = 1.76;             // J3 -> J5 (m)
        const double WristLen = 0.28;            // J5 -> J6 tool point (m)
        const float BoxHalf = 0.2f;
        const float SpotRadius = 0.6f;

        static bool TryPoint(string text, out float x, out float z) {
            x = 0f; z = 0f;
            if (string.IsNullOrEmpty(text)) return false;
            var parts = text.Split(',');
            if (parts.Length != 2) return false;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, ci, out x) &&
                   float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, ci, out z);
        }

        // ---- pallet line: moves pallets one place forward whenever the place in front is free ----
        double lineClock;
        readonly Dictionary<Visual, double> slideEnd = new Dictionary<Visual, double>();
        readonly Dictionary<Visual, int> slideTarget = new Dictionary<Visual, int>();
        float spotX, spotZ;

        [Auto] void OnReset(Visual sender) {
            BoxesMoved.Value = 0;
            BoxesOnPallet.Value = 0;
            PalletsDone.Value = 0;
            PalletEmpty.Value = false;
            LineBusy.Value = false;
            CurrentPallet.Value = "";
            Status.Value = "Reset";
            lineClock = 0;
            slideEnd.Clear();
            slideTarget.Clear();
        }

        void LineDir(out float dx, out float dz) {
            dx = -1f; dz = 0f;
            var parts = (LineDirection.Value ?? "").Split(',');
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            float px, pz;
            if (parts.Length == 2 && float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, ci, out px) &&
                float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, ci, out pz)) {
                float l = (float)Math.Sqrt(px * px + pz * pz);
                if (l > 1e-6f) { dx = px / l; dz = pz / l; }
            }
        }

        // Called often (every robot step and wait): finishes slides and starts new ones.
        void LineTick(double dt) {
            lineClock += dt;
            if (slideEnd.Count > 0) {
                var done = new List<Visual>();
                foreach (var kv in slideEnd) { if (lineClock >= kv.Value) done.Add(kv.Key); }
                foreach (var p in done) { p.PhysicsEnabled = true; slideEnd.Remove(p); slideTarget.Remove(p); }
            }
            float dx, dz;
            LineDir(out dx, out dz);
            float pitch = (float)Math.Max(LinePitch.Value, 0.1);
            int slots = Math.Max(LineSlots.Value, 1);
            var pallets = new List<Visual>();
            for (int i = 1; i <= 60; i++) {
                var p = document.FindVisual(PalletPrefix.Value + i);
                if (p != null) pallets.Add(p);
            }
            // place index of every pallet standing on the line (-1 = not on the line)
            for (int k = 1; k < slots; k++) {
                Visual atK = null;
                foreach (var p in pallets) {
                    if (!p.PhysicsEnabled || slideEnd.ContainsKey(p)) continue;
                    float rx = p.WorldLocation.X - spotX, rz = p.WorldLocation.Z - spotZ;
                    float along = rx * dx + rz * dz;
                    float lat = Math.Abs(rx * dz - rz * dx);
                    if (lat > 0.7f || Math.Abs(along - pitch * k) > 0.45f) continue;
                    atK = p; break;
                }
                if (atK == null) continue;
                // is place k-1 free (nothing standing there, nothing sliding in or out of it)?
                float tx = spotX + dx * pitch * (k - 1), tz = spotZ + dz * pitch * (k - 1);
                bool free = true;
                foreach (var q in pallets) {
                    if (q == atK) continue;
                    float ex = q.WorldLocation.X - tx, ez = q.WorldLocation.Z - tz;
                    if (Math.Abs(ex) < 0.9f && Math.Abs(ez) < 0.9f && (float)Math.Sqrt(ex * ex + ez * ez) < 0.9f) { free = false; break; }
                }
                if (free) { foreach (var kv in slideTarget) { if (kv.Value == k - 1) { free = false; break; } } }
                if (!free) continue;
                atK.PhysicsEnabled = false;
                double t = atK.MoveTo(new Vector3(tx, atK.WorldLocation.Y, tz), Math.Max(LineSpeed.Value, 0.05));
                slideEnd[atK] = lineClock + Math.Max(t, 0.05) + 0.3;
                slideTarget[atK] = k - 1;
            }
            LineBusy.Value = slideEnd.Count > 0;
        }

        IEnumerable Pause(double seconds) {
            double left = seconds;
            while (left > 1e-6) {
                double step = Math.Min(0.25, left);
                LineTick(step);
                yield return Wait.ForSeconds(step);
                left -= step;
            }
        }

        static float Len(Vector3 v) { return (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z); }

        // Put the tool point (J6) at 'tool' with the tool pointing straight down. Same conventions as
        // PalletizerController (measured on this robot).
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
                double dt = dist / speed / steps;
                LineTick(dt);
                yield return Wait.ForSeconds(dt);
            }
        }

        // The pallet standing at the spot (placed and still), or null.
        Visual PalletAtSpot(float sx, float sz) {
            var pts = new[] { new Vector3(sx - 1.0f, 0.02f, sz - 1.0f), new Vector3(sx + 1.0f, 0.9f, sz + 1.0f) };
            Visual best = null;
            float bestD = float.MaxValue;
            foreach (Visual load in document.FindLoads(BBox.FromPoints(pts))) {
                if (load == null || !load.PhysicsEnabled || !load.Name.StartsWith(PalletPrefix.Value)) continue;
                var p = load.WorldLocation;
                float d = (float)Math.Sqrt((p.X - sx) * (p.X - sx) + (p.Z - sz) * (p.Z - sz));
                if (d < SpotRadius && d < bestD && Len(load.Velocity) < 0.05f) { bestD = d; best = load; }
            }
            return best;
        }

        List<Visual> BoxesOf(Visual pallet) {
            var list = new List<Visual>();
            foreach (Visual c in pallet.ChildrenAsList()) {
                if (c != null && c.Name.StartsWith(BoxPrefix.Value)) list.Add(c);
            }
            return list;
        }

        // True when the belt start is free of boxes.
        bool DropClear(Visual conv, Vector3 dropAt) {
            var pts = new[] { new Vector3(dropAt.X - 0.4f, conv.WorldLocation.Y + 0.02f, dropAt.Z - 0.4f),
                              new Vector3(dropAt.X + 0.4f, conv.WorldLocation.Y + 0.8f, dropAt.Z + 0.4f) };
            foreach (Visual load in document.FindLoads(BBox.FromPoints(pts))) { if (load != null) return false; }
            return true;
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var robot = document.FindVisual(RobotName.Value);
            var conv = document.FindVisual(DropConveyor.Value);
            if (robot == null || conv == null) { Status.Value = "Missing robot or conveyor (" + RobotName.Value + ", " + DropConveyor.Value + ")"; yield break; }
            var tcp = robot.Find("J6");
            if (tcp == null) { Status.Value = "Robot has no J6"; yield break; }
            float sx, sz;
            if (!TryPoint(PalletSpot.Value, out sx, out sz)) { Status.Value = "PalletSpot must be x,z"; yield break; }
            spotX = sx; spotZ = sz;
            var homePose = tcp.WorldLocation;

            while (true) {
                // --- Wait for a full pallet at the spot (the line keeps moving meanwhile) ---
                var pallet = PalletAtSpot(sx, sz);
                if (pallet == null) {
                    PalletEmpty.Value = false;
                    CurrentPallet.Value = "";
                    BoxesOnPallet.Value = 0;
                    Status.Value = LineBusy.Value ? "Pallet line moving" : "Waiting for a pallet at " + PalletSpot.Value;
                    foreach (var w in Pause(0.5)) yield return w;
                    continue;
                }
                CurrentPallet.Value = pallet.Name;
                var boxes = BoxesOf(pallet);
                BoxesOnPallet.Value = boxes.Count;

                if (boxes.Count == 0) {
                    // Empty: tell the forklift and wait until it has taken the pallet away.
                    if (!PalletEmpty.Value) {
                        PalletEmpty.Value = true;
                        PalletsDone.Value = PalletsDone.Value + 1;
                        foreach (var w in MoveTool(robot, tcp, homePose, null)) yield return w;
                    }
                    Status.Value = pallet.Name + " is empty: waiting for the forklift";
                    foreach (var w in Pause(0.5)) yield return w;
                    continue;
                }
                PalletEmpty.Value = false;

                // --- Next box: the highest one, nearest the robot among equals ---
                var basePos = robot.WorldLocation;
                Visual box = null;
                foreach (var b in boxes) {
                    if (box == null) { box = b; continue; }
                    float dy = b.WorldLocation.Y - box.WorldLocation.Y;
                    if (dy > 0.05f) { box = b; continue; }
                    if (Math.Abs(dy) <= 0.05f) {
                        float d1 = Len(new Vector3(b.WorldLocation.X - basePos.X, 0f, b.WorldLocation.Z - basePos.Z));
                        float d0 = Len(new Vector3(box.WorldLocation.X - basePos.X, 0f, box.WorldLocation.Z - basePos.Z));
                        if (d1 < d0) box = b;
                    }
                }

                // --- Wait until the start of the belt is free ---
                var dir = conv.TransformToWorld(new Vector3(1f, 0f, 0f)) - conv.WorldLocation;
                dir = new Vector3(dir.X, 0f, dir.Z);
                dir = dir * (1f / Len(dir));
                var dropAt = conv.WorldLocation + dir * (float)DropOffset.Value;
                var dropBox = new Vector3(dropAt.X, conv.WorldLocation.Y + BoxHalf + 0.005f, dropAt.Z);
                while (!DropClear(conv, dropAt)) {
                    Status.Value = "Waiting for space on " + conv.Name;
                    foreach (var w in Pause(0.5)) yield return w;
                }

                // --- Pick ---
                var tool = new Vector3(0f, (float)ToolDrop.Value, 0f);
                var boxPos = box.WorldLocation;
                Status.Value = "Taking " + box.Name + " off " + pallet.Name;
                foreach (var w in MoveTool(robot, tcp, boxPos + tool + new Vector3(0f, Hover, 0f), null)) yield return w;
                foreach (var w in MoveTool(robot, tcp, boxPos + tool, null)) yield return w;
                box.Reparent(document.Scene);
                box.PhysicsEnabled = false;
                BoxesOnPallet.Value = BoxesOnPallet.Value - 1;
                foreach (var w in MoveTool(robot, tcp, boxPos + tool + new Vector3(0f, Hover, 0f), box)) yield return w;

                // --- Set down on the belt ---
                Status.Value = "Setting " + box.Name + " on " + conv.Name;
                foreach (var w in MoveTool(robot, tcp, dropBox + tool + new Vector3(0f, Hover, 0f), box)) yield return w;
                foreach (var w in MoveTool(robot, tcp, dropBox + tool, box)) yield return w;
                box.PhysicsEnabled = true;     // the belt takes it from here
                BoxesMoved.Value = BoxesMoved.Value + 1;
                foreach (var w in MoveTool(robot, tcp, dropBox + tool + new Vector3(0f, Hover, 0f), null)) yield return w;
            }
        }
    }
}
