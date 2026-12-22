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
    /// </summary>
    [Auto] public class MachineController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue(20.0), Category("Machine"), Description("How long each box stays in the machine before it is consumed (s)")]
        [Auto] SimplePropertyValue<double> ProcessTime;

        [DefaultValue("MachineDeleter"), Category("Machine"), Description("Name of the Controlled Load Deleter inside the machine")]
        [Auto] SimplePropertyValue<string> DeleterName;

        [DefaultValue(0), Category("Machine"), Description("Boxes processed since reset")]
        [Auto] SimplePropertyValue<int> BoxesProcessed;

        [DefaultValue(""), Category("Machine"), Description("What the machine is doing")]
        [Auto] SimplePropertyValue<string> Status;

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

                // Rising edge of DeleteLoads deletes the box on the deleter.
                deleter.SetProperty("DeleteLoads", true);
                yield return Wait.ForSeconds(0.1);
                deleter.SetProperty("DeleteLoads", false);
                BoxesProcessed.Value = BoxesProcessed.Value + 1;
            }
        }
    }
}
