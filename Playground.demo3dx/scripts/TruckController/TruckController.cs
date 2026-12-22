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
    /// truck has parked. Empty = the creator is not touched.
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
            if (string.IsNullOrEmpty(CreatorName.Value)) return;
            var creator = document.FindVisual(CreatorName.Value);
            if (creator != null) creator.SetProperty("ReleaseEnabled", on);
        }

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
            Status.Value = "Reset";
            SetCreator(false);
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
        }
    }
}
