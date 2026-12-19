using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.VFX;
using ImpactFxShared;

/// <summary>
/// Renders impact effects to picture sheets (Build/preview/*.png): a steel plate facing the camera, the effect played
/// on it and simulated, frames grabbed at fixed times. Batch mode (not -nographics):
/// Unity.exe -batchmode -quit -projectPath . -executeMethod ImpactPreview.RenderAll
/// The recipes here mirror the mod's (AmmoOverhaul ImpactFx); keep them in step.
/// </summary>
public static class ImpactPreview
{
    const int W = 480, H = 360;
    static readonly float[] Times = { 0.02f, 0.08f, 0.2f, 0.45f, 0.9f };

    public static void RenderAll()
    {
        var sparks = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>("Assets/Bundles/impactfx/Sparks.vfx");
        var smoke = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>("Assets/Bundles/impactfx/Smoke.vfx");
        if (sparks == null || smoke == null) throw new Exception("impactfx assets missing");
        BundleBuilder.EnsurePipeline();
        AssetDatabase.ImportAsset("Assets/Bundles/impactfx/Sparks.vfx", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/Bundles/impactfx/Smoke.vfx", ImportAssetOptions.ForceUpdate);
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Bundles/impactfx/Sparks.vfx"))
            if (o is Shader sh) Debug.Log($"[ImpactPreview] sparks shader {sh.name}: supported {sh.isSupported}, passes {sh.passCount}, errors {ShaderUtil.GetShaderMessageCount(sh)}");
            else if (o != null) Debug.Log($"[ImpactPreview] sparks sub-asset {o.GetType().Name} {o.name}");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("cam");
        var cam = camGo.AddComponent<Camera>();
        camGo.AddComponent<HDAdditionalCameraData>();
        cam.transform.position = new Vector3(1.4f, 0.6f, -2.2f);
        cam.transform.LookAt(new Vector3(0f, 0.2f, 0f));
        cam.fieldOfView = 45f;
        cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        cam.targetTexture = rt;

        var sunGo = new GameObject("sun");
        sunGo.AddHDLight(LightType.Directional);
        var sun = sunGo.GetComponent<Light>();
        sun.lightUnit = LightUnit.Lux;
        sun.intensity = 30000f;
        sun.color = Color.white;
        sunGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

        var volGo = new GameObject("volume");
        var vol = volGo.AddComponent<Volume>();
        vol.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var exp = profile.Add<Exposure>(true);
        exp.mode.Override(ExposureMode.Fixed);
        exp.fixedExposure.Override(13f);
        Debug.Log($"[ImpactPreview] sun {sun.intensity} {sun.lightUnit}, pipeline {GraphicsSettings.currentRenderPipeline}");
        vol.sharedProfile = profile;

        var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
        plate.transform.localScale = new Vector3(3f, 2f, 0.08f);
        plate.transform.position = new Vector3(0f, 0.2f, 0.04f);   // face at z = 0, facing -z (the camera)
        var mat = new Material(Shader.Find("HDRP/Lit"));
        mat.SetColor("_BaseColor", new Color(0.32f, 0.34f, 0.3f));
        mat.SetFloat("_Smoothness", 0.35f);
        HDMaterial.ValidateMaterial(mat);
        plate.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.position = new Vector3(0f, -0.8f, 0f);
        ground.GetComponent<MeshRenderer>().sharedMaterial = new Material(mat) { color = new Color(0.4f, 0.36f, 0.3f) };


        string only = Environment.GetEnvironmentVariable("IMPACT_ONLY");
        var runner = new GameObject("runner").AddComponent<ImpactPreviewRunner>();
        runner.Sparks = sparks; runner.Smoke = smoke; runner.Cam = cam; runner.Rt = rt;
        // A second camera behind the plate: the exit side of penetrations.
        var rearGo = new GameObject("rear cam");
        var rear = rearGo.AddComponent<Camera>();
        rearGo.AddComponent<HDAdditionalCameraData>();
        rear.transform.position = new Vector3(-1.3f, 0.6f, 2.3f);
        rear.transform.LookAt(new Vector3(0.15f, 0.1f, 0.3f));
        rear.fieldOfView = 45f; rear.nearClipPlane = 0.05f;
        var rearRt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        rear.targetTexture = rearRt;
        runner.Rear = rear; runner.RearRt = rearRt;
        if (only == "sample_sparks") runner.Names.Add("sample_sparks");
        foreach (var fam in Recipes.Families)
            foreach (Outcome o in Enum.GetValues(typeof(Outcome)))
            {
                string name = $"{fam}_{o.ToString().ToLowerInvariant()}";
                if (Recipes.Of(fam, o) == null || (!string.IsNullOrEmpty(only) && !name.Contains(only))) continue;
                runner.Names.Add(name);
            }
        cam.enabled = true;   // VFX only simulate what a camera saw last frame: it has to render every frame
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        Debug.Log($"[ImpactPreview] {runner.Names.Count} sheets; entering play mode");
        EditorApplication.EnterPlaymode();
    }
}
