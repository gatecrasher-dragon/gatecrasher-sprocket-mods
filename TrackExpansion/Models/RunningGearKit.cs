using System;
using System.Collections.Generic;
using System.Numerics;

namespace TrackExpansion.Models
{
    /// <summary>
    /// Geometry kit for running gear (System.Numerics only: compiled into the plugin and into Prerender).
    /// Enforces the style guide's three hard rules by construction: revolved surfaces come from a lathe whose
    /// vertices are computed from the angle (perfectly round), patterns are one sector copied by exact rotation
    /// (symmetrical, uniform), and <see cref="Check"/> tests a finished model.
    ///
    /// Frame: the axle is the X axis, the wheel centre is the origin, metres. A point at axial position x,
    /// radius r and angle a is (x, r cos a, r sin a). Triangles wind anticlockwise seen from outside. UVs are in
    /// metres (the baker packs charts): faces looking along the axle get planar (z, y) so their texture is round;
    /// bands get (arc length around, profile length).
    /// </summary>
    internal static class RunningGearKit
    {
        /// <summary>Default segment count around for every revolved surface of a wheel (multiple of 2, 3, 4, 6, 8, 12, 16, 24, 32, 48).</summary>
        internal const int Segments = 96;

        /// <summary>Hard edge where the profile bends by more than this (degrees); smooth across smaller bends.</summary>
        internal const float SmoothAngle = 60f;

        internal sealed class Mesh
        {
            internal readonly List<Vector3> P = new(), N = new();
            internal readonly List<Vector2> UV = new();
            internal readonly List<int> T = new(), Sub = new(); // Sub: material group per triangle
            internal int Current;

            internal int Triangles => T.Count / 3;

            /// <summary>Adds a triangle, flipped if needed so it faces along `outward`.</summary>
            internal void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { (b, c) = (c, b); (nb, nc) = (nc, nb); (ub, uc) = (uc, ub); }
                int i = P.Count;
                P.Add(a); P.Add(b); P.Add(c); N.Add(na); N.Add(nb); N.Add(nc); UV.Add(ua); UV.Add(ub); UV.Add(uc);
                T.Add(i); T.Add(i + 1); T.Add(i + 2);
                Sub.Add(Current);
            }

            /// <summary>Appends another mesh transformed by m (normals by its rotation part).</summary>
            internal void Append(Mesh o, Matrix4x4 m)
            {
                int b = P.Count;
                foreach (var p in o.P) P.Add(Vector3.Transform(p, m));
                foreach (var n in o.N) N.Add(Vector3.Normalize(Vector3.TransformNormal(n, m)));
                UV.AddRange(o.UV);
                foreach (var i in o.T) T.Add(i + b);
                Sub.AddRange(o.Sub);
            }

            /// <summary>Appends a mirror image across the plane x = 0 (winding fixed).</summary>
            internal void AppendMirrorX(Mesh o)
            {
                var flip = new Vector3(-1f, 1f, 1f);
                for (int t = 0; t < o.T.Count; t += 3)
                {
                    int i0 = o.T[t], i1 = o.T[t + 1], i2 = o.T[t + 2];
                    int b = P.Count;
                    // Reverse the order (0, 2, 1) so the mirrored triangle still faces outward.
                    foreach (int i in new[] { i0, i2, i1 }) { P.Add(o.P[i] * flip); N.Add(o.N[i] * flip); UV.Add(o.UV[i]); }
                    T.Add(b); T.Add(b + 1); T.Add(b + 2);
                    Sub.Add(o.Sub[t / 3]);
                }
            }
        }

        /// <summary>The point at axial x, radius r, angle a.</summary>
        internal static Vector3 At(float x, float r, double a) => new(x, (float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));

        /// <summary>The angle of segment i of n, computed directly (never accumulated) so the ring closes exactly.</summary>
        internal static double Angle(int i, int n, double phase = 0.0) => phase + 2.0 * Math.PI * i / n;

        /// <summary>
        /// Revolves a profile about the X axis. The profile is a list of (x axial, r radius) points; the surface
        /// faces to the left of the walking direction in the (x, r) plane (walking +x at constant r faces outward,
        /// walking -r at constant x faces +x). Bends sharper than <see cref="SmoothAngle"/> are hard edges.
        /// `centre` offsets the whole surface (for bolts and nipples off the wheel axis; their axis stays parallel
        /// to X). `smoothAround` false gives flat facets around (hex heads).
        /// `from` / `to` limit the sweep to segments [from, to) of `segments` (for one sector of a pattern).
        /// </summary>
        internal static void Lathe(Mesh m, IReadOnlyList<Vector2> profile, int segments = Segments, Vector3 centre = default,
                                   bool smoothAround = true, double phase = 0.0, int from = 0, int to = -1)
        {
            if (to < 0) to = segments;
            int k = profile.Count;
            // Per edge: its 2D normal (left of travel) and its length.
            var en = new Vector2[k - 1];
            var len = new float[k];
            for (int e = 0; e < k - 1; e++)
            {
                Vector2 d = profile[e + 1] - profile[e];
                float l = d.Length();
                en[e] = l > 0f ? new Vector2(-d.Y, d.X) / l : Vector2.Zero;
                len[e + 1] = len[e] + l;
            }
            float cos = MathF.Cos(SmoothAngle * MathF.PI / 180f);
            for (int e = 0; e < k - 1; e++)
            {
                if (en[e] == Vector2.Zero) continue;
                // Normals at both ends of this edge: averaged with the neighbour if the bend is gentle.
                Vector2 n0 = en[e], n1 = en[e];
                if (e > 0 && en[e - 1] != Vector2.Zero && Vector2.Dot(en[e - 1], en[e]) > cos) n0 = Vector2.Normalize(en[e - 1] + en[e]);
                if (e < k - 2 && en[e + 1] != Vector2.Zero && Vector2.Dot(en[e + 1], en[e]) > cos) n1 = Vector2.Normalize(en[e + 1] + en[e]);
                Vector2 p0 = profile[e], p1 = profile[e + 1];
                bool face = MathF.Abs(en[e].X) > 0.7071f;
                for (int s = from; s < to; s++)
                {
                    double a0 = Angle(s, segments, phase), a1 = Angle(s + 1, segments, phase);
                    double am = 0.5 * (a0 + a1);
                    Vector3 A = centre + At(p0.X, p0.Y, a0), B = centre + At(p0.X, p0.Y, a1);
                    Vector3 C = centre + At(p1.X, p1.Y, a1), D = centre + At(p1.X, p1.Y, a0);
                    Vector3 Nrm(Vector2 n, double a) => Vector3.Normalize(At(n.X, n.Y, smoothAround ? a : am));
                    Vector3 nA = Nrm(n0, a0), nB = Nrm(n0, a1), nC = Nrm(n1, a1), nD = Nrm(n1, a0);
                    Vector3 outward = Vector3.Normalize(At(en[e].X, en[e].Y, am));
                    Vector2 U(Vector3 p, float r, double a, float v) => face ? new Vector2(p.Z, p.Y) : new Vector2((float)(a * Math.Max(r, 1e-4f)), v);
                    Vector2 uA = U(A, p0.Y, a0, len[e]), uB = U(B, p0.Y, a1, len[e]), uC = U(C, p1.Y, a1, len[e + 1]), uD = U(D, p1.Y, a0, len[e + 1]);
                    // Skip the degenerate triangle where a ring collapses onto the axis.
                    if (p0.Y > 1e-7f) m.Tri(A, B, C, nA, nB, nC, uA, uB, uC, outward);
                    if (p1.Y > 1e-7f) m.Tri(A, C, D, nA, nC, nD, uA, uC, uD, outward);
                }
            }
        }

        /// <summary>
        /// A lathe whose profile changes around the axle: `angles` (increasing, within one turn) are the samples and
        /// `profileAt(i)` the (x, r) profile at sample i, every one the same length. Closed around. Faces the way Lathe
        /// does (left of walking direction). Two samples may share an angle: the cells between them are walls (notches).
        /// Normals are smoothed across cells within `smooth` degrees of each other.
        /// </summary>
        internal static void Loft(Mesh m, IReadOnlyList<double> angles, Func<int, IReadOnlyList<Vector2>> profileAt, float smooth = 40f)
        {
            int n = angles.Count;
            var prof = new IReadOnlyList<Vector2>[n];
            for (int i = 0; i < n; i++) prof[i] = profileAt(i);
            int k = prof[0].Count;
            var P = new Vector3[n, k];
            for (int i = 0; i < n; i++) for (int j = 0; j < k; j++) P[i, j] = At(prof[i][j].X, prof[i][j].Y, angles[i]);
            // Cell (i, j): samples i..i+1 around, profile points j..j+1. Its normal from the diagonals.
            var cn = new Vector3[n, k - 1];
            var ok = new bool[n, k - 1];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < k - 1; j++)
                {
                    int i1 = (i + 1) % n;
                    Vector3 c = Vector3.Cross(P[i1, j + 1] - P[i, j], P[i, j + 1] - P[i1, j]);
                    ok[i, j] = c.LengthSquared() > 1e-16f;
                    cn[i, j] = ok[i, j] ? Vector3.Normalize(c) : Vector3.Zero;
                }
            float cos = MathF.Cos(smooth * MathF.PI / 180f);
            Vector3 Corner(int ci, int cj, int vi, int vj)
            {
                // Vertex (vi, vj): average the cells round it that bend gently from cell (ci, cj).
                Vector3 own = cn[ci, cj], sum = Vector3.Zero;
                for (int di = -1; di <= 0; di++)
                    for (int dj = -1; dj <= 0; dj++)
                    {
                        int a = ((vi + di) % n + n) % n, b = vj + dj;
                        if (b < 0 || b >= k - 1 || !ok[a, b]) continue;
                        if (Vector3.Dot(cn[a, b], own) > cos) sum += cn[a, b];
                    }
                return sum.LengthSquared() > 0f ? Vector3.Normalize(sum) : own;
            }
            var len = new float[n, k];
            for (int i = 0; i < n; i++) for (int j = 1; j < k; j++) len[i, j] = len[i, j - 1] + Vector2.Distance(prof[i][j], prof[i][j - 1]);
            for (int i = 0; i < n; i++)
            {
                int i1 = (i + 1) % n;
                double a0 = angles[i], a1 = i1 == 0 ? angles[0] + 2 * Math.PI : angles[i1];
                for (int j = 0; j < k - 1; j++)
                {
                    if (!ok[i, j]) continue;
                    Vector3 A = P[i, j], B = P[i1, j], C = P[i1, j + 1], D = P[i, j + 1];
                    Vector3 nA = Corner(i, j, i, j), nB = Corner(i, j, i1, j), nC = Corner(i, j, i1, j + 1), nD = Corner(i, j, i, j + 1);
                    Vector2 uA = new((float)(a0 * 0.5), len[i, j]), uB = new((float)(a1 * 0.5), len[i1, j]),
                            uC = new((float)(a1 * 0.5), len[i1, j + 1]), uD = new((float)(a0 * 0.5), len[i, j + 1]);
                    Vector3 o = cn[i, j];
                    if (Vector3.Cross(B - A, C - A).LengthSquared() > 1e-18f) m.Tri(A, B, C, nA, nB, nC, uA, uB, uC, o);
                    if (Vector3.Cross(C - A, D - A).LengthSquared() > 1e-18f) m.Tri(A, C, D, nA, nC, nD, uA, uC, uD, o);
                }
            }
        }

        /// <summary>
        /// N identical sectors: `sector` builds sector 0 (centred on angle 0) into a fresh mesh, and the kit adds
        /// N exact rotated copies about the axle. This is the only way a repeated feature is placed.
        /// </summary>
        internal static void Pattern(Mesh m, int n, Action<Mesh> sector, double phase = 0.0)
        {
            var one = new Mesh { Current = m.Current };
            sector(one);
            for (int i = 0; i < n; i++)
                m.Append(one, Matrix4x4.CreateRotationX((float)Angle(i, n, phase)));
        }

        /// <summary>One face of a perforated disc: x as a function of radius (its slope dx/dr), out to rOut, facing +x
        /// (facing 1) or -x (facing -1).</summary>
        internal sealed class DiscFace
        {
            internal Func<float, float> X, Slope;
            /// <summary>Optional: x at a point (y, z) of the disc, for faces that vary around the axle (pressed ridges); when
            /// set it replaces X and Slope (normals by central differences). It must equal X at the inner and outer radii.</summary>
            internal Func<Vector2, float> XAt;
            internal float ROut;
            internal int Facing = 1;
        }

        /// <summary>
        /// A disc with `holes` identical holes on the spaces between them, as a structured grid (every vertex on the
        /// curved faces, so holes cut cleanly through dished and conical discs). The holes are centred on the angles
        /// (k + 1/2) * 360/holes; `holePoint(ac, t)` gives the outline of the hole centred at angle ac, in direction t
        /// from its centre (t = pi points at the axle, 2 pi away from it; the outline must be star-shaped about its
        /// centre, its radius rising from t = pi to 2 pi on each side). Rows run from rIn out to the hole, across the
        /// spokes between the holes following their outline, and from the hole out to each face's rOut. `n`: columns
        /// per sector (the matching lathes' segments / holes); `edge`: outline steps per quarter hole; `band`: rows in
        /// each full-width band. The hole walls run straight from face to face, facing into the hole. `phase` turns the whole
        /// ring (a multiple of 2 pi / segments keeps it matched to the lathes); faces are evaluated before the turn.
        /// </summary>
        internal static void Perforated(Mesh m, int holes, Func<double, double, Vector2> holePoint, float rIn,
                                        DiscFace front, DiscFace back, int n, int edge, int band, double phase = 0.0)
        {
            double S = 2.0 * Math.PI / holes;
            Pattern(m, holes, one =>
            {
                var rim = new List<(float R, double A)>();
                for (int i = 0; i <= 2 * edge; i++)
                {
                    var p = holePoint(S / 2, Math.PI + Math.PI * i / (2 * edge));
                    rim.Add((p.Length(), Math.Atan2(p.Y, p.X)));
                }
                float holeIn = rim[0].R, holeOut = rim[^1].R;
                List<(float R, double A)> Rows(float rOut)
                {
                    var rows = new List<(float, double)>();
                    for (int i = 0; i <= band; i++) rows.Add((rIn + (holeIn - rIn) * i / band, S / 2));
                    for (int k = 1; k < rim.Count - 1; k++) rows.Add(rim[k]);
                    for (int i = 0; i <= band; i++) rows.Add((holeOut + (rOut - holeOut) * i / band, S / 2));
                    return rows;
                }
                Vector2 Pol(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                Vector3 On(DiscFace f, Vector2 p) => new(f.XAt != null ? f.XAt(p) : f.X(p.Length()), p.X, p.Y);
                Vector3 Nrm(DiscFace f, Vector2 p)
                {
                    if (f.XAt != null)
                    {
                        const float e = 1e-4f;
                        float gy = (f.XAt(p + new Vector2(e, 0f)) - f.XAt(p - new Vector2(e, 0f))) / (2f * e);
                        float gz = (f.XAt(p + new Vector2(0f, e)) - f.XAt(p - new Vector2(0f, e))) / (2f * e);
                        return Vector3.Normalize(new Vector3(f.Facing, -f.Facing * gy, -f.Facing * gz));
                    }
                    float s = f.Slope(p.Length());
                    var u = p.LengthSquared() > 1e-12f ? Vector2.Normalize(p) : Vector2.Zero;
                    return Vector3.Normalize(new Vector3(f.Facing, -f.Facing * s * u.X, -f.Facing * s * u.Y));
                }
                float Area(Vector2 a, Vector2 b, Vector2 c) => MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
                foreach (var f in new[] { front, back })
                {
                    var rows = Rows(f.ROut);
                    Vector2 G(int row, int j) { var (r, th) = rows[row]; return Pol(r, -th + 2 * th * j / n); }
                    void T(Vector2 a, Vector2 b, Vector2 c)
                    {
                        if (Area(a, b, c) < 1e-10f) return;
                        one.Tri(On(f, a), On(f, b), On(f, c), Nrm(f, a), Nrm(f, b), Nrm(f, c),
                                new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(c.Y, c.X), Nrm(f, (a + b + c) / 3f));
                    }
                    for (int row = 0; row + 1 < rows.Count; row++)
                        for (int j = 0; j < n; j++)
                        {
                            Vector2 a = G(row, j), b = G(row, j + 1), c = G(row + 1, j + 1), d = G(row + 1, j);
                            T(a, b, c); T(a, c, d);
                        }
                }
                // The hole walls, on both sides of the sector, facing into the hole.
                foreach (int side in new[] { 1, -1 })
                {
                    var c = holePoint(side * S / 2, 0.0);
                    var mid = holePoint(side * S / 2, Math.PI);
                    c = 0.5f * (c + mid);                                      // the hole's centre
                    float run = 0f;
                    for (int i = 0; i + 1 < rim.Count; i++)
                    {
                        Vector2 a = Pol(rim[i].R, side * rim[i].A), b = Pol(rim[i + 1].R, side * rim[i + 1].A);
                        Vector3 na = new(0f, Vector2.Normalize(c - a).X, Vector2.Normalize(c - a).Y), nb = new(0f, Vector2.Normalize(c - b).X, Vector2.Normalize(c - b).Y);
                        float l = Vector2.Distance(a, b);
                        Vector3 fa = On(front, a), fb = On(front, b), ba = On(back, a), bb = On(back, b);
                        one.Tri(fa, fb, bb, na, nb, nb, new Vector2(run, fa.X), new Vector2(run + l, fb.X), new Vector2(run + l, bb.X), Vector3.Normalize(na + nb));
                        one.Tri(fa, bb, ba, na, nb, na, new Vector2(run, fa.X), new Vector2(run + l, bb.X), new Vector2(run, ba.X), Vector3.Normalize(na + nb));
                        run += l;
                    }
                }
            }, phase);
        }

        /// <summary>A round hole of radius `r` whose centre lies at radius `at`, for <see cref="Perforated"/>.</summary>
        internal static Func<double, double, Vector2> RoundHole(float at, float r) => (ac, t) =>
            new Vector2((float)(at * Math.Cos(ac) + r * Math.Cos(ac + t)), (float)(at * Math.Sin(ac) + r * Math.Sin(ac + t)));

        /// <summary>A hex bolt head on a round washer, axis along +x (or -x when `facing` is -1), seated at `seat`.</summary>
        internal static void Bolt(Mesh m, Vector3 seat, float across, float headH, float washerR, float washerH, int facing = 1,
                                  float studR = 0f, float studH = 0f)
        {
            float s = facing >= 0 ? 1f : -1f;
            float hexR = across / MathF.Sqrt(3f); // across flats to corner radius
            // Washer: walking in from the rim, up the side, across the top: faces outward/+x.
            var washer = new List<Vector2> { new(0f, washerR), new(washerH, washerR), new(washerH, hexR * 0.98f) };
            var head = new List<Vector2> { new(washerH, hexR), new(washerH + headH, hexR), new(washerH + headH, 0f) };
            if (s < 0f) { Flip(washer); Flip(head); }
            if (washerH > 0f) Lathe(m, washer, 24, seat);
            Lathe(m, head, 6, seat, smoothAround: false, phase: Math.PI / 6.0);
            if (studH > 0f)
            {
                // The stud end standing out of a nut, with a chamfered tip.
                float t = washerH + headH, c = MathF.Min(studR * 0.3f, studH * 0.5f);
                var stud = new List<Vector2> { new(t, studR), new(t + studH - c, studR), new(t + studH, studR - c), new(t + studH, 0f) };
                if (s < 0f) Flip(stud);
                Lathe(m, stud, 24, seat);
            }
        }

        /// <summary>Mirrors a profile to -x, reversing it so it still faces outward.</summary>
        internal static void Flip(List<Vector2> profile)
        {
            for (int i = 0; i < profile.Count; i++) profile[i] = new Vector2(-profile[i].X, profile[i].Y);
            profile.Reverse();
        }

        /// <summary>A bolt circle: `count` bolts at radius `pitchR` on the face plane x = `x`, phase in radians.</summary>
        internal static void BoltCircle(Mesh m, int count, float pitchR, float x, float across, float headH, float washerR, float washerH,
                                        int facing = 1, double phase = 0.0, float studR = 0f, float studH = 0f)
        {
            Pattern(m, count, one => Bolt(one, new Vector3(x, pitchR, 0f), across, headH, washerR, washerH, facing, studR, studH), phase);
        }

        /// <summary>
        /// The outline of a round body with `n` round bulges (bosses) on it: the radius at angle a of a circle of
        /// radius `core` joined to n circles of radius `boss` centred at radius `at` (the first on angle `phase`),
        /// with a small smooth fillet `fillet` where they meet. Exact N-fold, mirror-symmetric about each boss.
        /// </summary>
        internal static double LobedRadius(double a, double core, int n, double at, double boss, double fillet, double phase = 0.0)
        {
            double sum = 0.0;
            for (int k = 0; k < n; k++)
            {
                double d = a - Angle(k, n, phase);
                d = Math.IEEERemainder(d, 2.0 * Math.PI);
                double s = at * Math.Sin(d), c = at * Math.Cos(d);
                // Outer edge of the boss circle along this direction; past its tangent, falls away steeply (continuous).
                double r = Math.Abs(s) <= boss ? c + Math.Sqrt(boss * boss - s * s) : c - 4.0 * (Math.Abs(s) - boss);
                sum += Math.Exp((r - core) / fillet);
            }
            return core + fillet * Math.Log(1.0 + sum);
        }

        /// <summary>
        /// A lathe whose sections are not circles but a lobed outline: each profile point is (x, c, l) and its
        /// section's radius at angle a is c + l × (outline(a) − core). l = 1 follows the bosses, l = 0 is a plain
        /// circle of radius c (so a profile can end the bosses on a flat step, or let a dome run round).
        /// Faces left of the walking direction as in <see cref="Lathe"/>; repeat a point for a hard edge.
        /// </summary>
        internal static void LobedLathe(Mesh m, IReadOnlyList<Vector3> profile, Func<double, double> outline, double core, int segments)
        {
            int k = profile.Count;
            var P = new Vector3[k, segments];
            for (int i = 0; i < k; i++)
                for (int j = 0; j < segments; j++)
                {
                    double a = Angle(j, segments);
                    float r = (float)(profile[i].Y + profile[i].Z * (outline(a) - core));
                    P[i, j] = At(profile[i].X, Math.Max(r, 0f), a);
                }
            float cos = MathF.Cos(SmoothAngle * MathF.PI / 180f);
            // Along the profile: each edge's direction at every angle (zero for a repeated point: a hard edge).
            Vector3 Along(int e, int j) { var d = P[e + 1, j] - P[e, j]; return d.LengthSquared() > 1e-14f ? Vector3.Normalize(d) : Vector3.Zero; }
            Vector3 Normal(int row, int e, int j)
            {
                // Tangent along the profile: this edge's, averaged with the neighbour's across a gentle bend.
                Vector3 t = Along(e, j);
                int other = row == e ? e - 1 : e + 1;
                if (other >= 0 && other < k - 1)
                {
                    var t2 = Along(other, j);
                    if (t2 != Vector3.Zero && Vector3.Dot(t, t2) > cos) t = Vector3.Normalize(t + t2);
                }
                // Which way is out: left of travel in the (x, r) plane, as in Lathe.
                double ang = Angle(j, segments);
                var dir = new Vector3(0f, (float)Math.Cos(ang), (float)Math.Sin(ang));
                float tr = Vector3.Dot(t, dir);
                var refOut = new Vector3(-tr, 0f, 0f) + dir * t.X;
                Vector3 around = P[row, (j + 1) % segments] - P[row, (j - 1 + segments) % segments];
                if (around.LengthSquared() < 1e-14f) return tr < 0f ? Vector3.UnitX : -Vector3.UnitX; // on the axis
                var n = Vector3.Cross(around, t);
                if (Vector3.Dot(n, refOut) < 0f) n = -n;
                return n.LengthSquared() > 0f ? Vector3.Normalize(n) : Vector3.UnitX;
            }
            var len = new float[k];
            for (int i = 1; i < k; i++) len[i] = len[i - 1] + Vector3.Distance(P[i, 0], P[i - 1, 0]);
            for (int e = 0; e < k - 1; e++)
            {
                if (Along(e, 0) == Vector3.Zero) continue;
                for (int j = 0; j < segments; j++)
                {
                    int j1 = (j + 1) % segments;
                    Vector3 A = P[e, j], B = P[e, j1], C = P[e + 1, j1], D = P[e + 1, j];
                    Vector3 nA = Normal(e, e, j), nB = Normal(e, e, j1), nC = Normal(e + 1, e, j1), nD = Normal(e + 1, e, j);
                    Vector3 outward = Vector3.Normalize(nA + nB + nC + nD);
                    float u0 = (float)(Angle(j, segments) * profile[e].Y), u1 = (float)(Angle(j + 1, segments) * profile[e].Y);
                    Vector2 uA = new(u0, len[e]), uB = new(u1, len[e]), uC = new(u1, len[e + 1]), uD = new(u0, len[e + 1]);
                    if (Vector3.DistanceSquared(A, B) > 1e-14f) m.Tri(A, B, C, nA, nB, nC, uA, uB, uC, outward);
                    if (Vector3.DistanceSquared(C, D) > 1e-14f) m.Tri(A, C, D, nA, nC, nD, uA, uC, uD, outward);
                }
            }
        }

        // ---------------------------------------------------------------- prisms (track links)

        /// <summary>
        /// Extrudes a closed 2D outline in the (z, y) plane across X from x0 to x1: two flat caps and the sides.
        /// Side normals are smooth across bends gentler than `smooth` degrees (arcs read round), hard elsewhere.
        /// The outline may be in either winding; it must not cross itself.
        /// </summary>
        internal static void Extrude(Mesh m, IReadOnlyList<Vector2> outline, float x0, float x1, float smooth = 30f)
        {
            int n = outline.Count;
            float area = 0f;
            for (int i = 0; i < n; i++) { var a = outline[i]; var b = outline[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; }
            float wind = area > 0f ? 1f : -1f;
            // Outward 2D normal of each edge (z, y).
            var en = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var d = outline[(i + 1) % n] - outline[i];
                en[i] = Vector2.Normalize(new Vector2(d.Y, -d.X) * wind);
            }
            float cs = MathF.Cos(smooth * MathF.PI / 180f);
            Vector3 V(float x, Vector2 p) => new(x, p.Y, p.X);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n, h = (i - 1 + n) % n, k = (j + 1) % n;
                Vector2 n0 = Vector2.Dot(en[h], en[i]) > cs ? Vector2.Normalize(en[h] + en[i]) : en[i];
                Vector2 n1 = Vector2.Dot(en[j], en[i]) > cs ? Vector2.Normalize(en[j] + en[i]) : en[i];
                Vector3 N0 = new(0f, n0.Y, n0.X), N1 = new(0f, n1.Y, n1.X), O = new(0f, en[i].Y, en[i].X);
                Vector3 A = V(x0, outline[i]), B = V(x0, outline[j]), C = V(x1, outline[j]), D = V(x1, outline[i]);
                float u0 = 0f, u1 = Vector2.Distance(outline[i], outline[j]);
                m.Tri(A, B, C, N0, N1, N1, new Vector2(u0, x0), new Vector2(u1, x0), new Vector2(u1, x1), O);
                m.Tri(A, C, D, N0, N1, N0, new Vector2(u0, x0), new Vector2(u1, x1), new Vector2(u0, x1), O);
            }
            foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
            {
                var nrm = new Vector3(s, 0f, 0f);
                foreach (var (a, b, c) in EarClip(outline))
                    m.Tri(V(x, a), V(x, b), V(x, c), nrm, nrm, nrm, a, b, c, nrm);
            }
        }

        /// <summary>Triangulates a simple polygon by ear clipping.</summary>
        internal static List<(Vector2, Vector2, Vector2)> EarClip(IReadOnlyList<Vector2> poly)
        {
            var idx = new List<int>();
            for (int i = 0; i < poly.Count; i++) idx.Add(i);
            float area = 0f;
            for (int i = 0; i < poly.Count; i++) { var a = poly[i]; var b = poly[(i + 1) % poly.Count]; area += a.X * b.Y - b.X * a.Y; }
            if (area < 0f) idx.Reverse();
            var tris = new List<(Vector2, Vector2, Vector2)>();
            float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            int guard = 0;
            while (idx.Count > 3 && guard++ < 100000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    Vector2 a = poly[idx[(i - 1 + idx.Count) % idx.Count]], b = poly[idx[i]], c = poly[idx[(i + 1) % idx.Count]];
                    if (Cross(a, b, c) <= 1e-12f) continue; // reflex or flat
                    bool inside = false;
                    for (int k = 0; k < idx.Count && !inside; k++)
                    {
                        var p = poly[idx[k]];
                        if (p == a || p == b || p == c) continue;
                        inside = Cross(a, b, p) >= 0f && Cross(b, c, p) >= 0f && Cross(c, a, p) >= 0f;
                    }
                    if (inside) continue;
                    tris.Add((a, b, c)); idx.RemoveAt(i); clipped = true; break;
                }
                if (!clipped) break;
            }
            if (idx.Count == 3) tris.Add((poly[idx[0]], poly[idx[1]], poly[idx[2]]));
            return tris;
        }

        /// <summary>Points of a circular arc in the (z, y) plane, centre c, radius r, from angle a0 to a1 (radians,
        /// 0 = +z, pi/2 = +y), `steps` intervals, both ends included.</summary>
        internal static IEnumerable<Vector2> Arc(Vector2 c, float r, double a0, double a1, int steps)
        {
            for (int i = 0; i <= steps; i++)
            {
                double a = a0 + (a1 - a0) * i / steps;
                yield return c + new Vector2((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
            }
        }

        /// <summary>Checks a track link: its width across the belt and that it mirrors exactly across x = 0.</summary>
        internal static List<string> CheckLink(Mesh m, float width, float tolerance = 1e-5f)
        {
            var fail = new List<string>();
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (var p in m.P) { minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X); }
            if (MathF.Abs(maxX - minX - width) > 1e-4f) fail.Add($"width {(maxX - minX) * 1000f:0.00} mm, part file says {width * 1000f:0.00} mm");
            if (MathF.Abs(minX + maxX) > 1e-4f) fail.Add($"not centred across the belt: off by {(minX + maxX) * 500f:0.000} mm");
            var grid = new Grid(m.P, tolerance);
            int miss = Missing(m.P, grid, p => new Vector3(-p.X, p.Y, p.Z));
            if (miss > 0) fail.Add($"{miss} vertices break mirror symmetry across the belt");
            return fail;
        }

        // ---------------------------------------------------------------- checks

        internal sealed class Spec
        {
            internal string Name;
            internal float Diameter, Width;   // metres: must equal the part file's diameter and width
            internal int Symmetry = 1;        // N-fold rotational symmetry about the axle
            internal bool MirrorX;            // symmetric across the mid plane x = 0
            internal bool Toothed;            // the rim is tooth tips (exact arcs with fillets): skip the rim roundness test
            internal float Tolerance = 1e-5f; // metres: 0.01 mm
            internal float SizeTolerance = 1e-4f;
        }

        /// <summary>Tests a finished model against the style guide. Returns the failures (empty: passes).</summary>
        internal static List<string> Check(Mesh m, Spec s)
        {
            var fail = new List<string>();
            if (m.P.Count == 0) { fail.Add("empty mesh"); return fail; }
            float minX = float.MaxValue, maxX = float.MinValue, maxR = 0f;
            Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P)
            {
                minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
                maxR = MathF.Max(maxR, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z));
                lo = Vector2.Min(lo, new Vector2(p.Y, p.Z)); hi = Vector2.Max(hi, new Vector2(p.Y, p.Z));
            }
            if (MathF.Abs(2f * maxR - s.Diameter) > s.SizeTolerance)
                fail.Add($"diameter {2f * maxR * 1000f:0.00} mm, part file says {s.Diameter * 1000f:0.00} mm");
            if (MathF.Abs(maxX - minX - s.Width) > s.SizeTolerance)
                fail.Add($"width {(maxX - minX) * 1000f:0.00} mm, part file says {s.Width * 1000f:0.00} mm");
            // Centre: the mean of the vertices (a bounding box is off-centre for odd repeat counts such as 13 teeth).
            double my = 0, mz = 0; foreach (var p in m.P) { my += p.Y; mz += p.Z; }
            Vector2 mid = new((float)(my / m.P.Count), (float)(mz / m.P.Count));
            if (mid.Length() > s.SizeTolerance)
                fail.Add($"not centred on the axle: face centre off by {mid.Length() * 1000f:0.000} mm");
            if (s.MirrorX && MathF.Abs(minX + maxX) > s.SizeTolerance)
                fail.Add($"mid plane off x = 0 by {(minX + maxX) * 500f:0.000} mm");

            // The outer silhouette: every vertex at the largest radius must sit on it (round).
            int onRim = 0;
            if (!s.Toothed)
            foreach (var p in m.P)
            {
                float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
                if (r > maxR - 0.001f) { onRim++; if (MathF.Abs(r - maxR) > s.Tolerance && r > maxR - 0.0002f) { fail.Add($"rim vertex off round by {(maxR - r) * 1000f:0.000} mm"); break; } }
            }

            var grid = new Grid(m.P, s.Tolerance);
            if (s.Symmetry > 1)
            {
                var rot = Matrix4x4.CreateRotationX((float)(2.0 * Math.PI / s.Symmetry));
                int miss = Missing(m.P, grid, p => Vector3.Transform(p, rot));
                if (miss > 0) fail.Add($"{miss} vertices break {s.Symmetry}-fold symmetry");
            }
            if (s.MirrorX)
            {
                int miss = Missing(m.P, grid, p => new Vector3(-p.X, p.Y, p.Z));
                if (miss > 0) fail.Add($"{miss} vertices break mirror symmetry across the mid plane");
            }
            return fail;
        }

        private static int Missing(List<Vector3> pts, Grid g, Func<Vector3, Vector3> map)
        {
            int miss = 0;
            foreach (var p in pts) if (!g.Has(map(p))) miss++;
            return miss;
        }

        /// <summary>Spatial hash for "is there a vertex within tolerance of this point".</summary>
        private sealed class Grid
        {
            private readonly Dictionary<(long, long, long), List<Vector3>> cells = new();
            private readonly float size, tol;

            internal Grid(List<Vector3> pts, float tolerance)
            {
                tol = tolerance; size = tolerance * 4f;
                foreach (var p in pts)
                {
                    var k = Key(p);
                    if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Vector3>();
                    l.Add(p);
                }
            }

            private (long, long, long) Key(Vector3 p) => ((long)MathF.Floor(p.X / size), (long)MathF.Floor(p.Y / size), (long)MathF.Floor(p.Z / size));

            internal bool Has(Vector3 p)
            {
                var (x, y, z) = Key(p);
                for (long i = x - 1; i <= x + 1; i++)
                for (long j = y - 1; j <= y + 1; j++)
                for (long k = z - 1; k <= z + 1; k++)
                    if (cells.TryGetValue((i, j, k), out var l))
                        foreach (var q in l) if (Vector3.DistanceSquared(p, q) <= tol * tol) return true;
                return false;
            }
        }
    }
}
