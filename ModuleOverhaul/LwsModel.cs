using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Laser warning sensor mast (System.Numerics only: compiled into the plugin and into Prerender), after the user's
    /// reference photo: a webbed foot flange, a body with a bolted cover and a ring of vent slots, a neck flaring into a
    /// wide collar, an open ring of posts round the sensor core, a domed lid and a glass dome on top.
    /// y up (the part is placed with its up on the surface normal), metres. Subs as PanelKit.
    /// </summary>
    internal static class LwsModel
    {
        internal const float FlangeR = 0.062f, FlangeH = 0.010f, BodyR = 0.036f, BandR = 0.039f,
            Vent0 = 0.128f, Vent1 = 0.166f, NeckTop = 0.236f, NeckR = BodyR /* user: the tube is one thickness all the way up */, CollarR = 0.062f, CollarTop = 0.274f,
            GapTop = 0.314f, LidR = 0.062f, CapR = 0.034f, CapTop = 0.364f, DomeR = 0.024f;
        private const int Segs = 32;

        internal static Mesh Build()
        {
            var m = new Mesh();
            m.Current = Body;
            // Foot flange.
            B.YDisc(m, Vector2.Zero, 0f, FlangeR, 0f, Segs);
            B.YCylinder(m, Vector2.Zero, FlangeR, FlangeR, 0f, FlangeH - 0.003f, Segs);
            B.YCylinder(m, Vector2.Zero, FlangeR, FlangeR - 0.003f, FlangeH - 0.003f, FlangeH, Segs);
            B.YDisc(m, Vector2.Zero, BodyR, FlangeR - 0.003f, FlangeH, Segs);
            // Body, with a band below and above the vent ring.
            B.YCylinder(m, Vector2.Zero, BodyR, BodyR, FlangeH, Vent0 - 0.008f, Segs);
            Band(m, Vent0 - 0.008f, Vent0);
            B.YCylinder(m, Vector2.Zero, BodyR, BodyR, Vent0, Vent1, Segs);
            Band(m, Vent1, Vent1 + 0.008f);
            // Neck, tapering a little, then flaring out into the collar.
            B.YCylinder(m, Vector2.Zero, BodyR, NeckR, Vent1 + 0.008f, NeckTop, Segs);
            B.YCylinder(m, Vector2.Zero, NeckR, CollarR, NeckTop, CollarTop - 0.012f, Segs);
            B.YCylinder(m, Vector2.Zero, CollarR, CollarR, CollarTop - 0.012f, CollarTop - 0.003f, Segs);
            B.YCylinder(m, Vector2.Zero, CollarR, CollarR - 0.003f, CollarTop - 0.003f, CollarTop, Segs);
            B.YDisc(m, Vector2.Zero, 0f, CollarR - 0.003f, CollarTop, Segs);
            // Lid over the gap: a rim, a domed top and the cap that carries the glass dome.
            B.YDisc(m, Vector2.Zero, 0f, LidR - 0.003f, GapTop, Segs);
            FlipLast(m, Segs * 3);   // seen from below
            B.YCylinder(m, Vector2.Zero, LidR - 0.003f, LidR, GapTop, GapTop + 0.003f, Segs);
            B.YCylinder(m, Vector2.Zero, LidR, LidR, GapTop + 0.003f, GapTop + 0.012f, Segs);
            B.YCylinder(m, Vector2.Zero, LidR, LidR - 0.010f, GapTop + 0.012f, GapTop + 0.020f, Segs);
            B.YCylinder(m, Vector2.Zero, LidR - 0.010f, CapR, GapTop + 0.020f, GapTop + 0.030f, Segs);
            B.YCylinder(m, Vector2.Zero, CapR, CapR, GapTop + 0.030f, CapTop, Segs);
            B.YDisc(m, Vector2.Zero, DomeR, CapR, CapTop, Segs);

            // Webs from the flange up the body, bolts between them.
            for (int i = 0; i < 6; i++)
            {
                float a = i * MathF.PI / 3f;
                Web(m, a);
                m.Current = Steel;
                float b = a + MathF.PI / 6f;
                var c = new Vector2(MathF.Cos(b), MathF.Sin(b)) * (FlangeR - 0.012f);
                B.YCylinder(m, c, 0.005f, 0.005f, FlangeH, FlangeH + 0.004f, 6);
                B.YDisc(m, c, 0f, 0.005f, FlangeH + 0.004f, 6);
                m.Current = Body;
            }

            // Posts round the gap, and lugs on the lid rim above every other one.
            for (int i = 0; i < 6; i++)
            {
                float a = i * MathF.PI / 3f + MathF.PI / 6f;
                var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                B.YCylinder(m, d * (CollarR - 0.012f), 0.004f, 0.004f, CollarTop, GapTop, 10);
                if ((i & 1) == 0)
                {
                    var c = d * (LidR - 0.016f);
                    B.YCylinder(m, c, 0.006f, 0.005f, GapTop + 0.014f, GapTop + 0.026f, 10);
                    B.YDisc(m, c, 0f, 0.005f, GapTop + 0.026f, 10);
                }
            }

            // Sensor core in the gap: a dark glass drum between two short seats.
            B.YCylinder(m, Vector2.Zero, 0.026f, 0.026f, CollarTop, CollarTop + 0.005f, Segs);
            B.YCylinder(m, Vector2.Zero, 0.026f, 0.026f, GapTop - 0.005f, GapTop, Segs);
            m.Current = Glass;
            B.YCylinder(m, Vector2.Zero, 0.023f, 0.023f, CollarTop + 0.005f, GapTop - 0.005f, Segs);

            // Vent slots.
            m.Current = Dark;
            for (int i = 0; i < 18; i++)
            {
                float a = i * MathF.PI * 2f / 18f + 0.1f;
                Vector3 n = new(MathF.Cos(a), 0f, MathF.Sin(a)), u = new(-n.Z, 0f, n.X);
                Vector3 c = n * (BodyR + 0.0004f);
                const float w = 0.0028f;
                m.Flat(c - u * w + Y(Vent0 + 0.006f), c + u * w + Y(Vent0 + 0.006f), c + u * w + Y(Vent1 - 0.006f), c - u * w + Y(Vent1 - 0.006f), n);
            }

            // Bolted cover on the body (+z) and a brass fitting beside it.
            {
                const float x0 = -0.019f, x1 = 0.019f, y0 = 0.040f, y1 = 0.092f, z0 = 0.028f, z1 = 0.0385f;
                Vector3 V(float x, float y, float z) => new(x, y, z);
                m.Current = Body;
                m.Flat(V(x0, y0, z1), V(x1, y0, z1), V(x1, y1, z1), V(x0, y1, z1), Vector3.UnitZ);
                m.Flat(V(x0, y0, z0), V(x0, y0, z1), V(x0, y1, z1), V(x0, y1, z0), -Vector3.UnitX);
                m.Flat(V(x1, y0, z0), V(x1, y0, z1), V(x1, y1, z1), V(x1, y1, z0), Vector3.UnitX);
                m.Flat(V(x0, y1, z0), V(x1, y1, z0), V(x1, y1, z1), V(x0, y1, z1), Vector3.UnitY);
                m.Flat(V(x0, y0, z0), V(x1, y0, z0), V(x1, y0, z1), V(x0, y0, z1), -Vector3.UnitY);
            }
            foreach (float x in new[] { -0.015f, 0.015f })
                foreach (float y in new[] { 0.045f, 0.087f })
                {
                    TurboModel.Cyl(m, Steel, new Vector3(x, y, 0.0385f), new Vector3(x, y, 0.0405f), 0.0028f, 0.0028f, false, 8);
                    TurboModel.Ring(m, Steel, new Vector3(x, y, 0.0405f), Vector3.UnitZ, 0f, 0.0028f, 8);
                }
            {
                Vector3 n = Vector3.Normalize(new Vector3(-0.8f, 0f, 0.6f)), c = new(0f, 0.052f, 0f);
                TurboModel.Cyl(m, Brass, c + n * (BodyR - 0.002f), c + n * (BodyR + 0.008f), 0.006f, 0.006f, false, 6);
                TurboModel.Cyl(m, Brass, c + n * (BodyR + 0.008f), c + n * (BodyR + 0.014f), 0.0035f, 0.0035f, false, 10);
                TurboModel.Ring(m, Brass, c + n * (BodyR + 0.008f), n, 0.0035f, 0.006f, 6);
                TurboModel.Ring(m, Brass, c + n * (BodyR + 0.014f), n, 0f, 0.0035f, 10);
            }

            // Glass dome on a steel seat, a small lens housing inside it, and a stub on the cap.
            m.Current = Steel;
            B.YCylinder(m, Vector2.Zero, DomeR + 0.002f, DomeR + 0.002f, CapTop, CapTop + 0.004f, Segs);
            B.YDisc(m, Vector2.Zero, DomeR, DomeR + 0.002f, CapTop + 0.004f, Segs);
            m.Current = Glass;
            const int rings = 6;
            for (int k = 0; k < rings; k++)
            {
                float a0 = k * MathF.PI * 0.5f / rings, a1 = (k + 1) * MathF.PI * 0.5f / rings;
                B.YCylinder(m, Vector2.Zero, DomeR * MathF.Cos(a0), Math.Max(0.0005f, DomeR * MathF.Cos(a1)),
                    CapTop + 0.004f + DomeR * 0.85f * MathF.Sin(a0), CapTop + 0.004f + DomeR * 0.85f * MathF.Sin(a1), Segs);
            }
            m.Current = Black;
            var stub = new Vector2(0.021f, -0.021f);
            B.YCylinder(m, stub, 0.004f, 0.003f, CapTop, CapTop + 0.012f, 10);
            B.YDisc(m, stub, 0f, 0.003f, CapTop + 0.012f, 10);
            return FcsModel.Centred(m);
        }

        // ---- Box variant: a small sensor head looking along +z (120 degree view). No bracket: the player builds it. ----

        internal const float BoxHalf = 0.044f, BoxDepth = 0.034f;

        /// <summary>After the user's reference photo, without its outer casing (user: too bulky): a shallow square body,
        /// a screwed bezel standing on its face and a painted plate with four sensor apertures (one round lens, three
        /// square, one of them blue).</summary>
        internal static Mesh BuildBox()
        {
            var m = new Mesh();
            const float h = BoxHalf, face = BoxDepth - 0.004f, bez0 = 0.036f, bez1 = 0.030f,
                bezTop = BoxDepth, plate = face - 0.001f, bev = 0.002f;
            Vector3 X = Vector3.UnitX, Yv = Vector3.UnitY, Z = Vector3.UnitZ;
            m.Current = Body;
            // Body: back, four sides, a small bevel round the face.
            m.Flat(V(-h, -h, 0f), V(h, -h, 0f), V(h, h, 0f), V(-h, h, 0f), -Z);
            m.Flat(V(-h, -h, 0f), V(-h, -h, face - bev), V(-h, h, face - bev), V(-h, h, 0f), -X);
            m.Flat(V(h, -h, 0f), V(h, -h, face - bev), V(h, h, face - bev), V(h, h, 0f), X);
            m.Flat(V(-h, -h, 0f), V(h, -h, 0f), V(h, -h, face - bev), V(-h, -h, face - bev), -Yv);
            m.Flat(V(-h, h, 0f), V(h, h, 0f), V(h, h, face - bev), V(-h, h, face - bev), Yv);
            float hb = h - bev;
            m.Flat(V(-h, -h, face - bev), V(-hb, -hb, face), V(-hb, hb, face), V(-h, h, face - bev), Vector3.Normalize(Z - X));
            m.Flat(V(h, -h, face - bev), V(hb, -hb, face), V(hb, hb, face), V(h, h, face - bev), Vector3.Normalize(Z + X));
            m.Flat(V(-h, -h, face - bev), V(h, -h, face - bev), V(hb, -hb, face), V(-hb, -hb, face), Vector3.Normalize(Z - Yv));
            m.Flat(V(-h, h, face - bev), V(h, h, face - bev), V(hb, hb, face), V(-hb, hb, face), Vector3.Normalize(Z + Yv));
            // Face round the bezel, the bezel, and the plate set back inside it.
            FrameZ(m, hb, bez0, face);
            WallsZ(m, bez0, face, bezTop, true);
            FrameZ(m, bez0, bez1, bezTop);
            WallsZ(m, bez1, plate, bezTop, false);
            m.Flat(V(-bez1, -bez1, plate), V(bez1, -bez1, plate), V(bez1, bez1, plate), V(-bez1, bez1, plate), Z);

            // Screws: slotted heads on the face, small ones on the bezel.
            foreach (var p in Round(0.0388f)) Head(m, p, face, 0.0024f, 0.0015f);
            foreach (var p in Round(0.033f)) Head(m, p, bezTop, 0.0016f, 0.0008f);
            // Apertures on the plate.
            float z = plate + 0.0004f;
            TurboModel.Ring(m, Glass, V(-0.014f, 0.013f, z), Z, 0f, 0.011f, 24);
            Square(m, Black, 0.014f, 0.013f, 0.0085f, z);
            Square(m, Black, -0.014f, -0.014f, 0.0085f, z);
            Square(m, Black, 0.014f, -0.014f, 0.0085f, z);
            Square(m, Screen, 0.014f, -0.014f, 0.0055f, z + 0.0003f);
            foreach (var p in new[] { new Vector2(-0.0265f, 0.021f), new Vector2(0.003f, 0.019f), new Vector2(-0.014f, -0.003f), new Vector2(0.014f, -0.003f) })
                TurboModel.Ring(m, Brass, V(p.X, p.Y, z), Z, 0f, 0.0016f, 8);
            return FcsModel.Centred(m);
        }

        internal static Vector3 BoxSize() => new(BoxHalf * 2f, BoxHalf * 2f, BoxDepth);

        private static Vector3 V(float x, float y, float z) => new(x, y, z);

        private static Vector2[] Round(float r) => new[]
        {
            new Vector2(-r, -r), new Vector2(0f, -r), new Vector2(r, -r), new Vector2(r, 0f),
            new Vector2(r, r), new Vector2(0f, r), new Vector2(-r, r), new Vector2(-r, 0f),
        };

        private static void Head(Mesh m, Vector2 p, float z, float r, float rise)
        {
            TurboModel.Cyl(m, Steel, V(p.X, p.Y, z), V(p.X, p.Y, z + rise), r, r, false, 10);
            TurboModel.Ring(m, Steel, V(p.X, p.Y, z + rise), Vector3.UnitZ, 0f, r, 10);
            m.Current = Dark;   // the slot
            float s = r * 0.85f, w = r * 0.16f, zz = z + rise + 0.0002f;
            m.Flat(V(p.X - s, p.Y - w, zz), V(p.X + s, p.Y - w, zz), V(p.X + s, p.Y + w, zz), V(p.X - s, p.Y + w, zz), Vector3.UnitZ);
            m.Current = Body;
        }

        private static void Square(Mesh m, int sub, float x, float y, float half, float z)
        {
            m.Current = sub;
            m.Flat(V(x - half, y - half, z), V(x + half, y - half, z), V(x + half, y + half, z), V(x - half, y + half, z), Vector3.UnitZ);
            m.Current = Body;
        }

        /// <summary>A square frame facing +z at z: between half-widths outer and inner.</summary>
        private static void FrameZ(Mesh m, float outer, float inner, float z)
        {
            Vector3 n = Vector3.UnitZ;
            m.Flat(V(-outer, -outer, z), V(outer, -outer, z), V(inner, -inner, z), V(-inner, -inner, z), n);
            m.Flat(V(-outer, outer, z), V(outer, outer, z), V(inner, inner, z), V(-inner, inner, z), n);
            m.Flat(V(-outer, -outer, z), V(-inner, -inner, z), V(-inner, inner, z), V(-outer, outer, z), n);
            m.Flat(V(outer, -outer, z), V(inner, -inner, z), V(inner, inner, z), V(outer, outer, z), n);
        }

        /// <summary>The four walls of a square of half-width r between z0 and z1, facing out of it or into it.</summary>
        private static void WallsZ(Mesh m, float r, float z0, float z1, bool outward)
        {
            float s = outward ? 1f : -1f;
            m.Flat(V(-r, -r, z0), V(-r, -r, z1), V(-r, r, z1), V(-r, r, z0), -Vector3.UnitX * s);
            m.Flat(V(r, -r, z0), V(r, -r, z1), V(r, r, z1), V(r, r, z0), Vector3.UnitX * s);
            m.Flat(V(-r, -r, z0), V(r, -r, z0), V(r, -r, z1), V(-r, -r, z1), -Vector3.UnitY * s);
            m.Flat(V(-r, r, z0), V(r, r, z0), V(r, r, z1), V(-r, r, z1), Vector3.UnitY * s);
        }

        private static Vector3 Y(float y) => new(0f, y, 0f);

        private static void Band(Mesh m, float y0, float y1)
        {
            B.YDisc(m, Vector2.Zero, BodyR, BandR, y0, Segs);
            FlipLast(m, Segs * 6);
            B.YCylinder(m, Vector2.Zero, BandR, BandR, y0, y1, Segs);
            B.YDisc(m, Vector2.Zero, BodyR, BandR, y1, Segs);
        }

        /// <summary>A stiffening web: a thin plate from the flange up the body, its outer edge sloping in.</summary>
        private static void Web(Mesh m, float angle)
        {
            Vector3 n = new(MathF.Cos(angle), 0f, MathF.Sin(angle)), u = new Vector3(-n.Z, 0f, n.X) * 0.003f;
            float r0 = BodyR - 0.002f, r1 = FlangeR - 0.006f, r2 = BodyR + 0.004f, y0 = FlangeH - 0.001f, y1 = 0.050f;
            Vector3 a = n * r0 + Y(y0), b = n * r1 + Y(y0), c = n * r2 + Y(y1), d = n * r0 + Y(y1);
            Vector3 un = Vector3.Normalize(u);
            m.Flat(a + u, b + u, c + u, d + u, un);
            m.Flat(a - u, b - u, c - u, d - u, -un);
            Vector3 slope = Vector3.Normalize(n * (y1 - y0) + Vector3.UnitY * (r1 - r2));
            m.Flat(b - u, b + u, c + u, c - u, slope);
            m.Flat(c - u, c + u, d + u, d - u, Vector3.UnitY);
        }

        /// <summary>Turns the last n vertices' normals and winding over.</summary>
        private static void FlipLast(Mesh m, int n)
        {
            n = Math.Min(n, m.P.Count);
            int v0 = m.P.Count - n;
            for (int i = v0; i < m.P.Count; i++) m.N[i] = -m.N[i];
            for (int t = m.T.Count - 3; t >= 0; t -= 3)
            {
                if (m.T[t] < v0) break;
                (m.T[t + 1], m.T[t + 2]) = (m.T[t + 2], m.T[t + 1]);
            }
        }

        /// <summary>The bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 Size() => new(FlangeR * 2f, CapTop + 0.004f + DomeR * 0.85f, FlangeR * 2f);
    }
}
