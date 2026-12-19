using System;
using System.Collections.Generic;

namespace BattleOverhaul
{
    /// <summary>
    /// Seeded terrain height function in world space (metres). Evaluated per sample of every terrain tile, so tiles of
    /// any resolution (main 513 and horizon ring 129) join without seams. Gradient noise is our own, so nothing depends
    /// on Unity methods that the build may have stripped.
    /// </summary>
    internal sealed class MapGen
    {
        public readonly int Seed;
        public readonly float Relief;      // metres between the lowest valley and the highest ridge (roughly)
        public readonly float FeatureSize; // metres, wavelength of the largest hills
        private readonly int[] perm = new int[512];
        private readonly float ox, oz;     // per-seed offsets so different seeds sample different noise

        // Spawn zones: flattened plateaus around each spawn point.
        private (float x, float z)[] spawns = Array.Empty<(float, float)>();
        public float SpawnFlatRadius = 40f, SpawnBlendRadius = 150f;

        public MapGen(int seed, float relief, float featureSize)
        {
            Seed = seed;
            Relief = relief;
            FeatureSize = Math.Max(50f, featureSize);
            var rng = new Random(seed);
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;
            for (int i = 255; i > 0; i--) { int j = rng.Next(i + 1); (p[i], p[j]) = (p[j], p[i]); }
            for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
            ox = (float)(rng.NextDouble() * 10000.0);
            oz = (float)(rng.NextDouble() * 10000.0);
        }

        public void SetSpawns((float x, float z)[] points) => spawns = points ?? Array.Empty<(float, float)>();

        private float lo = 0f, scale = 1f;

        /// <summary>Stretch the raw noise so the playable area spans 0..Relief (sampled on a 128 grid).</summary>
        public void Normalize(float x0, float z0, float x1, float z1)
        {
            lo = 0f; scale = 1f;
            float mn = float.MaxValue, mx = float.MinValue;
            for (int j = 0; j <= 128; j++)
                for (int i = 0; i <= 128; i++)
                {
                    float v = Raw(x0 + (x1 - x0) * i / 128f, z0 + (z1 - z0) * j / 128f);
                    mn = Math.Min(mn, v); mx = Math.Max(mx, v);
                }
            if (mx - mn < 1e-4f) return;
            lo = mn; scale = 1f / (mx - mn);
        }

        /// <summary>Height above the map's base level, 0..Relief inside the normalised area (clamped outside).</summary>
        public float Height(float x, float z)
        {
            float h = BaseHeight(x, z);
            if (Ways != null) h = Ways.Shape(this, x, z, h);
            h = RoadsAndPads(x, z, h);
            if (cuts.Count > 0) h -= Cut(x, z);
            return h;
        }

        /// <summary>1 where a ditch belongs, fading to 0 on the downhill side of a road along a hillside: there the road
        /// sits on fill above the natural ground and needs no ditch (the uphill side, cut into the slope, keeps its own).
        /// The fade point wanders along the road, so some downhill stretches keep a shallow ditch and others lose it.</summary>
        public float DitchHill(float x, float z, float level)
        {
            float fill = level - BaseHeight(x, z);
            float at = 0.5f + 1.2f * Noise(x, z, 40f, 113.9f);
            return 1f - Smooth(at, at + 1.2f, fill);
        }

        /// <summary>Ditch centre distance from the road line and its half width here. The inner wall always stays outside
        /// the road decal, so the paved surface never dips.</summary>
        public void DitchGeom(float x, float z, out float dc, out float half)
        {
            float nOff = Noise(x, z, 24f, 61.3f) - 0.5f, nWide = Noise(x, z, 17f, 72.9f);
            half = Roads.DitchHalf * (0.7f + 0.6f * nWide);
            dc = Math.Max(Roads.HalfWidth + Roads.DitchOffset + nOff * 1.2f, RoadDecals.Width * 0.5f + 0.3f + half);
        }

        /// <summary>Road shoulder mud: 1 from under the road out to just past the ditch floor (ragged outer edge, up the
        /// far wall a little), fading like the ditch at road ends and on spawn plateaus.</summary>
        public float DitchMud(float x, float z)
        {
            if (Roads == null || !Roads.Query(x, z, Roads.HalfWidth + Roads.Shoulder + Pulloff.Depth, out float d, out float level)) return 0f;
            d = Math.Max(0f, d - Roads.Widen(x, z));
            DitchGeom(x, z, out float dc, out float half);
            float edge = dc + half * 0.55f + (Noise(x, z, 2.5f, 41.7f) - 0.5f) * 1.2f;
            return (1f - Smooth(edge - 0.35f, edge + 0.35f, d)) * Smooth(0f, Roads.DitchEndFade, Roads.LastEndDist) * SpawnFade(x, z) * DitchHill(x, z, level);
        }

        /// <summary>How far down the ditch floor a point is: 0 outside or at the lip, up to 1 at the bottom of a deep stretch
        /// (the same profile RoadsAndPads carves). The painter puts the ditch's own mud there.</summary>
        public float DitchFloor(float x, float z)
        {
            if (Roads == null || !Roads.Query(x, z, Roads.HalfWidth + Roads.Shoulder + Pulloff.Depth, out float d, out float level)) return 0f;
            d = Math.Max(0f, d - Roads.Widen(x, z));
            float nDeep = Noise(x, z, 33f, 84.1f); DitchGeom(x, z, out float dc, out float half);
            float dd = (d - dc) / half;
            if (dd <= -1f || dd >= 1f) return 0f;
            float k = (1f - dd * dd) * Smooth(0f, Roads.DitchEndFade, Roads.LastEndDist) * SpawnFade(x, z) * DitchHill(x, z, level);
            return k * Math.Min(1f, 0.25f + 1.1f * Smooth(0.15f, 0.75f, nDeep));
        }

        private float RoadsAndPads(float x, float z, float h)
        {
            if (Roads != null && Roads.Query(x, z, Roads.HalfWidth + Roads.Shoulder + Pulloff.Depth, out float d, out float level) && (d = Math.Max(0f, d - Roads.Widen(x, z))) < Roads.HalfWidth + Roads.Shoulder)
            {
                // Out to the decal edge the road follows its centre level, banked with the ground across it up to 5 degrees
                // (tan 5° = 0.0875): a road along a hillside leans a little into it instead of being cut dead flat.
                float w = 1f - Smooth(RoadDecals.Width * 0.5f + 0.2f, Roads.HalfWidth + Roads.Shoulder, d);
                float bank = Math.Clamp((h - level) / Math.Max(d, 0.5f), -0.0875f, 0.0875f);
                h += (level + bank * d - h) * w;
                // Raised road: the paved surface sits Raise above the verge, its gravel border sloping down to it.
                h += Roads.Raise * (1f - Smooth(RoadDecals.Width * 0.5f - 0.3f, RoadDecals.EdgeWidth * 0.5f + 0.4f, d));
                // Loose gravel along the edge: a few centimetres of lumps and hollows.
                float gb = Smooth(RoadDecals.Width * 0.5f - 0.6f, RoadDecals.Width * 0.5f, d) * (1f - Smooth(RoadDecals.EdgeWidth * 0.5f, RoadDecals.EdgeWidth * 0.5f + 0.6f, d));
                h += gb * (Noise(x, z, 0.9f, 131.7f) - 0.5f) * 0.07f;
                // Ditches either side, fading out towards a road's ends and on spawn plateaus.
                // The ditch wanders in and out, widens and narrows, deepens and silts up along the road.
                float nDeep = Noise(x, z, 33f, 84.1f); DitchGeom(x, z, out float dc, out float half);
                float dd = (d - dc) / half;
                if (dd > -1f && dd < 1f)
                {
                    float k = (1f - dd * dd) * Smooth(0f, Roads.DitchEndFade, Roads.LastEndDist) * SpawnFade(x, z) * DitchHill(x, z, level);
                    float depth = Roads.DitchDepth * (0.25f + 1.1f * Smooth(0.15f, 0.75f, nDeep)) * (0.85f + 0.3f * Noise(x, z, 4f, 95.7f));
                    h -= depth * k;
                }
            }
            foreach (var (px, pz, pr, pl) in pads)
            {
                float dx = x - px, dz = z - pz;
                if (Math.Abs(dx) > pr + 8f || Math.Abs(dz) > pr + 8f) continue;
                float w = 1f - Smooth(pr, pr + 8f, (float)Math.Sqrt(dx * dx + dz * dz));
                h += (pl - h) * w;
            }
            return h;
        }

        private float SpawnFade(float x, float z)
        {
            float near = float.MaxValue;
            foreach (var s in spawns) { float dx = x - s.x, dz = z - s.z; near = Math.Min(near, dx * dx + dz * dz); }
            return Smooth(SpawnFlatRadius, SpawnFlatRadius + 30f, (float)Math.Sqrt(near));
        }

        /// <summary>The terrain without roads.</summary>
        public float BaseHeight(float x, float z) => Math.Clamp((Raw(x, z) - lo) * scale, 0f, 1.15f) * Relief;

        /// <summary>Levelled pads under buildings: radius, then an 8 m blend.</summary>
        private readonly List<(float x, float z, float r, float level)> pads = new();
        public void AddPad(float x, float z, float r, float level) => pads.Add((x, z, r, level));

        /// <summary>Trench cuts: straight runs dug TrenchDepth into the ground (following it), flat-bottomed out to
        /// TrenchFloor either side of the line, sloping back up to the surface at TrenchEdge. Where runs meet, the deeper wins.</summary>
        private readonly List<(float ax, float az, float bx, float bz, bool endA, bool endB)> cuts = new();
        public const float TrenchDepth = 1.75f, TrenchFloor = 0.75f, TrenchEdge = 2.0f;
        /// <param name="endA">a is the end of the trench line: the cut stops square there (the end wall holds it), no rounding.</param>
        public void AddCut(float ax, float az, float bx, float bz, bool endA = false, bool endB = false) => cuts.Add((ax, az, bx, bz, endA, endB));

        private float Cut(float x, float z)
        {
            float w = 0f;
            foreach (var (ax, az, bx, bz, endA, endB) in cuts)
            {
                if (x < Math.Min(ax, bx) - TrenchEdge || x > Math.Max(ax, bx) + TrenchEdge || z < Math.Min(az, bz) - TrenchEdge || z > Math.Max(az, bz) + TrenchEdge) continue;
                float dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
                float t = len2 > 1e-6f ? ((x - ax) * dx + (z - az) * dz) / len2 : 0f;
                if ((endA && t < 0f) || (endB && t > 1f)) continue;
                t = Math.Clamp(t, 0f, 1f);
                float ex = x - (ax + dx * t), ez = z - (az + dz * t);
                w = Math.Max(w, 1f - Smooth(TrenchFloor, TrenchEdge, (float)Math.Sqrt(ex * ex + ez * ez)));
            }
            return w * TrenchDepth;
        }

        /// <summary>Roads levelled into the terrain (null: none).</summary>
        public Roads Roads;
        /// <summary>Paths, creeks and streams (null: none).</summary>
        public Ways Ways;

        /// <summary>Unscaled height, roughly 0..1.</summary>
        private float Raw(float x, float z)
        {
            float u = x / FeatureSize + ox, v = z / FeatureSize + oz;

            // Domain warp gives the hills less regular, more natural outlines.
            float wx = Fbm(u * 0.5f + 3.1f, v * 0.5f - 1.7f, 2) * 0.25f;
            float wz = Fbm(u * 0.5f - 5.3f, v * 0.5f + 2.9f, 2) * 0.25f;
            float uu = u + wx, vv = v + wz;

            // Rolling base, plus ridged hills where a low-frequency mask allows them.
            float rolling = Fbm(uu, vv, 4) * 0.5f + 0.5f;                      // 0..1
            float ridges = Ridged(u * 0.9f + wx * 0.5f + 7.7f, v * 0.9f + wz * 0.5f - 4.4f, 3); // 0..1, less warped: no streaks
            float mask = Smooth(0.45f, 0.75f, Fbm(u * 0.35f + 11f, v * 0.35f + 13f, 2) * 0.5f + 0.5f);
            float h = rolling * 0.65f + ridges * mask * 0.55f;

            // Spawn plateaus: blend towards the gentle low-frequency height around each spawn point.
            if (spawns.Length > 0)
            {
                float w = 0f;
                foreach (var s in spawns)
                {
                    float dx = x - s.x, dz = z - s.z;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    w = Math.Max(w, 1f - Smooth(SpawnFlatRadius, SpawnBlendRadius, d));
                }
                if (w > 0f)
                {
                    // Target: the lowest octave of the terrain itself, so the plateau sits at about the surrounding level.
                    float flat = (Fbm(uu, vv, 1) * 0.5f + 0.5f) * 0.65f + 0.55f * 0.25f * mask;
                    h = h + (flat - h) * w;
                }
            }
            return h;
        }

        // ------------------------------------------------------------------ noise

        /// <summary>Forest cover 0..1 at a world point: large soft patches, independent of the hills.</summary>
        public float Forest(float x, float z) => Fbm(x / 380f + 913.1f, z / 380f - 517.3f, 3) * 0.5f + 0.5f;

        /// <summary>Plain 0..1 noise at a world point and scale, for small variation (tree size, ground mix).</summary>
        public float Noise(float x, float z, float scale, float shift) => Fbm(x / scale + shift, z / scale - shift * 0.7f, 2) * 0.5f + 0.5f;

        private float Fbm(float x, float y, int octaves)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += Perlin(x, y) * amp;
                norm += amp;
                amp *= 0.5f; x *= 2.03f; y *= 2.03f;
            }
            return sum / norm; // about -1..1
        }

        private float Ridged(float x, float y, int octaves)
        {
            float sum = 0f, amp = 1f, norm = 0f, prev = 1f;
            for (int i = 0; i < octaves; i++)
            {
                float n = 1f - Math.Abs(Perlin(x, y));
                n *= n;
                sum += n * amp * prev;
                norm += amp;
                prev = n;
                amp *= 0.5f; x *= 2.07f; y *= 2.07f;
            }
            return sum / norm;
        }

        private float Perlin(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float xf = x - xi, yf = y - yi;
            xi &= 255; yi &= 255;
            float u = Fade(xf), v = Fade(yf);
            int aa = perm[perm[xi] + yi], ab = perm[perm[xi] + yi + 1], ba = perm[perm[xi + 1] + yi], bb = perm[perm[xi + 1] + yi + 1];
            float x1 = Lerp(Grad(aa, xf, yf), Grad(ba, xf - 1, yf), u);
            float x2 = Lerp(Grad(ab, xf, yf - 1), Grad(bb, xf - 1, yf - 1), u);
            return Lerp(x1, x2, v) * 1.4f;
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static float Smooth(float e0, float e1, float x)
        {
            float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
        private static float Grad(int hash, float x, float y)
        {
            switch (hash & 7)
            {
                case 0: return x + y;
                case 1: return -x + y;
                case 2: return x - y;
                case 3: return -x - y;
                case 4: return x;
                case 5: return -x;
                case 6: return y;
                default: return -y;
            }
        }
    }
}
