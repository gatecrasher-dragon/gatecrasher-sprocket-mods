using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds every asset bundle (folders under Assets/Bundles; each folder is one bundle named after it) for
/// Windows into Build/. The mods embed the bundle files in their DLLs. Batch mode:
/// Unity.exe -batchmode -quit -projectPath . -executeMethod BundleBuilder.BuildAll
/// </summary>
public static class BundleBuilder
{
    [MenuItem("Sprocket Mods/Build bundles")]
    public static void BuildAll()
    {
        const string root = "Assets/Bundles";
        foreach (var dir in Directory.GetDirectories(root))
        {
            string bundle = Path.GetFileName(dir).ToLowerInvariant();
            foreach (var guid in AssetDatabase.FindAssets("", new[] { dir.Replace('\\', '/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.IsValidFolder(path)) continue;
                var importer = AssetImporter.GetAtPath(path);
                if (importer != null && importer.assetBundleName != bundle) importer.assetBundleName = bundle;
            }
        }
        EnsurePipeline();
        Directory.CreateDirectory("Build");
        var manifest = BuildPipeline.BuildAssetBundles("Build", BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                                                       BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new System.Exception("Bundle build failed.");
        foreach (var b in manifest.GetAllAssetBundles()) Debug.Log($"[BundleBuilder] built {b}: {new FileInfo(Path.Combine("Build", b)).Length} bytes");
    }

    /// <summary>HDRP must be the project's pipeline, or shaders build without HDRP's passes and variants.</summary>
    public static void EnsurePipeline()
    {
        if (PlayerSettings.colorSpace != ColorSpace.Linear) { PlayerSettings.colorSpace = ColorSpace.Linear; AssetDatabase.SaveAssets(); }
        // A project made by hand has an empty VFX manager (no compute shaders): effects never run. The VFX package's own fix.
        var vfxEditor = System.Type.GetType("VFXManagerEditor, Unity.VisualEffectGraph.Editor");
        vfxEditor?.GetMethod("CheckVFXManager", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.Invoke(null, null);
        var pre = System.Type.GetType("UnityEditor.VFX.VFXGraphPreprocessor, Unity.VisualEffectGraph.Editor");
        pre?.GetMethod("CheckCompilationVersion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.Invoke(null, null);
        // The editor runs VFX only once the VFX editor tools have switched it on (they do it when first used).
        var act = typeof(UnityEngine.VFX.VFXManager).GetProperty("activateVFX", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        act?.SetValue(null, true);
        Debug.Log($"[BundleBuilder] activateVFX {(act != null ? act.GetValue(null) : "missing")}");
        Debug.Log($"[BundleBuilder] VFX manager checked ({vfxEditor != null}, {pre != null})");
        AssetDatabase.SaveAssets();
        const string path = "Assets/Settings/HDRP.asset";
        var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset>(path);
        if (asset == null)
        {
            Directory.CreateDirectory("Assets/Settings");
            asset = ScriptableObject.CreateInstance<UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
        }
        if (UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline != asset)
        {
            UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline = asset;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            AssetDatabase.SaveAssets();
        }
        Debug.Log($"[BundleBuilder] pipeline {UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline?.name}");
    }

    /// <summary>A small test asset so the pipeline can be checked end to end.</summary>
    public static void MakeTest()
    {
        var tex = new Texture2D(4, 4);
        for (int i = 0; i < 16; i++) tex.SetPixel(i % 4, i / 4, (i % 2 == 0) ? Color.white : Color.red);
        tex.Apply();
        File.WriteAllBytes("Assets/Bundles/test/checker.png", tex.EncodeToPNG());
        AssetDatabase.Refresh();
        var shader = Shader.Find("HDRP/Lit");
        var mat = new Material(shader != null ? shader : Shader.Find("Standard"));
        mat.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Bundles/test/checker.png"));
        AssetDatabase.CreateAsset(mat, "Assets/Bundles/test/test_lit.mat");
        AssetDatabase.SaveAssets();
        Debug.Log($"[BundleBuilder] test made, shader {(shader != null ? shader.name : "missing")}");
    }
}
