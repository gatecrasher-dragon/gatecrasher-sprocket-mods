using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using Sprocket.DamageModelling;

namespace AmmoOverhaul
{
    /// <summary>
    /// Halves the spall from an APHE shell's initial (kinetic) penetration.
    ///
    /// Spall is spawned by the static CompoundStructure.CreateSpallBurst(sim, ref SpallSpawnBurst).
    /// Its burst struct is non-blittable, so a Harmony patch would mis-marshal it; a raw native
    /// detour edits the struct in place instead. Vanilla spawns
    ///   count = min(32, crossectionalArea / spallFactor)
    /// fragments, each of volume / count. Raising spallFactor halves the count, and halving the
    /// volume keeps every remaining fragment the same size as vanilla.
    ///
    /// Only active while <see cref="Active"/> is set: during an APHE hit's penetration simulation
    /// (battle) and the armour overlay's APHE kinetic simulation. The APHE blast fragments are
    /// simulated after it is cleared, so their spall is untouched.
    /// </summary>
    internal static unsafe class SpallDetour
    {
        [ThreadStatic] internal static bool Active;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CreateSpallBurstFn(IntPtr simulation, IntPtr burst, IntPtr methodInfo);

        private static CreateSpallBurstFn hook, original;
        private static INativeDetour detour;

        // SpallSpawnBurst layout (from CreateSpallBurst's disassembly).
        private const int VolumeOffset = 0x00, SpallFactorOffset = 0x10, AreaOffset = 0x14;
        private const float MaxFragments = 32f;
        internal const float CountFactor = 0.5f;

        internal static void Install()
        {
            try
            {
                IntPtr methodInfo = IntPtr.Zero;
                foreach (var f in typeof(CompoundStructure).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (f.FieldType == typeof(IntPtr) && f.Name.StartsWith("NativeMethodInfoPtr_CreateSpallBurst_"))
                    {
                        methodInfo = (IntPtr)f.GetValue(null);
                        break;
                    }
                }
                if (methodInfo == IntPtr.Zero) throw new MissingMethodException("CompoundStructure.CreateSpallBurst");
                IntPtr native = *(IntPtr*)methodInfo; // Il2CppMethodInfo.methodPointer
                hook = Hook;
                detour = INativeDetour.CreateAndApply(native, hook, out original);
                Plugin.Verb($"APHE spall hook installed at 0x{native.ToInt64():X}.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"APHE spall hook unavailable (APHE spall stays vanilla): {e.Message}");
            }
        }

        private static void Hook(IntPtr simulation, IntPtr burst, IntPtr methodInfo)
        {
            if (Active && burst != IntPtr.Zero)
            {
                try
                {
                    byte* b = (byte*)burst;
                    float* volume = (float*)(b + VolumeOffset);
                    float* factor = (float*)(b + SpallFactorOffset);
                    float area = *(float*)(b + AreaOffset);
                    if (*factor > 0f && area > 0f)
                    {
                        float vanillaCount = Math.Min(area / *factor, MaxFragments);
                        if (vanillaCount >= 1f)
                        {
                            float target = Math.Max(1f, vanillaCount * CountFactor);
                            *factor = area / target;
                            *volume *= target / vanillaCount;
                        }
                    }
                }
                catch { }
            }
            original(simulation, burst, methodInfo);
        }
    }
}
