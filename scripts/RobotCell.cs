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
    /// Pallet unloading cell. Drives the library robot (RobotFramework RobotController)
    /// to move the cartons from the pallet onto the start of InfeedConveyor, one at a time,
    /// only when there is space on the belt. Uses MovePTP / MoveLin and the vacuum tool.
    /// </summary>
    [Auto] public class RobotCell {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("RobotController"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> ControllerName;

        [DefaultValue("RobotTarget"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> TargetName;

        [DefaultValue(1.5), Category("Robot cell")]
        [Auto] SimplePropertyValue<double> TravelMoveTime;   // s for PTP moves

        [DefaultValue(0.7), Category("Robot cell")]
        [Auto] SimplePropertyValue<double> ApproachMoveTime; // s for straight up/down moves

        [DefaultValue(0.3), Category("Robot cell")]
        [Auto] SimplePropertyValue<double> GripTime;         // s vacuum on/off

        [DefaultValue(0), Category("Robot cell")]
        [Auto] SimplePropertyValue<int> BoxesPlaced;

        [DefaultValue(""), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> Status;

        // ---- Layout (world coordinates, metres) ----
        const float BoxHalf = 0.2f;
        const float ApproachHeight = 0.30f;   // clearance above pick / drop point
        const float BeltTop = 0.83f;
        static readonly Vector3 DropPoint = new Vector3(0f, BeltTop + 2 * BoxHalf + 0.01f, -5.8f); // TCP when placing

        static readonly string[] CartonNames = { "Carton1", "Carton2", "Carton3", "Carton4" };
        // Pallet sits north of the robot (robot base at -1.7, -5.8), about 90 deg from the
        // drop point on the infeed, so the arm never swings back over its own base.
        static readonly Vector3[] CartonHome = {
            new Vector3(-1.4f, 0.344f, -4.5f),
            new Vector3(-2.0f, 0.344f, -4.5f),
            new Vector3(-1.4f, 0.344f, -4.1f),
            new Vector3(-2.0f, 0.344f, -4.1f) };
        static readonly Vector3 PalletHome = new Vector3(-1.7f, 0.072f, -4.3f);
        const float PalletYaw = 0f;

        static readonly BBox PalletZone = BBox.FromPoints(new[] {
            new Vector3(-2.45f, 0.15f, -4.8f), new Vector3(-0.95f, 0.75f, -3.8f) });
        [DefaultValue("ConveyorLogic"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> QueueLogicName;

        // Asks the ConveyorQueue script whether there is room on the infeed.
        bool BeltHasSpace() {
            var logic = document.FindVisual(QueueLogicName.Value);
            if (logic == null || logic.NativeObject == null) return true;
            try { return (bool)((dynamic)logic.NativeObject).CanAcceptBox; } catch { return true; }
        }

        [DefaultValue("VacuumGripper"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> ToolName;

        [DefaultValue("J6"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> FlangeName;

        [DefaultValue("Gripper"), Category("Robot cell")]
        [Auto] SimplePropertyValue<string> ToolTipName;

        Matrix downRotation;      // TCP orientation with the vacuum pointing down
        float toolOffset;         // TCP -> suction face distance (0 when TCP is the tool tip)
        bool haveOrientation;

        Visual V(string name) { return document.FindVisual(name); }

        void SetStatus(string s) {
            if (Status.Value == s) return;
            Status.Value = s;
            print("RobotCell: " + s);
        }

        [Auto] void OnReset(Visual sender) {
            BoxesPlaced.Value = 0;
            haveOrientation = false;
            RestoreCartons();
            SetStatus("Reset");
        }

        void RestoreCartons() {
            var scene = document.Scene;
            var pallet = V("Pallet");
            if (pallet != null) {
                pallet.WorldLocation = PalletHome;
                pallet.WorldRotationDegrees = new Vector3(0f, PalletYaw, 0f);
            }
            for (int i = 0; i < CartonNames.Length; i++) {
                var c = V(CartonNames[i]);
                if (c == null) continue;
                if (c.Parent != scene) c.Reparent(scene);
                c.PhysicsEnabled = true;
                c.WorldLocation = CartonHome[i];
                c.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
            }
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            // Make sure the cartons start on the pallet even if reset positions did not stick
            RestoreCartons();
            yield return Wait.ForSeconds(0.2);

            var ctrlVisual = V(ControllerName.Value);
            var target = V(TargetName.Value);
            if (ctrlVisual == null || target == null) {
                SetStatus("Missing " + (ctrlVisual == null ? ControllerName.Value : TargetName.Value));
                yield break;
            }
            dynamic rc = ctrlVisual.NativeObject;
            if (rc == null) { SetStatus("RobotController native object not found"); yield break; }

            string toolInfo = AssignTool((object)rc, V(ToolName.Value));
            try { rc.ScanRobot(true); } catch (Exception e) { print("RobotCell: ScanRobot failed: " + e.Message); }
            Visual tcp = rc.TCP as Visual;
            SetStatus("Tool: " + toolInfo + "; TCP = " + (tcp == null ? "null" : tcp.Name));
            yield return Wait.ForSeconds(0.2);
            if (tcp == null) { SetStatus("Controller has no TCP after assigning tool (" + toolInfo + ")"); yield break; }
            Visual tip = V(ToolTipName.Value);
            string tcpSource = "controller TCP";
            if (tcp == null) { tcp = V(FlangeName.Value); tcpSource = "flange (controller TCP empty)"; }
            if (tcp == null || tip == null) { SetStatus("Cannot find TCP / tool tip"); yield break; }
            ComputeDownOrientation(tcp, tip);
            SetStatus("Ready. TCP = " + tcp.Name + " [" + tcpSource + "], tool offset " + toolOffset.ToString("0.000") + " m");
            yield return Wait.ForSeconds(0.5);

            var scene = document.Scene;
            var skipped = new HashSet<Visual>();

            while (true) {
                Visual box = document.FindLoads(PalletZone)
                    .Where(l => l.Name.StartsWith("Carton") && l.Parent == scene && !skipped.Contains(l))
                    .OrderBy(l => Dist2(l.WorldLocation, DropPoint))
                    .FirstOrDefault();
                if (box == null) {
                    SetStatus("Pallet empty - waiting");
                    yield return Wait.ForSeconds(1.0);
                    continue;
                }

                var p = box.WorldLocation;
                var pick = new Vector3(p.X, p.Y + BoxHalf + 0.005f, p.Z);
                var pickAbove = new Vector3(p.X, pick.Y + ApproachHeight, p.Z);
                var dropAbove = new Vector3(DropPoint.X, DropPoint.Y + ApproachHeight, DropPoint.Z);

                // Reachability check before moving
                SetTarget(target, pick);
                bool okPick = rc.ValidatePTPMove(target);
                SetTarget(target, dropAbove);
                bool okDrop = rc.ValidatePTPMove(target);
                if (!okPick || !okDrop) {
                    SetStatus("Cannot reach " + (okPick ? "drop point" : box.Name) + " - skipping");
                    skipped.Add(box);
                    yield return Wait.ForSeconds(0.5);
                    continue;
                }

                // --- Pick ---
                SetStatus("Picking " + box.Name);
                SetTarget(target, pickAbove);
                foreach (var w in (IEnumerable)rc.MovePTPOverTime(target, TravelMoveTime.Value)) yield return w;
                SetTarget(target, pick);
                foreach (var w in (IEnumerable)rc.MoveLinOverTime(target, ApproachMoveTime.Value)) yield return w;
                rc.ActivateTool();
                yield return Wait.ForSeconds(GripTime.Value);
                SetTarget(target, pickAbove);
                foreach (var w in (IEnumerable)rc.MoveLinOverTime(target, ApproachMoveTime.Value)) yield return w;

                if (box.Parent == scene) {
                    // Vacuum did not take the box: release and skip it
                    rc.DeactivateTool();
                    SetStatus("Vacuum failed on " + box.Name + " - skipping");
                    skipped.Add(box);
                    continue;
                }

                // --- Move over the belt and wait for space ---
                SetStatus("Carrying " + box.Name);
                SetTarget(target, dropAbove);
                foreach (var w in (IEnumerable)rc.MovePTPOverTime(target, TravelMoveTime.Value)) yield return w;
                while (!BeltHasSpace()) {
                    SetStatus("Waiting for space on belt");
                    yield return Wait.ForSeconds(0.25);
                }

                // --- Place ---
                SetTarget(target, DropPoint);
                foreach (var w in (IEnumerable)rc.MoveLinOverTime(target, ApproachMoveTime.Value)) yield return w;
                rc.DeactivateTool();
                yield return Wait.ForSeconds(GripTime.Value);
                BoxesPlaced.Value = BoxesPlaced.Value + 1;
                SetTarget(target, dropAbove);
                foreach (var w in (IEnumerable)rc.MoveLinOverTime(target, ApproachMoveTime.Value)) yield return w;
                SetStatus("Placed " + box.Name);
            }
        }

        // Works out the TCP orientation in which the tool axis points straight down,
        // starting from the current TCP orientation. Tool axis = flange -> tool tip.
        void ComputeDownOrientation(Visual tcp, Visual tip) {
            Matrix m = tcp.WorldMatrix;
            m.M41 = 0; m.M42 = 0; m.M43 = 0;

            var flange = V(FlangeName.Value);
            Vector3 toolAxis = new Vector3(0f, 0f, -1f);
            if (flange != null) {
                var d = tip.WorldLocation - flange.WorldLocation;
                if (d.Length() > 1e-4f) { d.Normalize(); toolAxis = d; }
            }
            // Distance from the TCP being driven to the actual suction face
            toolOffset = (tip.WorldLocation - tcp.WorldLocation).Length();

            // Find the world rotation that turns the tool axis to (0,-1,0)
            Vector3 down = new Vector3(0f, -1f, 0f);
            Vector3 axis = Vector3.Cross(toolAxis, down);
            float dot = Vector3.Dot(toolAxis, down);
            Matrix q;
            if (axis.Length() < 1e-4f) {
                q = dot > 0 ? Matrix.Identity : Matrix.RotationX((float)Math.PI);
            } else {
                axis.Normalize();
                float angle = (float)Math.Acos(Math.Max(-1f, Math.Min(1f, dot)));
                q = Matrix.RotationAxis(axis, angle);
                // Check the sign convention; flip if it did not end up pointing down
                if (Vector3.Dot(Vector3.TransformNormal(toolAxis, q), down) < 0.99f)
                    q = Matrix.RotationAxis(axis, -angle);
            }
            downRotation = m * q;
            haveOrientation = true;
        }

        // Points the controller's "Tool" field at the vacuum tool, whatever its declared type is.
        string AssignTool(object rc, Visual toolVisual) {
            if (toolVisual == null) return "tool visual '" + ToolName.Value + "' not found";
            var t = rc.GetType();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var f = t.GetField("Tool", flags);
            var p = f == null ? t.GetProperty("Tool", flags) : null;
            Type ft = f != null ? f.FieldType : (p != null ? p.PropertyType : null);
            if (ft == null) return "no Tool member on " + t.Name;
            object current = f != null ? f.GetValue(rc) : p.GetValue(rc);

            object[] candidates = { toolVisual, toolVisual.NativeObject, new VisualReference(toolVisual) };
            // Direct assignment
            foreach (var c in candidates) {
                if (c != null && ft.IsInstanceOfType(c)) {
                    if (f != null) f.SetValue(rc, c); else p.SetValue(rc, c);
                    return "set " + ft.Name + " directly";
                }
            }
            // Wrapper with a Value property (e.g. SimplePropertyValue<T>)
            if (current != null) {
                var valueProps = current.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                    .Where(x => x.Name == "Value" && x.CanWrite && x.GetIndexParameters().Length == 0).ToList();
                foreach (var vp in valueProps) {
                    foreach (var c in candidates) {
                        if (c != null && vp.PropertyType.IsInstanceOfType(c)) {
                            vp.SetValue(current, c);
                            return "set Tool.Value (" + vp.PropertyType.Name + ")";
                        }
                    }
                }
                return "no writable Value matched (" + string.Join(",", valueProps.Select(x => x.PropertyType.Name)) + ")";
            }
            return "type " + ft.Name + " not matched";
        }

        // location = where the suction face should be; the driven TCP sits toolOffset above it
        void SetTarget(Visual target, Vector3 location) {
            Matrix m = downRotation;
            m.M41 = location.X; m.M42 = location.Y + toolOffset; m.M43 = location.Z; m.M44 = 1f;
            target.WorldMatrix = m;
        }

        static float Dist2(Vector3 a, Vector3 b) {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }
    }
}
