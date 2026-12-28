using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using R = ModuleOverhaul.Models.RadiatorModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Intercooler (System.Numerics only): an air-to-air bar-and-plate charge-air cooler, core facing ±z, y up, standing on
    /// y = 0. Charge air runs along x through the core between two tapered fabricated end tanks; each tank narrows to a
    /// flat rectangular bolting pad where the player's own pipe meets it. Thick core (painted black), rails along top and
    /// bottom riveted to the header plates. Resizable like the radiator, so no round fittings (they would stretch);
    /// welds are bevels and fillets carrying the weld finish. Subs as RadiatorModel (0 aluminium, 1 core, 2 weld,
    /// 3 brass, 4 rubber, 5 polished, 6 dark).
    /// </summary>
    internal static class IntercoolerModel
    {
        private const float Cx = 0.25f, Cy0 = 0.024f, Cy1 = 0.226f, Cz = 0.035f;   // core half width, bottom, top, half depth
        private const float Ht = 0.006f, TankLen = 0.085f, PadH = 0.085f, Tz = 0.044f, Hz = Tz + 0.006f;

        internal static Mesh Build()
        {
            var m = new Mesh();
            Raw(m);
            return FcsModel.Centred(m);
        }

        private static Vector3? size;

        internal static Vector3 ModelSize()
        {
            if (size is Vector3 s) return s;
            var m = Build();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            size = hi - lo;
            return size.Value;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        private static void Raw(Mesh m)
        {
            R.CoreSheets(m, -Cx, Cx, Cy0, Cy1, Cz, vertical: false);

            float ty0 = Cy0 - 0.018f, ty1 = Cy1 + 0.018f, ym = (Cy0 + Cy1) * 0.5f;
            float tx0 = Cx + Ht;

            // Header plates, proud of the tanks all round.
            m.Current = R.Alu;
            foreach (float s in new[] { -1f, 1f })
                B.Box(m, P(Math.Min(s * Cx, s * tx0), ty0 - 0.006f, -Hz), P(Math.Max(s * Cx, s * tx0), ty1 + 0.006f, Hz));

            foreach (float s in new[] { -1f, 1f })
            {
                var ax = s * Vector3.UnitX;
                var o = s * tx0 * Vector3.UnitX;
                // Tapered tank: a trapezoid in (outward, y) extruded front to back, its front and back plates welded on.
                var prof = new List<Vector2>
                {
                    new(0f, ty0), new(TankLen, ym - PadH * 0.5f), new(TankLen, ym + PadH * 0.5f), new(0f, ty1),
                };
                R.Tank(m, prof, Vector3.UnitZ, ax, Vector3.UnitY, o, -Tz, Tz);
                foreach (float z in new[] { -1f, 1f })
                {
                    R.Fillet(m, P(s * tx0, ty0, z * Tz), P(s * tx0, ty1, z * Tz), z * Vector3.UnitZ, ax);
                }
                // Bolting pad where the player's pipe meets the tank: a flat plate with four bolts.
                float px = s * (tx0 + TankLen);
                m.Current = R.Alu;
                B.Box(m, P(Math.Min(px, px + s * 0.01f), ym - PadH * 0.5f - 0.014f, -Tz - 0.008f),
                         P(Math.Max(px, px + s * 0.01f), ym + PadH * 0.5f + 0.014f, Tz + 0.008f));
                m.Current = R.Polished;
                foreach (float by in new[] { -1f, 1f })
                    foreach (float bz in new[] { -1f, 1f })
                    {
                        var c = P(px + s * 0.01f, ym + by * (PadH * 0.5f + 0.004f), bz * (Tz - 0.006f));
                        B.Tube(m, c, c + ax * 0.006f, 0.0062f, 6);
                    }
                // Opening of the charge-air duct in the middle of the pad (dark), set in a raised land.
                m.Current = R.Alu;
                B.Box(m, P(Math.Min(px + s * 0.01f, px + s * 0.013f), ym - PadH * 0.5f + 0.006f, -Tz + 0.004f),
                         P(Math.Max(px + s * 0.01f, px + s * 0.013f), ym + PadH * 0.5f - 0.006f, Tz - 0.004f));
                m.Current = R.Hole;
                float hx = px + s * 0.0132f;
                m.Flat(P(hx, ym - PadH * 0.5f + 0.014f, -Tz + 0.012f), P(hx, ym + PadH * 0.5f - 0.014f, -Tz + 0.012f),
                       P(hx, ym + PadH * 0.5f - 0.014f, Tz - 0.012f), P(hx, ym - PadH * 0.5f + 0.014f, Tz - 0.012f), ax);
            }

            // Rails along the top and bottom of the core, riveted to the headers.
            m.Current = R.Alu;
            foreach (var (y0, y1) in new[] { (Cy0 - 0.018f, Cy0), (Cy1, Cy1 + 0.018f) })
            {
                B.Box(m, P(-Cx, y0, -Cz - 0.003f), P(Cx, y1, -Cz));
                B.Box(m, P(-Cx, y0, Cz), P(Cx, y1, Cz + 0.003f));
                B.Box(m, P(-Cx, y0 < Cy0 ? y0 : y1 - 0.003f, -Cz - 0.003f), P(Cx, y0 < Cy0 ? y0 + 0.003f : y1, Cz + 0.003f));
                foreach (float x in new[] { -Cx + 0.03f, -0.08f, 0.08f, Cx - 0.03f })
                    foreach (float z in new[] { -Cz - 0.003f, Cz + 0.003f })
                        R.Rivet(m, P(x, (y0 + y1) * 0.5f, z), z < 0 ? -Vector3.UnitZ : Vector3.UnitZ);
            }
        }
    }
}
