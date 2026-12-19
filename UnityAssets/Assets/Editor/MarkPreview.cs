using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Renders every parallax mark (Assets/Bundles/parallaxmarks/*.mat) on an armour plate from three views:
/// near-square, oblique and grazing. One sheet: Build/preview/parallax_marks.png. Batch mode (not -nographics):
/// Unity.exe -batchmode -quit -projectPath . -executeMethod MarkPreview.RenderAll
/// </summary>
public static class MarkPreview
{
    const int W = 400, H = 300;
    static string[] Order = { "kinetic_pen", "sub_pen", "apfsds_pen", "heat_pen", "he_pen", "kinetic_stop", "heat_stop", "he_stop", "gouge" };
    static float[] HoleShares;          // ring marks: a black disc stands in for the real (cut) hole
    static string File_ = "parallax_marks";

    /// <summary>The real-hole surrounds, each round a black disc for the cut hole: Build/preview/hole_rings.png.</summary>
    public static void RenderRings()
    {
        Order = new[] { "ring_kinetic", "ring_sub", "ring_rod", "ring_heat", "ring_he" };
        HoleShares = new[] { 0.36f, 0.26f, 0.3f, 0.2f, 0.4f };
        File_ = "hole_rings";
        RenderAll();
    }

    public static void RenderAll()
    {
        BundleBuilder.EnsurePipeline();
        MarkMaker.MakeAll();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("cam");
        var cam = camGo.AddComponent<Camera>();
        camGo.AddComponent<HDAdditionalCameraData>();
        cam.fieldOfView = 30f; cam.nearClipPlane = 0.02f;
        var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;

        var sunGo = new GameObject("sun");
        sunGo.AddHDLight(LightType.Directional);
        var sun = sunGo.GetComponent<Light>();
        sun.lightUnit = LightUnit.Lux; sun.intensity = 30000f;
        sunGo.transform.rotation = Quaternion.Euler(35f, 30f, 0f);   // from the upper left, so relief shows

        var vol = new GameObject("volume").AddComponent<Volume>();
        vol.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var exp = profile.Add<Exposure>(true);
        exp.mode.Override(ExposureMode.Fixed); exp.fixedExposure.Override(13f);
        vol.sharedProfile = profile;

        var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
        plate.transform.localScale = new Vector3(6f, 3f, 0.08f);
        plate.transform.position = new Vector3(0f, 0f, 0.04f);       // face at z = 0, facing -z
        var mat = new Material(Shader.Find("HDRP/Lit"));
        mat.SetColor("_BaseColor", new Color(0.30f, 0.33f, 0.24f));  // olive paint
        mat.SetFloat("_Smoothness", 0.3f);
        HDMaterial.ValidateMaterial(mat);
        plate.GetComponent<MeshRenderer>().sharedMaterial = mat;

        var decalGo = new GameObject("mark");
        decalGo.transform.position = new Vector3(0f, 0f, -0.05f);
        decalGo.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);   // projects into the face
        var proj = decalGo.AddComponent<DecalProjector>();
        proj.size = new Vector3(0.4f, 0.4f, 0.2f);
        proj.pivot = new Vector3(0f, 0f, 0.1f);

        Vector3 target = Vector3.zero;
        var views = new[]
        {
            new Vector3(0.15f, 0.1f, -0.9f),     // near square
            new Vector3(0.55f, 0.25f, -0.55f),   // oblique, ~45 deg
            new Vector3(0.62f, 0.05f, -0.26f),   // grazing, ~67 deg
        };
        var sheet = new Texture2D(W * views.Length, H * Order.Length, TextureFormat.RGB24, false);
        for (int m = 0; m < Order.Length; m++)
        {
            var dm = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Bundles/parallaxmarks/{Order[m]}.mat");
            if (dm == null) { Debug.LogError($"[MarkPreview] missing {Order[m]}"); continue; }
            proj.material = dm;
            GameObject disc = null;
            if (HoleShares != null)
            {
                disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                float d = HoleShares[m] * proj.size.x;
                disc.transform.localScale = new Vector3(d, 0.001f, d);
                disc.transform.SetPositionAndRotation(new Vector3(0f, 0f, -0.0005f), Quaternion.Euler(90f, 0f, 0f));
                var um = new Material(Shader.Find("HDRP/Unlit")); um.SetColor("_UnlitColor", Color.black);
                disc.GetComponent<MeshRenderer>().sharedMaterial = um;
            }
            for (int v = 0; v < views.Length; v++)
            {
                cam.transform.position = views[v];
                cam.transform.LookAt(target);
                cam.Render(); cam.Render();
                RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, W, H), v * W, (Order.Length - 1 - m) * H);
                RenderTexture.active = null;
            }
            if (disc != null) UnityEngine.Object.DestroyImmediate(disc);
            Debug.Log($"[MarkPreview] {Order[m]}");
        }
        sheet.Apply();
        Directory.CreateDirectory("Build/preview");
        File.WriteAllBytes($"Build/preview/{File_}.png", sheet.EncodeToPNG());
        Debug.Log("[MarkPreview] done");
    }
}
