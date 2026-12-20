using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using R = ModuleOverhaul.Models.RadiatorModel;
using K = ModuleOverhaul.Models.TurbineEngineModel;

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
        internal enum Layout { Inline, V, Radial }
        internal enum Piece { Start, Cylinder, Output }

        private const int Paint = K.Paint, Pipe = K.Pipe, Dark = K.Dark, Hot = K.Hot, Brass = K.Brass, Rubber = K.Rubber,
                          Alu = K.Alu, Polished = K.Polished, Black = K.Black;

        /// <summary>The vanilla engineModel numbers each layout's pieces are built to.</summary>
        internal static (float Length, Vector3 Port) Vanilla(Layout l) => l switch
        {
            Layout.Inline => (0.2f, new Vector3(0f, 0.2f, 0.35f)),
            Layout.V => (0.14f, new Vector3(0f, 0.209359f, 0.122624f)),
            _ => (0.14f, new Vector3(0f, 0f, 0.304f)),
        };

        internal static Mesh Build(Layout l, Piece p)
        {
            var m = new Mesh();
            switch (l)
            {
                case Layout.Inline: if (p == Piece.Start) InlineStart(m); else if (p == Piece.Cylinder) InlineCylinder(m); else InlineOutput(m); break;
                case Layout.V: if (p == Piece.Start) VStart(m); else if (p == Piece.Cylinder) VCylinder(m); else VOutput(m); break;
                default: if (p == Piece.Start) RadialBase(m); else if (p == Piece.Cylinder) RadialCylinder(m); break;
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
        internal static Mesh Kit(Layout l) => Assemble(l, 1);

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

        private static void InlineCylinder(Mesh m)
        {
            float zc = IL * 0.5f;
            m.Current = Paint;
            Box(m, P(-0.17f, 0.1f, 0f), P(0.17f, 0.3f, IL));          // crankcase
            Box(m, P(-0.18f, 0.08f, 0f), P(0.18f, 0.1f, IL));         // sump flange
            Box(m, P(-0.14f, 0f, 0f), P(0.14f, 0.08f, IL));           // sump
            foreach (float s in new[] { -1f, 1f }) Nut(m, P(s * 0.17f, 0.08f, zc), -Vector3.UnitY, 0.005f);
            Box(m, P(-0.14f, 0.3f, 0f), P(0.14f, 0.56f, IL));         // block
            Box(m, P(-0.16f, 0.56f, 0f), P(0.16f, 0.64f, IL));        // head
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { 0.04f, 0.16f }) Nut(m, P(s * 0.13f, 0.64f, z), Vector3.UnitY, 0.007f);
            // Rocker cover, one per cylinder.
            Box(m, P(-0.1f, 0.64f, 0.006f), P(0.1f, 0.7f, IL - 0.006f));
            Box(m, P(-0.08f, 0.7f, 0.02f), P(0.08f, 0.714f, IL - 0.02f));
            foreach (float z in new[] { 0.05f, 0.15f }) Nut(m, P(0f, 0.714f, z), Vector3.UnitY, 0.005f);
            // Core plug in the water jacket (-x).
            m.Current = Brass;
            B.Tube(m, P(-0.14f, 0.43f, zc), P(-0.146f, 0.43f, zc), 0.028f, 16);
            // Crankcase inspection cover (+x).
            m.Current = Paint;
            Box(m, P(0.17f, 0.14f, 0.03f), P(0.178f, 0.27f, 0.17f));
            foreach (float y in new[] { 0.15f, 0.26f })
                foreach (float z in new[] { 0.04f, 0.16f }) Nut(m, P(0.178f, y, z), Vector3.UnitX, 0.004f);
            // Spark plug, boot and lead up into the conduit.
            var plug = P(0.16f, 0.6f, zc);
            K.Hex(m, plug, Vector3.UnitX, 0.012f, 0.014f);
            m.Current = Polished;
            B.Tube(m, P(0.174f, 0.6f, zc), P(0.2f, 0.6f, zc), 0.007f, 10);
            m.Current = Rubber;
            B.Tube(m, P(0.198f, 0.6f, zc), P(0.226f, 0.6f, zc), 0.011f, 12);
            K.Cable(m, 0.005f, P(0.222f, 0.6f, zc), P(0.24f, 0.6f, zc), P(0.24f, 0.678f, zc));
            m.Current = Polished;
            B.Tube(m, P(0.24f, 0.672f, zc), P(0.24f, 0.684f, zc), 0.008f, 10);
            m.Current = Pipe;
            B.Tube(m, ConduitI, ConduitI + Vector3.UnitZ * IL, 0.022f, 12);
            // Conduit bracket from the head.
            m.Current = Paint;
            Box(m, P(0.16f, 0.618f, 0.046f), P(0.214f, 0.626f, 0.054f));
            Box(m, P(0.206f, 0.626f, 0.046f), P(0.214f, 0.69f, 0.054f));
            Nut(m, P(0.18f, 0.626f, 0.05f), Vector3.UnitY, 0.004f);
            K.Clamp(m, ConduitI + Vector3.UnitZ * 0.05f, Vector3.UnitZ, 0.022f);
            // Exhaust: port flange, runner, collector.
            m.Current = Hot;
            Box(m, P(-0.172f, 0.565f, 0.045f), P(-0.16f, 0.635f, 0.155f));
            Box(m, P(-0.215f, 0.572f, 0.065f), P(-0.172f, 0.628f, 0.135f));
            B.Tube(m, P(-0.25f, 0.6f, 0f), P(-0.25f, 0.6f, IL), 0.045f, 18);
            foreach (float z in new[] { 0.053f, 0.147f }) Nut(m, P(-0.172f, 0.6f, z), -Vector3.UnitX, 0.005f);
            // Intake: flanged runner into the manifold.
            Flange(m, P(-0.14f, 0.45f, zc), -Vector3.UnitX, 0.04f, 2);
            m.Current = Alu;
            B.Tube(m, P(-0.148f, 0.45f, zc), P(-0.21f, 0.45f, zc), 0.028f, 16);
            B.Tube(m, P(-0.21f, 0.45f, 0f), P(-0.21f, 0.45f, IL), 0.035f, 16);
        }

        private static void InlineStart(Mesh m)
        {
            // Timing case and its cover bolts.
            m.Current = Alu;
            Box(m, P(-0.17f, 0.02f, -0.07f), P(0.17f, 0.56f, 0f));
            foreach (float x in new[] { -0.15f, 0f, 0.15f })
                foreach (float y in new[] { 0.04f, 0.54f }) Nut(m, P(x, y, -0.07f), -Vector3.UnitZ, 0.005f);
            foreach (float s in new[] { -1f, 1f })
                foreach (float y in new[] { 0.2f, 0.38f }) Nut(m, P(s * 0.155f, y, -0.07f), -Vector3.UnitZ, 0.005f);
            m.Current = Paint;
            Box(m, P(-0.14f, 0f, -0.07f), P(0.14f, 0.02f, 0f));
            Box(m, P(-0.16f, 0.56f, -0.03f), P(0.16f, 0.64f, 0f));
            K.Eye(m, P(0f, 0.67f, -0.015f), Vector3.UnitX);
            K.DataPlate(m, P(0.07f, 0.3f, -0.07f), -Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            // Crank pulley and damper.
            m.Current = Paint;
            B.Tube(m, P(0f, IC, -0.07f), P(0f, IC, -0.1f), 0.06f, 48);
            B.Tube(m, P(0f, IC, -0.1f), P(0f, IC, -0.115f), 0.07f, 48);
            m.Current = Black;
            B.Tube(m, P(0f, IC, -0.115f), P(0f, IC, -0.135f), 0.08f, 48);
            K.Hex(m, P(0f, IC, -0.135f), -Vector3.UnitZ, 0.022f, 0.015f);
            // Water pump, its pulley, the inlet neck flanged for the radiator hose.
            m.Current = Alu;
            B.Tube(m, P(0f, 0.42f, -0.07f), P(0f, 0.42f, -0.1f), 0.05f, 32);
            m.Current = Paint;
            B.Tube(m, P(0f, 0.42f, -0.1f), P(0f, 0.42f, -0.115f), 0.06f, 48);
            K.Hex(m, P(0f, 0.42f, -0.115f), -Vector3.UnitZ, 0.014f, 0.01f);
            m.Current = Alu;
            B.Tube(m, P(-0.04f, 0.42f, -0.085f), P(-0.13f, 0.42f, -0.085f), 0.022f, 24);
            B.Tube(m, P(-0.13f, 0.42f, -0.085f), P(-0.142f, 0.42f, -0.085f), 0.034f, 24);
            foreach (float y in new[] { -0.024f, 0.024f }) Nut(m, P(-0.142f, 0.42f + y, -0.085f), -Vector3.UnitX, 0.004f);
            // Generator on its bracket, pulley in the belt plane, lead to the regulator.
            m.Current = Paint;
            B.Tube(m, P(0.25f, 0.4f, -0.09f), P(0.25f, 0.4f, 0.06f), 0.065f, 32);
            B.Tube(m, P(0.25f, 0.4f, -0.1f), P(0.25f, 0.4f, -0.09f), 0.03f, 24);
            B.Tube(m, P(0.25f, 0.4f, -0.115f), P(0.25f, 0.4f, -0.1f), 0.045f, 32);
            m.Current = Alu;
            Box(m, P(0.17f, 0.37f, -0.06f), P(0.2f, 0.43f, -0.02f));
            Belt(m, new[] { new Vector2(0f, IC), new Vector2(0.25f, 0.4f), new Vector2(0f, 0.42f) }, new[] { 0.07f, 0.045f, 0.06f }, -0.115f, -0.1f);
            m.Current = Black;
            Box(m, P(0.17f, 0.08f, -0.065f), P(0.2f, 0.2f, -0.005f));   // regulator
            K.Receptacle(m, P(0.25f, 0.335f, -0.02f), -Vector3.UnitY);
            K.Receptacle(m, P(0.185f, 0.2f, -0.035f), Vector3.UnitY);
            K.Cable(m, 0.006f, P(0.25f, 0.29f, -0.02f), P(0.25f, 0.27f, -0.03f), P(0.185f, 0.27f, -0.035f), P(0.185f, 0.25f, -0.035f));
            K.Receptacle(m, P(0.185f, 0.14f, -0.065f), -Vector3.UnitZ, capped: true);
            // Distributor on its bracket; the conduit comes forward and down into the cap.
            m.Current = Alu;
            Box(m, P(0.17f, 0.5f, -0.08f), P(0.21f, 0.53f, -0.04f));
            B.Tube(m, P(0.235f, 0.48f, -0.06f), P(0.235f, 0.6f, -0.06f), 0.028f, 24);
            m.Current = Black;
            B.Tube(m, P(0.235f, 0.6f, -0.06f), P(0.235f, 0.635f, -0.06f), 0.04f, 24);
            m.Current = Pipe;
            B.Tube(m, ConduitI, P(0.24f, 0.7f, -0.06f), 0.022f, 16);
            B.Tube(m, P(0.24f, 0.7f, -0.06f), P(0.236f, 0.63f, -0.06f), 0.022f, 16);
            B.Tube(m, P(0.24f, 0.7f, -0.075f), P(0.24f, 0.7f, -0.045f), 0.025f, 16);
            K.Clamp(m, P(0.24f, 0.7f, -0.03f), Vector3.UnitZ, 0.022f);
            // Exhaust collector's front end blanked.
            m.Current = Hot;
            B.Tube(m, P(-0.25f, 0.6f, 0f), P(-0.25f, 0.6f, -0.012f), 0.05f, 24);
            // Intake manifold forward to the carburettor, float chamber with its fuel union, oil-bath air cleaner.
            m.Current = Alu;
            B.Tube(m, P(-0.21f, 0.45f, 0f), P(-0.21f, 0.45f, -0.05f), 0.035f, 24);
            Box(m, P(-0.255f, 0.385f, -0.06f), P(-0.165f, 0.515f, -0.05f));
            Box(m, P(-0.25f, 0.39f, -0.13f), P(-0.17f, 0.51f, -0.06f));
            B.Tube(m, P(-0.21f, 0.39f, -0.095f), P(-0.21f, 0.33f, -0.095f), 0.032f, 24);
            K.Hex(m, P(-0.242f, 0.355f, -0.095f), -Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Polished;
            R.OBox(m, P(-0.165f, 0.5f, -0.1f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.004f, 0.006f, 0.03f);
            m.Current = Paint;
            B.Tube(m, P(-0.21f, 0.45f, -0.13f), P(-0.21f, 0.45f, -0.2f), 0.07f, 48);
            B.Tube(m, P(-0.21f, 0.45f, -0.2f), P(-0.21f, 0.45f, -0.21f), 0.075f, 48);
            K.Hex(m, P(-0.21f, 0.45f, -0.21f), -Vector3.UnitZ, 0.014f, 0.012f);
            // Front mounts: foot, gusset, rubber pad, bolt.
            foreach (float s in new[] { -1f, 1f }) Mount(m, s, 0.17f, 0.27f, 0.1f, -0.06f, -0.01f);
        }

        private static void InlineOutput(Mesh m)
        {
            m.Current = Paint;
            Box(m, P(-0.17f, 0f, 0f), P(0.17f, 0.56f, 0.04f));
            Box(m, P(-0.16f, 0.56f, 0f), P(0.16f, 0.64f, 0.03f));
            K.DataPlate(m, P(-0.1f, 0.5f, 0.04f), Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            // Flywheel housing: the open face with its bolt ring is the driveshaft port.
            var port = Vanilla(Layout.Inline).Port;
            Housing(m, new Vector3(0f, IC, 0.04f), port.Z, 0.22f, 0.25f, 0.265f, 0.2f, 12);
            // Starter on the -x side, solenoid on top, its lead to the junction box on the housing.
            m.Current = Paint;
            B.Tube(m, P(-0.27f, 0.1f, 0.05f), P(-0.27f, 0.1f, 0.31f), 0.055f, 32);
            m.Current = Alu;
            B.Tube(m, P(-0.27f, 0.1f, 0.035f), P(-0.27f, 0.1f, 0.05f), 0.05f, 32);
            B.Tube(m, P(-0.27f, 0.1f, 0.31f), P(-0.27f, 0.1f, 0.33f), 0.045f, 32);
            m.Current = Black;
            B.Tube(m, P(-0.27f, 0.175f, 0.1f), P(-0.27f, 0.175f, 0.22f), 0.03f, 24);
            K.Hex(m, P(-0.27f, 0.205f, 0.17f), Vector3.UnitY, 0.008f, 0.008f);
            m.Current = Black;
            Box(m, P(-0.06f, 0.425f, 0.12f), P(0.06f, 0.475f, 0.24f));
            K.Receptacle(m, P(-0.06f, 0.45f, 0.18f), -Vector3.UnitX);
            K.Receptacle(m, P(0.02f, 0.475f, 0.18f), Vector3.UnitY, capped: true);
            K.Cable(m, 0.006f, P(-0.105f, 0.45f, 0.18f), P(-0.2f, 0.45f, 0.18f), P(-0.27f, 0.26f, 0.17f), P(-0.27f, 0.213f, 0.17f));
            // Exhaust collector out to its outlet flange.
            m.Current = Hot;
            B.Tube(m, P(-0.25f, 0.6f, 0f), P(-0.25f, 0.6f, 0.06f), 0.045f, 24);
            B.Tube(m, P(-0.25f, 0.6f, 0.06f), P(-0.32f, 0.6f, 0.06f), 0.045f, 24);
            B.Tube(m, P(-0.25f, 0.6f, 0.02f), P(-0.25f, 0.6f, 0.1f), 0.05f, 24);
            B.Tube(m, P(-0.32f, 0.6f, 0.06f), P(-0.335f, 0.6f, 0.06f), 0.07f, 24);
            HexCircle(m, P(-0.335f, 0.6f, 0.06f), -Vector3.UnitX, 0.058f, 4, 0.005f);
            m.Current = Dark;
            B.Tube(m, P(-0.335f, 0.6f, 0.06f), P(-0.336f, 0.6f, 0.06f), 0.035f, 24);
            // Intake manifold and conduit ends blanked.
            m.Current = Alu;
            B.Tube(m, P(-0.21f, 0.45f, 0f), P(-0.21f, 0.45f, 0.015f), 0.04f, 24);
            m.Current = Pipe;
            B.Tube(m, ConduitI, ConduitI + Vector3.UnitZ * 0.02f, 0.022f, 16);
            K.Hex(m, ConduitI + Vector3.UnitZ * 0.02f, Vector3.UnitZ, 0.026f, 0.012f);
            // Oil filler.
            m.Current = Paint;
            B.Tube(m, P(0.12f, 0.48f, 0.04f), P(0.12f, 0.48f, 0.08f), 0.02f, 24);
            B.Tube(m, P(0.12f, 0.46f, 0.08f), P(0.12f, 0.56f, 0.08f), 0.02f, 24);
            m.Current = Polished;
            B.Tube(m, P(0.12f, 0.56f, 0.08f), P(0.12f, 0.575f, 0.08f), 0.028f, 24);
            // Oil filter on the +x side.
            m.Current = Alu;
            Box(m, P(0.17f, 0.12f, 0f), P(0.2f, 0.22f, 0.04f));
            m.Current = Paint;
            B.Tube(m, P(0.2f, 0.17f, 0.02f), P(0.29f, 0.17f, 0.02f), 0.045f, 32);
            K.Hex(m, P(0.29f, 0.17f, 0.02f), Vector3.UnitX, 0.014f, 0.01f);
            // Rear mounts on the housing.
            foreach (float s in new[] { -1f, 1f }) Mount(m, s, 0.24f, 0.32f, 0.17f, 0.26f, 0.31f);
        }

        // ================================================================================================
        // V: pitch 0.14 for a pair, crank axis y 0.209, banks 30° each side of vertical. Intake manifold in the
        // valley, exhaust and plugs outboard, one ignition conduit per bank.
        // ================================================================================================

        private const float VL = 0.14f, VC = 0.209359f;
        private static readonly Vector3 VO = new(0f, VC, 0f);
        private static Vector3 Dir(float s) => new(0.5f * s, 0.8660254f, 0f);
        private static Vector3 Out(float s) { var d = Dir(s); return s * new Vector3(d.Y, -d.X, 0f); }
        private static Vector3 BP(float s, float t, float a, float z) => VO + Dir(s) * t + Out(s) * a + Vector3.UnitZ * z;
        private static void BankBox(Mesh m, float s, float t0, float t1, float w, float z0, float z1) =>
            R.OBox(m, BP(s, (t0 + t1) * 0.5f, 0f, (z0 + z1) * 0.5f), Out(s), Dir(s), Vector3.UnitZ, w * 0.5f, (t1 - t0) * 0.5f, (z1 - z0) * 0.5f);

        private static void VCylinder(Mesh m)
        {
            float zc = VL * 0.5f;
            m.Current = Paint;
            Box(m, P(-0.22f, 0.1f, 0f), P(0.22f, 0.34f, VL));
            Box(m, P(-0.23f, 0.085f, 0f), P(0.23f, 0.1f, VL));
            Box(m, P(-0.17f, 0f, 0f), P(0.17f, 0.085f, VL));
            foreach (float s in new[] { -1f, 1f })
            {
                Nut(m, P(s * 0.222f, 0.085f, zc), -Vector3.UnitY, 0.005f);
                // Crankcase inspection cover.
                m.Current = Paint;
                Box(m, P(Math.Min(s * 0.22f, s * 0.228f), 0.14f, 0.02f), P(Math.Max(s * 0.22f, s * 0.228f), 0.3f, 0.12f));
                foreach (var (y, z) in new[] { (0.15f, 0.03f), (0.29f, 0.11f) }) Nut(m, P(s * 0.228f, y, z), s * Vector3.UnitX, 0.004f);
                // Block, core plug, head and its bolts, rocker cover.
                m.Current = Paint;
                BankBox(m, s, 0.12f, 0.46f, 0.2f, 0f, VL);
                m.Current = Brass;
                B.Tube(m, BP(s, 0.3f, 0.1f, zc), BP(s, 0.3f, 0.106f, zc), 0.025f, 16);
                m.Current = Paint;
                BankBox(m, s, 0.46f, 0.56f, 0.22f, 0f, VL);
                foreach (float a in new[] { -0.09f, 0.09f })
                    foreach (float z in new[] { 0.035f, 0.105f }) Nut(m, BP(s, 0.56f, a, z), Dir(s), 0.006f);
                BankBox(m, s, 0.56f, 0.615f, 0.13f, 0.005f, VL - 0.005f);
                BankBox(m, s, 0.615f, 0.628f, 0.1f, 0.02f, VL - 0.02f);
                Nut(m, BP(s, 0.628f, 0f, zc), Dir(s), 0.005f);
                // Plug, boot, lead into the bank's conduit.
                var o = Out(s);
                var plug = BP(s, 0.535f, 0.11f, zc);
                K.Hex(m, plug, o, 0.011f, 0.012f);
                m.Current = Polished;
                B.Tube(m, plug + o * 0.012f, plug + o * 0.036f, 0.007f, 10);
                m.Current = Rubber;
                B.Tube(m, plug + o * 0.034f, plug + o * 0.06f, 0.011f, 12);
                K.Cable(m, 0.005f, BP(s, 0.535f, 0.166f, zc), BP(s, 0.6f, 0.2f, zc), BP(s, 0.6f, 0.18f, zc));
                m.Current = Pipe;
                B.Tube(m, BP(s, 0.6f, 0.16f, 0f), BP(s, 0.6f, 0.16f, VL), 0.02f, 12);
                K.Clamp(m, BP(s, 0.6f, 0.16f, 0.03f), Vector3.UnitZ, 0.02f);
                // Exhaust: flange, runner, collector.
                m.Current = Hot;
                R.OBox(m, BP(s, 0.475f, 0.115f, zc), o, Dir(s), Vector3.UnitZ, 0.005f, 0.035f, 0.055f);
                R.OBox(m, BP(s, 0.475f, 0.15f, zc), o, Dir(s), Vector3.UnitZ, 0.035f, 0.025f, 0.035f);
                B.Tube(m, BP(s, 0.475f, 0.2f, 0f), BP(s, 0.475f, 0.2f, VL), 0.04f, 16);
                foreach (float dz in new[] { -0.048f, 0.048f }) Nut(m, BP(s, 0.475f, 0.12f, zc + dz), o, 0.005f);
                // Intake runner from the head's valley side into the manifold.
                Flange(m, BP(s, 0.5f, -0.11f, zc), -o, 0.036f, 2);
                m.Current = Alu;
                B.Tube(m, BP(s, 0.5f, -0.118f, zc), P(s * 0.04f, 0.69f, zc), 0.026f, 14);
            }
            m.Current = Alu;
            B.Tube(m, P(0f, 0.69f, 0f), P(0f, 0.69f, VL), 0.05f, 24);
        }

        private static void VStart(Mesh m)
        {
            m.Current = Alu;
            Box(m, P(-0.24f, 0.02f, -0.08f), P(0.24f, 0.36f, 0f));
            foreach (float x in new[] { -0.22f, -0.07f, 0.07f, 0.22f })
                foreach (float y in new[] { 0.04f, 0.34f }) Nut(m, P(x, y, -0.08f), -Vector3.UnitZ, 0.005f);
            m.Current = Paint;
            Box(m, P(-0.17f, 0f, -0.08f), P(0.17f, 0.02f, 0f));
            K.DataPlate(m, P(-0.12f, 0.3f, -0.08f), -Vector3.UnitZ, Vector3.UnitX, 0.08f, 0.04f);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Paint;
                BankBox(m, s, 0.12f, 0.56f, 0.22f, -0.03f, 0f);
                K.Eye(m, BP(s, 0.575f, 0f, -0.015f), Vector3.UnitX);
                // Water pump, gear driven, inlet neck flanged for the hose.
                m.Current = Alu;
                B.Tube(m, P(s * 0.15f, 0.12f, -0.08f), P(s * 0.15f, 0.12f, -0.11f), 0.05f, 32);
                B.Tube(m, P(s * 0.19f, 0.12f, -0.095f), P(s * 0.26f, 0.12f, -0.095f), 0.022f, 24);
                B.Tube(m, P(s * 0.26f, 0.12f, -0.095f), P(s * 0.272f, 0.12f, -0.095f), 0.034f, 24);
                foreach (float y in new[] { -0.024f, 0.024f }) Nut(m, P(s * 0.272f, 0.12f + y, -0.095f), s * Vector3.UnitX, 0.004f);
                // Magneto on its bracket, the bank's conduit forward and down into its cap.
                var c = new Vector3(s * 0.165f, 0.495f, -0.11f);
                m.Current = Alu;
                Box(m, P(c.X - 0.04f, 0.36f, -0.08f), P(c.X + 0.04f, 0.445f, -0.04f));
                m.Current = Black;
                Box(m, c - new Vector3(0.045f, 0.05f, 0.05f), c + new Vector3(0.045f, 0.05f, 0.05f));
                B.Tube(m, P(c.X, 0.545f, c.Z), P(c.X, 0.57f, c.Z), 0.035f, 24);
                var cd = BP(s, 0.6f, 0.16f, 0f);
                m.Current = Pipe;
                B.Tube(m, cd, P(cd.X, cd.Y, -0.11f), 0.02f, 16);
                B.Tube(m, P(cd.X, cd.Y, -0.11f), P(c.X, 0.61f, -0.11f), 0.02f, 16);
                B.Tube(m, P(c.X, 0.61f, -0.11f), P(c.X, 0.565f, -0.11f), 0.02f, 16);
                B.Tube(m, P(cd.X, cd.Y, -0.125f), P(cd.X, cd.Y, -0.095f), 0.023f, 16);
                K.Clamp(m, P(cd.X, cd.Y, -0.05f), Vector3.UnitZ, 0.02f);
                // Exhaust collector's front end blanked.
                m.Current = Hot;
                B.Tube(m, BP(s, 0.475f, 0.2f, 0f), BP(s, 0.475f, 0.2f, -0.012f), 0.045f, 24);
                Mount(m, s, 0.24f, 0.33f, 0.1f, -0.07f, -0.01f);
            }
            // Crank pulley, damper; generator; belt over crank, generator and the right pump's pulley.
            m.Current = Paint;
            B.Tube(m, P(0f, VC, -0.08f), P(0f, VC, -0.11f), 0.06f, 48);
            B.Tube(m, P(0f, VC, -0.11f), P(0f, VC, -0.125f), 0.075f, 48);
            m.Current = Black;
            B.Tube(m, P(0f, VC, -0.125f), P(0f, VC, -0.145f), 0.085f, 48);
            K.Hex(m, P(0f, VC, -0.145f), -Vector3.UnitZ, 0.022f, 0.015f);
            m.Current = Paint;
            B.Tube(m, P(0.15f, 0.12f, -0.11f), P(0.15f, 0.12f, -0.125f), 0.05f, 32);
            B.Tube(m, P(0.32f, 0.26f, -0.1f), P(0.32f, 0.26f, 0.0f), 0.06f, 32);
            B.Tube(m, P(0.32f, 0.26f, -0.125f), P(0.32f, 0.26f, -0.1f), 0.045f, 32);
            m.Current = Alu;
            Box(m, P(0.24f, 0.23f, -0.07f), P(0.265f, 0.29f, -0.03f));
            K.Receptacle(m, P(0.32f, 0.32f, -0.05f), Vector3.UnitY, capped: true);
            Belt(m, new[] { new Vector2(0f, VC), new Vector2(0.32f, 0.26f), new Vector2(0.15f, 0.12f) }, new[] { 0.075f, 0.045f, 0.05f }, -0.125f, -0.11f);
            // Intake manifold to the carburettors, air cleaner.
            m.Current = Alu;
            B.Tube(m, P(0f, 0.69f, 0f), P(0f, 0.69f, -0.05f), 0.05f, 32);
            Box(m, P(-0.065f, 0.625f, -0.06f), P(0.065f, 0.755f, -0.05f));
            Box(m, P(-0.06f, 0.63f, -0.13f), P(0.06f, 0.75f, -0.06f));
            foreach (float s in new[] { -1f, 1f }) K.Hex(m, P(s * 0.06f, 0.66f, -0.095f), s * Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Paint;
            B.Tube(m, P(0f, 0.69f, -0.13f), P(0f, 0.69f, -0.22f), 0.08f, 48);
            B.Tube(m, P(0f, 0.69f, -0.22f), P(0f, 0.69f, -0.23f), 0.085f, 48);
            K.Hex(m, P(0f, 0.69f, -0.23f), -Vector3.UnitZ, 0.014f, 0.012f);
        }

        private static void VOutput(Mesh m)
        {
            m.Current = Paint;
            Box(m, P(-0.22f, 0f, 0f), P(0.22f, 0.34f, 0.02f));
            foreach (float s in new[] { -1f, 1f }) BankBox(m, s, 0.12f, 0.56f, 0.22f, 0f, 0.02f);
            var port = Vanilla(Layout.V).Port;
            Housing(m, new Vector3(0f, VC, 0.02f), port.Z, 0.27f, 0.29f, 0.3f, 0.22f, 12);
            // Starter low on -x, solenoid, lead to the junction box on the housing.
            m.Current = Paint;
            B.Tube(m, P(-0.33f, 0.07f, -0.12f), P(-0.33f, 0.07f, 0.1f), 0.055f, 32);
            m.Current = Alu;
            B.Tube(m, P(-0.33f, 0.07f, -0.135f), P(-0.33f, 0.07f, -0.12f), 0.05f, 32);
            Box(m, P(-0.3f, 0.04f, 0.06f), P(-0.26f, 0.1f, 0.1f));
            m.Current = Black;
            B.Tube(m, P(-0.33f, 0.145f, -0.08f), P(-0.33f, 0.145f, 0.04f), 0.03f, 24);
            K.Hex(m, P(-0.33f, 0.175f, 0f), Vector3.UnitY, 0.008f, 0.008f);
            Box(m, P(-0.06f, 0.49f, 0.03f), P(0.06f, 0.54f, 0.09f));
            K.Receptacle(m, P(-0.06f, 0.515f, 0.06f), -Vector3.UnitX);
            K.Receptacle(m, P(0.02f, 0.54f, 0.06f), Vector3.UnitY, capped: true);
            K.Cable(m, 0.006f, P(-0.105f, 0.515f, 0.06f), P(-0.2f, 0.5f, 0.06f), P(-0.33f, 0.3f, 0.04f), P(-0.33f, 0.183f, 0f));
            foreach (float s in new[] { -1f, 1f })
            {
                // Exhaust collector out to its outlet flange.
                var o = Out(s);
                m.Current = Hot;
                B.Tube(m, BP(s, 0.475f, 0.2f, 0f), BP(s, 0.475f, 0.2f, 0.1f), 0.04f, 24);
                B.Tube(m, BP(s, 0.475f, 0.2f, 0.1f), BP(s, 0.475f, 0.2f, 0.115f), 0.062f, 24);
                HexCircle(m, BP(s, 0.475f, 0.2f, 0.115f), Vector3.UnitZ, 0.051f, 4, 0.005f);
                m.Current = Dark;
                B.Tube(m, BP(s, 0.475f, 0.2f, 0.115f), BP(s, 0.475f, 0.2f, 0.116f), 0.03f, 24);
                _ = o;
                // Conduit end blanked.
                m.Current = Pipe;
                B.Tube(m, BP(s, 0.6f, 0.16f, 0f), BP(s, 0.6f, 0.16f, 0.02f), 0.02f, 16);
                K.Hex(m, BP(s, 0.6f, 0.16f, 0.02f), Vector3.UnitZ, 0.024f, 0.012f);
                Mount(m, s, 0.28f, 0.36f, VC - 0.02f, 0.04f, 0.1f);
            }
            m.Current = Alu;
            B.Tube(m, P(0f, 0.69f, 0f), P(0f, 0.69f, 0.015f), 0.055f, 32);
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
            m.Current = Paint;
            B.Tube(m, P(0f, 0f, -0.1f), P(0f, 0f, 0.1f), 0.21f, 48);
            B.Tube(m, P(0f, 0f, -0.006f), P(0f, 0f, 0.006f), 0.225f, 36);
            B.Tube(m, P(0f, 0f, 0.1f), P(0f, 0f, 0.13f), 0.21f, 48, 0.19f);
            B.Tube(m, P(0f, 0f, 0.13f), P(0f, 0f, 0.24f), 0.19f, 48, 0.13f);
            // Reduction housing and output flange (the driveshaft port at z 0.304).
            m.Current = Alu;
            B.Tube(m, P(0f, 0f, 0.235f), P(0f, 0f, 0.245f), 0.15f, 36);
            HexCircle(m, P(0f, 0f, 0.245f), z, 0.14f, 8, 0.006f);
            m.Current = Alu;
            B.Tube(m, P(0f, 0f, 0.245f), P(0f, 0f, 0.29f), 0.13f, 48);
            m.Current = Polished;
            B.Tube(m, P(0f, 0f, 0.29f), P(0f, 0f, 0.304f), 0.1f, 48);
            HexCircle(m, P(0f, 0f, 0.304f), z, 0.078f, 8, 0.006f);
            m.Current = Dark;
            B.Tube(m, P(0f, 0f, 0.304f), P(0f, 0f, 0.305f), 0.035f, 24);
            // Ignition ring on four standoffs and two magnetos on the nose, all in the gaps no cylinder lands in.
            m.Current = Pipe;
            Ring(m, HarnessR, HarnessZ, 0.012f, 24, 6);
            foreach (float deg in new[] { -12f, 12f, 170f, 190f })
            {
                var u = Clear(deg);
                m.Current = Paint;
                R.OBox(m, u * 0.215f + z * HarnessZ, u, Vector3.Cross(z, u), z, 0.045f, 0.008f, 0.01f);
                K.Clamp(m, u * HarnessR + z * HarnessZ, Vector3.Cross(z, u), 0.012f);
            }
            foreach (float deg in new[] { -28f, 28f })
            {
                var u = Clear(deg);
                var side = Vector3.Cross(z, u);
                m.Current = Black;
                R.OBox(m, u * 0.2f + z * 0.23f, side, u, z, 0.04f, 0.045f, 0.05f);
                K.Line(m, 0.007f, u * 0.245f + z * 0.23f, u * 0.275f + z * 0.23f, u * 0.275f + z * 0.19f, u * HarnessR + z * (HarnessZ + 0.012f));
            }
            // Supercharger and diffuser case, mounting ring with its four lugs.
            m.Current = Paint;
            B.Tube(m, P(0f, 0f, -0.1f), P(0f, 0f, -0.3f), 0.23f, 48);
            B.Tube(m, P(0f, 0f, -0.1f), P(0f, 0f, -0.112f), 0.24f, 36);
            m.Current = Alu;
            B.Tube(m, P(0f, 0f, -0.3f), P(0f, 0f, -0.32f), 0.26f, 48);
            HexCircle(m, P(0f, 0f, -0.3f), z, 0.245f, 8, 0.006f);
            for (int i = 0; i < 4; i++)
            {
                float a = MathF.PI * 0.25f + i * MathF.PI * 0.5f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                var side = Vector3.Cross(z, u);
                m.Current = Paint;
                R.OBox(m, u * 0.3f + z * -0.31f, u, side, z, 0.045f, 0.03f, 0.012f);
                m.Current = Dark;
                B.Tube(m, u * 0.32f + z * -0.2975f, u * 0.32f + z * -0.3225f, 0.012f, 24);
                m.Current = Rubber;
                B.Tube(m, u * 0.32f + z * -0.2975f, u * 0.32f + z * -0.29f, 0.022f, 24);
                // Standoff back to the cooling baffle, bolted at the baffle.
                m.Current = Paint;
                B.Tube(m, u * 0.3f + z * -0.322f, u * 0.3f + z * -0.44f, 0.016f, 16);
                B.Tube(m, u * 0.3f + z * -0.44f, u * 0.3f + z * -0.43f, 0.028f, 16);
                foreach (float s in new[] { -1f, 1f }) K.Hex(m, u * 0.3f + side * s * 0.019f + z * -0.43f, z, 0.0055f, 0.006f);
            }
            // Accessory case; starter (-x) with its lead to the junction box, generator (+x); carburettor below.
            m.Current = Alu;
            B.Tube(m, P(0f, 0f, -0.32f), P(0f, 0f, -0.42f), 0.2f, 48);
            HexCircle(m, P(0f, 0f, -0.42f), -z, 0.18f, 8, 0.006f);
            m.Current = Paint;
            B.Tube(m, P(-0.2f, 0f, -0.37f), P(-0.33f, 0f, -0.37f), 0.05f, 32);
            B.Tube(m, P(0.2f, 0f, -0.37f), P(0.34f, 0f, -0.37f), 0.055f, 32);
            K.Receptacle(m, P(0.3f, 0.055f, -0.37f), Vector3.UnitY, capped: true);
            var jb = Vector3.Normalize(new Vector3(-1f, -1f, 0f));
            m.Current = Black;
            R.OBox(m, jb * 0.215f + z * -0.37f, Vector3.Cross(z, jb), jb, z, 0.045f, 0.02f, 0.04f);
            K.Receptacle(m, jb * 0.235f + z * -0.37f, jb);
            K.Receptacle(m, jb * 0.215f + z * -0.41f, -z, capped: true);
            K.Receptacle(m, P(-0.28f, -0.05f, -0.37f), -Vector3.UnitY);
            K.Cable(m, 0.006f, P(-0.28f, -0.095f, -0.37f), P(-0.28f, -0.16f, -0.37f), jb * 0.3f + z * -0.37f, jb * 0.28f + z * -0.37f);
            m.Current = Alu;
            Box(m, P(-0.08f, -0.32f, -0.42f), P(0.08f, -0.19f, -0.32f));
            K.Hex(m, P(0.08f, -0.26f, -0.37f), Vector3.UnitX, 0.01f, 0.012f);
            m.Current = Paint;
            B.Tube(m, P(0f, -0.32f, -0.37f), P(0f, -0.38f, -0.37f), 0.06f, 32);
            B.Tube(m, P(0f, -0.38f, -0.37f), P(0f, -0.39f, -0.37f), 0.068f, 32);
            m.Current = Dark;
            B.Tube(m, P(0f, -0.39f, -0.37f), P(0f, -0.391f, -0.37f), 0.05f, 32);
            // Exhaust collector ring and its outlet.
            m.Current = Hot;
            Ring(m, CollectorR, CollectorZ, 0.045f, 24, 10);
            B.Tube(m, P(0f, -CollectorR, CollectorZ), P(0f, -0.63f, CollectorZ), 0.045f, 24);
            B.Tube(m, P(0f, -0.63f, CollectorZ), P(0f, -0.645f, CollectorZ), 0.065f, 24);
            HexCircle(m, P(0f, -0.645f, CollectorZ), -Vector3.UnitY, 0.055f, 4, 0.005f);
            m.Current = Dark;
            B.Tube(m, P(0f, -0.645f, CollectorZ), P(0f, -0.646f, CollectorZ), 0.033f, 24);
            // Cooling fan: the baffle closes the drum toward the engine; the fan turns inside, behind its guard.
            m.Current = Paint;
            Annulus(m, P(0f, 0f, -0.452f), P(0f, 0f, -0.44f), 0.21f, 0.68f, 36);
            Annulus(m, P(0f, 0f, -0.56f), P(0f, 0f, -0.452f), 0.655f, 0.68f, 36);
            Annulus(m, P(0f, 0f, -0.565f), P(0f, 0f, -0.56f), 0.6f, 0.69f, 36);
            HexCircle(m, P(0f, 0f, -0.565f), -z, 0.645f, 12, 0.006f);
            m.Current = Dark;
            Annulus(m, P(0f, 0f, -0.454f), P(0f, 0f, -0.452f), 0.21f, 0.655f, 36);
            m.Current = Paint;
            B.Tube(m, P(0f, 0f, -0.42f), P(0f, 0f, -0.53f), 0.12f, 48);
            K.Hex(m, P(0f, 0f, -0.53f), -z, 0.03f, 0.02f);
            for (int i = 0; i < 10; i++)
            {
                float a = i * MathF.PI / 5f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                var tan = Vector3.Cross(z, u);
                var chord = Vector3.Normalize(tan * 0.8f + z * 0.6f);
                var thick = Vector3.Cross(u, chord);
                R.OBox(m, u * 0.38f + z * -0.505f, u, chord, thick, 0.26f, 0.04f, 0.003f);
            }
            // Guard over the drum's mouth: two rings on eight spokes, bolted to the drum lip.
            m.Current = Pipe;
            Ring(m, 0.36f, -0.575f, 0.006f, 20, 5);
            Ring(m, 0.62f, -0.575f, 0.006f, 28, 5);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * MathF.PI / 4f;
                var u = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                B.Tube(m, u * 0.13f + z * -0.575f, u * 0.66f + z * -0.575f, 0.006f, 6);
                B.Tube(m, u * 0.66f + z * -0.575f, u * 0.66f + z * -0.565f, 0.006f, 6);
            }
        }

        private static void RadialCylinder(Mesh m)
        {
            // The game turns this one cylinder about the crank to every station, -i·360°/N for N from 1 to 9: at 9 the
            // neighbours' mid-plane is 20° off this cylinder's axis, so nothing here reaches past it (Bisect).
            var y = Vector3.UnitY; var z = Vector3.UnitZ;
            // Hold-down flange: narrow across the crank, long along it, four nuts.
            m.Current = Paint;
            Box(m, P(-0.07f, 0.196f, -0.095f), P(0.07f, 0.215f, 0.095f));
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    K.Hex(m, P(sx * 0.055f, 0.215f, sz * 0.078f), y, 0.008f, 0.008f);
            // Barrel: the fins near the root cut back to clear the next cylinder's.
            B.Tube(m, P(0f, 0.215f, 0f), P(0f, 0.43f, 0f), 0.072f, 20);
            for (float h = 0.237f; h <= 0.416f; h += 0.016f)
                B.Tube(m, P(0f, h, 0f), P(0f, h + 0.005f, 0f), MathF.Min(0.097f, Bisect(h) - 0.004f), 12);
            // Head: finned casting, two rocker boxes with covers.
            m.Current = Alu;
            B.Tube(m, P(0f, 0.43f, 0f), P(0f, 0.53f, 0f), 0.088f, 20);
            B.Tube(m, P(0f, 0.53f, 0f), P(0f, 0.575f, 0f), 0.088f, 20, 0.06f);
            for (float h = 0.44f; h <= 0.561f; h += 0.016f) R.OBox(m, P(0f, h, 0f), Vector3.UnitX, y, z, 0.12f, 0.0018f, 0.08f);
            foreach (float s in new[] { -1f, 1f })
            {
                Box(m, P(-0.035f, 0.56f, s * 0.05f - 0.04f), P(0.035f, 0.605f, s * 0.05f + 0.04f));
                Box(m, P(-0.03f, 0.605f, s * 0.05f - 0.035f), P(0.03f, 0.615f, s * 0.05f + 0.035f));
                K.Hex(m, P(0f, 0.615f, s * 0.05f), y, 0.006f, 0.006f);
            }
            // Pushrod tubes on the nose side, packing nuts at both ends.
            foreach (float x in new[] { -0.03f, 0.03f })
            {
                var a = P(x, 0.212f, 0.11f); var b = P(x, 0.57f, 0.09f);
                var d = Vector3.Normalize(b - a);
                m.Current = Pipe;
                B.Tube(m, a, b, 0.011f, 12);
                K.Hex(m, a, d, 0.015f, 0.012f);
                K.Hex(m, b - d * 0.012f, d, 0.015f, 0.012f);
            }
            // Spark plug at the front of the head, its lead down into the ignition ring.
            var plug = P(0f, 0.5f, 0.086f);
            K.Hex(m, plug, z, 0.011f, 0.012f);
            m.Current = Polished;
            B.Tube(m, plug + z * 0.012f, plug + z * 0.03f, 0.007f, 10);
            m.Current = Rubber;
            B.Tube(m, plug + z * 0.028f, plug + z * 0.054f, 0.011f, 12);
            K.Cable(m, 0.005f, P(0f, 0.5f, 0.138f), P(0f, 0.49f, HarnessZ), P(0f, 0.3f, HarnessZ), P(0f, HarnessR + 0.012f, HarnessZ));
            m.Current = Polished;
            B.Tube(m, P(0f, HarnessR + 0.008f, HarnessZ), P(0f, HarnessR + 0.018f, HarnessZ), 0.008f, 10);
            // Intake pipe from the diffuser case to the head's rear, a two-nut flange at each end and a slip joint.
            foreach (var (at, n) in new[] { (P(0f, 0.23f, -0.2f), y), (P(0f, 0.46f, -0.088f), -z) })
            {
                m.Current = Alu;
                B.Tube(m, at - n * 0.002f, at + n * 0.008f, 0.036f, 16);
                var side = Vector3.UnitX;
                foreach (float s in new[] { -1f, 1f }) K.Hex(m, at + n * 0.008f + side * s * 0.028f, n, 0.0055f, 0.006f);
            }
            m.Current = Alu;
            B.Tube(m, P(0f, 0.238f, -0.2f), P(0f, 0.37f, -0.2f), 0.026f, 14);
            B.Tube(m, P(0f, 0.37f, -0.2f), P(0f, 0.46f, -0.096f), 0.026f, 14);
            B.Tube(m, P(0f, 0.37f, -0.215f), P(0f, 0.37f, -0.185f), 0.029f, 14);
            m.Current = Rubber;
            B.Tube(m, P(0f, 0.3f, -0.2f), P(0f, 0.33f, -0.2f), 0.029f, 14);
            // Exhaust stub from the head's rear back into the collector ring.
            m.Current = Hot;
            B.Tube(m, P(0f, 0.535f, -0.075f), P(0f, 0.535f, -0.092f), 0.045f, 16);
            B.Tube(m, P(0f, 0.535f, -0.09f), P(0f, CollectorR, CollectorZ + 0.03f), 0.032f, 16);
            foreach (float x in new[] { -0.034f, 0.034f }) K.Hex(m, P(x, 0.535f, -0.092f), -z, 0.0055f, 0.006f);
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
            B.Tube(m, at - n * 0.002f, at + n * 0.008f, r, 16);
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
            B.Tube(m, c, new Vector3(c.X, c.Y, face - ring), r0, 48, r1);
            Annulus(m, new Vector3(c.X, c.Y, face - ring), new Vector3(c.X, c.Y, face), rIn, rf, 48);
            HexCircle(m, new Vector3(c.X, c.Y, face), z, (rIn + rf) * 0.5f, bolts, 0.006f);
            m.Current = Dark;
            B.Tube(m, new Vector3(c.X, c.Y, face - ring + 0.001f), new Vector3(c.X, c.Y, face - ring + 0.002f), rIn - 0.001f, 48);
            m.Current = Polished;
            B.Tube(m, new Vector3(c.X, c.Y, face - ring + 0.002f), new Vector3(c.X, c.Y, face - 0.012f), rIn * 0.42f, 48);
            K.BoltCircle(m, new Vector3(c.X, c.Y, face - 0.012f), z, rIn * 0.3f, 6, 0.005f);
            m.Current = Dark;
            B.Tube(m, new Vector3(c.X, c.Y, face - 0.012f), new Vector3(c.X, c.Y, face - 0.011f), rIn * 0.15f, 24);
            _ = z0;
        }

        /// <summary>A flat ring between radii, along z from a to b (its axis), walls and both faces.</summary>
        private static void Annulus(Mesh m, Vector3 a, Vector3 b, float rIn, float rOut, int n)
        {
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
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * MathF.PI * 2f / segments, a1 = (i + 1) * MathF.PI * 2f / segments;
                B.Tube(m, new Vector3(MathF.Cos(a0) * r, MathF.Sin(a0) * r, zPlane), new Vector3(MathF.Cos(a1) * r, MathF.Sin(a1) * r, zPlane), tube, sides);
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
                R.OBox(m, new Vector3((pa + pb) * 0.5f, zc), new Vector3(nrm, 0f), Vector3.Normalize(along), Vector3.UnitZ, 0.004f, len * 0.5f, hz);
            }
            m.Current = keep;
        }

        /// <summary>An engine mount on side s: foot from x0 to x1 (outward) at height y, gusset, rubber pad, bolt.</summary>
        private static void Mount(Mesh m, float s, float x0, float x1, float y, float z0, float z1)
        {
            int keep = m.Current;
            float lo = Math.Min(s * x0, s * x1), hi = Math.Max(s * x0, s * x1);
            m.Current = Paint;
            Box(m, P(lo, y, z0), P(hi, y + 0.03f, z1));
            Box(m, P(Math.Min(s * x0, s * (x0 + 0.03f)), y + 0.03f, z0), P(Math.Max(s * x0, s * (x0 + 0.03f)), y + 0.1f, z1));
            m.Current = Rubber;
            Box(m, P(Math.Min(s * (x1 - 0.06f), s * x1), y - 0.03f, z0), P(Math.Max(s * (x1 - 0.06f), s * x1), y, z1));
            Nut(m, P(s * (x1 - 0.03f), y + 0.03f, (z0 + z1) * 0.5f), Vector3.UnitY, 0.007f);
            m.Current = keep;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static void Box(Mesh m, Vector3 lo, Vector3 hi) => B.Box(m, lo, hi);
    }
}
