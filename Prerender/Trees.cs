using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Prerender.Cards;
using Geo = Prerender.Road.RoadProps.Geo;
using Img = Prerender.Cards.CardPack.Img;

namespace Prerender.Trees
{
    // Offline generator for the map's own trees and bushes (German species), not compiled into any mod.
    // Each species: a twig atlas built from CC0 leaf scans (leaves laid along small stems), a grown branch skeleton
    // filling a species-shaped crown, bark tubes (root flare on the trunk), and leaf cards on the outer twigs; three
    // levels of detail. Output: <Name>_LOD0..2.obj + <Name>.mtl, <Sp>Bark(.png,_n,_m), <Sp>Leaf(.png RGBA,_n,_m), Trees.txt.
    // Run: dotnet run -c Release -- <out folder> trees <AssetSource\Vegetation folder> [preview folder]
    internal static class TreeGen
    {
        sealed class Species
        {
            public string Name, Bark, Leaf;
            public bool Bush;
            public float Height, TrunkR, CrownBase, Width, StemTop;   // CrownBase, StemTop: shares of Height
            public int Limbs;                                        // trees: limbs off the stem; bushes: stems from the ground
            public float LimbAngle, LimbRatio, Rise, Gnarl, Droop, Flare;
            public float BranchSpacing, TwigSpacing, TwigLen, CardSize, CardSpacing;
            public float LeafLen, BarkTex = 1.4f;
            public Func<float, float> Envelope;                       // crown radius share at crown height share t
            public Vector3 LeafTint = Vector3.One;
            public float Smooth = 0.35f;
            // Conifers: limbs in whorls up a stem that runs to the tip; needle sprays painted into the atlas, no leaf set.
            public bool Conifer, Pine;                               // Pine: tufts of long needles at the shoot ends
            public float Whorl = 0.6f, WhorlSkip, NeedleLen;          // whorl spacing (m), share of whorls missing, needle length (m)
            public int WhorlN = 5;
            public float LimbDown = 0f;                              // extra downward start angle of the lowest limbs (degrees)
            public (float r, float g, float b) NeedleCol = (0.15f, 0.22f, 0.1f), NewCol = (0.3f, 0.4f, 0.17f);
            public Species Scaled(string name, float s)
            {
                var c = (Species)MemberwiseClone();
                c.Name = name; c.Height *= s; c.Width *= s; c.TrunkR *= MathF.Pow(s, 1.35f);
                c.BranchSpacing *= MathF.Sqrt(s); c.TwigLen *= MathF.Sqrt(s);
                c.Limbs = Math.Max(3, (int)MathF.Round(Limbs * (0.55f + 0.45f * s)));
                if (Pine) c.CrownBase = 0.15f + (CrownBase - 0.15f) * s * s; // young pines are green to the ground
                if (Conifer) { float q = MathF.Sqrt(s); c.Whorl *= q; c.CardSize *= q; c.CardSpacing *= q; c.TwigSpacing *= Pine ? 1f : q; c.TwigLen *= q; }
                return c;
            }
        }

        static float Ellipse(float t, float centre, float half, float pow = 2f) => MathF.Sqrt(MathF.Max(0f, 1f - MathF.Pow(MathF.Abs(t - centre) / half, pow)));

        static readonly Species Oak = new()
        {
            Name = "Oak", Bark = "Bark001", Leaf = "LeafSet016", Height = 17f, TrunkR = 0.42f, CrownBase = 0.22f, Width = 16f, StemTop = 0.6f,
            Limbs = 9, LimbAngle = 58f, LimbRatio = 0.55f, Rise = 0.12f, Gnarl = 0.28f, Droop = 0.05f, Flare = 0.45f,
            BranchSpacing = 0.75f, TwigSpacing = 0.42f, TwigLen = 1.1f, CardSize = 0.78f, CardSpacing = 0.34f, LeafLen = 0.10f, BarkTex = 1.5f,
            Envelope = t => Ellipse(t, 0.38f, 0.72f, 2.4f), LeafTint = new Vector3(0.92f, 0.95f, 0.85f),
        };
        static readonly Species Beech = new()
        {
            Name = "Beech", Bark = "Bark005", Leaf = "LeafSet014", Height = 24f, TrunkR = 0.36f, CrownBase = 0.34f, Width = 13f, StemTop = 0.86f,
            Limbs = 12, LimbAngle = 42f, LimbRatio = 0.45f, Rise = 0.30f, Gnarl = 0.18f, Droop = 0.12f, Flare = 0.35f,
            BranchSpacing = 0.7f, TwigSpacing = 0.38f, TwigLen = 1.0f, CardSize = 0.72f, CardSpacing = 0.3f, LeafLen = 0.08f, BarkTex = 2.0f,
            Envelope = t => Ellipse(t, 0.42f, 0.62f), LeafTint = new Vector3(0.88f, 0.95f, 0.8f),
        };
        static readonly Species Lime = new()
        {
            Name = "Lime", Bark = "Bark006", Leaf = "LeafSet024", Height = 20f, TrunkR = 0.4f, CrownBase = 0.24f, Width = 12f, StemTop = 0.84f,
            Limbs = 13, LimbAngle = 50f, LimbRatio = 0.42f, Rise = 0.18f, Gnarl = 0.25f, Droop = 0.3f, Flare = 0.4f,
            BranchSpacing = 0.65f, TwigSpacing = 0.36f, TwigLen = 1.0f, CardSize = 0.74f, CardSpacing = 0.3f, LeafLen = 0.09f, BarkTex = 1.4f,
            Envelope = t => Ellipse(t, 0.32f, 0.7f) * (1f - 0.35f * t), LeafTint = new Vector3(0.85f, 0.92f, 0.78f),
        };
        static readonly Species Hazel = new()
        {
            Name = "Hazel", Bark = "Bark005", Leaf = "LeafSet005", Bush = true, Height = 4.6f, TrunkR = 0.045f, CrownBase = 0.12f, Width = 4.4f,
            Limbs = 8, LimbAngle = 24f, LimbRatio = 1f, Rise = 0.22f, Gnarl = 0.22f, Droop = 0.35f, Flare = 0f,
            BranchSpacing = 0.45f, TwigSpacing = 0.3f, TwigLen = 0.65f, CardSize = 0.58f, CardSpacing = 0.26f, LeafLen = 0.11f, BarkTex = 0.8f,
            Envelope = t => Ellipse(t, 0.55f, 0.75f), LeafTint = new Vector3(0.9f, 0.95f, 0.85f),
        };
        static readonly Species Blackthorn = new()
        {
            Name = "Blackthorn", Bark = "Bark014", Leaf = "LeafSet003", Bush = true, Height = 2.8f, TrunkR = 0.035f, CrownBase = 0.08f, Width = 3.4f,
            Limbs = 10, LimbAngle = 38f, LimbRatio = 1f, Rise = 0.08f, Gnarl = 0.4f, Droop = 0.1f, Flare = 0f,
            BranchSpacing = 0.3f, TwigSpacing = 0.22f, TwigLen = 0.5f, CardSize = 0.44f, CardSpacing = 0.2f, LeafLen = 0.045f, BarkTex = 0.7f,
            Envelope = t => Ellipse(t, 0.45f, 0.62f), LeafTint = new Vector3(0.82f, 0.9f, 0.78f),
        };
        static readonly Species Privet = new()
        {
            Name = "Privet", Bark = "Bark014", Leaf = "LeafSet002", Bush = true, Height = 2.3f, TrunkR = 0.03f, CrownBase = 0.1f, Width = 2.6f,
            Limbs = 11, LimbAngle = 28f, LimbRatio = 1f, Rise = 0.25f, Gnarl = 0.3f, Droop = 0.05f, Flare = 0f,
            BranchSpacing = 0.26f, TwigSpacing = 0.2f, TwigLen = 0.42f, CardSize = 0.4f, CardSpacing = 0.18f, LeafLen = 0.05f, BarkTex = 0.7f,
            Envelope = t => Ellipse(t, 0.5f, 0.62f, 2.6f), LeafTint = new Vector3(0.85f, 0.9f, 0.8f), Smooth = 0.5f,
        };

        // Norway spruce: a narrow cone to the ground, limbs sweeping down and turning up at the tips, combs of shoots hanging.
        static readonly Species Spruce = new()
        {
            Name = "Spruce", Bark = "Bark014", Conifer = true, Height = 27f, TrunkR = 0.36f, CrownBase = 0.07f, Width = 7.4f, StemTop = 1f,
            Whorl = 0.62f, WhorlN = 5, LimbAngle = 84f, LimbDown = 22f, LimbRatio = 0.2f, Rise = 0.32f, Gnarl = 0.1f, Droop = 0.55f, Flare = 0.4f,
            TwigSpacing = 0.3f, TwigLen = 0.85f, CardSize = 0.95f, CardSpacing = 0.42f, NeedleLen = 0.02f, BarkTex = 1.4f,
            Envelope = t => MathF.Pow(1f - t, 0.92f) * MathF.Min(1f, 0.82f + t * 2.5f), Smooth = 0.3f,
            NeedleCol = (0.11f, 0.17f, 0.08f), NewCol = (0.2f, 0.3f, 0.12f),
        };
        // Scots pine: a long bare stem, a high, flat, open crown of crooked limbs with brushes of long needles at the ends.
        static readonly Species Pine = new()
        {
            Name = "Pine", Bark = "PineBark", Conifer = true, Pine = true, Height = 23f, TrunkR = 0.33f, CrownBase = 0.56f, Width = 9.5f, StemTop = 0.9f,
            Whorl = 0.75f, WhorlN = 5, WhorlSkip = 0.2f, LimbAngle = 72f, LimbRatio = 0.42f, Rise = 0.22f, Gnarl = 0.3f, Droop = 0.08f, Flare = 0.3f,
            TwigSpacing = 0.2f, TwigLen = 0.7f, CardSize = 0.95f, CardSpacing = 0.2f, NeedleLen = 0.055f, BarkTex = 1.6f,
            Envelope = t => Ellipse(t, 0.5f, 0.62f, 2.2f), Smooth = 0.3f,
            NeedleCol = (0.2f, 0.27f, 0.13f), NewCol = (0.3f, 0.38f, 0.18f),
        };

        // ------------------------------------------------------------------ skeleton

        sealed class Branch
        {
            public List<Vector3> P = new(); public List<float> R = new(); public int Level; public float Len;
            public Vector3 Tangent(int i) => Vector3.Normalize(P[Math.Min(P.Count - 1, i + 1)] - P[Math.Max(0, i - 1)]);
        }

        sealed class Tree
        {
            public Species S; public List<Branch> Branches = new(); public List<(Vector3 p, Vector3 up, Vector3 side, float size, int cell)> Cards = new();
            public float CrownBottom, CrownCentreY;
        }

        static Vector3 RandUnit(Random r)
        {
            while (true)
            {
                var v = new Vector3((float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1);
                float l = v.LengthSquared(); if (l > 0.01f && l <= 1f) return v / MathF.Sqrt(l);
            }
        }

        static float Rnd(Random r, float a, float b) => a + (b - a) * (float)r.NextDouble();

        /// <summary>How far outside the crown a point is (≤ 0 inside), in shares of the allowed radius.</summary>
        static float Outside(Tree t, Vector3 p)
        {
            var s = t.S;
            float top = s.Height;
            if (p.Y > top) return (p.Y - top) / (s.Height * 0.1f) + 0.01f;
            float u = (p.Y - t.CrownBottom) / (top - t.CrownBottom);
            float allowed = s.Width * 0.5f * s.Envelope(Math.Clamp(u, 0f, 1f)) + 0.05f;
            if (u < 0f) allowed *= MathF.Max(0f, 1f + u * 3f);
            float d = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
            return d / MathF.Max(0.05f, allowed) - 1f;
        }

        static Branch Grow(Tree t, Vector3 start, Vector3 dir, float r0, float rTip, float maxLen, int level, float step, Random rng, bool clip)
        {
            var s = t.S;
            var b = new Branch { Level = level };
            Vector3 p = start, d = Vector3.Normalize(dir), wander = RandUnit(rng);
            b.P.Add(p);
            float len = 0f;
            while (len < maxLen - 1e-3f)
            {
                float st = MathF.Min(step, maxLen - len);
                wander = Vector3.Normalize(wander + RandUnit(rng) * 0.6f);
                float k = len / MathF.Max(0.01f, maxLen);
                float rise = level == 0 ? 0.6f : level == 1 ? s.Rise : s.Rise * 0.5f;
                float droop = level >= 2 ? s.Droop * k : level == 1 ? s.Droop * 0.3f * k : 0f;
                float gnarl = level == 0 ? s.Gnarl * 0.25f : s.Gnarl;
                d = Vector3.Normalize(d + (Vector3.UnitY * (rise - droop) + wander * gnarl) * st);
                p += d * st; len += st;
                b.P.Add(p);
                if (clip && Outside(t, p) > 0.02f) break;
            }
            b.Len = len;
            int n = b.P.Count;
            for (int i = 0; i < n; i++) { float u = n > 1 ? i / (float)(n - 1) : 0f; b.R.Add(r0 + (rTip - r0) * MathF.Pow(u, 0.9f)); }
            return b;
        }

        static float RadiusAt(Branch b, int i) => b.R[Math.Clamp(i, 0, b.R.Count - 1)];

        /// <summary>Perpendicular frame of a tangent.</summary>
        static (Vector3 n, Vector3 b) Frame(Vector3 t)
        {
            var n = MathF.Abs(t.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(t, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(t, Vector3.UnitX));
            return (n, Vector3.Cross(t, n));
        }

        static Tree Build(Species s, int seed)
        {
            var rng = new Random(seed);
            var t = new Tree { S = s, CrownBottom = s.Height * s.CrownBase };
            t.CrownCentreY = t.CrownBottom + (s.Height - t.CrownBottom) * 0.45f;
            const float Golden = 2.39996f;
            if (s.Conifer) { Conifer(t, rng); return t; }
            var limbs = new List<Branch>();
            if (!s.Bush)
            {
                var stem = Grow(t, new Vector3(0, -0.5f, 0), new Vector3(Rnd(rng, -0.04f, 0.04f), 1, Rnd(rng, -0.04f, 0.04f)), s.TrunkR, s.TrunkR * 0.32f, s.Height * s.StemTop + 0.5f, 0, 0.45f, rng, false);
                t.Branches.Add(stem);
                float az = Rnd(rng, 0, MathF.Tau);
                int first = stem.P.FindIndex(q => q.Y >= t.CrownBottom); if (first < 0) first = stem.P.Count - 1;
                for (int k = 0; k < s.Limbs; k++)
                {
                    float f = s.Limbs == 1 ? 1f : k / (float)(s.Limbs - 1);
                    int i = Math.Clamp(first + (int)MathF.Round(f * (stem.P.Count - 1 - first) + Rnd(rng, -0.6f, 0.6f)), first, stem.P.Count - 1);
                    az += Golden + Rnd(rng, -0.35f, 0.35f);
                    var outDir = new Vector3(MathF.Cos(az), 0, MathF.Sin(az));
                    float ang = (s.LimbAngle + Rnd(rng, -10f, 10f)) * (1f - 0.55f * f * f) * MathF.PI / 180f; // the top limbs stand up as leaders
                    var dir = Vector3.UnitY * MathF.Cos(ang) + outDir * MathF.Sin(ang);
                    float r0 = MathF.Max(0.02f, RadiusAt(stem, i) * s.LimbRatio * Rnd(rng, 0.8f, 1.05f));
                    float maxLen = (s.Width * 0.62f + (s.Height - stem.P[i].Y) * 0.35f) * Rnd(rng, 0.85f, 1.1f);
                    var limb = Grow(t, stem.P[i] + outDir * RadiusAt(stem, i) * 0.3f, dir, r0, 0.012f, maxLen, 1, 0.4f, rng, true);
                    if (limb.P.Count > 2) { t.Branches.Add(limb); limbs.Add(limb); }
                }
            }
            else
            {
                float az = Rnd(rng, 0, MathF.Tau);
                for (int k = 0; k < s.Limbs; k++)
                {
                    az += Golden + Rnd(rng, -0.4f, 0.4f);
                    var outDir = new Vector3(MathF.Cos(az), 0, MathF.Sin(az));
                    float ang = (s.LimbAngle * Rnd(rng, 0.4f, 1.25f)) * MathF.PI / 180f;
                    var dir = Vector3.UnitY * MathF.Cos(ang) + outDir * MathF.Sin(ang);
                    var basePt = outDir * Rnd(rng, 0.02f, 0.18f) + new Vector3(0, -0.15f, 0);
                    var limb = Grow(t, basePt, dir, s.TrunkR * Rnd(rng, 0.6f, 1.1f), 0.006f, s.Height * Rnd(rng, 0.85f, 1.25f), 1, 0.25f, rng, true);
                    if (limb.P.Count > 2) { t.Branches.Add(limb); limbs.Add(limb); }
                }
            }

            // Branches off the limbs, twigs off the branches; leaf cards along the twigs.
            var level2 = new List<Branch>();
            foreach (var limb in limbs)
                Children(t, limb, 2, s.BranchSpacing, s.Bush ? 0.15f : 0.22f, rng, level2);
            var level3 = new List<Branch>();
            foreach (var br in level2) Children(t, br, 3, s.TwigSpacing, 0.25f, rng, level3);
            // Limbs' own outer ends carry twigs too, so the crown has no bald tips.
            foreach (var limb in limbs) Children(t, limb, 3, s.TwigSpacing * 1.2f, 0.55f, rng, level3);
            // Outer parts of the branches carry a second ring of twigs, so the crown surface is closed.
            foreach (var br in level2) Children(t, br, 3, s.TwigSpacing * 1.3f, 0.5f, rng, level3);
            t.Branches.AddRange(level2); t.Branches.AddRange(level3);

            var centre = new Vector3(0, t.CrownCentreY, 0);
            foreach (var tw in level3)
            {
                for (float a = Rnd(rng, 0.05f, 0.3f) * s.CardSpacing; a <= tw.Len + 1e-3f; a += s.CardSpacing * Rnd(rng, 0.8f, 1.2f))
                {
                    int i = Math.Clamp((int)MathF.Round(a / tw.Len * (tw.P.Count - 1)), 0, tw.P.Count - 1);
                    var p = tw.P[i];
                    var outward = p - centre; outward.Y *= 0.6f; outward = outward.LengthSquared() > 1e-4f ? Vector3.Normalize(outward) : Vector3.UnitY;
                    var up = Vector3.Normalize(tw.Tangent(i) * 0.7f + outward * 0.55f + Vector3.UnitY * 0.25f + RandUnit(rng) * 0.35f);
                    var side = Vector3.Cross(up, outward);
                    if (side.LengthSquared() < 1e-4f) side = Frame(up).n;
                    side = Vector3.Normalize(side);
                    float roll = Rnd(rng, -0.7f, 0.7f);
                    side = Vector3.Normalize(Vector3.Transform(side, Quaternion.CreateFromAxisAngle(up, roll)));
                    t.Cards.Add((p, up, side, s.CardSize * Rnd(rng, 1.0f, 1.4f), rng.Next(4)));
                }
            }
            return t;
        }

        /// <summary>Conifer: a stem to the tip, whorls of limbs up it (length from the crown envelope), shoots off the limbs
        /// drawn on the needle cards, cards along the shoots and the limbs' outer parts.</summary>
        static void Conifer(Tree t, Random rng)
        {
            var s = t.S;
            var stem = Grow(t, new Vector3(0, -0.5f, 0), new Vector3(Rnd(rng, -0.02f, 0.02f), 1, Rnd(rng, -0.02f, 0.02f)), s.TrunkR, s.Pine ? s.TrunkR * 0.3f : 0.02f, s.Height * s.StemTop + 0.5f, 0, 0.45f, rng, false);
            t.Branches.Add(stem);
            var limbs = new List<Branch>();
            float top = stem.P[^1].Y;
            int whorl = 0;
            for (float y = t.CrownBottom + Rnd(rng, 0f, s.Whorl); y < s.Height - 0.25f; y += s.Whorl * Rnd(rng, 0.85f, 1.15f), whorl++)
            {
                if (rng.NextDouble() < s.WhorlSkip) continue;
                int i = stem.P.FindIndex(q => q.Y >= y);
                if (i < 0) i = stem.P.Count - 1;
                float u = Math.Clamp((y - t.CrownBottom) / (s.Height - t.CrownBottom), 0f, 1f);
                float reach = s.Width * 0.5f * s.Envelope(u);
                if (reach < 0.15f) continue;
                int n = Math.Max(2, s.WhorlN + rng.Next(-1, 2));
                float az = Rnd(rng, 0f, MathF.Tau);
                for (int k = 0; k < n; k++)
                {
                    float a = az + k * MathF.Tau / n + Rnd(rng, -0.35f, 0.35f);
                    var outDir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                    // Low limbs start downward (spruce), high ones rise toward the leader.
                    float ang = (s.LimbAngle + s.LimbDown * (1f - u) * (1f - u) - 30f * u * u + Rnd(rng, -8f, 8f)) * MathF.PI / 180f;
                    var dir = Vector3.UnitY * MathF.Cos(ang) + outDir * MathF.Sin(ang);
                    float r0 = MathF.Max(0.012f, RadiusAt(stem, i) * s.LimbRatio * Rnd(rng, 0.75f, 1.05f));
                    float len = reach * Rnd(rng, 0.85f, 1.12f) / MathF.Max(0.6f, MathF.Sin(ang));
                    var limb = Grow(t, stem.P[i] + outDir * RadiusAt(stem, i) * 0.3f, dir, r0, 0.006f, len, 1, 0.3f, rng, true);
                    if (limb.P.Count > 2) { t.Branches.Add(limb); limbs.Add(limb); }
                }
            }
            if (s.Pine)
            {
                // The leader splits into a few rising limbs: the flat top.
                for (int k = 0; k < 3; k++)
                {
                    float a = Rnd(rng, 0, MathF.Tau);
                    var dir = Vector3.Normalize(new Vector3(MathF.Cos(a) * 0.6f, 1f, MathF.Sin(a) * 0.6f));
                    var limb = Grow(t, stem.P[^1], dir, stem.R[^1] * 0.8f, 0.008f, s.Height - top + 1.5f, 1, 0.3f, rng, true);
                    if (limb.P.Count > 2) { t.Branches.Add(limb); limbs.Add(limb); }
                }
            }
            // Shoots off the limbs (pine: only on the outer half, where the needles are).
            var shoots = new List<Branch>();
            foreach (var limb in limbs) Children(t, limb, 3, s.TwigSpacing, s.Pine ? 0.3f : 0.08f, rng, shoots);
            t.Branches.AddRange(shoots);
            var centre = new Vector3(0, t.CrownCentreY, 0);
            void Cards(Branch tw, float from)
            {
                for (float a = tw.Len * from + Rnd(rng, 0.05f, 0.4f) * s.CardSpacing; a <= tw.Len + 1e-3f; a += s.CardSpacing * Rnd(rng, 0.8f, 1.2f))
                {
                    int i = Math.Clamp((int)MathF.Round(a / MathF.Max(0.01f, tw.Len) * (tw.P.Count - 1)), 0, tw.P.Count - 1);
                    var p = tw.P[i];
                    var outward = p - centre; outward.Y = 0f; outward = outward.LengthSquared() > 1e-4f ? Vector3.Normalize(outward) : Vector3.UnitX;
                    // Needle sprays lie roughly flat along their shoot (spruce combs hang a little), facing up and out.
                    var up = Vector3.Normalize(tw.Tangent(i) * 0.85f + outward * 0.25f + RandUnit(rng) * 0.25f);
                    var side = Vector3.Cross(up, Vector3.UnitY);
                    if (side.LengthSquared() < 1e-4f) side = Frame(up).n;
                    side = Vector3.Normalize(side);
                    float roll = Rnd(rng, -0.5f, 0.5f) + (s.Pine ? 0f : 0.35f);
                    side = Vector3.Normalize(Vector3.Transform(side, Quaternion.CreateFromAxisAngle(up, roll)));
                    t.Cards.Add((p, up, side, s.CardSize * Rnd(rng, 0.9f, 1.25f), rng.Next(4)));
                }
            }
            foreach (var sh in shoots) Cards(sh, 0f);
            foreach (var limb in limbs) Cards(limb, s.Pine ? 0.5f : 0.2f);
        }

        static void Children(Tree t, Branch parent, int level, float spacing, float from, Random rng, List<Branch> into)
        {
            var s = t.S;
            const float Golden = 2.39996f;
            float az = Rnd(rng, 0, MathF.Tau);
            float total = parent.Len;
            for (float a = total * from + Rnd(rng, 0f, spacing); a < total - spacing * 0.3f; a += spacing * Rnd(rng, 0.7f, 1.3f))
            {
                int i = Math.Clamp((int)MathF.Round(a / total * (parent.P.Count - 1)), 1, parent.P.Count - 1);
                var tan = parent.Tangent(i);
                var (fn, fb) = Frame(tan);
                az += Golden + Rnd(rng, -0.4f, 0.4f);
                var perp = fn * MathF.Cos(az) + fb * MathF.Sin(az);
                // Keep side shoots from pointing straight down.
                if (perp.Y < -0.5f) perp = Vector3.Normalize(perp + Vector3.UnitY * 0.8f);
                float ang = (level == 2 ? Rnd(rng, 38f, 62f) : Rnd(rng, 30f, 55f)) * MathF.PI / 180f;
                var dir = tan * MathF.Cos(ang) + perp * MathF.Sin(ang);
                float remaining = total - a;
                float maxLen = level == 2 ? MathF.Min(remaining * 0.75f + 0.6f, s.Bush ? 1.6f : s.Width * 0.3f) * Rnd(rng, 0.6f, 1.05f) : s.TwigLen * Rnd(rng, 0.6f, 1.2f);
                float r0 = level == 2 ? MathF.Max(0.012f, RadiusAt(parent, i) * 0.55f) : MathF.Min(0.014f, RadiusAt(parent, i) * 0.6f);
                var c = Grow(t, parent.P[i], dir, r0, level == 2 ? 0.01f : 0.004f, maxLen, level, level == 2 ? 0.3f : 0.18f, rng, true);
                if (c.P.Count >= 2 && c.Len > 0.1f) into.Add(c);
            }
        }

        // ------------------------------------------------------------------ meshes

        static void Tube(Geo g, Branch b, int sides, float barkTex, Func<int, float, float> wob)
        {
            int n = b.P.Count; if (n < 2 || sides < 3) return;
            var T = new Vector3[n]; for (int i = 0; i < n; i++) T[i] = b.Tangent(i);
            var N = new Vector3[n]; var B = new Vector3[n];
            N[0] = Frame(T[0]).n;
            for (int i = 1; i < n; i++)
            {
                var ax = Vector3.Cross(T[i - 1], T[i]);
                var nn = N[i - 1];
                if (ax.LengthSquared() > 1e-10f)
                {
                    float ang = MathF.Acos(Math.Clamp(Vector3.Dot(T[i - 1], T[i]), -1f, 1f));
                    nn = Vector3.Transform(nn, Quaternion.CreateFromAxisAngle(Vector3.Normalize(ax), ang));
                }
                N[i] = Vector3.Normalize(nn - T[i] * Vector3.Dot(nn, T[i]));
            }
            for (int i = 0; i < n; i++) B[i] = Vector3.Cross(T[i], N[i]);
            float along = 0f;
            float reps = MathF.Max(1f, MathF.Round(MathF.Tau * b.R[0] / barkTex));
            int b0 = g.P.Count, row = sides + 1;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) along += Vector3.Distance(b.P[i], b.P[i - 1]);
                for (int k = 0; k <= sides; k++)
                {
                    float a = k * MathF.Tau / sides;
                    var d = N[i] * MathF.Cos(a) + B[i] * MathF.Sin(a);
                    float m = wob != null ? wob(i, a) : 1f;
                    g.V(b.P[i] + d * b.R[i] * m, d, new Vector2(k / (float)sides * reps, along / barkTex));
                }
            }
            for (int i = 0; i + 1 < n; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = b0 + i * row + k, bb = a + 1, c = a + row, d = c + 1;
                    var nrm = g.N[a] + g.N[bb] + g.N[c] + g.N[d];
                    if (nrm.LengthSquared() < 1e-8f) nrm = N[i];
                    g.Tri(a, c, d, Vector3.Normalize(nrm)); g.Tri(a, d, bb, Vector3.Normalize(nrm));
                }
        }

        static void Card(Geo g, Vector3 p, Vector3 up, Vector3 side, float size, int cell, Vector3 centre)
        {
            var face = Vector3.Normalize(Vector3.Cross(side, up));
            if (Vector3.Dot(face, p - centre) < 0) face = -face;
            float u0 = (cell % 2) * 0.5f, v0 = 0.5f * (1 - cell / 2);
            Vector3 bl = p - side * size * 0.5f, br = p + side * size * 0.5f, tl = bl + up * size, tr = br + up * size;
            Vector3 mb = p + face * size * 0.08f, mt = p + up * size + face * size * 0.12f; // folded along the stem: some depth
            Vector3 Nrm(Vector3 q) { var r = q - centre; r = r.LengthSquared() > 1e-4f ? Vector3.Normalize(r) : Vector3.UnitY; return Vector3.Normalize(face * 0.35f + r * 0.65f + Vector3.UnitY * 0.15f); }
            int iBl = g.V(bl, Nrm(bl), new Vector2(u0, v0)), iMb = g.V(mb, Nrm(mb), new Vector2(u0 + 0.25f, v0)), iBr = g.V(br, Nrm(br), new Vector2(u0 + 0.5f, v0));
            int iTl = g.V(tl, Nrm(tl), new Vector2(u0, v0 + 0.5f)), iMt = g.V(mt, Nrm(mt), new Vector2(u0 + 0.25f, v0 + 0.5f)), iTr = g.V(tr, Nrm(tr), new Vector2(u0 + 0.5f, v0 + 0.5f));
            g.Tri(iBl, iMb, iMt, face); g.Tri(iBl, iMt, iTl, face); g.Tri(iMb, iBr, iTr, face); g.Tri(iMb, iTr, iMt, face);
        }

        static readonly (float keep, float scale, float sidesK, float minR)[] Lods = { (1f, 1f, 1f, 0f), (0.42f, 1.45f, 0.6f, 0.02f), (0.12f, 2.5f, 0.38f, 0.07f) };

        static Geo Mesh(Tree t, int lod, int seed)
        {
            var s = t.S; var (keep, scale, sidesK, minR) = Lods[lod];
            var g = new Geo();
            g.Use("bark");
            var rng = new Random(seed * 31 + lod);
            float phase = Rnd(rng, 0, MathF.Tau);
            foreach (var b in t.Branches)
            {
                if (b.R[0] < minR) continue;
                if (b.Level >= 3) continue; // twigs: their stems are drawn on the leaf cards
                int sides = Math.Clamp((int)MathF.Round((3 + b.R[0] * 34f) * sidesK), 3, 18);
                Func<int, float, float> wob = null;
                if (b.Level == 0 && s.Flare > 0f)
                    wob = (i, a) => { float y = b.P[i].Y; float fl = s.Flare * MathF.Exp(-MathF.Max(0f, y + 0.3f) * 2.6f); return 1f + fl * (1f + 0.45f * MathF.Cos(5f * a + phase)) + 0.03f * MathF.Cos(3f * a + y * 1.3f); };
                Tube(g, b, sides, s.BarkTex, wob);
            }
            g.Use("leaf");
            var centre = new Vector3(0, t.CrownCentreY, 0);
            foreach (var c in t.Cards)
            {
                if (keep < 1f && rng.NextDouble() > keep) continue;
                Card(g, c.p, c.up, c.side, c.size * scale, c.cell, centre);
            }
            return g;
        }

        // ------------------------------------------------------------------ twig atlas

        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        static void Bilinear(Img m, float x, float y, out float r, out float gg, out float b, out float a)
        {
            r = gg = b = a = 0f;
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y); float tx = x - ix, ty = y - iy;
            for (int k = 0; k < 4; k++)
            {
                int px = ix + (k & 1), py = iy + (k >> 1);
                if (px < 0 || py < 0 || px >= m.W || py >= m.H) continue;
                float w = ((k & 1) == 1 ? tx : 1 - tx) * ((k >> 1) == 1 ? ty : 1 - ty);
                int i = py * m.W + px;
                r += m.R[i] * w; gg += m.G[i] * w; b += m.B[i] * w; a += m.A[i] * w;
            }
        }

        /// <summary>Orients a leaf so its stalk end is at the bottom of its box (the end with the narrowest rows).</summary>
        static void StalkDown(CardPack.Piece p)
        {
            float Cover(int y) { float s = 0; for (int x = 0; x < p.Col.W; x++) s += p.Col.A[y * p.Col.W + x] > 0.3f ? 1 : 0; return s; }
            int h = p.Col.H; float top = 0, bot = 0;
            for (int k = 0; k < Math.Max(2, h / 14); k++) { top += Cover(Math.Min(h - 1, 3 + k)); bot += Cover(Math.Max(0, h - 4 - k)); }
            // Narrower at the top: the stalk is up there, so turn the piece over.
            if (top < bot * 0.8f)
            {
                foreach (var m in new[] { p.Col, p.Nor })
                    for (int y = 0; y < m.H / 2; y++)
                        for (int x = 0; x < m.W; x++)
                        {
                            int a = y * m.W + x, b = (m.H - 1 - y) * m.W + (m.W - 1 - x);
                            (m.R[a], m.R[b]) = (m.R[b], m.R[a]); (m.G[a], m.G[b]) = (m.G[b], m.G[a]); (m.B[a], m.B[b]) = (m.B[b], m.B[a]); (m.A[a], m.A[b]) = (m.A[b], m.A[a]);
                        }
                for (int i = 0; i < p.Nor.R.Length; i++) { p.Nor.R[i] = 1f - p.Nor.R[i]; p.Nor.G[i] = 1f - p.Nor.G[i]; } // turned 180°: x and y flip
            }
        }

        /// <summary>Draws a piece into the atlas with its stalk at anchor, its tip toward dir (image coords, y down), length len px.</summary>
        static void Stamp(Img col, Img nor, CardPack.Piece pc, Vector2 anchor, Vector2 dir, float len, Vector3 tint, int clipX0, int clipY0, int clipW, int clipH)
        {
            dir = Vector2.Normalize(dir);
            var perp = new Vector2(-dir.Y, dir.X);               // piece x axis (right when the leaf points up)
            float scale = pc.Col.H / len;                         // piece px per atlas px
            float halfW = pc.Col.W / scale * 0.5f;
            // Bounding box of the rotated piece.
            var corners = new[] { anchor + perp * halfW, anchor - perp * halfW, anchor + perp * halfW + dir * len, anchor - perp * halfW + dir * len };
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var c in corners) { x0 = MathF.Min(x0, c.X); y0 = MathF.Min(y0, c.Y); x1 = MathF.Max(x1, c.X); y1 = MathF.Max(y1, c.Y); }
            int ix0 = Math.Max(clipX0, (int)x0), iy0 = Math.Max(clipY0, (int)y0), ix1 = Math.Min(clipX0 + clipW - 1, (int)x1 + 1), iy1 = Math.Min(clipY0 + clipH - 1, (int)y1 + 1);
            for (int y = iy0; y <= iy1; y++)
                for (int x = ix0; x <= ix1; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f) - anchor;
                    float along = Vector2.Dot(q, dir), across = Vector2.Dot(q, perp);
                    float px = pc.Col.W * 0.5f + across * scale, py = pc.Col.H - 1 - along * scale;
                    Bilinear(pc.Col, px, py, out float r, out float gg, out float b, out float a);
                    if (a <= 0.004f) continue;
                    float pr = r / MathF.Max(a, 1e-3f), pg = gg / MathF.Max(a, 1e-3f), pb = b / MathF.Max(a, 1e-3f); // un-weight edge samples
                    a = Math.Clamp(a, 0f, 1f);
                    Bilinear(pc.Nor, px, py, out float nr, out float ng, out _, out float na);
                    float nx = na > 1e-3f ? nr / na * 2f - 1f : 0f, ny = na > 1e-3f ? ng / na * 2f - 1f : 0f;
                    // Piece axes → atlas: piece x = perp, piece y-up = dir (image y-down); GL y is up in the image.
                    float ax = nx * perp.X + ny * dir.X, ayDown = nx * perp.Y + ny * dir.Y;
                    float gx = ax, gy = -ayDown;
                    int i = y * col.W + x;
                    col.R[i] = Lerp(col.R[i], pr * tint.X, a); col.G[i] = Lerp(col.G[i], pg * tint.Y, a); col.B[i] = Lerp(col.B[i], pb * tint.Z, a);
                    col.A[i] = a + col.A[i] * (1 - a);
                    nor.R[i] = Lerp(nor.R[i], gx * 0.5f + 0.5f, a); nor.G[i] = Lerp(nor.G[i], gy * 0.5f + 0.5f, a);
                }
        }

        static void StemLine(Img col, Img nor, Vector2 a, Vector2 b, float w0, float w1, (float r, float g, float b) c)
        {
            var d = b - a; float L = d.Length(); if (L < 1) return; d /= L; var perp = new Vector2(-d.Y, d.X);
            int x0 = (int)MathF.Min(a.X, b.X) - 6, x1 = (int)MathF.Max(a.X, b.X) + 6, y0 = (int)MathF.Min(a.Y, b.Y) - 6, y1 = (int)MathF.Max(a.Y, b.Y) + 6;
            for (int y = Math.Max(0, y0); y <= Math.Min(col.H - 1, y1); y++)
                for (int x = Math.Max(0, x0); x <= Math.Min(col.W - 1, x1); x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f) - a;
                    float t = Vector2.Dot(q, d); if (t < 0 || t > L) continue;
                    float hw = Lerp(w0, w1, t / L) * 0.5f, off = Vector2.Dot(q, perp);
                    float cov = Math.Clamp(hw + 0.5f - MathF.Abs(off), 0f, 1f);
                    if (cov <= 0) continue;
                    int i = y * col.W + x;
                    float sh = 0.8f + 0.2f * (1f - MathF.Abs(off) / MathF.Max(hw, 0.5f));
                    col.R[i] = Lerp(col.R[i], c.r * sh, cov); col.G[i] = Lerp(col.G[i], c.g * sh, cov); col.B[i] = Lerp(col.B[i], c.b * sh, cov);
                    col.A[i] = cov + col.A[i] * (1 - cov);
                    float nxv = Math.Clamp(off / MathF.Max(hw, 0.5f), -1f, 1f) * 0.7f;
                    nor.R[i] = Lerp(nor.R[i], perp.X * nxv * 0.5f + 0.5f, cov); nor.G[i] = Lerp(nor.G[i], -perp.Y * nxv * 0.5f + 0.5f, cov);
                }
        }

        /// <summary>Four twig cards (2 x 2) of one species: a curved stem with two side shoots, leaves alternating along all of them.</summary>
        static (Img col, Img nor) TwigAtlas(Species s, List<CardPack.Piece> leaves, int size, int seed)
        {
            var rng = new Random(seed);
            var col = new Img(size, size); var nor = new Img(size, size);
            for (int i = 0; i < nor.R.Length; i++) { nor.R[i] = 0.5f; nor.G[i] = 0.5f; nor.B[i] = 1f; }
            int cell = size / 2;
            float leafPx = s.LeafLen / s.CardSize * cell;
            var stemCol = (0.32f, 0.27f, 0.17f);
            for (int c = 0; c < 4; c++)
            {
                int cx = (c % 2) * cell, cy = (c / 2) * cell;
                // Main stem: bottom centre up to near the top, gently curved.
                var basePt = new Vector2(cx + cell * 0.5f, cy + cell - 2);
                float bend = Rnd(rng, -0.18f, 0.18f) * cell;
                var tip = new Vector2(cx + cell * 0.5f + bend, cy + cell * Rnd(rng, 0.1f, 0.18f));
                var stems = new List<(Vector2 a, Vector2 b, float w)>();
                void Curve(Vector2 a, Vector2 b, Vector2 ctl, float w)
                {
                    Vector2 prev = a;
                    for (int k = 1; k <= 8; k++)
                    {
                        float t = k / 8f; var p = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * ctl + t * t * b;
                        stems.Add((prev, p, w * (1f - 0.6f * t)));
                        prev = p;
                    }
                }
                Curve(basePt, tip, new Vector2(cx + cell * 0.5f - bend * 0.3f, cy + cell * 0.55f), MathF.Max(2.5f, cell * 0.012f));
                // Two side shoots.
                for (int k = 0; k < 4; k++)
                {
                    float t = Rnd(rng, 0.18f + 0.17f * k, 0.3f + 0.17f * k);
                    var from = stems[Math.Clamp((int)(t * stems.Count), 0, stems.Count - 1)].a;
                    float sgn = k % 2 == 0 ? 1 : -1;
                    var to = from + new Vector2(sgn * cell * Rnd(rng, 0.25f, 0.36f), -cell * Rnd(rng, 0.2f, 0.32f));
                    to.X = Math.Clamp(to.X, cx + leafPx * 0.6f, cx + cell - leafPx * 0.6f);
                    Curve(from, to, (from + to) * 0.5f + new Vector2(0, -cell * 0.04f), MathF.Max(2f, cell * 0.008f));
                }
                foreach (var st in stems) StemLine(col, nor, st.a, st.b, st.w, st.w * 0.85f, stemCol);
                // Leaves: alternating along every stem segment run, pointing up and out; one at each tip.
                var leavesHere = new List<(Vector2 at, Vector2 dir, float len)>();
                int seg = 0;
                foreach (var st in stems)
                {
                    var d = Vector2.Normalize(st.b - st.a);
                    float segLen = Vector2.Distance(st.a, st.b);
                    for (float u = Rnd(rng, 0f, 1f) * leafPx * 0.3f; u < segLen; u += leafPx * Rnd(rng, 0.22f, 0.34f))
                    {
                        seg++;
                        var at = st.a + d * u;
                        float side = seg % 2 == 0 ? 1 : -1;
                        float ang = Rnd(rng, 35f, 70f) * MathF.PI / 180f * side;
                        var ld = new Vector2(d.X * MathF.Cos(ang) - d.Y * MathF.Sin(ang), d.X * MathF.Sin(ang) + d.Y * MathF.Cos(ang));
                        leavesHere.Add((at, ld, leafPx * Rnd(rng, 0.75f, 1.1f)));
                    }
                }
                for (int si = 7; si < stems.Count; si += 8) { var st = stems[si];
                    leavesHere.Add((st.b, Vector2.Normalize(st.b - st.a), leafPx * Rnd(rng, 0.8f, 1.05f))); }
                // Shuffle so overlaps vary, then stamp.
                for (int k = leavesHere.Count - 1; k > 0; k--) { int j = rng.Next(k + 1); (leavesHere[k], leavesHere[j]) = (leavesHere[j], leavesHere[k]); }
                foreach (var (at, ld, len) in leavesHere)
                {
                    var pc = leaves[rng.Next(leaves.Count)];
                    float v = Rnd(rng, 0.82f, 1.08f);
                    var tint = s.LeafTint * v * new Vector3(Rnd(rng, 0.95f, 1.05f), 1f, Rnd(rng, 0.92f, 1.04f));
                    Stamp(col, nor, pc, at, ld, len, tint, cx, cy, cell, cell);
                }
            }
            CardPack.Bleed(col);
            return (col, nor);
        }

        /// <summary>Four needle-spray cards (2 x 2), painted needle by needle. Spruce: a shoot with a comb of side shoots, every
        /// shoot clothed in short needles all round (dark, the new growth at the tips lighter). Pine: a forked shoot bare at
        /// the base with brushes of long paired needles toward the ends.</summary>
        static (Img col, Img nor) NeedleAtlas(Species s, int size, int seed)
        {
            var rng = new Random(seed);
            var col = new Img(size, size); var nor = new Img(size, size);
            for (int i = 0; i < nor.R.Length; i++) { nor.R[i] = 0.5f; nor.G[i] = 0.5f; nor.B[i] = 1f; }
            int cell = size / 2;
            float px = cell / s.CardSize;                       // pixels per metre
            // Needles drawn a little long and thick for their card: they must still read as a mass at a few mips down.
            float needle = s.NeedleLen * px * (s.Pine ? 1.35f : 1.7f), nw = MathF.Max(1.8f, 0.0022f * px);
            var stemCol = (0.3f, 0.22f, 0.13f);
            for (int c = 0; c < 4; c++)
            {
                int cx = (c % 2) * cell, cy = (c / 2) * cell;
                float margin = needle * 1.1f + 3f;
                var shoots = new List<(Vector2 a, Vector2 b, float w, float from)>();
                var basePt = new Vector2(cx + cell * 0.5f, cy + cell - 2);
                var tip = new Vector2(cx + cell * 0.5f + Rnd(rng, -0.08f, 0.08f) * cell, cy + margin);
                void Shoot(Vector2 a, Vector2 b, float w, float from, int segs)
                {
                    var ctl = (a + b) * 0.5f + new Vector2(Rnd(rng, -0.05f, 0.05f) * cell, 0);
                    Vector2 prev = a;
                    for (int k = 1; k <= segs; k++)
                    {
                        float t = k / (float)segs; var p = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * ctl + t * t * b;
                        shoots.Add((prev, p, w * (1f - 0.5f * t), t < from ? 1f : 0f));
                        prev = p;
                    }
                }
                Shoot(basePt, tip, MathF.Max(2f, cell * 0.01f), s.Pine ? 0.35f : 0f, 10);
                // Side shoots in alternating pairs up the main shoot; each carries its own smaller side shoots (the comb), so
                // the spray reads as a mass. Pine: several forked branches, each ending in brushes.
                int side = s.Pine ? 5 : 13;
                for (int k = 0; k < side; k++)
                {
                    float t = s.Pine ? 0.25f + 0.5f * k / side + Rnd(rng, -0.04f, 0.04f) : 0.06f + 0.86f * k / side + Rnd(rng, -0.02f, 0.02f);
                    var from = basePt + (tip - basePt) * t;
                    float sgn = k % 2 == 0 ? 1 : -1;
                    float l = (s.Pine ? Rnd(rng, 0.3f, 0.44f) : Rnd(rng, 0.3f, 0.44f) * (1.15f - 0.65f * t)) * cell;
                    var dirv = Vector2.Normalize(new Vector2(sgn * 0.85f, s.Pine ? -0.8f : -0.5f));
                    var to = from + dirv * l;
                    to.X = Math.Clamp(to.X, cx + margin, cx + cell - margin); to.Y = Math.Max(to.Y, cy + margin);
                    Shoot(from, to, MathF.Max(1.5f, cell * 0.006f), s.Pine ? 0.45f : 0f, 6);
                    int subs = s.Pine ? 1 : 4;
                    for (int q = 0; q < subs; q++)
                    {
                        float tq = s.Pine ? Rnd(rng, 0.45f, 0.6f) : 0.2f + 0.65f * q / subs + Rnd(rng, -0.04f, 0.04f);
                        var f2 = from + (to - from) * tq;
                        float qs = s.Pine ? -sgn : (q % 2 == 0 ? 1 : -1);
                        var d2 = Vector2.Normalize(dirv + new Vector2(-dirv.Y, dirv.X) * qs * (s.Pine ? 0.7f : 1.1f));
                        if (d2.Y > 0.25f) d2 = Vector2.Normalize(d2 + new Vector2(0, -0.6f));
                        float l2 = l * (s.Pine ? Rnd(rng, 0.4f, 0.55f) : Rnd(rng, 0.22f, 0.34f) * (1.1f - 0.5f * tq));
                        var e2 = f2 + d2 * l2;
                        e2.X = Math.Clamp(e2.X, cx + margin, cx + cell - margin); e2.Y = Math.Clamp(e2.Y, cy + margin, cy + cell - margin);
                        Shoot(f2, e2, MathF.Max(1.2f, cell * 0.004f), s.Pine ? 0.3f : 0f, 4);
                    }
                }
                foreach (var st in shoots) StemLine(col, nor, st.a, st.b, st.w, st.w * 0.9f, stemCol);
                // Needles: along every shoot segment, both sides and some foreshortened ones across the front.
                var needles = new List<(Vector2 a, Vector2 b, float tipK)>();
                for (int si = 0; si < shoots.Count; si++)
                {
                    var (a, b, _, bare) = shoots[si];
                    if (bare > 0f) continue;
                    var d = Vector2.Normalize(b - a); float segLen = Vector2.Distance(a, b);
                    float tipK = (si % (s.Pine ? 6 : 6)) / 6f; // position along its own shoot: lighter new growth at the ends
                    float step = s.Pine ? nw * 0.9f : nw * 1.1f;
                    for (float u = 0; u < segLen; u += step)
                    {
                        var at = a + d * u;
                        for (int sd = -1; sd <= 1; sd += 2)
                        {
                            float ang = (s.Pine ? Rnd(rng, 12f, 40f) : Rnd(rng, 45f, 80f)) * MathF.PI / 180f * sd;
                            var nd = new Vector2(d.X * MathF.Cos(ang) - d.Y * MathF.Sin(ang), d.X * MathF.Sin(ang) + d.Y * MathF.Cos(ang));
                            float len = needle * Rnd(rng, 0.7f, 1.05f) * (rng.NextDouble() < 0.3 ? Rnd(rng, 0.35f, 0.7f) : 1f); // foreshortened
                            needles.Add((at, at + nd * len, tipK));
                        }
                    }
                }
                for (int k = needles.Count - 1; k > 0; k--) { int j = rng.Next(k + 1); (needles[k], needles[j]) = (needles[j], needles[k]); }
                foreach (var (a, b, tipK) in needles)
                {
                    float v = Rnd(rng, 0.8f, 1.15f), nk = MathF.Max(0f, tipK - 0.5f) * 1.6f;
                    var cc = (Lerp(s.NeedleCol.r, s.NewCol.r, nk) * v, Lerp(s.NeedleCol.g, s.NewCol.g, nk) * v, Lerp(s.NeedleCol.b, s.NewCol.b, nk) * v);
                    StemLine(col, nor, a, b, nw, nw * 0.55f, cc);
                }
            }
            CardPack.Bleed(col);
            return (col, nor);
        }

        static void SaveMask(Img col, float smooth, string path)
        {
            int S = col.W;
            var buf = new byte[S * S * 4];
            for (int i = 0; i < S * S; i++)
            {
                buf[i * 4 + 2] = 0;                                     // R metal
                buf[i * 4 + 1] = (byte)(255 * (0.75f + 0.25f * col.A[i])); // G occlusion: a little darker off the leaves
                buf[i * 4] = 0;                                         // B
                buf[i * 4 + 3] = (byte)(255 * smooth);                  // A smoothness
            }
            Road.RoadProps.SaveBytes(buf, S, path);
        }

        // ------------------------------------------------------------------ far card (LOD3)

        /// <summary>The last level: two crossed cards carrying pictures of the full tree from the front and the side
        /// (orthographic, cut out by rendering over black and over white). Writes <name>Card.png (+ _n, _m), returns the mesh.</summary>
        static Geo FarCard(string name, Geo lod0, List<Lit.LitMaterial> mats, Dictionary<string, int> index, string outDir)
        {
            const int S = 512;
            var (mn, mx) = lod0.Bounds();
            var centre = (mn + mx) / 2;
            // Both cards cross at the trunk (x = z = 0), so the trunk lines up in both pictures from every side.
            float reach = MathF.Max(MathF.Max(-mn.X, mx.X), MathF.Max(-mn.Z, mx.Z));
            float half = MathF.Max((mx.Y - mn.Y) * 0.5f, reach) * 1.02f;
            centre = new Vector3(0f, (mn.Y + mx.Y) * 0.5f, 0f);
            var lm = lod0.ToLit(index);
            var col = new Img(2 * S, S);
            var views = new[] { new Vector3(0, 0, 1), new Vector3(1, 0, 0) };   // image right: +x, then -z
            for (int v = 0; v < 2; v++)
            {
                var view = new Lit.LitView(views[v], 1f, centre) { Ortho = true };
                var black = Lit.LitRenderer.Render(lm, mats, view, S, S, new V(0, 0, 0), new V(0, 0, 0), half);
                var white = Lit.LitRenderer.Render(lm, mats, view, S, S, new V(1, 1, 1), new V(1, 1, 1), half);
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        var b = black.Px[y * S + x]; var w = white.Px[y * S + x];
                        float a = Math.Clamp(1f - (float)((w.X - b.X) + (w.Y - b.Y) + (w.Z - b.Z)) / 3f, 0f, 1f);
                        int i = y * col.W + v * S + x;
                        col.A[i] = a;
                        // The preview light is softer than the sun: lift a little so the far card matches the near tree.
                        float k = a > 1e-3f ? 1.15f / a : 0f;
                        col.R[i] = Math.Clamp((float)b.X * k, 0f, 1f); col.G[i] = Math.Clamp((float)b.Y * k, 0f, 1f); col.B[i] = Math.Clamp((float)b.Z * k, 0f, 1f);
                    }
            }
            CardPack.Bleed(col);
            CardPack.Save(col, Path.Combine(outDir, name + "Card.png"), true);
            var nor = new Img(2 * S, S); for (int i = 0; i < nor.R.Length; i++) { nor.R[i] = 0.5f; nor.G[i] = 0.5f; nor.B[i] = 1f; }
            CardPack.Save(nor, Path.Combine(outDir, name + "Card_n.png"), false);
            var m = new byte[2 * S * S * 4];
            for (int i = 0; i < 2 * S * S; i++) { m[i * 4 + 1] = 255; m[i * 4 + 3] = (byte)(255 * 0.2f); }
            using (var bmp = new Bitmap(2 * S, S, PixelFormat.Format32bppArgb))
            {
                var d = bmp.LockBits(new Rectangle(0, 0, 2 * S, S), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(m, 0, d.Scan0, m.Length); bmp.UnlockBits(d);
                bmp.Save(Path.Combine(outDir, name + "Card_m.png"), ImageFormat.Png);
            }

            var g = new Geo(); g.Use("card");
            float y0 = centre.Y - half, y1 = centre.Y + half;
            void Plane(Vector3 right, Vector3 face, float u0)
            {
                Vector3 c0 = new Vector3(centre.X, 0, centre.Z);
                Vector3 Nn(Vector3 side) => Vector3.Normalize(face * 0.25f + side * 0.35f + Vector3.UnitY * 0.6f);
                int a = g.V(c0 - right * half + Vector3.UnitY * y0, Nn(-right), new Vector2(u0, 0f));
                int b = g.V(c0 + right * half + Vector3.UnitY * y0, Nn(right), new Vector2(u0 + 0.5f, 0f));
                int c = g.V(c0 + right * half + Vector3.UnitY * y1, Nn(right), new Vector2(u0 + 0.5f, 1f));
                int d = g.V(c0 - right * half + Vector3.UnitY * y1, Nn(-right), new Vector2(u0, 1f));
                g.Tri(a, b, c, face); g.Tri(a, c, d, face);
            }
            Plane(Vector3.UnitX, Vector3.UnitZ, 0f);
            Plane(-Vector3.UnitZ, Vector3.UnitX, 0.5f);
            return g;
        }

        // ------------------------------------------------------------------ run

        static readonly (Species s, string name, float scale, int seed, string layer)[] Models =
        {
            (Oak, "OakMature", 1f, 11, "big"), (Oak, "OakYoung", 0.42f, 12, "small"),
            (Beech, "BeechMature", 1f, 21, "big"), (Beech, "BeechYoung", 0.4f, 22, "small"),
            (Lime, "LimeMature", 1f, 31, "big"), (Lime, "LimeYoung", 0.42f, 32, "small"),
            (Hazel, "Hazel", 1f, 41, "bush"), (Blackthorn, "Blackthorn", 1f, 51, "bush"), (Privet, "Privet", 1f, 61, "bush"),
            (Spruce, "SpruceMature", 1f, 71, "big"), (Spruce, "SpruceYoung", 0.36f, 72, "small"),
            (Pine, "PineMature", 1f, 81, "big"), (Pine, "PineYoung", 0.4f, 82, "small"),
        };

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var inv = CultureInfo.InvariantCulture;
            var info = new StringBuilder("# Generated by Prerender trees. name species layer height trunkR(1 m) crownWidth lod0/1/2 tris. Textures: ambientCG CC0 (see SOURCES.txt).\r\n");
            var done = new HashSet<string>();
            var built = new List<(string name, Species s, Geo[] lods)>();
            foreach (var (sp, name, scale, seed, layer) in Models)
            {
                if (done.Add(sp.Name))
                {
                    Road.RoadProps.TextureSet(src, sp.Bark, outDir, sp.Name + "Bark", 1024);
                    if (sp.Conifer)
                    {
                        var (nc, nn) = NeedleAtlas(sp, 1024, seed * 7);
                        CardPack.Save(nc, Path.Combine(outDir, sp.Name + "Leaf.png"), true);
                        CardPack.Save(nn, Path.Combine(outDir, sp.Name + "Leaf_n.png"), false);
                        SaveMask(nc, sp.Smooth, Path.Combine(outDir, sp.Name + "Leaf_m.png"));
                        float cov = 0; foreach (var a in nc.A) cov += a > 0.5f ? 1 : 0;
                        Console.WriteLine($"{sp.Name}: needle atlas cover {cov / nc.A.Length:P0}");
                        goto built;
                    }
                    string d = Path.Combine(src, sp.Leaf);
                    var colImg = CardPack.Load(Path.Combine(d, sp.Leaf + "_2K-PNG_Color.png"), Path.Combine(d, sp.Leaf + "_2K-PNG_Opacity.png"));
                    var norImg = CardPack.Load(Path.Combine(d, sp.Leaf + "_2K-PNG_NormalGL.png"), null);
                    var leaves = CardPack.Cut(colImg, norImg, "leaf", true, 3000);
                    foreach (var lf in leaves) StalkDown(lf);
                    var (ac, an) = TwigAtlas(sp, leaves, 1024, seed * 7);
                    CardPack.Save(ac, Path.Combine(outDir, sp.Name + "Leaf.png"), true);
                    CardPack.Save(an, Path.Combine(outDir, sp.Name + "Leaf_n.png"), false);
                    SaveMask(ac, sp.Smooth, Path.Combine(outDir, sp.Name + "Leaf_m.png"));
                    float cover = 0; foreach (var a in ac.A) cover += a > 0.5f ? 1 : 0;
                    Console.WriteLine($"{sp.Name}: {leaves.Count} leaf pieces, twig atlas cover {cover / ac.A.Length:P0}");
                built:;
                }
                var spx = scale == 1f ? sp : sp.Scaled(sp.Name, scale);
                var tree = Build(spx, seed);
                var lods = new Geo[4];
                for (int l = 0; l < 3; l++)
                {
                    lods[l] = Mesh(tree, l, seed);
                    lods[l].WriteObj(Path.Combine(outDir, $"{name}_LOD{l}.obj"), name + ".mtl");
                }
                {
                    var fm = new List<Lit.LitMaterial> { LoadMat(outDir, sp.Name + "Bark", false), LoadMat(outDir, sp.Name + "Leaf", true) };
                    lods[3] = FarCard(name, lods[0], fm, new Dictionary<string, int> { ["bark"] = 0, ["leaf"] = 1 }, outDir);
                    lods[3].WriteObj(Path.Combine(outDir, $"{name}_LOD3.obj"), name + ".mtl");
                }
                File.WriteAllText(Path.Combine(outDir, name + ".mtl"),
                    $"newmtl bark\r\nKd 1 1 1\r\nmap_Kd {sp.Name}Bark.png\r\nmap_Bump {sp.Name}Bark_n.png\r\nmap_Mask {sp.Name}Bark_m.png\r\n\r\n" +
                    $"newmtl leaf\r\nKd 1 1 1\r\nmap_Kd {sp.Name}Leaf.png\r\nmap_Bump {sp.Name}Leaf_n.png\r\nmap_Mask {sp.Name}Leaf_m.png\r\n\r\n" +
                    $"newmtl card\r\nKd 1 1 1\r\nmap_Kd {name}Card.png\r\nmap_Bump {name}Card_n.png\r\nmap_Mask {name}Card_m.png\r\n");
                var (mn, mx) = lods[0].Bounds();
                var stem = tree.Branches[0];
                int i1 = stem.P.FindIndex(q => q.Y >= 1f); float r1 = i1 >= 0 ? stem.R[i1] : stem.R[0];
                int[] tris = Array.ConvertAll(lods, g => { int n = 0; foreach (var t in g.Tris) n += t.Count / 3; return n; });
                info.AppendLine(string.Format(inv, "{0} {1} {2} {3:0.##} {4:0.###} {5:0.##} {6}/{7}/{8}/{9}", name, sp.Name, layer, mx.Y, spx.Bush ? 0f : r1, MathF.Max(mx.X - mn.X, mx.Z - mn.Z), tris[0], tris[1], tris[2], tris[3]));
                Console.WriteLine($"{name}: {mx.Y:0.0} m high, {MathF.Max(mx.X - mn.X, mx.Z - mn.Z):0.0} m wide, {tree.Branches.Count} branches, {tree.Cards.Count} cards, tris {tris[0]}/{tris[1]}/{tris[2]}");
                built.Add((name, sp, lods));
            }
            File.WriteAllText(Path.Combine(outDir, "Trees.txt"), info.ToString());
            if (preview != null) Preview(built, outDir, preview);
        }

        // ------------------------------------------------------------------ preview

        static Lit.LitMaterial LoadMat(string outDir, string map, bool leaf)
        {
            const int S = 512;
            var col = Road.RoadProps.Bytes(Road.RoadProps.Scaled(Path.Combine(outDir, map + ".png"), S));
            var nor = Road.RoadProps.Bytes(Road.RoadProps.Scaled(Path.Combine(outDir, map + "_n.png"), S));
            var msk = Road.RoadProps.Bytes(Road.RoadProps.Scaled(Path.Combine(outDir, map + "_m.png"), S));
            var m = new Lit.LitMaterial { Name = map, W = S, H = S, Colour = new Vector4[S * S], Surface = new Vector4[S * S], Occlusion = new float[S * S], Cutout = leaf, DoubleSided = leaf, KeepNormals = leaf, Translucency = leaf ? 0.35f : 0f };
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int i = ((S - 1 - y) * S + x) * 4, o = y * S + x;
                    m.Colour[o] = new Vector4(Lit.LitRenderer.Linear(col[i + 2] / 255f), Lit.LitRenderer.Linear(col[i + 1] / 255f), Lit.LitRenderer.Linear(col[i] / 255f), leaf ? col[i + 3] / 255f : 1f);
                    m.Surface[o] = new Vector4(nor[i + 2] / 127.5f - 1f, nor[i + 1] / 127.5f - 1f, msk[i + 2] / 255f, msk[i + 3] / 255f);
                    m.Occlusion[o] = msk[i + 1] / 255f;
                }
            return m;
        }

        static void Preview(List<(string name, Species s, Geo[] lods)> built, string outDir, string preview)
        {
            Directory.CreateDirectory(preview);
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("9fb3c5"), bottom = V.Hex("5b6570");
            var view = new Lit.LitView(new Vector3(-0.85f, 0.22f, -0.55f));
            foreach (var (name, s, lods) in built)
            {
                var mats = new List<Lit.LitMaterial> { LoadMat(outDir, s.Name + "Bark", false), LoadMat(outDir, s.Name + "Leaf", true) };
                var index = new Dictionary<string, int> { ["bark"] = 0, ["leaf"] = 1 };
                var (mn, mx) = lods[0].Bounds();
                cells.Add((name, $"{mx.Y:0.0} m high, {MathF.Max(mx.X - mn.X, mx.Z - mn.Z):0.0} m wide", Lit.LitRenderer.Render(lods[0].ToLit(index), mats, view, 520, 520, top, bottom)));
                if (name == "OakMature")
                {
                    mats.Add(LoadMat(outDir, name + "Card", true)); index["card"] = 2;
                    for (int l = 1; l < 4; l++) cells.Add((name + " LOD" + l, l == 3 ? "two crossed cards" : "", Lit.LitRenderer.Render(lods[l].ToLit(index), mats, view, 520, 520, top, bottom)));
                    cells.Add((name + " crown", "close", Lit.LitRenderer.Render(lods[0].ToLit(index), mats, new Lit.LitView(new Vector3(-0.8f, 0.1f, -0.6f), 4f, new Vector3(4f, 9f, 2f)), 520, 520, top, bottom)));
                    cells.Add((name + " trunk", "close", Lit.LitRenderer.Render(lods[0].ToLit(index), mats, new Lit.LitView(new Vector3(-0.8f, 0.15f, -0.6f), 5f, new Vector3(0f, 1.2f, 0f)), 520, 520, top, bottom)));
                }
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "trees.png"), "Trees and bushes (generated, ambientCG CC0 leaf and bark scans)", cells, 4);
            // The twig atlases on their own.
            var at = new List<(string, string, Image)>();
            foreach (var sp in new[] { Oak, Beech, Lime, Hazel, Blackthorn, Privet })
            {
                var m = LoadMat(outDir, sp.Name + "Leaf", true);
                at.Add((sp.Name + " twigs", "", Lit.LitRenderer.Maps(m, 260)));
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "twigs.png"), "Twig atlases", at, 3);
        }
    }
}
