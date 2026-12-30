using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.ContinuousTracks;
using Sprocket.Vehicles.Tracks;

namespace TrackExpansion
{
    /// <summary>
    /// Fixes the vanilla double-bogie leaf spring (Carro Armato LSS), which rides rigid and never swings its arms.
    /// Two causes, both from design\research-suspension.md section 3:
    /// A. LeafSpringSuspension.Build gives a linear rate (~7.6e6 N/m) that the solver treats as N·m/rad and divides by
    ///    the short arm squared: about 150 times HVSS/VVSS. We scale its SpringConstant so k/L² lands near HVSS.
    /// B. The arm's ground probe sits at the bogie pivot with radius = wheel radius + belt, ignoring the pivot-to-axle
    ///    drop, so the arm stays on its rest stop. After a TrackBehaviour is built we add each bogie's drop to its spring's
    ///    radius (any bogie, so our own bogie parts get it too).
    /// Neither patch touches job or Burst code: Build and the TrackBehaviour constructor run on the main thread.
    /// </summary>
    internal static class LeafSpringFix
    {
        /// <summary>Leaf k × this ≈ HVSS k/L² for the vanilla LSS (9.0e7 → ~6.5e5 N/m per spring).</summary>
        internal const float StiffnessScale = 1f / 140f;

        [HarmonyPatch(typeof(LeafSpringSuspension), nameof(LeafSpringSuspension.Build))]
        private static class Stiffness
        {
            private static unsafe void Postfix(LeafSpringSuspension __instance)
            {
                try
                {
                    // results is read-only in the interop; write SpringConstant in place.
                    byte* k = (byte*)__instance.Pointer + Offset<LeafSpringSuspension>("results") + Offset<SpringResults>("SpringConstant") - 0x10;
                    *(float*)k *= StiffnessScale;
                }
                catch (Exception e) { Plugin.Logger.LogError($"Leaf spring stiffness fix: {e}"); }
            }
        }

        [HarmonyPatch]
        private static class PivotDrop
        {
            private static MethodBase TargetMethod() =>
                AccessTools.GetDeclaredConstructors(typeof(TrackBehaviour)).First(c => c.GetParameters().Length == 7);

            private static unsafe void Postfix(TrackBehaviour __instance)
            {
                try
                {
                    byte* obj = (byte*)__instance.Pointer;
                    // NativeArray<T> inline: void* m_Buffer at +0, int m_Length at +8.
                    byte* springs = *(byte**)(obj + Offset<TrackBehaviour>("springs"));
                    int springCount = *(int*)(obj + Offset<TrackBehaviour>("springs") + 8);
                    byte* bogies = *(byte**)(obj + Offset<TrackBehaviour>("bogies"));
                    int bogieCount = *(int*)(obj + Offset<TrackBehaviour>("bogies") + 8);
                    if (springs == null) return;

                    int springSize = ValueSize<Sprocket.ContinuousTracks.SuspensionSpring>(), bogieSize = ValueSize<Bogie>();
                    int radius = Offset<Sprocket.ContinuousTracks.SuspensionSpring>("radius") - 0x10;
                    int springIndex = Offset<Bogie>("springIndex") - 0x10;
                    int front = Offset<Bogie>("frontWheelOffset") - 0x10, rear = Offset<Bogie>("rearWheelOffset") - 0x10;
                    int scale = Offset<Bogie>("offsetScale") - 0x10;

                    for (int b = 0; b < bogieCount; b++)
                    {
                        byte* g = bogies + b * bogieSize;
                        int s = *(short*)(g + springIndex);
                        if (s < 0 || s >= springCount) continue;
                        // float3 offsets: y at +4. Axles hang below the pivot, so y is negative.
                        float drop = -MathF.Min(*(float*)(g + front + 4), *(float*)(g + rear + 4)) * *(float*)(g + scale);
                        if (drop <= 0f) continue;
                        *(float*)(springs + s * springSize + radius) += drop;
                    }

                    // Mixed suspension (several arrays, ExtraArrays.cs): the solver uses one arm length per side, the
                    // longest, so a shorter arm counts too soft. Scale each k by (Lmax/L)² so every unit keeps its own
                    // vertical rate k/L². No change when all arms match (every vanilla track).
                    int armLength = Offset<Sprocket.ContinuousTracks.SuspensionSpring>("armLength") - 0x10;
                    int springK = Offset<Sprocket.ContinuousTracks.SuspensionSpring>("springConstant") - 0x10;
                    float maxL = 0f;
                    for (int s = 0; s < springCount; s++) maxL = MathF.Max(maxL, *(float*)(springs + s * springSize + armLength));
                    for (int s = 0; s < springCount; s++)
                    {
                        float l = *(float*)(springs + s * springSize + armLength);
                        if (l <= 0f || maxL / l < 1.01f) continue;
                        *(float*)(springs + s * springSize + springK) *= (maxL / l) * (maxL / l);
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Bogie pivot drop fix: {e}"); }
            }
        }

        private static int Offset<T>(string field)
        {
            var info = typeof(T).GetField("NativeFieldInfoPtr_" + field, BindingFlags.NonPublic | BindingFlags.Static)
                       ?? throw new MissingFieldException(typeof(T).Name, field);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)info.GetValue(null));
        }

        private static int ValueSize<T>()
        {
            uint align = 0;
            return IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<T>.NativeClassPtr, ref align);
        }
    }
}
