using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// Type 90 drive sprocket (design\reference\type90-sprocket-kit.jpg, -fitted.jpg). User, 2026-12-29: deeply dished,
    /// D-shaped windows, a stamped tooth ring with a bolt in each tooth's pocket. The two rings are Soviet-type stampings
    /// (SovietTeeth) with 13 teeth and wide gaps for the double-pin track, bolted to thin flanges on a drum. The outer face
    /// is a deep dish with six D windows, falling to a big hub plate with 10 nuts and a cap with 6; behind, a cone (no
    /// drum) runs from the back flange to the hub barrel midway along it. The sizes are estimates: 730 mm
    /// over the tips, 380 mm wide. Metres, axle on X, +x the outer face.
    /// </summary>
    internal static class Type90
    {
        private const int Paint = 0;
        internal const int Teeth = 13;
        private const float TipR = 0.365f, Back = 0.150f, Top = 0.190f, Flange0 = 0.140f;

        internal static readonly SovietTeeth.Spec Ring = new()
        {
            Teeth = Teeth, PitchR = 0.324f, TipR = TipR, GapR = 0.044f, Flank = 0.55f, TipRound = 0.010f, Bore = 0.262f,
            Back = Back, Plate = 0.009f, Top = Top, TaperFrom = 0.300f, BoltR = 0.277f, BoltLong = 0.028f, BoltWide = 0.028f, BoltH = 0.015f,
        };

        internal static readonly Gear.Spec Spec = new() { Name = "Type 90 drive sprocket", Diameter = 2f * TipR, Width = 2f * Top, Symmetry = 1, Toothed = true, SizeTolerance = 0.0025f };

        internal static Gear.Mesh Sprocket() => Sprocket(false);

        internal static Gear.Mesh Sprocket(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => Field(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Mirrored(F, new Vector3(0f, -0.288f, -0.165f), new Vector3(0.288f, 0.288f, 0.165f), light ? 0.0035f : 0.0015f,
                                   light ? 3000 : 30000, Paint, light ? 0.0004f : 0.00010f, light ? 0.90f : 0.985f, light ? 0.035f : 0.012f), turn);
            m.Append(SovietTeeth.Rings(Ring, Paint, light), Matrix4x4.Identity);
            float wh = light ? 0f : 1f;
            Gear.BoltCircle(m, 10, 0.150f, HubFace, across: 0.028f, headH: 0.015f, washerR: 0.019f, washerH: 0.002f * wh, phase: Math.PI / 10);
            Gear.BoltCircle(m, 6, 0.080f, CapFace, across: 0.022f, headH: 0.012f, washerR: 0.015f, washerH: 0.002f * wh, phase: Math.PI / 6);
            Gear.Bolt(m, new Vector3(CapFace + 0.014f, 0f, 0f), across: 0.040f, headH: 0.020f, washerR: 0f, washerH: 0f);
            return m;
        }

        private const float HubFace = 0.058f, CapFace = 0.082f;

        private static float Rect(Vector2 q, float a0, float a1, float r0, float r1, float rad)
        {
            float dx = MathF.Abs(q.X - (a0 + a1) / 2) - (a1 - a0) / 2 + rad, dy = MathF.Abs(q.Y - (r0 + r1) / 2) - (r1 - r0) / 2 + rad;
            return new Vector2(MathF.Max(dx, 0f), MathF.Max(dy, 0f)).Length() + MathF.Min(MathF.Max(dx, dy), 0f) - rad;
        }

        private static float Seg(Vector2 q, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (q - a - ab * t).Length();
        }

        /// <summary>The D windows in the face's plane (negative inside): the round side hubward, the flat side rimward (user).</summary>
        internal static float Window(float r, float th)
        {
            float t = MathF.IEEERemainder(th - MathF.PI / 6f, MathF.PI / 3f);
            float wx = r * MathF.Cos(t), wy = r * MathF.Sin(t);
            float disc = new Vector2(wx - 0.212f, wy).Length() - 0.034f;
            return -Cast.Union(-disc, -(wx - 0.217f), 6f * 0.001f);
        }

        /// <summary>The cast body, axle on x (a = axial, r = radius); th = 0 is a tooth gap.</summary>
        private static float Field(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            // Thin flanges the stampings bolt onto.
            float s = MathF.Min(Rect(q, Flange0, Back, 0.236f, 0.280f, 3f * mm), Rect(q, -Back, -Flange0, 0.236f, 0.280f, 3f * mm));
            // (user) No drum: from the back flange a cone runs down to the hub barrel, meeting it midway along.
            float cone = Seg(q, new Vector2(-Flange0 - 0.004f, 0.238f), new Vector2(-0.026f, 0.096f)) - 0.006f;
            s = Cast.Union(s, cone, 10f * mm);
            // The deep dish from the front flange down to the hub plate, at the same angle as before; six D windows.
            var d0 = new Vector2(Flange0 + 0.004f, 0.238f); var d1 = new Vector2(HubFace - 0.010f, 0.172f);
            float dish = Seg(q, d0, d1) - 0.006f;
            dish = Cast.Cut(dish, MathF.Max(Window(r, th), MathF.Abs(a - 0.100f) - 0.060f), 4f * mm);
            s = Cast.Union(s, dish, 10f * mm);
            // (user) A bigger hub: the barrel from behind the cone to the front plate, the plate with 10 nuts, the cap with 6.
            float hub = Rect(q, -0.110f, HubFace, 0f, 0.100f, 5f * mm);
            hub = Cast.Union(hub, Rect(q, HubFace - 0.020f, HubFace, 0f, 0.178f, 4f * mm), 6f * mm);
            hub = Cast.Union(hub, Rect(q, HubFace - 0.004f, CapFace, 0f, 0.104f, 4f * mm), 3f * mm);
            hub = Cast.Union(hub, Rect(q, CapFace - 0.004f, CapFace + 0.014f, 0f, 0.048f, 3f * mm), 2f * mm);
            return Cast.Union(s, hub, 6f * mm);
        }
    }
}
