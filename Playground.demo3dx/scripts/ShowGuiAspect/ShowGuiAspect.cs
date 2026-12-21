using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Input;
using Demo3D.Common;
using Demo3D.Visuals;

namespace Demo3D.Components 
{
    public interface IShowGui
    {
        void ShowGui(params object[] args);

        object[] GetArgs();
    }

    public class ShowGuiAspect : VisualAspect, IInputEventHandler
    {
        protected override void OnEnabled()
        {
            base.OnEnabled();
        }
        protected override void OnDisabled()
        {
            base.OnDisabled();
        }

        private bool hasCapturedMouse;

        public bool HasCapturedMouse
        {
            get { return hasCapturedMouse; }
            set { hasCapturedMouse = value; }
        }

        public void Key(System.Windows.Forms.KeyEventArgs e, bool isDown, ref bool handled)
        {
        }

        public void KeyPress(KeyPressEventArgs e)
        {
        }

        public void MouseDown(Demo3DMouseEventArgs e)
        {
            if (IsEnabled)
            {
                var objectWithGui = Visual.NativeObject as IShowGui;
                List<VisualAspect> visualAspects = new List<VisualAspect>();
                foreach (var va in Visual.AllAspects.Where(x => x is VisualAspect))
                {
                    visualAspects.Add((VisualAspect)va);
                }

                var showGuiAspects = visualAspects.Where(x => x.Name == nameof(ShowGuiAspect));
                if (showGuiAspects.Count() > 1)
                {
                    Logger.Log("Warning", $"Multiple {nameof(ShowGuiAspect)} detected");
                }

                if (objectWithGui == null)
                {
                    Logger.Log("Warning", $"Could not cast {Visual}.NativeObject to type {nameof(IShowGui)}.");
                }
                else
                {
                    objectWithGui.ShowGui(objectWithGui.GetArgs());
                }
            }
        }

        public void MouseDrag(DragInfo dragInfo, Demo3DMouseEventArgs e) { }

        public void MouseEnter(Demo3DMouseEventArgs e) { }

        public void MouseHover(Demo3DMouseEventArgs e) { }

        public void MouseLeave(Demo3DMouseEventArgs e) { }

        public void MouseMove(Demo3DMouseEventArgs e) { }

        public void MouseUp(Demo3DMouseEventArgs e) { }

        public void Shortcut(ExecutedRoutedEventArgs e) { }

    }
}