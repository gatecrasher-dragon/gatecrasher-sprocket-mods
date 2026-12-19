using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>Asset bundles embedded in the DLL (built in ..\UnityAssets, Resources\Bundles\*.bundle), loaded once on demand.</summary>
    internal static class Bundles
    {
        private static readonly Dictionary<string, AssetBundle> loaded = new();
        private static readonly Dictionary<(string, Type), List<UnityEngine.Object>> all = new();

        internal static AssetBundle Get(string name)
        {
            if (loaded.TryGetValue(name, out var b)) return b;
            loaded[name] = null;   // one try
            try
            {
                // Loading from memory fails in this game (the byte array is collected under the native call): the bundle is
                // written to BepInEx\cache once (rewritten when the DLL's copy differs) and loaded from the file.
                using var s = typeof(Bundles).Assembly.GetManifestResourceStream("AmmoOverhaul.Bundles." + name);
                if (s == null) { Plugin.Logger.LogWarning($"Bundle {name} missing from the DLL."); return null; }
                var ms = new MemoryStream(); s.CopyTo(ms);
                byte[] bytes = ms.ToArray();
                string dir = Path.Combine(BepInEx.Paths.CachePath, "AmmoOverhaul");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, name + ".bundle");
                if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length || !Same(file, bytes)) File.WriteAllBytes(file, bytes);
                b = LoadFromFile(file);
                if (b == null) Plugin.Logger.LogWarning($"Bundle {name} failed to load.");
                else Plugin.Logger.LogInfo($"Bundle {name} loaded.");
                loaded[name] = b;
                return b;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Bundle {name} failed to load: {e.Message}"); return null; }
        }

        // Unity 6 passes strings to its native calls as a span; the interop wrappers for AssetBundle.LoadFromFile and
        // LoadFromMemory are rebuilt from that managed code and fail (Il2CppSystem.ReadOnlySpan missing). So the native
        // call is made directly: LoadFromFile_Internal_Injected(ref ManagedSpanWrapper path, uint crc, ulong offset).
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private unsafe struct SpanWrapper { public void* Begin; public int Length; }
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private delegate IntPtr LoadFromFileICall(ref SpanWrapper path, uint crc, ulong offset);
        private static LoadFromFileICall loadFromFile;

        private static unsafe AssetBundle LoadFromFile(string file)
        {
            loadFromFile ??= IL2CPP.ResolveICall<LoadFromFileICall>("UnityEngine.AssetBundle::LoadFromFile_Internal_Injected");
            // The call returns Unity's native object, not the managed one: find the managed bundle among the loaded ones.
            var before = new HashSet<IntPtr>();
            foreach (var x in AssetBundle.GetAllLoadedAssetBundles_Native()) if (x != null) before.Add(x.Pointer);
            IntPtr native;
            fixed (char* p = file)
            {
                var w = new SpanWrapper { Begin = p, Length = file.Length };
                native = loadFromFile(ref w, 0u, 0ul);
            }
            if (native == IntPtr.Zero) return null;
            foreach (var x in AssetBundle.GetAllLoadedAssetBundles_Native()) if (x != null && !before.Contains(x.Pointer)) return x;
            return null;
        }

        private static bool Same(string file, byte[] bytes)
        {
            try
            {
                var old = File.ReadAllBytes(file);
                if (old.Length != bytes.Length) return false;
                for (int i = 0; i < old.Length; i++) if (old[i] != bytes[i]) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>The asset whose file is name.ext (any folder), kept loaded for the session.</summary>
        internal static T Load<T>(string bundle, string fileName) where T : UnityEngine.Object
        {
            var b = Get(bundle);
            if (b == null) return null;
            // By type, then by object name (LoadAsset takes a string: the same broken wrapper as above).
            string want = System.IO.Path.GetFileNameWithoutExtension(fileName);
            if (!all.TryGetValue((bundle, typeof(T)), out var objs))
            {
                objs = new List<UnityEngine.Object>();
                // the async loader takes no string; reading allAssets waits for it
                foreach (var o in b.LoadAllAssetsAsync(Il2CppType.Of<T>()).allAssets) if (o != null) objs.Add(o);
                all[(bundle, typeof(T))] = objs;
            }
            foreach (var o in objs)
            {
                if (!string.Equals(o.name, want, StringComparison.OrdinalIgnoreCase)) continue;
                var a = o.TryCast<T>();
                if (a != null) a.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                return a;
            }
            return null;
        }
    }
}
