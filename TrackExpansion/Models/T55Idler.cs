using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-55 idler (design\reference\t55-idler-*.jpg). One half of the pair (the game pairs and mirrors it), all steel.
    /// The size is an estimate: 660 mm, 170 mm wide (user: a wider band). Metres, axle on X, +x the outer face.
    ///
    /// User 2026-12-29: model it as a deeply windowed, dished road wheel, then cut the scallops out of the rim. Behind
    /// the steel tread band, a flat disc is set well back, and the hub stands proud of it. Ten radial ribs stand
    /// on it out to the band's front edge, and a window goes through the web between each pair of ribs. The hub has a
    /// flange with ten bolts and a domed cap. The band's front half is scalloped between the ribs.
    /// </summary>
    internal static class T55Idler
    {
        private const int Paint = 0;
        private const float R = 0.330f, Half = 0.085f;
        private const int Ribs = 10;
        private const float FlangeA = 0.034f, DiscA = -0.022f;

        internal static readonly Gear.Spec Spec = new() { Name = "T-55 idler", Diameter = 2f * R, Width = 2f * Half, Symmetry = 2, SizeTolerance = 0.0025f };

        internal static Gear.Mesh Idler() => Idler(false);

        internal static Gear.Mesh Idler(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => Field(new Vector3(-q.Z, q.Y, q.X));
            var body = Cast.Quartered(F, new Vector3(0f, 0f, -0.092f), new Vector3(0.337f, 0.337f, 0.092f), light ? 0.0035f : 0.0016f,
                                      light ? 2500 : 30000, Paint, light ? 0.0004f : 0.00006f, light ? 0.90f : 0.99f, light ? 0.030f : 0.012f);
            // The tread is a true circle; put the mesher's tread vertices exactly on it.
            for (int i = 0; i < body.P.Count; i++)
            {
                var p = body.P[i]; float rr = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
                if (rr > R - 0.0006f) body.P[i] = new Vector3(p.X * R / rr, p.Y * R / rr, p.Z);
            }
            m.Append(body, turn);
            // Ten bolts round the cap flange, between the ribs' roots.
            Gear.BoltCircle(m, Ribs, 0.106f, FlangeA + 0.010f, across: 0.022f, headH: 0.014f, washerR: 0.015f, washerH: light ? 0f : 0.002f,
                            phase: Math.PI / Ribs);
            return m;
        }

        private static float Rect2(Vector2 q, float a0, float a1, float r0, float r1, float rad)
        {
            float dx = MathF.Abs(q.X - (a0 + a1) / 2) - (a1 - a0) / 2 + rad, dy = MathF.Abs(q.Y - (r0 + r1) / 2) - (r1 - r0) / 2 + rad;
            return new Vector2(MathF.Max(dx, 0f), MathF.Max(dy, 0f)).Length() + MathF.Min(MathF.Max(dx, dy), 0f) - rad;
        }

        private static float Seg(Vector2 q, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (q - a - ab * t).Length();
        }

        /// <summary>The idler's field, axle on x (a = axial, r = radius); th = 0 is a rib.</summary>
        private static float Field(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            // The tread band.
            float s = Rect2(q, -Half, Half, 0.300f, R, 3f * mm);
            // (user) The web: a flat disc set well back, so the hub stands proud of it.
            float web = Rect2(q, DiscA - 0.006f, DiscA + 0.006f, 0.100f, 0.306f, 3f * mm);
            // (user) Trapezoid windows through it between the ribs, wider outward, corners rounded.
            float S = 2f * MathF.PI / Ribs;
            float tw = MathF.IEEERemainder(th - S / 2f, S);
            float wx = r * MathF.Cos(tw), wy = MathF.Abs(r * MathF.Sin(tw));
            const float i0 = 0.142f, o0 = 0.278f, h0 = 0.022f, h1 = 0.054f, kk = (h1 - h0) / (o0 - i0);
            float sides = (wy - h0 - (wx - i0) * kk) / MathF.Sqrt(1f + kk * kk);
            float window = MathF.Max(sides, MathF.Max(i0 - wx, wx - o0));
            web = Cast.Cut(web, window, 6f * mm);
            s = Cast.Union(s, web, 10f * mm);
            // The hub boss and its flange.
            s = Cast.Union(s, Rect2(q, -0.078f, FlangeA, 0f, 0.118f, 5f * mm), 8f * mm);
            s = Cast.Union(s, Rect2(q, FlangeA - 0.004f, FlangeA + 0.010f, 0f, 0.130f, 2.5f * mm), 3f * mm);
            // The domed cap.
            float capA = FlangeA + 0.010f;
            float dome = (new Vector2(r / 0.088f, MathF.Max(a - capA, 0f) / 0.019f).Length() - 1f) * 0.019f;
            s = Cast.Union(s, MathF.Max(dome, capA - 0.004f - a), 3f * mm);
            // Ten ribs standing on the web out to the band's front edge, 16 mm thick, their front edges straight from the
            // band's lip down to the hub flange.
            float tr = MathF.IEEERemainder(th, S);
            float lat = MathF.Abs(r * MathF.Sin(tr)), along = r * MathF.Cos(tr);
            // In the rib's plane: below its front edge, above the web.
            var p2 = new Vector2(a, along);
            // (user) The front edge arches: low and flat off the hub flange, sweeping up to the band's lip.
            float te = Math.Clamp((along - 0.125f) / (0.300f - 0.125f), 0f, 1f);
            float edgeA = FlangeA + (Half - 0.004f - FlangeA) * te * te;
            float front = (edgeA - a) * 0.8f;
            float back = DiscA - 0.004f - a;                              // standing on the disc
            float plate = MathF.Max(MathF.Max(-front, back), MathF.Max(0.110f - along, along - 0.305f));
            float rib = -Cast.Union(-plate, -(lat - 0.008f), 3f * mm);
            s = Cast.Union(s, rib, 6f * mm);
            // (user) The scallops: cylindrical cuts across the band (axis radial), a round U in its front edge between the
            // ribs, 120 mm wide at the face and 65 mm deep; only the band is cut.
            float notch = new Vector2(wy, a - (Half - 0.005f)).Length() - 0.060f;
            notch = -Cast.Union(-notch, -(0.292f - r), 4f * mm);
            s = Cast.Cut(s, notch, 4f * mm);
            return s;
        }
    }
}
