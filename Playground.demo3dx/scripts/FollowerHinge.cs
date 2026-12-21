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

[assembly:System.Reflection.AssemblyVersion("1.0.0.0")]

namespace Demo3D.Components
{

    [Auto]
    public class FollowerHinge
    {

        [Auto]
        protected static IBuilder app;
        [Auto]
        protected static Document document;
        [Auto]
        protected static PrintDelegate print;
        [Auto]
        protected static VectorDelegate vector;
        [Auto]
        CylinderVisual Owner;
        [Auto]
        CylinderVisual RotateVisual;
        [Auto]
        Vector3 LastPosition;
        [Auto]
        List<double> Steps;
        [Auto]
        ProcessAnimator _A;
        [Auto]
        Visual cVisual;
        [Auto]
        double cOffset;

        [DefaultValue(true), Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<bool> Enabled;

        [DefaultValue(1.0), Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<double> DirectionMultiplier;

        [DefaultValue(false), Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<bool> EnabledInSimulationMode;

        [DefaultValue(10), Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<int> SmoothingSteps;

        [Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<VisualReference> ContextVisual;

        [DefaultValue(true), Description(""), Category("Control")]
        [Auto]
        SimplePropertyValue<bool> ShowIndicator;

        public FollowerHinge(CylinderVisual sender)
        {
            sender.SetNativeObject(this);
            Owner = sender;
            RotateVisual = FindCreateRotor(sender);
            SetContextVisual();

            LastPosition = cVisual.WorldLocation;
            InitSteps();
            SetOnMovedEvents(false);
            SetOnMovedEvents(true);
        }

        void SetContextVisual()
        {
            cVisual = ContextVisual.Value == null ? Owner : ContextVisual.Value;
        }

        void InitSteps()
        {
            Steps = new List<double>();
            var smoothing = SmoothingSteps.Value;
            if (smoothing < 1) { smoothing = 1; }
            for (int i = 0; i < smoothing; i++)
            {
                Steps.Add(90.0);
            }
        }

        [Auto]
        void OnReset(Visual sender)
        {
            SetContextVisual();
            RotateVisual = FindCreateRotor(sender);
            LastPosition = cVisual.WorldLocation;
            InitSteps();

            SetOnMovedEvents(true);
            SetIndicator(this.ShowIndicator.Value);
        }

        [Auto]
        void OnInitialize(Visual sender)
        {
            SetContextVisual();
            InitSteps();
            SetOnMovedEvents(false);
            RotateVisual = FindCreateRotor(sender);
            document.Run(() => StartAnimator());
        }

        void StartAnimator()
        {
            LastPosition = cVisual.WorldLocation;
            if (!Enabled.Value || !SimEnabled() || Owner.IsDeleted()) { return; }
            _A = new Demo3D.Visuals.ProcessAnimator(Owner, 99999, (_a) => Update(_a), String.Empty);
            RotateVisual.Animators.Add(_A);
            _A.Start();
        }

        void Update(ProcessAnimator a)
        {
            Solve();
        }
        void Update()
        {
            Solve();
        }
        void Solve()
        {
            var pos = cVisual.WorldLocation;
            var delta = LastPosition - pos;
            if (delta.Length() < 0.05) { return; }

            var vec = Owner.TransformFromWorldNormal(delta);
            var ang = Util.Degrees(Util.AngleYOf(vec));
            if (ang < 0.0) { ang = ang + 180.0; }
            Steps.Add(ang);
            Steps.RemoveAt(0);
            var avgAng = Steps.Average();

            RotateVisual.RotationDegrees = vector(0, DirectionMultiplier.Value * (avgAng - 90), 0);
            LastPosition = pos;
        }


        void _OnMoved(Visual sender, MatrixUpdateType type)
        {
            Solve();
        }

        [Auto]
        void OnAfterPropertyUpdated(CylinderVisual sender, String name)
        {
            RotateVisual = FindCreateRotor(sender);
            SetIndicator(this.ShowIndicator.Value);
        }

        CylinderVisual FindCreateRotor(Visual parent)
        {
            var rotor = parent.FindImmediateChild("RotateVisual") as CylinderVisual;
            if (rotor == null)
            {
                rotor = document.CreateVisual("CylinderVisual") as CylinderVisual;
                rotor.Reparent(parent);
                rotor.Name = "RotateVisual";
                rotor.Type = "RotateVisual";
                rotor.SelectParentWhenPicked = true;
                rotor.CastsShadow = false;
            }
            rotor.Radius = Owner.Radius;
            rotor.RotationDegrees = vector(0, 0, 0);
            rotor.Location = vector(0, 0, 0);
            rotor.Length = Owner.Length;
            rotor.PropertiesUpdated();
            return rotor;
        }

        [Auto]
        void OnEnabledUpdated(CylinderVisual sender, Boolean value, Boolean oldValue)
        {
            if (!app.Running)
            {
                SetOnMovedEvents(value);
            }
            else {
                if (_A != null)
                {
                    _A.ForceComplete();
                    _A.Dispose();
                    _A = null;
                }
                StartAnimator();
            }
        }

        bool SimEnabled()
        {
            return (document.PhysicsEnabled || EnabledInSimulationMode.Value || (!EnabledInSimulationMode.Value && app.RunMode != RunMode.Fast));
        }

        void SetOnMovedEvents(bool install)
        {
            Owner.OnMoved.NativeListeners -= _OnMoved;
            Owner.OnParentMoved.NativeListeners -= _OnMoved;
            if (install && (Enabled.Value && SimEnabled()))
            {
                Owner.OnMoved.NativeListeners += _OnMoved;
                Owner.OnParentMoved.NativeListeners += _OnMoved;
            }
        }

        [Auto]
        void OnShowIndicatorUpdated(CylinderVisual sender, bool value, bool oldValue)
        {
            SetIndicator(value);
        }

        void SetIndicator(bool value)
        {
            var ind = RotateVisual.FindImmediateChild("Indicator");
            if (value)
            {
                ind = FindCreateIndicator();
            }
            else {
                if (ind != null)
                {
                    document.DestroyVisual(ind);
                }
            }
        }

        CylinderVisual FindCreateIndicator()
        {

            var g = RotateVisual.FindImmediateChild("Indicator") as CylinderVisual;
            if (g == null)
            {
                g = document.CreateVisual("CylinderVisual") as CylinderVisual;
                g.Reparent(RotateVisual);
                g.Name = "Indicator";
                g.Type = "Indicator";
                g.RotationDegrees = vector(0, 0, 0);
                g.Location = vector(0, 0, 0);
                g.SelectParentWhenPicked = true;
                g.CastsShadow = false;
            }

            var l = Owner.Length;
            var r = Owner.Radius * 1.8;

            g.Length = 0.001;
            g.Angle = 30;
            g.Radius = r;
            g.StartAngle = 165;
            g.Material.Color = Color.Lime;
            g.LocationY = (l / 2) + 0.001;
            g.LocationZ = r / 2;

            return g;
        }

    }
}