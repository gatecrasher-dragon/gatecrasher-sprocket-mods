using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using F = ModuleOverhaul.Models.FcsModel;
using K = ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The five stabilisers (System.Numerics only: compiled into the plugin and into Prerender). Each is built to its
    /// part's fixed size. Vertical units lie down and drive the gun's elevation (a pinion or a ram out to the side);
    /// horizontal units stand up and drive the turret ring (a pinion under a nose at one end), so the two never look alike.
    /// - Gyro: the smallest, a box with a bolted top cover that the player attaches to the gun.
    /// - Electrical: a ribbed servo motor, a gearbox with the output pinion, a rate-gyro box and a louvred amplifier.
    /// - Hydraulic: an engine-driven pump under its valve block, a reservoir with a sight glass, an accumulator, steel
    ///   lines; vertical drives a tie-rod ram, horizontal a hydraulic motor on a pinion gearbox.
    /// Every cable runs between glands on the model; spare entries carry blanking plugs.
    /// Part frame: origin at the bottom centre, y up, z forward, metres. Subs as in PanelKit, plus 17 polished steel.
    /// </summary>
    internal static class StabModel
    {
        internal enum Variant { Gyro, ElectricalVertical, HydraulicVertical, ElectricalHorizontal, HydraulicHorizontal }

        private const int Paint = K.Body, Black = K.Black, Steel = K.Steel, Dark = K.Dark, Green = K.Green, Amber = K.Amber,
            White = K.White, Brass = K.Brass, Glass = K.Glass, Rubber = K.Rubber, RedPaint = K.RedPaint;
        internal const int Polished = 17;
        private const int Seg = 24;

        internal static Vector3 Size(Variant v) => v switch
        {
            Variant.Gyro => new Vector3(0.10f, 0.25f, 0.17f),
            Variant.ElectricalVertical => new Vector3(0.35f, 0.25f, 0.25f),
            Variant.ElectricalHorizontal => new Vector3(0.25f, 0.34f, 0.25f),
            Variant.HydraulicVertical => new Vector3(0.24f, 0.25f, 0.28f),
            _ => new Vector3(0.31f, 0.32f, 0.28f),
        };

        internal static Mesh Build(Variant v)
        {
            var m = new Mesh();
            switch (v)
            {
                case Variant.Gyro: Gyro(m); break;
                case Variant.ElectricalVertical: ElecVertical(m); break;
                case Variant.ElectricalHorizontal: ElecHorizontal(m); break;
                case Variant.HydraulicVertical: HydVertical(m); break;
                default: HydHorizontal(m); break;
            }
            return F.Centred(m);
        }

        private static readonly Dictionary<Variant, Vector3> bounds = new();

        /// <summary>The model's bounding box (metres): the part's fixed size once its model is approved.</summary>
        internal static Vector3 ModelSize(Variant v)
        {
            if (bounds.TryGetValue(v, out var s)) return s;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in Build(v).P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return bounds[v] = hi - lo;
        }

        // ------------------------------------------------------------------------------------------------
        // Gyro stabiliser
        // ------------------------------------------------------------------------------------------------

        /// <summary>
        /// The gyro control unit (after the WW2 US gyrostabilizer): a plain box with a bolted top cover, fixed to the
        /// gun's side by a flange on its -x face. A capped connector and a lubrication fitting on the cover, a data
        /// plate on the outer face. No base: the player attaches it to the gun.
        /// </summary>
        private static void Gyro(Mesh m)
        {
            const float x0 = -0.034f, x1 = 0.042f, y1 = 0.196f, z0 = -0.068f, z1 = 0.068f;
            const float fx0 = -0.046f, fz = 0.082f, ft = 0.008f;
            const float lidH = 0.014f, lip = 0.002f, ly1 = y1 + lidH;

            // Mounting flange against the gun: wider and taller than the case, six bolts through its margin.
            m.Current = Paint;
            Box(m, P(fx0, 0f, -fz), P(fx0 + ft, ly1 - 0.004f, fz));
            foreach (float z in new[] { -fz + 0.008f, fz - 0.008f })
                foreach (float y in new[] { 0.016f, (ly1 - 0.004f) * 0.5f, ly1 - 0.02f })
                    Bolt(m, P(fx0 + ft, y, z), Vector3.UnitX, 0.004f);

            // Case and its welded seam band near the bottom.
            m.Current = Paint;
            Box(m, P(fx0 + ft, 0f, z0), P(x1, y1, z1));
            Box(m, P(fx0 + ft, 0.012f, z0 - 0.0015f), P(x1 + 0.0015f, 0.018f, z1 + 0.0015f));

            // Top cover: an overhanging lid with a raised pressed panel and screws round the edge.
            Box(m, P(fx0 + ft, y1, z0 - lip), P(x1 + lip, ly1, z1 + lip));
            F.Emboss(m, -0.02f, x1 - 0.01f, z0 + 0.016f, z1 - 0.016f, ly1, 0.0025f, 0.004f);
            foreach (float z in new[] { z0 + 0.007f, 0f, z1 - 0.007f })
                foreach (float x in new[] { fx0 + ft + 0.006f, x1 - 0.005f })
                    F.Screw(m, P(x, ly1, z), Vector3.UnitY, 0.0026f);
            foreach (float x in new[] { 0.004f })
                F.Screw(m, P(x, ly1, z0 + 0.007f), Vector3.UnitY, 0.0026f);

            // Connector on the cover's rear corner: square flange, body, knurled coupling ring, chained dust cap.
            var cc = P(-0.022f, ly1, z1 - 0.024f);
            m.Current = Steel;
            Box(m, P(cc.X - 0.014f, ly1, cc.Z - 0.014f), P(cc.X + 0.014f, ly1 + 0.003f, cc.Z + 0.014f));
            foreach (float sx in new[] { -1f, 1f }) foreach (float sz in new[] { -1f, 1f })
                F.Screw(m, P(cc.X + sx * 0.0105f, ly1 + 0.003f, cc.Z + sz * 0.0105f), Vector3.UnitY, 0.0016f);
            Cyl(m, cc + Vector3.UnitY * 0.003f, cc + Vector3.UnitY * 0.014f, 0.0095f, 32);
            Ribs(m, cc + Vector3.UnitY * 0.014f, Vector3.UnitY, 0.009f, 0.0115f, 24, 0.0012f, 0.0012f, 1f);
            Cyl(m, cc + Vector3.UnitY * 0.014f, cc + Vector3.UnitY * 0.023f, 0.0115f, 32);
            m.Current = Black;
            Cyl(m, cc + Vector3.UnitY * 0.023f, cc + Vector3.UnitY * 0.027f, 0.0105f, 32);
            m.Current = Steel;
            Cyl(m, cc + Vector3.UnitY * 0.027f, cc + Vector3.UnitY * 0.029f, 0.004f, 16);
            var chain = new List<Vector3>();
            var a0 = cc + new Vector3(0.0125f, 0.018f, 0f); var a1 = P(cc.X + 0.03f, ly1 + 0.0025f, cc.Z);
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f;
                chain.Add(Vector3.Lerp(a0, a1, t) + Vector3.UnitY * (0.006f * MathF.Sin(MathF.PI * t)));
            }
            B.Sweep(m, chain, 0.0009f, 8);
            Cyl(m, P(a1.X, ly1, a1.Z), P(a1.X, ly1 + 0.003f, a1.Z), 0.0028f, 12);

            // Lubrication fitting on the cover, a drain plug low on the outer face.
            Nipple(m, P(0.02f, ly1 + 0.0025f, -0.03f), Vector3.UnitY);
            m.Current = Steel;
            Hex(m, P(x1, 0.03f, z0 + 0.02f), P(x1 + 0.005f, 0.03f, z0 + 0.02f), 0.0075f);

            Plate(m, P(x1, 0.12f, 0f), Vector3.UnitX, -Vector3.UnitZ, 0.07f, 0.045f);
        }

        // ------------------------------------------------------------------------------------------------
        // Electrical stabilisers
        // ------------------------------------------------------------------------------------------------

        /// <summary>Elevation: the motor lies along x, its drive end at -x, the control box on top.</summary>
        private static void ElecVertical(Mesh m)
        {
            var part = new Mesh();
            ElecMotor(part, 0.25f);
            // Local axis +y -> x, local x -> z, local z -> y.
            var rot = new Matrix4x4(0f, 0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f, 1f);
            K.AppendTurned(m, part, rot, Vector3.Zero);
        }

        /// <summary>Traverse: the motor stands on its drive end.</summary>
        private static void ElecHorizontal(Mesh m) => ElecMotor(m, 0.25f);

        /// <summary>
        /// The electric stabiliser drive, after the vanilla traverse motor: a plain cylindrical motor standing on a square
        /// mounting plate (local y up from the plate), end bands, a narrower end bell and cap. A terminal box on its +x
        /// side; two solenoids strapped to its -x side, plungers out of their top ends; a small control box on a bracket at
        /// +z. Each solenoid's two wires and the motor lead run into glands on the control box.
        /// </summary>
        private static void ElecMotor(Mesh m, float len)
        {
            const float r = 0.08f, pt = 0f;
            float y1 = pt + len;

            // No mounting plate: the player fixes it however they like. The output shaft leaves the drive end.
            m.Current = Steel;
            Cyl(m, P(0f, -0.006f, 0f), P(0f, pt, 0f), 0.03f, 32);
            Cyl(m, P(0f, -0.034f, 0f), P(0f, -0.006f, 0f), 0.016f, 32);
            m.Current = Black;
            OBox(m, P(0f, -0.022f, 0.0158f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, 0.0004f, 0.011f, 0.0035f);
            m.Current = Paint;
            BoltRing(m, P(0f, pt, 0f), -Vector3.UnitY, 0.06f, 6, 0.003f, 0.5f);

            // Body, end bands, end bell, cap.
            m.Current = Paint;
            Cyl(m, P(0f, pt, 0f), P(0f, y1, 0f), r, 48);
            Cyl(m, P(0f, pt, 0f), P(0f, pt + 0.014f, 0f), r + 0.004f, 48);
            Cyl(m, P(0f, y1 - 0.014f, 0f), P(0f, y1, 0f), r + 0.004f, 48);
            Cyl(m, P(0f, y1, 0f), P(0f, y1 + 0.032f, 0f), 0.062f, 48);
            BoltRing(m, P(0f, y1, 0f), Vector3.UnitY, 0.072f, 6, 0.003f, 0.5f);
            m.Current = Steel;
            Cyl(m, P(0f, y1 + 0.032f, 0f), P(0f, y1 + 0.036f, 0f), 0.05f, 48);
            BoltRing(m, P(0f, y1 + 0.036f, 0f), Vector3.UnitY, 0.042f, 4, 0.0025f, 0f);
            Nipple(m, P(0f, y1 + 0.036f, 0f), Vector3.UnitY);

            // Data plate on a flat pad at -z.
            float my = pt + len * 0.5f;
            m.Current = Paint;
            OBox(m, P(0f, my, -r - 0.001f), Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, 0.004f, 0.03f, 0.022f);
            Plate(m, P(0f, my, -r - 0.005f), -Vector3.UnitZ, -Vector3.UnitX, 0.05f, 0.036f);

            // Terminal box on the +x side, its lead out of the +z face.
            float ty0 = pt + 0.035f, ty1 = Math.Min(y1 - 0.03f, ty0 + 0.1f);
            TerminalBox(m, P(r - 0.006f, ty0, -0.032f), P(r + 0.034f, ty1, 0.032f), Vector3.UnitX);
            var lead = P(r + 0.016f, (ty0 + ty1) * 0.5f, 0.032f);
            Gland(m, lead, Vector3.UnitZ);

            // Control box on a bracket at +z: lid, lamp, glands for the two solenoids and the motor lead, a spare plug.
            const float cx0 = -0.045f, cx1 = 0.045f, cz0 = 0.094f, cz1 = 0.136f;
            float cy0 = my - 0.05f, cy1 = my + 0.05f;
            m.Current = Paint;
            foreach (float y in new[] { cy0 + 0.015f, cy1 - 0.015f })
            {
                Box(m, P(-0.02f, y - 0.006f, r - 0.01f), P(0.02f, y + 0.006f, cz0));
                Bolt(m, P(-0.013f, y, cz0 - 0.002f), Vector3.UnitY, 0.0025f);
            }
            Box(m, P(cx0, cy0, cz0), P(cx1, cy1, cz1 - 0.006f));
            Box(m, P(cx0 - 0.0015f, cy0 - 0.0015f, cz1 - 0.006f), P(cx1 + 0.0015f, cy1 + 0.0015f, cz1));
            foreach (float x in new[] { cx0 + 0.006f, cx1 - 0.006f }) foreach (float y in new[] { cy0 + 0.006f, cy1 - 0.006f })
                F.Screw(m, P(x, y, cz1), Vector3.UnitZ, 0.0024f);
            K.Lamp(m, 0.022f, cy1 - 0.02f, cz1, Green, 0.0045f);
            Plate(m, P(-0.01f, my - 0.005f, cz1), Vector3.UnitZ, Vector3.UnitX, 0.044f, 0.026f);
            float gz = (cz0 + cz1 - 0.006f) * 0.5f;
            var boxLead = P(cx1, my, gz);
            Gland(m, boxLead, Vector3.UnitX);
            var gA = P(cx0, my + 0.022f, gz); var gB = P(cx0, my - 0.022f, gz);
            Gland(m, gA, -Vector3.UnitX);
            Gland(m, gB, -Vector3.UnitX);
            BlankPlug(m, P(0.02f, cy0, gz), -Vector3.UnitY);
            Cable(m, new[] { Out(lead, Vector3.UnitZ), P(lead.X, lead.Y, 0.07f), P(0.07f, my, gz), Out(boxLead, Vector3.UnitX) }, 0.0045f);

            // Two solenoids on the -x side, plungers up, a clamp band at each end, two terminals each.
            for (int k = 0; k < 2; k++)
            {
                float ang = MathF.PI * (k == 0 ? 0.86f : 1.14f);
                var dir = new Vector3(MathF.Cos(ang), 0f, MathF.Sin(ang));
                const float sr = 0.021f, sl = 0.07f;
                var c = dir * (r + 0.008f + sr);
                float sy0 = my - sl * 0.5f, sy1 = my + sl * 0.5f;
                // Saddle bracket from the body.
                m.Current = Paint;
                OBox(m, dir * (r + 0.002f) + Vector3.UnitY * my, dir, Vector3.UnitY, Vector3.Cross(dir, Vector3.UnitY), 0.006f, sl * 0.42f, 0.012f);
                // Coil body, steel end plates, bands.
                m.Current = Black;
                Cyl(m, c + Vector3.UnitY * sy0, c + Vector3.UnitY * sy1, sr, 32);
                m.Current = Steel;
                Cyl(m, c + Vector3.UnitY * (sy0 - 0.004f), c + Vector3.UnitY * sy0, sr + 0.002f, 32);
                Cyl(m, c + Vector3.UnitY * sy1, c + Vector3.UnitY * (sy1 + 0.004f), sr + 0.002f, 32);
                foreach (float y in new[] { sy0 + 0.012f, sy1 - 0.012f })
                {
                    Cyl(m, c + Vector3.UnitY * (y - 0.003f), c + Vector3.UnitY * (y + 0.003f), sr + 0.0015f, 32);
                    var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir));
                    var lug = c - dir * (sr * 0.55f) + side * (sr + 0.003f) + Vector3.UnitY * y;
                    OBox(m, lug, side, Vector3.UnitY, dir, 0.004f, 0.003f, 0.004f);
                    Bolt(m, lug + side * 0.004f, side, 0.0022f);
                }
                // Plunger with a clevis eye.
                m.Current = Polished;
                Cyl(m, c + Vector3.UnitY * (sy1 + 0.004f), c + Vector3.UnitY * (sy1 + 0.02f), 0.006f, 16);
                m.Current = Steel;
                OBox(m, c + Vector3.UnitY * (sy1 + 0.026f), dir, Vector3.UnitY, Vector3.Cross(dir, Vector3.UnitY), 0.007f, 0.006f, 0.004f);
                var t = Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY));
                Cyl(m, c + Vector3.UnitY * (sy1 + 0.032f) - t * 0.0045f, c + Vector3.UnitY * (sy1 + 0.032f) + t * 0.0045f, 0.0075f, 16);
                m.Current = Black;
                Cyl(m, c + Vector3.UnitY * (sy1 + 0.032f) - t * 0.0047f, c + Vector3.UnitY * (sy1 + 0.032f) + t * 0.0047f, 0.003f, 12);
                // Terminals on the outer face, wires to the control box.
                var g = k == 0 ? gA : gB;
                for (int w = 0; w < 2; w++)
                {
                    float ty = sy0 + 0.018f + w * 0.014f;
                    var at = c + dir * sr + Vector3.UnitY * ty;
                    m.Current = Steel;
                    Hex(m, at - dir * 0.001f, at + dir * 0.004f, 0.0042f);
                    Cyl(m, at + dir * 0.004f, at + dir * 0.008f, 0.0018f, 12);
                    var o0 = at + dir * 0.008f;
                    var end = Out(g, -Vector3.UnitX) + Vector3.UnitY * ((w - 0.5f) * 0.004f);
                    var swing = P(-0.13f, ty, 0.03f + k * 0.02f);
                    Cable(m, new[] { at + dir * 0.004f, o0 + dir * 0.01f, swing, P(-0.085f, (ty + end.Y) * 0.5f, gz), end }, 0.0022f);
                }
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Hydraulic stabilisers
        // ------------------------------------------------------------------------------------------------

        /// <summary>Elevation: a small hydraulic motor lying along x, drive end at -x, control box on top.</summary>
        private static void HydVertical(Mesh m)
        {
            var part = new Mesh();
            HydMotor(part, 0.15f, 0.062f);
            var rot = new Matrix4x4(0f, 0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f, 1f);
            K.AppendTurned(m, part, rot, Vector3.Zero);
        }

        /// <summary>Traverse: the hydraulic motor stands on its drive end.</summary>
        private static void HydHorizontal(Mesh m) => HydMotor(m, 0.23f, 0.078f);

        /// <summary>
        /// The hydraulic stabiliser drive: the electric drive's cylindrical motor (no mounting plate, output shaft at the
        /// drive end, local y up), with a port manifold on its +x side and a servo valve on its -x side. Two thick hoses
        /// with crimped ends and swivel nuts run round the -z side from the valve's A/B ports to the manifold. Supply and
        /// return enter the valve through capped couplings underneath. The valve's torque motor and the manifold's
        /// pressure switch are wired to a small control box on a bracket at +z.
        /// </summary>
        private static void HydMotor(Mesh m, float len, float r)
        {
            float y1 = len, my = len * 0.5f;

            // Output shaft and the drive end's bolts.
            m.Current = Steel;
            Cyl(m, P(0f, -0.006f, 0f), P(0f, 0f, 0f), r * 0.38f, 32);
            Cyl(m, P(0f, -0.032f, 0f), P(0f, -0.006f, 0f), r * 0.2f, 32);
            m.Current = Black;
            OBox(m, P(0f, -0.02f, r * 0.2f - 0.0002f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, 0.0004f, 0.01f, 0.003f);
            m.Current = Paint;
            BoltRing(m, P(0f, 0f, 0f), -Vector3.UnitY, r * 0.75f, 6, 0.003f, 0.5f);

            // Body, end bands, end bell, cap with a case drain plug.
            Cyl(m, P(0f, 0f, 0f), P(0f, y1, 0f), r, 48);
            Cyl(m, P(0f, 0f, 0f), P(0f, 0.014f, 0f), r + 0.004f, 48);
            Cyl(m, P(0f, y1 - 0.014f, 0f), P(0f, y1, 0f), r + 0.004f, 48);
            float br = r * 0.78f;
            Cyl(m, P(0f, y1, 0f), P(0f, y1 + 0.03f, 0f), br, 48);
            BoltRing(m, P(0f, y1, 0f), Vector3.UnitY, (r + br) * 0.5f + 0.002f, 6, 0.003f, 0.5f);
            m.Current = Steel;
            Cyl(m, P(0f, y1 + 0.03f, 0f), P(0f, y1 + 0.034f, 0f), br - 0.012f, 48);
            BoltRing(m, P(0f, y1 + 0.034f, 0f), Vector3.UnitY, br - 0.02f, 4, 0.0025f, 0f);
            Hex(m, P(0f, y1 + 0.034f, 0f), P(0f, y1 + 0.041f, 0f), 0.009f);

            // Port manifold on +x: two ports facing -z, a pressure switch on its outer face.
            float mx0 = r - 0.008f, mx1 = r + 0.032f, mz = 0.032f;
            m.Current = Steel;
            Box(m, P(mx0, my - 0.036f, -mz), P(mx1, my + 0.036f, mz));
            foreach (float y in new[] { my - 0.028f, my + 0.028f }) foreach (float z in new[] { -0.022f, 0.022f })
                Bolt(m, P(mx1, y, z), Vector3.UnitX, 0.0032f);
            float px = (mx0 + mx1) * 0.5f + 0.004f;
            var mA = P(px, my + 0.017f, -mz); var mB = P(px, my - 0.017f, -mz);
            var sw = P(mx1, my, 0f);
            m.Current = Steel;
            Hex(m, sw, sw + Vector3.UnitX * 0.007f, 0.011f);
            m.Current = Black;
            Cyl(m, sw + Vector3.UnitX * 0.007f, sw + Vector3.UnitX * 0.034f, 0.012f, 24);
            var swPlug = sw + Vector3.UnitX * 0.024f + Vector3.UnitZ * 0.012f;
            m.Current = Steel;
            Cyl(m, swPlug - Vector3.UnitZ * 0.002f, swPlug + Vector3.UnitZ * 0.006f, 0.0065f, 16);
            Knurled(m, swPlug + Vector3.UnitZ * 0.006f, Vector3.UnitZ, 0.0075f, 0.008f);

            // Servo valve on -x: a saddle and subplate on the body, the valve body, its torque motor outboard.
            float vx1 = -r - 0.008f, vx0 = vx1 - 0.04f, vz = 0.032f;
            m.Current = Paint;
            Box(m, P(-r - 0.006f, my - 0.026f, -0.022f), P(-r + 0.012f, my + 0.026f, 0.022f));
            m.Current = Steel;
            Box(m, P(vx1, my - 0.042f, -vz - 0.004f), P(vx1 + 0.006f, my + 0.042f, vz + 0.004f));
            foreach (float y in new[] { my - 0.036f, my + 0.036f }) foreach (float z in new[] { -vz, vz })
                Bolt(m, P(vx1, y, z), -Vector3.UnitX, 0.0028f);
            m.Current = Paint;
            Box(m, P(vx0, my - 0.036f, -vz), P(vx1, my + 0.036f, vz));
            foreach (float y in new[] { my - 0.03f, my + 0.03f }) foreach (float z in new[] { -vz + 0.006f, vz - 0.006f })
                F.Screw(m, P(vx0, y, z), -Vector3.UnitX, 0.0024f);
            var tm = P(vx0, my, 0f);
            Cyl(m, tm, tm - Vector3.UnitX * 0.022f, 0.02f, 32);
            m.Current = Steel;
            Cyl(m, tm - Vector3.UnitX * 0.022f, tm - Vector3.UnitX * 0.025f, 0.017f, 32);
            var tmPlug = tm - Vector3.UnitX * 0.012f + Vector3.UnitZ * 0.02f;
            Cyl(m, tmPlug - Vector3.UnitZ * 0.002f, tmPlug + Vector3.UnitZ * 0.006f, 0.0065f, 16);
            Knurled(m, tmPlug + Vector3.UnitZ * 0.006f, Vector3.UnitZ, 0.0075f, 0.008f);
            Plate(m, P((vx0 + vx1) * 0.5f, my, vz), Vector3.UnitZ, Vector3.UnitX, 0.03f, 0.03f);
            var vA = P((vx0 + vx1) * 0.5f, my + 0.017f, -vz); var vB = P((vx0 + vx1) * 0.5f, my - 0.017f, -vz);

            // Supply and return: capped couplings under the valve.
            foreach (float z in new[] { -0.014f, 0.014f })
                Coupling(m, P((vx0 + vx1) * 0.5f, my - 0.036f, z), -Vector3.UnitY);

            // The two thick lines, round the -z side of the body.
            const float hr = 0.0085f;
            foreach (var (a, b) in new[] { (vA, mA), (vB, mB) })
            {
                var ea = HoseEnd(m, a, -Vector3.UnitZ, hr);
                var eb = HoseEnd(m, b, -Vector3.UnitZ, hr);
                float zr = -r - 0.035f;
                Hose(m, new[] { ea, P(ea.X, ea.Y, zr + 0.01f), P(ea.X * 0.55f, ea.Y, zr), P(eb.X * 0.55f, eb.Y, zr), P(eb.X, eb.Y, zr + 0.01f), eb }, hr, false);
            }

            // Control box on a bracket at +z: lamp, plate, glands for the valve and the pressure switch, a spare plug.
            float cx0 = -0.045f, cx1 = 0.045f, cz0 = r + 0.014f, cz1 = cz0 + 0.042f;
            float cy0 = my - 0.048f, cy1 = my + 0.048f;
            m.Current = Paint;
            foreach (float y in new[] { cy0 + 0.015f, cy1 - 0.015f })
            {
                Box(m, P(-0.02f, y - 0.006f, r - 0.01f), P(0.02f, y + 0.006f, cz0));
                Bolt(m, P(-0.013f, y, cz0 - 0.002f), Vector3.UnitY, 0.0025f);
            }
            Box(m, P(cx0, cy0, cz0), P(cx1, cy1, cz1 - 0.006f));
            Box(m, P(cx0 - 0.0015f, cy0 - 0.0015f, cz1 - 0.006f), P(cx1 + 0.0015f, cy1 + 0.0015f, cz1));
            foreach (float x in new[] { cx0 + 0.006f, cx1 - 0.006f }) foreach (float y in new[] { cy0 + 0.006f, cy1 - 0.006f })
                F.Screw(m, P(x, y, cz1), Vector3.UnitZ, 0.0024f);
            K.Lamp(m, 0.022f, cy1 - 0.02f, cz1, Amber, 0.0045f);
            Plate(m, P(-0.01f, my - 0.005f, cz1), Vector3.UnitZ, Vector3.UnitX, 0.044f, 0.026f);
            float gz = (cz0 + cz1 - 0.006f) * 0.5f;
            var gSw = P(cx1, my, gz); var gV = P(cx0, my, gz);
            Gland(m, gSw, Vector3.UnitX);
            Gland(m, gV, -Vector3.UnitX);
            BlankPlug(m, P(0.02f, cy0, gz), -Vector3.UnitY);
            var s0 = swPlug + Vector3.UnitZ * 0.014f;
            Cable(m, new[] { s0, s0 + Vector3.UnitZ * 0.012f, P(s0.X, my, gz), Out(gSw, Vector3.UnitX) }, 0.004f);
            var t0 = tmPlug + Vector3.UnitZ * 0.014f;
            Cable(m, new[] { t0, t0 + Vector3.UnitZ * 0.012f, P(t0.X, my, gz), Out(gV, -Vector3.UnitX) }, 0.004f);
        }

        /// <summary>A hose end on a port: adapter hex, swivel nut, crimped ferrule. Returns where the hose starts.</summary>
        private static Vector3 HoseEnd(Mesh m, Vector3 at, Vector3 dir, float hr)
        {
            m.Current = Steel;
            Hex(m, at, at + dir * 0.006f, hr * 1.75f);
            Cyl(m, at + dir * 0.006f, at + dir * 0.009f, hr * 1.1f, 16);
            Hex(m, at + dir * 0.009f, at + dir * 0.019f, hr * 1.6f);
            Cyl(m, at + dir * 0.019f, at + dir * 0.042f, hr * 1.3f, 24);
            for (int k = 0; k < 3; k++)
                Cyl(m, at + dir * (0.024f + k * 0.006f), at + dir * (0.027f + k * 0.006f), hr * 1.36f, 24);
            return at + dir * 0.042f;
        }

        /// <summary>A quick-release coupling on a port with its dust cap on.</summary>
        private static void Coupling(Mesh m, Vector3 at, Vector3 dir)
        {
            m.Current = Steel;
            Hex(m, at, at + dir * 0.006f, 0.011f);
            Cyl(m, at + dir * 0.006f, at + dir * 0.02f, 0.0095f, 24);
            Knurled(m, at + dir * 0.012f, dir, 0.0105f, 0.007f);
            m.Current = Rubber;
            Cyl(m, at + dir * 0.02f, at + dir * 0.028f, 0.0085f, 24);
            Cyl(m, at + dir * 0.028f, at + dir * 0.03f, 0.007f, 24);
        }

        /// <summary>A knurled ring (connector coupling nut) from at along dir.</summary>
        private static void Knurled(Mesh m, Vector3 at, Vector3 dir, float r, float len)
        {
            m.Current = Steel;
            Cyl(m, at, at + dir * len, r - 0.0007f, 24);
            var (u, w) = Basis(dir);
            for (int k = 0; k < 14; k++)
            {
                float a = 2f * MathF.PI * k / 14f;
                var o = u * MathF.Cos(a) + w * MathF.Sin(a);
                OBox(m, at + dir * (len * 0.5f) + o * (r - 0.0004f), o, dir, Vector3.Cross(dir, o), 0.0006f, len * 0.5f, 0.0007f);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Shared pieces
        // ------------------------------------------------------------------------------------------------

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        private static void Box(Mesh m, Vector3 lo, Vector3 hi) => B.Box(m, lo, hi);
        private static void Cyl(Mesh m, Vector3 a, Vector3 b, float r, int n = Seg) => B.Tube(m, a, b, r, n);
        private static void Hex(Mesh m, Vector3 a, Vector3 b, float r) => B.Tube(m, a, b, r, 6);
        private static Vector3 Out(Vector3 gland, Vector3 dir) => gland + dir * 0.016f;

        private static (Vector3 u, Vector3 w) Basis(Vector3 n)
        {
            var u = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            return (u, Vector3.Cross(n, u));
        }

        /// <summary>A box centred on c with half sizes along three axes.</summary>
        private static void OBox(Mesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float hx, float hy, float hz)
        {
            Vector3 X = ax * hx, Y = ay * hy, Z = az * hz;
            m.Flat(c + X - Y - Z, c + X + Y - Z, c + X + Y + Z, c + X - Y + Z, ax);
            m.Flat(c - X - Y - Z, c - X + Y - Z, c - X + Y + Z, c - X - Y + Z, -ax);
            m.Flat(c - X + Y - Z, c + X + Y - Z, c + X + Y + Z, c - X + Y + Z, ay);
            m.Flat(c - X - Y - Z, c + X - Y - Z, c + X - Y + Z, c - X - Y + Z, -ay);
            m.Flat(c - X - Y + Z, c + X - Y + Z, c + X + Y + Z, c - X + Y + Z, az);
            m.Flat(c - X - Y - Z, c + X - Y - Z, c + X + Y - Z, c - X + Y - Z, -az);
        }

        /// <summary>A hex bolt on a washer with its end cut flush in the head, on a face with normal n.</summary>
        private static void Bolt(Mesh m, Vector3 at, Vector3 n, float r)
        {
            int keep = m.Current;
            m.Current = Steel;
            B.Tube(m, at, at + n * 0.0012f, r * 1.55f, 16);
            var h = at + n * 0.0012f;
            Hex(m, h, h + n * (r * 0.75f), r * 1.15f);
            B.Tube(m, h + n * (r * 0.75f), h + n * (r * 0.75f + 0.0012f), r * 0.6f, 16);
            m.Current = keep;
        }

        private static void BoltRing(Mesh m, Vector3 c, Vector3 n, float radius, int count, float r, float phase)
        {
            var (u, w) = Basis(n);
            for (int i = 0; i < count; i++)
            {
                float t = phase + 2f * MathF.PI * i / count;
                Bolt(m, c + (u * MathF.Cos(t) + w * MathF.Sin(t)) * radius, n, r);
            }
        }

        /// <summary>The base plate with a hold-down bolt in each corner (front: a second plate, its own bolts).</summary>
        private static void BasePlate(Mesh m, float x0, float x1, float z0, float z1, float t, float inset, bool front = false)
        {
            m.Current = Paint;
            Box(m, P(x0, 0f, z0), P(x1, t, z1));
            foreach (float x in new[] { x0 + inset, x1 - inset }) foreach (float z in new[] { z0 + inset, z1 - inset })
                Bolt(m, P(x, t, z), Vector3.UnitY, 0.005f);
        }

        /// <summary>A cradle block under a horizontal cylinder along x, with two bolts.</summary>
        private static void Saddle(Mesh m, float x, float y, float z, float r)
        {
            m.Current = Paint;
            Box(m, P(x - 0.012f, 0.008f, z - r * 0.8f), P(x + 0.012f, y - r * 0.55f, z + r * 0.8f));
            Box(m, P(x - 0.02f, 0.008f, z - r * 0.95f), P(x + 0.02f, 0.016f, z + r * 0.95f));
            Bolt(m, P(x, 0.016f, z - r * 0.85f), Vector3.UnitY, 0.0035f);
            Bolt(m, P(x, 0.016f, z + r * 0.85f), Vector3.UnitY, 0.0035f);
        }

        /// <summary>Straight fins along a cylinder (axis from c along a), spread over `spread` of the circle facing up.</summary>
        private static void Ribs(Mesh m, Vector3 c, Vector3 a, float len, float r, int count, float h, float w, float spread)
        {
            var (u, v) = Basis(a);
            var up = MathF.Abs(a.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
            for (int i = 0; i < count; i++)
            {
                float t = 2f * MathF.PI * i / count;
                var d = u * MathF.Cos(t) + v * MathF.Sin(t);
                if (spread < 1f && Vector3.Dot(d, up) < 1f - 2f * spread) continue;
                var side = Vector3.Cross(a, d);
                OBox(m, c + a * (len * 0.5f) + d * (r + h * 0.5f - 0.001f), d, side, a, h * 0.5f + 0.001f, w * 0.5f, len * 0.5f);
            }
        }

        /// <summary>A spur gear on an axis: root cylinder and square-cut teeth.</summary>
        private static void Gear(Mesh m, Vector3 c, Vector3 a, float r, float len, int teeth, float th)
        {
            int keep = m.Current;
            m.Current = Steel;
            Cyl(m, c, c + a * len, r, teeth * 2);
            var (u, v) = Basis(a);
            float tw = 2f * MathF.PI * r / teeth * 0.45f;
            for (int i = 0; i < teeth; i++)
            {
                float t = 2f * MathF.PI * (i + 0.5f) / teeth;
                var d = u * MathF.Cos(t) + v * MathF.Sin(t);
                OBox(m, c + a * (len * 0.5f) + d * (r + th * 0.5f - 0.0005f), d, Vector3.Cross(a, d), a, th * 0.5f + 0.0005f, tw * 0.5f, len * 0.5f);
            }
            m.Current = keep;
        }

        /// <summary>A pinion on a vertical shaft under a round nose housing that rises to the gearbox top at gy1.</summary>
        private static void PinionNose(Mesh m, Vector3 c, float r, float gy1, float gear)
        {
            var c2 = new Vector2(c.X, c.Z);
            m.Current = Paint;
            B.YCylinder(m, c2, r, r, 0.034f, gy1);
            B.YDisc(m, c2, 0f, r, gy1);
            B.YCylinder(m, c2, r + 0.006f, r + 0.006f, 0.034f, 0.042f);
            BoltRing(m, P(c.X, gy1, c.Z), Vector3.UnitY, r * 0.62f, 6, 0.0028f, 0f);
            m.Current = Steel;
            Cyl(m, P(c.X, 0.026f, c.Z), P(c.X, 0.034f, c.Z), 0.012f, 16);
            Gear(m, P(c.X, 0.004f, c.Z), Vector3.UnitY, gear, 0.022f, 16, 0.005f);
            m.Current = Steel;
            Hex(m, P(c.X, 0f, c.Z), P(c.X, 0.004f, c.Z), 0.01f);
        }

        /// <summary>The motor's end cowl: a rim and a face with radial vent slots.</summary>
        private static void Cowl(Mesh m, Vector3 c, Vector3 n, float r, float depth)
        {
            m.Current = Paint;
            Cyl(m, c, c + n * depth, r);
            var face = c + n * depth;
            var (u, w) = Basis(n);
            m.Current = Black;
            const int slots = 12;
            for (int i = 0; i < slots; i++)
            {
                float t = 2f * MathF.PI * i / slots;
                var d = u * MathF.Cos(t) + w * MathF.Sin(t);
                var s = Vector3.Cross(n, d) * (r * 0.07f);
                var p0 = face + n * 0.0003f + d * (r * 0.35f); var p1 = face + n * 0.0003f + d * (r * 0.82f);
                m.Flat(p0 - s, p1 - s, p1 + s, p0 + s, n);
            }
            m.Current = Steel;
            Cyl(m, face, face + n * 0.004f, r * 0.2f, 16);
        }

        /// <summary>A terminal box (lid band, four screws) on a cylinder; `side` is the lid's normal.</summary>
        private static void TerminalBox(Mesh m, Vector3 lo, Vector3 hi, Vector3? side = null)
        {
            var n = side ?? Vector3.UnitY;
            m.Current = Paint;
            Box(m, lo, hi);
            if (n.Y > 0.5f)
            {
                Box(m, P(lo.X - 0.0015f, hi.Y - 0.006f, lo.Z - 0.0015f), P(hi.X + 0.0015f, hi.Y, hi.Z + 0.0015f));
                foreach (float x in new[] { lo.X + 0.006f, hi.X - 0.006f }) foreach (float z in new[] { lo.Z + 0.006f, hi.Z - 0.006f })
                    F.Screw(m, P(x, hi.Y, z), Vector3.UnitY, 0.0024f);
            }
            else
            {
                Box(m, P(hi.X - 0.006f, lo.Y - 0.0015f, lo.Z - 0.0015f), P(hi.X, hi.Y + 0.0015f, hi.Z + 0.0015f));
                foreach (float y in new[] { lo.Y + 0.006f, hi.Y - 0.006f }) foreach (float z in new[] { lo.Z + 0.006f, hi.Z - 0.006f })
                    F.Screw(m, P(hi.X, y, z), Vector3.UnitX, 0.0024f);
            }
        }

        /// <summary>A bolted inspection cover on a +z face: a raised plate and a row of bolts along top and bottom.</summary>
        private static void CoverPlate(Mesh m, float x0, float y0, float x1, float y1, float z, float t, int perSide)
        {
            m.Current = Paint;
            Box(m, P(x0, y0, z), P(x1, y1, z + t));
            for (int i = 0; i < perSide; i++)
            {
                float x = x0 + 0.008f + (x1 - x0 - 0.016f) * (perSide == 1 ? 0.5f : i / (float)(perSide - 1));
                Bolt(m, P(x, y0 + 0.007f, z + t), Vector3.UnitZ, 0.003f);
                Bolt(m, P(x, y1 - 0.007f, z + t), Vector3.UnitZ, 0.003f);
            }
        }

        /// <summary>An oil breather on a top face: hex base, a small domed cap.</summary>
        private static void Breather(Mesh m, Vector3 at)
        {
            m.Current = Steel;
            Hex(m, at, at + Vector3.UnitY * 0.006f, 0.009f);
            Cyl(m, at + Vector3.UnitY * 0.006f, at + Vector3.UnitY * 0.012f, 0.004f, 16);
            Cyl(m, at + Vector3.UnitY * 0.012f, at + Vector3.UnitY * 0.019f, 0.009f, 16);
        }

        private static void Nipple(Mesh m, Vector3 at, Vector3 n)
        {
            m.Current = Brass;
            Hex(m, at, at + n * 0.004f, 0.005f);
            Cyl(m, at + n * 0.004f, at + n * 0.009f, 0.002f, 12);
            Cyl(m, at + n * 0.009f, at + n * 0.012f, 0.003f, 12);
        }

        /// <summary>A cable gland on a face (normal dir): hex body and a domed compression nut.</summary>
        private static void Gland(Mesh m, Vector3 at, Vector3 dir)
        {
            m.Current = Steel;
            Hex(m, at, at + dir * 0.006f, 0.0095f);
            B.Tube(m, at + dir * 0.006f, at + dir * 0.016f, 0.0078f, 16, 0.006f);
        }

        private static void BlankPlug(Mesh m, Vector3 at, Vector3 dir)
        {
            m.Current = Steel;
            Hex(m, at, at + dir * 0.006f, 0.0095f);
            m.Current = Black;
            Cyl(m, at + dir * 0.006f, at + dir * 0.01f, 0.0075f, 16);
        }

        private static void Cable(Mesh m, IList<Vector3> pts, float r)
        {
            m.Current = Black;
            B.Sweep(m, B.Rounded(pts), r, 12);
        }

        /// <summary>A hydraulic port fitting on a face: hex body with the union nut above it.</summary>
        private static void Fitting(Mesh m, Vector3 at, Vector3 dir, float r)
        {
            m.Current = Steel;
            Hex(m, at, at + dir * 0.005f, r * 1.25f);
            Hex(m, at + dir * 0.006f, at + dir * 0.012f, r * 1.05f);
        }

        /// <summary>A rigid steel line: bends of a fixed radius at the corners, no sag.</summary>
        private static void Pipe(Mesh m, IList<Vector3> pts, float r)
        {
            m.Current = Steel;
            B.Sweep(m, Bends(pts, 0.022f), r, 12);
        }

        /// <summary>A rubber hose with a clamp band near each end.</summary>
        private static void Hose(Mesh m, IList<Vector3> pts, float r, bool clamps = true)
        {
            m.Current = Rubber;
            B.Sweep(m, Bends(pts, 0.03f), r, 16);
            if (!clamps) return;
            m.Current = Steel;
            foreach (var (a, b) in new[] { (pts[0], pts[1]), (pts[pts.Count - 1], pts[pts.Count - 2]) })
            {
                var d = Vector3.Normalize(b - a);
                Cyl(m, a + d * 0.004f, a + d * 0.011f, r + 0.0015f, 16);
                OBox(m, a + d * 0.0075f + Vector3.UnitY * (r + 0.004f), Vector3.UnitY, d, Vector3.Cross(Vector3.UnitY, d) == Vector3.Zero ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, d)), 0.004f, 0.0035f, 0.004f);
            }
        }

        private static List<Vector3> Bends(IList<Vector3> pts, float radius)
        {
            var o = new List<Vector3> { pts[0] };
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i - 1], b = pts[i], c = pts[i + 1];
                float la = Vector3.Distance(a, b), lc = Vector3.Distance(b, c);
                var d1 = (b - a) / la; var d2 = (c - b) / lc;
                float t = Math.Min(radius, Math.Min(la * 0.45f, lc * 0.45f));
                Vector3 t1 = b - d1 * t, t2 = b + d2 * t;
                const int n = 10;
                for (int k = 0; k <= n; k++)
                {
                    float s = k / (float)n;
                    o.Add((1 - s) * (1 - s) * t1 + 2 * s * (1 - s) * b + s * s * t2);
                }
            }
            o.Add(pts[pts.Count - 1]);
            return o;
        }

        /// <summary>An elliptical dome on a cylinder end at c, bulging along n (radius r, height h).</summary>
        private static void Dome(Mesh m, Vector3 c, Vector3 n, float r, float h)
        {
            var (u, w) = Basis(n);
            const int rings = 8, segs = 32;
            for (int j = 0; j < rings; j++)
            {
                float p0 = MathF.PI * 0.5f * j / rings, p1 = MathF.PI * 0.5f * (j + 1) / rings;
                for (int i = 0; i < segs; i++)
                {
                    float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                    Vector3 Pt(float t, float p) => c + (u * MathF.Cos(t) + w * MathF.Sin(t)) * (r * MathF.Cos(p)) + n * (h * MathF.Sin(p));
                    Vector3 Nm(float t, float p) => Vector3.Normalize((u * MathF.Cos(t) + w * MathF.Sin(t)) * (MathF.Cos(p) / r) + n * (MathF.Sin(p) / h));
                    m.Quad(Pt(t0, p0), Pt(t1, p0), Pt(t1, p1), Pt(t0, p1), Nm(t0, p0), Nm(t1, p0), Nm(t1, p1), Nm(t0, p1),
                           Vector3.Normalize(Nm(t0, p0) + Nm(t1, p1)));
                }
            }
        }

        /// <summary>A brass data plate on a face (normal n, `right` across it): black field, raised rows, four screws.</summary>
        private static void Plate(Mesh m, Vector3 c, Vector3 n, Vector3 right, float w, float h)
        {
            var up = Vector3.Cross(n, right);
            if (up.Y < 0f) up = -up;
            m.Current = Brass;
            OBox(m, c + n * 0.0006f, n, right, up, 0.0006f, w * 0.5f, h * 0.5f);
            m.Current = Black;
            OBox(m, c + n * 0.00135f, n, right, up, 0.00015f, w * 0.5f - 0.004f, h * 0.5f - 0.004f);
            m.Current = Brass;
            int rows = h > 0.03f ? 4 : 3;
            for (int i = 0; i < rows; i++)
            {
                float y = h * 0.5f - 0.0075f - i * (h - 0.012f) / rows;
                OBox(m, c + n * 0.0017f + up * y + right * (-w * 0.12f), n, right, up, 0.0002f, w * 0.3f, 0.0016f);
                OBox(m, c + n * 0.0017f + up * y + right * (w * 0.27f), n, right, up, 0.0002f, w * 0.14f, 0.0016f);
            }
            foreach (float sx in new[] { -1f, 1f }) foreach (float sy in new[] { -1f, 1f })
                F.Screw(m, c + n * 0.0012f + right * (sx * (w * 0.5f - 0.002f)) + up * (sy * (h * 0.5f - 0.002f)), n, 0.0016f);
        }
    }
}
