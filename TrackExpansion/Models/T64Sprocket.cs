using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-64 drive sprocket (design\reference\t64\05-sprocket-photo.webp). User 2026-12-29: like the T-72's, but lighter.
    /// The two toothed rings are Soviet stampings (SovietTeeth) with 12 teeth for the 137 mm track. They are bolted to
    /// flanges on a short drum. The outer face is a light dished disc with four large windows. The hub has a bolted
    /// flange and a domed cap with a centre nut. The sizes are estimates: 632 mm over the tips, 330 mm wide. Metres,
    /// axle on X, +x the outer face.
    /// </summary>
    internal static partial class T64
    {
        private const float CBack = 0.125f, CTop = 0.165f, CBore = 0.222f, CFlange0 = 0.115f, CapFace = 0.140f;

        internal static readonly SovietTeeth.Spec SovietRing = new()
        {
            Teeth = Teeth, PitchR = PitchR, TipR = TipR, GapR = 0.042f, Flank = 0.55f, TipRound = 0.010f, Bore = CBore,
            Back = CBack, Plate = 0.008f, Top = CTop, TaperFrom = 0.262f, BoltR = 0.236f, BoltLong = 0.026f, BoltWide = 0.026f, BoltH = 0.014f,
        };

        internal static readonly Gear.Spec CastSprocketSpec = new() { Name = "T-64 drive sprocket", Diameter = 2f * TipR, Width = 2f * CTop, Symmetry = 1, Toothed = true, SizeTolerance = 0.0025f };

        internal static Gear.Mesh CastSprocket() => CastSprocket(false);

        internal static Gear.Mesh CastSprocket(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => CastSprocketField(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Mirrored(F, new Vector3(0f, -0.244f, -0.160f), new Vector3(0.244f, 0.244f, 0.160f), light ? 0.0035f : 0.0015f,
                                   light ? 3000 : 30000, Paint, light ? 0.0004f : 0.00010f, light ? 0.90f : 0.985f, light ? 0.035f : 0.012f), turn);
            m.Append(SovietTeeth.Rings(SovietRing, Paint, light), Matrix4x4.Identity);
            float wh = light ? 0f : 1f;
            Gear.BoltCircle(m, 6, 0.068f, CapFace, across: 0.017f, headH: 0.010f, washerR: 0.012f, washerH: 0.002f * wh, phase: Math.PI / 6);
            return m;
        }

        private static float CRect(Vector2 q, float a0, float a1, float r0, float r1, float rad)
        {
            float dx = MathF.Abs(q.X - (a0 + a1) / 2) - (a1 - a0) / 2 + rad, dy = MathF.Abs(q.Y - (r0 + r1) / 2) - (r1 - r0) / 2 + rad;
            return new Vector2(MathF.Max(dx, 0f), MathF.Max(dy, 0f)).Length() + MathF.Min(MathF.Max(dx, dy), 0f) - rad;
        }

        private static float CSeg(Vector2 q, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (q - a - ab * t).Length();
        }

        /// <summary>The cast body, axle on x (a = axial, r = radius); th = 0 is a tooth gap.</summary>
        private static float CastSprocketField(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            // The flanges the stampings bolt onto, and the short drum between them.
            float s = CRect(q, CFlange0, CBack, 0.198f, 0.240f, 3f * mm);
            s = MathF.Min(s, CRect(q, -CBack, -CFlange0, 0.198f, 0.240f, 3f * mm));
            s = Cast.Union(s, CRect(q, -CFlange0 - 0.004f, CFlange0 + 0.004f, 0.192f, 0.206f, 3f * mm), 6f * mm);
            // The outer face (user): a light dish cut down to three spokes, each heavily pocketed: a thin floor with raised
            // walls along its edges, and big windows between the spokes.
            var d0 = new Vector2(CFlange0 + 0.006f, 0.202f); var d1 = new Vector2(0.060f, 0.076f);
            var nf = Vector2.Normalize(new Vector2(d0.Y - d1.Y, d1.X - d0.X));          // the dish's outward normal
            float dish = CSeg(q, d0, d1) - 0.005f;
            float sp = MathF.IEEERemainder(th, 2f * MathF.PI / 3f);
            float lat = MathF.Abs(r * MathF.Sin(sp)), along = r * MathF.Cos(sp);
            float hw = 0.036f + 0.20f * MathF.Max(along - 0.080f, 0f);
            float window = MathF.Max(hw - lat, MathF.Max(0.100f - r, r - 0.226f));
            dish = Cast.Cut(dish, window, 10f * mm);
            float spoke = MathF.Max(CSeg(q, d0 + nf * 0.018f, d1 + nf * 0.018f) - 0.020f, MathF.Max(lat - hw, MathF.Max(0.076f - along, along - 0.236f)));
            float pocket = MathF.Max(lat - (hw - 0.010f), MathF.Max(MathF.Max(0.092f - along, along - 0.218f), -(CSeg(q, d0, d1) - 0.005f)));
            spoke = Cast.Cut(spoke, pocket, 4f * mm);
            dish = Cast.Union(dish, spoke, 4f * mm);
            s = Cast.Union(s, dish, 8f * mm);
            // The hub (user): a round boss standing out past the spokes; on it the dust cap, held by 6 bolts, with a slightly
            // raised thick ring just within them.
            s = Cast.Union(s, CRect(q, -0.080f, 0.070f, 0f, 0.060f, 4f * mm), 6f * mm);
            float hub = CRect(q, 0.050f, CapFace - 0.010f, 0f, 0.088f, 6f * mm);
            hub = Cast.Union(hub, CRect(q, CapFace - 0.016f, CapFace, 0f, 0.083f, 2.5f * mm), 1.5f * mm);
            hub = Cast.Union(hub, CRect(q, CapFace - 0.004f, CapFace + 0.005f, 0.038f, 0.056f, 2.5f * mm), 2f * mm);
            s = Cast.Union(s, hub, 6f * mm);
            return s;
        }
    }
}
