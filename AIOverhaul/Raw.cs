using System;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace AIOverhaul
{
    /// <summary>
    /// Direct reads of the AI's target arrays. Their elements are structs holding object references,
    /// which the interop layer does not unpack reliably, so they are read at the offsets taken from
    /// the game's metadata (Unity 6000.3.21f1 build). IL2CPP arrays: length at +0x18, data at +0x20.
    /// </summary>
    internal static unsafe class Raw
    {
        private const int ArrayData = 0x20, ArrayLength = 0x18;

        // PrioritizedTargetBuffer: buffer (ShortTargetInfo[]) +0x10, validTargetCount +0x18.
        // ShortTargetInfo (0x20): associatedObjects +0x0, Index +0x8, Time +0xC, VisibleCentroid +0x10, VisibilityFraction +0x1C.
        // DetectedObject (0x20): Transform +0x0, Velocity +0x8, Distance +0x14, EntityID +0x18.
        private const int ShortSize = 0x20, DetectedSize = 0x20;
        // LongtermTargetBuffer: buffer (LongTargetInfo[]) +0x18. LongTargetInfo (0x28): entityID +0x8, features +0x20.
        private const int LongSize = 0x28;

        internal struct Target
        {
            public int Id;
            public float Distance;
            public IntPtr Transform;
            public Vector3 Velocity, Centroid;
            public float Visibility;
        }

        internal static int Length(IntPtr array) => array == IntPtr.Zero ? 0 : (int)*(long*)((byte*)array + ArrayLength);

        internal static int PrioritizedCount(IntPtr buffer) => buffer == IntPtr.Zero ? 0 : *(int*)((byte*)buffer + 0x18);
        internal static IntPtr PrioritizedArray(IntPtr buffer) => buffer == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)((byte*)buffer + 0x10);

        internal static bool ReadTarget(IntPtr shortArray, int i, out Target t)
        {
            t = default;
            if (shortArray == IntPtr.Zero || i < 0 || i >= Length(shortArray)) return false;
            byte* e = (byte*)shortArray + ArrayData + i * ShortSize;
            IntPtr objects = *(IntPtr*)e;
            int index = *(int*)(e + 0x8);
            t.Centroid = *(Vector3*)(e + 0x10);
            t.Visibility = *(float*)(e + 0x1C);
            if (objects == IntPtr.Zero || index < 0 || index >= Length(objects)) return false;
            byte* d = (byte*)objects + ArrayData + index * DetectedSize;
            t.Transform = *(IntPtr*)d;
            t.Velocity = *(Vector3*)(d + 0x8);
            t.Distance = *(float*)(d + 0x14);
            t.Id = *(int*)(d + 0x18);
            return true;
        }

        /// <summary>The highest-priority target of a PrioritizedTargetBuffer.</summary>
        internal static bool TopTarget(IntPtr prioritized, out Target t)
        {
            t = default;
            if (PrioritizedCount(prioritized) < 1) return false;
            return ReadTarget(PrioritizedArray(prioritized), 0, out t);
        }

        /// <summary>Rewrites the first order.Length elements of a ShortTargetInfo[] in the given order.</summary>
        internal static void Reorder(IntPtr shortArray, int[] order)
        {
            int n = order.Length;
            if (n < 2 || n > Length(shortArray)) return;
            byte* data = (byte*)shortArray + ArrayData;
            var copy = new byte[n * ShortSize];
            fixed (byte* c = copy)
            {
                Buffer.MemoryCopy(data, c, copy.Length, copy.Length);
                for (int i = 0; i < n; i++)
                {
                    if (order[i] == i) continue;
                    byte* src = c + order[i] * ShortSize;
                    byte* dst = data + i * ShortSize;
                    // The object reference goes through the GC write barrier; the rest is plain data.
                    IL2CPP.il2cpp_gc_wbarrier_set_field(shortArray, (IntPtr)dst, *(IntPtr*)src);
                    Buffer.MemoryCopy(src + 8, dst + 8, ShortSize - 8, ShortSize - 8);
                }
            }
        }

        /// <summary>TargetFeatures byte of a target in a LongtermTargetBuffer (0 if unknown).</summary>
        internal static byte LongFeatures(IntPtr longBuffer, int id)
        {
            if (longBuffer == IntPtr.Zero) return 0;
            IntPtr array = *(IntPtr*)((byte*)longBuffer + 0x18);
            int n = Length(array);
            for (int i = 0; i < n; i++)
            {
                byte* e = (byte*)array + ArrayData + i * LongSize;
                if (*(IntPtr*)e == IntPtr.Zero) continue; // unused slot (no attack buffer)
                if (*(int*)(e + 0x8) == id) return *(e + 0x20);
            }
            return 0;
        }

        internal static int Id<T>(T entityId) where T : unmanaged => *(int*)&entityId;
    }
}
