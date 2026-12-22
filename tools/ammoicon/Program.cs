using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;

// AP ammo icon, 100x100, transparent: olive AP shell nose-up with a grey impact burst at the tip.
static partial class Program
{
    const int Size = 100, SS = 6, W = Size * SS;

    // Geometry in icon pixels.
    const float Cx = 50f, R = 11f, BaseY = 91f, OgiveY = 60f, TipY = 27f, BandTop = 80f, BandBot = 84.5f;
    static Vector2 Burst = new(50f, 31f);
    static readonly Vector3 Gold = new Vector3(0x98, 0x6d, 0x0e) / 255f; // #986d0e: driving band and APHE band

    static readonly Vector4[] acc = new Vector4[W * W];

    // APHE variant: orange-yellow burst (explosive filler), a yellow band mid-body and a fuze line near the tip.
    static bool Aphe;
    const float FillerTop = 64f, FillerBot = 67.5f, FuzeY = 35.5f;

    // HE variant: olive-gold shell, burst centred on the body (the whole shell is explosive),
    // grey nose fuze and a red band across the middle.
    static bool He;
    const float HeFuzeY = 39f, RedTop = 64f, RedBot = 67.5f; // red band where APHE's yellow band sits

    // HEAT variant: #244c4b body, gold driving band, grey fuze, white middle band; an orange-red
    // arrow behind the shell points up into a red-orange blast cut in half by the icon's top edge.
    static bool Heat;
    static readonly Vector3 HeatBody = new Vector3(0x24, 0x4c, 0x4b) / 255f;

    // Capped variants (APC, APC-HE): same height and width as AP, but a segmented, faceted (angular)
    // body with an extremely blunt, flat nose: a short chamfer to a flat face, a light steel cap
    // segment, and grooves splitting the body into segments.
    static bool Cap;
    // Nose profile from the body (y = OgiveY) up to a wide flat face at the tip: straight segments
    // (y, half-width), each one a crease. The cap is the top two segments, seamed at CapSeamY.
    static readonly Vector2[] CapProfile = { new(60f, 11f), new(47f, 9.7f), new(37f, 8.0f), new(30.5f, 6.6f), new(27f, 0f) }; // top segment: a short, wide cone to a point
    const float CapSeamY = 37f;
    const float ArrowTipY = 21f, HeadBaseY = 41f, HeadHalf = 21f, ShaftHalf = 14.5f, ShaftBotY = 86f;

    // APCR: same height as AP. From the bottom: a #49747a alloy base (full width, AP's driving band),
    // a short taper in to a narrow dark green section (the tungsten-carbide core), then a large
    // triangular #49747a alloy cap as wide as the base, with a line along its bottom lip.
    // Grey burst with no fragments (less damage behind the armour).
    static bool Apcr;
    static bool BigStar; // spec icons: an HE-sized blast
    const float ApcrBaseTopY = 69f, ApcrNarrowY = 66f, ApcrCoreHalf = 6.2f, ApcrCapY = 51f, ApcrLip = 2.6f;
    static readonly Vector3 ApcrAlloy = new Vector3(0x54, 0x70, 0x74) / 255f; // #547074: #49747a with about a third of its saturation taken out

    static void Main(string[] args)
    {
        if (TrySheet(args)) return;
        string outDir = args.Length > 0 ? args[0] : ".";
        S = args.Length > 1 ? SpecFor(args[1]) : null;
        if (S != null) { DrawSpec(outDir, S); return; }
        Cap = args.Length > 1 && (args[1] == "apc" || args[1] == "apche");
        Aphe = args.Length > 1 && (args[1] == "aphe" || args[1] == "apche");
        He = args.Length > 1 && args[1] == "he";
        Heat = args.Length > 1 && args[1] == "heat";
        Apcr = args.Length > 1 && args[1] == "apcr";
        if (He) Burst = new Vector2(50f, 55f);
        if (Heat) Burst = new Vector2(50f, -1f);
        string name = Apcr ? "apcrIcon" : Heat ? "heatIcon" : He ? "heIcon" : Cap ? (Aphe ? "apcheIcon" : "apcIcon") : Aphe ? "apheIcon" : "apIcon";
        if (Heat)
        {
            var edge = new Vector4(1.00f, 0.90f, 0.42f, 1f);
            // Arrow (outline, then fill), behind everything else.
            var arrow = new List<Vector2>
            {
                new(Cx, ArrowTipY), new(Cx + HeadHalf, HeadBaseY), new(Cx + ShaftHalf, HeadBaseY),
                new(Cx + ShaftHalf, ShaftBotY), new(Cx - ShaftHalf, ShaftBotY), new(Cx - ShaftHalf, HeadBaseY),
                new(Cx - HeadHalf, HeadBaseY),
            };
            FillPoly(Outline(arrow, 1.6f), _ => edge);
            FillPoly(arrow, _ => new Vector4(0.91f, 0.33f, 0.07f, 1f));
            // Blast: nested stars, yellow edge, orange outside to red at the centre.
            var star = Star();
            FillPoly(Grow(star, Burst, 1.8f), _ => edge);
            FillPoly(star, _ => new Vector4(0.95f, 0.50f, 0.10f, 1f));
            FillPoly(Scale(star, Burst, 0.72f), _ => new Vector4(0.86f, 0.27f, 0.06f, 1f));
            FillPoly(Scale(star, Burst, 0.45f), _ => new Vector4(0.78f, 0.13f, 0.05f, 1f));
            Fill(p => InShell(p, 1.4f), _ => new Vector4(0.07f, 0.07f, 0.06f, 1f));
            Fill(p => InShell(p, 0f), ShellColour);
            Finish(outDir, name);
            return;
        }
        bool hot = Aphe || He;
        var shardCol = hot ? new Vector4(1.00f, 0.74f, 0.22f, 1f) : new Vector4(0.80f, 0.81f, 0.82f, 1f);
        var edgeCol = hot ? new Vector4(1.00f, 0.90f, 0.42f, 1f) : new Vector4(0.90f, 0.91f, 0.92f, 1f);
        var starCol = hot ? new Vector4(0.90f, 0.42f, 0.08f, 1f) : new Vector4(0.30f, 0.32f, 0.33f, 1f);

        // Back to front: shards, burst (outline then fill), shell outline, shell.
        bool noBurst = Environment.GetEnvironmentVariable("ICON_NO_BURST") == "1";
        if (noBurst) name += "_shell";
        else
        {
            if (!He && !Apcr) foreach (var shard in Shards()) FillPoly(shard, _ => shardCol); // HE: no fragments
            var star = Star();
            FillPoly(Grow(star, Burst, 1.8f), _ => edgeCol);
            if (hot)
            {
                // Explosive bursts: nested copies of the star, orange outside to red at the centre,
                // so every colour step keeps the spiky shape.
                var red = new Vector4(0.78f, 0.13f, 0.05f, 1f);
                var mid = new Vector4(0.86f, 0.27f, 0.06f, 1f);
                FillPoly(star, _ => starCol);
                // HE's shell covers the middle of its burst, so its inner zones are larger.
                FillPoly(Scale(star, Burst, He ? 0.80f : 0.68f), _ => mid);
                FillPoly(Scale(star, Burst, He ? 0.60f : 0.40f), _ => red);
            }
            else FillPoly(star, _ => starCol);
        }
        Fill(p => InShell(p, 1.4f), _ => new Vector4(0.07f, 0.07f, 0.06f, 1f));
        Fill(p => InShell(p, 0f), ShellColour);
        Finish(outDir, name);
    }

    /// <summary>Polygon grown outward by d (offset of each vertex along its averaged edge normals).</summary>
    static List<Vector2> Outline(List<Vector2> poly, float d)
    {
        var r = new List<Vector2>();
        int n = poly.Count;
        // Signed area tells the winding, so normals point outward either way.
        float area = 0f;
        for (int i = 0; i < n; i++) { var a = poly[i]; var b = poly[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; }
        float s = area > 0 ? 1f : -1f;
        for (int i = 0; i < n; i++)
        {
            var prev = poly[(i + n - 1) % n]; var cur = poly[i]; var next = poly[(i + 1) % n];
            var e1 = Vector2.Normalize(cur - prev); var e2 = Vector2.Normalize(next - cur);
            var n1 = new Vector2(e1.Y, -e1.X) * s; var n2 = new Vector2(e2.Y, -e2.X) * s;
            var m = Vector2.Normalize(n1 + n2);
            float k = d / MathF.Max(0.3f, Vector2.Dot(m, n1));
            r.Add(cur + m * k);
        }
        return r;
    }

    static void Finish(string outDir, string name)
    {
        // Downsample (box filter over SS x SS), premultiplied, then write straight alpha.
        var img = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                Vector4 sum = Vector4.Zero;
                for (int j = 0; j < SS; j++)
                    for (int i = 0; i < SS; i++)
                    {
                        var c = acc[(y * SS + j) * W + x * SS + i];
                        sum += new Vector4(c.X * c.W, c.Y * c.W, c.Z * c.W, c.W);
                    }
                sum /= SS * SS;
                int o = (y * Size + x) * 4;
                float a = sum.W;
                if (a > 0) { img[o] = B(sum.X / a); img[o + 1] = B(sum.Y / a); img[o + 2] = B(sum.Z / a); }
                img[o + 3] = B(a);
            }
        WritePng(Path.Combine(outDir, name + ".png"), img, Size, Size);

        // Preview: 1x and 4x on the game's dark HUD grey, and 4x on a checkerboard to show transparency.
        int sc = 4, pw = Size * sc * 2 + Size + 40, ph = Size * sc + 20;
        var prev = new byte[pw * ph * 4];
        for (int y = 0; y < ph; y++)
            for (int x = 0; x < pw; x++)
            {
                int o = (y * pw + x) * 4;
                bool checker = x >= Size * sc + 10 && x < Size * sc * 2 + 10 && ((x / 12 + y / 12) & 1) == 0;
                byte bg = checker ? (byte)200 : x >= Size * sc + 10 && x < Size * sc * 2 + 10 ? (byte)235 : (byte)0;
                if (bg == 0) { prev[o] = 38; prev[o + 1] = 43; prev[o + 2] = 49; }
                else { prev[o] = bg; prev[o + 1] = bg; prev[o + 2] = bg; }
                prev[o + 3] = 255;
            }
        Blit(prev, pw, img, 10, 10, sc);
        Blit(prev, pw, img, Size * sc + 10, 10, sc);
        Blit(prev, pw, img, Size * sc * 2 + 25, 10 + (Size * sc - Size) / 2, 1);
        WritePng(Path.Combine(outDir, name + "_preview.png"), prev, pw, ph);
        Console.WriteLine("done");
    }

    static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    static void Blit(byte[] dst, int dw, byte[] src, int ox, int oy, int sc)
    {
        for (int y = 0; y < Size * sc; y++)
            for (int x = 0; x < Size * sc; x++)
            {
                int si = ((y / sc) * Size + x / sc) * 4, di = ((oy + y) * dw + ox + x) * 4;
                float a = src[si + 3] / 255f;
                for (int c = 0; c < 3; c++) dst[di + c] = (byte)(dst[di + c] * (1 - a) + src[si + c] * a);
            }
    }

    // --- shell ---------------------------------------------------------------------------

    /// <summary>Half-width of the shell at height y (tangent ogive nose with a small flat tip), or -1 outside.</summary>
    static float HalfWidth(float y)
    {
        if (y > BaseY || y < TipY) return -1f;
        if (S != null) { float w = S.Hw(y); return w > 0f ? w : -1f; }
        if (y >= BaseY - 1.2f) return R - (y - (BaseY - 1.2f)) * 0.9f; // small base chamfer
        if (Apcr)
        {
            if (y >= ApcrBaseTopY) return R;                                    // alloy base
            if (y >= ApcrNarrowY)                                               // taper in to the core
                return ApcrCoreHalf + (R - ApcrCoreHalf) * (y - ApcrNarrowY) / (ApcrBaseTopY - ApcrNarrowY);
            if (y >= ApcrCapY) return ApcrCoreHalf;                             // core
            return MathF.Max(0.35f, R * (y - TipY) / (ApcrCapY - TipY));        // triangular cap to a point
        }
        if (y >= OgiveY) return R;
        if (Cap)
        {
            for (int i = 0; i + 1 < CapProfile.Length; i++)
            {
                var a = CapProfile[i]; var b = CapProfile[i + 1];
                if (y <= a.X && y >= b.X) return b.Y + (a.Y - b.Y) * (y - b.X) / (a.X - b.X);
            }
            return CapProfile[^1].Y;
        }
        return MathF.Max(Ogive(y), 0.7f);
    }

    /// <summary>Tangent ogive: leaves the body with no corner and curves gradually to a fine point.</summary>
    static float Ogive(float y)
    {
        float L = OgiveY - TipY, x = OgiveY - y; // distance up the nose
        float rho = (R * R + L * L) / (2f * R);
        return MathF.Sqrt(MathF.Max(0f, rho * rho - x * x)) + R - rho;
    }

    static bool InShell(Vector2 p, float grow)
    {
        float y = Math.Clamp(p.Y, TipY, BaseY);
        if (p.Y < TipY - grow || p.Y > BaseY + grow) return false;
        float hw = HalfWidth(y);
        return hw >= 0 && MathF.Abs(p.X - Cx) <= hw + grow;
    }

    static Vector4 ShellColour(Vector2 p)
    {
        float hw = HalfWidth(p.Y);
        float u = Math.Clamp((p.X - Cx) / MathF.Max(0.5f, hw), -1f, 1f);
        // Normal of a cylinder; on the nose it tilts up with the ogive's slope.
        float slope = 0f;
        if (p.Y < OgiveY) slope = (HalfWidth(p.Y + 0.5f) - HalfWidth(p.Y - 0.5f));
        var n = Vector3.Normalize(new Vector3(u, slope * 0.8f, MathF.Sqrt(MathF.Max(0f, 1f - u * u))));
        var light = Vector3.Normalize(new Vector3(-0.55f, 0.35f, 0.75f));
        float diff = MathF.Max(0f, Vector3.Dot(n, light));

        Vector3 albedo;
        float specK = 0.35f;
        bool tip = !Cap && p.Y < TipY + 3.4f; // capped: the cap is painted like the body
        bool band = p.Y >= BandTop && p.Y <= BandBot;
        bool filler = Aphe && p.Y >= FillerTop && p.Y <= FillerBot;
        if (Apcr)
        {
            // Base and the cap's bottom lip in teal; the core and the rest of the cap in the usual dark green.
            bool teal = p.Y >= ApcrNarrowY || (p.Y >= ApcrCapY - ApcrLip && p.Y < ApcrCapY);
            if (band) { albedo = Gold; specK = 0.5f; }
            else if (teal) albedo = ApcrAlloy;
            else albedo = new Vector3(0x43, 0x42, 0x33) / 255f;
        }
        else if (Heat)
        {
            bool fuze = p.Y < HeFuzeY;
            bool white = p.Y >= RedTop && p.Y <= RedBot;
            if (fuze) { albedo = new Vector3(0.40f, 0.41f, 0.43f); specK = 0.5f; }
            else if (band) { albedo = Gold; specK = 0.5f; }
            else if (white) { albedo = new Vector3(0.90f, 0.90f, 0.88f); specK = 0.3f; }
            else albedo = HeatBody;
        }
        else if (He)
        {
            bool fuze = p.Y < HeFuzeY;
            bool red = p.Y >= RedTop && p.Y <= RedBot;
            if (fuze) { albedo = new Vector3(0.40f, 0.41f, 0.43f); specK = 0.5f; } // dull steel, like the AP tip
            else if (band) { albedo = Gold; specK = 0.5f; }
            else if (red) { albedo = new Vector3(0.70f, 0.11f, 0.08f); specK = 0.5f; }
            else albedo = new Vector3(0.42f, 0.37f, 0.15f); // muted olive-gold
        }
        else if (tip) { albedo = new Vector3(0.20f, 0.22f, 0.25f); specK = 0.6f; }
        else if (band) { albedo = Gold; specK = 0.5f; }
        else if (filler) { albedo = Gold; specK = 0.5f; }
        else albedo = new Vector3(0x43, 0x42, 0x33) / 255f; // #434233

        // Flat, hard-edged shading in three tones: the base colour as given, a shadow down the
        // right side and a crisp highlight strip left of centre (no gradients).
        Vector3 c;
        if (u > 0.38f) c = albedo * 0.58f;                           // shadow
        else if (u > -0.58f && u < -0.30f) c = Vector3.Lerp(albedo, Vector3.One, 0.45f + specK * 0.25f); // highlight
        else c = albedo;                                             // base
        _ = diff;
        // Thin dark lines either side of the driving band.
        if (MathF.Abs(p.Y - BandTop) < 0.45f || MathF.Abs(p.Y - BandBot) < 0.45f) c *= 0.45f;
        if (Aphe && (MathF.Abs(p.Y - FillerTop) < 0.45f || MathF.Abs(p.Y - FillerBot) < 0.45f)) c *= 0.45f;
        if (Apcr && p.Y >= ApcrCapY && p.Y < ApcrCapY + 0.9f) c *= 0.3f;          // the cap's bottom edge
        if (Apcr && MathF.Abs(p.Y - (ApcrCapY - ApcrLip)) < 0.45f) c *= 0.45f;    // top of the teal lip
        if (Apcr && MathF.Abs(p.Y - ApcrBaseTopY) < 0.45f) c *= 0.45f;            // base starts to taper in
        if (Apcr && MathF.Abs(p.Y - ApcrNarrowY) < 0.45f) c *= 0.45f;             // taper meets the core
        if ((He || Heat) && (MathF.Abs(p.Y - RedTop) < 0.45f || MathF.Abs(p.Y - RedBot) < 0.45f)) c *= 0.45f;
        if ((He || Heat) && MathF.Abs(p.Y - HeFuzeY) < 0.5f) c *= 0.3f;
        // Fuze: a thin dark seam around the nose where the fuze screws in.
        if (Aphe && !Cap && MathF.Abs(p.Y - FuzeY) < 0.5f) c *= 0.3f;
        if (Cap)
        {
            // Creases where the straight nose segments meet (like the band lines), and the cap seam (like the fuze seam).
            for (int i = 0; i + 1 < CapProfile.Length; i++)
            {
                float y = CapProfile[i].X;
                if (y == 47f) continue; // no line where the second segment starts
                if (y == CapSeamY) { if (MathF.Abs(p.Y - y) < 0.5f) c *= 0.3f; }
                else if (MathF.Abs(p.Y - y) < 0.45f) c *= 0.6f;
            }
        }
        // Seam where the nose meets the body.

        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
        return new Vector4(c, 1f);
    }

    // --- burst ---------------------------------------------------------------------------

    static List<Vector2> Star()
    {
        // Jagged impact star: alternating long and short spikes, slightly irregular.
        var rnd = new Random(7);
        var pts = new List<Vector2>();
        int spikes = He || BigStar ? 15 : 13;
        for (int i = 0; i < spikes * 2; i++)
        {
            float a = (i + (float)rnd.NextDouble() * 0.35f) / (spikes * 2) * MathF.Tau;
            float r = Heat
                ? (i % 2 == 0 ? 25f + (float)rnd.NextDouble() * 6f : 14f + (float)rnd.NextDouble() * 2.5f)
                : He || BigStar
                ? (i % 2 == 0 ? 35f + (float)rnd.NextDouble() * 9f : 20f + (float)rnd.NextDouble() * 4f)
                : (i % 2 == 0 ? 15.5f + (float)rnd.NextDouble() * 6f : 7.5f + (float)rnd.NextDouble() * 2f);
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            // HEAT: keep the blast clear of the arrow tip (a gap below it).
            if (Heat && dir.Y > 0f && MathF.Abs(dir.X * r) < HeadHalf)
                r = MathF.Min(r, (ArrowTipY - 4.5f - Burst.Y) / dir.Y);
            // Keep spikes that point down the shell from poking out below its base.
            if (dir.Y > 0f && MathF.Abs(dir.X * r) < R + 3f)
                r = MathF.Min(r, (BaseY - 3f - Burst.Y) / dir.Y);
            pts.Add(Burst + dir * r);
        }
        return pts;
    }

    static IEnumerable<List<Vector2>> Shards()
    {
        // Tapered fragments flung out from the impact: narrow near the burst, wider further out.
        float[] angles = { -172, -150, -128, -104, -78, -54, -30, -8, 14, 166 };
        float[] inner = { 25, 24, 26, 25, 27, 24, 26, 25, 24, 25 };
        float[] outer = { 38, 41, 36, 31, 33, 37, 41, 38, 33, 34 };
        if (He)
        {
            // All the way round: the whole shell bursts.
            // Long streaks like AP/APHE, reaching towards the icon edges.
            angles = new float[] { -166, -142, -118, -62, -38, -14, 10, 34, 60, 120, 146, 170 };
            inner = new float[] { 31, 30, 32, 32, 30, 31, 30, 31, 28, 28, 31, 30 };
            outer = new float[] { 45, 47, 46, 46, 47, 45, 46, 44, 41, 41, 44, 46 };
        }
        for (int i = 0; i < angles.Length; i++)
        {
            float a = angles[i] * MathF.PI / 180f;
            var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
            var n = new Vector2(-d.Y, d.X);
            var p0 = Burst + d * inner[i];
            var p1 = Burst + d * outer[i];
            yield return new List<Vector2> { p0 - n * 0.4f, p1 - n * 2.4f, p1 + n * 1.2f, p0 + n * 0.4f };
        }
    }

    static List<Vector2> Scale(List<Vector2> poly, Vector2 centre, float k)
    {
        var r = new List<Vector2>();
        foreach (var p in poly) r.Add(centre + (p - centre) * k);
        return r;
    }

    static List<Vector2> Grow(List<Vector2> poly, Vector2 centre, float by)
    {
        var r = new List<Vector2>();
        foreach (var p in poly)
        {
            var d = p - centre;
            float len = d.Length();
            r.Add(centre + d * ((len + by) / MathF.Max(0.001f, len)));
        }
        return r;
    }

    // --- raster ----------------------------------------------------------------------------

    static void Fill(Func<Vector2, bool> inside, Func<Vector2, Vector4> colour)
    {
        for (int y = 0; y < W; y++)
            for (int x = 0; x < W; x++)
            {
                var p = new Vector2((x + 0.5f) / SS, (y + 0.5f) / SS);
                if (!inside(p)) continue;
                acc[y * W + x] = colour(p);
            }
    }

    static void FillPoly(List<Vector2> poly, Func<Vector2, Vector4> colour) => Fill(p => InPoly(poly, p), colour);

    static bool InPoly(List<Vector2> poly, Vector2 p)
    {
        bool c = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) c = !c;
        }
        return c;
    }

    // --- PNG ---------------------------------------------------------------------------------

    static void WritePng(string path, byte[] rgba, int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(ms, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
                for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
            Chunk(ms, "IDAT", raw.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        File.WriteAllBytes(path, ms.ToArray());
    }

    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Array.Copy(data, 0, td, 4, data.Length);
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }

    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return c ^ 0xFFFFFFFF;
    }
}





