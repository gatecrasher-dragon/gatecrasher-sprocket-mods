using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// Leopard 2 drive sprocket (design\reference\leopard2-sprocket-kit.jpg, -photo.jpg, -drawing.jpg). The two flat
    /// toothed rings each have 11 teeth with wide gaps for the double-pin track and a hex bolt in line with each tooth.
    /// The outer ring is bolted round a carrier disc with a raised rim and 8 rounded trapezoid windows. The carrier's hub
    /// ring carries 12 hex bolts round a boss with 6 radial ribs and a centre nut. Behind, the inner ring sits on a big
    /// drum that narrows through a cone to a neck running out to the carrier. The sizes are estimates: 744 mm over the
    /// tips, 574 mm wide. User: the ring is machined, with a thinner band holding the bolts; the carrier is a
    /// deeply dished, spoked plate with a honeycomb of pockets. Metres, axle on X, +x the outer face.
    /// </summary>
    internal static class Leopard2
    {
        private const int Paint = 0;
        internal const int Teeth = 11;
        private const float TipR = 0.372f, Top = 0.285f, RingT = 0.030f, Bore = 0.230f, Band = 0.012f, PocketFloor = 0.160f;

        // The honeycomb cells, (along, across) in a cell's own frame: 8 open cells in the dish, 6 closed pockets in the hub.
        private static readonly List<Vector2> OuterCell = new() { new(0.132f, 0f), new(0.145f, 0.030f), new(0.204f, 0.052f), new(0.217f, 0f), new(0.204f, -0.052f), new(0.145f, -0.030f) };
        private static readonly List<Vector2> InnerCell = new() { new(0.052f, 0f), new(0.062f, 0.026f), new(0.104f, 0.046f), new(0.120f, 0f), new(0.104f, -0.046f), new(0.062f, -0.026f) };

        /// <summary>The tooth outline: the Soviet outline function with this sprocket's sizes (th = 0 a gap's centre).</summary>
        internal static readonly SovietTeeth.Spec Outline = new() { Teeth = Teeth, PitchR = 0.3266f, TipR = TipR, GapR = 0.050f, Flank = 0.95f, TipRound = 0.014f };

        internal static readonly Gear.Spec Spec = new() { Name = "Leopard 2 drive sprocket", Diameter = 2f * TipR, Width = 0.574f, Symmetry = 1, Toothed = true, SizeTolerance = 0.0025f };

        private static readonly List<Vector2> Body = Vanilla.Rounded(new[]
        {
            new Vector2(-Top + 0.010f, 0f), new Vector2(-Top + 0.010f, 0.234f), new Vector2(-0.130f, 0.234f),
            new Vector2(-0.050f, 0.110f), new Vector2(0.150f, 0.110f), new Vector2(0.150f, 0f),
        }, new[] { 0f, 0.004f, 0.030f, 0.030f, 0.004f, 0f }, 8);

        internal static Gear.Mesh Sprocket() => Sprocket(false);

        internal static Gear.Mesh Sprocket(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => Field(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Mirrored(F, new Vector3(0f, -0.380f, -0.290f), new Vector3(0.380f, 0.380f, 0.290f), light ? 0.0035f : 0.0016f,
                                   light ? 3000 : 30000, Paint, light ? 0.0004f : 0.00010f, light ? 0.90f : 0.985f, light ? 0.035f : 0.012f), turn);
            float wh = light ? 0f : 1f;
            double half = Math.PI / Teeth;
            Gear.BoltCircle(m, Teeth, 0.247f, Top - Band, across: 0.028f, headH: 0.013f, washerR: 0.017f, washerH: 0.002f * wh, phase: half);
            foreach (double ph in new[] { -0.21, 0.21 })
                Gear.BoltCircle(m, 6, 0.090f, PocketFloor, across: 0.024f, headH: 0.011f, washerR: 0.017f, washerH: 0.002f * wh, phase: ph);
            Gear.Bolt(m, new Vector3(0.190f, 0f, 0f), across: 0.034f, headH: 0.012f, washerR: 0f, washerH: 0f);
            return m;
        }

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

        private static float Polygon(List<Vector2> v, Vector2 p)
        {
            float d = Vector2.DistanceSquared(p, v[0]), s = 1f;
            for (int i = 0, j = v.Count - 1; i < v.Count; j = i, i++)
            {
                var e = v[j] - v[i]; var w = p - v[i];
                var b = w - e * Math.Clamp(Vector2.Dot(w, e) / Vector2.Dot(e, e), 0f, 1f);
                d = MathF.Min(d, b.LengthSquared());
                bool c1 = p.Y >= v[i].Y, c2 = p.Y < v[j].Y, c3 = e.X * w.Y > e.Y * w.X;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * MathF.Sqrt(d);
        }

        /// <summary>The dish's open cells (negative inside), 8 round the axle; th = 0 a cell's centre.</summary>
        internal static float Window(float r, float th)
        {
            float t = MathF.IEEERemainder(th, MathF.PI / 4f);
            return Polygon(OuterCell, new Vector2(r * MathF.Cos(t), r * MathF.Sin(t)));
        }

        internal static float Pocket(float r, float th)
        {
            float t = MathF.IEEERemainder(th, MathF.PI / 3f);
            return Polygon(InnerCell, new Vector2(r * MathF.Cos(t), r * MathF.Sin(t)));
        }

        /// <summary>The sprocket, axle on x (a = axial, r = radius); th = 0 is a tooth gap.</summary>
        private static float Field(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            // The two machined toothed rings, edges eased; a thinner band (user) carries the bolts, kept well inside the
            // tooth roots (root r .277, band to .266) so no thin web is left under the gaps (user).
            float outline = MathF.Max(SovietTeeth.Outline(Outline, r, th), Bore - r);
            float slab = MathF.Abs(MathF.Abs(a) - (Top - RingT / 2f)) - RingT / 2f;
            const float e = 2f * mm;
            float s = new Vector2(MathF.Max(outline + e, 0f), MathF.Max(slab + e, 0f)).Length() + MathF.Min(MathF.Max(outline + e, slab + e), 0f) - e;
            s = Cast.Cut(s, MathF.Max(r - 0.266f, (Top - Band) - MathF.Abs(a)), 2f * mm);
            // The body: drum, cone, neck.
            s = Cast.Union(s, Polygon(Body, q), 4f * mm);
            // The carrier (user): a deeply dished, spoked plate with a honeycomb of cells. Open cells through the dish,
            // each walled; the hub plate with six closed pockets, two bolts in each, round a boss with the centre nut.
            var d0 = new Vector2(Top - RingT + 0.006f, 0.236f); var d1 = new Vector2(0.150f, 0.126f);
            var nf = Vector2.Normalize(new Vector2(d0.Y - d1.Y, d1.X - d0.X));
            float dish = Seg(q, d0, d1) - 0.005f;
            float win = Window(r, th);
            float walls = MathF.Max(Seg(q, d0 + nf * 0.010f, d1 + nf * 0.010f) - 0.012f, MathF.Max(MathF.Abs(win - 0.005f) - 0.005f, MathF.Max(0.128f - r, r - 0.226f)));
            dish = Cast.Cut(dish, MathF.Max(win, MathF.Abs(a - 0.200f) - 0.090f), 2f * mm);
            dish = Cast.Union(dish, walls, 2f * mm);
            s = Cast.Union(s, dish, 6f * mm);
            float hub = Rect(q, 0.136f, PocketFloor + 0.012f, 0f, 0.130f, 2f * mm);
            hub = Cast.Cut(hub, MathF.Max(Pocket(r, th), PocketFloor - a), 2f * mm);
            hub = Cast.Union(hub, Rect(q, 0.150f, 0.190f, 0f, 0.044f, 3f * mm), 3f * mm);
            return Cast.Union(s, hub, 4f * mm);
        }
    }
}
