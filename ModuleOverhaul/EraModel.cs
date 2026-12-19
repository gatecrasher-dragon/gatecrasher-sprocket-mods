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
    /// Sub 0 painted steel, 1 dark (seams and recesses).
    /// </summary>
    internal static class EraModel
    {
        internal const int Paint = 0, Dark = 1;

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

        /// <summary>A weld bead from a to b: a rippled round bead (cones alternating thick and thin every 3.5 mm).</summary>
        private static void Weld(Mesh m, Vector3 a, Vector3 b, float r = 0.0017f)
        {
            m.Current = Paint;
            float len = Vector3.Distance(a, b);
            int steps = Math.Max(2, (int)(len / 0.0035f));
            for (int i = 0; i < steps; i++)
            {
                var p0 = Vector3.Lerp(a, b, i / (float)steps); var p1 = Vector3.Lerp(a, b, (i + 1) / (float)steps);
                B.Tube(m, p0, p1, i % 2 == 0 ? r * 0.8f : r * 1.15f, 8, i % 2 == 0 ? r * 1.15f : r * 0.8f);
            }
        }

        /// <summary>Weld beads round a box's four vertical corners.</summary>
        private static void CornerWelds(Mesh m, float x0, float z0, float x1, float z1, float y0, float y1)
        {
            foreach (float x in new[] { x0, x1 }) foreach (float z in new[] { z0, z1 }) Weld(m, P(x, y0, z), P(x, y1, z));
        }

        /// <summary>A lifting loop: round bar bent into a U standing on y at (x, z), across x.</summary>
        private static void Loop(Mesh m, float x, float z, float y, float w, float h, float r)
        {
            m.Current = Paint;
            var path = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i <= 16; i++)
            {
                float t = MathF.PI * i / 16f;
                path.Add(P(x - MathF.Cos(t) * w * 0.5f, y + MathF.Sin(t) * h, z));
            }
            path.Insert(0, P(x - w * 0.5f, y - r, z)); path.Add(P(x + w * 0.5f, y - r, z));
            B.Sweep(m, path, r, 12);
            Weld(m, P(x - w * 0.5f - r, y, z - r * 1.4f), P(x - w * 0.5f - r, y, z + r * 1.4f), r * 0.55f);
            Weld(m, P(x + w * 0.5f + r, y, z - r * 1.4f), P(x + w * 0.5f + r, y, z + r * 1.4f), r * 0.55f);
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

        // ------------------------------------------------------------------ Kontakt-1

        private static Mesh Kontakt1(float L, float H, float W)
        {
            var m = new Mesh();
            float x0 = -L * 0.5f, x1 = L * 0.5f, z0 = -W * 0.5f, z1 = W * 0.5f;
            const float rail = 0.008f, lap = 0.004f, lid = 0.006f, boltR = 0.0045f;
            float boltTop = boltR * 0.18f + boltR * 0.72f;
            float yLid = H - boltTop, yBody = yLid - lid;
            // Mounting rails across the width, with bolted tabs either side.
            foreach (float x in new[] { x0 + 0.04f, x1 - 0.04f })
            {
                Box(m, Paint, x - 0.012f, 0f, z0 - 0f, x + 0.012f, rail, z1);
            }
            // Body, inset under the lid's lap.
            Box(m, Paint, x0 + lap, rail, z0 + lap, x1 - lap, yBody, z1 - lap);
            // Welded seam along the body's bottom edge.
            Box(m, Dark, x0 + lap - 0.0005f, rail, z0 + lap - 0.0005f, x1 - lap + 0.0005f, rail + 0.0015f, z1 - lap + 0.0005f);
            // Lid lapped over the body, its skirt down the sides.
            Box(m, Paint, x0, yBody, z0, x1, yLid, z1);
            Box(m, Paint, x0, yBody - 0.01f, z0, x0 + 0.0015f, yBody, z1);
            Box(m, Paint, x1 - 0.0015f, yBody - 0.01f, z0, x1, yBody, z1);
            Box(m, Paint, x0, yBody - 0.01f, z0, x1, yBody, z0 + 0.0015f);
            Box(m, Paint, x0, yBody - 0.01f, z1 - 0.0015f, x1, yBody, z1);
            // Two pressed stiffening panels in the lid.
            m.Current = Paint;
            FcsModel.Emboss(m, x0 + 0.03f, -0.012f, z0 + 0.02f, z1 - 0.02f, yLid, 0.0022f, 0.004f);
            m.Current = Paint;
            FcsModel.Emboss(m, 0.012f, x1 - 0.03f, z0 + 0.02f, z1 - 0.02f, yLid, 0.0022f, 0.004f);
            // Welded corners, rails welded to the body, drain holes in the ends.
            CornerWelds(m, x0 + lap, z0 + lap, x1 - lap, z1 - lap, rail, yBody - 0.011f);
            foreach (float x in new[] { x0 + 0.04f, x1 - 0.04f })
                foreach (float s in new[] { -1f, 1f })
                    Weld(m, P(x + s * 0.012f, rail, z0 + lap + 0.004f), P(x + s * 0.012f, rail, z1 - lap - 0.004f), 0.0014f);
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { -0.03f, 0.03f })
                    SideHole(m, s * (L * 0.5f - lap), s, rail + 0.012f, z, 0.0035f);
            // Six bolts along the long edges.
            foreach (float z in new[] { z0 + 0.009f, z1 - 0.009f })
                foreach (float x in new[] { x0 + 0.014f, 0f, x1 - 0.014f })
                    Bolt(m, x, z, yLid, boltR);
            return m;
        }

        // ------------------------------------------------------------------ Kontakt-5

        private static Mesh Kontakt5(float L, float H, float W)
        {
            var m = new Mesh();
            float x0 = -L * 0.5f, x1 = L * 0.5f, z0 = -W * 0.5f, z1 = W * 0.5f;
            const float flange = 0.016f, flangeT = 0.008f, cover = 0.016f, chamfer = 0.03f;
            float yTop = H - 0.0195f, yCover = yTop - cover; // the lifting loops stand 16 mm above the cover
            float bx0 = x0 + flange, bx1 = x1 - flange;
            // Side flanges along the length's ends, bolted down.
            foreach (float s in new[] { -1f, 1f })
            {
                float fx0 = s < 0 ? x0 : bx1, fx1 = s < 0 ? bx0 : x1;
                Box(m, Paint, fx0, 0f, z0 + 0.01f, fx1, flangeT, z1 - 0.01f);
                foreach (float z in new[] { z0 + 0.04f, z1 - 0.04f })
                    Bolt(m, (fx0 + fx1) * 0.5f, z, flangeT, 0.0045f);
                // Gussets from the flange up the body.
                foreach (float z in new[] { z0 + 0.075f, z1 - 0.075f })
                {
                    m.Current = Paint;
                    float gx = s < 0 ? bx0 : bx1, gx2 = gx + (s < 0 ? -flange + 0.003f : flange - 0.003f);
                    var a = P(gx, flangeT, z); var b = P(gx2, flangeT, z); var c = P(gx, yCover - 0.01f, z);
                    foreach (float dz in new[] { -0.003f, 0.003f })
                    {
                        var o = new Vector3(0f, 0f, dz);
                        var nz = new Vector3(0, 0, Math.Sign(dz));
                        m.Tri(a + o, b + o, c + o, nz, nz, nz, nz);
                    }
                    var n = Vector3.Normalize(new Vector3(s * (yCover - 0.01f - flangeT), MathF.Abs(gx2 - gx), 0f));
                    m.Flat(b + new Vector3(0, 0, -0.003f), c + new Vector3(0, 0, -0.003f), c + new Vector3(0, 0, 0.003f), b + new Vector3(0, 0, 0.003f), n);
                }
            }
            // Body.
            Box(m, Paint, bx0, 0f, z0, bx1, yCover, z1);
            Box(m, Dark, bx0 - 0.0004f, yCover - 0.0015f, z0 - 0.0004f, bx1 + 0.0004f, yCover, z1 + 0.0004f);
            // Cover plate, its front (+z) top edge chamfered.
            {
                m.Current = Paint;
                float cz1 = z1, cz0 = z0;
                var prof = new[] { new Vector2(cz0, yCover), new Vector2(cz1, yCover), new Vector2(cz1, yTop - chamfer * 0.5f), new Vector2(cz1 - chamfer, yTop), new Vector2(cz0, yTop) };
                PanelKit.PrismX(m, Paint, prof, bx0, bx1);
            }
            // Four large bolts in counterbores.
            foreach (float x in new[] { bx0 + 0.035f, bx1 - 0.035f })
                foreach (float z in new[] { z0 + 0.035f, z1 - chamfer - 0.025f })
                    SunkBolt(m, x, z, yTop, 0.0085f);
            // Cover welded to the body along both long sides; welded body corners; lifting loops on the rear.
            Weld(m, P(bx0, yCover, z0), P(bx1, yCover, z0), 0.0022f);
            Weld(m, P(bx0, yCover, z1), P(bx1, yCover, z1), 0.0022f);
            CornerWelds(m, bx0, z0, bx1, z1, flangeT, yCover - 0.002f);
            foreach (float s in new[] { -1f, 1f }) Weld(m, P(s < 0 ? bx0 : bx1, flangeT, z0 + 0.01f), P(s < 0 ? bx0 : bx1, flangeT, z1 - 0.01f), 0.002f);
            Loop(m, -0.05f, z0 + 0.018f, yTop, 0.03f, 0.016f, 0.0032f);
            Loop(m, 0.05f, z0 + 0.018f, yTop, 0.03f, 0.016f, 0.0032f);
            foreach (float s in new[] { -1f, 1f }) SideHole(m, s < 0 ? bx0 : bx1, s, flangeT + 0.02f, 0f, 0.004f);
            return m;
        }

        // ------------------------------------------------------------------ Blazer

        private static Mesh Blazer(float L, float H, float W)
        {
            var m = new Mesh();
            float x0 = -L * 0.5f, x1 = L * 0.5f, z0 = -W * 0.5f, z1 = W * 0.5f;
            const float rim = 0.014f, recess = 0.004f, boltR = 0.0042f;
            float boltTop = boltR * 0.18f + boltR * 0.72f;
            float yTop = H - boltTop - 0.004f;
            // Body with a dark seam where the lid meets it.
            Box(m, Paint, x0, 0f, z0, x1, yTop - 0.008f, z1);
            Box(m, Dark, x0 - 0.0004f, yTop - 0.0095f, z0 - 0.0004f, x1 + 0.0004f, yTop - 0.008f, z1 + 0.0004f);
            // Lid: a rim round a recessed panel, the step chamfered.
            Box(m, Paint, x0, yTop - 0.008f, z0, x1, yTop - recess, z1);
            Box(m, Paint, x0, yTop - recess, z0, x1, yTop, z0 + rim);
            Box(m, Paint, x0, yTop - recess, z1 - rim, x1, yTop, z1);
            Box(m, Paint, x0, yTop - recess, z0 + rim, x0 + rim, yTop, z1 - rim);
            Box(m, Paint, x1 - rim, yTop - recess, z0 + rim, x1, yTop, z1 - rim);
            // Centre bolt with a large square washer plate.
            Box(m, Paint, -0.016f, yTop - recess, -0.016f, 0.016f, yTop - recess + 0.003f, 0.016f);
            Bolt(m, 0f, 0f, yTop - recess + 0.003f, 0.0065f);
            // A bolt in each corner of the rim.
            foreach (float x in new[] { x0 + rim * 0.5f, x1 - rim * 0.5f })
                foreach (float z in new[] { z0 + rim * 0.5f, z1 - rim * 0.5f })
                    Bolt(m, x, z, yTop, boltR, false);
            CornerWelds(m, x0, z0, x1, z1, 0f, yTop - 0.0095f);
            foreach (float s in new[] { -1f, 1f }) { SideHole(m, s * L * 0.5f, s, 0.018f, -0.035f, 0.0035f); SideHole(m, s * L * 0.5f, s, 0.018f, 0.035f, 0.0035f); }
            // Mounting feet under the ends.
            foreach (float x in new[] { x0 + 0.02f, x1 - 0.02f })
                Box(m, Dark, x - 0.01f, -0.0f, z0 + 0.01f, x + 0.01f, 0.0008f, z1 - 0.01f);
            return m;
        }

        // ------------------------------------------------------------------ Custom

        private static Mesh Plain(float L, float H, float W)
        {
            var m = new Mesh();
            float x0 = -L * 0.5f, x1 = L * 0.5f, z0 = -W * 0.5f, z1 = W * 0.5f;
            const float lid = 0.006f, boltR = 0.0042f;
            float yLid = H - (boltR * 0.18f + boltR * 0.72f);
            Box(m, Paint, x0 + 0.002f, 0f, z0 + 0.002f, x1 - 0.002f, yLid - lid, z1 - 0.002f);
            Box(m, Dark, x0 + 0.0015f, yLid - lid - 0.0015f, z0 + 0.0015f, x1 - 0.0015f, yLid - lid, z1 - 0.0015f);
            Box(m, Paint, x0, yLid - lid, z0, x1, yLid, z1);
            CornerWelds(m, x0 + 0.002f, z0 + 0.002f, x1 - 0.002f, z1 - 0.002f, 0f, yLid - lid - 0.0015f);
            foreach (float x in new[] { x0 + 0.012f, x1 - 0.012f })
                foreach (float z in new[] { z0 + 0.012f, z1 - 0.012f })
                    Bolt(m, x, z, yLid, boltR);
            return m;
        }
    }
}
