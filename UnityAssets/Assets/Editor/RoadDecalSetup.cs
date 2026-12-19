using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Battle Overhaul road decal: makes Assets/Bundles/roaddecal/RoadDecal.mat (the custom decal shader with its keywords,
/// colour masks and passes set the way HDRP's decal material validation sets them) and builds the bundles.
/// Unity.exe -batchmode -quit -projectPath . -executeMethod RoadDecalSetup.Run
/// </summary>
public static class RoadDecalSetup
{
    [MenuItem("Sprocket Mods/Road decal material")]
    public static void MakeMaterial()
    {
        const string path = "Assets/Bundles/roaddecal/RoadDecal.mat";
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Bundles/roaddecal/RoadDecal.shader");
        if (shader == null) throw new System.Exception("RoadDecal.shader missing or failed to import");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = shader;
        mat.SetFloat("_AffectAlbedo", 1f);
        mat.SetFloat("_AffectNormal", 1f);
        mat.SetFloat("_AffectAO", 1f);
        mat.SetFloat("_AffectMetal", 0f);
        mat.SetFloat("_AffectSmoothness", 1f);
        mat.SetFloat("_AffectEmission", 0f);
        mat.SetFloat("_MaskBlendSrc", 0f); // blend from albedo alpha (the edge fade)
        mat.SetFloat("_NormalBlendSrc", 0f);
        foreach (var k in new[] { "_COLORMAP", "_NORMALMAP", "_MASKMAP", "_MATERIAL_AFFECTS_ALBEDO", "_MATERIAL_AFFECTS_NORMAL", "_MATERIAL_AFFECTS_MASKMAP" })
            mat.EnableKeyword(k);
        mat.SetInt("_DecalColorMask0", (int)ColorWriteMask.All);
        mat.SetInt("_DecalColorMask1", (int)ColorWriteMask.All);
        mat.SetInt("_DecalColorMask2", (int)(ColorWriteMask.Green | ColorWriteMask.Blue | ColorWriteMask.Alpha));
        mat.SetInt("_DecalColorMask3", (int)ColorWriteMask.Green);
        mat.SetShaderPassEnabled("DBufferProjector", true);
        mat.SetShaderPassEnabled("DBufferMesh", true);
        mat.SetShaderPassEnabled("DecalProjectorForwardEmissive", false);
        mat.SetShaderPassEnabled("DecalMeshForwardEmissive", false);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        Debug.Log("[RoadDecalSetup] material ready, shader errors: " + ShaderUtil.GetShaderMessageCount(shader));
        foreach (var m in ShaderUtil.GetShaderMessages(shader)) Debug.Log($"[RoadDecalSetup] {m.severity} {m.file}:{m.line} {m.message}");
    }

    public static void Run()
    {
        MakeMaterial();
        BundleBuilder.BuildAll();
    }
}
