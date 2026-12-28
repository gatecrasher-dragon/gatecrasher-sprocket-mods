using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// ERA tiles (System.Numerics only: compiled into the plugin and into Prerender). Steel containers bolted to the
    /// armour, painted in the vehicle's paint, camouflage, condition and grime. The tile's outer face is +y; x is its
    /// length, z its width; origin at the bottom centre; each built to its part size exactly.
    /// Kontakt-1: a pressed box on two mounting rails, a lid lapped over it with six bolts and two pressed ribs.
    /// Kontakt-5: a heavy block: a thick cover plate chamfered at the front, four large bolts sunk in counterbores,
    /// side flanges bolted down.
    /// Blazer: a flat box whose lid is a recessed panel, a central bolt with a washer, a bolt at each corner.
    /// Custom: a plain container, lid and four corner bolts (stretches with the part).
    /// Sub 0 painted steel, 1 dark (seams and recesses), 7 painted weld seam (texture only: welds are never bead geometry).
    /// </summary>
    internal static class EraModel
    {
        internal const int Paint = 0, Dark = 1, WeldSeam = 7;   // 7: a painted welded seam (weld strip uv)

        internal static Mesh Build(EraKind k) => k switch
        {
            EraKind.Kontakt1 => EraKit.Kontakt1(2, EraState.Intact),
            EraKind.Kontakt5 => EraKit.Kontakt5(0.30f, 0.16f, true, EraState.Intact),
            EraKind.Blazer => EraKit.Blazer(0.20f, 0.20f, true, EraState.Intact),
            _ => Plain(0.25f, 0.06f, 0.15f),
        };

        internal enum EraKind { Kontakt1, Kontakt5, Blazer, Custom }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        private static void Box(Mesh m, int sub, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            m.Current = sub;
            B.Box(m, P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)));
        }

        /// <summary>A hex bolt standing on y: a washer, the hex head, a dark slot of thread end on top.</summary>
        internal static void Bolt(Mesh m, float x, float z, float y, float r, bool washer = true)
        {
            m.Current = Paint;
            var c = new Vector2(x, z);
            float y0 = y;
            if (washer)
            {
                B.YCylinder(m, c, r * 1.45f, r * 1.45f, y, y + r * 0.18f, 24);
                B.YDisc(m, c, r, r * 1.45f, y + r * 0.18f, 24);
                y0 += r * 0.18f;
            }
            B.YCylinder(m, c, r, r, y0, y0 + r * 0.65f, 6);
            B.YDisc(m, c, r * 0.45f, r, y0 + r * 0.65f, 6);
            // The bolt's end, cut flush in the head.
            B.YCylinder(m, c, r * 0.45f, r * 0.45f, y0 + r * 0.65f, y0 + r * 0.72f, 16);
            B.YDisc(m, c, 0f, r * 0.45f, y0 + r * 0.72f, 16);
        }

        /// <summary>A bolt sunk in a counterbore: a dark ring round it on the face at y, the head inside.</summary>
        private static void SunkBolt(Mesh m, float x, float z, float y, float r)
        {
            var c = new Vector2(x, z);
            m.Current = Dark;
            B.YDisc(m, c, r * 1.05f, r * 1.6f, y + 0.0003f, 24);
            m.Current = Paint;
            B.YCylinder(m, c, r * 1.6f, r * 1.6f, y, y + 0.0025f, 24);
            B.YDisc(m, c, r * 1.6f, r * 1.9f, y + 0.0025f, 24);
            B.YCylinder(m, c, r * 1.9f, r * 1.9f, y - 0.001f, y + 0.0025f, 24);
            B.YCylinder(m, c, r, r, y + 0.0003f, y + 0.0003f + r * 0.6f, 6);
            B.YDisc(m, c, 0f, r, y + 0.0003f + r * 0.6f, 6);
        }

        /// <summary>A drain or vent hole on a vertical face at x (facing sx): a dark recess with a pressed rim.</summary>
        private static void SideHole(Mesh m, float x, float sx, float y, float z, float r)
        {
            var rot = System.Numerics.Matrix4x4.CreateRotationZ(-sx * MathF.PI * 0.5f);
            var part = new Mesh();
            part.Current = Dark; B.YDisc(part, Vector2.Zero, 0f, r, 0.0002f, 20);
            part.Current = Paint; B.YCylinder(part, Vector2.Zero, r, r, 0f, 0.0012f, 20); B.YDisc(part, Vector2.Zero, r, r * 1.5f, 0.0012f, 20); B.YCylinder(part, Vector2.Zero, r * 1.5f, r * 1.5f, 0f, 0.0012f, 20);
            PanelKit.AppendTurned(m, part, rot, P(x - sx * 0.0012f, y, z)); // the rim sits flush with the face
        }

        // ------------------------------------------------------------------ Custom

        private static Mesh Plain(float L, float H, float W)
        {
            var m = new Mesh();
            float x0 = -L * 0.5f, x1 = L * 0.5f, z0 = -W * 0.5f, z1 = W * 0.5f;
            const float lid = 0.006f, boltR = 0.0042f;
            float yLid = H - (boltR * 0.18f + boltR * 0.72f);
            // The body: four flat sides, each vertical corner a bevel that is the welded seam (weld texture, no bead geometry).
            {
                const float cb = 0.004f, k = RadiatorModel.WeldScale, ww = RadiatorModel.WeldW;
                float bx0 = x0 + 0.002f, bx1 = x1 - 0.002f, bz0 = z0 + 0.002f, bz1 = z1 - 0.002f, yb = yLid - lid;
                Vector2[] oc = { new(bx0 + cb, bz0), new(bx1 - cb, bz0), new(bx1, bz0 + cb), new(bx1, bz1 - cb), new(bx1 - cb, bz1), new(bx0 + cb, bz1), new(bx0, bz1 - cb), new(bx0, bz0 + cb) };
                for (int i = 0; i < 8; i++)
                {
                    Vector2 p = oc[i], q = oc[(i + 1) % 8], e = q - p;
                    var o = Vector3.Normalize(new Vector3(e.Y, 0f, -e.X));
                    if (Vector3.Dot(o, new Vector3(p.X + q.X, 0f, p.Y + q.Y)) < 0f) o = -o;
                    if (i % 2 == 0) { m.Current = Paint; m.Flat(P(p.X, 0f, p.Y), P(q.X, 0f, q.Y), P(q.X, yb, q.Y), P(p.X, yb, p.Y), o); }
                    else
                    {
                        m.Current = WeldSeam;
                        m.Quad(P(p.X, 0f, p.Y), P(q.X, 0f, q.Y), P(q.X, yb, q.Y), P(p.X, yb, p.Y), o, o, o, o, o,
                            new[] { new Vector2(0f, 0f), new Vector2(0f, ww) * k, new Vector2(yb, ww) * k, new Vector2(yb, 0f) * k });
                    }
                }
            }
            Box(m, Dark, x0 + 0.0015f, yLid - lid - 0.0015f, z0 + 0.0015f, x1 - 0.0015f, yLid - lid, z1 - 0.0015f);
            Box(m, Paint, x0, yLid - lid, z0, x1, yLid, z1);
            foreach (float x in new[] { x0 + 0.012f, x1 - 0.012f })
                foreach (float z in new[] { z0 + 0.012f, z1 - 0.012f })
                    Bolt(m, x, z, yLid, boltR);
            return m;
        }
    }
}
