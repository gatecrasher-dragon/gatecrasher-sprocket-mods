using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-64 road wheel (design\reference\t64\01, 02 and 06). User, 2026-12-29: start from the Tiger road wheel, and no
    /// rubber. It is one disc of the dual pair, 550 × 110 mm, the commonly quoted size. Like the Tiger II wheel, it has a
    /// thin steel tyre band on internal rubber that never shows. The pressed disc stops well inside the band, leaving a
    /// gap, and its edge rolls outward to a bead. Inside the bead the face runs flat (user: not dished), curving slightly outward toward its centre, with 10
    /// round pressed pockets so shallow that only their hubward half shows. The six-lobed plate carries 6 bolts and a round cap with a plug. The
    /// back is flat and flush with the tyre band. Metres, axle on X, +x the outer face.
    /// </summary>
    internal static partial class T64
    {
        private const float CWR = 0.275f, CWH = 0.055f, CFace = 0.030f, CBulge = 0.008f, CPlate = 0.042f;

        /// <summary>The face (user): it curves slightly outward toward its centre, 8 mm proud at the hub.</summary>
        internal static float WheelFaceA(float r) { float t = Math.Clamp(r / 0.214f, 0f, 1f); return CFace + CBulge * (1f - t * t); }

        internal static readonly Gear.Spec CastRoadWheelSpec = new() { Name = "T-64 road wheel", Diameter = 2f * CWR, Width = 2f * CWH, Symmetry = 2, SizeTolerance = 0.0025f };

        /// <summary>The wheel's section (a, r), round the solid from the axle at the back: the flat back, the steel band
        /// (14 mm thick, flat tread, square edges), the gap down to its floor, the disc's edge rolling out to the bead, the
        /// flat face back to the axle.</summary>
        private static readonly List<Vector2> WheelSection = FaceCurve(Vanilla.Rounded(new[]
        {
            new Vector2(-0.050f, 0f), new Vector2(-0.050f, 0.060f), new Vector2(-CWH, 0.068f), new Vector2(-CWH, CWR),
            new Vector2(CWH, CWR), new Vector2(CWH, 0.261f), new Vector2(0.024f, 0.261f), new Vector2(0.024f, 0.246f),
            new Vector2(0.050f, 0.240f), new Vector2(0.050f, 0.226f), new Vector2(CFace, 0.214f),
        }, new[] { 0f, 0.003f, 0.004f, 0f, 0f, 0.002f, 0.003f, 0.004f, 0.008f, 0.006f, 0f }, 8));

        private static List<Vector2> FaceCurve(List<Vector2> p)
        {
            for (int i = 1; i <= 40; i++) { float r = 0.214f * (1f - i / 40f); p.Add(new Vector2(WheelFaceA(r), r)); }
            return p;
        }

        internal static Gear.Mesh CastRoadWheel() => CastRoadWheel(false);

        internal static Gear.Mesh CastRoadWheel(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => CastWheelField(new Vector3(-q.Z, q.Y, q.X));
            var body = Cast.Quartered(F, new Vector3(0f, 0f, -0.062f), new Vector3(0.282f, 0.282f, 0.062f), light ? 0.0035f : 0.0014f,
                                      light ? 2500 : 30000, Paint, light ? 0.0004f : 0.00006f, light ? 0.90f : 0.99f, light ? 0.030f : 0.012f);
            for (int i = 0; i < body.P.Count; i++)
            {
                var p = body.P[i]; float rr = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
                if (rr > CWR - 0.0006f) body.P[i] = new Vector3(p.X * CWR / rr, p.Y * CWR / rr, p.Z);
            }
            m.Append(body, turn);
            Gear.BoltCircle(m, 6, 0.080f, CPlate, across: 0.017f, headH: 0.010f, washerR: 0.012f, washerH: light ? 0f : 0.002f);
            return m;
        }

        /// <summary>Signed distance to a closed polygon (negative inside).</summary>
        private static float PolygonSdf(List<Vector2> v, Vector2 p)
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

        /// <summary>The face pockets' outline in the face's plane: a teardrop, round at its outer end, tapering toward the
        /// hub (negative inside).</summary>
        internal static float WheelTeardrop(float r, float th)
        {
            float t = MathF.IEEERemainder(th, 2f * MathF.PI / Pockets);
            float px = MathF.Abs(r * MathF.Sin(t)), py = r * MathF.Cos(t);
            const float R1 = 0.024f, R2 = 0.009f, Y1 = 0.152f, Y2 = 0.110f;
            float h = Y1 - Y2, b = (R1 - R2) / h, aa = MathF.Sqrt(1f - b * b), qy = Y1 - py;
            float k = -b * px + aa * qy;
            return k < 0f ? MathF.Sqrt(px * px + qy * qy) - R1
                 : k > aa * h ? MathF.Sqrt(px * px + (qy - h) * (qy - h)) - R2
                 : aa * px + b * qy - R1;
        }

        /// <summary>The wheel, axle on x (a = axial, r = radius); th = 0 is a pocket and a lobe.</summary>
        private static float CastWheelField(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            float s = PolygonSdf(WheelSection, q);
            // Ten round pressed pockets (user), so shallow that only their hubward half shows: a flat floor square to the axle, level
            // with the face at the pocket's centre, so the face's outward curve leaves only the hubward half sunk.
            float pt = MathF.IEEERemainder(th, 2f * MathF.PI / Pockets);
            float circle = new Vector2(r * MathF.Cos(pt) - 0.150f, r * MathF.Sin(pt)).Length() - 0.026f;
            float floorA = WheelFaceA(0.150f) - 0.0005f;                     // flat, square to the axle
            s = Cast.Cut(s, MathF.Max(circle, floorA - a), 3f * mm);
            // The six-lobed plate, 5 mm proud of the face.
            float t6 = MathF.IEEERemainder(th, MathF.PI / 3f);
            float lobe = new Vector2(r * MathF.Cos(t6) - 0.080f, r * MathF.Sin(t6)).Length() - 0.018f;
            float plate2 = Cast.Union(r - 0.070f, lobe, 6f * mm);
            float plate = -Cast.Union(-plate2, -(MathF.Abs(a - (0.030f + CPlate) / 2f) - (CPlate - 0.030f) / 2f), 1.5f * mm);
            s = Cast.Union(s, plate, 2f * mm);
            // The round cap: a rim, a groove inside it, the flat cap and the centre plug.
            float cap = CRect(q, CPlate - 0.002f, CPlate + 0.008f, 0f, 0.059f, 2.5f * mm);
            cap = Cast.Cut(cap, CRect(q, CPlate + 0.006f, CPlate + 0.020f, 0.045f, 0.051f, 1f * mm), 1f * mm);
            cap = Cast.Union(cap, CRect(q, CPlate, CPlate + 0.011f, 0f, 0.011f, 2f * mm), 2f * mm);
            return Cast.Union(s, cap, 1.5f * mm);
        }
    }
}
