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
    /// Truck arrival. At the start of the run the truck waits ArrivalDelay seconds, then drives
    /// from StartPoint along the road to ParkPoint (x,z in world metres) and stops there.
    /// It always faces +X (towards the truck bay). The motion is scripted: the vehicle library
    /// does not work in this model.
    /// </summary>
    [Auto] public class TruckController {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("Truck"), Category("Truck"), Description("Name of the truck visual")]
        [Auto] SimplePropertyValue<string> TruckName;

        [DefaultValue("-31,-7"), Category("Truck"), Description("Where the truck starts, x,z in world metres")]
        [Auto] SimplePropertyValue<string> StartPoint;

        [DefaultValue("-8.5,-7"), Category("Truck"), Description("Where the truck parks (centre of the tractor), x,z in world metres")]
        [Auto] SimplePropertyValue<string> ParkPoint;

        [DefaultValue(3.0), Category("Truck"), Description("Driving speed (m/s)")]
        [Auto] SimplePropertyValue<double> TravelSpeed;

        [DefaultValue(1.5), Category("Truck"), Description("Acceleration and braking (m/s2)")]
        [Auto] SimplePropertyValue<double> Acceleration;

        [DefaultValue(0.0), Category("Truck"), Description("Seconds after the run starts before the truck drives in")]
        [Auto] SimplePropertyValue<double> ArrivalDelay;

        [DefaultValue(false), Category("Truck"), Description("True while the truck is parked at the bay")]
        [Auto] SimplePropertyValue<bool> Parked;

        [DefaultValue(""), Category("Truck"), Description("What the truck is doing")]
        [Auto] SimplePropertyValue<string> Status;

        static bool TryPoint(string text, out float x, out float z) {
            x = 0f; z = 0f;
            var parts = (text ?? "").Split(',');
            if (parts.Length != 2) return false;
            return float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                && float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        }

        // Put the truck at the start of the road, facing +X.
        bool PlaceAtStart(Visual truck) {
            float x, z;
            if (!TryPoint(StartPoint.Value, out x, out z)) { Status.Value = "StartPoint must be x,z"; return false; }
            truck.WorldLocation = new Vector3(x, truck.WorldLocation.Y, z);
            truck.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
            return true;
        }

        [Auto] void OnReset(Visual sender) {
            Parked.Value = false;
            Status.Value = "Reset";
            var truck = document.FindVisual(TruckName.Value);
            if (truck != null) PlaceAtStart(truck);
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            var truck = document.FindVisual(TruckName.Value);
            if (truck == null) { Status.Value = "Truck '" + TruckName.Value + "' not found"; yield break; }
            float px, pz;
            if (!TryPoint(ParkPoint.Value, out px, out pz)) { Status.Value = "ParkPoint must be x,z"; yield break; }
            if (!PlaceAtStart(truck)) yield break;
            Parked.Value = false;

            if (ArrivalDelay.Value > 0.0) {
                Status.Value = "Waiting to arrive";
                yield return Wait.ForSeconds(ArrivalDelay.Value);
            }

            Status.Value = "Driving to the bay";
            var target = new Vector3(px, truck.WorldLocation.Y, pz);
            double t = truck.MoveTo(target, Math.Max(TravelSpeed.Value, 0.1), Math.Max(Acceleration.Value, 0.1), Math.Max(Acceleration.Value, 0.1));
            yield return Wait.ForSeconds(Math.Max(t, 0.01));

            Parked.Value = true;
            Status.Value = "Parked at the bay";
        }
    }
}
