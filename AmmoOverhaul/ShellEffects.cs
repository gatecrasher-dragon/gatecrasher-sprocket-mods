using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>Shell events that can carry effects and sounds.</summary>
    public enum ShellEvent
    {
        /// <summary>Shell struck armour (the game plays this alongside the outcome below).</summary>
        ArmourHit,
        Penetration,
        /// <summary>Stopped by the armour (bounce / embedded, no penetration).</summary>
        NonPenetration,
        Ricochet,
        /// <summary>Edge clip: the shell's rim met an armour edge and glanced off (this mod's volumetric shells; no vanilla effect).</summary>
        EdgeGlance,
        /// <summary>Burst of an APHE / APC-HE / HE / HEAT shell.</summary>
        Explosion,
        /// <summary>Hit on terrain or a non-vehicle object.</summary>
        EnvironmentImpact,
    }

    /// <summary>Parts of a vanilla effect that can be suppressed.</summary>
    [Flags]
    public enum VanillaEffectParts
    {
        None = 0,
        /// <summary>The particle (VFX) effect.</summary>
        Visual = 1,
        Sound = 2,
        /// <summary>The impact mark / hole decal.</summary>
        Decal = 4,
        All = Visual | Sound | Decal,
    }

    public struct ShellEventInfo
    {
        public ShellEvent Event;
        /// <summary>Ammo type label: "AP", "APHE", "HE", "HEAT", "APC", "APC-HE", "APCR"; "Unknown" if the shell could not be identified.</summary>
        public string AmmoType;
        public Vector3 Position;
        public Vector3 Normal;
        /// <summary>The shell's velocity into the hit. Ricochet: the approach that mirrors across the face onto
        /// <see cref="Departure"/> (the game passes the velocity the shell leaves with).</summary>
        public Vector3 Velocity;
        /// <summary>Ricochet: the velocity the shell leaves the face with; otherwise the same as <see cref="Velocity"/>.</summary>
        public Vector3 Departure;
        /// <summary>Transform the vanilla effect would attach to (may be null).</summary>
        public Transform Parent;
        public float CalibreMm;
        /// <summary>Diameter of what goes through the armour (mm): the core or rod of a subcalibre round, else the calibre.</summary>
        public float PenetratorMm;
        /// <summary>Which parts of the vanilla effect were suppressed for this event.</summary>
        public VanillaEffectParts Suppressed;
    }

    /// <summary>
    /// Per-shell-type effects and sounds. Every projectile effect in the game goes through
    /// ProjectileFunction.NewEffect; this mod knows which ammo type is hitting while it runs, so another
    /// mod can suppress the vanilla effect (or only its particles, sound or decal) per ammo type and
    /// event, and play its own in <see cref="Register"/> handlers. Handlers run after the vanilla
    /// effect (if any) on the main thread.
    /// </summary>
    public static class ShellEffects
    {
        /// <summary>The ammo type labels this mod uses.</summary>
        public static IReadOnlyList<string> AmmoTypes => AmmoKinds.Labels;

        /// <summary>Raised for every shell event, after the vanilla effect and the registered handlers.</summary>
        public static event Action<ShellEventInfo> EventRaised;

        private static readonly Dictionary<(string, ShellEvent), List<Action<ShellEventInfo>>> handlers = new();
        private static readonly Dictionary<(string, ShellEvent), VanillaEffectParts> suppressed = new();
        private const string Any = "*";

        private static string Key(string ammoType) => string.IsNullOrEmpty(ammoType) ? Any : ammoType.ToUpperInvariant();

        /// <summary>Calls the handler for this ammo type (null = every type) and event.</summary>
        public static void Register(string ammoType, ShellEvent evt, Action<ShellEventInfo> handler)
        {
            if (handler == null) return;
            var key = (Key(ammoType), evt);
            if (!handlers.TryGetValue(key, out var list)) handlers[key] = list = new List<Action<ShellEventInfo>>();
            list.Add(handler);
        }

        public static void Unregister(string ammoType, ShellEvent evt, Action<ShellEventInfo> handler)
        {
            if (handlers.TryGetValue((Key(ammoType), evt), out var list)) list.Remove(handler);
        }

        /// <summary>Suppresses these parts of the vanilla effect for this ammo type (null = every type) and event. None restores it.</summary>
        public static void SuppressVanilla(string ammoType, ShellEvent evt, VanillaEffectParts parts = VanillaEffectParts.All)
        {
            var key = (Key(ammoType), evt);
            if (parts == VanillaEffectParts.None) suppressed.Remove(key);
            else suppressed[key] = parts;
        }

        private static readonly List<Func<string, ShellEvent, VanillaEffectParts>> providers = new();

        /// <summary>Adds a live rule (asked for every event, ORed with the others): for parts that depend on a setting.</summary>
        public static void AddSuppression(Func<string, ShellEvent, VanillaEffectParts> rule) => providers.Add(rule);

        public static VanillaEffectParts SuppressedFor(string ammoType, ShellEvent evt)
        {
            var parts = VanillaEffectParts.None;
            if (suppressed.TryGetValue((Any, evt), out var all)) parts |= all;
            if (ammoType != null && suppressed.TryGetValue((Key(ammoType), evt), out var own)) parts |= own;
            foreach (var p in providers) { try { parts |= p(ammoType, evt); } catch { } }
            return parts;
        }

        // ---- internals ----

        /// <summary>Ammo type of the shell being processed (set around the AP function's hit methods); -1 = unknown.</summary>
        internal static int CurrentKind = -1;
        /// <summary>Penetrator diameter of the shell being processed, in calibres (1 = full calibre).</summary>
        internal static float CurrentPenetratorCal = 1f;

        internal static string CurrentLabel => CurrentKind >= 0 ? AmmoKinds.Label(CurrentKind) : "Unknown";

        /// <summary>Raises an event with no vanilla effect (edge glances) or after one.</summary>
        internal static void Raise(ShellEventInfo info)
        {
            if (info.AmmoType == null) info.AmmoType = CurrentLabel;
            Call(handlers, (Any, info.Event), info);
            Call(handlers, (Key(info.AmmoType), info.Event), info);
            try
            {
                if (EventRaised != null)
                    foreach (var d in EventRaised.GetInvocationList())
                        using (Hitch.Time($"{d.Method.DeclaringType?.Name} {info.Event}")) ((Action<ShellEventInfo>)d)(info);
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Shell effect listener failed: {e.Message}"); }
        }

        private static void Call(Dictionary<(string, ShellEvent), List<Action<ShellEventInfo>>> map, (string, ShellEvent) key, ShellEventInfo info)
        {
            if (!map.TryGetValue(key, out var list)) return;
            foreach (var h in list.ToArray())
            {
                try { h(info); }
                catch (Exception e) { Plugin.Logger.LogWarning($"Shell effect handler ({key.Item1} {key.Item2}) failed: {e.Message}"); }
            }
        }

        /// <summary>The game's effect type (a flag set; the outcome wins over the plain armour hit).</summary>
        internal static ShellEvent? EventOf(byte type)
        {
            bool Has(ProjectileEffectType t) => (byte)t != 0 && (type & (byte)t) == (byte)t;
            if (type == 0) return null;
            if (Has(ProjectileEffectType.Explosion)) return ShellEvent.Explosion;
            if (Has(ProjectileEffectType.Penetration)) return ShellEvent.Penetration;
            if (Has(ProjectileEffectType.NonPenetration)) return ShellEvent.NonPenetration;
            if (Has(ProjectileEffectType.Ricochet)) return ShellEvent.Ricochet;
            if (Has(ProjectileEffectType.EnvironmentImpact)) return ShellEvent.EnvironmentImpact;
            if (Has(ProjectileEffectType.ArmourHit)) return ShellEvent.ArmourHit;
            return null;
        }

        internal static void Install() => EffectDetours.Install();
    }

    /// <summary>
    /// Native detours on ProjectileFunction.NewEffect(ref ProjectileEffectInfo) and the two vanilla effect
    /// prefabs' PlayEffect(ProjectileEffectInfo). The info struct holds a Transform, so Harmony cannot
    /// marshal it; it is read in place. Layout (from NewEffect's copy): Type byte @0, Position @4,
    /// HitNormal @0x10, HitVelocity @0x1C, Parent @0x28, Calibre @0x30.
    /// </summary>
    internal static unsafe class EffectDetours
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void NewEffectFn(IntPtr self, IntPtr info, IntPtr methodInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void PlayEffectFn(IntPtr self, IntPtr info, IntPtr methodInfo);

        private static NewEffectFn newEffectHook, newEffectOriginal;
        private static PlayEffectFn impactHook, impactOriginal, markHook, markOriginal;
        private static readonly List<INativeDetour> detours = new();

        // Parts to strip from the vanilla effect being played right now (main thread).
        private static VanillaEffectParts pending;
        private static int impactAudio = -1, impactVisual = -1, markAudio = -1, markVisual = -1, markDecal = -1;
        // Components this mod switched off on pooled effect instances, switched back on before their next use.
        private static readonly Dictionary<IntPtr, List<IntPtr>> disabled = new();
        private static int logged;

        internal static void Install()
        {
            try
            {
                newEffectHook = NewEffect;
                detours.Add(INativeDetour.CreateAndApply(Native(typeof(ProjectileFunction), "NewEffect"), newEffectHook, out newEffectOriginal));

                impactAudio = Offset(typeof(ProjectileImpactEffect), "audioSource");
                impactVisual = Offset(typeof(ProjectileImpactEffect), "visualEffect");
                markAudio = Offset(typeof(ProjectileImpactMark), "audioSource");
                markVisual = Offset(typeof(ProjectileImpactMark), "visualEffect");
                markDecal = Offset(typeof(ProjectileImpactMark), "decalProjector");
                impactHook = PlayImpact;
                detours.Add(INativeDetour.CreateAndApply(Native(typeof(ProjectileImpactEffect), "PlayEffect"), impactHook, out impactOriginal));
                markHook = PlayMark;
                detours.Add(INativeDetour.CreateAndApply(Native(typeof(ProjectileImpactMark), "PlayEffect"), markHook, out markOriginal));
                Plugin.Verb("Shell effect hooks installed.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Shell effect hooks unavailable (vanilla effects for every shell type): {e.Message}");
            }
        }

        private static IntPtr Native(Type t, string method)
        {
            foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.FieldType == typeof(IntPtr) && f.Name.StartsWith("NativeMethodInfoPtr_" + method + "_"))
                {
                    IntPtr mi = (IntPtr)f.GetValue(null);
                    if (mi != IntPtr.Zero) return *(IntPtr*)mi;
                }
            throw new MissingMethodException($"{t.Name}.{method}");
        }

        private static int Offset(Type t, string field)
        {
            var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return f == null ? -1 : (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
        }

        // The impact mark the current NewEffect played (main thread), so a real hole can hide its decal.
        private static IntPtr lastMark;

        /// <summary>Hides the decal of the impact mark the current shell event played (back on before its next use).</summary>
        internal static void HideLastMarkDecal()
        {
            if (lastMark == IntPtr.Zero) return;
            try { Disable(lastMark, markDecal); } catch (Exception e) { Plugin.Verb($"Hiding the vanilla mark failed: {e.Message}"); }
        }

        private static void NewEffect(IntPtr self, IntPtr infoPtr, IntPtr methodInfo)
        {
            lastMark = IntPtr.Zero;
            ShellEventInfo info = default;
            ShellEvent? evt = null;
            VanillaEffectParts parts = VanillaEffectParts.None;
            try
            {
                if (infoPtr != IntPtr.Zero)
                {
                    byte* p = (byte*)infoPtr;
                    evt = ShellEffects.EventOf(p[0]);
                    if (evt.HasValue)
                    {
                        info.Event = evt.Value;
                        info.AmmoType = ShellEffects.CurrentLabel;
                        info.Position = *(Vector3*)(p + 0x04);
                        info.Normal = *(Vector3*)(p + 0x10);
                        info.Velocity = info.Departure = *(Vector3*)(p + 0x1C);
                        // a ricochet carries the bounce; mirrored back so that what mirrors the approach (glance sparks)
                        // runs along the shell's real path and the face stays on the side it came from
                        if (info.Event == ShellEvent.Ricochet && info.Normal.sqrMagnitude > 1e-8f)
                            info.Velocity = Vector3.Reflect(info.Departure, info.Normal.normalized);
                        IntPtr parent = *(IntPtr*)(p + 0x28);
                        info.Parent = parent != IntPtr.Zero ? new Transform(parent) : null;
                        info.CalibreMm = *(ushort*)(p + 0x30);
                        info.PenetratorMm = info.CalibreMm * Math.Clamp(ShellEffects.CurrentPenetratorCal, 0.05f, 1f);
                        parts = ShellEffects.SuppressedFor(info.AmmoType, info.Event);
                        info.Suppressed = parts;
                    }
                }
            }
            catch (Exception e) { Plugin.Verb($"Shell effect read failed: {e.Message}"); }

            if (parts != VanillaEffectParts.All)
            {
                pending = parts;
                try { newEffectOriginal(self, infoPtr, methodInfo); }
                finally { pending = VanillaEffectParts.None; }
            }
            if (evt.HasValue) ModuleOverhaulLink.EraDiag("game event", info, $"vanilla parts suppressed: {parts}");
            if (!evt.HasValue) return;
            if (logged < 30 && Plugin.Verbose.Value)
            {
                logged++;
                Plugin.Logger.LogInfo($"Shell effect: {info.AmmoType} {info.Event}" + (parts != 0 ? $" (vanilla {parts} suppressed)." : "."));
            }
            ShellEffects.Raise(info);
        }

        private static void PlayImpact(IntPtr self, IntPtr info, IntPtr methodInfo)
        {
            Reenable(self);
            impactOriginal(self, info, methodInfo);
            Strip(self, impactAudio, impactVisual, -1);
        }

        private static void PlayMark(IntPtr self, IntPtr info, IntPtr methodInfo)
        {
            Reenable(self);
            markOriginal(self, info, methodInfo);
            lastMark = self;
            Strip(self, markAudio, markVisual, markDecal);
        }

        private static void Strip(IntPtr self, int audio, int visual, int decal)
        {
            var parts = pending;
            if (parts == VanillaEffectParts.None || self == IntPtr.Zero) return;
            try
            {
                if ((parts & VanillaEffectParts.Sound) != 0) Disable(self, audio);
                if ((parts & VanillaEffectParts.Visual) != 0) Disable(self, visual);
                if ((parts & VanillaEffectParts.Decal) != 0) Disable(self, decal);
            }
            catch (Exception e) { Plugin.Verb($"Vanilla effect suppression failed: {e.Message}"); }
        }

        /// <summary>Switches a component (AudioSource, VisualEffect, DecalProjector: all Behaviours) off.</summary>
        private static void Disable(IntPtr self, int offset)
        {
            if (offset < 0) return;
            IntPtr component = *(IntPtr*)((byte*)self + offset);
            if (component == IntPtr.Zero) return;
            var behaviour = new Behaviour(component);
            if (behaviour == null || !behaviour.enabled) return;
            behaviour.enabled = false;
            if (!disabled.TryGetValue(self, out var list)) disabled[self] = list = new List<IntPtr>();
            list.Add(component);
        }

        private static void Reenable(IntPtr self)
        {
            if (!disabled.TryGetValue(self, out var list)) return;
            disabled.Remove(self);
            foreach (var c in list)
            {
                try { var b = new Behaviour(c); if (b != null) b.enabled = true; } catch { }
            }
        }
    }

    /// <summary>Environment hits: tells the effect layer which ammo type is hitting.</summary>
    [HarmonyPatch(typeof(ArmourPiercingProjectileFunction), nameof(ArmourPiercingProjectileFunction.HitPhysicsObject))]
    internal static class EffectKindPhysicsPatch
    {
        private static void Prefix(ref ProjectileInstance projectile, out int __state)
        {
            __state = ShellEffects.CurrentKind;
            try { var def = projectile.def; ShellEffects.CurrentKind = def != null ? AmmoKinds.OfTypeId(def.ID.Value) : -1; }
            catch { ShellEffects.CurrentKind = -1; }
        }

        private static void Postfix(int __state) => ShellEffects.CurrentKind = __state;
    }
}
