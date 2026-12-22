using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using B = ModuleOverhaul.Models.BatteryModel;
using Bake = ModuleOverhaul.Models.Bake;
using SMesh = ModuleOverhaul.Models.StereoModel.Mesh;
using PK = ModuleOverhaul.Models.PanelKit;

namespace Prerender;

/// <summary>
/// Movement preview of the carousel autoloaders: one load cycle as an animated GIF, flat colours (no baked maps). The
/// model is built once with its parts marked (AutoloaderModel.BuildRig); each frame moves the parts' triangles.
/// Rounds and the breech are stand-ins for the preview only (in game the rounds are Ammo Overhaul's meshes).
/// </summary>
static class AutoloaderAnim
{
    const float Fps = 12.5f;
    const int W = 720, H = 450;

    public static void Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (var v in new[] { AL.Variant.T72, AL.Variant.T64 })
            if (Environment.GetEnvironmentVariable("AL_ONLY") is not { Length: > 0 } only || only.Equals(v.ToString(), StringComparison.OrdinalIgnoreCase)) One(outDir, v);
    }

    static float Ease(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
    static float Seg(float t, float a, float b) => Math.Clamp((t - a) / (b - a), 0f, 1f);
    static Matrix4x4 T(Vector3 p) => Matrix4x4.CreateTranslation(p);
    static Matrix4x4 T(float x, float y, float z) => Matrix4x4.CreateTranslation(x, y, z);
    static Matrix4x4 About(Vector3 p, Matrix4x4 rot) => T(-p) * rot * T(p);

    static void One(string o, AL.Variant v)
    {
        var r = AL.Sample125Necked;
        if (float.TryParse(Environment.GetEnvironmentVariable("AL_CHARGE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var chOverride)) r.Charge = chOverride;
        const float lift = 1.0f;
        static float Env(string k, float d) => float.TryParse(Environment.GetEnvironmentVariable(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : d;
        float radius = Env("AL_RADIUS", 1f);
        r.Cal = Env("AL_CAL", r.Cal); r.Proj = Env("AL_PROJ", r.Proj);
        var seats = AL.Seats(v, r, radius);
        Console.WriteLine($"{v}: {seats.Count} rounds (proj {r.Proj:0.00} m, charge {r.Charge:0.00} m, carousel height {AL.Height(v, r):0.000} m)");
        if (seats.Count <= 3) return;
        int target = 3;
        var m = AL.BuildRig(v, r, radius, lift, target, out var info);
        var marks = new List<(string Part, int Tri)>(info.Marks);
        void Mark(string p) => marks.Add((p, m.T.Count / 3));
        foreach (var st in seats)
        {
            Mark(st.Index == target ? "proj" : "carousel");
            Projectile(m, r, st.Nose, st.Base);
            Mark(st.Index == target ? "charge" : "carousel");
            Charge(m, r, st.ChargeTip, st.ChargeBase);
        }
        // Stand-in breech at the end of the ramming line.
        Mark("static");
        PK.Box(m, AL.Cable, -0.14f, info.RamY - 0.14f, info.BreechZ - 0.9f, 0.14f, info.RamY + 0.14f, info.BreechZ);
        // Turret ring marker (preview only): below it everything must stay inside the part's cylinder.
        Mark("ring");
        m.Current = AL.Band;
        B.YCylinder(m, System.Numerics.Vector2.Zero, radius, radius, info.RingY - 0.006f, info.RingY + 0.006f, 96);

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

        float s = AL.Slot(r), floor = 0.02f;
        float ak = MathF.Atan2(seats[target].Nose.X, seats[target].Nose.Z);
        float phiEnd = -ak; while (phiEnd <= -MathF.PI) phiEnd += 2f * MathF.PI; while (phiEnd > MathF.PI) phiEnd -= 2f * MathF.PI;
        float r1 = AL.Inner(radius) - 0.03f;
        bool t64 = v != AL.Variant.T72;
        float duration = t64 ? 5.8f : 6.6f;
        float worst = 0f; string worstPart = "";
        string roofWhat = ""; float swingT0 = 0f, swingD = -1f; var asc = new List<(float, float, float, float)>(); float u = 0f, up = 0f, downAt = -1f, ramAt = -1f, loadedAt = -1f, swingStart = -1f, maxPen = 0f, maxPenAt = 0f, roof = 0f;
        var swingVerts = new List<(int, bool)>();
        for (int i = 0; i < tris; i++) if (part[i] is "holder" or "charge" or "tray" or "proj") for (int c = 0; c < 3; c++) swingVerts.Add((m.T[i * 3 + c], part[i] is "holder" or "charge"));

        var frames = new List<Image>();
        int n = (int)(duration * Fps);
        for (int f = 0; f < n; f++)
        {
            float t = f / Fps;
            var mx = new Dictionary<string, Matrix4x4>();
            var hidden = new HashSet<string>();
            var ry = Matrix4x4.CreateRotationY(phiEnd * Ease(Seg(t, 0.2f, 1.2f)));
            mx["carousel"] = ry;
            float ext;
            if (!t64)
            {
                float d1 = info.RamY - (floor + s * 0.5f), d2 = d1 - s;
                float dy = d1 * Ease(Seg(t, 1.4f, 2.4f)) - s * Ease(Seg(t, 3.5f, 3.8f)) - d2 * Ease(Seg(t, 4.9f, 5.9f));
                float shP = Ease(Seg(t, 2.5f, 3.0f)) * (r1 - info.BreechZ + 0.02f);
                float shC = Ease(Seg(t, 3.9f, 4.4f)) * (r1 - info.BreechZ + 0.02f);
                var lifted = ry * T(0, dy, 0);
                mx["tray"] = lifted;
                mx["proj"] = lifted * T(0, 0, -shP);
                mx["charge"] = lifted * T(0, 0, -shC);
                mx["carriage"] = T(0, dy, 0);
                if (t >= 3.0f) hidden.Add("proj");
                if (t >= 4.4f) hidden.Add("charge");
                float back = Ease(Seg(t, 3.0f, 3.4f)) + Ease(Seg(t, 4.4f, 4.8f));
                ext = (info.HousingZ - r1) + Math.Max(shP * (1f - Math.Min(back, 1f)), shC * (1f - Math.Max(back - 1f, 0f)));
            }
            else
            {
                // Fold the projectile tray up beside the charge, lift, and swing both halves about the hinge as soon as the
                // turret ring permits (anything outside the cylinder must be above the ring); the roof needed follows from that.
                // One ram stroke; then fold, lower, and lay the projectile tray back down.
                var P = info.Pivot; var H = info.Hinge; float q = info.HingeOffset;
                var B0 = new Vector3(0f, floor + s * 0.5f, r1); var Bf = new Vector3(0f, H.Y + 0.006f, H.Z - q);
                float top = info.RamY - (H.Y - q);
                float tb = ramAt < 0f ? float.MaxValue : ramAt + 0.75f;
                float a = Ease(Seg(t, 1.3f, 1.9f));
                float ly = top * Ease(Seg(t, 1.9f, 2.7f));
                if (t >= tb) { int k = asc.Count - 1 - (int)MathF.Round((t - tb) * Fps); var st0 = k >= 0 ? asc[k] : (0f, 0f, 0f, 0f); (a, ly, up, u) = st0; if (k < 0 && downAt < 0f) downAt = t - 0.45f; }
                else if (ramAt >= 0f) ly = top;
                var L = new Vector3(0f, ly, 0f);
                var Bp = new Vector3(0f, B0.Y + (Bf.Y - B0.Y) * Ease(Seg(a, 0.5f, 1f)), B0.Z + (Bf.Z - B0.Z) * Ease(Seg(a, 0f, 0.6f)));
                var rest = Matrix4x4.CreateRotationY(phiEnd);
                Matrix4x4 MP(float uu, Vector3 LL)
                {
                    // The projectile's base runs in to the hinge and rides up with it; the projectile stays aimed at the breech.
                    var bp = new Vector3(0f, B0.Y + (H.Y - q - B0.Y) * Ease(Seg(a, 0f, 0.6f)) + LL.Y, B0.Z + (H.Z - 0.006f - B0.Z) * Ease(Seg(a, 0f, 0.6f)));
                    float aim = MathF.Atan2(info.RamY - bp.Y, bp.Z - (info.BreechZ + 0.03f));
                    return T(-B0) * Matrix4x4.CreateRotationX(Math.Max(aim, 0f) * Ease(Seg(a, 0.4f, 1f))) * T(bp);
                }
                Matrix4x4 MC(float uu, Vector3 LL) => T(-H) * Matrix4x4.CreateRotationX(MathF.PI * 0.5f * uu) * T(H + LL);
                bool Clear(float uu, float pp, Vector3 LL)
                {
                    var mp = rest * MP(pp, LL); var mc = rest * MC(uu, LL);
                    foreach (var (vi, isCh) in swingVerts)
                    {
                        var qv = Vector3.Transform(m.P[vi], isCh ? mc : mp);
                        if (qv.Y < info.RingY && qv.X * qv.X + qv.Z * qv.Z > radius * radius) return false;
                    }
                    return true;
                }
                if (ramAt < 0f)
                {
                    if (a >= 0.999f && t >= 1.9f)
                    {
                        if (swingD < 0f)
                        {
                            // Plan the charge swing once: the ring limit over the whole lift, then one eased swing that starts as early as
                            // possible and stays under it (ties go to the longer, smoother swing).
                            var lim = new List<(float T, float A)>();
                            for (float tt = 1.9f; tt <= 3.6f; tt += 0.01f)
                            {
                                var LL = new Vector3(0f, top * Ease(Seg(tt, 1.9f, 2.7f)), 0f);
                                float al;
                                if (Clear(1f, 1f, LL)) al = 1f;
                                else { float lo = 0f, hi = 1f; for (int it = 0; it < 12; it++) { float mid = (lo + hi) * 0.5f; if (Clear(mid, 1f, LL)) lo = mid; else hi = mid; } al = lo; }
                                lim.Add((tt, al));
                            }
                            var fits = new List<(float T0, float D)>();
                            for (float d = 0.4f; d <= 1.2f; d += 0.05f)
                                for (float t0 = 1.9f; t0 <= 3.6f - d; t0 += 0.01f)
                                {
                                    bool ok = true;
                                    foreach (var (tt, al) in lim) if (Ease(Seg(tt, t0, t0 + d)) > al + 1e-4f) { ok = false; break; }
                                    if (ok) { fits.Add((t0, d)); break; }
                                }
                            float best = float.MaxValue; foreach (var f2 in fits) best = Math.Min(best, f2.T0 + f2.D);
                            foreach (var f2 in fits) if (f2.T0 + f2.D <= best + 0.06f && f2.D > swingD) { swingT0 = f2.T0; swingD = f2.D; }
                        }
                        up = 1f;
                        u = Ease(Seg(t, swingT0, swingT0 + swingD));
                        if (u > 0.002f && swingStart < 0f) swingStart = t;
                    }
                    if (t >= 1.3f) asc.Add((a, ly, up, u));
                    if (u >= 0.999f && ly >= top - 1e-3f) ramAt = t;
                }
                var projBody = ry * MP(up, L);
                var chBody = ry * MC(u, L);
                float sh = ramAt < 0f ? 0f : Ease(Seg(t, ramAt, ramAt + 0.35f)) * (H.Z + 0.006f + r.Charge - info.BreechZ + 0.02f);
                var C = H + L;
                float b = MathF.Atan2(C.Z - P.Z, C.Y - P.Y) - MathF.Atan2(H.Z - P.Z, H.Y - P.Y);
                var arm = About(P, Matrix4x4.CreateRotationX(b));
                var dirC = Vector3.Normalize(C - P);
                mx["arm"] = arm;
                mx["slide"] = arm * T(dirC * (Vector3.Distance(C, P) - Vector3.Distance(H, P)));
                mx["mid"] = arm * T(dirC * ((Vector3.Distance(C, P) - Vector3.Distance(H, P)) * 0.5f));
                mx["tray"] = projBody;
                mx["holder"] = chBody;
                mx["proj"] = projBody * T(0, 0, -sh);
                mx["charge"] = chBody * T(0, 0, -sh);
                bool rammed = ramAt >= 0f && t >= ramAt + 0.35f;
                if (rammed) { hidden.Add("proj"); hidden.Add("charge"); if (loadedAt < 0f) loadedAt = t; }
                else
                {
                    // Deepest point of the projectile inside the charge's cylinder.
                    var st = seats[target];
                    var p0 = Vector3.Transform(st.Base, mx["proj"]); var p1 = Vector3.Transform(st.Nose, mx["proj"]);
                    var c0 = Vector3.Transform(st.ChargeTip, mx["charge"]); var c1 = Vector3.Transform(st.ChargeBase, mx["charge"]);
                    var pa = Vector3.Normalize(p1 - p0); var ca = Vector3.Normalize(c1 - c0); float clen = Vector3.Distance(c0, c1);
                    var side = Vector3.Normalize(Vector3.Cross(pa, Math.Abs(pa.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY)); var side2 = Vector3.Cross(pa, side);
                    float rp = r.Cal * 0.5f, rc = AL.ChargeDia(r) * 0.5f;
                    for (int i = 0; i <= 20; i++) for (int j = 0; j < 8; j++)
                    {
                        float an = j * MathF.PI / 4f;
                        var pt = Vector3.Lerp(p0, p1, i / 20f) + (side * MathF.Cos(an) + side2 * MathF.Sin(an)) * rp * 0.9f;
                        float along = Vector3.Dot(pt - c0, ca); if (along < 0f || along > clen) continue;
                        float depth = Math.Min(rc - (pt - c0 - ca * along).Length(), Math.Min(along, clen - along));
                        if (depth > maxPen) { maxPen = depth; maxPenAt = t; }
                    }
                }
                ext = (info.HousingZ - (H.Z + 0.006f + r.Charge)) + (rammed ? sh * (1f - Ease(Seg(t, ramAt + 0.35f, ramAt + 0.75f))) : sh);
            }
            mx["chain"] = T(0, 0, -info.HousingZ) * Matrix4x4.CreateScale(1f, 1f, Math.Max(ext, 0.02f)) * T(0, 0, info.HousingZ);

            var lm = new LitMesh();
            for (int i = 0; i < tris; i++)
            {
                if (hidden.Contains(part[i])) continue;
                var M = mx.TryGetValue(part[i], out var mm) ? mm : Matrix4x4.Identity;
                for (int c = 0; c < 3; c++)
                {
                    int vi = m.T[i * 3 + c];
                    lm.P.Add(Vector3.Transform(m.P[vi], M));
                    if (part[i] is "proj" or "charge" or "tray" or "holder" && lm.P[^1].Y > roof) { roof = lm.P[^1].Y; roofWhat = part[i] + " at " + t.ToString("0.00") + " s"; }
                    { var q = lm.P[^1]; if (part[i] != "ring" && q.Y < info.RingY) { float d = MathF.Sqrt(q.X * q.X + q.Z * q.Z) - radius; if (d > worst) { worst = d; worstPart = part[i] + " at " + t.ToString("0.0") + " s, " + q.ToString(); } } }
                    var nn = Vector3.TransformNormal(m.N[vi], M);
                    lm.N.Add(nn.LengthSquared() > 1e-12f ? Vector3.Normalize(nn) : Vector3.UnitY);
                    lm.UV.Add(Vector2.Zero);
                }
                lm.Material.Add(m.Sub[i]);
            }
            var view = new LitView(new Vector3(-1f, Env("AL_CAMY", 0.35f), 0.25f), 1f, radius == 1f ? new Vector3(0f, 0.6f, 0.4f) : new Vector3(0f, info.RamY * 0.55f, 0.45f * radius));
            frames.Add(LitRenderer.Render(lm, mats, view, W, H, V.Hex("3a3d42"), V.Hex("232528"), 1.15f * radius));
            if (Environment.GetEnvironmentVariable("AL_FRAMES") == "1" && f % 6 == 0) frames[^1].Save(Path.Combine(o, $"al_{v.ToString().ToLowerInvariant()}_{f:000}.png"));
            if (f % 10 == 0) Console.WriteLine($"{v}: frame {f + 1}/{n}");
        }
        if (t64) { var chk = ModuleOverhaul.Models.AutoloaderRules.Check(v, r, radius, info.RingY, radius, new Vector3(0f, info.RamY, info.BreechZ)); Console.WriteLine($"{v}: rules roof {chk.Roof:0.000} m, swing {chk.SwingStart:0.00}+{chk.SwingTime:0.00}, ram line {chk.RamYMin:0.000}..{chk.RamYMax:0.000}, breech {chk.BreechZMin:0.000}..{chk.BreechZMax:0.000}, rear {chk.Rear:0.000}, issues: {string.Join(",", chk.Issues)}"); }
        if (t64) Console.WriteLine($"{v}: back in the carousel at {downAt + 0.45f:0.00} s; swing {swingT0:0.00}-{swingT0 + swingD:0.00} s, loaded at {loadedAt:0.00} s; roof needed {roof:0.000} m ({roofWhat}) (ramming line {info.RamY:0.000}, ring {info.RingY:0.000}); projectile inside charge {maxPen * 1000f:0} mm" + (maxPen > 0f ? $" at {maxPenAt:0.0} s" : ""));
        Console.WriteLine($"{v}: furthest outside the cylinder below the ring: {worst * 1000f:0} mm" + (worst > 0f ? " (" + worstPart + ")" : ""));
        frames[0].Save(Path.Combine(o, $"autoloader_{v.ToString().ToLowerInvariant()}_loaded.png"));
        string path = Path.Combine(o, $"autoloader_{v.ToString().ToLowerInvariant()}_cycle.gif");
        File.WriteAllBytes(path, Gif(frames, (int)MathF.Round(100f / Fps)));
        Console.WriteLine("written to " + path);
    }

    // ---- stand-in rounds (preview only)

    internal static void Projectile(SMesh m, AL.Round r, Vector3 nose, Vector3 bas)
    {
        var ax = Vector3.Normalize(nose - bas);
        float rr = r.Cal * 0.5f, ogive = Math.Min(AL.Nose(r), Vector3.Distance(nose, bas) * 0.4f);
        m.Current = AL.Copper; B.Tube(m, bas, bas + ax * 0.03f, rr, 14);
        m.Current = AL.ShellGreen; B.Tube(m, bas + ax * 0.03f, nose - ax * ogive, rr * 0.97f, 14);
        B.Tube(m, nose - ax * ogive, nose, rr * 0.97f, 14, rr * 0.12f);
        m.Current = AL.Band; B.Tube(m, nose - ax * (ogive + 0.05f), nose - ax * (ogive + 0.025f), rr * 0.98f, 14);
    }

    internal static void Charge(SMesh m, AL.Round r, Vector3 tip, Vector3 bas)
    {
        var ax = Vector3.Normalize(tip - bas);
        float rr = AL.ChargeDia(r) * 0.5f, neck = AL.NeckEnd(r);
        m.Current = AL.Metal; B.Tube(m, bas, bas + ax * 0.05f, rr, 16);
        m.Current = AL.Case;
        if (neck <= 0f) { B.Tube(m, bas + ax * 0.05f, tip, rr * 0.95f, 16); return; }
        float nk = Math.Min(r.NeckCal * r.Cal, r.Charge * 0.25f);
        B.Tube(m, bas + ax * 0.05f, tip - ax * neck, rr * 0.95f, 16);
        B.Tube(m, tip - ax * neck, tip - ax * nk, rr * 0.95f, 16, r.Cal * 0.5f);
        B.Tube(m, tip - ax * nk, tip, r.Cal * 0.5f, 16);
    }

    // ---- GIF: fixed palette (6x6x6 cube + 40 greys), LZW, looping

    internal static byte[] Gif(List<Image> frames, int delayCs)
    {
        int w = frames[0].W, h = frames[0].H;
        var pal = new byte[768];
        int n = 0;
        for (int r = 0; r < 6; r++) for (int g = 0; g < 6; g++) for (int b = 0; b < 6; b++) { pal[n * 3] = (byte)(r * 51); pal[n * 3 + 1] = (byte)(g * 51); pal[n * 3 + 2] = (byte)(b * 51); n++; }
        for (int i = 0; i < 40; i++) { byte v = (byte)(3 + i * 252 / 39); pal[n * 3] = pal[n * 3 + 1] = pal[n * 3 + 2] = v; n++; }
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
        o.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"));
        U16(w); U16(h); o.WriteByte(0xF7); o.WriteByte(0); o.WriteByte(0);
        o.Write(pal);
        o.Write(new byte[] { 0x21, 0xFF, 11 }); o.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0")); o.Write(new byte[] { 3, 1, 0, 0, 0 });
        var idx = new byte[w * h];
        int B8(double x) => Math.Clamp((int)Math.Round(x * 255), 0, 255) >> 3;
        foreach (var f in frames)
        {
            for (int i = 0; i < w * h; i++) { var c = f.Px[i]; idx[i] = lut[(B8(c.X) << 10) | (B8(c.Y) << 5) | B8(c.Z)]; }
            o.Write(new byte[] { 0x21, 0xF9, 4, 0 }); U16(delayCs); o.WriteByte(0); o.WriteByte(0);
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
