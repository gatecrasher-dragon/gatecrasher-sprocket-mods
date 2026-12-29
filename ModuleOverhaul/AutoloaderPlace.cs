using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Access;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Turrets;
using UnityEngine;
using UnityEngine.Events;
using VehicleDesigner.Compartments.Design;

namespace ModuleOverhaul
{
    /// <summary>
    /// Turret ring panel shortcut (the ring's own panel): "Place autoloader" puts a Carousel Autoloader on the floor of the ring's turret basket,
    /// on the ring's axis, as wide as the basket floor, carried by the turret. It links to the gun on that turret by itself.
    /// One undo removes it.
    /// </summary>
    internal static class AutoloaderPlace
    {
        // Undo | Redo | Register | LockCamera | LockZoom, as Plate Fixes' Split mirror.
        private const VehicleOperationFlags OpFlags = (VehicleOperationFlags)0x37;
        private static readonly Vector3 RadioSize = new(0.317f, 0.178f, 0.206f);

        /// <summary>Placed parts still to be set down on the floor once their model exists (its origin is the bottom face).</summary>
        private static readonly List<(VehicleObject Obj, Vector3 Floor, Vector3 Up, float Since)> settle = new();

        [HarmonyPatch(typeof(Sprocket.Vehicles.Turrets.Editor.TurretRingEditor), nameof(Sprocket.Vehicles.Turrets.Editor.TurretRingEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static Sprocket.Vehicles.Turrets.Editor.TurretRingEditor shown;
            private static UnityAction place;
            private static UITooltip noTip;

            private static void Postfix(Sprocket.Vehicles.Turrets.Editor.TurretRingEditor __instance, IGUILayout layout)
            {
                try
                {
                    if (layout == null) return;
                    shown = __instance;
                    if (place == null)
                    {
                        noTip = new UITooltip("", "");
                        place = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => Place(shown)));
                    }
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    drawer.Button("Place autoloader", place, ref noTip);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Place autoloader button failed: {e.Message}"); }
            }
        }

        /// <summary>The basket floor of a ring: its centre (on the ring axis) and diameter; the ring itself when there is no basket.</summary>
        internal static void Floor(TurretRing turretRing, out Vector3 centre, out Vector3 up, out float diameter)
        {
            var ring = turretRing.transform;
            var motor = turretRing.motor;
            up = ring.up;
            centre = ring.position;
            diameter = 0f;
            try { diameter = turretRing.ringRadius * 2f; } catch { }
            var root = ring.root;
            var motors = root.GetComponentsInChildren<TraverseMotor>(true);
            TurretBasket best = null; float bestOff = float.MaxValue;
            try { best = turretRing.basket?.TryCast<TurretBasket>(); } catch { }
            if (best == null && motor != null) foreach (var b in root.GetComponentsInChildren<TurretBasket>(true))
            {
                if (b == null) continue;
                var d = b.transform.position - centre;
                float off = (d - Vector3.Dot(d, up) * up).magnitude;
                bool mine = AutoloaderLook.RingOf(b.transform, motors) == motor;
                if (!mine && off > 0.05f) continue;
                if (off < bestOff) { bestOff = off; best = b; }
            }
            if (best == null) return;
            try
            {
                var segs = best.BlueprintSlot?.Blueprint?.Segments;
                if (segs != null && segs.Length > 0)
                {
                    float depth = 0f;
                    for (int i = 0; i < segs.Length; i++) depth += segs[i].Depth * 0.001f;
                    diameter = segs[segs.Length - 1].Diameter * 0.001f;   // the bottom segment
                    var gen = best.generator?.TryCast<Sprocket.TurretBaskets.BasketGenerator>();
                    if (gen != null && gen.transform != null)
                    {
                        var lb = gen.LocalBounds;
                        centre = gen.transform.TransformPoint(new Vector3(lb.center.x, lb.min.y, lb.center.z));
                    }
                    else centre = best.transform.position - up * depth;
                    // Back onto the ring axis.
                    var d = centre - ring.position;
                    centre = ring.position + Vector3.Dot(d, up) * up;
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Place autoloader: basket read failed ({e.Message}); using the ring."); }
        }

        private static void Place(Sprocket.Vehicles.Turrets.Editor.TurretRingEditor editor)
        {
            try
            {
                var ring = editor?.Component;
                var turret = ring?.structure;
                if (turret == null) try { turret = ring?.motor?.ControlledTransform?.VehicleObject; } catch { }
                var ops = editor?.Gateway?.Editor?.VehicleOperations;
                if (ring == null || turret == null || ops == null)
                {
                    Plugin.Logger.LogWarning($"Place autoloader: missing {(ring == null ? "ring" : turret == null ? "turret structure" : "operation creator")}.");
                    return;
                }
                Floor(ring, out var floor, out var up, out float diameter);
                Plugin.Verb($"Place autoloader: ring on '{SafeName(turret)}', floor {floor}, diameter {diameter:0.00} m.");
                var def = Array.Find(Parts.All, d => d.Kind == ModuleKind.Autoloader && !d.Hidden);
                diameter = Mathf.Clamp(diameter, def.MinSize.x, def.MaxSize.x);
                // As wide as the floor allows while its lift station stays within ramming reach of the breech.
                var motor = ring.motor;
                if (motor != null)
                {
                    float fit = AutoloaderLook.FitRadius(def.Al, motor, floor, up, diameter * 0.5f, out string why);
                    if (fit > 0f) diameter = Mathf.Max(def.MinSize.x, fit * 2f);
                    else Plugin.Logger.LogWarning($"Place autoloader: no size fits this gun ({why}); placing it at the basket's width.");
                }
                var ringRot = ring.transform.rotation;

                int group = ops.GetNewGroupID();
                var inst = ops.Instantiate(def.Guid, group);
                var made = inst?.instances;
                if (made == null || made.Length == 0) { Plugin.Logger.LogWarning("Place autoloader: the part was not created."); return; }
                var soft = made[0];
                var targets = new Il2CppReferenceArray<ISoftVehicleObject>(1);
                targets[0] = soft;
                ops.SetParent(turret.GetReference(), targets, group);

                var callbacks = new VehicleOperationCallbacks
                {
                    Execute = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<IVehicleOperatorContext, VehicleOPExecutionResult>>(
                        new Func<IVehicleOperatorContext, VehicleOPExecutionResult>(_ => Apply(soft, floor, up, ringRot, diameter, def))),
                    Revert = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(new Action<IVehicleOperatorContext>(_ => { })),
                    Cancel = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(new Action<IVehicleOperatorContext>(_ => { })),
                    Release = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(new Action<IVehicleOperatorContext>(_ => { })),
                };
                ops.CreateOp("Place autoloader", ref callbacks, OpFlags, group, VehicleOpExecutionMode.Synchronous);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Place autoloader failed: {e}"); }
        }

        private static string SafeName(VehicleObject o) { try { return o.name; } catch { return "?"; } }

        private static VehicleOPExecutionResult Apply(ISoftVehicleObject soft, Vector3 floor, Vector3 up, Quaternion rot, float diameter, Parts.Def def)
        {
            try
            {
                var obj = soft.Object;
                var vt = obj?.VehicleTransform;
                if (vt == null) return VehicleOPExecutionResult.Cancelled;
                // Local to the turret it now hangs from: the battle copy is rebuilt from the local transform.
                var pvt = vt.Parent;
                if (pvt != null)
                {
                    var pw = pvt.transform;
                    vt.SetLocalPositionAndRotation(pw.InverseTransformPoint(floor), Quaternion.Inverse(pw.rotation) * rot);
                }
                else { vt.Rotation = rot; vt.Position = floor; }
                Plugin.Logger.LogInfo($"Place autoloader: parent '{(pvt != null ? pvt.name : "none")}', local {vt.LocalPosition} rotation {vt.LocalRotation.eulerAngles}, world {obj.transform.position}.");
                vt.Scale = new Vector3(diameter / RadioSize.x, Parts.AutoloaderSizeY / RadioSize.y, diameter / RadioSize.z);
                vt.ReclampScale();
                settle.Add((obj, floor, up, Time.unscaledTime));
                Plugin.Logger.LogInfo($"Place autoloader: {diameter:0.00} m carousel on the basket floor at {floor}.");
                return VehicleOPExecutionResult.Executed;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Place autoloader apply failed: {e}");
                return VehicleOPExecutionResult.Cancelled;
            }
        }

        /// <summary>Sets placed carousels down so their bottom face, not their pivot, is on the floor.</summary>
        internal static void Tick()
        {
            for (int i = settle.Count - 1; i >= 0; i--)
            {
                var (obj, floor, up, since) = settle[i];
                try
                {
                    if (obj == null || !obj || Time.unscaledTime - since > 3f) { settle.RemoveAt(i); continue; }
                    var radio = obj.GetComponentInChildren<Sprocket.Vehicles.Radios.Radio>(true);
                    if (radio == null || BakedLook.GameModel(radio) == null) continue;
                    BakedLook.Anchor(radio, out var bottom, out _, out _);
                    float dy = Vector3.Dot(floor - bottom, up);
                    if (Mathf.Abs(dy) > 0.002f) obj.VehicleTransform.Position += up * dy;
                    settle.RemoveAt(i);
                }
                catch { settle.RemoveAt(i); }
            }
        }
    }
}
