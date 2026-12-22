using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.VFX;

/// <summary>
/// Animated preview of Battle Overhaul's white phosphorus smoke grenades (Build/preview/smoke.gif): a tank-sized block
/// fires a 4-tube salvo forward. Batch mode (not -nographics, no -quit):
/// Unity.exe -batchmode -projectPath . -executeMethod SmokePreview.Render
/// </summary>
public static class SmokePreview
{
    public static void Render()
    {
        const string path = "Assets/Bundles/impactfx/Smoke.vfx";
        BundleBuilder.EnsurePipeline();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var smoke = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var cam = new GameObject("cam").AddComponent<Camera>();
        var hd = cam.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        hd.backgroundColorHDR = new Color(0.55f, 0.6f, 0.66f);
        cam.transform.position = new Vector3(-48f, 7f, -14f);
        cam.transform.LookAt(new Vector3(0f, 6f, 20f));
        cam.fieldOfView = 50f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 1000f;
        var rt = new RenderTexture(480, 270, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;

        var sunGo = new GameObject("sun");
        sunGo.AddHDLight(LightType.Directional);
        var sun = sunGo.GetComponent<Light>();
        sun.lightUnit = LightUnit.Lux; sun.intensity = 30000f;
        sunGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
        var vol = new GameObject("volume").AddComponent<Volume>();
        vol.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var exp = profile.Add<Exposure>(true);
        exp.mode.Override(ExposureMode.Fixed); exp.fixedExposure.Override(13f);
        vol.sharedProfile = profile;

        var lit = new Material(Shader.Find("HDRP/Lit"));
        lit.SetFloat("_Smoothness", 0.2f);
        HDMaterial.ValidateMaterial(lit);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.localScale = new Vector3(40f, 1f, 40f);
        var gm = new Material(lit); gm.SetColor("_BaseColor", new Color(0.33f, 0.36f, 0.2f));
        ground.GetComponent<MeshRenderer>().sharedMaterial = gm;
        var hull = GameObject.CreatePrimitive(PrimitiveType.Cube);
        hull.transform.position = new Vector3(0f, 1.2f, 0f); hull.transform.localScale = new Vector3(3.4f, 1.6f, 7f);
        var tm = new Material(lit); tm.SetColor("_BaseColor", new Color(0.25f, 0.27f, 0.17f));
        hull.GetComponent<MeshRenderer>().sharedMaterial = tm;
        var turret = GameObject.CreatePrimitive(PrimitiveType.Cube);
        turret.transform.position = new Vector3(0f, 2.45f, 0.3f); turret.transform.localScale = new Vector3(2.6f, 0.9f, 3f);
        turret.GetComponent<MeshRenderer>().sharedMaterial = tm;
        var gun = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        gun.transform.position = new Vector3(0f, 2.5f, 4f); gun.transform.rotation = Quaternion.Euler(90f, 0f, 0f); gun.transform.localScale = new Vector3(0.2f, 2.5f, 0.2f);
        gun.GetComponent<MeshRenderer>().sharedMaterial = tm;

        var runner = new GameObject("runner").AddComponent<SmokePreviewRunner>();
        runner.Smoke = smoke; runner.Cam = cam; runner.Rt = rt;
        // Four tubes on the turret front corners, fanned out, 20 degrees up.
        float[] yaw = { -40f, -15f, 15f, 40f };
        runner.Muzzles = new Vector3[4]; runner.Dirs = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            runner.Muzzles[i] = new Vector3(yaw[i] < 0 ? -1.2f : 1.2f, 3.0f, 1.7f);
            runner.Dirs[i] = Quaternion.Euler(-30f, yaw[i], 0f) * Vector3.forward;
        }
        cam.enabled = true;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorApplication.EnterPlaymode();
    }
}
