using System;
using System.Collections.Generic;
using System.IO;
using ImpactFxShared;
using UnityEngine;
using UnityEngine.VFX;

/// <summary>
/// Play-mode half of the impact preview (the VFX system only simulates in play mode): plays each recipe on the plate
/// at a fixed 1/120 s frame step, grabs frames at fixed times into a sheet, then quits the editor.
/// </summary>
public class ImpactPreviewRunner : MonoBehaviour
{
    public VisualEffectAsset Sparks, Smoke;
    public Camera Cam, Rear;
    public RenderTexture Rt, RearRt;
    public List<string> Names = new List<string>();
    public string OutDir = "Build/preview";

    static readonly float[] Times = { 0.02f, 0.08f, 0.2f, 0.45f, 0.9f };
    const float Step = 1f / 120f;

    int index = -1, shot;
    float t;
    List<Emitter> live = new List<Emitter>();
    Texture2D sheet;

    void Start()
    {
        Time.captureDeltaTime = Step;
        var probe = new GameObject("probe").AddComponent<VisualEffect>();
        probe.visualEffectAsset = Sparks;
        Debug.Log($"[ImpactPreview] sparks defaults: size {probe.GetVector2("Size Min/Max")}, width {probe.GetFloat("Sparkle Width")}, density {probe.GetFloat("Density")}, burst {probe.GetVector2("Burst Count Min/Max")}, life {probe.GetVector2("Lifetime Min/Max")}, vel {probe.GetVector3("Initial Velocity_vector")}, div {probe.GetFloat("Initial Velocity Divergence")}, exp {probe.GetFloat("HDRP Exposure Weight")}, rate {probe.GetFloat("Spawn Rate")}, loop {probe.GetVector2("Loop Duration Min/Max")}, bounds {probe.GetVector3("Bounds_center")} {probe.GetVector3("Bounds_size")}");
        var cg = probe.GetGradient("Color Over Life"); if (cg != null) foreach (var k in cg.colorKeys) Debug.Log($"[ImpactPreview]   colour key {k.time}: {k.color}");
        var fg = probe.GetGradient("Sparkle Fire Gradient"); if (fg != null) foreach (var k in fg.colorKeys) Debug.Log($"[ImpactPreview]   fire key {k.time}: {k.color}");
        var sm = new GameObject("probe2").AddComponent<VisualEffect>(); sm.visualEffectAsset = Smoke;
        Debug.Log($"[ImpactPreview] smoke defaults: rate {sm.GetFloat("Spawn Rate")}, life {sm.GetFloat("LifeTime")}, vel {sm.GetVector3("Initial Velocity_vector")}, force {sm.GetVector3("Global Force_vector")}, drag {sm.GetFloat("Drag")}");
        var sg = sm.GetGradient("Color Over Life"); if (sg != null) foreach (var k in sg.colorKeys) Debug.Log($"[ImpactPreview]   smoke colour {k.time}: {k.color}");
        Destroy(probe.gameObject); Destroy(sm.gameObject);
        Next();
    }

    void Next()
    {
        foreach (var e in live) if (e.Go != null) Destroy(e.Go);
        live.Clear();
        index++;
        if (index >= Names.Count) { Debug.Log("[ImpactPreview] done"); Quit(); return; }
        if (Names[index] == "sample_sparks")
        {
            var go = new GameObject("sample"); go.transform.position = new Vector3(0f, -0.5f, -0.3f);
            var v = go.AddComponent<VisualEffect>(); v.visualEffectAsset = Sparks; v.Play();
            live = new List<Emitter> { new Emitter { Go = go, Vfx = v, StopAt = 99f, EndAt = 99f } };
            t = 0f; shot = 0; sheet = new Texture2D(Rt.width * Times.Length, Rt.height * 2, TextureFormat.RGB24, false);
            return;
        }
        string[] parts = Names[index].Split('_');
        var o = (Outcome)Enum.Parse(typeof(Outcome), parts[1], true);
        var recipe = Recipes.Of(parts[0], o);
        var hit = new Hit { Point = new Vector3(0f, 0.2f, 0f), Normal = Vector3.back, Dir = new Vector3(0.25f, -0.2f, 1f).normalized, Thickness = 0.08f, Scale = 1f };
        live = Player.Play(recipe, hit, Sparks, Smoke, null, 0f, true);
        t = 0f; shot = 0;
        sheet = new Texture2D(Rt.width * Times.Length, Rt.height * 2, TextureFormat.RGB24, false);
    }

    void Update()
    {
        if (index < 0 || index >= Names.Count) return;
        foreach (var e in live) e.Update(t);
        if (shot < Times.Length && t >= Times[shot])
        {
            Cam.Render();
            RenderTexture.active = Rt;
            sheet.ReadPixels(new Rect(0, 0, Rt.width, Rt.height), shot * Rt.width, Rt.height);   // top row: the entry face
            Rear.Render();
            RenderTexture.active = RearRt;
            sheet.ReadPixels(new Rect(0, 0, Rt.width, Rt.height), shot * Rt.width, 0);           // bottom row: the exit side
            RenderTexture.active = null;
            shot++;
            if (shot == Times.Length)
            {
                sheet.Apply();
                Directory.CreateDirectory(OutDir);
                File.WriteAllBytes(Path.Combine(OutDir, Names[index] + ".png"), sheet.EncodeToPNG());
                Debug.Log($"[ImpactPreview] {Names[index]}");
                Next();
                return;
            }
        }
        t += Step;
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(0);
#else
        Application.Quit();
#endif
    }
}
