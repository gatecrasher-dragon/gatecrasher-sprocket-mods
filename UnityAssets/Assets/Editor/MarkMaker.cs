using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Generates the parallax impact marks (Assets/Bundles/parallaxmarks): per mark a height map (1 = armour face,
/// 0 = deepest), a colour map (alpha = coverage), a normal map from the height and the raised rims, a mask map
/// (metal, AO, coverage, smoothness) and a Sprocket/ParallaxDecal material. Coordinates: x, y in -1..1 across the
/// decal; x is the shell's direction along the face (gouges run along +x).
/// Batch: Unity.exe -batchmode -quit -projectPath . -executeMethod MarkMaker.MakeAll
/// </summary>
public static class MarkMaker
{
    const string Dir = "Assets/Bundles/parallaxmarks";
    const int N = 512;

    /// <summary>One mark: height, raised rim (normal only), colour, metal, smoothness, coverage at a point.</summary>
    struct Px { public float H, Rim, Metal, Smooth, Cover; public Color C; }

    sealed class Mark
    {
        public string Name; public float Depth; public Func<float, float, Px> At;
    }

    // ---- noise ---------------------------------------------------------------------------------------------

    static float Fbm(float x, float y, float seed, int oct = 4)
    {
        float a = 0f, amp = 0.5f, f = 1f;
        for (int i = 0; i < oct; i++) { a += amp * (Mathf.PerlinNoise(x * f + seed, y * f + seed * 1.7f) - 0.5f); amp *= 0.5f; f *= 2.03f; }
        return a;   // about -0.5..0.5
    }

    static float Hash(int i, float seed) { float s = Mathf.Sin(i * 127.1f + seed * 311.7f) * 43758.5453f; return s - Mathf.Floor(s); }
    static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

    static readonly Color Steel = new Color(0.40f, 0.40f, 0.39f), Bright = new Color(0.62f, 0.61f, 0.58f),
                          Soot = new Color(0.03f, 0.028f, 0.026f), Burnt = new Color(0.10f, 0.085f, 0.07f),
                          Straw = new Color(0.45f, 0.36f, 0.20f), Blue = new Color(0.18f, 0.22f, 0.32f), Void = new Color(0.01f, 0.01f, 0.01f);

    /// <summary>Temper colours steel takes when heated: straw near the hole, blue further out (subtle).</summary>
    static Color Temper(Color under, float r, float r0, float r1)
    {
        float t = Mathf.Clamp01((r - r0) / (r1 - r0));
        Color tint = Color.Lerp(Straw, Blue, t);
        return Color.Lerp(under, tint, 0.2f * (1f - t));
    }

    /// <summary>A round hole of radius rh through the plate, a torn raised lip out to rl, scraped steel around it.</summary>
    static Px Hole(float x, float y, float rh, float rl, float seed, float jag = 0.06f, float sootR = 0f)
    {
        float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x);
        float edge = rh * (1f + jag * Fbm(Mathf.Cos(ang) * 3f, Mathf.Sin(ang) * 3f, seed, 3) * 2f);
        var p = new Px { H = 1f, Metal = 0f, Smooth = 0.35f, Cover = 0f, C = Steel };
        float lipT = Mathf.Clamp01((r - edge) / Mathf.Max(1e-3f, rl - edge));
        if (r < edge)
        {
            float wall = Mathf.Clamp01((edge - r) / (rh * 0.2f));
            p.H = 1f - wall;                                   // straight down: the far side is the plate's thickness away
            p.C = Color.Lerp(Steel * 0.6f, Void, Mathf.Pow(wall, 0.25f));
            p.Metal = 1f - wall; p.Smooth = 0.5f; p.Cover = 1f;
        }
        else if (r < rl * 1.9f)
        {
            // Torn lip: metal pushed up at the edge, steep inside, a long uneven slope out; broken into tongues with gaps.
            float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
            float tongues = Smooth(-0.15f, 0.15f, Fbm(ca * 2.2f, sa * 2.2f, seed + 5f, 2)) * (0.8f + 0.4f * (Fbm(ca * 5f, sa * 5f, seed + 11f, 1) + 0.5f));
            float reachK = 0.7f + 0.6f * (Fbm(ca * 4f, sa * 4f, seed + 13f, 2) + 0.5f);
            float lt = Mathf.Clamp01((r - edge) / Mathf.Max(1e-3f, (rl - edge) * reachK));
            float profile = lt < 0.12f ? lt / 0.12f : Mathf.Pow(1f - (lt - 0.12f) / 0.88f, 1.8f);
            float rough = 1f + 0.2f * Fbm(x * 12f, y * 12f, seed + 17f, 2);
            p.Rim = Mathf.Clamp01(profile * tongues * rough) * 0.7f;
            float scrape = 1f - Smooth(0f, 1f, Mathf.Clamp01((r - edge) / (rl * 1.25f - edge)));
            scrape *= 0.7f + 0.6f * (Fbm(x * 10f, y * 10f, seed + 8f) + 0.5f);   // chipped, not a clean halo
            scrape = Mathf.Clamp01(scrape);
            float streak = 0.5f + Fbm(ang * 8f, r * 2f, seed + 9f, 2);
            p.C = Color.Lerp(Steel * 0.55f, Steel * 1.05f, scrape * (0.5f + 0.5f * streak));
            p.C = Temper(p.C, r, edge, rl * 1.9f);
            p.Metal = scrape; p.Smooth = 0.35f + 0.25f * scrape; p.Cover = Mathf.Clamp01(Smooth(0.05f, 0.5f, scrape) * 1.2f);
        }
        if (sootR > 0f && r >= edge)
        {
            float s = (1f - Smooth(edge, sootR, r)) * (0.75f + 0.5f * (Fbm(x * 4f, y * 4f, seed + 2f) + 0.5f));
            p.C = Color.Lerp(p.C, Soot, Mathf.Clamp01(s)); p.Metal *= 1f - s; p.Smooth = Mathf.Lerp(p.Smooth, 0.1f, s);
            p.Cover = Mathf.Max(p.Cover, Mathf.Clamp01(s * 1.2f));
        }
        return p;
    }

    /// <summary>A smooth bowl of radius rb, depth share d (0..1 of the material's depth), bright smeared metal inside.</summary>
    static Px Bowl(Px p, float x, float y, float rb, float d, float seed, float brightK = 1f)
    {
        float r = Mathf.Sqrt(x * x + y * y);
        if (r < rb * 1.15f)
        {
            float q = Mathf.Min(1f, r / rb);
            float h = 1f - d * (1f - q * q) * (1f + 0.15f * Fbm(x * 6f, y * 6f, seed));
            if (h < p.H) p.H = h;
            float w = 1f - Smooth(rb * 0.7f, rb * 1.12f, r);            // soft edge: bare metal fades into chipped paint
            w *= 0.8f + 0.4f * (Fbm(x * 9f, y * 9f, seed + 6f) + 0.5f);
            w = Mathf.Clamp01(w);
            float k = (1f - q) * brightK;
            p.C = Color.Lerp(p.C, Color.Lerp(Steel, Bright, Mathf.Clamp01(0.5f * k + 0.1f)), w);
            p.Metal = Mathf.Max(p.Metal, w * Mathf.Clamp01(k + 0.3f)); p.Smooth = Mathf.Max(p.Smooth, 0.35f + 0.2f * w);
            p.Cover = Mathf.Max(p.Cover, w);
        }
        if (r > rb && r < rb * 1.35f) p.Rim = Mathf.Max(p.Rim, Mathf.Sin((r - rb) / (rb * 0.35f) * Mathf.PI) * 0.8f);
        return p;
    }

    /// <summary>Radial cracks out from the centre (thin dark grooves).</summary>
    static Px Cracks(Px p, float x, float y, float r0, float r1, int count, float seed)
    {
        float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x);
        if (r < r0 || r > r1) return p;
        for (int i = 0; i < count; i++)
        {
            float a = Hash(i, seed) * Mathf.PI * 2f + Fbm(r * 3f, i, seed, 2) * 0.6f;
            float len = r0 + (r1 - r0) * (0.4f + 0.6f * Hash(i + 50, seed));
            if (r > len) continue;
            float da = Mathf.DeltaAngle(ang * Mathf.Rad2Deg, a * Mathf.Rad2Deg) * Mathf.Deg2Rad * r;
            float w = 0.006f * (1f - (r - r0) / (len - r0));
            if (Mathf.Abs(da) < w) { p.H = Mathf.Min(p.H, 0.82f); p.C = Color.Lerp(p.C, Soot, 0.7f); p.Cover = Mathf.Max(p.Cover, 0.9f); }
        }
        return p;
    }

    /// <summary>Scorch: soot blackening out to rs, broken up and streaked radially.</summary>
    static Px Scorch(Px p, float x, float y, float r0, float rs, float seed, float k = 1f)
    {
        float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x);
        float rays = 0.5f + 0.5f * Mathf.Sin(ang * 13f + Fbm(ang * 2f, 0f, seed) * 8f);
        float reach = rs * (0.75f + 0.35f * rays + 0.3f * Fbm(Mathf.Cos(ang) * 2f, Mathf.Sin(ang) * 2f, seed + 3f));
        float s = (1f - Smooth(r0, reach, r)) * (0.8f + 0.4f * Fbm(x * 5f, y * 5f, seed + 1f)) * k;
        s = Mathf.Clamp01(s);
        p.C = Color.Lerp(p.C, Color.Lerp(Burnt, Soot, s), s);
        p.Metal *= 1f - s; p.Smooth = Mathf.Lerp(p.Smooth, 0.08f, s);
        p.Cover = Mathf.Max(p.Cover, s);
        return p;
    }

    /// <summary>Small bright solidified droplets of molten metal.</summary>
    static Px Splash(Px p, float x, float y, float r0, float r1, int count, float seed)
    {
        for (int i = 0; i < count; i++)
        {
            float a = Hash(i, seed) * Mathf.PI * 2f, rr = r0 + (r1 - r0) * Mathf.Pow(Hash(i + 99, seed), 0.7f);
            float cx = Mathf.Cos(a) * rr, cy = Mathf.Sin(a) * rr, size = 0.008f + 0.018f * Hash(i + 7, seed);
            float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            if (d < size)
            {
                float t = 1f - d / size;
                p.Rim = Mathf.Max(p.Rim, t * 0.6f);
                p.C = Color.Lerp(p.C, Bright * 1.1f, 0.8f); p.Metal = 1f; p.Smooth = 0.7f; p.Cover = 1f;
            }
        }
        return p;
    }

    /// <summary>Pits from fragments: many small shallow dents.</summary>
    static Px Pits(Px p, float x, float y, float r0, float r1, int count, float seed)
    {
        for (int i = 0; i < count; i++)
        {
            float a = Hash(i, seed) * Mathf.PI * 2f, rr = r0 + (r1 - r0) * Mathf.Sqrt(Hash(i + 99, seed));
            float cx = Mathf.Cos(a) * rr, cy = Mathf.Sin(a) * rr, size = 0.012f + 0.03f * Hash(i + 7, seed);
            float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            if (d < size)
            {
                float q = d / size;
                p.H = Mathf.Min(p.H, 1f - 0.35f * (1f - q * q));
                p.C = Color.Lerp(p.C, Steel * 1.2f, 0.6f * (1f - q)); p.Metal = Mathf.Max(p.Metal, 0.7f * (1f - q)); p.Cover = Mathf.Max(p.Cover, 0.9f);
            }
            else if (d < size * 1.4f) p.Rim = Mathf.Max(p.Rim, 0.3f);
        }
        return p;
    }

    /// <summary>A ricochet gouge running along +x: narrow where the shell met the face, widest a third along,
    /// tapering out where it left; bright streaked metal and pushed-up ridges.</summary>
    static Px Gouge(float x, float y, float seed)
    {
        var p = new Px { H = 1f, C = Steel, Smooth = 0.35f };
        const float x0 = -0.85f, x1 = 0.85f;
        if (x > x0 && x < x1)
        {
            float t = (x - x0) / (x1 - x0);
            float w = 0.13f * Mathf.Sin(Mathf.Pow(t, 0.7f) * Mathf.PI) * (1f + 0.35f * Fbm(x * 7f, y * 4f, seed, 3));
            float d = 0.9f * Mathf.Sin(Mathf.Pow(t, 0.55f) * Mathf.PI);
            float q = Mathf.Abs(y) / Mathf.Max(1e-3f, w);
            if (q < 1f)
            {
                p.H = 1f - d * (1f - q * q);
                float streak = 0.5f + Fbm(x * 1.5f, y * 40f, seed + 4f, 3);
                p.C = Color.Lerp(Steel * 0.75f, Bright * 0.85f, 0.35f + 0.45f * streak * (1f - q * 0.6f));
                p.C = Temper(p.C, 1f - t, 0f, 1.4f);
                p.Metal = 0.9f; p.Smooth = 0.4f + 0.25f * streak;
                // ragged groove edge: coverage falls off over the outer third, broken by the scratches
                p.Cover = Mathf.Clamp01((1f - Smooth(0.6f, 1.05f, q + 0.25f * Fbm(x * 9f, y * 20f, seed + 25f, 2))) * Mathf.Clamp01(d * 3f));
            }
            else if (q < 2.4f)
            {
                // low, uneven ridges of displaced metal, then paint scuffed off in lengthwise scratches
                float ridge = q < 1.45f ? Mathf.Sin((q - 1f) / 0.45f * Mathf.PI) : 0f;
                ridge *= Mathf.Clamp01(d * 1.3f) * (0.5f + 0.6f * (Fbm(x * 6f, y * 3f, seed + 21f, 2) + 0.5f));
                p.Rim = Mathf.Clamp01(ridge) * 0.55f;
                float scratch = Smooth(0.0f, 0.22f, Fbm(x * 1.5f, y * 22f, seed + 23f, 3)) * (1f - Smooth(1f, 2.4f, q));
                float cover = Mathf.Max(ridge * 0.7f, scratch * 0.8f) * Mathf.Clamp01(d * 2.5f);
                p.C = Color.Lerp(Steel * 0.7f, Steel, scratch); p.Metal = 0.6f * cover; p.Smooth = 0.35f + 0.15f * cover;
                p.Cover = Mathf.Clamp01(cover);
            }
        }
        // material pushed up ahead of the gouge's end
        float ex = x - 0.72f, ey = y;
        float e = Mathf.Sqrt(ex * ex * 4f + ey * ey * 30f);
        if (e < 0.2f)
        {
            float k = (1f - e / 0.2f) * (0.6f + 0.6f * (Fbm(x * 12f, y * 12f, seed + 27f, 2) + 0.5f));
            p.Rim = Mathf.Max(p.Rim, Mathf.Clamp01(k) * 0.6f);
            p.Cover = Mathf.Max(p.Cover, Smooth(0.1f, 0.6f, k) * 0.7f); p.C = Color.Lerp(p.C, Steel, 0.5f); p.Metal = Mathf.Max(p.Metal, 0.4f * k);
        }
        // a little soot from the shell's friction near the start
        return p;
    }

    /// <summary>The surround of a REAL hole (the mesh is cut): nothing inside rh, then a torn bright edge, paint flaked off
    /// in patches out to rp, temper colours, soot to rs. Shallow parallax only (small dents in the face).</summary>
    /// <summary>Radius of the blank centre of a ring mark, as a share of rh (the game sizes the decal from it).</summary>
    const float HoleCut = 0.9f;

    static Px Ring(float x, float y, float rh, float rp, float rs, float sootK, float seed, float jag = 0.05f)
    {
        float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x), ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
        var p = new Px { H = 1f, C = Steel, Smooth = 0.35f };
        float edge = rh * (1f + jag * Fbm(ca * 3f, sa * 3f, seed, 3) * 2f);
        // The real hole: no surface to mark. A plain circle just inside the cut hole (the game places it 1.5 mm smaller), so
        // the torn metal below runs right up to the hole and over its lip; the ragged edge further out sits on the face.
        if (r < rh * HoleCut) return p;
        // freshly torn metal at the edge, a ragged band
        float band = edge + rh * (0.1f + 0.12f * (Fbm(ca * 6f, sa * 6f, seed + 1f, 2) + 0.5f));
        // paint flaked off in patches, thinning out with distance
        float flakeReach = Mathf.Lerp(edge, rp, 0.6f + 0.5f * (Fbm(ca * 3f, sa * 3f, seed + 2f, 2) + 0.5f));
        float flake = Smooth(-0.05f, 0.12f, Fbm(x * 7f, y * 7f, seed + 3f, 4) + 0.35f * (1f - Smooth(edge, flakeReach, r)) - 0.25f);
        flake *= 1f - Smooth(flakeReach * 0.85f, flakeReach * 1.1f, r);
        if (r < band) { p.C = Color.Lerp(Bright * 0.9f, Steel, Mathf.Clamp01((r - edge) / (band - edge))); p.Metal = 1f; p.Smooth = 0.6f; p.Cover = 1f; }
        else if (flake > 0.01f)
        {
            float scrape = 1f - Smooth(band, flakeReach, r);
            p.C = Color.Lerp(Steel * 0.6f, Steel * 1.05f, scrape * (0.5f + 0.5f * (Fbm(ang * 10f, r * 8f, seed + 4f, 2) + 0.5f)));
            p.Metal = 0.8f * flake; p.Smooth = 0.3f + 0.25f * flake; p.Cover = Mathf.Clamp01(flake);
            p.H = 1f - 0.08f * flake;                                      // flakes sit a touch below the paint
        }
        p.C = Temper(p.C, r, edge, rp * 1.1f);
        if (sootK > 0f) p = Scorch(p, x, y, edge, rs, seed + 5f, sootK);
        return p;
    }

    static readonly Mark[] Marks =
    {
        new Mark { Name = "kinetic_pen", Depth = 0.45f, At = (x, y) => Hole(x, y, 0.36f, 0.52f, 1f) },
        new Mark { Name = "sub_pen", Depth = 0.55f, At = (x, y) => Hole(x, y, 0.24f, 0.4f, 2f, 0.04f) },
        new Mark { Name = "apfsds_pen", Depth = 0.6f, At = (x, y) => Splash(Bowl(Hole(x, y, 0.16f, 0.2f, 3f, 0.08f), x, y, 0.45f, 0.3f, 3f, 0.6f), x, y, 0.4f, 0.85f, 40, 3f) },
        new Mark { Name = "heat_pen", Depth = 0.5f, At = (x, y) => Splash(Scorch(Bowl(Hole(x, y, 0.07f, 0.1f, 4f, 0.1f), x, y, 0.3f, 0.25f, 4f, 0.4f), x, y, 0.12f, 0.95f, 4f), x, y, 0.2f, 0.6f, 30, 4f) },
        new Mark { Name = "he_pen", Depth = 0.4f, At = (x, y) => Pits(Scorch(Hole(x, y, 0.42f, 0.5f, 5f, 0.25f), x, y, 0.4f, 1.0f, 5f), x, y, 0.55f, 0.95f, 25, 5f) },
        new Mark { Name = "kinetic_stop", Depth = 0.25f, At = (x, y) => Cracks(Bowl(new Px { H = 1f, C = Steel, Smooth = 0.35f }, x, y, 0.42f, 0.6f, 6f), x, y, 0.2f, 0.75f, 7, 6f) },
        new Mark { Name = "heat_stop", Depth = 0.2f, At = (x, y) => Splash(Scorch(Bowl(new Px { H = 1f, C = Steel, Smooth = 0.35f }, x, y, 0.3f, 0.7f, 7f, 0.5f), x, y, 0.1f, 0.95f, 7f), x, y, 0.15f, 0.55f, 35, 7f) },
        new Mark { Name = "he_stop", Depth = 0.12f, At = (x, y) => Pits(Scorch(Bowl(new Px { H = 1f, C = Steel, Smooth = 0.35f }, x, y, 0.25f, 0.5f, 8f, 0.3f), x, y, 0.05f, 1.0f, 8f), x, y, 0.2f, 0.9f, 45, 8f) },
        new Mark { Name = "ring_kinetic", Depth = 0.05f, At = (x, y) => Cracks(Ring(x, y, 0.27f, 0.75f, 0.85f, 0.45f, 11f), x, y, 0.32f, 0.8f, 6, 11f) },
        new Mark { Name = "ring_sub", Depth = 0.05f, At = (x, y) => Ring(x, y, 0.2f, 0.65f, 0.75f, 0.35f, 12f, 0.04f) },
        new Mark { Name = "ring_rod", Depth = 0.08f, At = (x, y) => Splash(Ring(x, y, 0.19f, 0.7f, 0.8f, 0.5f, 13f, 0.08f), x, y, 0.25f, 0.9f, 40, 13f) },
        new Mark { Name = "ring_heat", Depth = 0.08f, At = (x, y) => Splash(Ring(x, y, 0.11f, 0.45f, 0.98f, 1.1f, 14f, 0.1f), x, y, 0.15f, 0.7f, 35, 14f) },
        new Mark { Name = "ring_he", Depth = 0.1f, At = (x, y) => Pits(Ring(x, y, 0.35f, 0.6f, 1.0f, 1.2f, 15f, 0.22f), x, y, 0.4f, 0.95f, 30, 15f) },
        new Mark { Name = "gouge", Depth = 0.12f, At = (x, y) => Gouge(x, y, 9f) },
    };

    public static void MakeAll()
    {
        Directory.CreateDirectory(Dir);
        foreach (var m in Marks) Make(m);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[MarkMaker] done");
    }

    static void Make(Mark m)
    {
        var px = new Px[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                float x = (i + 0.5f) / N * 2f - 1f, y = (j + 0.5f) / N * 2f - 1f;
                var p = m.At(x, y);
                // everything fades out before the decal's edge, where the parallax depth must be zero too
                float r = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                float edge = 1f - Smooth(0.85f, 0.98f, r);
                p.Cover *= edge; p.Rim *= edge; p.H = Mathf.Lerp(1f, p.H, edge);
                px[j * N + i] = p;
            }

        var height = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        var colour = new Texture2D(N, N, TextureFormat.RGBA32, false, false);
        var normal = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        var mask = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
        const float rimHeight = 0.025f;          // raised rims, in decal widths (normal map only)
        float Z(int i, int j) { i = Mathf.Clamp(i, 0, N - 1); j = Mathf.Clamp(j, 0, N - 1); var p = px[j * N + i]; return (p.H - 1f) * m.Depth + p.Rim * rimHeight; }
        float du = 1f / N;
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                var p = px[j * N + i];
                height.SetPixel(i, j, new Color(p.H, p.H, p.H, 1f));
                colour.SetPixel(i, j, new Color(p.C.r, p.C.g, p.C.b, Mathf.Clamp01(p.Cover)));
                float dzx = (Z(i + 1, j) - Z(i - 1, j)) / (2f * du), dzy = (Z(i, j + 1) - Z(i, j - 1)) / (2f * du);
                var n = new Vector3(-dzx, -dzy, 1f).normalized;
                normal.SetPixel(i, j, new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f));
                float ao = Mathf.Lerp(0.35f, 1f, p.H);
                mask.SetPixel(i, j, new Color(Mathf.Clamp01(p.Metal), ao, Mathf.Clamp01(p.Cover), Mathf.Clamp01(p.Smooth)));
            }

        string Save(Texture2D t, string kind)
        {
            string path = $"{Dir}/{m.Name}_{kind}.png";
            File.WriteAllBytes(path, t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = kind == "normal" ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.sRGBTexture = kind == "colour";
            imp.mipmapEnabled = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.textureCompression = kind == "height" ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            if (kind == "height") imp.textureFormat = TextureImporterFormat.R8;
            imp.SaveAndReimport();
            return path;
        }
        string hp = Save(height, "height"), cp = Save(colour, "colour"), np = Save(normal, "normal"), mp = Save(mask, "mask");

        string matPath = $"{Dir}/{m.Name}.mat";
        var shader = Shader.Find("Sprocket/ParallaxDecal");
        if (shader == null) throw new Exception("Sprocket/ParallaxDecal shader not found");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
        mat.shader = shader;
        mat.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>(cp));
        mat.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>(np));
        mat.SetTexture("_MaskMap", AssetDatabase.LoadAssetAtPath<Texture2D>(mp));
        mat.SetTexture("_HeightMap", AssetDatabase.LoadAssetAtPath<Texture2D>(hp));
        mat.SetFloat("_ParallaxDepth", m.Depth);
        mat.SetFloat("_ParallaxSteps", 56f);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_AffectAlbedo", 1f); mat.SetFloat("_AffectNormal", 1f); mat.SetFloat("_AffectMetal", 1f);
        mat.SetFloat("_AffectSmoothness", 1f); mat.SetFloat("_AffectAO", 1f); mat.SetFloat("_AffectEmission", 0f);
        mat.SetFloat("_NormalBlendSrc", 1f);    // normals blend by the mask's coverage, so rims show where colour is faint
        mat.SetFloat("_MaskBlendSrc", 1f);
        mat.SetFloat("_DecalBlend", 1f);
        mat.SetFloat("_DrawOrder", 1f);         // over the game's own marks
        // HDRP's own decal validation (keywords, colour masks, stencil, passes); internal, so by reflection.
        var api = Type.GetType("UnityEngine.Rendering.HighDefinition.DecalAPI, Unity.RenderPipelines.HighDefinition.Runtime");
        var validate = api?.GetMethod("ValidateMaterial", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (validate == null) throw new Exception("DecalAPI.ValidateMaterial not found");
        validate.Invoke(null, new object[] { mat });
        EditorUtility.SetDirty(mat);
        Debug.Log($"[MarkMaker] {m.Name}: keywords {string.Join(" ", mat.shaderKeywords)}");
    }
}
