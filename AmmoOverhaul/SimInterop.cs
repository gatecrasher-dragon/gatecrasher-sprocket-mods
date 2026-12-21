using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;

namespace AmmoOverhaul
{
    /// <summary>
    /// Safe replacements for interop calls that are broken in the generated wrappers.
    ///
    /// PenetrationSimulation.GetFragment(int, out PenetrationFragment): PenetrationFragment is a
    /// non-blittable IL2CPP struct, and the generated wrapper passes the native code a pointer to a
    /// single 8-byte local as the struct's storage. The native method then writes the whole
    /// (~70 byte) fragment over the managed stack and the runtime crashes. Here we allocate a real
    /// boxed PenetrationFragment and pass a pointer into its data instead.
    /// </summary>
    internal static unsafe class SimInterop
    {
        private static IntPtr getFragmentMethod = IntPtr.Zero;
        private static bool resolved;

        private static IntPtr GetFragmentMethod()
        {
            if (resolved) return getFragmentMethod;
            resolved = true;
            foreach (var field in typeof(PenetrationSimulation).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (field.FieldType == typeof(IntPtr) && field.Name.StartsWith("NativeMethodInfoPtr_GetFragment_"))
                {
                    getFragmentMethod = (IntPtr)field.GetValue(null);
                    break;
                }
            }
            if (getFragmentMethod == IntPtr.Zero)
                Plugin.Logger.LogError("Could not find PenetrationSimulation.GetFragment; APHE path analysis disabled.");
            return getFragmentMethod;
        }

        /// <summary>Size in bytes of an IL2CPP value type's data (no object header).</summary>
        internal static int ValueSize<T>()
        {
            uint align = 0;
            return IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<T>.NativeClassPtr, ref align);
        }

        /// <summary>Offset of a field inside a value type's data (the IL2CPP offset minus the 16-byte header).</summary>
        internal static int ValueFieldOffset<T>(string fieldName)
        {
            var f = typeof(T).GetField("NativeFieldInfoPtr_" + fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new MissingFieldException(typeof(T).Name, fieldName);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null)) - 0x10;
        }

        private static bool fragLayoutResolved;
        private static int fragStride, fragHitObjects, fragParent, fragTravel, fragMass, fragSpeed;

        internal struct FragmentHit
        {
            public int Index;
            public float Damage;
            public int[] Ids;
        }

        /// <summary>
        /// The damage PenetrationSimulation.ApplyFragmentHits would deal, without dealing it: for every
        /// fragment with a hit list, ShellProperties.GetDamage(mass, speed) to each object it hit
        /// (object index -> objects[i].ID), as the native method does (from its disassembly).
        /// </summary>
        internal static List<FragmentHit> ReadHits(IPenetrationSimulation sim)
        {
            var list = new List<FragmentHit>();
            if (sim == null || !FragmentLayout()) return list;
            var ps = new PenetrationSimulation(sim.Pointer);
            var array = ps.fragments;
            var objects = ps.objects;
            if (array == null || objects == null) return list;
            byte* basePtr = (byte*)array.Pointer;
            byte* objPtr = (byte*)objects.Pointer;
            long objCount = *(long*)(objPtr + 0x18);
            int count = (int)Math.Min((long)sim.FragmentCount, *(long*)(basePtr + 0x18));
            for (int i = 0; i < count; i++)
            {
                byte* f = basePtr + 0x20 + (long)i * fragStride;
                IntPtr hits = *(IntPtr*)(f + fragHitObjects);
                if (hits == IntPtr.Zero) continue;
                float mass = *(float*)(f + fragMass), speed = *(float*)(f + fragSpeed);
                float damage = mass > 0f ? Sprocket.ProjectilePhysicsSystems.ShellProperties.GetDamage(mass, speed) : 0f;
                int n = (int)*(long*)((byte*)hits + 0x18);
                var ids = new List<int>(n);
                for (int k = 0; k < n; k++)
                {
                    short idx = *(short*)((byte*)hits + 0x20 + k * 2);
                    if (idx < 0 || idx >= objCount) continue;
                    ids.Add(*(int*)(objPtr + 0x20 + idx * 8)); // ObjectInfo { int ID; short materialIndex; }
                }
                if (ids.Count > 0) list.Add(new FragmentHit { Index = i, Damage = damage, Ids = ids.ToArray() });
            }
            return list;
        }

        private static int applyRoute; // 0 interface, 1 concrete class, 2 our own copy of the native method

        /// <summary>
        /// PenetrationSimulation.ApplyFragmentHits, safe on interop builds that lack it (a playtester's
        /// game threw MissingMethodException for the interface method, which broke every caller's whole
        /// method). Each route sits in its own non-inlined method so a missing one fails alone, once.
        /// </summary>
        internal static void ApplyHits(IPenetrationSimulation sim)
        {
            if (sim == null) return;
            if (applyRoute == 0)
            {
                try { ApplyByInterface(sim); return; }
                catch (MissingMethodException e) { applyRoute = 1; Plugin.Logger.LogWarning($"IPenetrationSimulation.ApplyFragmentHits missing ({e.Message}); trying the class method."); }
            }
            if (applyRoute == 1)
            {
                try { ApplyByClass(sim); return; }
                catch (MissingMethodException e) { applyRoute = 2; Plugin.Logger.LogWarning($"PenetrationSimulation.ApplyFragmentHits missing ({e.Message}); applying fragment hits directly."); }
            }
            ApplyDirect(sim);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ApplyByInterface(IPenetrationSimulation sim) => sim.ApplyFragmentHits();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ApplyByClass(IPenetrationSimulation sim) => new PenetrationSimulation(sim.Pointer).ApplyFragmentHits();

        /// <summary>The native method's work (see ReadHits): each fragment's damage to every object it hit, as piercing damage.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ApplyDirect(IPenetrationSimulation sim)
        {
            var applier = new PenetrationSimulation(sim.Pointer).damageApplier;
            if (applier == null) return;
            var modifiers = DamageModelDamageModifiers.PiercingModifier;
            foreach (var h in ReadHits(sim))
                foreach (int id in h.Ids)
                    applier.HealthDelta(id, -h.Damage, modifiers);
        }

        /// <summary>
        /// Removes every hit on these object IDs from the simulation's fragment hit lists, before
        /// ApplyFragmentHits (lists are compacted in place; an emptied list is cleared). Returns hits removed.
        /// </summary>
        internal static int RemoveHits(IPenetrationSimulation sim, HashSet<int> ids)
        {
            if (sim == null || ids == null || ids.Count == 0 || !FragmentLayout()) return 0;
            var ps = new PenetrationSimulation(sim.Pointer);
            var array = ps.fragments;
            var objects = ps.objects;
            if (array == null || objects == null) return 0;
            byte* basePtr = (byte*)array.Pointer;
            byte* objPtr = (byte*)objects.Pointer;
            long objCount = *(long*)(objPtr + 0x18);
            int count = (int)Math.Min((long)sim.FragmentCount, *(long*)(basePtr + 0x18));
            int removed = 0;
            for (int i = 0; i < count; i++)
            {
                IntPtr* slot = (IntPtr*)(basePtr + 0x20 + (long)i * fragStride + fragHitObjects);
                IntPtr hits = *slot;
                if (hits == IntPtr.Zero) continue;
                long n = *(long*)((byte*)hits + 0x18);
                short* items = (short*)((byte*)hits + 0x20);
                long kept = 0;
                for (long k = 0; k < n; k++)
                {
                    short idx = items[k];
                    bool drop = idx >= 0 && idx < objCount && ids.Contains(*(int*)(objPtr + 0x20 + idx * 8));
                    if (drop) { removed++; continue; }
                    items[kept++] = idx;
                }
                if (kept == n) continue;
                if (kept == 0) *slot = IntPtr.Zero;
                else *(long*)((byte*)hits + 0x18) = kept;
            }
            return removed;
        }

        private static bool FragmentLayout()
        {
            if (fragLayoutResolved) return fragStride > 0;
            fragLayoutResolved = true;
            try
            {
                fragStride = ValueSize<Fragment>();
                fragHitObjects = ValueFieldOffset<Fragment>("hitObjects");
                fragParent = ValueFieldOffset<Fragment>("parentIndex");
                fragTravel = ValueFieldOffset<Fragment>("travelDistance");
                fragMass = ValueFieldOffset<Fragment>("mass");
                fragSpeed = ValueFieldOffset<Fragment>("speed");
                int objSize = ValueSize<ObjectInfo>();
                if (objSize != 8) Plugin.Logger.LogWarning($"ObjectInfo is {objSize} bytes, expected 8: replay damage ids may be wrong.");
                Plugin.Verb($"Fragment layout: size 0x{fragStride:X}, hitObjects at 0x{fragHitObjects:X}, parentIndex at 0x{fragParent:X}.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Fragment layout lookup failed: {e.Message}");
                fragStride = 0;
            }
            return fragStride > 0;
        }

        /// <summary>
        /// Stops the kinetic damage of an APHE shell at its detonation point. The simulation is a tree
        /// of fragments (path segments); PenetrationSimulation.ApplyFragmentHits damages every object
        /// in each fragment's hitObjects list and skips fragments whose list is null. This clears the
        /// list for the original penetrator from the segment it detonated in onwards, and for every
        /// fragment descended from those segments (spall they would have thrown). Returns the number
        /// of object hits removed. Must run before ApplyFragmentHits.
        /// </summary>
        internal static int CutAfterDetonation(IPenetrationSimulation sim, List<int> pathFragments, int cutSegment)
        {
            if (!KillSet(sim, pathFragments, cutSegment, out byte* basePtr, out bool[] killed)) return 0;
            int removed = 0;
            for (int i = 0; i < killed.Length; i++)
            {
                if (!killed[i]) continue;
                IntPtr* hits = (IntPtr*)(basePtr + 0x20 + (long)i * fragStride + fragHitObjects);
                if (*hits == IntPtr.Zero) continue;
                removed += (int)*(long*)((byte*)*hits + 0x18);
                *hits = IntPtr.Zero;
            }
            return removed;
        }

        /// <summary>
        /// Editor preview only: shortens the drawn shell path to end at the detonation point and hides
        /// everything after it (later path segments and the spall they would have thrown).
        /// </summary>
        internal static void TrimForDisplay(IPenetrationSimulation sim, List<int> pathFragments, int cutSegment, float cutFraction)
        {
            if (!KillSet(sim, pathFragments, cutSegment, out byte* basePtr, out bool[] killed)) return;
            int cutIndex = pathFragments[cutSegment];
            for (int i = 0; i < killed.Length; i++)
            {
                if (!killed[i]) continue;
                float* travel = (float*)(basePtr + 0x20 + (long)i * fragStride + fragTravel);
                *travel = i == cutIndex ? *travel * Math.Clamp(cutFraction, 0f, 1f) : 0f;
            }
        }

        /// <summary>
        /// The original penetrator's segments from <paramref name="cutSegment"/> on, plus every
        /// fragment descended from them (parentIndex chain).
        /// </summary>
        private static bool KillSet(IPenetrationSimulation sim, List<int> pathFragments, int cutSegment, out byte* basePtr, out bool[] killed)
        {
            basePtr = null;
            killed = null;
            if (sim == null || pathFragments == null || cutSegment < 0 || cutSegment >= pathFragments.Count) return false;
            if (!FragmentLayout()) return false;
            var array = new PenetrationSimulation(sim.Pointer).fragments;
            if (array == null) return false;
            basePtr = (byte*)array.Pointer;
            int count = (int)Math.Min((long)sim.FragmentCount, *(long*)(basePtr + 0x18));
            if (count <= 0) return false;
            byte* b = basePtr;
            killed = new bool[count];
            for (int s = cutSegment; s < pathFragments.Count; s++)
            {
                int i = pathFragments[s];
                if (i >= 0 && i < count) killed[i] = true;
            }
            for (int pass = 0, changed = 1; changed != 0 && pass < 16; pass++)
            {
                changed = 0;
                for (int i = 0; i < count; i++)
                {
                    if (killed[i]) continue;
                    short parent = *(short*)(b + 0x20 + (long)i * fragStride + fragParent);
                    if (parent >= 0 && parent < count && killed[parent]) { killed[i] = true; changed = 1; }
                }
            }
            return true;
        }
        /// <summary>Returns fragment <paramref name="index"/> of the simulation, or null on failure.</summary>
        internal static PenetrationFragment GetFragment(IPenetrationSimulation sim, int index)
        {
            IntPtr method = GetFragmentMethod();
            if (method == IntPtr.Zero || sim == null) return null;

            var fragment = new PenetrationFragment(); // boxed IL2CPP struct with real storage
            IntPtr data = IL2CPP.il2cpp_object_unbox(fragment.Pointer);

            void** args = stackalloc void*[2];
            args[0] = &index;
            args[1] = (void*)data;
            IntPtr exception = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(method, sim.Pointer, args, ref exception);
            Il2CppInterop.Runtime.Il2CppException.RaiseExceptionIfNecessary(exception);
            return fragment;
        }
    }
}
