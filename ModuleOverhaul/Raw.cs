using System;

namespace ModuleOverhaul
{
    /// <summary>
    /// Field reads and writes on IL2CPP objects at offsets taken from the game's metadata
    /// (Unity 6000.3.21f1 build; offsets include the 0x10 object header). See design\research-*.md.
    /// </summary>
    internal static unsafe class Raw
    {
        internal static float F(IntPtr o, int off) => o == IntPtr.Zero ? 0f : *(float*)((byte*)o + off);
        internal static void F(IntPtr o, int off, float v) { if (o != IntPtr.Zero) *(float*)((byte*)o + off) = v; }
        internal static byte B(IntPtr o, int off) => o == IntPtr.Zero ? (byte)0 : *((byte*)o + off);
        internal static void B(IntPtr o, int off, byte v) { if (o != IntPtr.Zero) *((byte*)o + off) = v; }
        internal static int I(IntPtr o, int off) => o == IntPtr.Zero ? 0 : *(int*)((byte*)o + off);
        internal static IntPtr P(IntPtr o, int off) => o == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)((byte*)o + off);
        internal static UnityEngine.Vector3 V3(IntPtr o, int off) => o == IntPtr.Zero ? default : *(UnityEngine.Vector3*)((byte*)o + off);

        // HealthPool: current 0x20, max 0x24, publishedHealthValue 0x2C.
        internal const int PoolCurrent = 0x20, PoolMax = 0x24, PoolPublished = 0x2C;
    }
}
