using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using R = ModuleOverhaul.Models.RadiatorModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Gas turbine engine models: one fixed model per style, scaled as a whole to the turbine's size (no buildable sections).
    /// Built along +z (shaft axis) from the inlet end to the output end, y up, standing on y = 0.
    ///  - Agt1500 (Abrams), the coaxial turbine: compressor end with the air-inlet plenum on top and the accessory gearbox
    ///    beneath (starter, hydraulic pump, fuel control, oil filter); two gas generator bays with the tangential combustor
    ///    scroll to +x, igniters and exciter; the banded recuperator drum round the power turbine and reduction gear, its
    ///    thermocouple harness, the exhaust collector on top and the output flange on the axis. Oil tank (-x) and oil cooler
    ///    (+x) low beside the gas generator.
    ///  - Gtd1000 (T-80), the transaxial turbine: inlet drum with the tall intake duct and the two dust-extraction fans;
    ///    two ribbed compressor and combustor bays with the fuel manifold and injectors; the exhaust volute with its raked
    ///    stack, the dust ducts running into it, and the reduction gearbox with the output flange on its +x side.
    /// Every line ends at a fitting on a boss, every cable at a connector on a box. Sub 0 engine paint, 1 steel tubing,
    /// 2 dark (openings), 3 steel fasteners, 4 heat-tinted metal, 5 brass, 6 rubber, 7 cast aluminium, 8 polished, 9 black.
    /// </summary>
    internal static class TurbineEngineModel
    {
        internal enum Style { Agt1500, Gtd1000 }

        internal const int Paint = 0, Pipe = 1, Dark = 2, Fastener = 3, Hot = 4, Brass = 5, Rubber = 6, Alu = 7, Polished = 8, Black = 9;

        private const float Y = 0.42f;   // shaft axis height

        internal static Mesh Build(Style s) => FcsModel.Centred(Raw(s));

        private static Mesh Raw(Style s)
        {
            var m = new Mesh();
            if (s == Style.Agt1500) Agt(m); else Gtd(m);
            return m;
        }

        /// <summary>The output flange's face centre in the built (centred) model, and the way it faces: where the
        /// driveshaft attaches. AGT1500: on the shaft axis at the reduction gearbox end (+z). GTD-1000: on the gearbox's
        /// +x side, square to the shaft.</summary>
        internal static (Vector3 Point, Vector3 Facing) Output(Style s)
        {
            var m = Raw(s);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var shift = new Vector3(-(lo.X + hi.X) * 0.5f, -lo.Y, -(lo.Z + hi.Z) * 0.5f);
            return s == Style.Agt1500
                ? (AgtPort + shift, Vector3.UnitZ)
                : (GtdPort + shift, Vector3.UnitX);
        }

        // Output flange faces, before centring (AgtRecuperator: flange face z 1.545; GtdOutput: oc + 0.065 x).
        private static readonly Vector3 AgtPort = new(0f, Y, 1.545f);
        private static readonly Vector3 GtdPort = new(0.26f + 0.065f, Y - 0.12f, (0.94f + 0.36f + 0.94f + 0.58f) * 0.5f);

        // ================================================================================================
        // AGT1500
        // ================================================================================================

        private static void Agt(Mesh m)
        {
            AgtCompressor(m);
            AgtGearbox(m);
            for (int i = 0; i < 2; i++) AgtBay(m, 0.34f + i * 0.25f, i == 0);
            AgtRecuperator(m);
            AgtOilTank(m);
            AgtOilCooler(m);
            AgtLines(m);
        }

        /// <summary>z 0 to 0.34: front cover, compressor housing, the air-inlet plenum on top.</summary>
        private static void AgtCompressor(Mesh m)
        {
            m.Current = Paint;
            B.Tube(m, P(0, Y, 0f), P(0, Y, 0.06f), 0.22f, 48, 0.3f);
            B.Tube(m, P(0, Y, 0.06f), P(0, Y, 0.34f), 0.3f, 48);
            // Front cover and its bearing cap.
            m.Current = Alu;
            B.Tube(m, P(0, Y, -0.012f), P(0, Y, 0.002f), 0.2f, 48);
            BoltCircle(m, P(0, Y, -0.012f), -Vector3.UnitZ, 0.175f, 16, 0.006f);
            m.Current = Alu;
            B.Tube(m, P(0, Y, -0.03f), P(0, Y, -0.012f), 0.075f, 32);
            BoltCircle(m, P(0, Y, -0.03f), -Vector3.UnitZ, 0.058f, 6, 0.005f);
            // Ribs along the housing's sides.
            m.Current = Paint;
            foreach (float a in new[] { 20f, 160f, 200f, 340f })
                Rib(m, a, 0.3f, 0.08f, 0.3f, 0.025f);
            Flange(m, 0.315f, 0.3f, 0.33f, 24);
            // Air-inlet plenum: a walled duct, opening up through a guard grid, its bolted flange.
            Duct(m, -0.3f, 0.3f, 0.06f, 0.28f, 0.58f, 0.73f, 0.78f, 0.02f, Paint, 5);
            DuctFlange(m, -0.3f, 0.3f, 0.06f, 0.28f, 0.78f, 0.03f, 6, 3);
            m.Current = Paint;
            foreach (float z in new[] { 0.1f, 0.17f, 0.24f })
                foreach (float s in new[] { -1f, 1f })
                    Box(m, P(s * 0.3f - (s > 0 ? 0f : 0.012f), 0.6f, z - 0.006f), P(s * 0.3f + (s > 0 ? 0.012f : 0f), 0.78f, z + 0.006f));
            DataPlate(m, P(-0.312f, 0.69f, 0.17f), -Vector3.UnitX, Vector3.UnitZ, 0.12f, 0.06f);
            // Lifting eye on the plenum.
            Eye(m, P(0.2f, 0.81f, 0.17f), Vector3.UnitX);
        }

        /// <summary>The accessory gearbox beneath the compressor, and its drives.</summary>
        private static void AgtGearbox(Mesh m)
        {
            m.Current = Alu;
            Box(m, P(-0.32f, 0.035f, 0.04f), P(0.32f, 0.26f, 0.31f));
            Box(m, P(-0.33f, 0.02f, 0.03f), P(0.33f, 0.035f, 0.32f));    // sump pan
            for (int i = 0; i < 8; i++)
            {
                float x = -0.3f + i * (0.6f / 7f);
                Bolt(m, P(x, 0.035f, 0.032f), -Vector3.UnitZ, 0.004f);
            }
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { 0.1f, 0.24f })
                {
                    m.Current = Alu;
                    Box(m, P(s * 0.32f - (s > 0 ? 0f : 0.015f), 0.035f, z - 0.007f), P(s * 0.32f + (s > 0 ? 0.015f : 0f), 0.26f, z + 0.007f));
                }
            Hex(m, P(0.1f, 0.02f, 0.2f), -Vector3.UnitY, 0.012f, 0.012f);    // drain plug
            // Bolted cover on the front face.
            m.Current = Alu;
            Box(m, P(-0.28f, 0.05f, 0.028f), P(0.28f, 0.24f, 0.04f));
            for (int i = 0; i < 5; i++)
            {
                float x = -0.26f + i * 0.13f;
                Bolt(m, P(x, 0.065f, 0.028f), -Vector3.UnitZ, 0.005f);
                Bolt(m, P(x, 0.225f, 0.028f), -Vector3.UnitZ, 0.005f);
            }
            // Starter: flange, body, end cap, terminal box.
            var st = P(-0.17f, 0.15f, 0.028f);
            Pad(m, st, -Vector3.UnitZ, 0.095f, 6);
            m.Current = Paint;
            B.Tube(m, st - Vector3.UnitZ * 0.01f, st - Vector3.UnitZ * 0.17f, 0.075f, 32);
            m.Current = Alu;
            B.Tube(m, st - Vector3.UnitZ * 0.17f, st - Vector3.UnitZ * 0.2f, 0.068f, 32, 0.05f);
            BoltCircle(m, st - Vector3.UnitZ * 0.17f, -Vector3.UnitZ, 0.06f, 4, 0.004f);
            m.Current = Black;
            Box(m, P(-0.2f, 0.225f, -0.15f), P(-0.14f, 0.255f, -0.06f));
            // Hydraulic pump.
            var hp = P(0.16f, 0.13f, 0.028f);
            Pad(m, hp, -Vector3.UnitZ, 0.08f, 6);
            m.Current = Alu;
            B.Tube(m, hp - Vector3.UnitZ * 0.01f, hp - Vector3.UnitZ * 0.12f, 0.06f, 32);
            m.Current = Alu;
            Box(m, P(0.12f, 0.19f, -0.11f), P(0.2f, 0.23f, -0.04f));       // port block
            // Fuel control unit on the +x side, with its throttle lever and a cover.
            m.Current = Alu;
            Box(m, P(0.32f, 0.08f, 0.08f), P(0.44f, 0.24f, 0.28f));
            Box(m, P(0.44f, 0.1f, 0.1f), P(0.448f, 0.22f, 0.26f));
            foreach (float y in new[] { 0.11f, 0.21f })
                foreach (float z in new[] { 0.11f, 0.25f })
                    Bolt(m, P(0.448f, y, z), Vector3.UnitX, 0.004f);
            m.Current = Polished;
            B.Tube(m, P(0.38f, 0.24f, 0.12f), P(0.38f, 0.26f, 0.12f), 0.012f, 16);
            R.OBox(m, P(0.38f, 0.265f, 0.155f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.006f, 0.005f, 0.04f);
            // Oil filter on the -x side: head, can, hex end.
            m.Current = Alu;
            Box(m, P(-0.345f, 0.08f, 0.16f), P(-0.32f, 0.17f, 0.24f));
            m.Current = Paint;
            B.Tube(m, P(-0.345f, 0.125f, 0.2f), P(-0.45f, 0.125f, 0.2f), 0.05f, 32);
            Hex(m, P(-0.45f, 0.125f, 0.2f), -Vector3.UnitX, 0.012f, 0.01f);
            // Electrical junction box (-x face), the starter's cable in, a capped receptacle for the vehicle.
            m.Current = Black;
            Box(m, P(-0.4f, 0.17f, 0.05f), P(-0.32f, 0.25f, 0.14f));
            foreach (float y in new[] { 0.18f, 0.24f })
                foreach (float z in new[] { 0.06f, 0.13f })
                    Bolt(m, P(-0.4f, y, z), -Vector3.UnitX, 0.003f);
            Receptacle(m, P(-0.36f, 0.25f, 0.075f), Vector3.UnitY);
            Receptacle(m, P(-0.36f, 0.17f, 0.11f), -Vector3.UnitY, capped: true);
            Cable(m, 0.008f, P(-0.36f, 0.3f, 0.075f), P(-0.36f, 0.3f, -0.1f), P(-0.2f, 0.3f, -0.1f), P(-0.17f, 0.285f, -0.105f));
            Receptacle(m, P(-0.17f, 0.255f, -0.105f), Vector3.UnitY);
        }

        /// <summary>A gas generator bay from z0 (0.25 long): casing, combustor scroll to +x, access cover, igniter; the
        /// first bay carries the exciter on -x.</summary>
        private static void AgtBay(Mesh m, float z0, bool first)
        {
            const float len = 0.25f;
            float z1 = z0 + len, zc = (z0 + z1) * 0.5f;
            m.Current = Paint;
            B.Tube(m, P(0, Y, z0), P(0, Y, z1), 0.28f, 48);
            m.Current = Hot;
            B.Tube(m, P(0.06f, Y - 0.02f, z0 + 0.03f), P(0.06f, Y - 0.02f, z1 - 0.03f), 0.33f, 48);
            Flange(m, z0, 0.28f, 0.31f, 20);
            // Combustor access cover, bolted.
            var cover = P(0.39f, Y - 0.02f, zc);
            m.Current = Hot;
            B.Tube(m, cover - Vector3.UnitX * 0.02f, cover + Vector3.UnitX * 0.012f, 0.1f, 32);
            m.Current = Paint;
            B.Tube(m, cover + Vector3.UnitX * 0.012f, cover + Vector3.UnitX * 0.02f, 0.07f, 32);
            for (int i = 0; i < 10; i++)
            {
                float a = i * MathF.PI / 5f;
                Bolt(m, cover + Vector3.UnitX * 0.012f + new Vector3(0f, MathF.Cos(a), MathF.Sin(a)) * 0.085f, Vector3.UnitX, 0.005f);
            }
            // Igniter plug at 135 degrees.
            var d = Vector3.Normalize(new Vector3(-1f, 1f, 0f));
            var ig = P(0, Y, zc) + d * 0.28f;
            Hex(m, ig, d, 0.016f, 0.012f);
            m.Current = Polished;
            B.Tube(m, ig + d * 0.012f, ig + d * 0.04f, 0.01f, 16);
            // Clamp bracket for the top lines.
            m.Current = Paint;
            Box(m, P(-0.16f, 0.7f, zc - 0.012f), P(0.16f, 0.74f, zc + 0.012f));
            if (first)
            {
                // Exciter: box on a bracket, cover screws, a lead to each igniter, input from the junction box.
                m.Current = Black;
                Box(m, P(-0.4f, Y - 0.07f, z0 + 0.06f), P(-0.3f, Y + 0.07f, z1 + 0.15f));
                foreach (float y in new[] { Y - 0.06f, Y + 0.06f })
                    foreach (float z in new[] { z0 + 0.07f, z1 + 0.14f })
                        Bolt(m, P(-0.4f, y, z), -Vector3.UnitX, 0.003f);
                Receptacle(m, P(-0.35f, Y + 0.07f, z0 + 0.1f), Vector3.UnitY);
                Receptacle(m, P(-0.35f, Y + 0.07f, z1 + 0.11f), Vector3.UnitY);
                Receptacle(m, P(-0.35f, Y, z1 + 0.15f), Vector3.UnitZ);
            }
        }

        /// <summary>z 0.84 to 1.54: recuperator drum, exhaust collector, harness, mounts, reduction gearbox and output.</summary>
        private static void AgtRecuperator(Mesh m)
        {
            const float z0 = 0.84f, r = 0.37f;
            m.Current = Hot;
            B.Tube(m, P(0, Y, z0), P(0, Y, z0 + 0.06f), 0.3f, 48, r);
            B.Tube(m, P(0, Y, z0 + 0.06f), P(0, Y, 1.38f), r, 48);
            B.Tube(m, P(0, Y, 1.38f), P(0, Y, 1.44f), r, 48, 0.24f);
            // Bands, each with its T-bolt clamp.
            for (int i = 0; i < 4; i++)
            {
                float zb = 0.96f + i * 0.13f;
                m.Current = Fastener;
                B.Tube(m, P(0, Y, zb), P(0, Y, zb + 0.025f), r + 0.006f, 48);
                var a = Vector3.Normalize(new Vector3(0.5f, -0.86f, 0f));
                var c = P(0, Y, zb + 0.0125f) + a * (r + 0.02f);
                var t = Vector3.Cross(a, Vector3.UnitZ);
                R.OBox(m, c, t, a, Vector3.UnitZ, 0.03f, 0.014f, 0.0125f);
                m.Current = Polished;
                B.Tube(m, c - t * 0.05f, c + t * 0.05f, 0.005f, 16);
                Hex(m, c + t * 0.03f, t, 0.009f, 0.008f);
            }
            // Exhaust collector: a walled duct on top, its bolted flange.
            Duct(m, -0.3f, 0.3f, 0.98f, 1.3f, 0.64f, 0.795f, 0.83f, 0.02f, Hot, 0);
            DuctFlange(m, -0.3f, 0.3f, 0.98f, 1.3f, 0.83f, 0.03f, 6, 4);
            m.Current = Hot;
            foreach (float z in new[] { 1.06f, 1.14f, 1.22f })
                foreach (float s in new[] { -1f, 1f })
                    Box(m, P(s * 0.3f - (s > 0 ? 0f : 0.012f), 0.66f, z - 0.006f), P(s * 0.3f + (s > 0 ? 0.012f : 0f), 0.83f, z + 0.006f));
            // Thermocouple harness on the front dish: eight probes on a ring, a lead to the junction box.
            const float hr = 0.35f, hz = 0.862f;
            var ring = new Vector3[25];
            for (int i = 0; i <= 24; i++)
            {
                float a = i * MathF.PI * 2f / 24f;
                ring[i] = P(MathF.Cos(a) * hr, Y + MathF.Sin(a) * hr, hz);
            }
            m.Current = Pipe;
            for (int i = 0; i < 24; i++) B.Tube(m, ring[i], ring[i + 1], 0.005f, 8);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * MathF.PI / 4f;
                var at = P(MathF.Cos(a) * hr, Y + MathF.Sin(a) * hr, hz);
                Hex(m, at, -Vector3.UnitZ, 0.01f, 0.008f);
            }
            // Junction box on the drum's -x side: harness and exciter leads in, vehicle receptacle capped.
            m.Current = Black;
            Box(m, P(-0.46f, Y - 0.06f, 0.92f), P(-0.365f, Y + 0.08f, 1.04f));
            foreach (float y in new[] { Y - 0.05f, Y + 0.07f })
                foreach (float z in new[] { 0.93f, 1.03f })
                    Bolt(m, P(-0.46f, y, z), -Vector3.UnitX, 0.003f);
            Receptacle(m, P(-0.43f, Y + 0.08f, 0.95f), Vector3.UnitY);
            Receptacle(m, P(-0.43f, Y + 0.02f, 0.92f), -Vector3.UnitZ);
            Receptacle(m, P(-0.43f, Y - 0.06f, 1.0f), -Vector3.UnitY, capped: true);
            Cable(m, 0.006f, P(-0.43f, Y + 0.128f, 0.95f), P(-0.43f, Y + 0.16f, 0.95f), P(-0.27f, Y + 0.27f, 0.85f), P(-0.247f, Y + 0.247f, 0.862f));
            Cable(m, 0.007f, P(-0.35f, Y, 0.788f), P(-0.35f, Y, 0.83f), P(-0.43f, Y + 0.02f, 0.85f), P(-0.43f, Y + 0.02f, 0.872f));
            // Engine mounts: trunnion brackets either side (the -x one behind the junction box).
            foreach (float s in new[] { -1f, 1f })
            {
                float zm = s > 0 ? 1.12f : 1.2f;
                m.Current = Paint;
                Box(m, P(s > 0 ? 0.38f : -0.47f, Y - 0.07f, zm - 0.05f), P(s > 0 ? 0.47f : -0.38f, Y + 0.05f, zm + 0.05f));
                m.Current = Dark;
                B.Tube(m, P(s * 0.44f, Y - 0.01f, zm - 0.0505f), P(s * 0.44f, Y - 0.01f, zm + 0.0505f), 0.018f, 24);
                foreach (float z in new[] { zm - 0.035f, zm + 0.035f })
                    Bolt(m, P(s * 0.425f, Y + 0.05f, z), Vector3.UnitY, 0.005f);
            }
            // Reduction gearbox with ribs, its flange, the output flange and spline hub.
            m.Current = Alu;
            B.Tube(m, P(0, Y, 1.44f), P(0, Y, 1.52f), 0.2f, 48);
            for (int i = 0; i < 8; i++)
            {
                float a = i * MathF.PI / 4f + MathF.PI / 8f;
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                R.OBox(m, P(0, Y, 1.48f) + d * 0.21f, d, Vector3.Cross(Vector3.UnitZ, d), Vector3.UnitZ, 0.012f, 0.006f, 0.04f);
            }
            BoltCircle(m, P(0, Y, 1.44f), -Vector3.UnitZ, 0.22f, 16, 0.005f, behind: true);
            m.Current = Polished;
            B.Tube(m, P(0, Y, 1.52f), P(0, Y, 1.545f), 0.12f, 48);
            BoltCircle(m, P(0, Y, 1.545f), Vector3.UnitZ, 0.095f, 8, 0.006f);
            m.Current = Dark;
            B.Tube(m, P(0, Y, 1.545f), P(0, Y, 1.546f), 0.04f, 24);
            Eye(m, P(0f, Y + 0.3f, 1.41f), Vector3.UnitX);
        }

        /// <summary>The oil tank, low on -x beside the gas generator: straps, filler, sight glass.</summary>
        private static void AgtOilTank(Mesh m)
        {
            m.Current = Paint;
            Box(m, P(-0.49f, 0.05f, 0.42f), P(-0.31f, 0.29f, 0.82f));
            foreach (float z in new[] { 0.5f, 0.74f })
            {
                m.Current = Fastener;
                Box(m, P(-0.5f, 0.04f, z - 0.015f), P(-0.49f, 0.3f, z + 0.015f));
                Box(m, P(-0.5f, 0.29f, z - 0.015f), P(-0.3f, 0.3f, z + 0.015f));
                Box(m, P(-0.5f, 0.04f, z - 0.015f), P(-0.3f, 0.05f, z + 0.015f));
                Bolt(m, P(-0.31f, 0.3f, z), Vector3.UnitY, 0.005f);
            }
            // Filler neck and cap.
            m.Current = Paint;
            B.Tube(m, P(-0.4f, 0.29f, 0.62f), P(-0.4f, 0.33f, 0.62f), 0.03f, 32);
            m.Current = Polished;
            B.Tube(m, P(-0.4f, 0.33f, 0.62f), P(-0.4f, 0.345f, 0.62f), 0.04f, 32);
            R.OBox(m, P(-0.4f, 0.352f, 0.62f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.03f, 0.007f, 0.005f);
            // Sight glass on the outer face.
            m.Current = Polished;
            B.Tube(m, P(-0.49f, 0.15f, 0.62f), P(-0.497f, 0.15f, 0.62f), 0.03f, 32);
            m.Current = Dark;
            B.Tube(m, P(-0.497f, 0.15f, 0.62f), P(-0.4975f, 0.15f, 0.62f), 0.021f, 32);
            DataPlate(m, P(-0.49f, 0.22f, 0.7f), -Vector3.UnitX, Vector3.UnitZ, 0.07f, 0.035f);
        }

        /// <summary>The oil cooler, low on +x: end tanks and a finned core facing out.</summary>
        private static void AgtOilCooler(Mesh m)
        {
            m.Current = Alu;
            Box(m, P(0.3f, 0.05f, 0.42f), P(0.5f, 0.25f, 0.48f));
            Box(m, P(0.3f, 0.05f, 0.76f), P(0.5f, 0.25f, 0.82f));
            Box(m, P(0.3f, 0.05f, 0.48f), P(0.49f, 0.065f, 0.76f));
            Box(m, P(0.3f, 0.235f, 0.48f), P(0.49f, 0.25f, 0.76f));
            m.Current = Dark;
            Box(m, P(0.3f, 0.065f, 0.48f), P(0.47f, 0.235f, 0.76f));
            m.Current = Alu;
            for (float z = 0.485f; z < 0.758f; z += 0.007f)
                Box(m, P(0.47f, 0.065f, z), P(0.49f, 0.235f, z + 0.0015f));
            foreach (float z in new[] { 0.45f, 0.79f })
            {
                Bolt(m, P(0.5f, 0.09f, z), Vector3.UnitX, 0.005f);
                Bolt(m, P(0.5f, 0.21f, z), Vector3.UnitX, 0.005f);
            }
        }

        /// <summary>Lines: oil to and from tank and cooler, fuel from the fuel control to the combustor, the two top lines,
        /// the hydraulic pump's lines to its port block, the igniter leads.</summary>
        private static void AgtLines(Mesh m)
        {
            // Oil: tank and cooler to the gearbox.
            foreach (float s in new[] { -1f, 1f })
                foreach (float y in new[] { 0.11f, 0.19f })
                {
                    var a = P(s * 0.4f, y, 0.42f);
                    var b = P(s * (s > 0 ? 0.34f : 0.34f), y, 0.3f);
                    Line(m, 0.009f, a, P(s * 0.4f, y, 0.34f), P(s * 0.34f, y, 0.34f), P(s * 0.34f, y, 0.31f));
                    Boss(m, a, -Vector3.UnitZ, 0.009f);
                }
            // Fuel: fuel control unit up to the combustor scroll.
            Boss(m, P(0.4f, 0.24f, 0.2f), Vector3.UnitY, 0.009f);
            Line(m, 0.009f, P(0.4f, 0.24f, 0.2f), P(0.4f, 0.33f, 0.2f), P(0.4f, 0.33f, 0.36f), P(0.383f, 0.33f, 0.4f));
            Boss(m, P(0.383f, 0.33f, 0.4f), Vector3.UnitX, 0.009f);
            // Two lines along the top, bearing oil supply and scavenge, from the compressor flange to the front dish.
            foreach (float x in new[] { -0.1f, 0.1f })
            {
                Line(m, 0.011f, P(x, 0.72f, 0.3f), P(x, 0.755f, 0.32f), P(x, 0.755f, 0.84f), P(x, 0.735f, 0.875f));
                foreach (float z in new[] { 0.465f, 0.715f }) Clamp(m, P(x, 0.755f, z), Vector3.UnitZ, 0.011f);
            }
            // Hydraulic pump lines to the port block.
            foreach (float x in new[] { 0.14f, 0.18f })
            {
                Line(m, 0.008f, P(x, 0.23f, -0.075f), P(x, 0.29f, -0.075f), P(x, 0.29f, 0.0f), P(x, 0.262f, 0.03f));
            }
            // Igniter leads from the exciter.
            foreach (var (from, zc) in new[] { (P(-0.35f, Y + 0.12f, 0.44f), 0.465f), (P(-0.35f, Y + 0.12f, 0.70f), 0.715f) })
            {
                var d = Vector3.Normalize(new Vector3(-1f, 1f, 0f));
                var ig = P(0, Y, zc) + d * 0.32f;
                Cable(m, 0.006f, from, P(from.X, from.Y + 0.03f, zc), ig + d * 0.03f, ig);
            }
        }

        // ================================================================================================
        // GTD-1000
        // ================================================================================================

        private static void Gtd(Mesh m)
        {
            GtdInlet(m);
            for (int i = 0; i < 2; i++) GtdBay(m, 0.36f + i * 0.29f, i == 0);
            GtdOutput(m);
        }

        /// <summary>z 0 to 0.36: inlet drum and front cover, intake duct, dust fans, compressor cone.</summary>
        private static void GtdInlet(Mesh m)
        {
            m.Current = Paint;
            B.Tube(m, P(0, Y, 0f), P(0, Y, 0.2f), 0.38f, 48);
            B.Tube(m, P(0, Y, 0.2f), P(0, Y, 0.36f), 0.36f, 48, 0.28f);
            Flange(m, 0.2f, 0.36f, 0.39f, 24);
            // Front cover: ribs, bolt circle, bearing cap.
            m.Current = Alu;
            B.Tube(m, P(0, Y, -0.012f), P(0, Y, 0.002f), 0.34f, 48);
            BoltCircle(m, P(0, Y, -0.012f), -Vector3.UnitZ, 0.32f, 20, 0.006f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * MathF.PI / 4f;
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                m.Current = Alu;
                R.OBox(m, P(0, Y, -0.02f) + d * 0.2f, d, Vector3.Cross(Vector3.UnitZ, d), Vector3.UnitZ, 0.1f, 0.007f, 0.01f);
            }
            m.Current = Alu;
            B.Tube(m, P(0, Y, -0.04f), P(0, Y, -0.012f), 0.09f, 48);
            BoltCircle(m, P(0, Y, -0.04f), -Vector3.UnitZ, 0.07f, 8, 0.005f);
            // Intake duct on top.
            Duct(m, -0.3f, 0.3f, 0.02f, 0.19f, 0.62f, 0.81f, 0.86f, 0.02f, Paint, 4);
            DuctFlange(m, -0.3f, 0.3f, 0.02f, 0.19f, 0.86f, 0.03f, 6, 2);
            m.Current = Paint;
            foreach (float x in new[] { -0.15f, 0f, 0.15f })
                foreach (float s in new[] { -1f, 1f })
                {
                    float z = s > 0 ? 0.19f : 0.02f;
                    Box(m, P(x - 0.006f, 0.64f, Math.Min(z, z + s * 0.012f)), P(x + 0.006f, 0.86f, Math.Max(z, z + s * 0.012f)));
                }
            Eye(m, P(0.24f, 0.89f, 0.105f), Vector3.UnitZ);
            // Dust-extraction fans: scroll housing, outlet flange, motor with a lead to the junction box.
            foreach (float s in new[] { -1f, 1f })
            {
                var c = P(s * 0.4f, 0.36f, 0.1f);
                m.Current = Paint;
                B.Tube(m, P(s * 0.34f, 0.36f, 0.1f), P(s * 0.44f, 0.36f, 0.1f), 0.1f, 48);
                m.Current = Alu;
                B.Tube(m, P(s * 0.44f, 0.36f, 0.1f), P(s * 0.5f, 0.36f, 0.1f), 0.06f, 32);
                foreach (float z in new[] { 0.05f, 0.08f, 0.11f, 0.14f })
                    Box(m, P(Math.Min(s * 0.44f, s * 0.5f), 0.36f + 0.058f, z - 0.003f), P(Math.Max(s * 0.44f, s * 0.5f), 0.36f + 0.066f, z + 0.003f));
                Receptacle(m, P(s * 0.47f, 0.3f, 0.1f), -Vector3.UnitY);
                Cable(m, 0.006f, P(s * 0.47f, 0.255f, 0.1f), P(s * 0.47f, 0.2f, 0.1f), P(s * 0.3f, 0.12f, 0.5f), P(s * 0.1f, 0.12f, 0.5f));
                // Outlet: flange then the duct running back.
                m.Current = Paint;
                B.Tube(m, P(s * 0.45f, 0.36f, 0.19f), P(s * 0.45f, 0.36f, 0.21f), 0.065f, 32);
                BoltCircle(m, P(s * 0.45f, 0.36f, 0.21f), Vector3.UnitZ, 0.056f, 6, 0.004f);
            }
        }

        /// <summary>A compressor and combustor bay from z0 (0.29 long): ribbed casing, joint flange, fuel manifold and six
        /// injectors; the first carries the igniters, the fuel control unit beneath and the ignition unit.</summary>
        private static void GtdBay(Mesh m, float z0, bool first)
        {
            const float len = 0.29f;
            float z1 = z0 + len, zc = (z0 + z1) * 0.5f;
            m.Current = Paint;
            B.Tube(m, P(0, Y, z0), P(0, Y, z1), 0.28f, 48);
            foreach (float zr in new[] { z0 + 0.04f, z1 - 0.06f })
                B.Tube(m, P(0, Y, zr), P(0, Y, zr + 0.018f), 0.3f, 48);
            Flange(m, z0, 0.28f, 0.31f, 20);
            // Fuel manifold ring and the injectors.
            const float mr = 0.33f;
            m.Current = Pipe;
            for (int i = 0; i < 24; i++)
            {
                float a0 = i * MathF.PI / 12f, a1 = (i + 1) * MathF.PI / 12f;
                B.Tube(m, P(MathF.Cos(a0) * mr, Y + MathF.Sin(a0) * mr, zc), P(MathF.Cos(a1) * mr, Y + MathF.Sin(a1) * mr, zc), 0.008f, 8);
            }
            for (int i = 0; i < 6; i++)
            {
                float a = MathF.PI / 6f + i * MathF.PI / 3f;
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                var at = P(0, Y, zc) + d * 0.28f;
                Pad(m, at, d, 0.03f, 3);
                m.Current = Polished;
                B.Tube(m, at + d * 0.008f, at + d * 0.045f, 0.012f, 16);
                Hex(m, at + d * 0.045f, d, 0.014f, 0.01f);
            }
            if (first)
            {
                // Igniters at the top, leads to the ignition unit.
                foreach (float s in new[] { -1f, 1f })
                {
                    var d = Vector3.Normalize(new Vector3(s * 0.5f, 1f, 0f));
                    var ig = P(0, Y, z0 + 0.03f) + d * 0.28f;
                    Hex(m, ig, d, 0.016f, 0.012f);
                    m.Current = Polished;
                    B.Tube(m, ig + d * 0.012f, ig + d * 0.04f, 0.01f, 16);
                    Cable(m, 0.006f, ig + d * 0.04f, ig + d * 0.08f, P(s * 0.38f, 0.5f, z0 + 0.03f), P(s * 0.38f, 0.25f, z0 + 0.12f), P(s * 0.12f, 0.12f, z0 + 0.25f));
                }
                // Fuel control unit and ignition unit beneath, a feed up to the manifold.
                m.Current = Alu;
                Box(m, P(-0.16f, 0.03f, z0 + 0.05f), P(0.16f, 0.12f, z1 + 0.2f));
                foreach (float x in new[] { -0.14f, 0.14f })
                    foreach (float z in new[] { z0 + 0.07f, z1 + 0.18f })
                        Bolt(m, P(x, 0.12f, z), Vector3.UnitY, 0.004f);
                Receptacle(m, P(-0.1f, 0.12f, z0 + 0.25f), Vector3.UnitY);
                Receptacle(m, P(0.1f, 0.12f, z0 + 0.25f), Vector3.UnitY);
                Receptacle(m, P(0f, 0.12f, z1 + 0.12f), Vector3.UnitY);
                Receptacle(m, P(0.12f, 0.12f, z1 + 0.05f), Vector3.UnitY, capped: true);
                Boss(m, P(0f, 0.12f, z0 + 0.1f), Vector3.UnitY, 0.009f);
                var bottom = P(0f, Y - mr, zc);
                Line(m, 0.009f, P(0f, 0.12f, z0 + 0.1f), P(0f, 0.12f + 0.04f, z0 + 0.1f), P(0f, bottom.Y - 0.02f, zc), bottom);
                DataPlate(m, P(0.16f, 0.075f, z1), Vector3.UnitX, Vector3.UnitZ, 0.1f, 0.05f);
            }
            else
            {
                // The second manifold is fed from the first.
                Line(m, 0.007f, P(0.33f * MathF.Cos(-0.4f), Y + 0.33f * MathF.Sin(-0.4f), z0 - 0.145f), P(0.33f * MathF.Cos(-0.4f), Y + 0.33f * MathF.Sin(-0.4f), zc));
            }
        }

        /// <summary>z 0.94 to 1.52: turbine casing and harness, exhaust volute and stack, dust duct entries, reduction
        /// gearbox, the output at +x.</summary>
        private static void GtdOutput(Mesh m)
        {
            const float z0 = 0.94f;
            m.Current = Hot;
            B.Tube(m, P(0, Y, z0), P(0, Y, z0 + 0.08f), 0.3f, 48);
            Flange(m, z0, 0.3f, 0.32f, 20);
            B.Tube(m, P(0, Y, z0 + 0.08f), P(0, Y, z0 + 0.36f), 0.41f, 48);
            m.Current = Hot;
            B.Tube(m, P(0, Y, z0 + 0.08f), P(0, Y, z0 + 0.1f), 0.425f, 48);
            BoltCircle(m, P(0, Y, z0 + 0.08f), -Vector3.UnitZ, 0.415f, 28, 0.005f, behind: true);
            // Thermocouple harness round the turbine casing, lead to the junction box.
            const float hr = 0.315f, hz = z0 + 0.045f;
            m.Current = Pipe;
            for (int i = 0; i < 24; i++)
            {
                float a0 = i * MathF.PI / 12f, a1 = (i + 1) * MathF.PI / 12f;
                B.Tube(m, P(MathF.Cos(a0) * hr, Y + MathF.Sin(a0) * hr, hz), P(MathF.Cos(a1) * hr, Y + MathF.Sin(a1) * hr, hz), 0.005f, 8);
            }
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * MathF.PI / 4f;
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                Hex(m, P(0, Y, hz) + d * 0.3f, d, 0.01f, 0.012f);
            }
            // Raked exhaust stack: tilted walled duct, flange on its mouth.
            var c = P(0f, Y + 0.36f, z0 + 0.26f);
            var up = Vector3.Normalize(new Vector3(0f, 1f, 0.45f));
            var back = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, up));
            m.Current = Hot;
            const float hw = 0.24f, hd = 0.11f, wall = 0.02f, hh = 0.11f;
            R.OBox(m, c - up * 0.06f, Vector3.UnitX, up, back, hw, hh - 0.06f, hd);
            foreach (float s in new[] { -1f, 1f })
            {
                R.OBox(m, c + up * 0.05f + Vector3.UnitX * s * (hw - wall * 0.5f), Vector3.UnitX, up, back, wall * 0.5f, hh - 0.05f, hd);
                R.OBox(m, c + up * 0.05f + back * s * (hd - wall * 0.5f), Vector3.UnitX, up, back, hw, hh - 0.05f, wall * 0.5f);
            }
            m.Current = Dark;
            R.OBox(m, c - up * 0.0f + up * 0.001f, Vector3.UnitX, up, back, hw - wall, 0.0005f, hd - wall);
            var mouth = c + up * hh;
            m.Current = Hot;
            foreach (float s in new[] { -1f, 1f })
            {
                R.OBox(m, mouth + up * 0.01f + Vector3.UnitX * s * (hw + 0.005f), Vector3.UnitX, up, back, 0.025f, 0.01f, hd + 0.03f);
                R.OBox(m, mouth + up * 0.01f + back * s * (hd + 0.005f), Vector3.UnitX, up, back, hw + 0.03f, 0.01f, 0.025f);
            }
            for (int i = 0; i < 6; i++)
            {
                float x = -0.21f + i * 0.084f;
                Bolt(m, mouth + up * 0.02f + Vector3.UnitX * x + back * (hd + 0.012f), up, 0.005f);
                Bolt(m, mouth + up * 0.02f + Vector3.UnitX * x - back * (hd + 0.012f), up, 0.005f);
            }
            // Dust ducts run back into the volute, a flanged joint at each bay.
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Pipe;
                B.Tube(m, P(s * 0.45f, 0.36f, 0.21f), P(s * 0.45f, 0.36f, z0 + 0.12f), 0.045f, 24);
                foreach (float zj in new[] { 0.5f, 0.79f })
                {
                    m.Current = Pipe;
                    B.Tube(m, P(s * 0.45f, 0.36f, zj), P(s * 0.45f, 0.36f, zj + 0.012f), 0.058f, 24);
                    BoltCircle(m, P(s * 0.45f, 0.36f, zj + 0.012f), Vector3.UnitZ, 0.052f, 6, 0.003f);
                }
                foreach (float zc in new[] { 0.36f, 0.65f })
                {
                    Clamp(m, P(s * 0.45f, 0.36f, zc), Vector3.UnitZ, 0.045f);
                    m.Current = Paint;
                    Box(m, P(Math.Min(s * 0.3f, s * 0.43f), 0.35f, zc - 0.01f), P(Math.Max(s * 0.3f, s * 0.43f), 0.37f, zc + 0.01f));
                }
                m.Current = Pipe;
                B.Tube(m, P(s * 0.45f, 0.36f, z0 + 0.12f), P(s * 0.38f, 0.36f, z0 + 0.18f), 0.045f, 24);
            }
            // Reduction gearbox: ribbed cast case, inspection covers, breather, drain, mounts.
            const float g0 = z0 + 0.36f, g1 = z0 + 0.58f;
            m.Current = Alu;
            Box(m, P(-0.26f, Y - 0.36f, g0), P(0.26f, Y + 0.18f, g1));
            foreach (float y in new[] { Y - 0.25f, Y - 0.08f, Y + 0.08f })
                Box(m, P(-0.272f, y - 0.007f, g0), P(0.272f, y + 0.007f, g1));
            m.Current = Alu;
            Box(m, P(-0.2f, Y - 0.3f, g1), P(0.2f, Y + 0.12f, g1 + 0.012f));
            for (int i = 0; i < 4; i++)
            {
                float x = -0.18f + i * 0.12f;
                Bolt(m, P(x, Y - 0.285f, g1 + 0.012f), Vector3.UnitZ, 0.005f);
                Bolt(m, P(x, Y + 0.105f, g1 + 0.012f), Vector3.UnitZ, 0.005f);
            }
            foreach (float y in new[] { Y - 0.19f, Y - 0.02f })
            {
                Bolt(m, P(-0.185f, y, g1 + 0.012f), Vector3.UnitZ, 0.005f);
                Bolt(m, P(0.185f, y, g1 + 0.012f), Vector3.UnitZ, 0.005f);
            }
            DataPlate(m, P(0f, Y - 0.09f, g1 + 0.012f), Vector3.UnitZ, Vector3.UnitX, 0.12f, 0.06f);
            m.Current = Polished;
            B.Tube(m, P(-0.15f, Y + 0.18f, g0 + 0.1f), P(-0.15f, Y + 0.21f, g0 + 0.1f), 0.012f, 16);
            B.Tube(m, P(-0.15f, Y + 0.21f, g0 + 0.1f), P(-0.15f, Y + 0.235f, g0 + 0.1f), 0.022f, 24);
            Hex(m, P(0.12f, Y - 0.36f, g0 + 0.11f), -Vector3.UnitY, 0.014f, 0.012f);
            Eye(m, P(0.12f, Y + 0.21f, g0 + 0.11f), Vector3.UnitZ);
            // Output on +x: housing, flange, spline hub.
            var oc = P(0.26f, Y - 0.12f, (g0 + g1) * 0.5f);
            m.Current = Alu;
            B.Tube(m, oc, oc + Vector3.UnitX * 0.04f, 0.1f, 48);
            BoltCircle(m, oc + Vector3.UnitX * 0.04f, Vector3.UnitX, 0.085f, 8, 0.005f, behind: true);
            m.Current = Polished;
            B.Tube(m, oc + Vector3.UnitX * 0.04f, oc + Vector3.UnitX * 0.065f, 0.12f, 48);
            BoltCircle(m, oc + Vector3.UnitX * 0.065f, Vector3.UnitX, 0.095f, 8, 0.006f);
            m.Current = Dark;
            B.Tube(m, oc + Vector3.UnitX * 0.065f, oc + Vector3.UnitX * 0.066f, 0.04f, 24);
            // Junction box on the gearbox -x face: harness, fan and ignition leads in, vehicle receptacle capped.
            m.Current = Black;
            Box(m, P(-0.34f, Y - 0.2f, g0 + 0.04f), P(-0.26f, Y - 0.04f, g0 + 0.18f));
            foreach (float y in new[] { Y - 0.19f, Y - 0.05f })
                foreach (float z in new[] { g0 + 0.05f, g0 + 0.17f })
                    Bolt(m, P(-0.34f, y, z), -Vector3.UnitX, 0.003f);
            Receptacle(m, P(-0.3f, Y - 0.04f, g0 + 0.08f), Vector3.UnitY);
            Receptacle(m, P(-0.3f, Y - 0.2f, g0 + 0.14f), -Vector3.UnitY, capped: true);
            Cable(m, 0.006f, P(-0.3f, Y + 0.005f, g0 + 0.08f), P(-0.3f, Y + 0.05f, g0 + 0.02f), P(-0.3f, Y + 0.12f, z0 + 0.06f), P(-0.25f, Y + 0.19f, hz));
        }

        // ================================================================================================
        // Kit
        // ================================================================================================

        /// <summary>A joint flange round the casing at z (radius r to rf), bolts on its rear face.</summary>
        private static void Flange(Mesh m, float z, float r, float rf, int bolts)
        {
            int keep = m.Current;
            B.Tube(m, P(0, Y, z - 0.011f), P(0, Y, z + 0.011f), rf, 48);
            BoltCircle(m, P(0, Y, z + 0.011f), Vector3.UnitZ, (r + rf) * 0.5f, bolts, 0.005f);
            m.Current = keep;
        }

        /// <summary>Bolts on a circle round c, on a face with normal n (behind: the face looks back, -n).</summary>
        internal static void BoltCircle(Mesh m, Vector3 c, Vector3 n, float radius, int count, float r, bool behind = false)
        {
            var u = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var w = Vector3.Cross(n, u);
            for (int i = 0; i < count; i++)
            {
                float a = (i + 0.5f) * MathF.PI * 2f / count;
                Bolt(m, c + (u * MathF.Cos(a) + w * MathF.Sin(a)) * radius, behind ? -n : n, r);
            }
        }

        /// <summary>A hex bolt head on its washer, the bolt end cut flush in it.</summary>
        internal static void Bolt(Mesh m, Vector3 at, Vector3 n, float r)
        {
            int keep = m.Current;
            m.Current = Fastener;
            B.Tube(m, at, at + n * (r * 0.3f), r * 1.7f, 8);
            B.Tube(m, at + n * (r * 0.3f), at + n * (r * 1.05f), r, 6);
            m.Current = keep;
        }

        internal static void Hex(Mesh m, Vector3 at, Vector3 n, float r, float h)
        {
            int keep = m.Current;
            m.Current = Fastener;
            B.Tube(m, at, at + n * h, r, 6);
            m.Current = keep;
        }

        /// <summary>A mounting pad for a drive or a port: a disc on the face, bolts round.</summary>
        internal static void Pad(Mesh m, Vector3 at, Vector3 n, float r, int bolts)
        {
            int keep = m.Current;
            m.Current = Alu;
            B.Tube(m, at - n * 0.002f, at + n * 0.008f, r, 32);
            BoltCircle(m, at + n * 0.008f, n, r * 0.78f, bolts, Math.Min(0.005f, r * 0.12f));
            m.Current = keep;
        }

        /// <summary>A port boss on a surface for a line's end fitting.</summary>
        internal static void Boss(Mesh m, Vector3 at, Vector3 n, float r)
        {
            int keep = m.Current;
            m.Current = Alu;
            B.Tube(m, at - n * 0.004f, at + n * 0.004f, r * 2.6f, 24);
            m.Current = keep;
        }

        /// <summary>A rigid line through the points: an elbow sleeve at each bend, a B-nut and sleeve at each end.</summary>
        internal static void Line(Mesh m, float r, params Vector3[] p)
        {
            int keep = m.Current;
            m.Current = Pipe;
            for (int i = 0; i + 1 < p.Length; i++) B.Tube(m, p[i], p[i + 1], r, 12);
            for (int i = 1; i + 1 < p.Length; i++)
            {
                var d = Vector3.Normalize(p[i + 1] - p[i - 1]);
                B.Tube(m, p[i] - d * r * 1.2f, p[i] + d * r * 1.2f, r * 1.12f, 12);
            }
            foreach (var (end, next) in new[] { (p[0], p[1]), (p[^1], p[^2]) })
            {
                var d = Vector3.Normalize(next - end);
                m.Current = Fastener;
                B.Tube(m, end, end + d * r * 2.4f, r * 1.9f, 6);
                m.Current = Pipe;
                B.Tube(m, end + d * r * 2.4f, end + d * r * 3.6f, r * 1.3f, 16);
            }
            m.Current = keep;
        }

        /// <summary>A P-clip round a line at `at`, the line running along d.</summary>
        internal static void Clamp(Mesh m, Vector3 at, Vector3 d, float r)
        {
            int keep = m.Current;
            m.Current = Fastener;
            B.Tube(m, at - d * 0.006f, at + d * 0.006f, r * 1.35f, 16);
            m.Current = keep;
        }

        /// <summary>A cable (rubber sheathed) through the points; each end sits in a receptacle's coupling.</summary>
        internal static void Cable(Mesh m, float r, params Vector3[] p)
        {
            int keep = m.Current;
            m.Current = Rubber;
            for (int i = 0; i + 1 < p.Length; i++) B.Tube(m, p[i], p[i + 1], r, 12);
            for (int i = 1; i + 1 < p.Length; i++)
            {
                var d = Vector3.Normalize(p[i + 1] - p[i - 1]);
                B.Tube(m, p[i] - d * r, p[i] + d * r, r * 1.05f, 12);
            }
            m.Current = keep;
        }

        /// <summary>A connector receptacle on a face (normal n): square flange with screws, shell, coupling nut and boot;
        /// capped: a dust cap instead of a plug.</summary>
        internal static void Receptacle(Mesh m, Vector3 at, Vector3 n, bool capped = false)
        {
            int keep = m.Current;
            var u = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var w = Vector3.Cross(n, u);
            m.Current = Black;
            R.OBox(m, at + n * 0.0015f, u, n, w, 0.018f, 0.0015f, 0.018f);
            foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    m.Current = Fastener;
                    B.Tube(m, at + n * 0.003f + u * a * 0.013f + w * b * 0.013f, at + n * 0.0045f + u * a * 0.013f + w * b * 0.013f, 0.0025f, 8);
                }
            m.Current = Polished;
            B.Tube(m, at + n * 0.003f, at + n * 0.014f, 0.011f, 24);
            m.Current = Black;
            if (capped)
            {
                B.Tube(m, at + n * 0.012f, at + n * 0.026f, 0.0145f, 24);
            }
            else
            {
                B.Tube(m, at + n * 0.012f, at + n * 0.03f, 0.0145f, 24);
                m.Current = Rubber;
                B.Tube(m, at + n * 0.03f, at + n * 0.048f, 0.011f, 24, 0.0075f);
            }
            m.Current = keep;
        }

        /// <summary>A brass data plate on a face (normal n, `right` along its width), a screw in each corner.</summary>
        internal static void DataPlate(Mesh m, Vector3 c, Vector3 n, Vector3 right, float w, float h)
        {
            int keep = m.Current;
            var up = Vector3.Cross(n, right);
            m.Current = Brass;
            R.OBox(m, c + n * 0.0008f, right, n, up, w * 0.5f, 0.0008f, h * 0.5f);
            foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    m.Current = Fastener;
                    var at = c + n * 0.0016f + right * a * (w * 0.5f - 0.007f) + up * b * (h * 0.5f - 0.007f);
                    B.Tube(m, at, at + n * 0.0015f, 0.003f, 16, 0.0022f);
                }
            m.Current = keep;
        }

        /// <summary>A lifting eye standing on a face below `at` (its plate across `across`), the hole through it.</summary>
        internal static void Eye(Mesh m, Vector3 at, Vector3 across)
        {
            int keep = m.Current;
            var thru = Vector3.Cross(Vector3.UnitY, across);
            m.Current = Paint;
            R.OBox(m, at, across, Vector3.UnitY, thru, 0.035f, 0.03f, 0.008f);
            m.Current = Dark;
            B.Tube(m, at + Vector3.UnitY * 0.008f - thru * 0.0085f, at + Vector3.UnitY * 0.008f + thru * 0.0085f, 0.012f, 24);
            m.Current = keep;
        }

        /// <summary>A rib along the casing at angle a (degrees), standing h proud of radius r, from z0 to z1.</summary>
        private static void Rib(Mesh m, float a, float r, float z0, float z1, float h)
        {
            float t = a * MathF.PI / 180f;
            var d = new Vector3(MathF.Cos(t), MathF.Sin(t), 0f);
            R.OBox(m, P(0, Y, (z0 + z1) * 0.5f) + d * (r + h * 0.5f - 0.005f), d, Vector3.Cross(Vector3.UnitZ, d), Vector3.UnitZ, h * 0.5f + 0.005f, 0.006f, (z1 - z0) * 0.5f);
        }

        /// <summary>
        /// A walled duct opening up: solid from yBase to yFloor (its top dark: the way in), walls `wall` thick from yFloor to
        /// yTop, and `bars` guard bars across the mouth along x.
        /// </summary>
        private static void Duct(Mesh m, float x0, float x1, float z0, float z1, float yBase, float yFloor, float yTop, float wall, int sub, int bars)
        {
            m.Current = sub;
            Box(m, P(x0, yBase, z0), P(x1, yFloor, z1));
            Box(m, P(x0, yFloor, z0), P(x0 + wall, yTop, z1));
            Box(m, P(x1 - wall, yFloor, z0), P(x1, yTop, z1));
            Box(m, P(x0 + wall, yFloor, z0), P(x1 - wall, yTop, z0 + wall));
            Box(m, P(x0 + wall, yFloor, z1 - wall), P(x1 - wall, yTop, z1));
            m.Current = Dark;
            Box(m, P(x0 + wall, yFloor, z0 + wall), P(x1 - wall, yFloor + 0.001f, z1 - wall));
            m.Current = Pipe;
            for (int i = 0; i < bars; i++)
            {
                float z = z0 + wall + (z1 - z0 - 2f * wall) * (i + 1f) / (bars + 1f);
                Box(m, P(x0 + wall, yTop - 0.03f, z - 0.004f), P(x1 - wall, yTop - 0.01f, z + 0.004f));
            }
        }

        /// <summary>The bolted flange round a duct's mouth (it stands `lip` out from the walls), nx bolts along x, nz along z.</summary>
        private static void DuctFlange(Mesh m, float x0, float x1, float z0, float z1, float y, float lip, int nx, int nz)
        {
            m.Current = Paint;
            const float t = 0.018f;
            Box(m, P(x0 - lip, y, z0 - lip), P(x1 + lip, y + t, z0 + 0.02f));
            Box(m, P(x0 - lip, y, z1 - 0.02f), P(x1 + lip, y + t, z1 + lip));
            Box(m, P(x0 - lip, y, z0 + 0.02f), P(x0 + 0.02f, y + t, z1 - 0.02f));
            Box(m, P(x1 - 0.02f, y, z0 + 0.02f), P(x1 + lip, y + t, z1 - 0.02f));
            for (int i = 0; i < nx; i++)
            {
                float x = x0 + (x1 - x0) * (i + 0.5f) / nx;
                Bolt(m, P(x, y + t, z0 - lip * 0.4f), Vector3.UnitY, 0.005f);
                Bolt(m, P(x, y + t, z1 + lip * 0.4f), Vector3.UnitY, 0.005f);
            }
            for (int i = 0; i < nz; i++)
            {
                float z = z0 + (z1 - z0) * (i + 0.5f) / nz;
                Bolt(m, P(x0 - lip * 0.4f, y + t, z), Vector3.UnitY, 0.005f);
                Bolt(m, P(x1 + lip * 0.4f, y + t, z), Vector3.UnitY, 0.005f);
            }
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static void Box(Mesh m, Vector3 lo, Vector3 hi) => B.Box(m, lo, hi);
    }
}
