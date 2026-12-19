using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.AI;

namespace BattleOverhaul
{
    /// <summary>
    /// Filtered NavMesh path query (agent type, area mask, per-area costs) through a direct engine icall.
    /// The game's build stripped NavMesh.CalculatePathFilterInternal, so the interop wrapper jumps to a
    /// null method and crashes; the engine-side icall still exists in UnityPlayer.dll.
    /// Argument layout copied from the game's own NavMesh.CalculatePath: vectors by pointer, the path's
    /// native handle (NavMeshPath.m_Ptr), and the cached corners cleared first.
    /// </summary>
    internal static unsafe class NavQuery
    {
        public const int AreaCount = 32;

        [StructLayout(LayoutKind.Sequential)]
        private struct ManagedSpanWrapper
        {
            public IntPtr Begin;
            public int Length;
        }

        private static delegate* unmanaged<Vector3*, Vector3*, IntPtr, int, int, ManagedSpanWrapper*, byte> calculate;
        private static bool resolved;

        /// <summary>True when the icall was found. Resolves on first use.</summary>
        public static bool Available
        {
            get
            {
                if (!resolved)
                {
                    resolved = true;
                    IntPtr p = IL2CPP.il2cpp_resolve_icall("UnityEngine.AI.NavMesh::CalculatePathFilterInternal_Injected");
                    calculate = (delegate* unmanaged<Vector3*, Vector3*, IntPtr, int, int, ManagedSpanWrapper*, byte>)p;
                    if (p == IntPtr.Zero) Plugin.Logger.LogWarning("NavQuery: CalculatePathFilterInternal_Injected icall not found.");
                }
                return calculate != null;
            }
        }

        /// <summary>
        /// Like NavMesh.CalculatePath with a NavMeshQueryFilter. costs must hold 32 entries (one per area) or be null
        /// for all 1. Returns false when the icall is missing or no path was found.
        /// </summary>
        public static bool CalculatePath(Vector3 source, Vector3 target, int agentTypeID, int areaMask, float[] costs, NavMeshPath path)
        {
            if (path == null || !Available) return false;
            if (costs == null) costs = DefaultCosts;
            if (costs.Length != AreaCount) throw new ArgumentException($"costs must have {AreaCount} entries");

            path.ClearCorners(); // native ClearCornersInternal + drops the cached managed corners, as vanilla does
            IntPtr native = path.m_Ptr;
            if (native == IntPtr.Zero) return false;

            fixed (float* c = costs)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)c, Length = costs.Length };
                return calculate(&source, &target, native, agentTypeID, areaMask, &span) != 0;
            }
        }

        private static readonly float[] DefaultCosts = MakeDefault();

        private static float[] MakeDefault()
        {
            var a = new float[AreaCount];
            for (int i = 0; i < AreaCount; i++) a[i] = 1f;
            return a;
        }
    }
}
