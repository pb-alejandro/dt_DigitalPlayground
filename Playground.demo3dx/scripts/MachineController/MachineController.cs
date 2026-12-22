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
    /// Gives the black-box Machine a processing time. The outfeed's stop blade holds each box
    /// at the belt end inside the machine, on the Controlled Load Deleter. When a box blocks
    /// the deleter, the machine waits ProcessTime seconds and then tells the deleter to
    /// delete it (DeleteLoads false -> true). The next box then moves up to the blade.
    ///
    /// With an outfeed conveyor set (OutfeedName), the box is NOT deleted: it is turned green
    /// ("processed") and set onto the start of the outfeed belt, which carries it away to a
    /// plain Load Deleter at its end. If the outfeed start is occupied, the box waits in the machine.
    /// </summary>
    [Auto] public class MachineController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue(20.0), Category("Machine"), Description("How long each box stays in the machine before it is consumed (s)")]
        [Auto] SimplePropertyValue<double> ProcessTime;

        [DefaultValue("MachineDeleter"), Category("Machine"), Description("Name of the Controlled Load Deleter inside the machine")]
        [Auto] SimplePropertyValue<string> DeleterName;

        [DefaultValue(""), Category("Machine"), Description("Outfeed conveyor that takes the processed box. Empty = delete the box")]
        [Auto] SimplePropertyValue<string> OutfeedName;

        [DefaultValue(0), Category("Machine"), Description("Boxes processed since reset")]
        [Auto] SimplePropertyValue<int> BoxesProcessed;

        [DefaultValue(""), Category("Machine"), Description("What the machine is doing")]
        [Auto] SimplePropertyValue<string> Status;

        static readonly Color ProcessedColor = Color.FromArgb(255, 46, 160, 67);   // processed boxes are green

        // True when no other load sits within 0.5 m of the hand-over point on the outfeed belt.
        bool OutfeedClear(Vector3 spot, float beltY, Visual self) {
            var zone = BBox.FromPoints(new Vector3[] {
                new Vector3(spot.X - 0.5f, beltY + 0.02f, spot.Z - 0.5f),
                new Vector3(spot.X + 0.5f, beltY + 0.8f, spot.Z + 0.5f) });
            foreach (Visual load in document.FindLoads(zone)) {
                if (load != null && load != self) return false;
            }
            return true;
        }

        [Auto] void OnReset(Visual sender) {
            BoxesProcessed.Value = 0;
            Status.Value = "Reset";
            var deleter = document.FindVisual(DeleterName.Value);
            if (deleter != null) deleter.SetProperty("DeleteLoads", false);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var deleter = document.FindVisual(DeleterName.Value) as PhysicsObject;
            if (deleter == null) { Status.Value = "Deleter '" + DeleterName.Value + "' not found"; yield break; }
            deleter.SetProperty("DeleteLoads", false);

            while (true) {
                if (!deleter.IsBlocked) {
                    Status.Value = "Waiting for a box";
                    yield return Wait.ForEvent(deleter.OnBlocked);
                    continue;   // check again: the box that triggered the event is now blocking
                }

                var box = deleter.BlockingLoad;
                Status.Value = "Processing " + (box != null ? box.Name : "box") + " (" + ProcessTime.Value + " s)";
                yield return Wait.ForSeconds(Math.Max(ProcessTime.Value, 0.0));

                var outfeed = string.IsNullOrEmpty(OutfeedName.Value) ? null : document.FindVisual(OutfeedName.Value);
                if (outfeed != null && box != null) {
                    // Hand the box over to the outfeed belt as a processed (green) box.
                    var flow = outfeed.TransformToWorld(new Vector3(1f, 0f, 0f)) - outfeed.WorldLocation;
                    flow = new Vector3(flow.X, 0f, flow.Z);
                    flow = flow * (1f / (float)Math.Sqrt(flow.X * flow.X + flow.Z * flow.Z));
                    var spot = outfeed.WorldLocation + flow * 0.4f;
                    while (!OutfeedClear(spot, outfeed.WorldLocation.Y, box)) {
                        Status.Value = "Waiting for space on " + OutfeedName.Value;
                        yield return Wait.ForSeconds(0.5);
                    }
                    box.PhysicsEnabled = false;
                    box.WorldLocation = new Vector3(spot.X, outfeed.WorldLocation.Y + 0.21f, spot.Z);
                    box.FadeToColorDeep(ProcessedColor, 0.0);
                    box.PhysicsEnabled = true;   // the outfeed belt takes it from here
                } else {
                    // Rising edge of DeleteLoads deletes the box on the deleter.
                    deleter.SetProperty("DeleteLoads", true);
                    yield return Wait.ForSeconds(0.1);
                    deleter.SetProperty("DeleteLoads", false);
                }
                BoxesProcessed.Value = BoxesProcessed.Value + 1;
                yield return Wait.ForSeconds(0.2);
            }
        }
    }
}
