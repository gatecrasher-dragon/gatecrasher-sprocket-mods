using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using R = ModuleOverhaul.Models.RadiatorModel;
using K = ModuleOverhaul.Models.TurbineEngineModel;
using E = ModuleOverhaul.Models.EngineKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Gasoline piston engine models (shared by every piston engine for now; diesel variants later), built from the
    /// vanilla engine model's three pieces so the game stacks them as it stacks its own (CombustionEngineModel.Generate):
    ///  - the start piece sits at z = 0 and reaches forward into negative z (timing case, pulleys, ignition, carburettor);
    ///  - cylinder piece i sits at z = i·L (L the vanilla cylinderSegmentLength) and spans 0..L;
    ///  - the output piece sits at z = N·L; its flywheel housing face is the driveshaft port, at the vanilla
    ///    (outputSideOffset, outputHeightOffset, outputForwardOffset) in its own frame;
    ///  - radial: the cylinder piece points along +y from the crank axis (z) and is turned 360°/N per cylinder;
    ///    the start piece is the whole crankcase, nose, accessory section and fan, and there is no output piece.
    /// Each piece is in metres at the vanilla reference displacement; the game scales the stack uniformly.
    /// Sub ids as TurbineEngineModel: 0 paint, 1 tubing, 2 dark, 3 fasteners, 4 exhaust, 5 brass, 6 rubber, 7 cast
    /// aluminium, 8 polished, 9 black.
    /// </summary>
    internal static class PistonEngineModel
    {
        internal enum Layout { Inline, V, Radial, Flat }
        internal enum Piece { Start, Cylinder, Output }

        private const int Paint = K.Paint, Pipe = K.Pipe, Dark = K.Dark, Hot = K.Hot, Brass = K.Brass, Rubber = K.Rubber,
                          Alu = K.Alu, Polished = K.Polished, Black = K.Black,
                          CastAl = 10, CastSt = 11;   // cast aluminium; cast steel whatever the block is (the radial's block is aluminium)

        /// <summary>The vanilla engineModel numbers each layout's pieces are built to.</summary>
        internal static (float Length, Vector3 Port) Vanilla(Layout l) => l switch
        {
            Layout.Inline => (0.2f, new Vector3(0f, 0.2f, 0.35f)),
            Layout.V or Layout.Flat => (0.14f, new Vector3(0f, 0.209359f, 0.122624f)),
            _ => (0.14f, new Vector3(0f, 0f, 0.304f)),
        };

        internal static Mesh Build(Layout l, Piece p)
        {
            var m = new Mesh();
            float len = Vanilla(l).Length;
            jointLo = jointHi = float.NaN;
            if (l == Layout.Flat) { bankS = 1f; bankC = 0f; } else { bankS = 0.5f; bankC = 0.8660254f; }
            if (l != Layout.Radial)
            {
                if (p == Piece.Start) jointHi = 0f;
                else if (p == Piece.Cylinder) { jointLo = 0f; jointHi = len; }
                else jointLo = 0f;
            }
            switch (l)
            {
                case Layout.Inline: if (p == Piece.Start) InlineStart(m); else if (p == Piece.Cylinder) InlineCylinder(m); else InlineOutput(m); break;
                case Layout.V: if (p == Piece.Start) VStart(m); else if (p == Piece.Cylinder) VCylinder(m); else VOutput(m); break;
                case Layout.Flat: if (p == Piece.Start) FlatStart(m); else if (p == Piece.Cylinder) FlatCylinder(m); else FlatOutput(m); break;
                default: if (p == Piece.Start) RadialBase(m); else if (p == Piece.Cylinder) RadialCylinder(m); break;
            }
            // Stacked pieces share no vertices, so a hairline can open between them and show what is behind. Every
            // piece reaches a little past its joint planes instead, into its neighbour.
            const float lap = 0.0004f;
            for (int i = 0; i < m.P.Count; i++)
            {
                var v = m.P[i];
                if (MathF.Abs(v.Z - jointLo) < 1e-5f) m.P[i] = new Vector3(v.X, v.Y, v.Z - lap);
                else if (MathF.Abs(v.Z - jointHi) < 1e-5f) m.P[i] = new Vector3(v.X, v.Y, v.Z + lap);
            }
            return m;
        }

        /// <summary>A whole engine as the game stacks it, n cylinder pieces (radial: n cylinders), before its scale and
        /// centring offset.</summary>
        internal static Mesh Assemble(Layout l, int n)
        {
            var m = new Mesh();
            var start = Build(l, Piece.Start);
            var cyl = Build(l, Piece.Cylinder);
            Add(m, start, Matrix4x4.Identity);
            if (l == Layout.Radial)
            {
                for (int i = 0; i < n; i++) Add(m, cyl, Matrix4x4.CreateRotationZ(-i * MathF.PI * 2f / n));
                return m;
            }
            float len = Vanilla(l).Length;
            for (int i = 0; i < n; i++) Add(m, cyl, Matrix4x4.CreateTranslation(0f, 0f, i * len));
            Add(m, Build(l, Piece.Output), Matrix4x4.CreateTranslation(0f, 0f, n * len));
            return m;
        }

        /// <summary>The one engine a layout's texture is baked from: start, one cylinder piece and the output in place
        /// (radial: base and one cylinder), so the joints get their occlusion. Every copy of a piece shares its uvs.</summary>
        internal static Mesh Kit(Layout l)
        {
            var m = Assemble(l, 1);
            if (l != Layout.Radial) m.JointZ = new[] { 0f, Vanilla(l).Length };
            return m;
        }

        /// <summary>Atlas uvs for Assemble(l, n), from the uvs the kit was baked with: each piece copies its own run.</summary>
        internal static Vector2[] KitUV(Layout l, int n, Vector2[] kit)
        {
            int s = Build(l, Piece.Start).P.Count, c = Build(l, Piece.Cylinder).P.Count;
            int o = l == Layout.Radial ? 0 : Build(l, Piece.Output).P.Count;
            var uv = new Vector2[s + n * c + o];
            Array.Copy(kit, 0, uv, 0, s);
            for (int i = 0; i < n; i++) Array.Copy(kit, s, uv, s + i * c, c);
            Array.Copy(kit, s + c, uv, s + n * c, o);
            return uv;
        }

        private static void Add(Mesh m, Mesh o, Matrix4x4 t)
        {
            int b = m.P.Count;
            foreach (var p in o.P) m.P.Add(Vector3.Transform(p, t));
            foreach (var q in o.N) m.N.Add(Vector3.Normalize(Vector3.TransformNormal(q, t)));
            m.UV.AddRange(o.UV);
            foreach (var i in o.T) m.T.Add(i + b);
            m.Sub.AddRange(o.Sub);
        }

        // ================================================================================================
        // Inline: pitch 0.2, crank axis y 0.2. Exhaust and intake on -x, plugs and ignition conduit on +x.
        // ================================================================================================

        private const float IL = 0.2f, IC = 0.2f;
        private static readonly Vector3 ConduitI = new(0.24f, 0.7f, 0f);

        /// <summary>The inline's valve cover: one plain cast dome down the head.</summary>
        private static void ICover(Mesh m, float z0, float z1, bool capLo, bool capHi) =>
            CoverLoft(m, (t, a, z) => new Vector3(a, t, z), 0.64f, 0.075f, 0.1f, 0.1f, 0f, 0f, 0f, 0f, z0, z1, false, capLo, capHi, capLo, capHi);

        /// <summary>The inline cover's fins: five low ribs along the crown from z0 to z1; at a closed end (end: -1 the
        /// front, 1 the rear) they run out in a curve down onto the dome.</summary>
        private static void IFins(Mesh m, float z0, float z1, int end)
        {
            for (int k = -2; k <= 2; k++)
            {
                float x = k * 0.02f;
                if (end == 0) { Ext(m, E.RoundRect(x - 0.0022f, 0.7f, x + 0.0022f, 0.727f, 0.002f, 3), z0, z1); continue; }
                float zj = end < 0 ? z1 : z0, d = end;   // the joint, and the way out to the tip
                var outline = E.Rounded(new[] { V2(zj, 0.698f), V2(zj, 0.727f), V2(zj + d * 0.012f, 0.727f), V2(zj + d * 0.034f, 0.698f) }, new[] { 0f, 0f, 0.03f, 0f }, 8);
                E.Prism(m, P(x, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, outline, -0.0022f, 0.0022f, 0.0008f, 0.0008f);
            }
        }

        // ================================================================================================
        // The block: one casting (user, 2026-12-28). Crankcase and cylinder block are a single outline with no
        // seam, the water jackets swell out of its sides and blend back in, and only its front and rear faces are
        // flat with sharp edges, where they are machined.
        // ================================================================================================
        private static float Ramp(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }

        /// <summary>The outline (closed, counter-clockwise, corners rounded to their radii) carried from z0 to z1.
        /// `swell` gives each outline point's reach at the middle of a cylinder bay; with `pitch` set the reach rises
        /// and falls once per pitch, level where pieces butt, so stacked pieces meet without a crease. Ends are left
        /// open unless capped: a cap is a flat face on `centre` with a sharp edge.</summary>
        private static void BlockLoft(Mesh m, Vector2[] corners, float[] radii, Func<Vector2, Vector2> swell, float z0, float z1, float pitch,
                                      bool capLo, bool capHi, Vector2 centre)
        {
            var rounded = E.Rounded(corners, radii, 8);
            var pts = new System.Collections.Generic.List<Vector2>();
            for (int i = 0; i < rounded.Length; i++)
            {
                Vector2 a = rounded[i], b = rounded[(i + 1) % rounded.Length];
                int cut = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / 0.008f));
                for (int k = 0; k < cut; k++) pts.Add(Vector2.Lerp(a, b, k / (float)cut));
            }
            int n = pts.Count;
            var reach = new Vector2[n];
            if (pitch > 0f && swell != null) for (int i = 0; i < n; i++) reach[i] = swell(pts[i]);
            int steps = pitch > 0f ? 20 : 1;
            float area = 0f;
            for (int i = 0; i < n; i++) area += pts[i].X * pts[(i + 1) % n].Y - pts[(i + 1) % n].X * pts[i].Y;
            float sign = area >= 0f ? 1f : -1f;
            var smooth = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 e0 = pts[i] - pts[(i + n - 1) % n], e1 = pts[(i + 1) % n] - pts[i];
                smooth[i] = e0.LengthSquared() < 1e-12f || e1.LengthSquared() < 1e-12f || Vector2.Dot(Vector2.Normalize(e0), Vector2.Normalize(e1)) > 0.75f;
            }
            var P = new Vector3[steps + 1, n];
            var D = new Vector3[steps + 1, n];     // how the point moves along z
            for (int k = 0; k <= steps; k++)
            {
                float z = z0 + (z1 - z0) * k / steps;
                float w = pitch > 0f ? 2f * MathF.PI * z / pitch : 0f;
                float bump = pitch > 0f ? 0.5f - 0.5f * MathF.Cos(w) : 0f, slope = pitch > 0f ? MathF.PI / pitch * MathF.Sin(w) : 0f;
                for (int i = 0; i < n; i++)
                {
                    var q = pts[i] + reach[i] * bump;
                    P[k, i] = new Vector3(q.X, q.Y, z);
                    D[k, i] = new Vector3(reach[i].X * slope, reach[i].Y * slope, 1f);
                }
            }
            var S = new Vector3[steps + 1, n];     // the face normal of segment i (point i to i + 1) at row k
            for (int k = 0; k <= steps; k++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    var c = Vector3.Cross(P[k, j] - P[k, i], D[k, i] + D[k, j]) * sign;
                    S[k, i] = c.LengthSquared() > 1e-20f ? Vector3.Normalize(c) : Vector3.UnitY;
                }
            Vector3 At(int k, int seg, int v) => smooth[v] ? Vector3.Normalize(S[k, (v + n - 1) % n] + S[k, v]) : S[k, seg];
            for (int k = 0; k < steps; k++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    m.Quad(P[k, i], P[k, j], P[k + 1, j], P[k + 1, i], At(k, i, i), At(k, i, j), At(k + 1, i, j), At(k + 1, i, i),
                           Vector3.Normalize(S[k, i] + S[k + 1, i]));
                }
            for (int end = 0; end < 2; end++)
            {
                if (end == 0 ? !capLo : !capHi) continue;
                int k = end == 0 ? 0 : steps;
                var nz = (end == 0) == (z0 < z1) ? -Vector3.UnitZ : Vector3.UnitZ;
                var c = new Vector3(centre.X, centre.Y, P[k, 0].Z);
                for (int i = 0; i < n; i++) m.Tri(c, P[k, i], P[k, (i + 1) % n], nz, nz, nz, nz);
            }
        }

        /// <summary>The inline's block: crankcase below, the narrower cylinder block above, a shoulder between; the
        /// jackets swell 30 mm out of both sides of the block.</summary>
        private static void InlineBlock(Mesh m, float z0, float z1, bool bays, bool capLo = false, bool capHi = false) =>
            BlockLoft(m,
                new[] { V2(-0.17f, 0.1f), V2(0.17f, 0.1f), V2(0.17f, 0.29f), V2(0.13f, 0.33f), V2(0.13f, 0.56f), V2(-0.13f, 0.56f), V2(-0.13f, 0.33f), V2(-0.17f, 0.29f) },
                new[] { 0.008f, 0.008f, 0.03f, 0.03f, 0f, 0f, 0.03f, 0.03f },
                p => MathF.Abs(MathF.Abs(p.X) - 0.13f) < 0.0015f ? new Vector2(MathF.Sign(p.X) * 0.03f * Ramp(0.345f, 0.39f, p.Y) * (1f - Ramp(0.49f, 0.545f, p.Y)), 0f) : Vector2.Zero,
                z0, z1, bays ? IL : 0f, capLo, capHi, V2(0f, 0.3f));

        /// <summary>The V's block: the crankcase's sides run straight up into the banks' outer faces, the banks meet
        /// in the valley; the jackets swell out of each bank's outer and valley faces.</summary>
        private static void VBlock(Mesh m, float z0, float z1, bool bays, bool capLo = false, bool capHi = false)
        {
            Vector2 B(float s, float t, float a) { var q = BP(s, t, a, 0f); return V2(q.X, q.Y); }
            float tOut = (0.22f - 0.0866025f) / 0.5f, tValley = 0.0866025f / 0.5f;   // where the outer face meets the crankcase side; where the valley faces meet
            Vector2 Swell(Vector2 p)
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    var rel = new Vector3(p.X, p.Y, 0f) - VO;
                    float t = Vector3.Dot(rel, Dir(s)), a = Vector3.Dot(rel, Out(s));
                    var o = Out(s);
                    if (MathF.Abs(a - 0.1f) < 0.0015f && t > 0.28f) return V2(o.X, o.Y) * (0.035f * Ramp(0.30f, 0.335f, t) * (1f - Ramp(0.40f, 0.445f, t)));
                    if (MathF.Abs(a + 0.1f) < 0.0015f && t > 0.22f) return V2(o.X, o.Y) * (-0.035f * Ramp(0.235f, 0.27f, t) * (1f - Ramp(0.40f, 0.445f, t)));
                }
                return Vector2.Zero;
            }
            BlockLoft(m,
                new[] { V2(-0.22f, 0.1f), V2(0.22f, 0.1f), B(1f, tOut, 0.1f), B(1f, 0.46f, 0.1f), B(1f, 0.46f, -0.1f), B(1f, tValley, -0.1f),
                        B(-1f, 0.46f, -0.1f), B(-1f, 0.46f, 0.1f), B(-1f, tOut, 0.1f) },
                new[] { 0.04f, 0.04f, 0.04f, 0f, 0f, 0.03f, 0f, 0f, 0.04f },
                Swell, z0, z1, bays ? VL : 0f, capLo, capHi, V2(0f, 0.25f));
        }

        private static Vector2[] ICase() => E.Rounded(new[] { V2(-0.17f, 0.1f), V2(0.17f, 0.1f), V2(0.17f, 0.3f), V2(-0.17f, 0.3f) }, new[] { 0.008f, 0.008f, 0.035f, 0.035f }, 8);

        private static void InlineCylinder(Mesh m)
        {
            float zc = IL * 0.5f, ze = zc + 0.045f, zi = zc - 0.05f;
            // Sump: a cast pan, finned along its sides, its flange bolted up to the crankcase.
            m.Current = Paint;
            Ext(m, E.Rounded(new[] { V2(-0.14f, 0f), V2(0.14f, 0f), V2(0.14f, 0.085f), V2(-0.14f, 0.085f) }, new[] { 0.04f, 0.04f, 0f, 0f }, 8), 0f, IL);
            Ext(m, E.RoundRect(-0.182f, 0.08f, 0.182f, 0.1f, 0.005f, 3), 0f, IL);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Paint;
                for (int k = 0; k < 3; k++)
                    Box(m, P(Math.Min(s * 0.136f, s * 0.15f), 0.03f + k * 0.016f, 0f), P(Math.Max(s * 0.136f, s * 0.15f), 0.036f + k * 0.016f, IL));
                foreach (float z in new[] { 0.05f, 0.15f }) K.Bolt(m, P(s * 0.176f, 0.08f, z), -Vector3.UnitY, 0.0045f);
            }
            // Crankcase and block, one casting; the water jackets swell out of both sides round the bore.
            m.Current = Paint;
            InlineBlock(m, 0f, IL, true);
            // Gasket, head, the studs' nuts on washers.
            m.Current = Dark;
            Ext(m, E.RoundRect(-0.152f, 0.557f, 0.152f, 0.563f, 0f), 0f, IL, 0f);
            m.Current = CastAl;
            Ext(m, E.RoundRect(-0.16f, 0.563f, 0.16f, 0.64f, 0.012f, 4), 0f, IL);
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { 0.035f, 0.165f }) K.Bolt(m, P(s * 0.135f, 0.64f, z), Vector3.UnitY, 0.006f);
            // Valve cover: one domed casting, a hold-down nut each side of the bay.
            m.Current = Alu;
            ICover(m, 0f, IL, false, false);
            IFins(m, 0f, IL, 0);
            foreach (float s in new[] { -1f, 1f }) K.Bolt(m, P(s * 0.112f, 0.64f, zc), Vector3.UnitY, 0.005f);
            // Core plug in the water jacket (+x).
            m.Current = Brass;
            E.Lathe(m, P(0.1605f, 0.43f, zc), Vector3.UnitX, new[] { V2(0f, 0.026f), V2(0.003f, 0.026f), V2(0.003f, 0.021f), V2(0.0015f, 0.019f), V2(0.0015f, 0f) }, 24);
            // Crankcase inspection cover (+x).
            m.Current = Paint;
            E.Prism(m, P(0.17f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, E.RoundRect(0.035f, 0.14f, 0.165f, 0.27f, 0.016f), 0f, 0.008f, 0f, 0.003f);
            foreach (float y in new[] { 0.156f, 0.254f })
                foreach (float z in new[] { 0.052f, 0.148f }) K.Bolt(m, P(0.178f, y, z), Vector3.UnitX, 0.0035f);
            // Spark plug on its boss, boot and lead up into the conduit.
            var plug = P(0.16f, 0.6f, zc);
            m.Current = CastAl;
            E.Lathe(m, plug - Vector3.UnitX * 0.002f, Vector3.UnitX, new[] { V2(0f, 0.022f), V2(0.004f, 0.022f), V2(0.007f, 0.017f) }, 24);
            K.Hex(m, plug, Vector3.UnitX, 0.012f, 0.014f);
            m.Current = Polished;
            Tube(m, P(0.174f, 0.6f, zc), P(0.2f, 0.6f, zc), 0.007f, 16);
            m.Current = Rubber;
            E.Lathe(m, P(0.196f, 0.6f, zc), Vector3.UnitX, new[] { V2(0f, 0.008f), V2(0.004f, 0.0115f), V2(0.026f, 0.0115f), V2(0.032f, 0.007f) }, 16);
            K.Cable(m, 0.005f, P(0.222f, 0.6f, zc), P(0.24f, 0.6f, zc), P(0.24f, 0.678f, zc));
            m.Current = Polished;
            Tube(m, P(0.24f, 0.672f, zc), P(0.24f, 0.684f, zc), 0.008f, 12);
            m.Current = Pipe;
            Tube(m, ConduitI, ConduitI + Vector3.UnitZ * IL, 0.022f, 24);
            // Exhaust manifold, one casting: the port flange, a runner sweeping back into the log.
            m.Current = Hot;
            E.Prism(m, P(-0.16f, 0.6f, ze - 0.02f), Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, E.RoundRect(-0.05f, -0.036f, 0.05f, 0.036f, 0.016f), 0f, 0.012f, 0f, 0.003f);
            E.Sweep(m, E.Bend(0.075f, 10, P(-0.168f, 0.6f, ze - 0.02f), P(-0.25f, 0.6f, ze - 0.02f), P(-0.25f, 0.6f, ze + 0.07f)), 0.031f, 24);
            Tube(m, P(-0.25f, 0.6f, 0f), P(-0.25f, 0.6f, IL), 0.045f, 48);
            foreach (float dz in new[] { -0.04f, 0.04f }) K.Bolt(m, P(-0.172f, 0.6f, ze - 0.02f + dz), -Vector3.UnitX, 0.0045f);
            // Intake manifold, one casting: the log below the exhaust, a runner rising to its port in the head.
            m.Current = CastAl;
            E.Prism(m, P(-0.16f, 0.59f, zi), Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, E.RoundRect(-0.034f, -0.024f, 0.034f, 0.024f, 0.012f), 0f, 0.008f, 0f, 0.003f);
            E.Sweep(m, E.Bend(0.035f, 8, P(-0.21f, 0.455f, zi), P(-0.21f, 0.545f, zi), P(-0.162f, 0.59f, zi)), 0.021f, 24);
            Tube(m, P(-0.21f, 0.45f, 0f), P(-0.21f, 0.45f, IL), 0.035f, 48);
            foreach (float dz in new[] { -0.027f, 0.027f }) K.Bolt(m, P(-0.168f, 0.59f, zi + dz), -Vector3.UnitX, 0.0035f);
        }

        private static void InlineStart(Mesh m)
        {
            // Timing case: a cast cover on its flange, bolted round the edge; the crank nose's boss.
            m.Current = Alu;
            Ext(m, E.RoundRect(-0.182f, 0f, 0.182f, 0.565f, 0.05f, 8), -0.014f, 0f, 0.003f);
            E.PrismRound(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.RoundRect(-0.165f, 0.015f, 0.165f, 0.55f, 0.05f, 8), -0.014f, -0.07f, 0.024f);
            foreach (var p in E.Along(E.RoundRect(-0.174f, 0.008f, 0.174f, 0.557f, 0.045f, 8), 0.085f)) K.Bolt(m, P(p.X, p.Y, -0.014f), -Vector3.UnitZ, 0.004f);
            m.Current = Alu;
            E.Lathe(m, P(0f, IC, -0.07f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.09f), V2(0.004f, 0.09f), V2(0.01f, 0.078f), V2(0.01f, 0f) });
            m.Current = CastAl;
            E.PrismRound(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.RoundRect(-0.16f, 0.563f, 0.16f, 0.64f, 0.03f, 6), 0f, -0.045f, 0.022f);
            m.Current = Alu;
            ICover(m, -0.06f, 0f, true, false);
            IFins(m, -0.06f, 0f, -1);
            K.Eye(m, P(0.13f, 0.655f, -0.015f), Vector3.UnitX);
            K.DataPlate(m, P(0.07f, 0.3f, -0.07f), -Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            // Crank pulley and damper.
            m.Current = Alu;
            E.Lathe(m, P(0f, IC, -0.08f), -Vector3.UnitZ, new[] { V2(0f, 0.045f), V2(0.02f, 0.045f) });
            Pulley(m, P(0f, IC, 0f), -0.117f, -0.098f, 0.07f);
            m.Current = Black;
            E.Lathe(m, P(0f, IC, -0.117f), -Vector3.UnitZ, new[] { V2(0f, 0.083f), V2(0.014f, 0.083f), V2(0.018f, 0.079f), V2(0.018f, 0.048f), V2(0.012f, 0.042f), V2(0.012f, 0f) });
            K.Hex(m, P(0f, IC, -0.129f), -Vector3.UnitZ, 0.022f, 0.014f);
            // Water pump: a cast body, its pulley, the inlet neck flanged for the radiator hose.
            m.Current = Alu;
            E.Lathe(m, P(0f, 0.42f, -0.07f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.058f), V2(0.012f, 0.058f), V2(0.024f, 0.048f), V2(0.028f, 0.03f), V2(0.028f, 0f) });
            m.Current = Alu;
            Pulley(m, P(0f, 0.42f, 0f), -0.117f, -0.098f, 0.06f);
            K.Hex(m, P(0f, 0.42f, -0.117f), -Vector3.UnitZ, 0.014f, 0.01f);
            m.Current = Alu;
            E.Sweep(m, E.Bend(0.02f, 6, P(-0.03f, 0.42f, -0.085f), P(-0.132f, 0.42f, -0.085f)), 0.022f, 24);
            E.Lathe(m, P(-0.128f, 0.42f, -0.085f), -Vector3.UnitX, new[] { V2(0f, 0.022f), V2(0.004f, 0.034f), V2(0.012f, 0.034f), V2(0.014f, 0.032f), V2(0.014f, 0f) }, 32);
            foreach (float y in new[] { -0.026f, 0.026f }) K.Bolt(m, P(-0.142f, 0.42f + y, -0.085f), -Vector3.UnitX, 0.0035f);
            // Generator on its bracket, pulley in the belt plane, lead to the regulator.
            m.Current = Alu;
            E.Lathe(m, P(0.25f, 0.4f, -0.09f), Vector3.UnitZ, new[] { V2(0f, 0.03f), V2(0f, 0.056f), V2(0.01f, 0.065f), V2(0.14f, 0.065f), V2(0.15f, 0.056f), V2(0.15f, 0f) });
            foreach (float z in new[] { -0.07f, 0.03f }) E.Lathe(m, P(0.25f, 0.4f, z), Vector3.UnitZ, new[] { V2(0f, 0.065f), V2(0.002f, 0.068f), V2(0.01f, 0.068f), V2(0.012f, 0.065f) });
            Tube(m, P(0.25f, 0.4f, -0.1f), P(0.25f, 0.4f, -0.09f), 0.03f, 24);
            Pulley(m, P(0.25f, 0.4f, 0f), -0.117f, -0.098f, 0.045f);
            m.Current = Alu;
            Box(m, P(0.17f, 0.37f, -0.06f), P(0.2f, 0.43f, -0.02f));
            Belt(m, new[] { new Vector2(0f, IC), new Vector2(0.25f, 0.4f), new Vector2(0f, 0.42f) }, new[] { 0.07f, 0.045f, 0.06f }, -0.115f, -0.1f);
            m.Current = Black;
            E.Prism(m, P(0.17f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, E.RoundRect(-0.065f, 0.08f, -0.005f, 0.2f, 0.008f), 0f, 0.03f, 0f, 0.005f);   // regulator
            K.Receptacle(m, P(0.25f, 0.335f, -0.02f), -Vector3.UnitY);
            K.Receptacle(m, P(0.185f, 0.2f, -0.035f), Vector3.UnitY);
            K.Cable(m, 0.006f, P(0.25f, 0.29f, -0.02f), P(0.25f, 0.27f, -0.03f), P(0.185f, 0.27f, -0.035f), P(0.185f, 0.25f, -0.035f));
            K.Receptacle(m, P(0.185f, 0.14f, -0.065f), -Vector3.UnitZ, capped: true);
            // Distributor on its bracket; the conduit comes forward and down into the cap.
            m.Current = Alu;
            Box(m, P(0.17f, 0.5f, -0.08f), P(0.21f, 0.53f, -0.04f));
            E.Lathe(m, P(0.235f, 0.48f, -0.06f), Vector3.UnitY, new[] { V2(0f, 0.02f), V2(0.006f, 0.028f), V2(0.12f, 0.028f) }, 32);
            m.Current = Black;
            E.Lathe(m, P(0.235f, 0.6f, -0.06f), Vector3.UnitY, new[] { V2(0f, 0.04f), V2(0.024f, 0.04f), V2(0.035f, 0.03f), V2(0.035f, 0f) }, 32);
            m.Current = Pipe;
            E.Sweep(m, E.Bend(0.03f, 8, ConduitI, P(0.24f, 0.7f, -0.06f), P(0.236f, 0.632f, -0.06f)), 0.022f, 24);
            K.Clamp(m, P(0.24f, 0.7f, -0.02f), Vector3.UnitZ, 0.022f);
            // The manifold's front end, closed in a dome.
            m.Current = Hot;
            E.Lathe(m, P(-0.25f, 0.6f, 0f), -Vector3.UnitZ, new[] { V2(0f, 0.045f), V2(0.014f, 0.043f), V2(0.028f, 0.033f), V2(0.036f, 0.018f), V2(0.04f, 0f) });
            // Intake manifold forward to the carburettor, float chamber with its fuel union, oil-bath air cleaner.
            m.Current = CastAl;
            Tube(m, P(-0.21f, 0.45f, 0f), P(-0.21f, 0.45f, -0.05f), 0.035f, 48);
            Ext(m, E.RoundRect(-0.255f, 0.385f, -0.165f, 0.515f, 0.02f), -0.06f, -0.05f, 0.002f);
            Ext(m, E.RoundRect(-0.25f, 0.39f, -0.17f, 0.51f, 0.022f), -0.13f, -0.06f, 0.006f);
            E.Lathe(m, P(-0.21f, 0.39f, -0.095f), -Vector3.UnitY, new[] { V2(0f, 0.032f), V2(0.05f, 0.032f), V2(0.06f, 0.024f), V2(0.06f, 0f) }, 32);
            K.Hex(m, P(-0.242f, 0.355f, -0.095f), -Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Polished;
            E.OBox(m, P(-0.165f, 0.5f, -0.1f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.004f, 0.006f, 0.03f);
            m.Current = Alu;
            E.Lathe(m, P(-0.21f, 0.45f, -0.13f), -Vector3.UnitZ, new[]
            {
                V2(0f, 0.045f), V2(0.004f, 0.064f), V2(0.01f, 0.07f), V2(0.055f, 0.07f), V2(0.057f, 0.076f), V2(0.068f, 0.076f),
                V2(0.07f, 0.07f), V2(0.076f, 0.062f), V2(0.08f, 0.045f), V2(0.082f, 0f),
            });
            K.Hex(m, P(-0.21f, 0.45f, -0.212f), -Vector3.UnitZ, 0.012f, 0.01f);
        }

        private static void InlineOutput(Mesh m)
        {
            // The game puts the driveshaft port 0.35 behind the last cylinder, so the block runs on as a rear gear
            // case (no cylinder in it) and the flywheel housing at its end is as shallow as the other layouts'.
            const float ge = 0.24f;
            m.Current = Paint;
            Ext(m, E.Rounded(new[] { V2(-0.14f, 0f), V2(0.14f, 0f), V2(0.14f, 0.085f), V2(-0.14f, 0.085f) }, new[] { 0.04f, 0.04f, 0f, 0f }, 8), 0f, ge - 0.03f, 0.012f);
            Ext(m, E.RoundRect(-0.182f, 0.08f, 0.182f, 0.1f, 0.005f, 3), 0f, ge);
            InlineBlock(m, 0f, ge, false);
            Ext(m, E.Rounded(new[] { V2(-0.18f, 0f), V2(0.18f, 0f), V2(0.18f, 0.565f), V2(-0.18f, 0.565f) }, new[] { 0.04f, 0.04f, 0.02f, 0.02f }, 8), ge - 0.03f, ge, 0.005f);
            m.Current = Dark;
            Ext(m, E.RoundRect(-0.152f, 0.557f, 0.152f, 0.563f, 0f), 0f, ge - 0.03f, 0f);
            m.Current = CastAl;
            E.PrismRound(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.RoundRect(-0.16f, 0.563f, 0.16f, 0.64f, 0.03f, 6), 0f, ge, 0.022f);
            foreach (float s in new[] { -1f, 1f })
            {
                foreach (float z in new[] { 0.05f, 0.17f }) K.Bolt(m, P(s * 0.135f, 0.64f, z), Vector3.UnitY, 0.006f);
                foreach (float z in new[] { 0.05f, 0.15f }) K.Bolt(m, P(s * 0.176f, 0.08f, z), -Vector3.UnitY, 0.0045f);
            }
            // Gear case cover on the +x side, bolted round.
            m.Current = Paint;
            E.Prism(m, P(0.13f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, E.RoundRect(0.03f, 0.33f, 0.19f, 0.53f, 0.03f), 0f, 0.012f, 0f, 0.004f);
            foreach (var p in E.Along(E.RoundRect(0.042f, 0.342f, 0.178f, 0.518f, 0.022f), 0.06f)) K.Bolt(m, P(0.142f, p.Y, p.X), Vector3.UnitX, 0.0035f);
            m.Current = Alu;
            ICover(m, 0f, 0.17f, false, false);
            IFins(m, 0f, 0.17f, 0);
            ICover(m, 0.17f, 0.23f, false, true);
            IFins(m, 0.17f, 0.23f, 1);
            K.DataPlate(m, P(-0.1f, 0.5f, ge), Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            // Flywheel housing: the open face with its bolt ring is the driveshaft port.
            var port = Vanilla(Layout.Inline).Port;
            Housing(m, new Vector3(0f, IC, ge), port.Z, 0.22f, 0.25f, 0.265f, 0.2f, 12);
            // Starter on the -x side, its nose into the housing: field frame with its band, end cap; solenoid; lead
            // to the junction box.
            m.Current = Alu;
            E.Lathe(m, P(-0.27f, 0.1f, ge + 0.03f), -Vector3.UnitZ, new[]
            {
                V2(0f, 0.03f), V2(0.004f, 0.046f), V2(0.014f, 0.05f), V2(0.018f, 0.055f), V2(0.17f, 0.055f), V2(0.172f, 0.058f), V2(0.186f, 0.058f),
                V2(0.188f, 0.055f), V2(0.225f, 0.055f), V2(0.238f, 0.045f), V2(0.245f, 0.03f), V2(0.245f, 0f),
            });
            m.Current = Black;
            E.Lathe(m, P(-0.27f, 0.175f, 0.1f), Vector3.UnitZ, new[] { V2(0f, 0.022f), V2(0.006f, 0.03f), V2(0.114f, 0.03f), V2(0.12f, 0.022f), V2(0.12f, 0f) }, 32);
            K.Hex(m, P(-0.27f, 0.205f, 0.17f), Vector3.UnitY, 0.008f, 0.008f);
            E.Prism(m, P(0f, 0.435f, 0.295f), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, E.RoundRect(-0.06f, -0.035f, 0.06f, 0.035f, 0.012f), 0f, 0.05f, 0f, 0.004f);
            K.Receptacle(m, P(-0.06f, 0.46f, 0.295f), -Vector3.UnitX);
            K.Receptacle(m, P(0.02f, 0.485f, 0.295f), Vector3.UnitY, capped: true);
            K.Cable(m, 0.006f, P(-0.105f, 0.46f, 0.295f), P(-0.2f, 0.46f, 0.295f), P(-0.27f, 0.3f, 0.17f), P(-0.27f, 0.213f, 0.17f));
            // The manifold sweeps out to its outlet flange.
            m.Current = Hot;
            E.Sweep(m, E.Bend(0.05f, 10, P(-0.25f, 0.6f, 0f), P(-0.25f, 0.6f, 0.06f), P(-0.322f, 0.6f, 0.06f)), 0.045f, 32);
            E.Lathe(m, P(-0.305f, 0.6f, 0.06f), -Vector3.UnitX, new[] { V2(0f, 0.045f), V2(0.014f, 0.062f), V2(0.018f, 0.07f), V2(0.03f, 0.07f), V2(0.03f, 0.035f) });
            HexCircle(m, P(-0.335f, 0.6f, 0.06f), -Vector3.UnitX, 0.058f, 4, 0.005f);
            m.Current = Dark;
            Tube(m, P(-0.335f, 0.6f, 0.06f), P(-0.336f, 0.6f, 0.06f), 0.035f, 24);
            // Intake manifold and conduit ends closed.
            m.Current = CastAl;
            E.Lathe(m, P(-0.21f, 0.45f, 0f), Vector3.UnitZ, new[] { V2(0f, 0.035f), V2(0.01f, 0.033f), V2(0.02f, 0.025f), V2(0.026f, 0.012f), V2(0.028f, 0f) });
            m.Current = Pipe;
            Tube(m, ConduitI, ConduitI + Vector3.UnitZ * 0.02f, 0.022f, 24);
            K.Hex(m, ConduitI + Vector3.UnitZ * 0.02f, Vector3.UnitZ, 0.026f, 0.012f);
            // Oil filler.
            m.Current = Pipe;
            E.Sweep(m, E.Bend(0.025f, 8, P(0.12f, 0.48f, 0.04f), P(0.12f, 0.48f, 0.08f), P(0.12f, 0.56f, 0.08f)), 0.02f, 24);
            m.Current = Polished;
            E.Lathe(m, P(0.12f, 0.556f, 0.08f), Vector3.UnitY, new[] { V2(0f, 0.022f), V2(0.003f, 0.028f), V2(0.015f, 0.028f), V2(0.019f, 0.022f), V2(0.019f, 0f) }, 32);
            // Oil filter on the +x side.
            m.Current = Alu;
            Box(m, P(0.17f, 0.12f, 0f), P(0.2f, 0.22f, 0.04f));
            m.Current = Alu;
            E.Lathe(m, P(0.2f, 0.17f, 0.02f), Vector3.UnitX, new[] { V2(0f, 0.04f), V2(0.004f, 0.045f), V2(0.075f, 0.045f), V2(0.087f, 0.036f), V2(0.09f, 0.02f), V2(0.09f, 0f) });
            K.Hex(m, P(0.29f, 0.17f, 0.02f), Vector3.UnitX, 0.014f, 0.01f);
        }

        // ================================================================================================
        // V: pitch 0.14 for a pair, crank axis y 0.209, banks 30° each side of vertical. Intake manifold in the
        // valley, exhaust and plugs outboard, one ignition conduit per bank.
        // ================================================================================================

        private const float VL = 0.14f, VC = 0.209359f;
        private static readonly Vector3 VO = new(0f, VC, 0f);
        // The bank's lean from vertical: 30 degrees for the V, 90 for the flat. Set by Build before every piece, and per thread:
        // kits bake several at a time, and a shared value let the flat's bake change the V's lean mid-build (wrong V atlas).
        [ThreadStatic] private static float bankS, bankC;
        private static Vector3 Dir(float s) => new(bankS * s, bankC, 0f);
        private static Vector3 Out(float s) { var d = Dir(s); return s * new Vector3(d.Y, -d.X, 0f); }
        private static Vector3 BP(float s, float t, float a, float z) => VO + Dir(s) * t + Out(s) * a + Vector3.UnitZ * z;
        private static void BankBox(Mesh m, float s, float t0, float t1, float w, float z0, float z1) =>
            E.OBox(m, BP(s, (t0 + t1) * 0.5f, 0f, (z0 + z1) * 0.5f), Out(s), Dir(s), Vector3.UnitZ, w * 0.5f, (t1 - t0) * 0.5f, (z1 - z0) * 0.5f);

        private static Vector2 V2(float x, float y) => new(x, y);

        /// <summary>An outline in the x/y plane extruded along z; an end on a joint between pieces stays sharp.</summary>
        private static void Ext(Mesh m, Vector2[] outline, float z0, float z1, float bevel = 0.003f) =>
            E.Prism(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, outline, z0, z1, OnJoint(z0) ? 0f : bevel, OnJoint(z1) ? 0f : bevel, !OnJoint(z0), !OnJoint(z1));

        /// <summary>An outline in a bank's section (across, up the bank from the crank) extruded along z.</summary>
        private static void BankExt(Mesh m, float s, Vector2[] outline, float z0, float z1, float bevel = 0.003f) =>
            E.Prism(m, VO, Out(s), Dir(s), Vector3.UnitZ, outline, z0, z1, OnJoint(z0) ? 0f : bevel, OnJoint(z1) ? 0f : bevel, !OnJoint(z0), !OnJoint(z1));

        /// <summary>1 at z = at, easing to 0 `half` either side: where a cover or a head is cut back.</summary>
        private static float Bay(float z, float at, float half)
        {
            float d = MathF.Abs(z - at) / half;
            return d >= 1f ? 0f : 0.5f + 0.5f * MathF.Cos(d * MathF.PI);
        }

        /// <summary>A valve cover from z0 to z1 in a section frame (at(up, across, z)): a cast dome from -lo to hi
        /// across, standing h from t0; notched, it is scalloped by cutLo at zLo on the low side and cutHi at zHi on
        /// the high side.</summary>
        private static void CoverLoft(Mesh m, Func<float, float, float, Vector3> at, float t0, float h, float lo, float hi,
                                      float cutLo, float zLo, float cutHi, float zHi, float z0, float z1, bool notched, bool capLo, bool capHi,
                                      bool domeLo = false, bool domeHi = false)
        {
            // domeLo / domeHi: the whole run is the cover's closed end, drawn in to nothing at z0 / z1.
            bool dome = domeLo || domeHi;
            int nz = notched ? 32 : dome ? 14 : 1, nu = 28;
            float Fade(float z)
            {
                if (!dome) return 1f;
                float d = Math.Clamp(domeLo ? (z1 - z) / (z1 - z0) : (z - z0) / (z1 - z0), 0f, 0.9995f);
                return MathF.Pow(1f - MathF.Pow(d, 2.6f), 0.42f);
            }
            float Station(int i)
            {
                float u = (float)i / nz;
                if (domeLo) return z1 - (z1 - z0) * MathF.Cos(u * MathF.PI * 0.5f);
                if (domeHi) return z0 + (z1 - z0) * MathF.Sin(u * MathF.PI * 0.5f);
                return z0 + (z1 - z0) * u;
            }
            (float c, float hw) Span(float z)
            {
                float a = -(lo - (notched ? cutLo * Bay(z, zLo, 0.034f) : 0f)), b = hi - (notched ? cutHi * Bay(z, zHi, 0.032f) : 0f);
                return ((a + b) * 0.5f, (b - a) * 0.5f * Fade(z));
            }
            Vector3 Pt(float z, float th)
            {
                var (c, hw) = Span(z);
                float cs = MathF.Cos(th), sn = MathF.Max(0f, MathF.Sin(th));
                return at(t0 + h * Fade(z) * MathF.Pow(sn, 0.42f), c + hw * MathF.Sign(cs) * MathF.Pow(MathF.Abs(cs), 0.42f), z);
            }
            Vector3 Nrm(float z, float th)
            {
                float a = Math.Clamp(th, 0.02f, MathF.PI - 0.02f);
                var n = Vector3.Normalize(Vector3.Cross(Pt(z, a + 0.01f) - Pt(z, a - 0.01f), Pt(z + 0.0005f, a) - Pt(z - 0.0005f, a)));
                var (c, _) = Span(z);
                return Vector3.Dot(n, Pt(z, a) - at(t0, c, z)) < 0f ? -n : n;
            }
            for (int i = 0; i < nz; i++)
            {
                float za = Station(i), zb = Station(i + 1);
                for (int k = 0; k < nu; k++)
                {
                    float ta = MathF.PI * k / nu, tb = MathF.PI * (k + 1) / nu;
                    Vector3 naa = Nrm(za, ta), nba = Nrm(zb, ta), nbb = Nrm(zb, tb), nab = Nrm(za, tb);
                    m.Quad(Pt(za, ta), Pt(zb, ta), Pt(zb, tb), Pt(za, tb), naa, nba, nbb, nab, Vector3.Normalize(naa + nba + nbb + nab));
                }
            }
            foreach (var (z, on, n) in new[] { (z0, capLo, -Vector3.UnitZ), (z1, capHi, Vector3.UnitZ) })
            {
                if (!on) continue;
                var (c, _) = Span(z);
                var mid = at(t0 + h * 0.4f, c, z);
                for (int k = 0; k < nu; k++) m.Tri(mid, Pt(z, MathF.PI * k / nu), Pt(z, MathF.PI * (k + 1) / nu), n, n, n, n);
                m.Tri(mid, Pt(z, 0f), Pt(z, MathF.PI), n, n, n, n);
            }
        }

        /// <summary>A head's upper half over one bay of length `pitch` (o, across, up: its section frame; half its
        /// half width), from t0 to t1: cut back on the low side at zLo and on the high side at zHi.</summary>
        private static void HeadLoft(Mesh m, Vector3 o, Vector3 across, Vector3 up, float pitch, float half, float t0, float t1,
                                     float cutLo, float zLo, float cutHi, float zHi)
        {
            var outline = E.Rounded(new[]
            {
                V2(0f, -half), V2(zLo - 0.036f, -half), V2(zLo - 0.026f, -half + cutLo), V2(zLo + 0.026f, -half + cutLo), V2(zLo + 0.036f, -half), V2(pitch, -half),
                V2(pitch, half), V2(zHi + 0.034f, half), V2(zHi + 0.026f, half - cutHi), V2(zHi - 0.026f, half - cutHi), V2(zHi - 0.034f, half), V2(0f, half),
            }, new[] { 0f, 0.008f, 0.01f, 0.01f, 0.008f, 0f, 0f, 0.008f, 0.01f, 0.01f, 0.008f, 0f }, 4);
            E.Prism(m, o, Vector3.UnitZ, across, up, outline, t0, t1, 0f, 0.005f, false, true,
                    (p, q) => (MathF.Abs(p.X) < 1e-4f && MathF.Abs(q.X) < 1e-4f) || (MathF.Abs(p.X - pitch) < 1e-4f && MathF.Abs(q.X - pitch) < 1e-4f));
        }

        private static void Cover(Mesh m, float s, float z0, float z1, bool notched, bool capLo, bool capHi) =>
            CoverLoft(m, (t, a, z) => BP(s, t, a, z), 0.56f, 0.068f, 0.05f, 0.07f, 0.02f, VL * 0.5f, 0.022f, VL * 0.5f, z0, z1, notched, capLo, capHi, capLo, capHi);

        private static void HeadTop(Mesh m, float s) =>
            HeadLoft(m, VO, Out(s), Dir(s), VL, 0.11f, 0.51f, 0.56f, 0.038f, VL * 0.5f, 0.022f, VL * 0.5f);

        /// <summary>An injector from its seat up to the fuel rail at `top`, its plug on the `side` of the body.</summary>
        private static void Injector(Mesh m, Vector3 seat, Vector3 top, Vector3 side)
        {
            var ax = Vector3.Normalize(top - seat);
            float len = Vector3.Distance(seat, top);
            m.Current = Polished;
            E.Lathe(m, seat, ax, new[] { V2(0f, 0.006f), V2(0.012f, 0.006f), V2(0.016f, 0.011f), V2(len - 0.03f, 0.011f), V2(len - 0.026f, 0.008f), V2(len - 0.012f, 0.008f) }, 20);
            m.Current = Pipe;
            E.Lathe(m, top - ax * 0.014f, ax, new[] { V2(0f, 0.0125f), V2(0.004f, 0.014f), V2(0.02f, 0.014f), V2(0.024f, 0.0125f) }, 20);
            m.Current = Black;
            E.OBox(m, seat + ax * (len * 0.5f) + side * 0.016f, Vector3.UnitZ, ax, side, 0.007f, 0.012f, 0.008f);
            m.Current = CastAl;
            E.Lathe(m, seat - ax * 0.002f, ax, new[] { V2(0f, 0.016f), V2(0.005f, 0.016f), V2(0.008f, 0.012f) }, 24);
        }

        /// <summary>A flanged pulley on a z axis, its belt face at radius r between z0 (front) and z1.</summary>
        private static void Pulley(Mesh m, Vector3 c, float z0, float z1, float r)
        {
            float w = MathF.Abs(z1 - z0), f = 0.007f;
            E.Lathe(m, new Vector3(c.X, c.Y, Math.Min(z0, z1)), Vector3.UnitZ, new[]
            {
                V2(0f, r * 0.45f), V2(0f, r + f - 0.002f), V2(0.002f, r + f), V2(0.003f, r + f), V2(0.0045f, r - 0.001f),
                V2(w - 0.0045f, r - 0.001f), V2(w - 0.003f, r + f), V2(w - 0.002f, r + f), V2(w, r + f - 0.002f), V2(w, r * 0.45f),
            });
        }

        private static void VCylinder(Mesh m)
        {
            float zc = VL * 0.5f;
            // Sump: a cast pan, round at the chines, finned along its sides; its flange bolted up to the crankcase.
            m.Current = Paint;
            Ext(m, E.Rounded(new[] { V2(-0.17f, 0f), V2(0.17f, 0f), V2(0.17f, 0.09f), V2(-0.17f, 0.09f) }, new[] { 0.04f, 0.04f, 0f, 0f }, 8), 0f, VL);
            Ext(m, E.RoundRect(-0.232f, 0.085f, 0.232f, 0.1f, 0.005f, 3), 0f, VL);
            // Crankcase and both banks, one casting; the water jackets swell out of each bank round its bore.
            VBlock(m, 0f, VL, true);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Paint;
                for (int k = 0; k < 3; k++)
                    Box(m, P(Math.Min(s * 0.166f, s * 0.18f), 0.034f + k * 0.016f, 0f), P(Math.Max(s * 0.166f, s * 0.18f), 0.04f + k * 0.016f, VL));
                foreach (float z in new[] { 0.04f, 0.1f }) K.Bolt(m, P(s * 0.222f, 0.1f, z), Vector3.UnitY, 0.0045f);
                // Inspection cover: a round-cornered plate, bolted at the corners.
                m.Current = Paint;
                E.Prism(m, P(s * 0.22f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, s * Vector3.UnitX, E.RoundRect(0.026f, 0.15f, 0.114f, 0.29f, 0.014f), 0f, 0.008f, 0f, 0.003f);
                foreach (float y in new[] { 0.164f, 0.276f })
                    foreach (float z in new[] { 0.04f, 0.1f }) K.Bolt(m, P(s * 0.228f, y, z), s * Vector3.UnitX, 0.0035f);
                m.Current = Brass;
                E.Lathe(m, BP(s, 0.3f, 0.136f, zc), Out(s), new[] { V2(0f, 0.021f), V2(0.003f, 0.021f), V2(0.003f, 0.017f), V2(0.0015f, 0.015f), V2(0.0015f, 0f) }, 24);
                // Gasket, head, the studs' nuts on washers.
                m.Current = Dark;
                BankExt(m, s, E.RoundRect(-0.103f, 0.458f, 0.103f, 0.464f, 0f), 0f, VL, 0f);
                m.Current = CastAl;
                BankExt(m, s, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.51f, 0.006f, 3), 0f, VL);
                HeadTop(m, s);
                foreach (float a in new[] { -0.092f, 0.092f })
                    foreach (float z in new[] { 0.018f, 0.122f }) K.Bolt(m, BP(s, 0.56f, a, z), Dir(s), 0.0055f);
                // Rocker cover: one domed casting down the bank on its flange, a nut over each bay.
                m.Current = Alu;
                Cover(m, s, 0f, VL, true, false, false);
                K.Bolt(m, BP(s, 0.56f, 0.062f, zc), Dir(s), 0.005f);
                // Plug in its well, boot, lead into the bank's conduit.
                var o = Out(s);
                var plug = BP(s, 0.536f, 0.088f, zc);
                m.Current = Paint;
                K.Hex(m, plug, o, 0.011f, 0.012f);
                m.Current = Polished;
                Tube(m, plug + o * 0.012f, plug + o * 0.036f, 0.007f, 16);
                m.Current = Rubber;
                E.Lathe(m, plug + o * 0.032f, o, new[] { V2(0f, 0.008f), V2(0.004f, 0.0115f), V2(0.024f, 0.0115f), V2(0.03f, 0.007f) }, 16);
                K.Cable(m, 0.005f, BP(s, 0.536f, 0.146f, zc), BP(s, 0.6f, 0.2f, zc), BP(s, 0.6f, 0.18f, zc));
                m.Current = Pipe;
                Tube(m, BP(s, 0.6f, 0.16f, 0f), BP(s, 0.6f, 0.16f, VL), 0.02f, 24);
                // Fuel rail along the valley side of the cover, an injector down from it into the head's cutout.
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, 0f), BP(s, 0.602f, -0.066f, VL), 0.009f, 24);
                Injector(m, BP(s, 0.508f, -0.094f, zc), BP(s, 0.602f, -0.066f, zc), -Out(s));
                m.Current = Hot;
                E.Prism(m, BP(s, 0.475f, 0.11f, zc - 0.02f), Vector3.UnitZ, Dir(s), o, E.RoundRect(-0.046f, -0.036f, 0.046f, 0.036f, 0.016f), 0f, 0.012f, 0f, 0.003f);
                E.Sweep(m, E.Bend(0.07f, 10, BP(s, 0.475f, 0.118f, zc - 0.02f), BP(s, 0.475f, 0.2f, zc - 0.02f), BP(s, 0.475f, 0.2f, zc + 0.07f)), 0.029f, 24);
                Tube(m, BP(s, 0.475f, 0.2f, 0f), BP(s, 0.475f, 0.2f, VL), 0.04f, 48);
                foreach (float dz in new[] { -0.037f, 0.037f }) K.Bolt(m, BP(s, 0.475f, 0.122f, zc - 0.02f + dz), o, 0.0045f);
                // Intake: a short cast runner from the plenum down to the head's valley face.
                m.Current = CastAl;
                E.Prism(m, BP(s, 0.486f, -0.11f, zc), Vector3.UnitZ, Dir(s), -o, E.RoundRect(-0.042f, -0.022f, 0.042f, 0.022f, 0.012f), 0f, 0.01f, 0f, 0.003f);
                E.Sweep(m, E.Bend(0.03f, 8, BP(s, 0.486f, -0.118f, zc), BP(s, 0.486f, -0.15f, zc), P(s * 0.02f, 0.69f, zc)), 0.021f, 24);
                foreach (float dz in new[] { -0.033f, 0.033f }) K.Bolt(m, BP(s, 0.486f, -0.12f, zc + dz), -o, 0.004f);
            }
            m.Current = CastAl;
            Tube(m, P(0f, 0.69f, 0f), P(0f, 0.69f, VL), 0.05f, 48);
        }

        private static void VStart(Mesh m)
        {
            // Timing case: a cast cover on its flange, bolted round the edge; the crank nose's boss.
            m.Current = Alu;
            Ext(m, E.RoundRect(-0.25f, 0f, 0.25f, 0.37f, 0.06f, 8), -0.014f, 0f, 0.003f);
            E.PrismRound(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.RoundRect(-0.235f, 0.025f, 0.235f, 0.355f, 0.06f, 8), -0.014f, -0.08f, 0.026f);
            foreach (var p in E.Along(E.RoundRect(-0.242f, 0.018f, 0.242f, 0.362f, 0.055f, 8), 0.075f)) K.Bolt(m, P(p.X, p.Y, -0.014f), -Vector3.UnitZ, 0.004f);
            m.Current = Alu;
            E.Lathe(m, P(0f, VC, -0.08f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.1f), V2(0.004f, 0.1f), V2(0.012f, 0.085f), V2(0.012f, 0f) });
            K.DataPlate(m, P(-0.15f, 0.31f, -0.08f), -Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            // The block's front: the same casting carried forward to a flat machined face.
            m.Current = Paint;
            VBlock(m, -0.045f, 0f, false, capLo: true);
            foreach (float s in new[] { -1f, 1f })
            {
                // Bank end: the block and head's front, the cover's end, the cam drive's round housing and its cap.
                m.Current = Paint;
                m.Current = CastAl;
                E.PrismRound(m, VO, Out(s), Dir(s), Vector3.UnitZ, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.56f, 0.03f, 6), 0f, -0.045f, 0.024f);
                m.Current = Alu;
                Cover(m, s, -0.055f, 0f, false, true, false);
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, -0.03f), BP(s, 0.602f, -0.066f, 0f), 0.009f, 24);
                K.Hex(m, BP(s, 0.602f, -0.066f, -0.03f), -Vector3.UnitZ, 0.012f, 0.01f);
                m.Current = Alu;
                E.Lathe(m, BP(s, 0.42f, 0f, -0.03f), -Vector3.UnitZ, new[] { V2(0f, 0.1f), V2(0.022f, 0.1f), V2(0.03f, 0.092f), V2(0.03f, 0.062f), V2(0.036f, 0.062f), V2(0.04f, 0.056f), V2(0.04f, 0f) });
                K.BoltCircle(m, BP(s, 0.42f, 0f, -0.06f), -Vector3.UnitZ, 0.077f, 6, 0.004f);
                K.Eye(m, BP(s, 0.575f, 0.1f, -0.015f), Vector3.UnitX);
                // Water pump: a cast volute on the case, its inlet neck flanged for the hose.
                m.Current = Alu;
                E.Lathe(m, P(s * 0.15f, 0.12f, -0.08f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.058f), V2(0.012f, 0.058f), V2(0.024f, 0.05f), V2(0.03f, 0.03f), V2(0.03f, 0f) });
                E.Sweep(m, E.Bend(0.02f, 6, P(s * 0.17f, 0.12f, -0.092f), P(s * 0.262f, 0.12f, -0.092f)), 0.022f, 24);
                E.Lathe(m, P(s * 0.258f, 0.12f, -0.092f), s * Vector3.UnitX, new[] { V2(0f, 0.022f), V2(0.004f, 0.034f), V2(0.012f, 0.034f), V2(0.014f, 0.032f), V2(0.014f, 0f) }, 32);
                foreach (float y in new[] { -0.026f, 0.026f }) K.Bolt(m, P(s * 0.272f, 0.12f + y, -0.092f), s * Vector3.UnitX, 0.0035f);
                // Magneto on its bracket, the bank's conduit forward and down into its cap.
                var c = new Vector3(s * 0.165f, 0.495f, -0.11f);
                m.Current = Alu;
                Box(m, P(c.X - 0.04f, 0.36f, -0.08f), P(c.X + 0.04f, 0.445f, -0.04f));
                m.Current = Black;
                E.Prism(m, c - Vector3.UnitY * 0.05f, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, E.RoundRect(-0.045f, -0.05f, 0.045f, 0.05f, 0.016f), 0f, 0.1f, 0.004f, 0.006f);
                E.Lathe(m, P(c.X, 0.545f, c.Z), Vector3.UnitY, new[] { V2(0f, 0.036f), V2(0.018f, 0.036f), V2(0.026f, 0.03f), V2(0.026f, 0f) }, 32);
                var cd = BP(s, 0.6f, 0.16f, 0f);
                m.Current = Pipe;
                E.Sweep(m, E.Bend(0.03f, 8, cd, P(cd.X, cd.Y, -0.11f), P(c.X, 0.61f, -0.11f), P(c.X, 0.568f, -0.11f)), 0.02f, 24);
                K.Clamp(m, P(cd.X, cd.Y, -0.05f), Vector3.UnitZ, 0.02f);
                // The manifold's front end, closed in a dome.
                m.Current = Hot;
                E.Lathe(m, BP(s, 0.475f, 0.2f, 0f), -Vector3.UnitZ, new[] { V2(0f, 0.04f), V2(0.012f, 0.038f), V2(0.024f, 0.03f), V2(0.032f, 0.016f), V2(0.035f, 0f) });
            }
            // Crank pulley and damper; generator; belt over crank, generator and the right pump's pulley.
            m.Current = Alu;
            E.Lathe(m, P(0f, VC, -0.092f), -Vector3.UnitZ, new[] { V2(0f, 0.05f), V2(0.018f, 0.05f) });
            Pulley(m, P(0f, VC, 0f), -0.127f, -0.108f, 0.075f);
            m.Current = Black;
            E.Lathe(m, P(0f, VC, -0.127f), -Vector3.UnitZ, new[] { V2(0f, 0.088f), V2(0.014f, 0.088f), V2(0.018f, 0.084f), V2(0.018f, 0.05f), V2(0.012f, 0.044f), V2(0.012f, 0f) });
            K.Hex(m, P(0f, VC, -0.139f), -Vector3.UnitZ, 0.022f, 0.014f);
            m.Current = Alu;
            Pulley(m, P(0.15f, 0.12f, 0f), -0.127f, -0.108f, 0.05f);
            E.Lathe(m, P(0.32f, 0.26f, -0.1f), Vector3.UnitZ, new[] { V2(0f, 0.03f), V2(0f, 0.052f), V2(0.008f, 0.06f), V2(0.092f, 0.06f), V2(0.1f, 0.052f), V2(0.1f, 0f) });
            foreach (float z in new[] { -0.08f, -0.02f }) E.Lathe(m, P(0.32f, 0.26f, z), Vector3.UnitZ, new[] { V2(0f, 0.06f), V2(0.002f, 0.063f), V2(0.01f, 0.063f), V2(0.012f, 0.06f) });
            Pulley(m, P(0.32f, 0.26f, 0f), -0.127f, -0.108f, 0.045f);
            m.Current = Alu;
            Box(m, P(0.24f, 0.23f, -0.07f), P(0.265f, 0.29f, -0.03f));
            K.Receptacle(m, P(0.32f, 0.32f, -0.05f), Vector3.UnitY, capped: true);
            Belt(m, new[] { new Vector2(0f, VC), new Vector2(0.32f, 0.26f), new Vector2(0.15f, 0.12f) }, new[] { 0.075f, 0.045f, 0.05f }, -0.125f, -0.11f);
            // Plenum forward to the carburettor, air cleaner.
            m.Current = CastAl;
            Tube(m, P(0f, 0.69f, 0f), P(0f, 0.69f, -0.05f), 0.05f, 48);
            Ext(m, E.RoundRect(-0.065f, 0.625f, 0.065f, 0.755f, 0.02f), -0.06f, -0.05f, 0.002f);
            Ext(m, E.RoundRect(-0.058f, 0.632f, 0.058f, 0.748f, 0.024f), -0.13f, -0.06f, 0.006f);
            foreach (float s in new[] { -1f, 1f }) K.Hex(m, P(s * 0.058f, 0.66f, -0.095f), s * Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Alu;
            E.Lathe(m, P(0f, 0.69f, -0.13f), -Vector3.UnitZ, new[]
            {
                V2(0f, 0.05f), V2(0.004f, 0.074f), V2(0.01f, 0.08f), V2(0.07f, 0.08f), V2(0.072f, 0.086f), V2(0.084f, 0.086f),
                V2(0.086f, 0.08f), V2(0.094f, 0.072f), V2(0.1f, 0.05f), V2(0.102f, 0f),
            });
            K.Hex(m, P(0f, 0.69f, -0.232f), -Vector3.UnitZ, 0.012f, 0.01f);
        }

        private static void VOutput(Mesh m)
        {
            // Rear plate and the bank ends.
            m.Current = Paint;
            Ext(m, E.Rounded(new[] { V2(-0.23f, 0f), V2(0.23f, 0f), V2(0.23f, 0.345f), V2(-0.23f, 0.345f) }, new[] { 0.04f, 0.04f, 0.045f, 0.045f }, 8), 0f, 0.02f, 0.004f);
            VBlock(m, 0f, 0.045f, false, capHi: true);   // the block's rear: a flat machined face
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Paint;
                m.Current = CastAl;
                E.PrismRound(m, VO, Out(s), Dir(s), Vector3.UnitZ, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.56f, 0.03f, 6), 0f, 0.045f, 0.024f);
                m.Current = Alu;
                Cover(m, s, 0f, 0.055f, false, false, true);
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, 0f), BP(s, 0.602f, -0.066f, 0.03f), 0.009f, 24);
                K.Hex(m, BP(s, 0.602f, -0.066f, 0.03f), Vector3.UnitZ, 0.012f, 0.01f);
            }
            var port = Vanilla(Layout.V).Port;
            Housing(m, new Vector3(0f, VC, 0.02f), port.Z, 0.27f, 0.29f, 0.3f, 0.22f, 12);
            // Starter low on -x: nose, field frame with its band, end cap; solenoid; lead to the junction box.
            m.Current = Alu;
            E.Lathe(m, P(-0.33f, 0.07f, -0.135f), Vector3.UnitZ, new[]
            {
                V2(0f, 0.03f), V2(0.004f, 0.046f), V2(0.016f, 0.05f), V2(0.02f, 0.055f), V2(0.19f, 0.055f), V2(0.192f, 0.058f), V2(0.204f, 0.058f),
                V2(0.206f, 0.055f), V2(0.225f, 0.055f), V2(0.235f, 0.045f), V2(0.238f, 0f),
            });
            m.Current = Alu;
            Box(m, P(-0.3f, 0.04f, 0.06f), P(-0.26f, 0.1f, 0.1f));
            m.Current = Black;
            E.Lathe(m, P(-0.33f, 0.145f, -0.08f), Vector3.UnitZ, new[] { V2(0f, 0.022f), V2(0.006f, 0.03f), V2(0.114f, 0.03f), V2(0.12f, 0.022f), V2(0.12f, 0f) }, 32);
            K.Hex(m, P(-0.33f, 0.175f, 0f), Vector3.UnitY, 0.008f, 0.008f);
            E.Prism(m, P(0f, 0.49f, 0.06f), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, E.RoundRect(-0.06f, -0.03f, 0.06f, 0.03f, 0.01f), 0f, 0.05f, 0f, 0.004f);
            K.Receptacle(m, P(-0.06f, 0.515f, 0.06f), -Vector3.UnitX);
            K.Receptacle(m, P(0.02f, 0.54f, 0.06f), Vector3.UnitY, capped: true);
            K.Cable(m, 0.006f, P(-0.105f, 0.515f, 0.06f), P(-0.2f, 0.5f, 0.06f), P(-0.33f, 0.3f, 0.04f), P(-0.33f, 0.183f, 0f));
            foreach (float s in new[] { -1f, 1f })
            {
                // The manifold runs on to its outlet flange.
                m.Current = Hot;
                Tube(m, BP(s, 0.475f, 0.2f, 0f), BP(s, 0.475f, 0.2f, 0.1f), 0.04f, 48);
                E.Lathe(m, BP(s, 0.475f, 0.2f, 0.085f), Vector3.UnitZ, new[] { V2(0f, 0.04f), V2(0.014f, 0.056f), V2(0.018f, 0.062f), V2(0.03f, 0.062f), V2(0.03f, 0.03f) });
                HexCircle(m, BP(s, 0.475f, 0.2f, 0.115f), Vector3.UnitZ, 0.051f, 4, 0.005f);
                m.Current = Dark;
                Tube(m, BP(s, 0.475f, 0.2f, 0.115f), BP(s, 0.475f, 0.2f, 0.116f), 0.03f, 24);
                // Conduit end blanked.
                m.Current = Pipe;
                Tube(m, BP(s, 0.6f, 0.16f, 0f), BP(s, 0.6f, 0.16f, 0.02f), 0.02f, 24);
                K.Hex(m, BP(s, 0.6f, 0.16f, 0.02f), Vector3.UnitZ, 0.024f, 0.012f);
            }
            m.Current = CastAl;
            E.Lathe(m, P(0f, 0.69f, 0f), Vector3.UnitZ, new[] { V2(0f, 0.05f), V2(0.012f, 0.048f), V2(0.024f, 0.038f), V2(0.032f, 0.02f), V2(0.035f, 0f) });
        }

        // ================================================================================================
        // Flat: the V opened to 180 degrees (user, 2026-12-28: "the cylinders are opposed 180 degrees"). Same pitch,
        // crank height and output as the V, so it stands in for it in the game. Each bank lies level; in the bank
        // frame +a is down (exhaust, plugs, ignition conduit) and -a is up (intake runners over the bank to a plenum
        // above the crankcase, fuel rail, injectors). Shallow sump.
        // ================================================================================================

        private const float FExh = 0.165f, FExhR = 0.034f, FPlenum = 0.43f, FPlenumX = 0.33f;   // one intake manifold over each bank (user, 2026-12-28), not one shared plenum

        /// <summary>The flat's block: both banks and the crankcase between them in one casting, the crankcase humped
        /// over the crank; the jackets swell out of each bank's upper and lower faces.</summary>
        private static void FlatBlock(Mesh m, float z0, float z1, bool bays, bool capLo = false, bool capHi = false)
        {
            Vector2 Swell(Vector2 p)
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    var rel = new Vector3(p.X, p.Y, 0f) - VO;
                    float t = Vector3.Dot(rel, Dir(s)), a = Vector3.Dot(rel, Out(s));
                    var o = Out(s);
                    if (MathF.Abs(MathF.Abs(a) - 0.1f) < 0.0015f && t > 0.26f)
                        return V2(o.X, o.Y) * (MathF.Sign(a) * 0.035f * Ramp(0.28f, 0.315f, t) * (1f - Ramp(0.40f, 0.445f, t)));
                }
                return Vector2.Zero;
            }
            float lo = VC - 0.1f, hi = VC + 0.1f;
            BlockLoft(m,
                new[] { V2(-0.46f, lo), V2(0.46f, lo), V2(0.46f, hi), V2(0.2f, hi), V2(0.15f, 0.36f), V2(-0.15f, 0.36f), V2(-0.2f, hi), V2(-0.46f, hi) },
                new[] { 0f, 0f, 0f, 0.03f, 0.04f, 0.04f, 0.03f, 0f },
                Swell, z0, z1, bays ? VL : 0f, capLo, capHi, V2(0f, VC));
        }

        private static void FlatCylinder(Mesh m)
        {
            float zc = VL * 0.5f;
            // Sump: a shallow cast pan under the crankcase on its flange.
            m.Current = Paint;
            Ext(m, E.Rounded(new[] { V2(-0.15f, 0.03f), V2(0.15f, 0.03f), V2(0.15f, 0.1f), V2(-0.15f, 0.1f) }, new[] { 0.03f, 0.03f, 0f, 0f }, 8), 0f, VL);
            Ext(m, E.RoundRect(-0.175f, 0.096f, 0.175f, 0.11f, 0.005f, 3), 0f, VL);
            FlatBlock(m, 0f, VL, true);
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { 0.04f, 0.1f }) K.Bolt(m, P(s * 0.165f, 0.096f, z), -Vector3.UnitY, 0.0045f);
            // Sump fins; main bearing studs' nuts on the crankcase top beside the cover.
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Paint;
                for (int k = 0; k < 3; k++)
                    Box(m, P(Math.Min(s * 0.146f, s * 0.16f), 0.044f + k * 0.016f, 0f), P(Math.Max(s * 0.146f, s * 0.16f), 0.05f + k * 0.016f, VL));
                foreach (float z in new[] { 0.014f, 0.126f }) K.Bolt(m, P(s * 0.098f, 0.36f, z), Vector3.UnitY, 0.0055f);
                // Core plug in the jacket's top; a cast rib each side of it from the crankcase out to the jacket.
                m.Current = Brass;
                E.Lathe(m, BP(s, 0.36f, -0.134f, VL * 0.5f), -Out(s), new[] { V2(0f, 0.021f), V2(0.003f, 0.021f), V2(0.003f, 0.017f), V2(0.0015f, 0.015f), V2(0.0015f, 0f) }, 24);
                m.Current = Paint;
                foreach (float z in new[] { 0.03f, 0.11f })
                    E.CastBox(m, P(Math.Min(s * 0.17f, s * 0.3f), VC + 0.094f, z - 0.006f), P(Math.Max(s * 0.17f, s * 0.3f), VC + 0.112f, z + 0.006f));
                // The runner's flange on the manifold, two bolts.
                m.Current = CastAl;
                var d = Vector3.Normalize(P(s * FPlenumX, FPlenum, 0f) - BP(s, 0.486f, -0.2f, 0f));
                var at = P(s * FPlenumX, FPlenum, VL * 0.5f) - d * 0.062f;
                E.Lathe(m, at, d, new[] { V2(0f, 0.021f), V2(0.003f, 0.036f), V2(0.012f, 0.036f), V2(0.02f, 0.028f) }, 32);
                foreach (float dz in new[] { -0.029f, 0.029f }) K.Bolt(m, at + Vector3.UnitZ * dz, -d, 0.004f);
            }
            // Inspection cover on the crankcase's top, bolted at the corners.
            m.Current = Paint;
            E.Prism(m, P(0f, 0.36f, 0f), Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, E.RoundRect(0.026f, -0.07f, 0.114f, 0.07f, 0.014f), 0f, 0.008f, 0f, 0.003f);
            foreach (float x in new[] { -0.056f, 0.056f })
                foreach (float z in new[] { 0.04f, 0.1f }) K.Bolt(m, P(x, 0.368f, z), Vector3.UnitY, 0.0035f);
            foreach (float s in new[] { -1f, 1f })
            {
                var o = Out(s);
                m.Current = Brass;
                E.Lathe(m, BP(s, 0.3f, 0.136f, zc), o, new[] { V2(0f, 0.021f), V2(0.003f, 0.021f), V2(0.003f, 0.017f), V2(0.0015f, 0.015f), V2(0.0015f, 0f) }, 24);
                // Gasket, head, the studs' nuts on washers.
                m.Current = Dark;
                BankExt(m, s, E.RoundRect(-0.103f, 0.458f, 0.103f, 0.464f, 0f), 0f, VL, 0f);
                m.Current = CastAl;
                BankExt(m, s, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.51f, 0.006f, 3), 0f, VL);
                HeadTop(m, s);
                foreach (float a in new[] { -0.092f, 0.092f })
                    foreach (float z in new[] { 0.018f, 0.122f }) K.Bolt(m, BP(s, 0.56f, a, z), Dir(s), 0.0055f);
                m.Current = Alu;
                Cover(m, s, 0f, VL, true, false, false);
                K.Bolt(m, BP(s, 0.56f, 0.062f, zc), Dir(s), 0.005f);
                // Plug underneath, boot, lead into the bank's conduit.
                var plug = BP(s, 0.536f, 0.088f, zc);
                m.Current = Paint;
                K.Hex(m, plug, o, 0.011f, 0.012f);
                m.Current = Polished;
                Tube(m, plug + o * 0.012f, plug + o * 0.036f, 0.007f, 16);
                m.Current = Rubber;
                E.Lathe(m, plug + o * 0.032f, o, new[] { V2(0f, 0.008f), V2(0.004f, 0.0115f), V2(0.024f, 0.0115f), V2(0.03f, 0.007f) }, 16);
                K.Cable(m, 0.005f, BP(s, 0.536f, 0.146f, zc), BP(s, 0.6f, 0.185f, zc), BP(s, 0.6f, 0.17f, zc));
                m.Current = Pipe;
                Tube(m, BP(s, 0.6f, 0.15f, 0f), BP(s, 0.6f, 0.15f, VL), 0.02f, 24);
                // Fuel rail above the cover, an injector down from it into the head's cutout.
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, 0f), BP(s, 0.602f, -0.066f, VL), 0.009f, 24);
                Injector(m, BP(s, 0.508f, -0.094f, zc), BP(s, 0.602f, -0.066f, zc), -o);
                // Exhaust: the port flange under the head, a cast elbow into the manifold along the bank's underside.
                m.Current = Hot;
                E.Prism(m, BP(s, 0.475f, 0.11f, zc - 0.02f), Vector3.UnitZ, Dir(s), o, E.RoundRect(-0.046f, -0.036f, 0.046f, 0.036f, 0.016f), 0f, 0.012f, 0f, 0.003f);
                E.Sweep(m, E.Bend(0.04f, 10, BP(s, 0.475f, 0.118f, zc - 0.02f), BP(s, 0.475f, FExh, zc - 0.02f), BP(s, 0.475f, FExh, zc + 0.07f)), 0.027f, 24);
                Tube(m, BP(s, 0.475f, FExh, 0f), BP(s, 0.475f, FExh, VL), FExhR, 48);
                foreach (float dz in new[] { -0.037f, 0.037f }) K.Bolt(m, BP(s, 0.475f, 0.122f, zc - 0.02f + dz), o, 0.0045f);
                // Intake: a cast runner from the head's top face up to the bank's own manifold.
                m.Current = CastAl;
                E.Prism(m, BP(s, 0.486f, -0.11f, zc), Vector3.UnitZ, Dir(s), -o, E.RoundRect(-0.042f, -0.022f, 0.042f, 0.022f, 0.012f), 0f, 0.01f, 0f, 0.003f);
                E.Sweep(m, E.Bend(0.035f, 10, BP(s, 0.486f, -0.118f, zc), BP(s, 0.486f, -0.2f, zc), P(s * FPlenumX, FPlenum, zc)), 0.021f, 24);
                Tube(m, P(s * FPlenumX, FPlenum, 0f), P(s * FPlenumX, FPlenum, VL), 0.045f, 48);
                foreach (float dz in new[] { -0.033f, 0.033f }) K.Bolt(m, BP(s, 0.486f, -0.12f, zc + dz), -o, 0.004f);
            }
            m.Current = CastAl;
        }

        private static void FlatStart(Mesh m)
        {
            // Timing case across the crankcase, bolted round the edge; the crank nose's boss.
            m.Current = Alu;
            Ext(m, E.RoundRect(-0.3f, 0.03f, 0.3f, 0.39f, 0.06f, 8), -0.014f, 0f, 0.003f);
            E.PrismRound(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.RoundRect(-0.285f, 0.055f, 0.285f, 0.375f, 0.06f, 8), -0.014f, -0.08f, 0.026f);
            foreach (var p in E.Along(E.RoundRect(-0.292f, 0.048f, 0.292f, 0.382f, 0.055f, 8), 0.075f)) K.Bolt(m, P(p.X, p.Y, -0.014f), -Vector3.UnitZ, 0.004f);
            m.Current = Alu;
            E.Lathe(m, P(0f, VC, -0.08f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.1f), V2(0.004f, 0.1f), V2(0.012f, 0.085f), V2(0.012f, 0f) });
            K.DataPlate(m, P(-0.17f, 0.33f, -0.08f), -Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            m.Current = Paint;
            FlatBlock(m, -0.045f, 0f, false, capLo: true);
            foreach (float s in new[] { -1f, 1f })
            {
                // Bank end: the head's front, the cover's end, the cam drive's round housing and its cap.
                m.Current = CastAl;
                E.PrismRound(m, VO, Out(s), Dir(s), Vector3.UnitZ, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.56f, 0.03f, 6), 0f, -0.045f, 0.024f);
                m.Current = Alu;
                Cover(m, s, -0.055f, 0f, false, true, false);
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, -0.03f), BP(s, 0.602f, -0.066f, 0f), 0.009f, 24);
                K.Hex(m, BP(s, 0.602f, -0.066f, -0.03f), -Vector3.UnitZ, 0.012f, 0.01f);
                m.Current = Alu;
                E.Lathe(m, BP(s, 0.42f, 0f, -0.03f), -Vector3.UnitZ, new[] { V2(0f, 0.1f), V2(0.022f, 0.1f), V2(0.03f, 0.092f), V2(0.03f, 0.062f), V2(0.036f, 0.062f), V2(0.04f, 0.056f), V2(0.04f, 0f) });
                K.BoltCircle(m, BP(s, 0.42f, 0f, -0.06f), -Vector3.UnitZ, 0.077f, 6, 0.004f);
                K.Eye(m, BP(s, 0.52f, -0.105f, -0.022f), Vector3.UnitX);
                // Water pump: a cast volute on the case, its inlet neck flanged for the hose.
                m.Current = Alu;
                E.Lathe(m, P(s * 0.15f, 0.12f, -0.08f), -Vector3.UnitZ, new[] { V2(-0.002f, 0.058f), V2(0.012f, 0.058f), V2(0.024f, 0.05f), V2(0.03f, 0.03f), V2(0.03f, 0f) });
                E.Sweep(m, E.Bend(0.02f, 6, P(s * 0.17f, 0.12f, -0.092f), P(s * 0.262f, 0.12f, -0.092f)), 0.022f, 24);
                E.Lathe(m, P(s * 0.258f, 0.12f, -0.092f), s * Vector3.UnitX, new[] { V2(0f, 0.022f), V2(0.004f, 0.034f), V2(0.012f, 0.034f), V2(0.014f, 0.032f), V2(0.014f, 0f) }, 32);
                foreach (float y in new[] { -0.026f, 0.026f }) K.Bolt(m, P(s * 0.272f, 0.12f + y, -0.092f), s * Vector3.UnitX, 0.0035f);
                // Magneto low ahead of the bank on its bracket, cap outboard; the bank's conduit forward and up into it.
                var c = new Vector3(s * 0.44f, 0.13f, -0.125f);
                m.Current = Alu;
                Box(m, P(c.X - 0.03f, 0.1f, -0.08f), P(c.X + 0.03f, 0.16f, -0.06f));
                m.Current = Black;
                E.Prism(m, c - Vector3.UnitY * 0.05f, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, E.RoundRect(-0.045f, -0.05f, 0.045f, 0.05f, 0.016f), 0f, 0.1f, 0.004f, 0.006f);
                E.Lathe(m, P(c.X + s * 0.045f, c.Y, c.Z), s * Vector3.UnitX, new[] { V2(0f, 0.036f), V2(0.018f, 0.036f), V2(0.026f, 0.03f), V2(0.026f, 0f) }, 32);
                var cd = BP(s, 0.6f, 0.15f, 0f);
                m.Current = Pipe;
                E.Sweep(m, E.Bend(0.03f, 8, cd, P(cd.X, cd.Y, -0.125f), P(cd.X, c.Y, -0.125f), P(c.X + s * 0.069f, c.Y, -0.125f)), 0.02f, 24);
                K.Clamp(m, P(cd.X, cd.Y, -0.05f), Vector3.UnitZ, 0.02f);
                // The manifold's front end, closed in a dome.
                m.Current = Hot;
                E.Lathe(m, BP(s, 0.475f, FExh, 0f), -Vector3.UnitZ, new[] { V2(0f, FExhR), V2(0.012f, FExhR - 0.002f), V2(0.022f, 0.025f), V2(0.029f, 0.013f), V2(0.031f, 0f) });
            }
            // Crank pulley and damper; generator on top; belt over crank, generator and the right pump's pulley.
            m.Current = Alu;
            E.Lathe(m, P(0f, VC, -0.092f), -Vector3.UnitZ, new[] { V2(0f, 0.05f), V2(0.018f, 0.05f) });
            Pulley(m, P(0f, VC, 0f), -0.127f, -0.108f, 0.075f);
            m.Current = Black;
            E.Lathe(m, P(0f, VC, -0.127f), -Vector3.UnitZ, new[] { V2(0f, 0.088f), V2(0.014f, 0.088f), V2(0.018f, 0.084f), V2(0.018f, 0.05f), V2(0.012f, 0.044f), V2(0.012f, 0f) });
            K.Hex(m, P(0f, VC, -0.139f), -Vector3.UnitZ, 0.022f, 0.014f);
            m.Current = Alu;
            Pulley(m, P(0.15f, 0.12f, 0f), -0.127f, -0.108f, 0.05f);
            E.Lathe(m, P(0.15f, 0.45f, -0.1f), Vector3.UnitZ, new[] { V2(0f, 0.03f), V2(0f, 0.052f), V2(0.008f, 0.06f), V2(0.092f, 0.06f), V2(0.1f, 0.052f), V2(0.1f, 0f) });
            foreach (float z in new[] { -0.08f, -0.02f }) E.Lathe(m, P(0.15f, 0.45f, z), Vector3.UnitZ, new[] { V2(0f, 0.06f), V2(0.002f, 0.063f), V2(0.01f, 0.063f), V2(0.012f, 0.06f) });
            Pulley(m, P(0.15f, 0.45f, 0f), -0.127f, -0.108f, 0.045f);
            m.Current = Alu;
            Box(m, P(0.12f, 0.37f, -0.07f), P(0.18f, 0.395f, -0.03f));
            K.Receptacle(m, P(0.15f, 0.51f, -0.05f), Vector3.UnitY, capped: true);
            Belt(m, new[] { new Vector2(0f, VC), new Vector2(0.15f, 0.45f), new Vector2(0.15f, 0.12f) }, new[] { 0.075f, 0.045f, 0.05f }, -0.125f, -0.11f);
            // Oil filter: a canister on its cast head on the timing case's top, its centre bolt; filler cap beside it.
            m.Current = Alu;
            E.Lathe(m, P(-0.16f, 0.385f, -0.045f), Vector3.UnitY, new[] { V2(0f, 0.03f), V2(0.004f, 0.04f), V2(0.016f, 0.04f), V2(0.02f, 0.036f) }, 32);
            m.Current = Black;
            E.Lathe(m, P(-0.16f, 0.405f, -0.045f), Vector3.UnitY, new[] { V2(0f, 0.034f), V2(0.003f, 0.037f), V2(0.085f, 0.037f), V2(0.095f, 0.03f), V2(0.098f, 0.012f), V2(0.098f, 0f) }, 32);
            m.Current = Alu;
            K.Hex(m, P(-0.16f, 0.503f, -0.045f), Vector3.UnitY, 0.01f, 0.008f);
            E.Lathe(m, P(-0.07f, 0.385f, -0.045f), Vector3.UnitY, new[] { V2(0f, 0.018f), V2(0.004f, 0.022f), V2(0.03f, 0.022f), V2(0.032f, 0.03f), V2(0.044f, 0.03f), V2(0.048f, 0.024f), V2(0.05f, 0f) }, 32);
            // Sump drain plug at the front.
            m.Current = Paint;
            K.Boss(m, P(0f, 0.065f, -0.045f), -Vector3.UnitZ, 0.02f);
            K.Hex(m, P(0f, 0.065f, -0.045f), -Vector3.UnitZ, 0.011f, 0.01f);
            // Each bank's manifold forward to its own carburettor and air cleaner.
            foreach (float s in new[] { -1f, 1f })
            {
                float px = s * FPlenumX;
                m.Current = CastAl;
                Tube(m, P(px, FPlenum, 0f), P(px, FPlenum, -0.05f), 0.045f, 48);
                Ext(m, E.RoundRect(px - 0.06f, FPlenum - 0.06f, px + 0.06f, FPlenum + 0.06f, 0.02f), -0.06f, -0.05f, 0.002f);
                Ext(m, E.RoundRect(px - 0.054f, FPlenum - 0.054f, px + 0.054f, FPlenum + 0.054f, 0.024f), -0.13f, -0.06f, 0.006f);
                foreach (float q in new[] { -1f, 1f }) K.Hex(m, P(px + q * 0.054f, FPlenum - 0.03f, -0.095f), q * Vector3.UnitX, 0.01f, 0.012f);
                m.Current = Alu;
                E.Lathe(m, P(px, FPlenum, -0.13f), -Vector3.UnitZ, new[]
                {
                    V2(0f, 0.05f), V2(0.004f, 0.068f), V2(0.01f, 0.074f), V2(0.07f, 0.074f), V2(0.072f, 0.08f), V2(0.084f, 0.08f),
                    V2(0.086f, 0.074f), V2(0.094f, 0.066f), V2(0.1f, 0.046f), V2(0.102f, 0f),
                });
                K.Hex(m, P(px, FPlenum, -0.232f), -Vector3.UnitZ, 0.012f, 0.01f);
            }
        }

        private static void FlatOutput(Mesh m)
        {
            // Rear plate and the bank ends.
            m.Current = Paint;
            Ext(m, E.RoundRect(-0.3f, 0.03f, 0.3f, 0.39f, 0.06f, 8), 0f, 0.02f, 0.004f);
            FlatBlock(m, 0f, 0.045f, false, capHi: true);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = CastAl;
                E.PrismRound(m, VO, Out(s), Dir(s), Vector3.UnitZ, E.RoundRect(-0.11f, 0.464f, 0.11f, 0.56f, 0.03f, 6), 0f, 0.045f, 0.024f);
                m.Current = Alu;
                Cover(m, s, 0f, 0.055f, false, false, true);
                m.Current = Pipe;
                Tube(m, BP(s, 0.602f, -0.066f, 0f), BP(s, 0.602f, -0.066f, 0.03f), 0.009f, 24);
                K.Hex(m, BP(s, 0.602f, -0.066f, 0.03f), Vector3.UnitZ, 0.012f, 0.01f);
            }
            var port = Vanilla(Layout.Flat).Port;
            Housing(m, new Vector3(0f, VC, 0.02f), port.Z, 0.27f, 0.29f, 0.3f, 0.22f, 12);
            // Starter behind the left bank, beside the housing; solenoid on it; lead to the junction box.
            m.Current = Alu;
            E.Lathe(m, P(-0.365f, 0.2f, 0.195f), -Vector3.UnitZ, new[]
            {
                V2(0f, 0f), V2(0.003f, 0.04f), V2(0.01f, 0.05f), V2(0.025f, 0.05f), V2(0.027f, 0.053f), V2(0.039f, 0.053f), V2(0.041f, 0.05f),
                V2(0.12f, 0.05f), V2(0.124f, 0.046f), V2(0.136f, 0.042f), V2(0.14f, 0.03f), V2(0.145f, 0.03f),
            });
            m.Current = Alu;
            Box(m, P(-0.33f, 0.17f, 0.06f), P(-0.295f, 0.23f, 0.1f));
            m.Current = Black;
            E.Lathe(m, P(-0.365f, 0.28f, 0.06f), Vector3.UnitZ, new[] { V2(0f, 0f), V2(0f, 0.022f), V2(0.006f, 0.03f), V2(0.104f, 0.03f), V2(0.11f, 0.022f), V2(0.11f, 0f) }, 32);
            K.Hex(m, P(-0.365f, 0.31f, 0.115f), Vector3.UnitY, 0.008f, 0.008f);
            E.Prism(m, P(0f, 0.49f, 0.06f), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, E.RoundRect(-0.06f, -0.03f, 0.06f, 0.03f, 0.01f), 0f, 0.05f, 0f, 0.004f);
            K.Receptacle(m, P(-0.06f, 0.515f, 0.06f), -Vector3.UnitX);
            K.Receptacle(m, P(0.02f, 0.54f, 0.06f), Vector3.UnitY, capped: true);
            K.Cable(m, 0.006f, P(-0.105f, 0.515f, 0.06f), P(-0.2f, 0.5f, 0.06f), P(-0.365f, 0.43f, 0.115f), P(-0.365f, 0.318f, 0.115f));
            foreach (float s in new[] { -1f, 1f })
            {
                // The manifold runs on to its outlet flange.
                m.Current = Hot;
                Tube(m, BP(s, 0.475f, FExh, 0f), BP(s, 0.475f, FExh, 0.1f), FExhR, 48);
                E.Lathe(m, BP(s, 0.475f, FExh, 0.085f), Vector3.UnitZ, new[] { V2(0f, FExhR), V2(0.012f, 0.04f), V2(0.016f, 0.043f), V2(0.03f, 0.043f), V2(0.03f, 0.026f) });
                HexCircle(m, BP(s, 0.475f, FExh, 0.115f), Vector3.UnitZ, 0.037f, 4, 0.0042f);
                m.Current = Dark;
                Tube(m, BP(s, 0.475f, FExh, 0.115f), BP(s, 0.475f, FExh, 0.116f), 0.026f, 24);
                // Conduit end blanked.
                m.Current = Pipe;
                Tube(m, BP(s, 0.6f, 0.15f, 0f), BP(s, 0.6f, 0.15f, 0.02f), 0.02f, 24);
                K.Hex(m, BP(s, 0.6f, 0.15f, 0.02f), Vector3.UnitZ, 0.024f, 0.012f);
            }
            m.Current = CastAl;
            foreach (float s in new[] { -1f, 1f })
                E.Lathe(m, P(s * FPlenumX, FPlenum, 0f), Vector3.UnitZ, new[] { V2(0f, 0.045f), V2(0.012f, 0.043f), V2(0.024f, 0.034f), V2(0.032f, 0.018f), V2(0.035f, 0f) });
        }

        // ================================================================================================
        // Radial: crank axis z at the origin, cylinder pointing +y; nose and output at +z, accessory section, fan
        // and exhaust collector ring at the rear, ignition ring and magnetos on the nose.
        // ================================================================================================

        private const float HarnessR = 0.26f, HarnessZ = 0.16f, CollectorR = 0.55f, CollectorZ = -0.3f;

        /// <summary>Half-width at height h above the crank that stays this side of the mid-plane to the next cylinder at
        /// the closest spacing the game allows (9 cylinders, 40°).</summary>
        private static float Bisect(float h) => h * MathF.Tan(MathF.PI / 9f);

        /// <summary>Angle off the top cylinder (radians) that no cylinder lands on at any count from 1 to 9: the clear
        /// gaps are 20° either side of the top and the bottom.</summary>
        private static Vector3 Clear(float deg) { float a = MathF.PI * 0.5f - deg * MathF.PI / 180f; return new Vector3(MathF.Cos(a), MathF.Sin(a), 0f); }

        private static void RadialBase(Mesh m)
        {
            var z = Vector3.UnitZ;
            // Crankcase and nose, one turned casting: the parting flange at the cylinders' plane, the nose drawn in.
            m.Current = Paint;
            E.Lathe(m, P(0f, 0f, -0.1f), z, new[]
            {
                V2(0f, 0.2f), V2(0.006f, 0.21f), V2(0.09f, 0.21f), V2(0.094f, 0.225f), V2(0.106f, 0.225f), V2(0.11f, 0.21f), V2(0.19f, 0.21f),
                V2(0.21f, 0.205f), V2(0.228f, 0.193f), V2(0.26f, 0.178f), V2(0.3f, 0.158f), V2(0.33f, 0.138f), V2(0.34f, 0.13f),
            }, 64);
            // Reduction housing and output flange (the driveshaft port at z 0.304).
            m.Current = Alu;
            E.Lathe(m, P(0f, 0f, 0.235f), z, new[] { V2(0f, 0.14f), V2(0.002f, 0.15f), V2(0.008f, 0.15f), V2(0.01f, 0.146f), V2(0.01f, 0.134f), V2(0.016f, 0.13f), V2(0.05f, 0.13f), V2(0.055f, 0.125f), V2(0.055f, 0f) }, 64);
            K.BoltCircle(m, P(0f, 0f, 0.245f), z, 0.14f, 8, 0.005f);
            m.Current = Polished;
            E.Lathe(m, P(0f, 0f, 0.29f), z, new[] { V2(0f, 0.1f), V2(0.012f, 0.1f), V2(0.014f, 0.098f), V2(0.014f, 0f) });
            HexCircle(m, P(0f, 0f, 0.304f), z, 0.078f, 8, 0.006f);
            m.Current = Dark;
            Tube(m, P(0f, 0f, 0.304f), P(0f, 0f, 0.305f), 0.035f, 24);
            // Ignition ring on four standoffs and two magnetos on the nose, all in the gaps no cylinder lands in.
            m.Current = Pipe;
            Ring(m, HarnessR, HarnessZ, 0.012f, 72, 12);
            foreach (float deg in new[] { -12f, 12f, 170f, 190f })
            {
                var u = Clear(deg);
                m.Current = Paint;
                E.OBox(m, u * 0.215f + z * HarnessZ, u, Vector3.Cross(z, u), z, 0.045f, 0.008f, 0.01f);
                K.Clamp(m, u * HarnessR + z * HarnessZ, Vector3.Cross(z, u), 0.012f);
            }
            foreach (float deg in new[] { -28f, 28f })
            {
                var u = Clear(deg);
                var side = Vector3.Cross(z, u);
                m.Current = Black;
                E.Prism(m, u * 0.155f + z * 0.23f, side, z, u, E.RoundRect(-0.04f, -0.05f, 0.04f, 0.05f, 0.014f), 0f, 0.09f, 0f, 0.006f);
                K.Line(m, 0.007f, u * 0.245f + z * 0.23f, u * 0.275f + z * 0.23f, u * 0.275f + z * 0.19f, u * HarnessR + z * (HarnessZ + 0.012f));
            }
            // Supercharger and diffuser case, its rear ring.
            m.Current = Paint;
            E.Lathe(m, P(0f, 0f, -0.3f), z, new[] { V2(0f, 0.23f), V2(0.17f, 0.23f), V2(0.186f, 0.238f), V2(0.19f, 0.24f), V2(0.2f, 0.24f), V2(0.2f, 0.2f) }, 64);
            m.Current = Alu;
            E.Lathe(m, P(0f, 0f, -0.32f), z, new[] { V2(0f, 0.2f), V2(0f, 0.256f), V2(0.004f, 0.26f), V2(0.016f, 0.26f), V2(0.02f, 0.256f), V2(0.02f, 0.23f) }, 64);
            K.BoltCircle(m, P(0f, 0f, -0.3f), z, 0.245f, 8, 0.005f);
            for (int i = 0; i < 4; i++)
            {
                float a = MathF.PI * 0.25f + i * MathF.PI * 0.5f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                var side = Vector3.Cross(z, u);
                // Standoff back to the cooling baffle, bolted at the baffle.
                m.Current = Paint;
                E.Lathe(m, u * 0.243f + z * -0.322f, -z, new[] { V2(0f, 0.016f), V2(0.1f, 0.016f), V2(0.108f, 0.028f), V2(0.118f, 0.028f) }, 24);
                foreach (float s in new[] { -1f, 1f }) K.Hex(m, u * 0.243f + side * s * 0.019f + z * -0.43f, z, 0.0055f, 0.006f);
            }
            // Accessory case; starter (-x) with its lead to the junction box, generator (+x); carburettor below.
            m.Current = Alu;
            E.Lathe(m, P(0f, 0f, -0.32f), -z, new[] { V2(0f, 0.2f), V2(0.08f, 0.2f), V2(0.094f, 0.192f), V2(0.1f, 0.18f), V2(0.1f, 0f) }, 64);
            K.BoltCircle(m, P(0f, 0f, -0.42f), -z, 0.16f, 8, 0.005f);
            m.Current = Alu;
            E.Lathe(m, P(-0.19f, 0f, -0.37f), -Vector3.UnitX, new[] { V2(0f, 0.05f), V2(0.1f, 0.05f), V2(0.102f, 0.053f), V2(0.114f, 0.053f), V2(0.116f, 0.05f), V2(0.128f, 0.05f), V2(0.138f, 0.04f), V2(0.14f, 0f) });
            E.Lathe(m, P(0.19f, 0f, -0.37f), Vector3.UnitX, new[] { V2(0f, 0.055f), V2(0.012f, 0.055f), V2(0.014f, 0.058f), V2(0.026f, 0.058f), V2(0.028f, 0.055f), V2(0.136f, 0.055f), V2(0.148f, 0.045f), V2(0.15f, 0f) });
            K.Receptacle(m, P(0.3f, 0.055f, -0.37f), Vector3.UnitY, capped: true);
            var jb = Vector3.Normalize(new Vector3(-1f, -1f, 0f));
            m.Current = Black;
            E.Prism(m, jb * 0.195f + z * -0.37f, Vector3.Cross(z, jb), z, jb, E.RoundRect(-0.045f, -0.04f, 0.045f, 0.04f, 0.01f), 0f, 0.04f, 0f, 0.004f);
            K.Receptacle(m, jb * 0.235f + z * -0.37f, jb);
            K.Receptacle(m, jb * 0.215f + z * -0.41f, -z, capped: true);
            K.Receptacle(m, P(-0.28f, -0.05f, -0.37f), -Vector3.UnitY);
            K.Cable(m, 0.006f, P(-0.28f, -0.095f, -0.37f), P(-0.28f, -0.16f, -0.37f), jb * 0.3f + z * -0.37f, jb * 0.28f + z * -0.37f);
            m.Current = Alu;
            E.Prism(m, P(0f, -0.19f, -0.37f), Vector3.UnitX, z, -Vector3.UnitY, E.RoundRect(-0.08f, -0.05f, 0.08f, 0.05f, 0.02f), 0f, 0.13f, 0f, 0.006f);
            K.Hex(m, P(0.08f, -0.26f, -0.37f), Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Paint;
            E.Lathe(m, P(0f, -0.32f, -0.37f), -Vector3.UnitY, new[] { V2(0f, 0.06f), V2(0.052f, 0.06f), V2(0.056f, 0.068f), V2(0.068f, 0.068f), V2(0.07f, 0.064f), V2(0.07f, 0.05f) });
            m.Current = Dark;
            Tube(m, P(0f, -0.39f, -0.37f), P(0f, -0.391f, -0.37f), 0.05f, 32);
            // Exhaust collector ring and its outlet.
            m.Current = Hot;
            Ring(m, CollectorR, CollectorZ, 0.045f, 96, 20);
            E.Lathe(m, P(0f, -CollectorR, CollectorZ), -Vector3.UnitY, new[] { V2(0f, 0.045f), V2(0.066f, 0.045f), V2(0.078f, 0.058f), V2(0.082f, 0.065f), V2(0.095f, 0.065f), V2(0.095f, 0.033f) });
            HexCircle(m, P(0f, -0.645f, CollectorZ), -Vector3.UnitY, 0.055f, 4, 0.005f);
            m.Current = Dark;
            Tube(m, P(0f, -0.645f, CollectorZ), P(0f, -0.646f, CollectorZ), 0.033f, 24);
            // Cooling fan: the baffle closes the drum toward the engine; the fan turns inside, behind its guard.
            m.Current = Alu;
            Annulus(m, P(0f, 0f, -0.452f), P(0f, 0f, -0.44f), 0.21f, 0.68f, 36);
            Annulus(m, P(0f, 0f, -0.56f), P(0f, 0f, -0.452f), 0.655f, 0.68f, 36);
            Annulus(m, P(0f, 0f, -0.565f), P(0f, 0f, -0.56f), 0.6f, 0.69f, 36);
            HexCircle(m, P(0f, 0f, -0.565f), -z, 0.645f, 12, 0.006f);
            m.Current = Dark;
            Annulus(m, P(0f, 0f, -0.454f), P(0f, 0f, -0.452f), 0.21f, 0.655f, 36);
            m.Current = Alu;
            E.Lathe(m, P(0f, 0f, -0.42f), -z, new[] { V2(0f, 0.12f), V2(0.085f, 0.12f), V2(0.1f, 0.11f), V2(0.108f, 0.09f), V2(0.11f, 0.05f), V2(0.11f, 0f) }, 64);
            K.Hex(m, P(0f, 0f, -0.53f), -z, 0.03f, 0.02f);
            for (int i = 0; i < 10; i++)
            {
                float a = i * MathF.PI / 5f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                var tan = Vector3.Cross(z, u);
                var chord = Vector3.Normalize(tan * 0.8f + z * 0.6f);
                var thick = Vector3.Cross(u, chord);
                E.Prism(m, u * 0.38f + z * -0.505f, u, chord, thick, E.Rounded(new[] { V2(-0.26f, -0.028f), V2(0.26f, -0.045f), V2(0.26f, 0.045f), V2(-0.26f, 0.028f) }, new[] { 0f, 0.03f, 0.03f, 0f }, 5), -0.003f, 0.003f);
            }
            // Guard over the drum's mouth: two rings on eight spokes, bolted to the drum lip.
            m.Current = Pipe;
            Ring(m, 0.36f, -0.575f, 0.006f, 72, 8);
            Ring(m, 0.62f, -0.575f, 0.006f, 96, 8);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * MathF.PI / 4f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                E.Sweep(m, E.Bend(0.008f, 4, u * 0.13f + z * -0.575f, u * 0.66f + z * -0.575f, u * 0.66f + z * -0.565f), 0.006f, 10);
            }
        }

        private static void RadialCylinder(Mesh m)
        {
            // The game turns this one cylinder about the crank to every station, -i·360°/N for N from 1 to 9: at 9 the
            // neighbours' mid-plane is 20° off this cylinder's axis, so nothing here reaches past it (Bisect).
            var y = Vector3.UnitY; var z = Vector3.UnitZ;
            // Hold-down flange: narrow across the crank, long along it, four nuts on washers.
            m.Current = Paint;
            E.Prism(m, P(0f, 0f, 0f), Vector3.UnitX, z, y, E.RoundRect(-0.07f, -0.095f, 0.07f, 0.095f, 0.022f), 0.196f, 0.215f, 0f, 0.004f);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    K.Bolt(m, P(sx * 0.05f, 0.215f, sz * 0.074f), y, 0.006f);
            // Barrel: the fins near the root cut back to clear the next cylinder's.
            E.Lathe(m, P(0f, 0.2f, 0f), y, new[] { V2(0f, 0.066f), V2(0.015f, 0.066f), V2(0.022f, 0.072f), V2(0.23f, 0.072f) }, 40);
            for (float h = 0.237f; h <= 0.416f; h += 0.016f)
            {
                float r = MathF.Min(0.097f, Bisect(h) - 0.004f);
                E.Lathe(m, P(0f, h, 0f), y, new[] { V2(0f, 0.072f), V2(0.0012f, r), V2(0.0038f, r), V2(0.005f, 0.072f) }, 32);
            }
            // Head: a finned casting, domed over the chamber, a rocker box each end.
            m.Current = CastAl;
            E.Lathe(m, P(0f, 0.43f, 0f), y, new[] { V2(0f, 0.08f), V2(0.006f, 0.088f), V2(0.1f, 0.088f), V2(0.122f, 0.08f), V2(0.138f, 0.066f), V2(0.145f, 0.05f), V2(0.145f, 0f) }, 40);
            for (float h = 0.44f; h <= 0.561f; h += 0.016f) E.OBox(m, P(0f, h, 0f), Vector3.UnitX, y, z, 0.12f, 0.0018f, 0.08f);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Alu;
                E.Prism(m, P(0f, 0f, s * 0.05f), Vector3.UnitX, z, y, E.RoundRect(-0.036f, -0.04f, 0.036f, 0.04f, 0.014f), 0.56f, 0.6f, 0f, 0.003f);
                E.Prism(m, P(0f, 0f, s * 0.05f), Vector3.UnitX, z, y, E.RoundRect(-0.032f, -0.036f, 0.032f, 0.036f, 0.012f), 0.6f, 0.616f, 0f, 0.008f);
                K.Bolt(m, P(0f, 0.616f, s * 0.05f), y, 0.0045f);
            }
            // Pushrod tubes on the nose side, packing nuts at both ends.
            foreach (float x in new[] { -0.03f, 0.03f })
            {
                var a = P(x, 0.212f, 0.11f); var b = P(x, 0.57f, 0.09f);
                var d = Vector3.Normalize(b - a);
                m.Current = Pipe;
                Tube(m, a, b, 0.011f, 16);
                K.Hex(m, a, d, 0.015f, 0.012f);
                K.Hex(m, b - d * 0.012f, d, 0.015f, 0.012f);
            }
            // Spark plug at the front of the head, its lead down into the ignition ring.
            var plug = P(0f, 0.5f, 0.086f);
            K.Hex(m, plug, z, 0.011f, 0.012f);
            m.Current = Polished;
            Tube(m, plug + z * 0.012f, plug + z * 0.03f, 0.007f, 16);
            m.Current = Rubber;
            E.Lathe(m, plug + z * 0.026f, z, new[] { V2(0f, 0.008f), V2(0.004f, 0.0115f), V2(0.024f, 0.0115f), V2(0.03f, 0.007f) }, 16);
            K.Cable(m, 0.005f, P(0f, 0.5f, 0.138f), P(0f, 0.49f, HarnessZ), P(0f, 0.3f, HarnessZ), P(0f, HarnessR + 0.012f, HarnessZ));
            m.Current = Polished;
            Tube(m, P(0f, HarnessR + 0.008f, HarnessZ), P(0f, HarnessR + 0.018f, HarnessZ), 0.008f, 12);
            // Intake pipe from the diffuser case to the head's rear: one swept pipe, a two-bolt flange at each end.
            foreach (var (at, n) in new[] { (P(0f, 0.23f, -0.2f), y), (P(0f, 0.46f, -0.088f), -z) })
            {
                m.Current = CastSt;
                var side = Vector3.UnitX;
                E.Prism(m, at - n * 0.002f, side, Vector3.Cross(n, side), n, E.RoundRect(-0.04f, -0.03f, 0.04f, 0.03f, 0.016f), 0f, 0.01f, 0f, 0.003f);
                foreach (float s in new[] { -1f, 1f }) K.Bolt(m, at + n * 0.008f + side * s * 0.03f, n, 0.004f);
            }
            m.Current = CastSt;
            E.Sweep(m, E.Bend(0.06f, 10, P(0f, 0.238f, -0.2f), P(0f, 0.4f, -0.2f), P(0f, 0.46f, -0.096f)), 0.024f, 24);
            // Exhaust stub from the head's rear, sweeping back into the collector ring.
            m.Current = Hot;
            E.Lathe(m, P(0f, 0.535f, -0.075f), -z, new[] { V2(0f, 0.045f), V2(0.012f, 0.045f), V2(0.018f, 0.034f) }, 32);
            E.Sweep(m, E.Bend(0.07f, 10, P(0f, 0.535f, -0.09f), P(0f, 0.535f, -0.2f), P(0f, CollectorR, CollectorZ)), 0.03f, 24);
            foreach (float x in new[] { -0.034f, 0.034f }) K.Bolt(m, P(x, 0.535f, -0.087f), -z, 0.004f);
        }

        // ================================================================================================
        // Kit
        // ================================================================================================

        /// <summary>A plain hex head flush on a face (normal n); r is the bolt size the kit's Bolt would take.</summary>
        private static void Nut(Mesh m, Vector3 at, Vector3 n, float r) => K.Hex(m, at, n, r * 1.35f, r * 0.9f);

        /// <summary>A bolted flange for a pipe or a drive on a face (normal n): a low disc and hex heads round it.</summary>
        private static void Flange(Mesh m, Vector3 at, Vector3 n, float r, int bolts)
        {
            int keep = m.Current;
            m.Current = Alu;
            Tube(m, at - n * 0.002f, at + n * 0.008f, r, 16);
            HexCircle(m, at + n * 0.008f, n, r * 0.78f, bolts, Math.Min(0.0055f, r * 0.14f));
            m.Current = keep;
        }

        /// <summary>Plain hex heads round a circle on a face (normal n), for flanges where a washer would not read.</summary>
        private static void HexCircle(Mesh m, Vector3 c, Vector3 n, float radius, int count, float r)
        {
            var u = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var w = Vector3.Cross(n, u);
            for (int i = 0; i < count; i++)
            {
                float a = (i + 0.5f) * MathF.PI * 2f / count;
                K.Hex(m, c + (u * MathF.Cos(a) + w * MathF.Sin(a)) * radius, n, r, r);
            }
        }

        /// <summary>A flywheel housing on the crank axis from z0 to the port face: flared shell, bolted face ring around
        /// an open recess, the flywheel inside and the output coupling with its bolts and splined hub.</summary>
        private static void Housing(Mesh m, Vector3 c, float face, float r0, float r1, float rf, float rIn, int bolts)
        {
            var z = Vector3.UnitZ;
            float z0 = c.Z, ring = 0.025f;
            m.Current = Paint;
            Tube(m, c, new Vector3(c.X, c.Y, face - ring), r0, 48, r1);
            Annulus(m, new Vector3(c.X, c.Y, face - ring), new Vector3(c.X, c.Y, face), rIn, rf, 48);
            HexCircle(m, new Vector3(c.X, c.Y, face), z, (rIn + rf) * 0.5f, bolts, 0.006f);
            m.Current = Dark;
            Tube(m, new Vector3(c.X, c.Y, face - ring + 0.001f), new Vector3(c.X, c.Y, face - ring + 0.002f), rIn - 0.001f, 48);
            m.Current = Polished;
            Tube(m, new Vector3(c.X, c.Y, face - ring + 0.002f), new Vector3(c.X, c.Y, face - 0.012f), rIn * 0.42f, 48);
            K.BoltCircle(m, new Vector3(c.X, c.Y, face - 0.012f), z, rIn * 0.3f, 6, 0.005f);
            m.Current = Dark;
            Tube(m, new Vector3(c.X, c.Y, face - 0.012f), new Vector3(c.X, c.Y, face - 0.011f), rIn * 0.15f, 24);
            _ = z0;
        }

        /// <summary>A flat ring between radii, along z from a to b (its axis), walls and both faces.</summary>
        private static void Annulus(Mesh m, Vector3 a, Vector3 b, float rIn, float rOut, int n)
        {
            n = rOut >= 0.3f ? Math.Max(n, 96) : Math.Max(n, 48);   // round at the module standard
            for (int i = 0; i < n; i++)
            {
                float t0 = i * MathF.PI * 2f / n, t1 = (i + 1) * MathF.PI * 2f / n;
                var u0 = new Vector3(MathF.Cos(t0), MathF.Sin(t0), 0f);
                var u1 = new Vector3(MathF.Cos(t1), MathF.Sin(t1), 0f);
                m.Quad(a + u0 * rOut, a + u1 * rOut, b + u1 * rOut, b + u0 * rOut, u0, u1, u1, u0, (u0 + u1) * 0.5f);
                m.Quad(a + u0 * rIn, a + u1 * rIn, b + u1 * rIn, b + u0 * rIn, -u0, -u1, -u1, -u0, -(u0 + u1) * 0.5f);
                m.Flat(b + u0 * rIn, b + u1 * rIn, b + u1 * rOut, b + u0 * rOut, Vector3.UnitZ);
                m.Flat(a + u0 * rIn, a + u1 * rIn, a + u1 * rOut, a + u0 * rOut, -Vector3.UnitZ);
            }
        }

        /// <summary>The fan shroud: a ring on the crank axis, open both ends.</summary>
        private static void Shroud(Mesh m, float rIn, float rOut, float z0, float z1, int n) =>
            Annulus(m, new Vector3(0f, 0f, z0), new Vector3(0f, 0f, z1), rIn, rOut, n);

        /// <summary>A ring of tube round the crank axis at radius r, plane z.</summary>
        private static void Ring(Mesh m, float r, float zPlane, float tube, int segments, int sides)
        {
            // A torus round the crank axis, smooth both ways.
            Vector3 Pt(float a, float b, out Vector3 n)
            {
                var radial = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                n = radial * MathF.Cos(b) + Vector3.UnitZ * MathF.Sin(b);
                return radial * r + new Vector3(0f, 0f, zPlane) + n * tube;
            }
            for (int i = 0; i < segments; i++)
                for (int k = 0; k < sides; k++)
                {
                    float a0 = i * MathF.PI * 2f / segments, a1 = (i + 1) * MathF.PI * 2f / segments;
                    float b0 = k * MathF.PI * 2f / sides, b1 = (k + 1) * MathF.PI * 2f / sides;
                    var p00 = Pt(a0, b0, out var n00); var p10 = Pt(a1, b0, out var n10);
                    var p11 = Pt(a1, b1, out var n11); var p01 = Pt(a0, b1, out var n01);
                    m.Quad(p00, p10, p11, p01, n00, n10, n11, n01, Vector3.Normalize(n00 + n10 + n11 + n01));
                }
        }

        /// <summary>A flat belt round pulleys (centres in x/y, radii) between z0 and z1: a strap along each outer tangent.</summary>
        private static void Belt(Mesh m, Vector2[] c, float[] r, float z0, float z1)
        {
            int keep = m.Current;
            m.Current = Rubber;
            var mid = Vector2.Zero;
            foreach (var p in c) mid += p / c.Length;
            float zc = (z0 + z1) * 0.5f, hz = (z1 - z0) * 0.5f;
            for (int i = 0; i < c.Length; i++)
            {
                var a = c[i]; var b = c[(i + 1) % c.Length];
                var d = Vector2.Normalize(b - a);
                var nrm = new Vector2(-d.Y, d.X);
                if (Vector2.Dot(nrm, (a + b) * 0.5f - mid) < 0f) nrm = -nrm;
                var pa = a + nrm * (r[i] + 0.004f); var pb = b + nrm * (r[(i + 1) % c.Length] + 0.004f);
                var along = new Vector3(pb - pa, 0f);
                float len = along.Length();
                E.OBox(m, new Vector3((pa + pb) * 0.5f, zc), new Vector3(nrm, 0f), Vector3.Normalize(along), Vector3.UnitZ, 0.004f, len * 0.5f, hz);
            }
            m.Current = keep;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        // ---- the detail kit, with the joints between pieces kept whole --------------------------------------------

        /// <summary>The z planes where the piece being built meets its neighbours (NaN: none). A box face or a tube end
        /// on one of them is not chamfered, so a block or a rail running through the pieces reads as one part.</summary>
        [ThreadStatic] private static float jointLo, jointHi;   // set by Build before every piece

        private static bool OnJoint(float z) => MathF.Abs(z - jointLo) < 1e-4f || MathF.Abs(z - jointHi) < 1e-4f;

        private static void Box(Mesh m, Vector3 lo, Vector3 hi)
        {
            float z0 = MathF.Min(lo.Z, hi.Z), z1 = MathF.Max(lo.Z, hi.Z);
            E.Box(m, lo, hi, (OnJoint(z0) ? 1 << 4 : 0) | (OnJoint(z1) ? 1 << 5 : 0));
        }

        private static void Tube(Mesh m, Vector3 a, Vector3 b, float r0, int n, float r1 = -1f)
        {
            bool along = MathF.Abs(a.X - b.X) < 1e-4f && MathF.Abs(a.Y - b.Y) < 1e-4f;
            E.Tube(m, a, b, r0, n, r1, along && OnJoint(a.Z), along && OnJoint(b.Z));
        }
    }
}
