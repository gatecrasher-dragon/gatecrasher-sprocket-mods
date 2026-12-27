using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Road wheel 2

        /// <summary>wheel2 (Roadwheel01): the Tiger II steel-tyred road wheel (user, with photos), to the vanilla mesh's
        /// proportions (its maps: bare steel tread, painted disc). A steel tyre band 21 mm thick with a flat contact face; the
        /// disc's edge rolls outward to a bead and back in to it (photo); sixteen bolts on their own locking plates on the
        /// flat outer face; inside them a large rounded roll outward and back, then sixteen hub bolts level with the outer set; a
        /// flanged dust cap held by eight bolts, a shouldered top with a stamped ring and a hex grease plug. The back is flat and flush with the tyre band (user: no ridge), with a shallow bearing recess.</summary>
        internal static readonly Gear.Spec Wheel2Spec = new() { Name = "Road wheel 2", Diameter = 1.000f, Width = 0.163f, Symmetry = 2 };

        internal static Gear.Mesh Wheel2() => Wheel2(240, false);

        internal const float W2Face = 0.0625f, W2Crest = 0.0785f, W2Plate = 0.004f, W2Edge = 0.452f;
        internal const float W2BoltR = 0.368f, W2HubBoltR = 0.222f;

        /// <summary>`seg`: lathe segments (a multiple of 16). `light`: far-LOD build.</summary>
        internal static Gear.Mesh Wheel2(int seg, bool light)
        {
            const float H = 0.0815f, R = 0.500f, Band = 0.479f;
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 4 : 10;

            // The back from its centre round the steel tyre band (flat contact face, square edges), then the disc's edge
            // rolling out to its bead and back onto the outer face.
            var p = Rounded(new[]
            {
                new Vector2(-0.074f, 0f), new Vector2(-0.074f, 0.082f), new Vector2(-H, 0.092f),
                new Vector2(-H, R), new Vector2(H, R), new Vector2(H, Band),
                new Vector2(0.040f, Band), new Vector2(0.040f, W2Edge),
            }, new[] { 0f, 0.004f, 0.006f, 0f, 0f, 0.003f, 0.003f, 0f }, bend);
            int es = light ? 6 : 16;
            // The edge (user, photo): the main plate stops well inside the tyre band, leaving a wide gap (user); from the
            // gap's floor it rolls up and outward to a rounded bead 12 mm proud of the face, then rolls back inward down onto
            // the face just outside the bolt plates.
            float bc = W2Edge - 0.026f;
            for (int i = 1; i <= es; i++) { double a = 0.5 * Math.PI * i / es; p.Add(new Vector2(0.040f + 0.034f * (float)Math.Sin(a), bc + 0.026f * (float)Math.Cos(a))); }
            for (int i = 1; i <= es; i++) { double a = 0.5 * Math.PI * i / es; p.Add(new Vector2(W2Face + 0.0115f * (float)Math.Cos(a), bc - 0.024f * (float)Math.Sin(a))); }
            // The pressed disc (user, cutaway photo): flat in from the bead, then a large rounded roll outward and back down
            // to the face's level, where the sixteen hub bolts sit level with the outer set (user); a groove round the cap.
            var face = Rounded(new[]
            {
                new Vector2(W2Face, bc - 0.024f), new Vector2(W2Face, 0.332f), new Vector2(W2Crest, 0.308f), new Vector2(W2Crest, 0.284f),
                new Vector2(W2Face, 0.258f), new Vector2(W2Face, 0.178f), new Vector2(0.057f, 0.170f), new Vector2(0.057f, 0.160f),
            }, new[] { 0f, 0.016f, 0.012f, 0.012f, 0.016f, 0.004f, 0.003f, 0f }, bend);
            p.AddRange(face.GetRange(1, face.Count - 1));

            // The dust cap (user: more work): a flat flange over the groove's floor held by eight small bolts; a drum wall up
            // to a rounded shoulder; a slightly crowned top with a stamped ring; a hex grease plug at its centre.
            var cap = Rounded(new[]
            {
                new Vector2(0.057f, 0.160f), new Vector2(0.057f, 0.158f), new Vector2(0.0635f, 0.158f), new Vector2(0.0635f, 0.116f),
                new Vector2(0.0650f, 0.112f), new Vector2(0.0745f, 0.106f), new Vector2(0.0755f, 0.074f), new Vector2(0.0732f, 0.070f),
                new Vector2(0.0732f, 0.063f), new Vector2(0.0758f, 0.059f), new Vector2(0.0765f, 0.022f), new Vector2(0.0765f, 0f),
            }, new[] { 0f, 0f, 0.0015f, 0.002f, 0.002f, 0.010f, 0.0015f, 0.0012f, 0.0012f, 0.0015f, 0.004f, 0f }, bend);
            p.AddRange(cap.GetRange(1, cap.Count - 1));
            Gear.Lathe(m, Clean(p), seg);

            // Sixteen locking plates on the outer face, each under its bolt; sixteen bolts round the hub flange.
            Gear.Pattern(m, 16, one => W2LockPlate(one, light));
            Gear.BoltCircle(m, 16, W2BoltR, W2Face + W2Plate, across: 0.032f, headH: 0.009f, washerR: 0.0215f, washerH: 0.002f, studR: 0.008f, studH: 0.003f);
            Gear.BoltCircle(m, 16, W2HubBoltR, W2Face, across: 0.030f, headH: 0.009f, washerR: 0.021f, washerH: 0.006f, phase: Math.PI / 16, studR: 0.008f, studH: 0.003f);
            Gear.BoltCircle(m, 8, 0.137f, 0.0635f, across: 0.016f, headH: 0.007f, washerR: 0.011f, washerH: 0.0015f, phase: Math.PI / 8, studR: 0.005f, studH: 0.002f);
            Gear.BoltCircle(m, 1, 0f, 0.0765f, across: 0.024f, headH: 0.0045f, washerR: 0.016f, washerH: 0.0005f);
            return m;
        }

        /// <summary>A bolt's locking plate on the outer face along +y: a 52 x 44 mm plate with rounded corners, 4 mm thick,
        /// its top edges rounded.</summary>
        private static void W2LockPlate(Gear.Mesh one, bool light)
        {
            float hl = 0.026f, hw = 0.022f, c = 0.009f, t = W2Plate, e = 0.0015f;
            var o = Rounded(new[]
            {
                new Vector2(W2BoltR - hl, 0f), new Vector2(W2BoltR - hl, -hw), new Vector2(W2BoltR + hl, -hw), new Vector2(W2BoltR + hl, hw),
                new Vector2(W2BoltR - hl, hw), new Vector2(W2BoltR - hl, 0f),
            }, new[] { 0f, c, c, c, c, 0f }, light ? 2 : 5);
            if (Vector2.Distance(o[0], o[^1]) < 1e-6f) o.RemoveAt(o.Count - 1);
            var ctr = new Vector2(W2BoltR, 0f);
            // Rings: the foot (sunk 2 mm into the face), the wall's top, the rounded edge in, the top.
            var rings = new List<(float Inset, float X)> { (0f, W2Face - 0.002f), (0f, W2Face + t - e) };
            for (int k = 1; k <= 3; k++) { double a = 0.5 * Math.PI * k / 3; rings.Add((e * (float)Math.Sin(a), W2Face + t - e + e * (float)Math.Sin(a))); }
            Vector3 P(int ring, int i)
            {
                var q = o[i]; var d = q - ctr; float l = d.Length();
                var s = l > 1e-6f ? q - d / l * rings[ring].Inset : q;
                return new Vector3(rings[ring].X, s.X, s.Y);
            }
            int n = o.Count;
            for (int ring = 0; ring + 1 < rings.Count; ring++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    Vector3 a = P(ring, i), b = P(ring, j), cc = P(ring + 1, j), d = P(ring + 1, i);
                    var mid = (a + b) / 2f; var outw = Vector3.Normalize(new Vector3(0f, mid.Y - ctr.X, mid.Z - ctr.Y) + new Vector3(ring >= 1 ? 1f : 0f, 0f, 0f));
                    var nrm = Vector3.Normalize(Vector3.Cross(b - a, d - a));
                    if (Vector3.Dot(nrm, outw) < 0f) nrm = -nrm;
                    one.Tri(a, b, cc, nrm, nrm, nrm, new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(cc.Y, cc.X), outw);
                    one.Tri(a, cc, d, nrm, nrm, nrm, new Vector2(a.Y, a.X), new Vector2(cc.Y, cc.X), new Vector2(d.Y, d.X), outw);
                }
            // The top: a fan from the centre.
            int lastRing = rings.Count - 1;
            var tc = new Vector3(rings[lastRing].X, ctr.X, ctr.Y);
            for (int i = 0; i < n; i++)
            {
                Vector3 a = P(lastRing, i), b = P(lastRing, (i + 1) % n);
                one.Tri(tc, a, b, Vector3.UnitX, Vector3.UnitX, Vector3.UnitX, new Vector2(tc.Y, tc.X), new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), Vector3.UnitX);
            }
        }
    }
}
