using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using BM = ModuleOverhaul.Models.BustleModel;
using Bake = ModuleOverhaul.Models.Bake;
using PK = ModuleOverhaul.Models.PanelKit;

namespace Prerender;

/// <summary>
/// Movement preview of the bustle autoloader: the belt indexes the chosen round to the station (the short way round), the
/// gun comes to the loading angle and the tray and rammer tilt to it, the round is rammed, the rammer retracts.
/// Rounds and the breech are stand-ins for the preview only.
/// </summary>
static class BustleAnim
{
    const float Fps = 12.5f;
    const int W = 760, H = 460;
    /// <summary>Seconds per holder the belt moves, ram stroke, retraction (shared with the plugin later).</summary>
    internal const float StepTime = 0.45f, RamBase = 0.3f, RamSpeed = 1.66f, RetractBase = 0.2f, RetractSpeed = 2.13f, FoldTime = 0.45f, Settle = 0.15f, Start = 0.2f, GunTime = 0.6f;

    static float Env(string k, float d) => float.TryParse(Environment.GetEnvironmentVariable(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : d;
    static float Ease(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
    static float Seg(float t, float a, float b) => Math.Clamp((t - a) / (b - a), 0f, 1f);
    static Matrix4x4 T(Vector3 p) => Matrix4x4.CreateTranslation(p);
    static Matrix4x4 About(Vector3 p, Matrix4x4 rot) => T(-p) * rot * T(p);

    public static void Run(string o)
    {
        Directory.CreateDirectory(o);
        var r = new AL.Round { Cal = Env("BU_CAL", 0.12f), Proj = Env("BU_PROJ", 0.43f), Charge = Env("BU_CHARGE", 0.55f) };
        var size = new Vector3(Env("BU_W", 1.6f), Env("BU_H", 0.45f), Env("BU_L", 1.08f));
        float recoil = Env("BU_RECOIL", Math.Max(0.25f, r.Cal * 2.8f));
        float tray = Env("BU_TRAY", recoil + ModuleOverhaul.Models.BustleRules.Margin + ModuleOverhaul.Models.BustleRules.TrayThickness);   // the shortest gap: recoil, margin, the stowed tray's thickness
        float e = Env("BU_ANGLE", 4f) * MathF.PI / 180f;          // loading angle (bore up toward the front)
        float e0 = e + Env("BU_FROM", 7f) * MathF.PI / 180f;      // where the gun starts
        int steps = (int)Env("BU_STEPS", 5f);

        var m = BM.BuildRig(r, size, tray, out var info);
        Console.WriteLine($"Bustle {size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m: {info.Count} rounds, loop radius {info.R:0.000} m, straight {2f * info.Cx:0.000} m, pitch {info.Spacing:0.000} m, ram line {info.RamY:0.000} m");
        if (info.Count < 3) { Console.WriteLine("Too small for a loop."); return; }
        int target = ((-steps) % info.Count + info.Count) % info.Count;   // holder `steps` places behind the station: the belt runs forward
        var marks = new List<(string Part, int Tri)>(info.Marks);
        void Mark(string p) => marks.Add((p, m.T.Count / 3));
        for (int k = 0; k < info.Count; k++)
        {
            var place = BM.Place(info, info.Seat(k));
            var round = new ModuleOverhaul.Models.StereoModel.Mesh();
            var bas = new Vector3(0f, 0f, info.ZBase); var mouth = bas - Vector3.UnitZ * r.Charge; var nose = new Vector3(0f, 0f, info.ZNose);
            AutoloaderAnim.Charge(round, r, mouth, bas);
            AutoloaderAnim.Projectile(round, r, nose, mouth);
            Mark(k == target ? "round" : "r" + k);
            PK.AppendTurned(m, round, place, Vector3.Zero);
        }
        // Clearance outlines (preview only, BU_BOXES=1): the player's box and the boxes behind it.
        Mark("clear");
        if (Env("BU_BOXES", 0f) > 0f)
        {
            void Edges(Vector3 lo, Vector3 hi)
            {
                const float k = 0.004f;
                for (int ax = 0; ax < 3; ax++)
                    for (int c = 0; c < 4; c++)
                    {
                        var a = new Vector3((c & 1) == 0 ? lo.X : hi.X, (c & 2) == 0 ? lo.Y : hi.Y, (c & 1) == 0 ? lo.Z : hi.Z);
                        var p0 = ax == 0 ? new Vector3(lo.X, (c & 1) == 0 ? lo.Y : hi.Y, (c & 2) == 0 ? lo.Z : hi.Z) : ax == 1 ? new Vector3((c & 1) == 0 ? lo.X : hi.X, lo.Y, (c & 2) == 0 ? lo.Z : hi.Z) : new Vector3((c & 1) == 0 ? lo.X : hi.X, (c & 2) == 0 ? lo.Y : hi.Y, lo.Z);
                        var p1 = p0; if (ax == 0) p1.X = hi.X; else if (ax == 1) p1.Y = hi.Y; else p1.Z = hi.Z;
                        PK.Box(m, AL.Band, Math.Min(p0.X, p1.X) - k, Math.Min(p0.Y, p1.Y) - k, Math.Min(p0.Z, p1.Z) - k, Math.Max(p0.X, p1.X) + k, Math.Max(p0.Y, p1.Y) + k, Math.Max(p0.Z, p1.Z) + k);
                    }
            }
            Edges(new Vector3(-size.X * 0.5f, 0f, 0f), new Vector3(size.X * 0.5f, size.Y, size.Z));
            foreach (var (lo, hi) in info.Protrusions) Edges(lo, hi);
        }
        // Stand-in gun: breech block and tube about a trunnion a metre ahead of the breech mouth at the loading angle.
        var d = new Vector3(0f, MathF.Sin(e), -MathF.Cos(e));
        var mouthAt = info.Hinge + d * tray;
        var trunnion = mouthAt + d * 1.0f;
        Mark("gun");
        {
            var g = new ModuleOverhaul.Models.StereoModel.Mesh();
            PK.Box(g, AL.Cable, -0.16f, -0.16f, -0.85f, 0.16f, 0.16f, 0f);
            PK.Box(g, AL.Metal, -0.07f, -0.07f, -0.002f, 0.07f, 0.07f, 0.0f);
            g.Current = AL.Paint;
            ModuleOverhaul.Models.BatteryModel.Tube(g, new Vector3(0f, 0f, -0.85f), new Vector3(0f, 0f, -1.6f), 0.09f, 18);
            PK.AppendTurned(m, g, Matrix4x4.CreateRotationX(e), mouthAt);
        }

        int tris = m.T.Count / 3;
        var part = new string[tris];
        marks.Sort((a, b) => a.Tri.CompareTo(b.Tri));
        for (int i = 0, k = -1; i < tris; i++) { while (k + 1 < marks.Count && marks[k + 1].Tri <= i) k++; part[i] = k < 0 ? "static" : marks[k].Part; }
        var mats = new List<LitMaterial>();
        foreach (var f in Bake.Autoloader)
            mats.Add(new LitMaterial
            {
                Name = f.Name,
                Colour = new[] { new Vector4(Bake.Linear(f.Colour.X), Bake.Linear(f.Colour.Y), Bake.Linear(f.Colour.Z), 1f) },
                Surface = new[] { new Vector4(0f, 0f, f.Metal, f.Smooth) },
                Occlusion = new[] { 1f },
            });

        // Belt move: the short way round; time by the holders passed.
        float shift = info.Seat(0) - info.Seat(target);
        float per = info.Perimeter;
        shift %= per; if (shift > per * 0.5f) shift -= per; if (shift < -per * 0.5f) shift += per;
        float moved = MathF.Abs(shift) / info.Spacing;
        float indexEnd = Start + StepTime * moved;
        float gunEnd = Start + GunTime * MathF.Abs(e0 - e) / (7f * MathF.PI / 180f);
        float aChain = info.Hinge.Z, strokeH = info.ZBase - aChain, stroke = strokeH + tray;
        float ramTime = RamBase + stroke / RamSpeed, retractTime = RetractBase + stroke / RetractSpeed;
        float ext = info.ExtendTime, downEnd = Math.Max(gunEnd, Start + FoldTime), outEnd = downEnd + ext;
        float ramAt = Math.Max(Math.Max(indexEnd, gunEnd), outEnd) + Settle, loaded = ramAt + ramTime, back = loaded + retractTime;
        float inEnd = back + ext, ready = inEnd + FoldTime, fire = ready + 0.25f, duration = fire + 1.4f;
        Console.WriteLine($"Index {Math.Abs(moved):0.#} holders ({(shift >= 0 ? "forward" : "back")}) {indexEnd - Start:0.00} s; gun to {e * 180f / MathF.PI:0.#} deg; ram stroke {stroke:0.000} m in {ramTime:0.00} s, rammed at {loaded:0.00} s; retract {retractTime:0.00} s; tray {tray:0.00} m in {info.Stages} stages, run out {ext:0.00} s; tray stowed, ready to fire at {ready:0.00} s; recoil {recoil:0.000} m, clearance to the stowed tray {tray - ModuleOverhaul.Models.BustleRules.TrayThickness - recoil:0.000} m");

        var base0 = new Vector3(0f, info.RamY, info.ZBase);
        var frames = new List<Image>();
        int n = (int)(duration * Fps);
        for (int f = 0; f < n; f++)
        {
            float t = f / Fps;
            var mx = new Dictionary<string, Matrix4x4>();
            var hidden = new HashSet<string>();
            float ds = shift * Ease(Seg(t, Start, indexEnd));
            for (int k = 0; k < info.Count; k++)
            {
                var sk = info.Seat(k);
                Matrix4x4.Invert(BM.Place(info, sk), out var inv);
                mx["h" + k] = mx["r" + k] = inv * BM.Place(info, sk + ds);
            }
            int links = info.Count * 2;
            for (int j = 0; j < links; j++)
            {
                float sj = info.Station + j * per / links;
                Matrix4x4.Invert(BM.Place(info, sj), out var inv);
                mx["k" + j] = inv * BM.Place(info, sj + ds);
            }
            mx["sprL"] = About(new Vector3(-info.Cx, info.Yc, 0f), Matrix4x4.CreateRotationZ(ds / info.R));
            mx["sprR"] = About(new Vector3(info.Cx, info.Yc, 0f), Matrix4x4.CreateRotationZ(ds / info.R));
            // Gun: from its firing angle to the loading angle, about the trunnion.
            float ge = e0 + (e - e0) * Ease(Seg(t, Start, gunEnd));
            float rc = recoil * (Seg(t, fire, fire + 0.08f) - Ease(Seg(t, fire + 0.25f, fire + 1.0f)));
            mx["gun"] = About(trunnion, Matrix4x4.CreateRotationX(ge - e)) * T(-d * Math.Max(rc, 0f));
            // Tray tilts with the gun (level at rest), back to level once the rammer is home.
            float up = MathF.PI * 0.5f, down = Ease(Seg(t, Start, downEnd)), stow = Ease(Seg(t, inEnd, ready));
            float run = ext > 0f ? Ease(Seg(t, downEnd, outEnd)) - Ease(Seg(t, back, inEnd)) : 1f;
            float te = up + (e - up) * down + (up - e) * stow;
            var td = new Vector3(0f, MathF.Sin(te), -MathF.Cos(te));
            mx["tray"] = About(info.TrayPivot, Matrix4x4.CreateRotationX(te));
            for (int k = 1; k < info.Stages; k++)
                mx["tray" + k] = T(-info.TrayPivot) * T(new Vector3(0f, 0f, info.StageShift(k) * (1f - run))) * Matrix4x4.CreateRotationX(te) * T(info.TrayPivot);
            // Ram: the base runs level to the hinge, then along the tray; the nose leads along the tray.
            float u = stroke * (t < loaded ? Ease(Seg(t, ramAt, loaded)) : 1f - Ease(Seg(t, loaded, back)));
            BM.RamPath(info, u, te, out var bas, out var dir);
            var nose = bas + dir * info.Len;
            float phi = MathF.Atan2(dir.Y, -dir.Z);
            if (t >= loaded) hidden.Add("round");
            else if (t >= ramAt) mx["round"] = mx["r" + target] * T(-base0) * Matrix4x4.CreateRotationX(phi) * T(bas);
            else mx["round"] = mx["r" + target];
            float headPhi = u > strokeH ? te : 0f;
            mx["head"] = T(-base0) * Matrix4x4.CreateRotationX(headPhi) * T(bas);
            float hz0 = Math.Max(bas.Z, aChain), hz1 = info.L;
            mx["chainH"] = Matrix4x4.CreateScale(1f, 1f, Math.Max(hz1 - hz0, 0.001f) / BM.ChainUnit) * T(new Vector3(0f, 0f, hz0));
            float tl = Math.Max(u - strokeH, 0.001f);
            mx["chainT"] = Matrix4x4.CreateScale(1f, 1f, tl / BM.ChainUnit) * T(new Vector3(0f, -info.RamY, -tl)) * Matrix4x4.CreateRotationX(te) * T(info.Hinge);
            if (u <= strokeH) hidden.Add("chainT");

            var lm = new LitMesh();
            for (int i = 0; i < tris; i++)
            {
                if (hidden.Contains(part[i])) continue;
                var M = mx.TryGetValue(part[i], out var mm) ? mm : Matrix4x4.Identity;
                for (int c = 0; c < 3; c++)
                {
                    int vi = m.T[i * 3 + c];
                    lm.P.Add(Vector3.Transform(m.P[vi], M));
                    var nn = Vector3.TransformNormal(m.N[vi], M);
                    lm.N.Add(nn.LengthSquared() > 1e-12f ? Vector3.Normalize(nn) : Vector3.UnitY);
                    lm.UV.Add(Vector2.Zero);
                }
                lm.Material.Add(m.Sub[i]);
            }
            var view = new LitView(new Vector3(Env("BU_CAMX", -0.75f), Env("BU_CAMY", 0.95f), Env("BU_CAMZ", -0.85f)), 1f, new Vector3(0f, size.Y * 0.4f, size.Z * 0.35f - 0.25f));
            frames.Add(LitRenderer.Render(lm, mats, view, W, H, V.Hex("3a3d42"), V.Hex("232528"), Math.Max(size.X, size.Z + tray + 0.9f) * 0.55f));
            if (f % 10 == 0) Console.WriteLine($"frame {f + 1}/{n}");
        }
        frames[0].Save(Path.Combine(o, "bustle_loaded.png"));
        frames[(int)(Math.Min(ramAt + ramTime * 0.6f, duration - 0.1f) * Fps)].Save(Path.Combine(o, "bustle_ramming.png"));
        string path = Path.Combine(o, "bustle_cycle.gif");
        File.WriteAllBytes(path, AutoloaderAnim.Gif(frames, (int)MathF.Round(100f / Fps)));
        Console.WriteLine("written to " + path);
    }
}
