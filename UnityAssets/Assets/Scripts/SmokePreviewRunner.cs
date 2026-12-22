using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.VFX;

/// <summary>
/// Play-mode half of the smoke grenade preview: a copy of Battle Overhaul's SmokeFx and HouseFx.Emit (keep in step),
/// a 4-tube salvo fired from a tank-sized block, the frames written as an animated GIF (Build/preview/smoke.gif).
/// </summary>
public class SmokePreviewRunner : MonoBehaviour
{
    public VisualEffectAsset Smoke;
    public Camera Cam;
    public RenderTexture Rt;
    public string OutDir = "Build/preview";
    public float Brightness = 6f;          // Battle Overhaul "Dust brightness"
    public float Speed = 28f, Fuse = 1.1f, Gap = 0.1f;
    public Vector3[] Muzzles, Dirs;

    const float Step = 1f / 60f, FrameEvery = 0.1f, Length = 16f;
    float t, nextFrame;
    int launched;
    readonly List<byte[]> frames = new List<byte[]>();

    // ---- copy of SmokeFx --------------------------------------------------------------------------------
    class Mover { public GameObject Go; public VisualEffect Trail, Ember; public Vector3 Pos, Vel; public float Drag, BurnUntil, KillAt, Born; public bool Grenade, Landed, Burst; }
    class Puff { public GameObject Go; public VisualEffect V; public float Rate, StartAt, StopAt, EndAt; public bool Started, Stopped; }
    readonly List<Mover> movers = new List<Mover>();
    readonly List<Puff> puffs = new List<Puff>();

    void Start() { Time.captureDeltaTime = Step; }

    void Fire(Vector3 muzzle, Vector3 dir)
    {
        var m = NewMover(muzzle, dir.normalized * Speed, 0.05f);
        m.Grenade = true; m.BurnUntil = t + Fuse; m.KillAt = t + Fuse + 8f;
        Configure(m.Trail, 14f, 3f, 0.15f, 1.2f, 0.35f, false);
        Configure(m.Ember, 40f, 0.08f, 0.3f, 0.15f, 1f, true);
        Emit(muzzle, dir.normalized * 3f, 1.2f, 0.3f, 1.6f, 0f, 0.12f, 2.5f, 120f, Vector3.up * 0.1f, White(0.9f));
    }

    Mover NewMover(Vector3 at, Vector3 vel, float drag)
    {
        var go = new GameObject("mover"); go.transform.position = at;
        var tr = new GameObject("trail"); tr.transform.SetParent(go.transform, false);
        var em = new GameObject("ember"); em.transform.SetParent(go.transform, false);
        var m = new Mover { Born = t, Go = go, Trail = tr.AddComponent<VisualEffect>(), Ember = em.AddComponent<VisualEffect>(), Pos = at, Vel = vel, Drag = drag };
        m.Trail.visualEffectAsset = Smoke; m.Ember.visualEffectAsset = Smoke;
        movers.Add(m);
        return m;
    }

    void Configure(VisualEffect v, float rate, float life, float size0, float size1, float alpha, bool ember)
    {
        v.SetFloat("Spawn Rate", rate);
        v.SetVector3("Initial Velocity_vector", ember ? Vector3.zero : new Vector3(0f, 0.15f, 0f));
        v.SetFloat("Initial Velocity Divergence", ember ? 0.05f : 0.35f);
        v.SetVector3("Global Force_vector", ember ? Vector3.zero : new Vector3(0.12f, -0.03f, 0.08f));
        v.SetFloat("Drag", 1.2f);
        v.SetVector3("Bounds_center", Vector3.zero); v.SetVector3("Bounds_size", new Vector3(80f, 40f, 80f));
        v.SetFloat("LifeTime", life);
        v.SetAnimationCurve("Size Over Life", ember
            ? new AnimationCurve(new Keyframe(0f, size0), new Keyframe(1f, size1))
            : new AnimationCurve(new Keyframe(0f, size0), new Keyframe(0.2f, Mathf.Lerp(size0, size1, 0.55f)), new Keyframe(1f, size1)));
        v.SetGradient("Color Over Life", ember ? Ember() : White(alpha));
        v.Play();
    }

    Gradient White(float alpha)
    {
        float k = Brightness * 1.3f;
        var c0 = new Color(0.92f, 0.92f, 0.9f) * k; var c1 = new Color(0.82f, 0.83f, 0.84f) * k;
        var g = new Gradient { mode = GradientMode.Blend };
        g.SetKeys(new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f * alpha, 0.04f), new GradientAlphaKey(0.75f * alpha, 0.6f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static Gradient Ember()
    {
        var c0 = new Color(1f, 0.85f, 0.55f) * 60f; var c1 = new Color(1f, 0.6f, 0.25f) * 30f;
        var g = new Gradient { mode = GradientMode.Blend };
        g.SetKeys(new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.5f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static Gradient Flash()
    {
        var c = new Color(1f, 0.95f, 0.85f) * 40f;
        var g = new Gradient { mode = GradientMode.Blend };
        g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c * 0.2f, 1f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    void Burst(Mover g)
    {
        var at = g.Pos;
        var fwd = new Vector3(g.Vel.x, 0f, g.Vel.z); fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
        var side = Vector3.Cross(Vector3.up, fwd);
        Emit(at, Vector3.zero, 2.5f, 1.5f, 4f, 0f, 0.15f, 0.5f, 200f, Vector3.zero, Flash());
        Emit(at, Vector3.up * 0.4f, 3f, 2f, 7f, 0f, 0.3f, 14f, 120f, new Vector3(0.1f, -0.06f, 0.06f), White(0.9f));
        for (int i = 0; i < 20; i++)
        {
            float a = (i + UnityEngine.Random.value * 0.6f) / 20 * Mathf.PI * 2f;
            var outDir = Mathf.Cos(a) * fwd + Mathf.Sin(a) * side;
            var v = outDir * UnityEngine.Random.Range(6f, 12f) + Vector3.up * UnityEngine.Random.Range(3f, 10f) + fwd * 2f;
            var p = NewMover(at, v, UnityEngine.Random.Range(0.5f, 0.9f));
            p.BurnUntil = t + UnityEngine.Random.Range(2.5f, 4f); p.KillAt = p.BurnUntil + 22f;
            Configure(p.Trail, 32f, 12f, 0.35f, 3.6f, 0.8f, false);
            Configure(p.Ember, 60f, 0.12f, 0.5f, 0.2f, 1f, true);
        }
        var ground = at;
        if (Physics.Raycast(at, Vector3.down, out var hit, 40f)) ground = hit.point;
        for (int i = 0; i < 3; i++)
            Emit(ground + Vector3.up * 1.5f + side * (i - 1) * 6f + fwd * 2f, Vector3.up * 0.05f, 1.4f, 3f, 11f, 1.2f, 4f, 30f, 14f, new Vector3(0.18f, -0.02f, 0.1f), White(0.7f));
    }

    void Emit(Vector3 at, Vector3 vel, float divergence, float size0, float size1, float delay, float burst, float life, float rate, Vector3 force, Gradient colour)
    {
        var go = new GameObject("puff"); go.transform.position = at;
        var v = go.AddComponent<VisualEffect>(); v.visualEffectAsset = Smoke;
        v.SetFloat("Spawn Rate", delay > 0f ? 0f : rate);
        v.SetVector3("Initial Velocity_vector", vel);
        v.SetFloat("Initial Velocity Divergence", divergence);
        v.SetVector3("Global Force_vector", force);
        v.SetFloat("Drag", 1.1f);
        v.SetVector3("Bounds_center", new Vector3(0f, 6f, 0f)); v.SetVector3("Bounds_size", new Vector3(60f, 30f, 60f));
        v.SetFloat("LifeTime", life);
        v.SetAnimationCurve("Size Over Life", new AnimationCurve(new Keyframe(0f, size0 * 0.8f), new Keyframe(0.15f, size0 * 1.6f), new Keyframe(1f, size1 * 1.6f)));
        v.SetGradient("Color Over Life", colour);
        v.Play();
        puffs.Add(new Puff { Go = go, V = v, Rate = rate, StartAt = t + delay, Started = delay <= 0f, StopAt = t + delay + burst, EndAt = t + delay + burst + life + 0.5f });
    }

    void Stop(Mover m) { m.Trail.SetFloat("Spawn Rate", 0f); m.Ember.SetFloat("Spawn Rate", 0f); }

    void TickFx(float dt)
    {
        for (int i = puffs.Count - 1; i >= 0; i--)
        {
            var p = puffs[i];
            if (!p.Started && t >= p.StartAt) { p.Started = true; p.V.SetFloat("Spawn Rate", p.Rate); }
            if (p.Started && !p.Stopped && t >= p.StopAt) { p.Stopped = true; p.V.SetFloat("Spawn Rate", 0f); }
            if (t >= p.EndAt) { Destroy(p.Go); puffs.RemoveAt(i); }
        }
        for (int i = movers.Count - 1; i >= 0; i--)
        {
            var m = movers[i];
            if (t >= m.KillAt) { Destroy(m.Go); movers.RemoveAt(i); continue; }
            bool burning = t < m.BurnUntil;
            if (m.Grenade && !m.Burst && !burning) { m.Burst = true; Burst(m); Stop(m); continue; }
            if (!burning) { if (!m.Landed) Stop(m); m.Landed = true; continue; }
            if (m.Landed) continue;
            var vel = m.Vel + Vector3.down * 9.81f * dt;
            vel *= 1f / (1f + m.Drag * dt);
            var next = m.Pos + vel * dt;
            if (t - m.Born > 0.08f && Physics.Linecast(m.Pos, next, out var hit))
            {
                next = hit.point + hit.normal * 0.05f;
                m.Landed = true;
                if (m.Grenade && !m.Burst) { m.Pos = next; m.Burst = true; Burst(m); Stop(m); continue; }
                m.Trail.SetFloat("Spawn Rate", 3f);
            }
            m.Vel = vel; m.Pos = next; m.Go.transform.position = next;
        }
    }

    // ---- frames -----------------------------------------------------------------------------------------
    void Update()
    {
        while (launched < Muzzles.Length && t >= 0.5f + launched * Gap) { Fire(Muzzles[launched], Dirs[launched]); launched++; }
        TickFx(Step);
        if (t >= nextFrame)
        {
            nextFrame += FrameEvery;
            Cam.Render();
            RenderTexture.active = Rt;
            var tex = new Texture2D(Rt.width, Rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Rt.width, Rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            frames.Add(tex.GetRawTextureData());
            if (frames.Count % 20 == 1) { Directory.CreateDirectory(OutDir); File.WriteAllBytes(Path.Combine(OutDir, $"smoke_{frames.Count:000}.png"), tex.EncodeToPNG()); }
            Destroy(tex);
        }
        t += Step;
        if (t >= Length)
        {
            Directory.CreateDirectory(OutDir);
            File.WriteAllBytes(Path.Combine(OutDir, "smoke.gif"), Gif.Encode(frames, Rt.width, Rt.height, (int)(FrameEvery * 100)));
            Debug.Log($"[SmokePreview] done, {frames.Count} frames");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#endif
            enabled = false;
        }
    }
}

/// <summary>Minimal animated GIF writer: a fixed 256-colour palette (6x6x6 cube + 40 greys), LZW, looping.</summary>
public static class Gif
{
    public static byte[] Encode(List<byte[]> rgbFrames, int w, int h, int delayCs)
    {
        var pal = new byte[768];
        int n = 0;
        for (int r = 0; r < 6; r++) for (int g = 0; g < 6; g++) for (int b = 0; b < 6; b++) { pal[n * 3] = (byte)(r * 51); pal[n * 3 + 1] = (byte)(g * 51); pal[n * 3 + 2] = (byte)(b * 51); n++; }
        for (int i = 0; i < 40; i++) { byte v = (byte)(3 + i * 252 / 39); pal[n * 3] = pal[n * 3 + 1] = pal[n * 3 + 2] = v; n++; }
        // Lookup by 5-bit-per-channel colour.
        var lut = new byte[32768];
        for (int c = 0; c < 32768; c++)
        {
            int r = ((c >> 10) & 31) * 255 / 31, g = ((c >> 5) & 31) * 255 / 31, b = (c & 31) * 255 / 31;
            int best = 0, bestD = int.MaxValue;
            for (int i = 0; i < 256; i++) { int dr = r - pal[i * 3], dg = g - pal[i * 3 + 1], db = b - pal[i * 3 + 2]; int d = dr * dr * 3 + dg * dg * 4 + db * db * 2; if (d < bestD) { bestD = d; best = i; } }
            lut[c] = (byte)best;
        }
        var o = new MemoryStream();
        void U16(int v) { o.WriteByte((byte)v); o.WriteByte((byte)(v >> 8)); }
        o.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"), 0, 6);
        U16(w); U16(h); o.WriteByte(0xF7); o.WriteByte(0); o.WriteByte(0);
        o.Write(pal, 0, 768);
        o.Write(new byte[] { 0x21, 0xFF, 11 }, 0, 3); o.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"), 0, 11); o.Write(new byte[] { 3, 1, 0, 0, 0 }, 0, 5);
        var idx = new byte[w * h];
        foreach (var f in rgbFrames)
        {
            for (int y = 0; y < h; y++)       // texture rows are bottom-up
                for (int x = 0; x < w; x++)
                {
                    int s = ((h - 1 - y) * w + x) * 3;
                    idx[y * w + x] = lut[((f[s] >> 3) << 10) | ((f[s + 1] >> 3) << 5) | (f[s + 2] >> 3)];
                }
            o.Write(new byte[] { 0x21, 0xF9, 4, 0 }, 0, 4); U16(delayCs); o.WriteByte(0); o.WriteByte(0);
            o.WriteByte(0x2C); U16(0); U16(0); U16(w); U16(h); o.WriteByte(0);
            Lzw(o, idx);
        }
        o.WriteByte(0x3B);
        return o.ToArray();
    }

    static void Lzw(Stream o, byte[] data)
    {
        const int minSize = 8, clear = 256, eoi = 257;
        o.WriteByte(minSize);
        var block = new List<byte>(255);
        int acc = 0, bits = 0;
        void Out(int code, int size)
        {
            acc |= code << bits; bits += size;
            while (bits >= 8) { block.Add((byte)acc); acc >>= 8; bits -= 8; if (block.Count == 255) { o.WriteByte(255); o.Write(block.ToArray(), 0, 255); block.Clear(); } }
        }
        var dict = new Dictionary<int, int>();
        int codeSize = minSize + 1, next = eoi + 1;
        Out(clear, codeSize);
        int prefix = data[0];
        for (int i = 1; i < data.Length; i++)
        {
            int k = data[i], key = (prefix << 8) | k;
            if (dict.TryGetValue(key, out int c)) { prefix = c; continue; }
            Out(prefix, codeSize);
            if (next < 4096) { dict[key] = next++; if (next > (1 << codeSize) && codeSize < 12) codeSize++; }
            else { Out(clear, codeSize); dict.Clear(); codeSize = minSize + 1; next = eoi + 1; }
            prefix = k;
        }
        Out(prefix, codeSize);
        Out(eoi, codeSize);
        if (bits > 0) block.Add((byte)acc);
        if (block.Count > 0) { o.WriteByte((byte)block.Count); o.Write(block.ToArray(), 0, block.Count); }
        o.WriteByte(0);
    }
}
