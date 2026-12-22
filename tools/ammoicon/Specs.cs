using System;
using System.Collections.Generic;
using System.Numerics;

// Icons drawn from an outline and colour bands, in the same flat three-tone style as the original set.
// Kinetic rounds follow AmmoOverhaul's 3D shell models (ShellModels.cs) for shape and colours, keeping the set's
// olive body; HEAT-FS, the rocket and the missiles follow the user's reference sheets.
static partial class Program
{
    enum BurstKind { None, Grey, Hot, HotSmall, HotBig }

    sealed class Spec
    {
        public string File = "";
        public Func<float, float> Hw = _ => 0f;                     // half-width at height y (icon px), <= 0 outside
        public List<(float Top, float Bot, Vector3 Colour, float Spec)> Bands = new();   // later bands win
        public Vector3 Body;
        public List<(float Y, float Dark)> Seams = new();
        public BurstKind Burst;
        public Vector2 BurstAt = new(50f, 31f);
        public bool Shards;
        // Swept fin pairs, drawn as their own plates: root edge on the body (at half-width Root) from RootTop to RootBot,
        // tip edge at Span from TipTop to TipBot. Centre: also the edge-on fin down the middle.
        public List<(float RootTop, float RootBot, float TipTop, float TipBot, float Root, float Span, Vector3 Colour, bool Centre)> Fins = new();
        // Sabot halves falling away: the first part is the outline shape; drawn right-hand, mirrored for the left.
        public List<(List<Vector2> Local, Vector3 Colour)> SabotParts = new();
        public Vector2 SabotPivot;
        public float SabotAngle;
    }

    static Spec? S;

    static readonly Vector3 Olive = new Vector3(0x43, 0x42, 0x33) / 255f;
    static readonly Vector3 Dark = new Vector3(0.20f, 0.21f, 0.23f);           // windshield, cores, darts
    static readonly Vector3 LightSteel = new Vector3(0.55f, 0.57f, 0.60f);     // AP cap band, fins
    static readonly Vector3 Alloy = new Vector3(0.62f, 0.63f, 0.65f);          // APDS base collar
    static readonly Vector3 FuzeSteel = new Vector3(0.40f, 0.41f, 0.43f);
    static readonly Vector3 Red = new Vector3(0.75f, 0.15f, 0.10f);
    static readonly Vector3 FinYellow = new Vector3(0.86f, 0.64f, 0.12f);
    static readonly Vector3 MissileOlive = new Vector3(0.42f, 0.45f, 0.24f);
    static readonly Vector3 RocketWhite = new Vector3(0.86f, 0.86f, 0.84f);
    static readonly Vector3 CameraBlue = new Vector3(0.22f, 0.58f, 0.85f);
    static readonly Vector3 Black = new Vector3(0.10f, 0.10f, 0.10f);
    static readonly Vector3 Teal = new Vector3(0x3f, 0x6f, 0x72) / 255f;
    static readonly Vector3 TvGold = new Vector3(0.82f, 0.63f, 0.16f);

    /// <summary>Tangent-ogive half-width from a point at y0 to radius r at y1 (y0 &lt; y1).</summary>
    static float OgiveTo(float y, float y0, float y1, float r)
    {
        float L = y1 - y0, x = y1 - y;
        float rho = (r * r + L * L) / (2f * r);
        return MathF.Max(0.5f, MathF.Sqrt(MathF.Max(0f, rho * rho - x * x)) + r - rho);
    }

    static float Lerp(float y, float y0, float y1, float a, float b) => a + (b - a) * (y - y0) / (y1 - y0);

    /// <summary>Base chamfer for full-calibre bodies.</summary>
    static float Chamfer(float y, float hw) => y >= BaseY - 1.2f ? hw - (y - (BaseY - 1.2f)) * 0.9f : hw;

    static Spec? SpecFor(string mode)
    {
        switch (mode)
        {
            // APCBC: model = dark pointed windshield (1 cal of 4.1), light steel cap band to 1.8 cal, body, driving band.
            case "apcbc":
            case "apcbche":
            {
                bool he = mode == "apcbche";
                var s = new Spec
                {
                    File = he ? "apcbcheIcon" : "apcbcIcon", Body = Olive,
                    Hw = y => y < 50f ? OgiveTo(y, TipY, 50f, R) : y < 57f ? 9.4f : Chamfer(y, R),
                    Burst = he ? BurstKind.Hot : BurstKind.Grey, Shards = true,
                };
                s.Bands.Add((50f, 57f, LightSteel, 0.5f));
                s.Bands.Add((BandTop, BandBot, Gold, 0.5f));
                s.Seams.Add((50f, 0.3f)); s.Seams.Add((57f, 0.45f)); s.Seams.Add((BandTop, 0.45f)); s.Seams.Add((BandBot, 0.45f));
                if (he) { s.Bands.Add((FillerTop, FillerBot, Gold, 0.5f)); s.Seams.Add((FillerTop, 0.45f)); s.Seams.Add((FillerBot, 0.45f)); }
                return s;
            }
            // APDS: the penetrator in flight, a short grooved steel slug with a dark grey tip, and the two sabot
            // halves falling away behind it, tilted outwards; grey burst with fragments at the tip.
            case "apds":
            {
                var s = new Spec
                {
                    File = "apdsIcon", Body = LightSteel,
                    Hw = Prof((27, 0.6f), (30, 2.8f), (34, 4.3f), (39, 5.2f), (70, 5.2f), (72, 4.2f)),
                    Burst = BurstKind.Grey, Shards = false,
                };
                for (float y = 48f; y < 62f; y += 3f) { s.Bands.Add((y, y + 1.4f, new Vector3(0.22f, 0.23f, 0.25f), 0.2f)); s.Seams.Add((y, 0.5f)); }
                // One sabot half (the right one), pivot at its bottom inner corner, y up the piece negative: a thick base
                // with the driving band, an inner step where the slug sat, and a thinner petal tapering at the top.
                s.SabotParts.Add((new List<Vector2> { new(0, 0), new(10.5f, 0), new(10.5f, -18), new(8f, -29), new(4f, -29), new(4f, -13), new(0, -13) }, Teal));
                s.SabotParts.Add((new List<Vector2> { new(0, -4f), new(10.5f, -4f), new(10.5f, -7.5f), new(0, -7.5f) }, Gold));
                s.SabotPivot = new(Cx + 2f, 93f);
                s.SabotAngle = 0.34f;
                return s;
            }
            // APFSDS (reference): steel point, a ringed (grooved) section, then a teal shaft with swept teal fins and the
            // edge-on centre fin; grey burst with fragments at the tip.
            case "apfsds":
            {
                var s = new Spec
                {
                    File = "apfsdsIcon", Body = Teal,
                    Hw = Prof((27, 0.5f), (32, 2.4f), (38, 3.4f), (38, 3.9f), (60, 3.9f), (60, 3.3f), (89, 3.3f), (91, 2.4f)),
                    Burst = BurstKind.Grey, Shards = false,
                };
                s.Bands.Add((0f, 38f, LightSteel, 0.6f));
                for (float y = 38f; y < 60f; y += 3f) s.Bands.Add((y + 1.6f, y + 3f, Dark, 0.4f));
                for (float y = 38f; y < 60f; y += 3f) s.Bands.Add((y, y + 1.6f, new Vector3(0.62f, 0.66f, 0.66f), 0.4f));
                s.Seams.Add((38f, 0.4f)); s.Seams.Add((60f, 0.4f));
                s.Fins.Add((71f, 89f, 81f, 91f, 3.3f, 12f, Teal, true));
                return s;
            }
            // HEAT-FS (reference): steel standoff probe, cone, olive body with a red band, a steel tail boom and
            // swept yellow fins standing clear of it; small blast at the probe tip.
            case "heatfs":
            {
                var s = new Spec
                {
                    File = "heatfsIcon", Body = MissileOlive,
                    Hw = Prof((27, 1.0f), (28, 1.7f), (37, 1.7f), (46, 7.6f), (70, 7.6f), (73, 3f), (89, 3f), (91, 2.4f)),
                    Burst = BurstKind.HotSmall, BurstAt = new(50f, 28f),
                };
                s.Bands.Add((0f, 37f, FuzeSteel, 0.5f));
                s.Bands.Add((52f, 56f, Red, 0.5f));
                s.Bands.Add((70f, 99f, FuzeSteel, 0.5f));
                s.Seams.Add((37f, 0.3f)); s.Seams.Add((52f, 0.45f)); s.Seams.Add((56f, 0.45f)); s.Seams.Add((70f, 0.4f));
                s.Fins.Add((76f, 89f, 84f, 91f, 3f, 12f, FinYellow, true));
                return s;
            }
            // HE rocket (reference): long slender white tube, sharp red nose, red band, swept red fins well out from
            // the tube, a bare nozzle; large blast.
            case "rockethe":
            {
                var s = new Spec
                {
                    File = "rocketheIcon", Body = RocketWhite,
                    Hw = Prof((27, 0.5f), (30, 2.3f), (34, 3.6f), (38, 4.3f), (40, 4.4f), (87, 4.4f), (87, 3.2f), (91, 3.2f)),
                    Burst = BurstKind.HotBig, BurstAt = new(50f, 52f),
                };
                s.Bands.Add((0f, 40f, Red, 0.5f));
                s.Bands.Add((62f, 65f, Red, 0.5f));
                s.Bands.Add((87f, 99f, FuzeSteel, 0.5f));
                s.Seams.Add((40f, 0.4f)); s.Seams.Add((62f, 0.45f)); s.Seams.Add((65f, 0.45f)); s.Seams.Add((87f, 0.45f));
                s.Fins.Add((72f, 87f, 81f, 90f, 4.4f, 12.5f, Red, true));
                return s;
            }
            // HEAT missile (reference): the fattest body, blunt rounded nose, boat tail, broad swept yellow fins and a
            // wide nozzle; no blast.
            case "missileheat":
            {
                var s = new Spec
                {
                    File = "missileheatIcon", Body = MissileOlive,
                    Hw = Prof((27, 3.5f), (28, 6f), (30, 8f), (33, 9.3f), (37, 9.8f), (70, 9.8f), (76, 6.5f), (88, 6.5f), (88, 5f), (91, 5f)),
                    Burst = BurstKind.None,
                };
                s.Bands.Add((44f, 48f, Red, 0.5f));
                s.Bands.Add((62f, 64.5f, new Vector3(0.80f, 0.80f, 0.78f), 0.3f));
                s.Bands.Add((88f, 99f, FuzeSteel, 0.5f));
                s.Seams.Add((44f, 0.45f)); s.Seams.Add((48f, 0.45f)); s.Seams.Add((70f, 0.5f)); s.Seams.Add((88f, 0.45f));
                s.Fins.Add((70f, 88f, 81f, 92f, 7.5f, 17f, FinYellow, true));
                return s;
            }
            // Tandem HEAT missile (reference): a long probe tipped by the precursor charge, a necked main cone, a slim
            // body with small swept canards, two red bands, swept yellow tail fins; small blast at the probe tip.
            case "missiletandem":
            {
                var s = new Spec
                {
                    File = "missiletandemIcon", Body = MissileOlive,
                    Hw = Prof((27, 1.0f), (28, 1.4f), (34, 1.4f), (37, 3.4f), (39, 3.4f), (39, 2.2f), (42, 2.2f), (47, 6f), (89, 6f), (89, 3.8f), (91, 3.8f)),
                    Burst = BurstKind.HotSmall, BurstAt = new(50f, 28f),
                };
                s.Bands.Add((0f, 42f, FuzeSteel, 0.5f));
                s.Bands.Add((62f, 65f, Red, 0.5f));
                s.Bands.Add((68f, 71f, Red, 0.5f));
                s.Bands.Add((89f, 99f, FuzeSteel, 0.5f));
                s.Seams.Add((37f, 0.4f)); s.Seams.Add((42f, 0.3f)); s.Seams.Add((62f, 0.45f)); s.Seams.Add((65f, 0.45f));
                s.Seams.Add((68f, 0.45f)); s.Seams.Add((71f, 0.45f)); s.Seams.Add((89f, 0.45f));
                s.Fins.Add((49f, 57f, 54f, 58f, 6f, 10.5f, MissileOlive, false));
                s.Fins.Add((74f, 89f, 83f, 92f, 6f, 15f, FinYellow, true));
                return s;
            }
            // TV missile (reference): rounded nose, a raised blue camera window, a black band, large swept mid-body
            // wings and swept yellow tail fins; small blast at the nose.
            case "missiletv":
            {
                var s = new Spec
                {
                    File = "missiletvIcon", Body = TvGold,
                    Hw = Prof((27, 1.5f), (28, 4f), (31, 6.5f), (35, 7.8f), (38, 8.3f), (38, 8.9f), (45, 8.9f), (45, 8.3f), (89, 8.3f), (89, 5f), (91, 5f)),
                    Burst = BurstKind.HotSmall, BurstAt = new(50f, 29f),
                };
                s.Bands.Add((38f, 45f, CameraBlue, 0.7f));
                s.Bands.Add((51f, 53.5f, Black, 0.3f));
                s.Bands.Add((89f, 99f, FuzeSteel, 0.5f));
                s.Seams.Add((38f, 0.4f)); s.Seams.Add((45f, 0.4f)); s.Seams.Add((89f, 0.45f));
                s.Fins.Add((56f, 70f, 64f, 71f, 8.3f, 15f, TvGold, false));
                s.Fins.Add((76f, 89f, 84f, 92f, 8.3f, 16f, Gold, true));
                return s;
            }
        }
        return null;
    }

    /// <summary>Piecewise-linear outline from (y, half-width) points top to bottom; a repeated y is a step.</summary>
    static Func<float, float> Prof(params (float Y, float W)[] pts) => y =>
    {
        if (y < pts[0].Y || y > pts[^1].Y) return 0f;
        for (int i = pts.Length - 1; i > 0; i--)
        {
            var a = pts[i - 1]; var b = pts[i];
            if (y >= a.Y && y <= b.Y && b.Y > a.Y) return a.W + (b.W - a.W) * (y - a.Y) / (b.Y - a.Y);
        }
        return pts[^1].W;
    };

    static void DrawSpec(string outDir, Spec s)
    {
        Burst = s.BurstAt;
        if (s.Burst != BurstKind.None)
        {
            bool hot = s.Burst != BurstKind.Grey;
            BigStar = s.Burst == BurstKind.HotBig;
            var shardCol = hot ? new Vector4(1.00f, 0.74f, 0.22f, 1f) : new Vector4(0.80f, 0.81f, 0.82f, 1f);
            var edgeCol = hot ? new Vector4(1.00f, 0.90f, 0.42f, 1f) : new Vector4(0.90f, 0.91f, 0.92f, 1f);
            if (s.Shards) foreach (var shard in Shards()) FillPoly(shard, _ => shardCol);
            var star = Star();
            FillPoly(Grow(star, Burst, 1.8f), _ => edgeCol);
            if (hot)
            {
                FillPoly(star, _ => new Vector4(0.90f, 0.42f, 0.08f, 1f));
                FillPoly(Scale(star, Burst, BigStar ? 0.72f : 0.68f), _ => new Vector4(0.86f, 0.27f, 0.06f, 1f));
                FillPoly(Scale(star, Burst, BigStar ? 0.45f : 0.40f), _ => new Vector4(0.78f, 0.13f, 0.05f, 1f));
            }
            else FillPoly(star, _ => new Vector4(0.30f, 0.32f, 0.33f, 1f));
        }
        var ink = new Vector4(0.07f, 0.07f, 0.06f, 1f);
        var plates = new List<(List<Vector2> Poly, Vector3 Colour, float Shade)>();
        foreach (var f in s.Fins)
            for (int side = -1; side <= 1; side += 2)
            {
                var poly = new List<Vector2> { new(Cx + side * (f.Root - 0.5f), f.RootTop), new(Cx + side * f.Span, f.TipTop), new(Cx + side * f.Span, f.TipBot), new(Cx + side * (f.Root - 0.5f), f.RootBot) };
                plates.Add((poly, f.Colour, side < 0 ? 1.12f : 0.62f));   // lit left plate, shaded right plate
            }
        if (s.SabotParts.Count > 0)
            for (int side = -1; side <= 1; side += 2)
            {
                int sd = side;
                List<Vector2> Place(List<Vector2> local)
                {
                    var r = new List<Vector2>();
                    float a = s.SabotAngle;
                    foreach (var q in local)
                    {
                        var t = new Vector2(q.X * MathF.Cos(a) - q.Y * MathF.Sin(a), q.X * MathF.Sin(a) + q.Y * MathF.Cos(a));
                        r.Add(new Vector2(Cx + sd * (s.SabotPivot.X - Cx + t.X), s.SabotPivot.Y + t.Y));
                    }
                    return r;
                }
                FillPoly(Outline(Place(s.SabotParts[0].Local), 1.4f), _ => ink);
                float shade = side < 0 ? 1.1f : 0.68f;
                foreach (var part in s.SabotParts)
                {
                    var c = new Vector4(Vector3.Clamp(part.Colour * shade, Vector3.Zero, Vector3.One), 1f);
                    FillPoly(Place(part.Local), _ => c);
                }
            }
        foreach (var pl in plates) FillPoly(Outline(pl.Poly, 1.4f), _ => ink);
        Fill(p => InShell(p, 1.4f), _ => ink);
        foreach (var pl in plates)
        {
            var c = new Vector4(Vector3.Clamp(pl.Colour * pl.Shade, Vector3.Zero, Vector3.One), 1f);
            FillPoly(pl.Poly, _ => c);
        }
        Fill(p => InShell(p, 0f), SpecColour);
        foreach (var f in s.Fins)
        {
            if (!f.Centre) continue;
            var strip = new List<Vector2> { new(Cx - 1.0f, f.RootTop + 1f), new(Cx + 1.0f, f.RootTop + 1f), new(Cx + 1.0f, f.TipBot), new(Cx - 1.0f, f.TipBot) };
            FillPoly(Outline(strip, 0.7f), _ => ink);
            var c = new Vector4(Vector3.Clamp(f.Colour * 0.85f, Vector3.Zero, Vector3.One), 1f);
            FillPoly(strip, _ => c);
        }
        Finish(outDir, s.File);
    }

    static Vector4 SpecColour(Vector2 p)
    {
        var s = S!;
        float hw = MathF.Max(0.5f, s.Hw(p.Y));
        float u = Math.Clamp((p.X - Cx) / hw, -1f, 1f);
        Vector3 albedo = s.Body; float specK = 0.35f;
        foreach (var b in s.Bands) if (p.Y >= b.Top && p.Y < b.Bot) { albedo = b.Colour; specK = b.Spec; }
        Vector3 c;
        if (u > 0.38f) c = albedo * 0.58f;
        else if (u > -0.58f && u < -0.30f) c = Vector3.Lerp(albedo, Vector3.One, 0.45f + specK * 0.25f);
        else c = albedo;
        foreach (var (y, k) in s.Seams) if (MathF.Abs(p.Y - y) < 0.45f) c *= k;
        return new Vector4(Vector3.Clamp(c, Vector3.Zero, Vector3.One), 1f);
    }
}
