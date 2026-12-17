using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Destroys a projectile the same way vanilla HE does after detonating: by setting the Release
    /// bit in its flags. ProjectileRegister.FixedUpdate releases every pool slot with that bit set
    /// right after the projectile's update (which is where its hits are processed).
    ///
    /// The flag is written straight into the register's pool slot, found through activeIdMap, so it
    /// does not depend on Il2CppInterop copying a by-ref struct back to native memory.
    /// </summary>
    internal static unsafe class ProjectileKill
    {
        private const byte ReleaseFlag = 2;          // ProjectileFlags.Release
        private static readonly HashSet<IntPtr> registerPtrs = new HashSet<IntPtr>();
        private static readonly List<ProjectileRegister> registers = new List<ProjectileRegister>();

        private static bool layoutResolved;
        private static int stride, idOffset, flagsOffset;

        internal static void Track(ProjectileRegister register)
        {
            if (register != null && registerPtrs.Add(register.Pointer)) registers.Add(register);
        }

        private static bool ResolveLayout()
        {
            if (layoutResolved) return stride > 0;
            layoutResolved = true;
            try
            {
                IntPtr klass = Il2CppClassPointerStore<ProjectileInstance>.NativeClassPtr;
                uint align = 0;
                stride = IL2CPP.il2cpp_class_value_size(klass, ref align);
                // Field offsets of a value type include the 16-byte object header.
                idOffset = FieldOffset("NativeFieldInfoPtr_ID") - 0x10;
                flagsOffset = FieldOffset("NativeFieldInfoPtr_flags") - 0x10;
                Plugin.Verb($"Projectile layout: size 0x{stride:X}, ID at 0x{idOffset:X}, flags at 0x{flagsOffset:X}.");
                if (stride <= 0 || idOffset < 0 || flagsOffset < 0) stride = 0;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Projectile layout lookup failed: {e.Message}");
                stride = 0;
            }
            return stride > 0;
        }

        /// <summary>Offset of a ProjectileInstance field inside a pool slot (object header removed).</summary>
        internal static int SlotOffset(string name) => FieldOffset(name) - 0x10;

        private static int FieldOffset(string name)
        {
            var f = typeof(ProjectileInstance).GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new MissingFieldException(nameof(ProjectileInstance), name);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
        }

        private static int velocityOffset = -1;

        /// <summary>Reads the current velocity of a live projectile from its pool slot.</summary>
        internal static bool TryReadVelocity(int projectileId, out Vector3 velocity)
        {
            velocity = default;
            byte* slot = FindSlot(projectileId);
            if (slot == null) return false;
            if (velocityOffset < 0)
            {
                try { velocityOffset = FieldOffset("NativeFieldInfoPtr_velocity") - 0x10; }
                catch { velocityOffset = int.MaxValue; }
            }
            if (velocityOffset == int.MaxValue) return false;
            velocity = *(Vector3*)(slot + velocityOffset);
            return true;
        }

        private static int positionOffset = -1;

        /// <summary>Sets a live projectile's position and velocity in its pool slot.</summary>
        internal static bool SetMotion(int projectileId, Vector3 position, Vector3 velocity)
        {
            byte* slot = FindSlot(projectileId);
            if (slot == null) return false;
            if (positionOffset < 0)
            {
                try { positionOffset = FieldOffset("NativeFieldInfoPtr_position") - 0x10; }
                catch { positionOffset = int.MaxValue; }
            }
            if (velocityOffset < 0)
            {
                try { velocityOffset = FieldOffset("NativeFieldInfoPtr_velocity") - 0x10; }
                catch { velocityOffset = int.MaxValue; }
            }
            if (positionOffset == int.MaxValue || velocityOffset == int.MaxValue) return false;
            *(Vector3*)(slot + positionOffset) = position;
            *(Vector3*)(slot + velocityOffset) = velocity;
            return true;
        }

        private static int spawnTimeOffset = -1;

        /// <summary>Reads a live projectile's position and velocity; false once it is gone.</summary>
        internal static bool TryReadMotion(int projectileId, out Vector3 position, out Vector3 velocity)
        {
            position = default; velocity = default;
            byte* slot = FindSlot(projectileId);
            if (slot == null) return false;
            if (positionOffset < 0)
            {
                try { positionOffset = FieldOffset("NativeFieldInfoPtr_position") - 0x10; }
                catch { positionOffset = int.MaxValue; }
            }
            if (velocityOffset < 0)
            {
                try { velocityOffset = FieldOffset("NativeFieldInfoPtr_velocity") - 0x10; }
                catch { velocityOffset = int.MaxValue; }
            }
            if (positionOffset == int.MaxValue || velocityOffset == int.MaxValue) return false;
            if ((slot[flagsOffset] & ReleaseFlag) != 0) return false;
            position = *(Vector3*)(slot + positionOffset);
            velocity = *(Vector3*)(slot + velocityOffset);
            return true;
        }

        /// <summary>Sets a live projectile's spawn time (keeps a long flight from timing out).</summary>
        internal static bool SetSpawnTime(int projectileId, float time)
        {
            byte* slot = FindSlot(projectileId);
            if (slot == null) return false;
            if (spawnTimeOffset < 0)
            {
                try { spawnTimeOffset = FieldOffset("NativeFieldInfoPtr_spawnTime") - 0x10; }
                catch { spawnTimeOffset = int.MaxValue; }
            }
            if (spawnTimeOffset == int.MaxValue) return false;
            *(float*)(slot + spawnTimeOffset) = time;
            return true;
        }

        /// <summary>Projectile type ID of a live projectile, or -1.</summary>
        internal static int TypeIdOf(int projectileId)
        {
            byte* slot = FindSlot(projectileId);
            if (slot == null) return -1;
            if (defOffset < 0)
            {
                try { defOffset = FieldOffset("NativeFieldInfoPtr_def") - 0x10; }
                catch { defOffset = int.MaxValue; }
            }
            if (defOffset == int.MaxValue) return -1;
            IntPtr def = *(IntPtr*)(slot + defOffset);
            if (def == IntPtr.Zero) return -1;
            try { return new ProjectileDefinition(def).ID.Value; } catch { return -1; }
        }

        private static int defOffset = -1;

        /// <summary>
        /// Scales a just-launched projectile's velocity by its ammo type's muzzle velocity multiplier.
        /// Returns the factor applied (1 when nothing changed).
        /// </summary>
        internal static float ScaleLaunchVelocity(int projectileId, out int kind)
        {
            kind = AmmoKinds.AP;
            byte* slot = FindSlot(projectileId);
            if (slot == null) return 1f;
            if (defOffset < 0)
            {
                try { defOffset = FieldOffset("NativeFieldInfoPtr_def") - 0x10; }
                catch { defOffset = int.MaxValue; }
            }
            if (velocityOffset < 0)
            {
                try { velocityOffset = FieldOffset("NativeFieldInfoPtr_velocity") - 0x10; }
                catch { velocityOffset = int.MaxValue; }
            }
            if (defOffset == int.MaxValue || velocityOffset == int.MaxValue) return 1f;
            IntPtr def = *(IntPtr*)(slot + defOffset);
            if (def == IntPtr.Zero) return 1f;
            // Looked up every launch: a definition's address can be reused by another type in a later battle.
            kind = AmmoKinds.AP;
            try { kind = AmmoKinds.OfTypeId(new ProjectileDefinition(def).ID.Value); } catch { }
            float factor = AmmoKinds.VelocityMultiplier(kind);
            try { factor *= ShellLength.VelocityOfType(new ProjectileDefinition(def).ID.Value); } catch { }
            if (AmmoKinds.IsRod(kind)) try { factor = RodShells.VelocityMultiplierOfType(new ProjectileDefinition(def).ID.Value); } catch { }
            if (Math.Abs(factor - 1f) < 1e-5f) return 1f;
            *(Vector3*)(slot + velocityOffset) *= factor;
            return factor;
        }

        private static byte* FindSlot(int projectileId)
        {
            if (!ResolveLayout()) return null;
            foreach (var register in registers)
            {
                try
                {
                    if (register == null || register.WasCollected) continue;
                    var map = register.activeIdMap;
                    if (map == null || !map.TryGetValue(projectileId, out int index)) continue;
                    var pool = register.pool;
                    if (pool == null) continue;
                    IntPtr array = pool.Pointer;
                    long length = *(long*)((byte*)array + 0x18);
                    if (index < 0 || index >= length) continue;
                    byte* slot = (byte*)array + 0x20 + (long)index * stride;
                    if (*(int*)(slot + idOffset) == projectileId) return slot;
                }
                catch { }
            }
            return null;
        }

        /// <summary>Marks the projectile with this ID for release. Returns true if it was found.</summary>
        internal static bool Release(int projectileId)
        {
            if (!ResolveLayout()) return false;
            foreach (var register in registers)
            {
                try
                {
                    if (register == null || register.WasCollected) continue;
                    var map = register.activeIdMap;
                    if (map == null || !map.TryGetValue(projectileId, out int index)) continue;
                    var pool = register.pool;
                    if (pool == null) continue;
                    IntPtr array = pool.Pointer;
                    long length = *(long*)((byte*)array + 0x18);
                    if (index < 0 || index >= length) continue;
                    byte* slot = (byte*)array + 0x20 + (long)index * stride;
                    if (*(int*)(slot + idOffset) != projectileId) continue;
                    slot[flagsOffset] |= ReleaseFlag;
                    return true;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning($"Projectile release failed: {e.Message}");
                }
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(ProjectileRegister), nameof(ProjectileRegister.FixedUpdate))]
    internal static class ProjectileRegisterTrackPatch
    {
        private static int hookAttempts;

        private static void Prefix(ProjectileRegister __instance)
        {
            ProjectileKill.Track(__instance);
            if (hookAttempts < 400) ShellVolume.TryHookHit(++hookAttempts >= 400);
        }
    }
}
