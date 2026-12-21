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
    /// Queue logic for the two belts.
    ///  - InfeedConveyor works as an accumulating queue: every box placed on it is moved along
    ///    the belt to the next free slot (front slot at the belt end). When the AGV takes the
    ///    front box, the remaining boxes advance one slot. Boxes in the queue have physics off,
    ///    so they cannot be pushed off the belt.
    ///  - OutfeedConveyor is the delivery point: a box reaching its end is counted as delivered
    ///    and parked out of sight (RobotCell puts it back on the pallet on reset).
    /// </summary>
    [Auto] public class ConveyorQueue {
        [Auto] Document document;
        [Auto] PrintDelegate print;

        [DefaultValue("InfeedConveyor"), Category("Queue")]
        [Auto] SimplePropertyValue<string> InfeedName;

        [DefaultValue("OutfeedConveyor"), Category("Queue")]
        [Auto] SimplePropertyValue<string> OutfeedName;

        [DefaultValue(0.5), Category("Queue"), Description("Speed at which boxes travel along the infeed queue (m/s)")]
        [Auto] SimplePropertyValue<double> QueueSpeed;

        [DefaultValue(0), Category("Queue")]
        [Auto] SimplePropertyValue<int> BoxesInQueue;

        [DefaultValue(0), Category("Queue")]
        [Auto] SimplePropertyValue<int> BoxesDelivered;

        // Infeed geometry (belt along +Z at x = 0, end at z = -3.25, top at y = 0.83)
        const float FrontSlotZ = -3.49f;    // box centre at the front of the queue
        const float SlotPitch = 0.42f;      // 0.40 m box + gap
        const float BoxCentreY = 1.03f;
        static readonly BBox InfeedBelt = BBox.FromPoints(new[] {
            new Vector3(-0.3f, 0.85f, -6.25f), new Vector3(0.3f, 1.25f, -3.2f) });
        // End of the outfeed (end of OutfeedConveyor at z = 5.05)
        static readonly BBox OutfeedEnd = BBox.FromPoints(new[] {
            new Vector3(-0.3f, 0.85f, 4.75f), new Vector3(0.3f, 1.25f, 5.1f) });

        static readonly Vector3 ParkLocation = new Vector3(-6f, -2f, 0f);

        const int Capacity = 5;             // slots that stay clear of the robot drop point
        const float EntryClearZ = -5.3f;    // a box behind this is still leaving the drop point

        // ---- Used by the AGV (AGVShuttle) and the robot (RobotCell) ----

        /// <summary>The box waiting at the front of the infeed queue, or null.</summary>
        public Visual FrontBox {
            get {
                if (queue.Count == 0) return null;
                var b = queue[0];
                return Math.Abs(b.WorldLocation.Z - FrontSlotZ) < 0.02f ? b : null;
            }
        }

        /// <summary>True when the robot may put another box on the infeed.</summary>
        public bool CanAcceptBox {
            get { return queue.Count < Capacity && !queue.Any(b => b.WorldLocation.Z < EntryClearZ); }
        }

        // ---- Traffic control for the vehicles (AGVShuttle / AMRShuttle) ----
        // Each point of the one-way vehicle loop can be held by one vehicle at a time.
        readonly Dictionary<string, Visual> pointOwner = new Dictionary<string, Visual>();

        /// <summary>Reserve a loop point for a vehicle. False if another vehicle holds it.</summary>
        public bool TryReserve(string point, Visual vehicle) {
            Visual owner;
            if (pointOwner.TryGetValue(point, out owner) && owner != null && owner != vehicle) return false;
            pointOwner[point] = vehicle;
            return true;
        }

        /// <summary>Release a loop point held by the vehicle.</summary>
        public void Release(string point, Visual vehicle) {
            Visual owner;
            if (pointOwner.TryGetValue(point, out owner) && owner == vehicle) pointOwner.Remove(point);
        }

        readonly List<Visual> queue = new List<Visual>();
        readonly Dictionary<Visual, float> slotTarget = new Dictionary<Visual, float>();

        [Auto] void OnReset(Visual sender) {
            pointOwner.Clear();
            queue.Clear();
            slotTarget.Clear();
            BoxesInQueue.Value = 0;
            BoxesDelivered.Value = 0;
        }

        [Auto] IEnumerable OnInitialize(Visual sender) {
            queue.Clear();
            slotTarget.Clear();
            var scene = document.Scene;

            while (true) {
                // 1. Forget boxes that have left the queue (picked by the AGV)
                queue.RemoveAll(b => b.Parent != scene || !InfeedBelt.Contains(b.WorldLocation));

                // 2. Take over new boxes put on the infeed (still physical, not yet queued)
                var newBoxes = document.FindLoads(InfeedBelt)
                    .Where(l => l.Parent == scene && l.PhysicsEnabled && !queue.Contains(l))
                    .OrderByDescending(l => l.WorldLocation.Z);
                foreach (var b in newBoxes) {
                    b.PhysicsEnabled = false;
                    b.WorldRotationDegrees = new Vector3(0f, 0f, 0f);
                    queue.Add(b);
                    slotTarget.Remove(b);
                }

                // 3. Move every box to its slot (front box first)
                for (int i = 0; i < queue.Count; i++) {
                    var b = queue[i];
                    float z = FrontSlotZ - i * SlotPitch;
                    float current;
                    if (!slotTarget.TryGetValue(b, out current) || Math.Abs(current - z) > 1e-3f) {
                        slotTarget[b] = z;
                        b.MoveTo(new Vector3(0f, BoxCentreY, z), QueueSpeed.Value);
                    }
                }
                BoxesInQueue.Value = queue.Count;

                // 4. Outfeed: boxes reaching the end are delivered
                foreach (var l in document.FindLoads(OutfeedEnd).Where(l => l.Parent == scene && l.PhysicsEnabled).ToList()) {
                    // park below the floor, out of sight
                    l.PhysicsEnabled = false;
                    l.WorldLocation = ParkLocation;
                    BoxesDelivered.Value = BoxesDelivered.Value + 1;
                    print("ConveyorQueue: delivered " + l.Name);
                }

                yield return Wait.ForSeconds(0.1);
            }
        }
    }
}
