using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// M2 Bradley running gear (design\bradley.md). Metres, axle on X, +x is the wheel's outer face.
    /// </summary>
    internal static class Bradley
    {
        // Sub numbers shared by every running-gear model: 0 painted metal, 1 rubber, 2 bare steel.
        private const int Paint = 0, Rubber = 1;

        /// <summary>Road wheel: one disc of the dual pair (the game pairs and turns it). 22 in rim (Titan), 610 mm over
        /// the rubber, 140 mm wide. Disc and rim are one stamped sheet: a rolled bead at the rim's edge, a shallow
        /// trough, a rounded flange ring on the inner part of the rim, then one smooth S-bend down to the flat nut seat.
        /// 10 wheel nuts on the 6.562 in circle; a round hub cap with 6 screws on its shoulder.</summary>
        internal static readonly Gear.Spec RoadWheelSpec = new() { Name = "M2 Bradley road wheel", Diameter = 0.610f, Width = 0.140f, Symmetry = 2 };

        private const float R = 0.305f, H = 0.070f, Sheet = 0.006f, Seat = -0.037f, Bottom = Seat;   // nuts and cap sit straight on the flat cup bottom

        internal static Gear.Mesh RoadWheel() => RoadWheel(240, false);

        /// <summary>`seg`: segments around (a multiple of 30: 10 nuts, 6 screws). `light`: the far-LOD build.</summary>
        internal static Gear.Mesh RoadWheel(int seg, bool light)
        {
            var m = new Gear.Mesh();
            int sub = light ? 2 : 5;

            // Rubber: from behind the inner lip, over the rounded tread, down to the front bead.
            m.Current = Rubber;
            var tyre = new List<Vector2> { new(-0.066f, 0.272f - Drop) };
            tyre.AddRange(Gear.Arc(new Vector2(-0.066f + 0.022f, R - 0.022f), 0.022f, Math.PI, Math.PI / 2, light ? 3 : 8));
            tyre.AddRange(Gear.Arc(new Vector2(0.064f - 0.022f, R - 0.022f), 0.022f, Math.PI / 2, 0, light ? 3 : 8));
            tyre.Add(new Vector2(0.064f, 0.284f - Drop));
            Gear.Lathe(m, Clean(tyre), seg);

            // The outer face of the sheet, walking inward: bead, trough, flange ring, S-bend, flat seat.
            m.Current = Paint;
            var face = new List<Vector2>
            {
                new(0.062f, 0.287f), new(0.068f, 0.284f), new(H, 0.278f), new(H - 0.001f, 0.262f), new(H - 0.003f, 0.254f), // rim face
                new(0.064f, 0.247f), new(0.058f, 0.243f), new(0.051f, 0.245f), new(0.045f, 0.250f),  // the lip curls back toward the axle
                new(0.034f, 0.256f), new(0.018f, 0.257f), new(0.000f, 0.252f), new(-0.018f, 0.248f),  // under it, the wall rolls out to the rim
                new(-0.028f, 0.242f), new(-0.034f, 0.233f), new(-0.0365f, 0.223f), new(Bottom, 0.212f), // a tight bend into the disc
                new(Bottom, 0.194f), new(Bottom, 0.180f),
            };
            for (int i = 0; i < face.Count; i++) face[i] = Lower(face[i]);
            face.AddRange(Bump(0f));
            face.Add(new Vector2(Bottom, 0.094f));
            var front = Spline(face, sub);
            front.Add(new Vector2(Seat, 0.058f));
            Gear.Lathe(m, Clean(front), seg);

            Cover(m, Seat, Seat, seg, light);

            // The back of the sheet: the hub boss, then the flat disc.
            var back = new List<Vector2> { new(-0.068f, 0f), new(-0.068f, 0.054f), new(-0.064f, 0.060f), new(Bottom - Sheet, 0.060f) };
            // The flat back (resin ref): a plain disc, the pressed ring's hollow, out to the rounded skirt the rim makes
            // behind it, ending at the inner lip.
            var rear = new List<Vector2> { new(Bottom - Sheet, 0.094f) };
            var ring = Bump(-Sheet); ring.Reverse(); rear.AddRange(ring);
            rear.AddRange(new Vector2[]
            {
                new(Bottom - Sheet, 0.184f), new(Bottom - Sheet, 0.208f), new(-0.0445f, 0.220f), new(-0.050f, 0.228f), new(-0.060f, 0.236f),
                new(-0.069f, 0.246f), new(-H, 0.256f), new(-0.069f, 0.265f), new(-0.066f, 0.272f),
            });
            for (int i = 0; i < rear.Count; i++) rear[i] = Lower(rear[i]);
            back.AddRange(Spline(rear, sub));
            Gear.Lathe(m, Clean(back), seg);
            return m;
        }

        /// <summary>The road wheel's dust cover on a flat seat at axial `seat`: a thin flange, the drum, a shoulder with
        /// 6 screws, a rounded crown, a centre dimple; and the 10 wheel nuts on the 6.562 in circle. Shared with the idler.</summary>
        // The nuts seat at `nutSeat` (the idler's stand on its plate, round the foot of the hub the cover sits on).
        private static void Cover(Gear.Mesh m, float seat, float nutSeat, int seg, bool light)
        {
            var cap = new List<Vector2>();
            cap.AddRange(new[] { new Vector2(seat, 0.058f), new Vector2(seat + 0.005f, 0.058f), new Vector2(seat + 0.007f, 0.055f), new Vector2(seat + 0.010f, 0.052f) });
            cap.AddRange(Spline(new[] { new Vector2(seat + 0.023f, 0.052f), new Vector2(seat + 0.026f, 0.051f), new Vector2(seat + 0.027f, 0.048f) }, light ? 2 : 4));
            cap.Add(new Vector2(seat + 0.027f, 0.046f));
            cap.AddRange(Spline(new[] { new Vector2(seat + 0.028f, 0.044f), new Vector2(seat + 0.037f, 0.043f), new Vector2(seat + 0.044f, 0.036f), new Vector2(seat + 0.046f, 0.020f),
                                        new Vector2(seat + 0.046f, 0.011f), new Vector2(seat + 0.044f, 0.007f), new Vector2(seat + 0.042f, 0f) }, light ? 2 : 5));
            Gear.Lathe(m, Clean(cap), seg);
            const float ScrewAt = 0.0490f;
            Gear.Pattern(m, 6, one => Gear.Lathe(one, new List<Vector2>(Spline(new[]
                { new Vector2(seat + 0.027f, 0.0028f), new Vector2(seat + 0.0285f, 0.0026f), new Vector2(seat + 0.030f, 0.0018f), new Vector2(seat + 0.0306f, 0f) }, 3)),
                24, new Vector3(0f, ScrewAt, 0f)), Math.PI / 10);

            // Wheel nuts on the seat, 6.562 in circle.
            Gear.BoltCircle(m, 10, 0.0833f, nutSeat, across: 0.024f, headH: 0.016f, washerR: 0.017f, washerH: light ? 0f : 0.003f, studR: 0.008f, studH: light ? 0f : 0.008f);
        }

        // ------------------------------------------------------------------------------------------ idler

        /// <summary>Idler (user's sheet, design\reference\bradley\running-gear-sheet.jpg): one casting, machined. The
        /// tread is as wide as the road wheel's (140 mm); the rim behind it is a cone, thick at the front lip and thinning
        /// toward the back. Five narrow, deep spokes run straight out (seen face-on); each one's front edge curves out
        /// toward the face. A thin flat plate at the back (the centre disc and the web between the spokes, one level)
        /// leaves D-shaped openings. The road wheel's dust cover and wheel nuts, at the road wheel's size. No rubber.
        /// Diameter estimated: the road wheel's 22 in steel rim, 559 mm; the design was drawn at 610 mm and its radii are
        /// scaled to fit, while the cover keeps its size (user: it looks proportionally bigger on the smaller idler).
        /// 6 cover screws against 5 spokes: no common rotational symmetry.</summary>
        internal static readonly Gear.Spec IdlerSpec = new() { Name = "M2 Bradley idler", Diameter = 0.559f, Width = 0.140f, Symmetry = 1 };

        internal const int Spokes = 5;
        private const float IdlerScale = 0.2795f / 0.305f;               // radii only: drawn at 610 mm, built at 559 mm
        private const float IR = 0.305f, IHalf = 0.070f;                 // tread radius and half-width (as drawn)
        private const float LipX = 0.060f, LipR = 0.262f, BackR = 0.293f; // the rim's inner cone: r LipR at the lip, BackR at the back
        private const float SpIn = 0.128f, SpOut = 0.293f, SpHalfW = 0.015f, SpRound = 0.006f;   // spoke: radii, half-width, edge radius

        // The back plate: the centre disc and the web between neighbouring spokes, one flat plate flush with the spokes'
        // back edges. Between the spokes its edge is a smooth curve (a half-round nose) from near one spoke's end in
        // toward the cover and out to the next, leaving the D-shaped openings.
        private const float HubR = 0.068f, HubH = 0.036f;                // the wheel hub under the cover: plate ring radius, drum height
        private const float WebX = -0.008f, WebHalf = 0.004f, WebDip = 0.152f, WebReach = 0.252f, WebIn = 0.144f;

        /// <summary>The rim sits RimDx out from where it was drawn (user: its back face level with the back of the centre
        /// disc, the spokes not stretched to match). The model is built in the hub's frame and moved back by RimDx at the
        /// end, so the tread is centred on x = 0.</summary>
        private const float RimDx = IHalf + WebX - WebHalf;

        /// <summary>The rim's inner radius at axial x (the cone), in the hub's frame.</summary>
        private static float RimIn(float x) => BackR + (LipR - BackR) * (x - RimDx + IHalf) / (LipX + IHalf);

        internal static Gear.Mesh Idler() => Idler(240, false);

        /// <summary>`seg`: lathe segments (a multiple of 30). `light`: far-LOD build.</summary>
        internal static Gear.Mesh Idler(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int arc = light ? 3 : 8, ca = light ? 2 : 4;   // ca: arcs meeting the tread (no vertex just under its radius)

            // Rim, one closed loop: the inner cone from the lip back, the thin back edge, the tread, the front face, the lip.
            var rim = new List<Vector2> { new(LipX, LipR), new(-IHalf + 0.004f, RimIn(-IHalf + 0.004f + RimDx)) };
            rim.AddRange(Gear.Arc(new Vector2(-IHalf + 0.004f, RimIn(-IHalf + 0.004f + RimDx) + 0.004f), 0.004f, -Math.PI / 2, -Math.PI, arc));
            rim.AddRange(Gear.Arc(new Vector2(-IHalf + 0.004f, IR - 0.004f), 0.004f, Math.PI, Math.PI / 2, ca));
            rim.AddRange(Gear.Arc(new Vector2(IHalf - 0.004f, IR - 0.004f), 0.004f, Math.PI / 2, 0, ca));
            rim.AddRange(Gear.Arc(new Vector2(LipX, LipR + 0.010f), 0.010f, 0, -Math.PI / 2, arc));            // the rounded front lip
            for (int i = 0; i < rim.Count; i++) rim[i] = new Vector2(rim[i].X + RimDx, rim[i].Y);
            Gear.Lathe(m, Clean(rim), seg);

            // The centre disc: back face from the axle out to the web, front face from the web in to the cover's seat.
            Gear.Lathe(m, new List<Vector2> { new(WebX - WebHalf, 0f), new(WebX - WebHalf, WebIn) }, seg);
            Gear.Lathe(m, new List<Vector2> { new(WebX + WebHalf, WebIn), new(WebX + WebHalf, HubR / IdlerScale) }, seg);
            BackWeb(m, seg / Spokes, light ? 6 : 16, light ? 12 : 40);

            // The spokes: one casting, copied five times.
            var spoke = SpokeCasting(light ? 1400 : 5000, light ? 0.003f : 0.0016f);
            Gear.Pattern(m, Spokes, one => one.Append(spoke, Matrix4x4.Identity));

            // Scale the radii to the idler's size and centre the tread; then the road wheel's cover, at its own size.
            var o = new Gear.Mesh();
            for (int i = 0; i < m.P.Count; i++)
            {
                var p = m.P[i]; var n = m.N[i];
                o.P.Add(new Vector3(p.X - RimDx, p.Y * IdlerScale, p.Z * IdlerScale));
                o.N.Add(Vector3.Normalize(new Vector3(n.X, n.Y / IdlerScale, n.Z / IdlerScale)));
                o.UV.Add(m.UV[i]);
            }
            o.T.AddRange(m.T); o.Sub.AddRange(m.Sub);
            o.Current = Paint;
            // The wheel hub the cover sits on: a drum standing HubH off the plate (filleted into it, its top edge
            // rounded), the wheel nuts round its foot on the plate, the cover on its top.
            float p0 = WebX + WebHalf - RimDx, top = p0 + HubH;
            var drum = new List<Vector2> { new(p0, HubR) };
            drum.AddRange(Gear.Arc(new Vector2(p0 + 0.004f, 0.066f), 0.004f, Math.PI, 1.5 * Math.PI, arc));
            drum.AddRange(Gear.Arc(new Vector2(top - 0.003f, 0.059f), 0.003f, Math.PI / 2, 0, arc));
            drum.Add(new Vector2(top, 0.058f));
            Gear.Lathe(o, Clean(drum), seg);
            Cover(o, top, p0, seg, light);
            return o;
        }

        /// <summary>The spoke's front and back edges at radius y: the back flush with the plate, the front from just
        /// above the plate curving out toward the face, so the spoke deepens outward.</summary>
        private static float SpS(float y) => Math.Clamp((y - SpIn) / (0.268f - SpIn), 0f, 1f);
        private static float SpFront(float y) { float s = SpS(y); return 0.000f + 0.058f * s * s; }
        private static float SpBack(float y) { float s = SpS(y); return WebX - WebHalf + 0.006f * s * s; }

        /// <summary>One spoke on angle 0 (along +y): a web 30 mm across (widening to 70 mm at the rim) between the curved front and back edges,
        /// every edge rounded 6 mm.</summary>
        private static float SpokeField(Vector3 p)
        {
            float e = 0.001f;
            float sf = (SpFront(p.Y + e) - SpFront(p.Y - e)) / (2f * e), sb = (SpBack(p.Y + e) - SpBack(p.Y - e)) / (2f * e);
            float df = (p.X - SpFront(p.Y)) / MathF.Sqrt(1f + sf * sf), db = (SpBack(p.Y) - p.X) / MathF.Sqrt(1f + sb * sb);
            float prof = MathF.Max(MathF.Max(df, db), MathF.Max(SpIn - p.Y, p.Y - SpOut));
            float s3 = SpS(p.Y); s3 = s3 * s3 * s3;
            float qa = MathF.Abs(p.Z) - (SpHalfW + 0.020f * s3) + SpRound, qb = prof + SpRound;   // widening into the rim
            return MathF.Sqrt(MathF.Max(qa, 0f) * MathF.Max(qa, 0f) + MathF.Max(qb, 0f) * MathF.Max(qb, 0f)) + MathF.Min(MathF.Max(qa, qb), 0f) - SpRound;
        }

        /// <summary>The web's edge in a window's own frame (window centre line along +y): an arc of the circle centred
        /// on the centre line at (WebC, 0), radius WebEdgeR, through the spoke lines at WebReach and dipping to WebDip
        /// on the centre line, so it curves smoothly in toward the hub between the spokes.</summary>
        private static (float C, float R) WebCircle()
        {
            double h = Math.PI / Spokes;
            double py = WebReach * Math.Cos(h), pz = WebReach * Math.Sin(h);
            double c = (py * py + pz * pz - WebDip * WebDip) / (2.0 * (py - WebDip));
            return ((float)c, (float)(c - WebDip));
        }

        /// <summary>The back web, one sector per window (centred on it, its edges on the spoke centre lines, hidden
        /// inside the spokes): flat front and back faces from WebIn out to the curved edge, and a half-round nose along
        /// it. `ring`: segments of the inner arc (matching the lathe); `k`: segments along the edge.</summary>
        private static void BackWeb(Gear.Mesh m, int ring, int nose, int k)
        {
            double S = 2.0 * Math.PI / Spokes;
            var (wc, wr) = WebCircle();
            float rf = wr + WebHalf;                                   // the faces end on this circle (the nose's centre line)
            double cs = Math.Cos(S / 2);
            double rs = wc * cs - Math.Sqrt(wc * wc * cs * cs - wc * wc + rf * rf);   // where it crosses a spoke line
            var cen = new Vector2(wc, 0f);
            double aEnd = Math.Atan2(rs * Math.Sin(S / 2), rs * cs - wc);            // angle about the circle's centre
            Gear.Pattern(m, Spokes, one =>
            {
                Vector2 Pol(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                // Directions from the circle's centre to the edge, from the +S/2 spoke line round to the -S/2 one.
                var dirs = new Vector2[k + 1];
                for (int i = 0; i <= k; i++) { double a = aEnd + (2.0 * (Math.PI - aEnd)) * i / k; dirs[i] = new Vector2((float)Math.Cos(a), (float)Math.Sin(a)); }
                var poly = new List<Vector2>();
                for (int i = 0; i <= ring; i++) poly.Add(Pol(WebIn, -S / 2 + S * i / ring));
                for (int i = 0; i <= k; i++) poly.Add(cen + dirs[i] * rf);
                var clean = new List<Vector2>();
                foreach (var p in poly) if (clean.Count == 0 || Vector2.Distance(clean[^1], p) > 1e-6f) clean.Add(p);
                if (Vector2.Distance(clean[^1], clean[0]) < 1e-6f) clean.RemoveAt(clean.Count - 1);
                Vector3 V(float x, Vector2 p) => new(x, p.X, p.Y);
                foreach (var (x, sgn) in new[] { (WebX - WebHalf, -1f), (WebX + WebHalf, 1f) })
                {
                    var nn = new Vector3(sgn, 0f, 0f);
                    foreach (var (a, b, cc) in Gear.EarClip(clean))
                        one.Tri(V(x, a), V(x, b), V(x, cc), nn, nn, nn, new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(cc.Y, cc.X), nn);
                }
                // The nose: a half round along the curved edge, its ends inside the spokes.
                float len = 0f;
                for (int i = 0; i < k; i++)
                {
                    float l1 = len + Vector2.Distance(dirs[i], dirs[i + 1]) * rf;
                    for (int j = 0; j < nose; j++)
                    {
                        double t0 = -Math.PI / 2 + Math.PI * j / nose, t1 = -Math.PI / 2 + Math.PI * (j + 1) / nose;
                        Vector3 N(Vector2 d, double t) => Vector3.Normalize(new Vector3((float)Math.Sin(t), -d.X * (float)Math.Cos(t), -d.Y * (float)Math.Cos(t)));
                        Vector3 P(Vector2 d, double t) { var q = cen + d * (rf - WebHalf * (float)Math.Cos(t)); return new(WebX + WebHalf * (float)Math.Sin(t), q.X, q.Y); }
                        Vector3 A = P(dirs[i], t0), B = P(dirs[i + 1], t0), C = P(dirs[i + 1], t1), D = P(dirs[i], t1);
                        Vector3 nA = N(dirs[i], t0), nB = N(dirs[i + 1], t0), nC = N(dirs[i + 1], t1), nD = N(dirs[i], t1);
                        float v0 = (float)(t0 * WebHalf), v1 = (float)(t1 * WebHalf);
                        var o = Vector3.Normalize(nA + nB + nC + nD);
                        one.Tri(A, B, C, nA, nB, nC, new Vector2(len, v0), new Vector2(l1, v0), new Vector2(l1, v1), o);
                        one.Tri(A, C, D, nA, nC, nD, new Vector2(len, v0), new Vector2(l1, v1), new Vector2(len, v1), o);
                    }
                    len = l1;
                }
            }, S / 2);
        }

        /// <summary>The back web as a solid, seen from a spoke on angle 0 (its two windows at +-36 degrees): outside both
        /// windows' edge circles, held at the nose's centre line so the copy stays inside the half round.</summary>
        private static float WebSolid(Vector3 p, float inset)
        {
            double S = 2.0 * Math.PI / Spokes;
            var (wc, wr) = WebCircle();
            float rf = wr + WebHalf;
            float c = (float)Math.Cos(S / 2), sn = (float)Math.Sin(S / 2);
            float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
            var q = new Vector2(p.Y, p.Z);
            float e1 = rf - Vector2.Distance(q, new Vector2(wc * c, wc * sn)), e2 = rf - Vector2.Distance(q, new Vector2(wc * c, -wc * sn));
            return MathF.Max(MathF.Abs(p.X - WebX) - WebHalf, MathF.Max(e1, e2)) + inset;
        }
        /// <summary>The rim as a solid (`inset` shrinks it, so the casting's copy of their faces sits
        /// just under the lathe's). The rim's copy stays inside the lathe's rounded lip and back edge.</summary>
        private static float RimSolid(Vector3 p, float inset)
        {
            float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
            const float X0 = -IHalf + 0.006f + RimDx, X1 = LipX + RimDx;
            float cone = (RimIn(p.X) - r) * 0.97f;   // the cone's slope
            return MathF.Max(MathF.Max(cone, r - (IR - 0.010f)), MathF.Abs(p.X - 0.5f * (X0 + X1)) - 0.5f * (X1 - X0)) + inset;
        }

        private static float SpokeCastField(Vector3 p)
        {
            const float K = 0.026f, In = 0.0006f;
            // Each joint filleted with the spoke; the web meets the hub sharply here (the lathe's fillet ring covers it).
            float sp = SpokeField(p);
            float u = MathF.Min(Cast.Union(sp, WebSolid(p, In), K), Cast.Union(sp, RimSolid(p, In), K));
            return MathF.Max(MathF.Max(u, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z) - (IR - 0.010f)), WebX - WebHalf - p.X);   // nothing behind the flat back
        }
        /// <summary>Meshes one spoke with its fillets. The parts of the surface hidden under the lathe's hub and web are
        /// dropped; the open edges that leaves are pinned through the reduction (they stay out of sight).</summary>
        private static Gear.Mesh SpokeCasting(int triangles, float h)
        {
            var lo = new Vector3(-0.066f, 0.100f, -0.090f); var hi = new Vector3(IHalf + RimDx, IR - 0.008f, 0.090f);
            var s = Cast.Contour(SpokeCastField, lo, hi, h, false);

            bool Hidden(Vector3 c) => RimSolid(c, 0f) < -0.0003f || WebSolid(c, 0f) < -0.0003f;
            var keep = new List<int>();
            for (int t = 0; t < s.Triangles; t++)
            {
                Vector3 a = s.P[s.T[3 * t]], b = s.P[s.T[3 * t + 1]], c = s.P[s.T[3 * t + 2]];
                if (Hidden(a) && Hidden(b) && Hidden(c)) continue;
                keep.Add(s.T[3 * t]); keep.Add(s.T[3 * t + 1]); keep.Add(s.T[3 * t + 2]);
            }
            s.T = keep;
            var edges = new Dictionary<(int, int), int>();
            for (int i = 0; i < s.T.Count; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = s.T[i + k], b = s.T[i + (k + 1) % 3];
                    var key = a < b ? (a, b) : (b, a);
                    edges[key] = edges.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            for (int i = 0; i < s.Seam.Count; i++) s.Seam[i] = false;
            foreach (var kv in edges) if (kv.Value == 1) { s.Seam[kv.Key.Item1] = true; s.Seam[kv.Key.Item2] = true; }
            if (s.Triangles > triangles) s = Cast.Reduce(s, triangles, SpokeCastField, h, 0.0001f, 0.978f);
            for (int i = 0; i < s.Seam.Count; i++) s.Seam[i] = false;   // ToMesh treats seam normals as mirror-plane ones
            return Cast.ToMesh(s, SpokeCastField, h, Paint);
        }

        /// <summary>The rim sits `Drop` lower than first drawn, for a deeper rubber band (user: rubber too thin). Points
        /// from r 250 mm out drop in full; the cup wall below eases in, the disc below 212 mm stays put.</summary>
        private const float Drop = 0.026f;
        private static Vector2 Lower(Vector2 p) => new(p.X, p.Y - Drop * Math.Clamp((p.Y - 0.212f) / 0.038f, 0f, 1f));

        /// <summary>The pressed ring in the flat of the disc: a smooth cosine swell out from the cup bottom and back to the
        /// same level, 24 mm tall, from r 176 mm in to r 98 mm, walking inward. `dx` shifts it (the sheet's back).</summary>
        private static List<Vector2> Bump(float dx)
        {
            const float ROut = 0.176f, RIn = 0.098f, Tall = 0.024f;
            const int N = 8;
            var o = new List<Vector2>();
            for (int i = 0; i <= N; i++)
            {
                float t = (float)i / N;
                o.Add(new Vector2(Bottom + dx + Tall * 0.5f * (1f - MathF.Cos(2f * MathF.PI * t)), ROut + (RIn - ROut) * t));
            }
            return o;
        }

        /// <summary>A Catmull-Rom curve through the points (ends held), `sub` samples per span: every bend smooth.</summary>
        private static List<Vector2> Spline(IReadOnlyList<Vector2> p, int sub)
        {
            var o = new List<Vector2>();
            for (int i = 0; i < p.Count - 1; i++)
            {
                Vector2 p0 = p[Math.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(i + 2, p.Count - 1)];
                for (int s = 0; s < sub; s++)
                {
                    float t = (float)s / sub, t2 = t * t, t3 = t2 * t;
                    var q = 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                    o.Add(new Vector2(Math.Clamp(q.X, -H, H), q.Y));   // no overshoot past the rim lips
                }
            }
            o.Add(p[^1]);
            return o;
        }

        /// <summary>Drops consecutive points closer than 0.05 mm, so no zero-length edges reach the lathe.</summary>
        private static List<Vector2> Clean(List<Vector2> p)
        {
            var o = new List<Vector2>();
            foreach (var q in p) if (o.Count == 0 || Vector2.Distance(o[^1], q) > 5e-5f) o.Add(q);
            return o;
        }

        // ------------------------------------------------------------------------------------------ sprocket

        /// <summary>Drive sprocket (user's sheet, design\reference\bradley\running-gear-sheet.jpg; 12 teeth, user): two
        /// toothed rings on a drum, one sprocket for both tracks (the game stretches its width). The outer ring has a
        /// bead round its inner edge and a bolt under every tooth; inside it a bowl-shaped dish runs back and in to a raised
        /// hub flange with 12 nuts and a centre cap, with five large windows through the bowl. Lugs stand on the drum at
        /// the inner ring, one in every gap. Open at the back (the sheet shows light through the windows). Pitch circle: 12 x 6 in links, 589 mm.
        /// 12 teeth against 5 windows: no common rotational symmetry.</summary>
        internal const int SpTeeth = 12, Windows = 5;
        internal const float SpPitchR = 0.2944f, SpTipR = 0.351f;
        private const float SpRingIn = 0.236f, RingX1 = 0.195f, RingX0 = 0.170f, SpChamfer = 0.003f;
        private const float DrumR = 0.244f, DrumIn = 0.232f, BackX = -0.183f;
        private const float DishIn = 0.115f, DishX = 0.110f, DishTh = 0.010f;     // the bowl: from the ring's inner edge in to the hub at DishIn

        internal static readonly Gear.Spec SprocketSpec = new() { Name = "M2 Bradley drive sprocket", Diameter = 2f * SpTipR, Width = 2f * (RingX1 + 0.012f), Symmetry = 1, Toothed = true };   // over the ring bolts

        /// <summary>Signed distance (negative inside) to the toothed ring's outline: the solid ring out to 275.5 mm, plus
        /// a tooth on every multiple of 30 degrees (a tapered capsule, 40 mm round at the root, 17 mm round at the tip),
        /// joined with 9 mm fillets.</summary>
        private static double SpToothField(double r, double a)
        {
            double s = 2.0 * Math.PI / SpTeeth;
            double d = a - s * Math.Round(a / s);
            double px = Math.Abs(r * Math.Sin(d)), py = r * Math.Cos(d);
            double ring = r - 0.2755;
            const double R1 = 0.040, R2 = 0.017, Y1 = 0.280;
            double h = SpTipR - R2 - Y1, b = (R1 - R2) / h, aa = Math.Sqrt(1 - b * b), qy = py - Y1;
            double k = -b * px + aa * qy;
            double tooth = k < 0 ? Math.Sqrt(px * px + qy * qy) - R1
                         : k > aa * h ? Math.Sqrt(px * px + (qy - h) * (qy - h)) - R2
                         : aa * px + b * qy - R1;
            const double F = 0.009;
            double hh = Math.Clamp(0.5 + 0.5 * (tooth - ring) / F, 0, 1);
            return tooth * (1 - hh) + ring * hh - F * hh * (1 - hh);
        }

        internal static double SpOutline(double a)
        {
            double lo = 0.240, hi = SpTipR + 0.002;
            for (int i = 0; i < 40; i++) { double mid = (lo + hi) / 2; if (SpToothField(mid, a) < 0) lo = mid; else hi = mid; }
            return (lo + hi) / 2;
        }

        /// <summary>The bowl's front face at radius r: a parabola from the hub (DishX at DishIn) out to the ring face.</summary>
        private static float DishF(float r) { float t = (r - DishIn) / (SpRingIn - DishIn); return DishX + (RingX1 - DishX) * t * t; }
        private static float DishSlope(float r) => 2f * (RingX1 - DishX) * (r - DishIn) / ((SpRingIn - DishIn) * (SpRingIn - DishIn));
        /// <summary>The bowl's back face: DishTh behind the front, measured square to the surface.</summary>
        private static float DishB(float r) { float s = DishSlope(r); return DishF(r) - DishTh * MathF.Sqrt(1f + s * s); }

        internal static Gear.Mesh Sprocket() => Sprocket(240, 60, false);

        /// <summary>`seg`: lathe segments (a multiple of 60). `k`: outline samples per tooth sector.</summary>
        internal static Gear.Mesh Sprocket(int seg, int k, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            SpRing(m, RingX0, RingX1, k);
            SpRing(m, -RingX1, -RingX0, k);
            // The drum between the rings; its inside, out to the inner ring's back face.
            Gear.Lathe(m, new List<Vector2> { new(-RingX0, DrumR), new(RingX0, DrumR) }, seg);
            Gear.Lathe(m, new List<Vector2> { new(-RingX1, SpRingIn), new(-RingX1, 0f) }, seg);     // the back plate, facing back
            Gear.Lathe(m, new List<Vector2> { new(BackX, 0f), new(BackX, DrumIn), new(DishB(DrumIn), DrumIn) }, seg);
            // The bead round the outer ring's inner edge.
            Gear.Lathe(m, new List<Vector2> { new(RingX1, 0.252f), new(RingX1 + 0.003f, 0.250f), new(RingX1 + 0.004f, 0.246f), new(RingX1 + 0.003f, 0.241f), new(RingX1, SpRingIn + 0.001f) }, seg);
            // The bowl with its windows.
            Dish(m, seg / Windows, light ? 6 : 14, light ? 3 : 6);
            // Hub: the flange standing off the bowl's bottom, 12 nuts, the centre cap with a ring groove; behind, the boss.
            var hub = new List<Vector2> { new(DishX, DishIn), new(DishX, 0.106f), new(DishX + 0.002f, 0.1052f), new(DishX + 0.013f, 0.1045f), new(DishX + 0.015f, 0.103f),
                                          new(DishX + 0.016f, 0.101f), new(DishX + 0.016f, 0.066f), new(DishX + 0.018f, 0.064f), new(DishX + 0.026f, 0.062f),
                                          new(DishX + 0.028f, 0.058f), new(DishX + 0.028f, 0.034f), new(DishX + 0.025f, 0.032f), new(DishX + 0.025f, 0.027f),
                                          new(DishX + 0.028f, 0.025f), new(DishX + 0.028f, 0f) };
            Gear.Lathe(m, Clean(hub), seg);
            Gear.BoltCircle(m, 12, 0.084f, DishX + 0.016f, across: 0.018f, headH: 0.012f, washerR: 0.012f, washerH: light ? 0f : 0.002f, studR: 0.006f, studH: light ? 0f : 0.006f, phase: Math.PI / 12);
            Gear.Lathe(m, new List<Vector2> { new(BackX, 0f), new(BackX, 0.066f), new(BackX + 0.004f, 0.070f), new(DishB(DishIn) - 0.002f, 0.070f), new(DishB(DishIn), DishIn) }, seg);
            // Ring bolts: one under every tooth, heads on the outer faces.
            Gear.BoltCircle(m, SpTeeth, 0.262f, RingX1, across: 0.018f, headH: 0.010f, washerR: 0.012f, washerH: light ? 0f : 0.002f);
            Gear.BoltCircle(m, SpTeeth, 0.262f, -RingX1, across: 0.018f, headH: 0.010f, washerR: 0.012f, washerH: light ? 0f : 0.002f, facing: -1);
            // Lugs on the drum against the inner ring, one in every gap.
            Gear.Pattern(m, SpTeeth, one =>
            {
                var box = new List<Vector2> { new(-0.018f, DrumR - 0.002f), new(0.018f, DrumR - 0.002f), new(0.018f, 0.266f), new(-0.018f, 0.266f) };
                Gear.Extrude(one, box, -RingX0, -RingX0 + 0.024f);
            }, Math.PI / SpTeeth);
            return m;
        }

        /// <summary>One toothed ring between faces x0 and x1 (as the T-64's): 12 sectors centred on the teeth, faces
        /// chamfered round the edge.</summary>
        private static void SpRing(Gear.Mesh m, float x0, float x1, int K)
        {
            double S = 2.0 * Math.PI / SpTeeth;
            Gear.Pattern(m, SpTeeth, one =>
            {
                var ang = new double[K + 1];
                var o = new double[K + 1];
                for (int i = 0; i <= K; i++) { ang[i] = -S / 2 + S * i / K; o[i] = SpOutline(ang[i]); }
                Vector3 P(float x, double r, double a) => Gear.At(x, (float)r, a);
                Vector3 EdgeN(int i)
                {
                    double a = ang[i], e = 1e-4;
                    Vector3 q0 = P(0f, SpOutline(a - e), a - e), q1 = P(0f, SpOutline(a + e), a + e);
                    var tng = q1 - q0;
                    var n = Vector3.Normalize(new Vector3(0f, tng.Z, -tng.Y));
                    return Vector3.Dot(n, P(0f, 1f, a)) < 0f ? -n : n;
                }
                Vector3 In(float x, int i) => P(x, o[i], ang[i]) - EdgeN(i) * SpChamfer;
                for (int i = 0; i < K; i++)
                {
                    int j = i + 1;
                    Vector2 U(Vector3 p) => new(p.Z, p.Y);
                    foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                    {
                        var n = new Vector3(s, 0f, 0f);
                        Vector3 A = P(x, SpRingIn, ang[i]), B = P(x, SpRingIn, ang[j]), C = In(x, j), D = In(x, i);
                        one.Tri(A, B, C, n, n, n, U(A), U(B), U(C), n);
                        one.Tri(A, C, D, n, n, n, U(A), U(C), U(D), n);
                        float xe = x - s * SpChamfer;
                        Vector3 ni = Vector3.Normalize(EdgeN(i) + n), nj = Vector3.Normalize(EdgeN(j) + n);
                        Vector3 E = P(xe, o[i], ang[i]), F = P(xe, o[j], ang[j]);
                        float ui = (float)(ang[i] * o[i]), uj = (float)(ang[j] * o[j]);
                        one.Tri(D, C, F, ni, nj, nj, new Vector2(ui, 0f), new Vector2(uj, 0f), new Vector2(uj, SpChamfer), Vector3.Normalize(ni + nj));
                        one.Tri(D, F, E, ni, nj, ni, new Vector2(ui, 0f), new Vector2(uj, SpChamfer), new Vector2(ui, SpChamfer), Vector3.Normalize(ni + nj));
                    }
                    Vector3 na = EdgeN(i), nb = EdgeN(j);
                    float ua = (float)(ang[i] * o[i]), ub = (float)(ang[j] * o[j]);
                    float xa = x0 + SpChamfer, xb = x1 - SpChamfer;
                    Vector3 G = P(xa, o[i], ang[i]), Hh = P(xa, o[j], ang[j]), I = P(xb, o[j], ang[j]), J = P(xb, o[i], ang[i]);
                    one.Tri(G, Hh, I, na, nb, nb, new Vector2(ua, xa), new Vector2(ub, xa), new Vector2(ub, xb), Vector3.Normalize(na + nb));
                    one.Tri(G, I, J, na, nb, na, new Vector2(ua, xa), new Vector2(ub, xb), new Vector2(ua, xb), Vector3.Normalize(na + nb));
                }
            });
        }

        // The windows, seen face-on: between radii WinIn and WinOut, bounded by lines WinSpoke either side of each spoke's
        // centre line (straight-sided spokes), the corners rounded.
        private const float WinIn = 0.140f, WinOut = 0.214f, WinSpoke = 0.019f, WinRound = 0.016f;

        /// <summary>Signed distance (negative inside) to the window centred at angle ac, in the face-on plane.</summary>
        private static float WindowField(Vector2 p, double ac)
        {
            double S = 2.0 * Math.PI / Windows;
            float r = p.Length();
            // The two spoke lines bounding this window: at ac - S/2 and ac + S/2, offset WinSpoke toward the window.
            float Side(double sa, int dir)
            {
                var u = new Vector2((float)Math.Cos(sa), (float)Math.Sin(sa));
                var nrm = new Vector2(-u.Y, u.X) * dir;             // toward the window
                return WinSpoke - Vector2.Dot(p, nrm);
            }
            float d1 = WinIn - r, d2 = r - WinOut, d3 = Side(ac - S / 2, 1), d4 = Side(ac + S / 2, -1);
            // Rounded intersection: the shape shrunk by WinRound, then grown back (corners round, sides unchanged).
            float q = 0f, mx = float.MinValue;
            foreach (var d in new[] { d1, d2, d3, d4 }) { float e = d + WinRound; mx = MathF.Max(mx, e); if (e > 0) q += e * e; }
            return (mx > 0 ? MathF.Sqrt(q) : mx) - WinRound;
        }

        /// <summary>The window's outline point in direction t (radians) from its centre.</summary>
        private static Vector2 WindowPoint(double ac, double t)
        {
            float rc = 0.5f * (WinIn + WinOut);
            var c = new Vector2((float)(rc * Math.Cos(ac)), (float)(rc * Math.Sin(ac)));
            var dir = new Vector2((float)Math.Cos(ac + t), (float)Math.Sin(ac + t));
            float lo = 0f, hi = 0.1f;
            for (int i = 0; i < 40; i++) { float mid = 0.5f * (lo + hi); if (WindowField(c + dir * mid, ac) < 0) lo = mid; else hi = mid; }
            return c + dir * (0.5f * (lo + hi));
        }

        /// <summary>The bowl: five sectors centred on the spokes, each carrying half of each neighbouring window. Each
        /// sector is a grid of rows across it (so every vertex lies on the curved bowl): full-width rows from the hub out
        /// to the windows, rows across the spoke from one window's edge to the other's (following the window outline),
        /// and full-width rows from the windows out to the rim. `n`: columns per row (matching the lathes' segments).
        /// Window walls square to the face.</summary>
        private static void Dish(Gear.Mesh m, int n, int win, int band)
        {
            double S = 2.0 * Math.PI / Windows;
            Gear.Pattern(m, Windows, one =>
            {
                // The window's edge on this sector's side (window centred at +S/2), from the inner point to the outer one,
                // as (radius, angle).
                var edge = new List<(float R, double A)>();
                for (int i = 0; i <= 2 * win; i++)
                {
                    var p = WindowPoint(S / 2, Math.PI + Math.PI * i / (2 * win));
                    edge.Add((p.Length(), Math.Atan2(p.Y, p.X)));
                }
                List<(float R, double A)> Rows(float rOut)
                {
                    var rows = new List<(float, double)>();
                    for (int i = 0; i <= band; i++) rows.Add((DishIn + (WinIn - DishIn) * i / band, S / 2));
                    for (int k = 1; k < edge.Count - 1; k++) rows.Add(edge[k]);
                    for (int i = 0; i <= band; i++) rows.Add((WinOut + (rOut - WinOut) * i / band, S / 2));
                    return rows;
                }
                Vector2 Pol(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                Vector3 Front(Vector2 p) => new(DishF(p.Length()), p.X, p.Y);
                Vector3 Back(Vector2 p) => new(DishB(p.Length()), p.X, p.Y);
                Vector3 NF(Vector2 p) { float s = DishSlope(p.Length()); var u = Vector2.Normalize(p); return Vector3.Normalize(new Vector3(1f, -s * u.X, -s * u.Y)); }
                float Area(Vector2 a, Vector2 b, Vector2 c) => MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
                void Face(float rOut, bool front)
                {
                    var rows = Rows(rOut);
                    Vector2 G(int row, int j) { var (r, th) = rows[row]; return Pol(r, -th + 2 * th * j / n); }
                    void T(Vector2 a, Vector2 b, Vector2 c)
                    {
                        if (Area(a, b, c) < 1e-9f) return;
                        if (front) one.Tri(Front(a), Front(b), Front(c), NF(a), NF(b), NF(c), new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(c.Y, c.X), NF((a + b + c) / 3f));
                        else one.Tri(Back(a), Back(b), Back(c), -NF(a), -NF(b), -NF(c), new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(c.Y, c.X), -NF((a + b + c) / 3f));
                    }
                    for (int row = 0; row + 1 < rows.Count; row++)
                        for (int j = 0; j < n; j++)
                        {
                            Vector2 a = G(row, j), b = G(row, j + 1), c = G(row + 1, j + 1), d = G(row + 1, j);
                            T(a, b, c); T(a, c, d);
                        }
                }
                Face(SpRingIn, true);
                Face(DrumIn, false);
                // The window walls, from the front face to the back, facing into the window; the other side mirrored.
                foreach (int side in new[] { 1, -1 })
                {
                    var c = Pol(0.5f * (WinIn + WinOut), side * S / 2);
                    for (int i = 0; i + 1 < edge.Count; i++)
                    {
                        Vector2 a = Pol(edge[i].R, side * edge[i].A), b = Pol(edge[i + 1].R, side * edge[i + 1].A);
                        Vector3 na = new(0f, Vector2.Normalize(c - a).X, Vector2.Normalize(c - a).Y), nb = new(0f, Vector2.Normalize(c - b).X, Vector2.Normalize(c - b).Y);
                        float ua = 0.02f * i, ub = 0.02f * (i + 1);
                        one.Tri(Front(a), Front(b), Back(b), na, nb, nb, new Vector2(ua, 0f), new Vector2(ub, 0f), new Vector2(ub, 0.02f), Vector3.Normalize(na + nb));
                        one.Tri(Front(a), Back(b), Back(a), na, nb, na, new Vector2(ua, 0f), new Vector2(ub, 0.02f), new Vector2(ua, 0.02f), Vector3.Normalize(na + nb));
                    }
                }
            });
        }
    }
}
