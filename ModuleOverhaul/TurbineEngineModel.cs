using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The gas turbine engine model: one fixed model after the Honeywell AGT1500 with its recuperator built in, scaled as
    /// a whole to the turbine's size. Built along +z (shaft axis) from the intake to the output, y up.
    /// Front to rear: the round intake bellmouth with its bullet nose; the compressor casing over the accessory gearbox
    /// (a canister each side); the combustor housing swelling out to the big bolted flange; the recuperator, a drum with
    /// flat sides run up into an open-topped box where the two ribbed cores lie under their brace rods, lifting lugs at
    /// the rear corners; the output flange on the axis at the rear. A control box on +x, a bottle on top, polished lines
    /// from the gearbox and compressor to the flange, yellow hoses from the control box round to the flange.
    /// Every line and hose ends at a fitting on a boss. Sub 0 cast steel, 1 steel (sheet, rods), 2 dark (openings),
    /// 3 fasteners, 4 heat-tinted metal (cores), 5 brass, 6 rubber, 7 cast aluminium, 8 polished, 9 black, 10 yellow hose.
    /// </summary>
    internal static class TurbineEngineModel
    {
        internal enum Style { Agt1500 }

        internal const int Paint = 0, Pipe = 1, Dark = 2, Fastener = 3, Hot = 4, Brass = 5, Rubber = 6, Alu = 7, Polished = 8, Black = 9, Hose = 10, Sheet = 11, Screen = 12;

        private const float Y = 0.45f;   // shaft axis height
        private const float SX = 0.49f;  // recuperator shell half width
        private const float SB = 0.05f;  // its underside
        private const float RF = 0.38f;  // the big flange's radius
        private const float ZF = 0.80f;  // the flange's rear face: where the recuperator starts
        private const float ZE = 1.545f;  // the recuperator's rear face

        internal static Mesh Build(Style s) => FcsModel.Centred(Raw());
        internal static Mesh Build() => Build(Style.Agt1500);

        private static Mesh Raw()
        {
            var m = new Mesh();
            Intake(m);
            Compressor(m);
            Gearbox(m);
            Combustor(m);
            Recuperator(m);
            OutputEnd(m);
            ControlBox(m);
            Bottle(m);
            Lines(m);
            Hoses(m);
            Accessories(m);
            Plumbing(m);
            return m;
        }

        /// <summary>The output flange's face centre in the built (centred) model, and the way it faces: where the
        /// driveshaft attaches, on the shaft axis at the rear (+z).</summary>
        internal static (Vector3 Point, Vector3 Facing) Output(Style s = Style.Agt1500)
        {
            var m = Raw();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var shift = new Vector3(-(lo.X + hi.X) * 0.5f, -lo.Y, -(lo.Z + hi.Z) * 0.5f);
            return (Port + shift, Vector3.UnitZ);
        }

        private static readonly Vector3 Port = new(0f, Y, ZE + 0.075f);
        private static Vector2 V2(float x, float y) => new(x, y);
        private static Vector3 Ax(float z) => new(0f, Y, z);
        /// <summary>A point at radius r, angle a (degrees, 0 = +x, 90 = up) round the shaft at z.</summary>
        private static Vector3 Pol(float r, float a, float z) { float t = a * MathF.PI / 180f; return new Vector3(r * MathF.Cos(t), Y + r * MathF.Sin(t), z); }

        /// <summary>The intake: a wire screen, a drum with a domed front, on a stainless collar with its band clamps.</summary>
        private static void Intake(Mesh m)
        {
            m.Current = Screen;
            E.Lathe(m, Ax(0f), Vector3.UnitZ, new[] { V2(0f, 0f), V2(0.003f, 0.05f), V2(0.01f, 0.1f), V2(0.024f, 0.145f), V2(0.045f, 0.178f), V2(0.065f, 0.192f), V2(0.085f, 0.196f), V2(0.132f, 0.196f) }, 72);
            m.Current = Sheet;
            E.Lathe(m, Ax(0f), Vector3.UnitZ, new[] { V2(0.128f, 0.19f), V2(0.13f, 0.203f), V2(0.136f, 0.206f), V2(0.142f, 0.203f), V2(0.158f, 0.203f), V2(0.164f, 0.206f), V2(0.17f, 0.203f),
                                                       V2(0.172f, 0.17f) }, 72);
            // Hoop wires round the screen, and the clamp screw on the collar.
            m.Current = Pipe;
            foreach (float z in new[] { 0.068f, 0.1f })
                E.Lathe(m, Ax(z), Vector3.UnitZ, new[] { V2(-0.003f, 0.194f), V2(-0.002f, 0.1985f), V2(0.002f, 0.1985f), V2(0.003f, 0.194f) }, 72);
            E.CastOBox(m, Pol(0.212f, 60f, 0.15f), Vector3.Normalize(Pol(1f, 150f, 0f) - Ax(0f)), Vector3.Normalize(Pol(1f, 60f, 0f) - Ax(0f)), Vector3.UnitZ, 0.016f, 0.008f, 0.008f);
            Hex(m, Pol(0.212f, 60f, 0.15f) + Vector3.Normalize(Pol(1f, 150f, 0f) - Ax(0f)) * 0.016f, Vector3.Normalize(Pol(1f, 150f, 0f) - Ax(0f)), 0.006f, 0.008f);
        }

        /// <summary>The compressor casing: cast aluminium, a bolted flange at each end, stator bands between.</summary>
        private static void Compressor(Mesh m)
        {
            m.Current = Alu;
            E.Lathe(m, Ax(0f), Vector3.UnitZ, new[] { V2(0.16f, 0.15f), V2(0.165f, 0.195f), V2(0.185f, 0.195f), V2(0.19f, 0.172f), V2(0.2f, 0.165f), V2(0.235f, 0.165f), V2(0.24f, 0.172f),
                                                       V2(0.25f, 0.172f), V2(0.255f, 0.165f), V2(0.3f, 0.165f), V2(0.305f, 0.172f), V2(0.315f, 0.172f), V2(0.32f, 0.165f), V2(0.345f, 0.165f),
                                                       V2(0.355f, 0.172f), V2(0.36f, 0.195f), V2(0.38f, 0.195f) }, 64);
            BoltCircle(m, Ax(0.185f), Vector3.UnitZ, 0.183f, 20, 0.0045f);
            BoltCircle(m, Ax(0.36f), -Vector3.UnitZ, 0.183f, 20, 0.0045f);
            DataPlate(m, Pol(0.1655f, 135f, 0.275f), Vector3.Normalize(Pol(1f, 135f, 0f) - Ax(0f)), Vector3.UnitZ, 0.06f, 0.03f);
        }

        /// <summary>The accessory gearbox under the compressor: one casting with its neck, cover pads on the front, a
        /// canister standing on a pad each side.</summary>
        private static void Gearbox(Mesh m)
        {
            m.Current = Alu;
            E.CastBox(m, new Vector3(-0.22f, 0.05f, 0.14f), new Vector3(0.22f, 0.3f, 0.4f));
            E.CastBox(m, new Vector3(-0.09f, 0.28f, 0.2f), new Vector3(0.09f, 0.32f, 0.36f));          // neck up into the casing
            E.CastBox(m, new Vector3(-0.23f, 0.03f, 0.13f), new Vector3(0.23f, 0.052f, 0.41f));         // sump pan
            for (int i = 0; i < 7; i++)
            {
                float x = -0.2f + i * (0.4f / 6f);
                Bolt(m, new Vector3(x, 0.041f, 0.13f), -Vector3.UnitZ, 0.004f);
                Bolt(m, new Vector3(x, 0.041f, 0.41f), Vector3.UnitZ, 0.004f);
            }
            // Drive pads on the front face.
            Pad(m, new Vector3(-0.13f, 0.19f, 0.14f), -Vector3.UnitZ, 0.055f, 6);
            Pad(m, new Vector3(0.0f, 0.14f, 0.14f), -Vector3.UnitZ, 0.04f, 6);
            Pad(m, new Vector3(0.13f, 0.19f, 0.14f), -Vector3.UnitZ, 0.055f, 6);
            DataPlate(m, new Vector3(0f, 0.245f, 0.14f), -Vector3.UnitZ, Vector3.UnitX, 0.07f, 0.03f);
            // A canister each side: the starter (-x), the oil filter (+x).
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Alu;
                E.Tube(m, new Vector3(s * 0.21f, 0.17f, 0.33f), new Vector3(s * 0.25f, 0.17f, 0.33f), 0.045f, 32);
                m.Current = s < 0 ? Alu : Black;
                E.Lathe(m, new Vector3(s * 0.285f, 0.09f, 0.33f), Vector3.UnitY, new[] { V2(0f, 0.03f), V2(0.004f, 0.046f), V2(0.012f, 0.052f), V2(0.27f, 0.052f), V2(0.295f, 0.046f),
                                                                                          V2(0.312f, 0.032f), V2(0.32f, 0.012f) }, 40);
                m.Current = Fastener;
                E.Tube(m, new Vector3(s * 0.285f, 0.2f, 0.33f), new Vector3(s * 0.285f, 0.214f, 0.33f), 0.0545f, 40);   // band clamp
                Hex(m, new Vector3(s * 0.285f, 0.41f, 0.33f), Vector3.UnitY, 0.012f, 0.012f);
            }
        }

        /// <summary>The combustor housing: one casting from the compressor's rear flange, swelling out to the big flange
        /// that carries the recuperator; bolts all round.</summary>
        private static void Combustor(Mesh m)
        {
            m.Current = Paint;
            E.Lathe(m, Ax(0f), Vector3.UnitZ, new[] { V2(0.38f, 0.16f), V2(0.382f, 0.195f), V2(0.4f, 0.195f), V2(0.405f, 0.18f), V2(0.42f, 0.178f), V2(0.45f, 0.195f), V2(0.49f, 0.235f),
                                                       V2(0.53f, 0.275f), V2(0.57f, 0.305f), V2(0.62f, 0.328f), V2(0.67f, 0.34f), V2(0.72f, 0.345f), V2(0.752f, 0.346f), V2(0.762f, 0.352f),
                                                       V2(0.768f, RF), V2(ZF, RF) }, 96);
            BoltCircle(m, Ax(0.4f), Vector3.UnitZ, 0.183f, 20, 0.0045f);
            BoltCircle(m, Ax(0.768f), -Vector3.UnitZ, 0.364f, 40, 0.0055f);
            // Igniter plugs, low each side.
            foreach (float a in new[] { 200f, 340f })
            {
                var n = Vector3.Normalize(Pol(1f, a, 0f) - Ax(0f));
                Boss(m, Pol(0.31f, a, 0.58f), n, 0.012f);
                Hex(m, Pol(0.314f, a, 0.58f), n, 0.014f, 0.022f);
            }
        }

        /// <summary>The shell's outline, grown by `g`: flat sides and deck line, the bottom corners rounded right under.</summary>
        private static Vector2[] Shell(float g, float top) =>
            E.Rounded(new[] { V2(-SX - g, SB - g), V2(SX + g, SB - g), V2(SX + g, top), V2(-SX - g, top) }, new[] { 0.36f + g, 0.36f + g, 0f, 0f }, 20);

        /// <summary>The recuperator: a box as wide as the engine, rounded under, its top open. In the opening the two
        /// ribbed cores lie side by side under their brace rods; a frame round the top carries the lifting lugs.</summary>
        private static void Recuperator(Mesh m)
        {
            const float floor = 0.63f, rim = 0.77f, wall = 0.03f, fr = 0.004f;
            m.Current = Black;
            E.Prism(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Shell(0f, floor), ZF, ZE);
            m.Current = Black;
            // The top frame: the walls round the opening, standing a little proud of the shell.
            Vector2[] outer = E.RoundRect(-SX - fr, ZF - fr, SX + fr, ZE + fr, 0.012f, 5), inner = E.RoundRect(-SX + wall, ZF + wall, SX - wall, ZE - wall, 0.012f, 5);
            E.PrismRing(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, outer, inner, floor - 0.012f, rim);
            m.Current = Dark;
            E.Prism(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, inner, floor, floor + 0.001f);
            // Gussets on the front face, out from the flange each side.
            m.Current = Black;
            foreach (float mid in new[] { 0f, 180f })
                for (int i = -4; i <= 4; i++)
                {
                    float t = (mid + i * 10f) * MathF.PI / 180f;
                    var d = new Vector3(MathF.Cos(t), MathF.Sin(t), 0f);
                    E.Prism(m, Ax(0f), Vector3.UnitZ, d, Vector3.Cross(Vector3.UnitZ, d), new[] { V2(ZF + 0.001f, RF + 0.004f), V2(ZF + 0.001f, 0.47f), V2(ZF - 0.03f, RF + 0.004f) }, -0.004f, 0.004f);
                }
            // The two cores: ribbed plate stacks lying along the shaft.
            float z0 = ZF + wall, z1 = ZE - wall;
            foreach (float s in new[] { -1f, 1f })
            {
                var prof = new System.Collections.Generic.List<Vector2> { V2(0f, 0.084f) };
                const float pitch = 0.0125f;
                int ribs = (int)((z1 - z0 - 0.03f) / pitch);
                for (int i = 0; i < ribs; i++)
                {
                    float x = 0.004f + i * pitch;
                    prof.Add(V2(x, 0.084f)); prof.Add(V2(x + 0.002f, 0.095f)); prof.Add(V2(x + 0.006f, 0.095f)); prof.Add(V2(x + 0.008f, 0.084f));
                }
                prof.Add(V2(0.004f + ribs * pitch, 0.084f));
                m.Current = Black;
                E.Lathe(m, new Vector3(s * 0.235f, floor + 0.024f, z0 + 0.012f), Vector3.UnitZ, prof.ToArray(), 28);
                // Brace rods from the walls to a clamp over the core.
                var c = new Vector3(s * 0.235f, rim - 0.012f, (z0 + z1) * 0.5f);
                m.Current = Black;
                foreach (float ex in new[] { s * 0.012f, s * (SX - wall) })
                    foreach (float ez in new[] { z0, z1 })
                    {
                        var e = new Vector3(ex, rim - 0.012f, ez);
                        E.Tube(m, c, e, 0.005f, 12);
                        E.CastOBox(m, e, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.014f, 0.01f, 0.006f);
                    }
                m.Current = Fastener;
                E.Tube(m, c - Vector3.UnitY * 0.008f, c + Vector3.UnitY * 0.008f, 0.02f, 24);
            }
            // The divider between the cores, that the inner rods stand on.
            m.Current = Black;
            E.Box(m, new Vector3(-0.012f, floor, z0 - 0.002f), new Vector3(0.012f, rim - 0.004f, z1 + 0.002f));
            // Frame bolts.
            for (int i = 0; i < 9; i++)
            {
                float x = -0.44f + i * 0.11f;
                Bolt(m, new Vector3(x, rim, ZF + wall * 0.5f), Vector3.UnitY, 0.0045f);
                Bolt(m, new Vector3(x, rim, ZE - wall * 0.5f), Vector3.UnitY, 0.0045f);
            }
            for (int i = 0; i < 6; i++)
            {
                float z = ZF + 0.11f + i * 0.105f;
                foreach (float s in new[] { -1f, 1f }) Bolt(m, new Vector3(s * (SX - wall * 0.5f), rim, z), Vector3.UnitY, 0.0045f);
            }
            // Lifting lugs on the frame's rear corners, round-topped, holed.
            foreach (float s in new[] { -1f, 1f })
            {
                var o = new Vector3(s * 0.4f, 0f, ZE - wall * 0.5f);
                m.Current = Black;
                E.Prism(m, o, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, E.Rounded(new[] { V2(-0.04f, rim - 0.002f), V2(0.04f, rim - 0.002f), V2(0.04f, rim + 0.05f), V2(-0.04f, rim + 0.05f) },
                                                                                   new[] { 0f, 0f, 0.035f, 0.035f }, 8), -0.009f, 0.009f, 0.002f, 0.002f);
                m.Current = Dark;
                E.Tube(m, o + new Vector3(0f, rim + 0.024f, -0.0095f), o + new Vector3(0f, rim + 0.024f, 0.0095f), 0.012f, 24);
            }
            DataPlate(m, new Vector3(-SX, 0.5f, 1.22f), -Vector3.UnitX, Vector3.UnitZ, 0.1f, 0.05f);
        }

        /// <summary>The rear: the reduction gear cover on the recuperator's back face and the output flange on the axis.</summary>
        private static void OutputEnd(Mesh m)
        {
            m.Current = Alu;
            E.Lathe(m, Ax(ZE), Vector3.UnitZ, new[] { V2(0f, 0.2f), V2(0.012f, 0.2f), V2(0.018f, 0.185f), V2(0.03f, 0.15f), V2(0.045f, 0.125f), V2(0.055f, 0.12f) }, 64);
            BoltCircle(m, Ax(ZE + 0.012f), Vector3.UnitZ, 0.192f, 16, 0.0045f);
            m.Current = Polished;
            E.Lathe(m, Ax(ZE), Vector3.UnitZ, new[] { V2(0.05f, 0.06f), V2(0.06f, 0.06f), V2(0.063f, 0.095f), V2(0.075f, 0.095f) }, 48);
            m.Current = Dark;
            E.Tube(m, Ax(ZE + 0.0745f), Ax(ZE + 0.0755f), 0.035f, 32);
            BoltCircle(m, Ax(ZE + 0.075f), Vector3.UnitZ, 0.077f, 8, 0.005f);
        }

        /// <summary>The engine control box on +x, bracketed off the housing, a smaller unit on its top.</summary>
        private static void ControlBox(Mesh m)
        {
            m.Current = Pipe;
            foreach (float z in new[] { 0.5f, 0.68f })
                E.Box(m, new Vector3(0.2f, 0.42f, z - 0.005f), new Vector3(0.335f, 0.48f, z + 0.005f));
            m.Current = Black;
            E.CastBox(m, new Vector3(0.33f, 0.32f, 0.46f), new Vector3(0.45f, 0.62f, 0.72f));
            foreach (float y in new[] { 0.34f, 0.6f })
                foreach (float z in new[] { 0.48f, 0.7f })
                    Bolt(m, new Vector3(0.45f, y, z), Vector3.UnitX, 0.004f);
            DataPlate(m, new Vector3(0.45f, 0.47f, 0.59f), Vector3.UnitX, -Vector3.UnitZ, 0.08f, 0.04f);
            m.Current = Alu;
            E.CastBox(m, new Vector3(0.345f, 0.62f, 0.5f), new Vector3(0.435f, 0.675f, 0.62f));
        }

        /// <summary>The bottle standing on the housing's top, ahead of the flange.</summary>
        private static void Bottle(Mesh m)
        {
            m.Current = Alu;
            E.Tube(m, new Vector3(-0.2f, 0.69f, 0.66f), new Vector3(-0.2f, 0.72f, 0.66f), 0.028f, 32);
            m.Current = Black;
            E.Lathe(m, new Vector3(-0.2f, 0.715f, 0.66f), Vector3.UnitY, new[] { V2(0f, 0.028f), V2(0.005f, 0.04f), V2(0.014f, 0.045f), V2(0.078f, 0.045f), V2(0.096f, 0.039f), V2(0.108f, 0.026f),
                                                                                  V2(0.114f, 0.01f) }, 40);
        }

        /// <summary>The crowd round the compressor: fuel control on +x with its solenoid, a pump on -x, a canister on
        /// top, the wiring harness from the control box, and their lines.</summary>
        private static void Accessories(Mesh m)
        {
            // Fuel control.
            m.Current = Alu;
            E.CastBox(m, new Vector3(0.19f, 0.4f, 0.2f), new Vector3(0.275f, 0.56f, 0.3f));
            foreach (float y in new[] { 0.42f, 0.54f })
                foreach (float z in new[] { 0.215f, 0.285f })
                    Bolt(m, new Vector3(0.275f, y, z), Vector3.UnitX, 0.004f);
            m.Current = Black;
            E.Tube(m, new Vector3(0.235f, 0.56f, 0.225f), new Vector3(0.235f, 0.615f, 0.225f), 0.022f, 28);
            // Pump on -x, on its pad.
            m.Current = Alu;
            E.Tube(m, new Vector3(-0.16f, 0.45f, 0.27f), new Vector3(-0.205f, 0.45f, 0.27f), 0.035f, 28);
            m.Current = Black;
            E.Lathe(m, new Vector3(-0.24f, 0.45f, 0.2f), Vector3.UnitZ, new[] { V2(0f, 0.02f), V2(0.006f, 0.036f), V2(0.014f, 0.04f), V2(0.126f, 0.04f), V2(0.134f, 0.036f), V2(0.14f, 0.02f) }, 36);
            // Canister on top.
            m.Current = Alu;
            E.Tube(m, new Vector3(-0.07f, 0.585f, 0.3f), new Vector3(-0.07f, 0.632f, 0.3f), 0.03f, 28);
            m.Current = Hose;
            E.Lathe(m, new Vector3(-0.07f, 0.63f, 0.3f), Vector3.UnitY, new[] { V2(0f, 0.028f), V2(0.004f, 0.035f), V2(0.1f, 0.035f), V2(0.112f, 0.03f), V2(0.12f, 0.018f) }, 36);
            m.Current = Alu;
            E.Tube(m, new Vector3(-0.07f, 0.748f, 0.3f), new Vector3(-0.07f, 0.762f, 0.3f), 0.016f, 6);
            // Harness: from the control box's front to the fuel control and the gearbox.
            Receptacle(m, new Vector3(0.39f, 0.55f, 0.46f), -Vector3.UnitZ);
            Receptacle(m, new Vector3(0.39f, 0.42f, 0.46f), -Vector3.UnitZ);
            Receptacle(m, new Vector3(0.24f, 0.56f, 0.272f), Vector3.UnitY);
            Receptacle(m, new Vector3(0.15f, 0.2f, 0.4f), Vector3.UnitZ);
            m.Current = Rubber;
            E.Sweep(m, E.Bend(0.03f, 6, new Vector3(0.39f, 0.55f, 0.414f), new Vector3(0.39f, 0.6f, 0.36f), new Vector3(0.24f, 0.67f, 0.272f), new Vector3(0.24f, 0.606f, 0.272f)), 0.0065f, 12);
            E.Sweep(m, E.Bend(0.03f, 6, new Vector3(0.39f, 0.42f, 0.414f), new Vector3(0.39f, 0.3f, 0.43f), new Vector3(0.15f, 0.2f, 0.48f), new Vector3(0.15f, 0.2f, 0.446f)), 0.0065f, 12);
            // Their lines.
            Tubing(m, 0.006f, new Vector3(0.24f, 0.48f, 0.2f), new Vector3(0.24f, 0.48f, 0.162f), new Vector3(0.05f, 0.7f, 0.162f), new Vector3(0.05f, 0.7f, 0.3f), new Vector3(-0.035f, 0.7f, 0.3f));
            Tubing(m, 0.006f, new Vector3(-0.24f, 0.45f, 0.34f), new Vector3(-0.24f, 0.45f, 0.405f), new Vector3(-0.24f, 0.3f, 0.445f), new Vector3(-0.15f, 0.2f, 0.445f), new Vector3(-0.15f, 0.2f, 0.4f));
        }

        /// <summary>The denser plumbing of the photo: the fuel manifold ring round the housing with its nozzle lines
        /// and feeds, long lines back to the recuperator, the exciter box and its lead, more harness.</summary>
        private static void Plumbing(Mesh m)
        {
            const float zr = 0.56f, rr = 0.315f;
            // Fuel manifold: a ring round the housing, a short line down to a nozzle every 30 degrees.
            var ring = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i <= 72; i++) ring.Add(Pol(rr, i * 5f, zr));
            m.Current = Polished;
            E.Sweep(m, ring, 0.007f, 14);
            for (int i = 0; i < 12; i++)
            {
                float a = 15f + i * 30f;
                if (MathF.Abs(a - 195f) < 10f || MathF.Abs(a - 345f) < 10f) continue;   // the igniters sit there
                var n = Vector3.Normalize(Pol(1f, a, 0f) - Ax(0f));
                m.Current = Fastener;
                E.Tube(m, Pol(rr, a, zr) - Vector3.UnitZ * 0.011f, Pol(rr, a, zr) + Vector3.UnitZ * 0.011f, 0.0115f, 6);   // tee on the ring
                m.Current = Polished;
                E.Tube(m, Pol(rr, a, zr), Pol(0.285f, a, 0.528f), 0.0045f, 10);
                Boss(m, Pol(0.277f, a, 0.528f), n, 0.008f);
                Hex(m, Pol(0.279f, a, 0.528f), n, 0.009f, 0.012f);
            }
            // Feeds to the ring from the fuel control and the pump.
            Tubing(m, 0.005f, new Vector3(0.23f, 0.5f, 0.3f), new Vector3(0.23f, 0.5f, 0.345f), new Vector3(0.2f, 0.66f, 0.46f), new Vector3(0.1575f, 0.74f, 0.52f), Pol(rr, 60f, zr));
            Tubing(m, 0.005f, new Vector3(-0.24f, 0.49f, 0.27f), new Vector3(-0.24f, 0.56f, 0.27f), new Vector3(-0.2f, 0.66f, 0.45f), Pol(rr, 125f, zr));
            // Long lines from the gearbox's rear to the recuperator, one each side.
            Tubing(m, 0.007f, new Vector3(-0.1f, 0.27f, 0.4f), new Vector3(-0.1f, 0.27f, 0.44f), new Vector3(-0.4f, 0.4f, 0.5f), new Vector3(-0.4f, 0.4f, 0.72f), new Vector3(-0.4f, 0.4f, ZF));
            Tubing(m, 0.007f, new Vector3(0.1f, 0.1f, 0.4f), new Vector3(0.1f, 0.1f, 0.44f), new Vector3(0.3f, 0.14f, 0.5f), new Vector3(0.3f, 0.14f, 0.72f), new Vector3(0.3f, 0.14f, ZF));
            Clamp(m, new Vector3(-0.4f, 0.4f, 0.62f), Vector3.UnitZ, 0.007f);
            Clamp(m, new Vector3(0.3f, 0.14f, 0.62f), Vector3.UnitZ, 0.007f);
            // Exciter box on -x, bracketed off the housing, its lead to the igniter below.
            m.Current = Pipe;
            E.Box(m, new Vector3(-0.335f, 0.5f, 0.515f), new Vector3(-0.24f, 0.54f, 0.525f));
            m.Current = Black;
            E.CastBox(m, new Vector3(-0.41f, 0.46f, 0.46f), new Vector3(-0.33f, 0.58f, 0.58f));
            foreach (float y in new[] { 0.475f, 0.565f })
                foreach (float z in new[] { 0.475f, 0.565f })
                    Bolt(m, new Vector3(-0.41f, y, z), -Vector3.UnitX, 0.0035f);
            Receptacle(m, new Vector3(-0.365f, 0.5f, 0.58f), Vector3.UnitZ);
            m.Current = Rubber;
            E.Sweep(m, E.Bend(0.025f, 6, new Vector3(-0.365f, 0.5f, 0.626f), new Vector3(-0.365f, 0.42f, 0.655f), new Vector3(-0.35f, 0.33f, 0.62f), Pol(0.338f, 200f, 0.58f)), 0.006f, 12);
            // More harness: control unit to the compressor, pump to the gearbox.
            Receptacle(m, new Vector3(0.39f, 0.648f, 0.5f), -Vector3.UnitZ);
            Receptacle(m, new Vector3(0.03f, 0.612f, 0.335f), Vector3.UnitY);
            Receptacle(m, new Vector3(-0.24f, 0.41f, 0.23f), -Vector3.UnitY);
            Receptacle(m, new Vector3(-0.19f, 0.3f, 0.2f), Vector3.UnitY);
            m.Current = Rubber;
            E.Sweep(m, E.Bend(0.03f, 6, new Vector3(0.39f, 0.648f, 0.454f), new Vector3(0.39f, 0.71f, 0.4f), new Vector3(0.03f, 0.74f, 0.335f), new Vector3(0.03f, 0.658f, 0.335f)), 0.0055f, 12);
            E.Sweep(m, E.Bend(0.015f, 6, new Vector3(-0.24f, 0.364f, 0.23f), new Vector3(-0.24f, 0.345f, 0.22f), new Vector3(-0.19f, 0.385f, 0.2f), new Vector3(-0.19f, 0.346f, 0.2f)), 0.0055f, 12);   // short, tucked between the pump and the gearbox top
        }

        /// <summary>A polished rigid line through the points, smooth through its bends; each end a nut on a boss.</summary>
        private static void Tubing(Mesh m, float r, params Vector3[] p) => Run(m, Polished, r, 0.045f, p);

        private static void Run(Mesh m, int sub, float r, float bend, Vector3[] p)
        {
            int keep = m.Current;
            m.Current = sub;
            E.Sweep(m, E.Bend(bend, 7, p), r, 16);
            foreach (var (end, next) in new[] { (p[0], p[1]), (p[^1], p[^2]) })
            {
                var d = Vector3.Normalize(next - end);
                Boss(m, end, d, r * 1.1f);
                m.Current = Fastener;
                E.Tube(m, end + d * 0.004f, end + d * (0.004f + r * 2.2f), r * 1.9f, 6);
                m.Current = sub;
            }
            m.Current = keep;
        }

        /// <summary>Oil, fuel and air lines: from the gearbox sides up and back to the flange, from the compressor to
        /// the flange and to the bottle, and low along -x.</summary>
        private static void Lines(Mesh m)
        {
            foreach (float s in new[] { -1f, 1f })
                Tubing(m, 0.01f, new Vector3(s * 0.22f, 0.24f, 0.19f), new Vector3(s * 0.3f, 0.24f, 0.19f), new Vector3(s * 0.3f, 0.735f, 0.29f), new Vector3(s * 0.3f, 0.735f, 0.7f),
                       new Vector3(s * 0.3f, 0.735f, ZF));
            Tubing(m, 0.009f, new Vector3(0.1f, 0.5812f, 0.275f), new Vector3(0.1f, 0.66f, 0.275f), new Vector3(0.1f, 0.806f, 0.45f), new Vector3(0.1f, 0.806f, 0.768f));
            Tubing(m, 0.008f, new Vector3(-0.12f, 0.5632f, 0.22f), new Vector3(-0.12f, 0.66f, 0.22f), new Vector3(-0.2f, 0.765f, 0.34f), new Vector3(-0.2f, 0.765f, 0.615f));
            Tubing(m, 0.009f, new Vector3(-0.22f, 0.1f, 0.2f), new Vector3(-0.37f, 0.1f, 0.2f), new Vector3(-0.37f, 0.2f, 0.7f), new Vector3(-0.37f, 0.2f, ZF));
            // Clips where the long runs pass the housing.
            foreach (float s in new[] { -1f, 1f }) Clamp(m, new Vector3(s * 0.3f, 0.735f, 0.5f), Vector3.UnitZ, 0.01f);
            Clamp(m, new Vector3(0.1f, 0.806f, 0.6f), Vector3.UnitZ, 0.009f);
        }

        /// <summary>Yellow hoses from the control box's rear face round the housing to fittings on the recuperator's front.</summary>
        private static void Hoses(Mesh m)
        {
            float[] target = { 20f, 40f, 140f, 160f, -30f, -50f };
            for (int i = 0; i < target.Length; i++)
            {
                var start = new Vector3(0.35f + (i % 3) * 0.04f, 0.5f + (i / 3) * 0.07f, 0.72f);
                float a0 = MathF.Atan2(start.Y - Y, start.X) * 180f / MathF.PI, a1 = target[i], zr = 0.735f + (i % 3) * 0.005f, rr = 0.356f + (i % 2) * 0.015f;
                var pts = new System.Collections.Generic.List<Vector3> { start, new Vector3(start.X, start.Y, 0.732f) };
                int steps = Math.Max(2, (int)MathF.Ceiling(MathF.Abs(a1 - a0) / 14f));
                for (int k = 1; k < steps; k++) pts.Add(Pol(rr, a0 + (a1 - a0) * k / steps, zr));
                pts.Add(Pol(0.415f, a1, 0.765f));
                pts.Add(Pol(0.415f, a1, ZF));
                Run(m, Hose, 0.009f, 0.025f, pts.ToArray());
            }
        }

        // ================================================================================================
        // Kit
        // ================================================================================================

        /// <summary>A joint flange round the casing at z (radius r to rf), bolts on its rear face.</summary>
        private static void Flange(Mesh m, float z, float r, float rf, int bolts)
        {
            int keep = m.Current;
            E.Tube(m, P(0, Y, z - 0.011f), P(0, Y, z + 0.011f), rf, 48);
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
            E.Bolt(m, at, n, r);
            m.Current = keep;
        }

        internal static void Hex(Mesh m, Vector3 at, Vector3 n, float r, float h)
        {
            int keep = m.Current;
            m.Current = Fastener;
            E.Hex(m, at, n, r, h);
            m.Current = keep;
        }

        /// <summary>A mounting pad for a drive or a port: a disc on the face, bolts round.</summary>
        internal static void Pad(Mesh m, Vector3 at, Vector3 n, float r, int bolts)
        {
            int keep = m.Current;
            m.Current = Alu;
            E.Tube(m, at - n * 0.002f, at + n * 0.008f, r, 32);
            BoltCircle(m, at + n * 0.008f, n, r * 0.78f, bolts, Math.Min(0.005f, r * 0.12f));
            m.Current = keep;
        }

        /// <summary>A port boss on a surface for a line's end fitting.</summary>
        internal static void Boss(Mesh m, Vector3 at, Vector3 n, float r)
        {
            int keep = m.Current;
            m.Current = Alu;
            E.Tube(m, at - n * 0.004f, at + n * 0.004f, r * 2.6f, 24);
            m.Current = keep;
        }

        /// <summary>A rigid line through the points: an elbow sleeve at each bend, a B-nut and sleeve at each end.</summary>
        internal static void Line(Mesh m, float r, params Vector3[] p)
        {
            int keep = m.Current;
            m.Current = Pipe;
            for (int i = 0; i + 1 < p.Length; i++) E.Tube(m, p[i], p[i + 1], r, 12);
            for (int i = 1; i + 1 < p.Length; i++)
            {
                var d = Vector3.Normalize(p[i + 1] - p[i - 1]);
                E.Tube(m, p[i] - d * r * 1.2f, p[i] + d * r * 1.2f, r * 1.12f, 12);
            }
            foreach (var (end, next) in new[] { (p[0], p[1]), (p[^1], p[^2]) })
            {
                var d = Vector3.Normalize(next - end);
                m.Current = Fastener;
                E.Tube(m, end, end + d * r * 2.4f, r * 1.9f, 6);
                m.Current = Pipe;
                E.Tube(m, end + d * r * 2.4f, end + d * r * 3.6f, r * 1.3f, 16);
            }
            m.Current = keep;
        }

        /// <summary>A P-clip round a line at `at`, the line running along d.</summary>
        internal static void Clamp(Mesh m, Vector3 at, Vector3 d, float r)
        {
            int keep = m.Current;
            m.Current = Fastener;
            E.Tube(m, at - d * 0.006f, at + d * 0.006f, r * 1.35f, 16);
            m.Current = keep;
        }

        /// <summary>A cable (rubber sheathed) through the points; each end sits in a receptacle's coupling.</summary>
        internal static void Cable(Mesh m, float r, params Vector3[] p)
        {
            int keep = m.Current;
            m.Current = Rubber;
            for (int i = 0; i + 1 < p.Length; i++) E.Tube(m, p[i], p[i + 1], r, 12);
            for (int i = 1; i + 1 < p.Length; i++)
            {
                var d = Vector3.Normalize(p[i + 1] - p[i - 1]);
                E.Tube(m, p[i] - d * r, p[i] + d * r, r * 1.05f, 12);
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
            E.CastOBox(m, at + n * 0.0015f, u, n, w, 0.018f, 0.0015f, 0.018f);
            foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    m.Current = Fastener;
                    E.Tube(m, at + n * 0.003f + u * a * 0.013f + w * b * 0.013f, at + n * 0.0045f + u * a * 0.013f + w * b * 0.013f, 0.0025f, 8);
                }
            m.Current = Polished;
            E.Tube(m, at + n * 0.003f, at + n * 0.014f, 0.011f, 24);
            m.Current = Black;
            if (capped)
            {
                E.Tube(m, at + n * 0.012f, at + n * 0.026f, 0.0145f, 24);
            }
            else
            {
                E.Tube(m, at + n * 0.012f, at + n * 0.03f, 0.0145f, 24);
                m.Current = Rubber;
                E.Tube(m, at + n * 0.03f, at + n * 0.048f, 0.011f, 24, 0.0075f);
            }
            m.Current = keep;
        }

        /// <summary>A brass data plate on a face (normal n, `right` along its width), a screw in each corner.</summary>
        internal static void DataPlate(Mesh m, Vector3 c, Vector3 n, Vector3 right, float w, float h)
        {
            int keep = m.Current;
            var up = Vector3.Cross(n, right);
            m.Current = Brass;
            E.CastOBox(m, c + n * 0.0008f, right, n, up, w * 0.5f, 0.0008f, h * 0.5f);
            foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    m.Current = Fastener;
                    var at = c + n * 0.0016f + right * a * (w * 0.5f - 0.007f) + up * b * (h * 0.5f - 0.007f);
                    E.Tube(m, at, at + n * 0.0015f, 0.003f, 16, 0.0022f);
                }
            m.Current = keep;
        }

        /// <summary>A lifting eye standing on a face below `at` (its plate across `across`), the hole through it.</summary>
        internal static void Eye(Mesh m, Vector3 at, Vector3 across)
        {
            int keep = m.Current;
            var thru = Vector3.Cross(Vector3.UnitY, across);
            m.Current = Paint;
            E.CastOBox(m, at, across, Vector3.UnitY, thru, 0.035f, 0.03f, 0.008f);
            m.Current = Dark;
            E.Tube(m, at + Vector3.UnitY * 0.008f - thru * 0.0085f, at + Vector3.UnitY * 0.008f + thru * 0.0085f, 0.012f, 24);
            m.Current = keep;
        }

        /// <summary>A rib along the casing at angle a (degrees), standing h proud of radius r, from z0 to z1.</summary>
        private static void Rib(Mesh m, float a, float r, float z0, float z1, float h)
        {
            float t = a * MathF.PI / 180f;
            var d = new Vector3(MathF.Cos(t), MathF.Sin(t), 0f);
            E.CastOBox(m, P(0, Y, (z0 + z1) * 0.5f) + d * (r + h * 0.5f - 0.005f), d, Vector3.Cross(Vector3.UnitZ, d), Vector3.UnitZ, h * 0.5f + 0.005f, 0.006f, (z1 - z0) * 0.5f);
        }

        /// <summary>
        /// A walled duct opening up: solid from yBase to yFloor (its top dark: the way in), walls `wall` thick from yFloor to
        /// yTop, and `bars` guard bars across the mouth along x.
        /// </summary>
        private static void Duct(Mesh m, float x0, float x1, float z0, float z1, float yBase, float yFloor, float yTop, float wall, int sub, int bars)
        {
            // One casting: a round-cornered body, its walls standing up round the mouth.
            const float rc = 0.05f;
            var o = P(0f, 0f, 0f);
            Vector2[] outer = E.RoundRect(x0, z0, x1, z1, rc, 6), inner = E.RoundRect(x0 + wall, z0 + wall, x1 - wall, z1 - wall, rc - wall, 6);
            m.Current = sub;
            E.Prism(m, o, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, outer, yBase, yFloor);
            E.PrismRing(m, o, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, outer, inner, yFloor, yTop);
            m.Current = Dark;
            E.Prism(m, o, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, inner, yFloor, yFloor + 0.001f);
            m.Current = Pipe;
            for (int i = 0; i < bars; i++)
            {
                float z = z0 + wall + (z1 - z0 - 2f * wall) * (i + 1f) / (bars + 1f);
                E.Tube(m, P(x0 + wall * 0.5f, yTop - 0.02f, z), P(x1 - wall * 0.5f, yTop - 0.02f, z), 0.006f, 12);
            }
        }

        /// <summary>The bolted flange round a duct's mouth (it stands `lip` out from the walls), nx bolts along x, nz along z.</summary>
        private static void DuctFlange(Mesh m, float x0, float x1, float z0, float z1, float y, float lip, int nx, int nz)
        {
            m.Current = Paint;
            const float t = 0.018f, rc = 0.05f;
            E.PrismRing(m, P(0f, 0f, 0f), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY,
                        E.RoundRect(x0 - lip, z0 - lip, x1 + lip, z1 + lip, rc + lip, 6), E.RoundRect(x0 + 0.02f, z0 + 0.02f, x1 - 0.02f, z1 - 0.02f, rc - 0.02f, 6), y, y + t);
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

    }
}
