using System;
using System.Collections.Generic;

namespace BattleOverhaul
{
    /// <summary>
    /// Minibiomes: the map is split into regions (a jittered grid of seed points, borders warped by noise and blended over
    /// about 60 m), each with a profile that sets tree cover, tree size, grass, flowers and ground mix. Dressing asks
    /// Regions.At(x, z) for the blended profile at a point.
    /// </summary>
    internal struct Mix
    {
        public float Lo, Max, Scatter, Big;     // forest noise threshold, cover inside forest, lone-tree chance, big-tree share
        public float Grass, Flowers;            // detail density multipliers
        public float Dark, Sparse, Bare;        // ground: dark-layer bias, sparse-grass multiplier, bare-layer patches
        public float New;                       // share of the ground drawn with the asset folder's added layers (0 = the map's own)
        public float Farm;                      // farmland share (Farmland parcels)
        public float Bush;                      // share of the small trees planted as bushes
        public float Conifer, Pine;             // share of the trees that are conifers, and of those the share that are pines

        /// <summary>Forest cover 0..1 at forest noise f.</summary>
        public float Forest(float f) => Smooth(Lo, Lo + 0.09f, f);
        /// <summary>Chance a 9 m tree cell gets a tree.</summary>
        public float TreeChance(float f) => Forest(f) * Max + Scatter;

        public static readonly Mix Default = new Mix { Lo = 0.57f, Max = 0.85f, Scatter = 0.004f, Big = 0.25f, Grass = 1f, Flowers = 1f, Dark = 0f, Sparse = 1f, Bare = 0f, New = 0.6f, Bush = 0.5f, Conifer = 0.4f, Pine = 0.35f };

        internal static float Smooth(float e0, float e1, float x)
        {
            float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }

    internal sealed class MiniBiome
    {
        public string Name;
        public float Weight;
        public Mix Mix;
    }

    internal sealed class Regions
    {
        public static Regions Current;

        public static readonly Dictionary<string, MiniBiome[]> Sets = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Meadow"] = new[]
            {
                new MiniBiome { Name = "GrassyField", Weight = 0.24f, Mix = new Mix { Lo = 0.78f, Max = 0.6f, Scatter = 0.002f, Big = 0.3f, Grass = 1.25f, Flowers = 1.6f, Dark = -0.15f, Sparse = 0.4f, New = 1f, Bush = 0.5f, Conifer = 0.25f, Pine = 0.4f } },
                new MiniBiome { Name = "SparseWoodland", Weight = 0.22f, Mix = new Mix { Lo = 0.62f, Max = 0.45f, Scatter = 0.035f, Big = 0.5f, Grass = 1f, Flowers = 0.8f, Dark = 0.2f, Sparse = 0.6f, New = 0.5f, Bush = 0.45f, Conifer = 0.5f, Pine = 0.4f } },
                new MiniBiome { Name = "DenseForest", Weight = 0.20f, Mix = new Mix { Lo = 0.40f, Max = 0.95f, Scatter = 0.02f, Big = 0.75f, Grass = 0.55f, Flowers = 0.2f, Dark = 0.6f, Sparse = 0f, New = 0f, Bush = 0.3f, Conifer = 0.85f, Pine = 0.15f } },
                new MiniBiome { Name = "DryHeath", Weight = 0.10f, Mix = new Mix { Lo = 0.82f, Max = 0.35f, Scatter = 0.006f, Big = 0.15f, Grass = 0.6f, Flowers = 0.3f, Dark = -0.35f, Sparse = 2.2f, Bare = 0.35f, New = 0.85f, Bush = 0.6f, Conifer = 0.75f, Pine = 0.9f } },
                // Open arable land: ploughed, stubble and ley strips with grass margins and the odd hedgerow (Farmland).
                new MiniBiome { Name = "Farmland", Weight = 0.16f, Mix = new Mix { Lo = 0.93f, Max = 0.3f, Scatter = 0.0005f, Big = 0.4f, Grass = 1f, Flowers = 0.5f, Dark = -0.1f, Sparse = 0.2f, New = 1f, Farm = 1f, Bush = 0.8f, Conifer = 0.1f, Pine = 0.3f } },
                // Scrub: thickets of hazel, blackthorn and privet with a few young trees, rough grass between.
                new MiniBiome { Name = "Scrub", Weight = 0.08f, Mix = new Mix { Lo = 0.55f, Max = 0.75f, Scatter = 0.06f, Big = 0.05f, Grass = 1.1f, Flowers = 1f, Dark = 0.25f, Sparse = 0.8f, Bare = 0.1f, New = 0.9f, Bush = 0.85f, Conifer = 0.25f, Pine = 0.5f } },
            },
            ["Snow"] = new[]
            {
                new MiniBiome { Name = "OpenSnow", Weight = 0.30f, Mix = new Mix { Lo = 0.80f, Max = 0.4f, Scatter = 0.002f, Big = 0.3f, Grass = 1f, Flowers = 1f, Dark = 0.45f, Sparse = 1f } },
                new MiniBiome { Name = "SparseTaiga", Weight = 0.30f, Mix = new Mix { Lo = 0.60f, Max = 0.5f, Scatter = 0.04f, Big = 0.5f, Grass = 1f, Flowers = 1f, Dark = 0.15f, Sparse = 1f } },
                new MiniBiome { Name = "DenseTaiga", Weight = 0.25f, Mix = new Mix { Lo = 0.42f, Max = 0.95f, Scatter = 0.02f, Big = 0.75f, Grass = 1f, Flowers = 1f, Dark = -0.1f, Sparse = 1f } },
                new MiniBiome { Name = "Tundra", Weight = 0.15f, Mix = new Mix { Lo = 0.85f, Max = 0.3f, Scatter = 0.008f, Big = 0.1f, Grass = 1f, Flowers = 1f, Dark = 0.35f, Sparse = 1f, Bare = 0.3f } },
            },
        };

        public readonly MiniBiome[] Kinds;
        private readonly float size, blend;
        private readonly int seed;
        private readonly MapGen gen;
        public readonly int[] Counts;

        private Regions(MiniBiome[] kinds, float size, int seed, MapGen gen)
        {
            Kinds = kinds; this.size = size; this.seed = seed; this.gen = gen;
            blend = Math.Max(30f, size * 0.13f);
            Counts = new int[kinds.Length];
        }

        /// <summary>Regions for the biome, or null when it has no minibiomes (Desert).</summary>
        public static Regions Build(string biome, float size, int seed, MapGen gen, (float x0, float z0, float x1, float z1) area)
        {
            if (!Sets.TryGetValue((biome ?? "").Trim(), out var kinds)) return null;
            var r = new Regions(kinds, Math.Max(150f, size), seed, gen);
            int i0 = (int)Math.Floor(area.x0 / r.size), i1 = (int)Math.Floor(area.x1 / r.size);
            int j0 = (int)Math.Floor(area.z0 / r.size), j1 = (int)Math.Floor(area.z1 / r.size);
            for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) r.Counts[r.KindOf(i, j)]++;
            return r;
        }

        public string Summary()
        {
            var parts = new List<string>();
            for (int k = 0; k < Kinds.Length; k++) parts.Add($"{Kinds[k].Name} {Counts[k]}");
            return $"{size:0} m regions: {string.Join(", ", parts)}";
        }

        // ---------------------------------------------------------------- sampling

        private uint Hash(int i, int j, int salt)
        {
            unchecked
            {
                uint h = (uint)(i * 73856093) ^ (uint)(j * 19349663) ^ (uint)(seed * 83492791) ^ (uint)(salt * 2654435761);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return h;
            }
        }

        private float Rand(int i, int j, int salt) => (Hash(i, j, salt) & 0xFFFFFF) / (float)0x1000000;

        private int KindOf(int i, int j)
        {
            float u = Rand(i, j, 3), total = 0f;
            foreach (var k in Kinds) total += k.Weight;
            u *= total;
            for (int k = 0; k < Kinds.Length; k++) { u -= Kinds[k].Weight; if (u <= 0f) return k; }
            return Kinds.Length - 1;
        }

        /// <summary>Index of the dominant minibiome at a point.</summary>
        public int KindAt(float x, float z)
        {
            Weights(x, z, out var w);
            int best = 0;
            for (int k = 1; k < w.Length; k++) if (w[k] > w[best]) best = k;
            return best;
        }

        [ThreadStatic] private static float[] scratch;

        private void Weights(float x, float z, out float[] w)
        {
            if (scratch == null || scratch.Length != Kinds.Length) scratch = new float[Kinds.Length];
            w = scratch;
            Array.Clear(w, 0, w.Length);
            // Warped borders: no straight Voronoi edges.
            float wx = x + (gen.Noise(x, z, size * 0.6f, 41.3f) - 0.5f) * size * 0.5f;
            float wz = z + (gen.Noise(x, z, size * 0.6f, 77.9f) - 0.5f) * size * 0.5f;
            int ci = (int)Math.Floor(wx / size), cj = (int)Math.Floor(wz / size);
            float dmin = float.MaxValue;
            Span<float> d = stackalloc float[9];
            Span<int> kind = stackalloc int[9];
            int n = 0;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int i = ci + di, j = cj + dj;
                    float px = (i + 0.15f + 0.7f * Rand(i, j, 1)) * size, pz = (j + 0.15f + 0.7f * Rand(i, j, 2)) * size;
                    float dx = wx - px, dz = wz - pz;
                    d[n] = (float)Math.Sqrt(dx * dx + dz * dz);
                    kind[n] = KindOf(i, j);
                    dmin = Math.Min(dmin, d[n]);
                    n++;
                }
            float sum = 0f;
            for (int k = 0; k < n; k++)
            {
                float e = d[k] - dmin;
                if (e > blend * 3f) continue;
                float v = (float)Math.Exp(-e / blend * 2f);
                w[kind[k]] += v; sum += v;
            }
            for (int k = 0; k < w.Length; k++) w[k] /= sum;
        }

        // ---------------------------------------------------------------- cache (every painted texel asks)

        private const float CacheStep = 8f;
        private float cx0, cz0;
        private int cnx, cnz;
        private Mix[] cache;

        /// <summary>Precompute the blended profile on an 8 m grid over the area; At interpolates inside it.</summary>
        public void Prepare((float x0, float z0, float x1, float z1) a)
        {
            cx0 = a.x0; cz0 = a.z0;
            cnx = (int)((a.x1 - a.x0) / CacheStep) + 2; cnz = (int)((a.z1 - a.z0) / CacheStep) + 2;
            var c = new Mix[cnx * cnz];
            for (int j = 0; j < cnz; j++)
                for (int i = 0; i < cnx; i++)
                    c[j * cnx + i] = Blend(cx0 + i * CacheStep, cz0 + j * CacheStep);
            cache = c;
        }

        private static Mix Lerp(Mix a, Mix b, float t)
        {
            float u = 1f - t;
            return new Mix
            {
                Lo = a.Lo * u + b.Lo * t, Max = a.Max * u + b.Max * t, Scatter = a.Scatter * u + b.Scatter * t, Big = a.Big * u + b.Big * t,
                Grass = a.Grass * u + b.Grass * t, Flowers = a.Flowers * u + b.Flowers * t,
                Dark = a.Dark * u + b.Dark * t, Sparse = a.Sparse * u + b.Sparse * t, Bare = a.Bare * u + b.Bare * t, New = a.New * u + b.New * t,
                Farm = a.Farm * u + b.Farm * t, Bush = a.Bush * u + b.Bush * t, Conifer = a.Conifer * u + b.Conifer * t, Pine = a.Pine * u + b.Pine * t,
            };
        }

        /// <summary>The blended profile at a point (Mix.Default when there are no regions).</summary>
        public static Mix At(float x, float z)
        {
            var r = Current;
            if (r == null) return Mix.Default;
            if (r.cache != null)
            {
                float fx = (x - r.cx0) / CacheStep, fz = (z - r.cz0) / CacheStep;
                int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
                if (i >= 0 && j >= 0 && i + 1 < r.cnx && j + 1 < r.cnz)
                {
                    float tx = fx - i, tz = fz - j;
                    var c = r.cache; int n = r.cnx;
                    return Lerp(Lerp(c[j * n + i], c[j * n + i + 1], tx), Lerp(c[(j + 1) * n + i], c[(j + 1) * n + i + 1], tx), tz);
                }
            }
            return r.Blend(x, z);
        }

        private Mix Blend(float x, float z)
        {
            var r = this;
            r.Weights(x, z, out var w);
            var m = new Mix();
            for (int k = 0; k < w.Length; k++)
            {
                float a = w[k];
                if (a <= 0f) continue;
                var p = r.Kinds[k].Mix;
                m.Lo += p.Lo * a; m.Max += p.Max * a; m.Scatter += p.Scatter * a; m.Big += p.Big * a;
                m.Grass += p.Grass * a; m.Flowers += p.Flowers * a;
                m.Dark += p.Dark * a; m.Sparse += p.Sparse * a; m.Bare += p.Bare * a; m.New += p.New * a; m.Farm += p.Farm * a; m.Bush += p.Bush * a; m.Conifer += p.Conifer * a; m.Pine += p.Pine * a;
            }
            return m;
        }
    }
}
