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

namespace Demo3D.Components {

    [Auto] public class FollowerWheel {

        [Auto] protected static IBuilder app;
        [Auto] protected static Document document;
        [Auto] protected static PrintDelegate print;
        [Auto] protected static VectorDelegate vector;
        [Auto] CylinderVisual Owner;
        [Auto] CylinderVisual RotateVisual;
        [Auto] double LinearToRotationFactor;
        [Auto] Visual cVisual;
        [Auto] Vector3 LastPosition;
        [Auto] ProcessAnimator _A;
        
        [DefaultValue(true), Description(""), Category("Control")]
        [Auto] SimplePropertyValue<bool> Enabled;
        
        [DefaultValue(false), Description(""), Category("Control")]
        [Auto] SimplePropertyValue<bool> EnabledInSimulationMode;
        
        [DefaultValue(1.0), Description(""), Category("Control")]
        [Auto] SimplePropertyValue<double> DirectionMultiplier;
        
        [Description(""), Category("Control")]
        [Auto] SimplePropertyValue<VisualReference> ContextVisual;
        
        [DefaultValue(true), Description(""), Category("Control")]
        [Auto] SimplePropertyValue<bool> ShowIndicator;
        
        public FollowerWheel(CylinderVisual sender) {
            sender.SetNativeObject( this );
            Owner = sender;
            RotateVisual = FindCreateRotor( sender );
            SetContextVisual();
            SetRotationFactor();
            LastPosition = sender.WorldLocation;
            SetOnMovedEvents( false );
            SetOnMovedEvents( true );
        }
        
        void SetRotationFactor(){
            LinearToRotationFactor =  (1.0/((Math.PI * (Owner.Radius * 2.0))/360.0)) * this.DirectionMultiplier.Value;
        }
        
        void SetContextVisual(){
            cVisual = ContextVisual.Value == null ? Owner : ContextVisual.Value;
        }
        
        [Auto] void OnReset(Visual sender) {
            SetContextVisual();
            RotateVisual = FindCreateRotor( sender );
            
            SetRotationFactor();
            LastPosition = cVisual.WorldLocation;
            
            SetOnMovedEvents( true );
            SetIndicator( this.ShowIndicator.Value );
        }

        [Auto] void OnInitialize(Visual sender) {
            SetContextVisual();
            SetOnMovedEvents( false );
            RotateVisual = FindCreateRotor( sender );
            document.Run( ()=> StartAnimator() );
        }
        
        void StartAnimator(){
            SetRotationFactor();
            LastPosition = cVisual.WorldLocation;
            if ( !Enabled.Value || !SimEnabled() || Owner.IsDeleted()) { return; }
            _A = new Demo3D.Visuals.ProcessAnimator( Owner, 99999, (_a) => Update(_a), String.Empty );
            RotateVisual.Animators.Add( _A );
            _A.Start();
        }
        
        void Update( ProcessAnimator a ){
            Solve();
        }
        void Update(){
            Solve();    
        }
        
        void Solve(){
            var pos = cVisual.WorldLocation;
            var delta = LastPosition - pos;   
            
            var dist = Owner.TransformFromWorldNormal( delta ).Z;
            var deg = dist * LinearToRotationFactor;
            
            RotateVisual.RotateByImmediate(Axis.Y, deg);
            LastPosition = pos;
        }
         
        void _OnMoved( Visual sender, MatrixUpdateType type ) {
            Solve();
        }

        [Auto] void OnAfterPropertyUpdated(CylinderVisual sender, String name) {
            RotateVisual = FindCreateRotor( sender );
            SetRotationFactor();
            SetIndicator( this.ShowIndicator.Value );
        }
        
        CylinderVisual FindCreateRotor( Visual parent ){
            var rotor = parent.FindImmediateChild( "RotateVisual" ) as CylinderVisual;
            if ( rotor == null ){
                rotor = document.CreateVisual( "CylinderVisual" ) as CylinderVisual;
                rotor.Reparent( parent );
                rotor.Name = "RotateVisual";
                rotor.Type = "RotateVisual";
                rotor.SelectParentWhenPicked = true;
                rotor.CastsShadow = false;
            }
                rotor.Radius = Owner.Radius;
                rotor.RotationDegrees = vector(0,0,0);
                rotor.Location = vector(0,0,0);
                rotor.Length = Owner.Length;
                rotor.PropertiesUpdated();
            return rotor;
        }
        
        [Auto] void OnEnabledUpdated(CylinderVisual sender, Boolean value, Boolean oldValue) {
            if ( !app.Running ){
                SetOnMovedEvents( value );
            }
            else{
                if ( _A != null ){
                    _A.ForceComplete();
                    _A.Dispose();
                    _A = null;                    
                }
                StartAnimator();
            }
        }

        bool SimEnabled(){
            return (document.PhysicsEnabled || EnabledInSimulationMode.Value || (!EnabledInSimulationMode.Value && app.RunMode != RunMode.Fast ) );
        }
        
        void SetOnMovedEvents( bool install ){
            Owner.OnMoved.NativeListeners -= _OnMoved;
            Owner.OnParentMoved.NativeListeners -= _OnMoved;
            if ( install && (Enabled.Value && SimEnabled() ) ){      
                Owner.OnMoved.NativeListeners += _OnMoved;
                Owner.OnParentMoved.NativeListeners += _OnMoved;
            }
        }
        
        [Auto] void OnShowIndicatorUpdated(CylinderVisual sender,  bool value,  bool oldValue) {
               SetIndicator( value );
        }

        void SetIndicator( bool value ){
            var ind = RotateVisual.FindImmediateChild("Indicator");
            if ( value ){
                ind = FindCreateIndicator();
            }
            else{
                if ( ind != null ){
                    document.DestroyVisual( ind );   
                }
            }
        }
        
        GroupObject FindCreateIndicator(){
        
            var g = RotateVisual.FindImmediateChild("Indicator") as GroupObject;
            if ( g == null ){
                g = GetNewIndicator();
            }
        
            var l = Owner.Length;
            var r = Owner.Radius*0.95;
            var ir = r*0.85;
            
            foreach ( Visual c in g.ChildrenAsList() ){
                var cyl = c as CylinderVisual;
                    cyl.Radius = r;
                    cyl.InnerRadius = ir;
                    cyl.PropertiesUpdated("Radius");
            }
            g.LocationY = (l/2) + 0.001;
            return g;
        }
        
        GroupObject GetNewIndicator(){
            var cylinders = new List<Visual>();
            for ( int i = 0; i < 4; i ++ ){
                var c = document.CreateVisual("CylinderVisual") as CylinderVisual;
                c.Name = "IndicatorSegment" + i.ToString();
                c.Type = "IndicatorSegment";
                c.Angle = 90;
                c.Length = 0.001;
                c.StartAngle = i * 90;
                c.Material.Color = i%2 == 0 ? Color.Black : Color.Lime;
                c.CastsShadow = false;
                cylinders.Add( c );
            }

            var g = new GroupObject( cylinders, true );
            g.Reparent( RotateVisual );
            g.RotationDegrees = vector(0,0,0);
            g.Location = vector(0,0,0);
            g.Name = "Indicator";
            g.Type = "Indicator";
            g.SelectParentWhenPicked = true;
            return g;
        }
    }
}