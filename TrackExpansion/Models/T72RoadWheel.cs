using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-72 road wheel (design\reference\t72-roadwheel-refs.png). 750 mm, one half of the dual pair (the game pairs
    /// and mirrors it). Metres, axle on X, +x the outer face.
    ///
    /// The wheel is a cast alloy disc in a deep dish behind a heavy rim bead. The rubber tyre's outer sidewall is moulded
    /// in 24 blocks. The disc face has six trapezoid pockets, wide at the rim and flat at the hub end, each with a
    /// nut at its inner end. The hexagonal hub plate's flats face the pockets, and the dust cap on it is a bolted flange with a small dome.
    /// </summary>
    internal static partial class T72
    {
        private const int WheelRubber = 1;
        private const float WheelR = 0.375f, WheelHalf = 0.078f;

        internal static readonly Gear.Spec RoadWheelSpec = new() { Name = "T-72 road wheel", Diameter = 2f * WheelR, Width = 2f * WheelHalf, Symmetry = 2, SizeTolerance = 0.0025f };

        internal static Gear.Mesh RoadWheel() => RoadWheel(false);

        internal static Gear.Mesh RoadWheel(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float h = light ? 0.0035f : 0.0016f;
            // The tyre: moulded rubber, its own casting so it takes the rubber finish.
            float T(Vector3 q) => TyreField(new Vector3(-q.Z, q.Y, q.X));
            var tyre = Cast.Quartered(T, new Vector3(0f, 0f, -0.080f), new Vector3(0.382f, 0.382f, 0.080f), h,
                                    light ? 2000 : 20000, WheelRubber, light ? 0.0004f : 0.00006f, light ? 0.90f : 0.99f, light ? 0.030f : 0.012f);
            // The tread is a true circle; the mesher leaves its vertices a fraction of a millimetre off it: put them on it.
            for (int i = 0; i < tyre.P.Count; i++)
            {
                var p = tyre.P[i]; float rr = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
                if (rr > WheelR - 0.0006f) tyre.P[i] = new Vector3(p.X * WheelR / rr, p.Y * WheelR / rr, p.Z);
            }
            m.Append(tyre, turn);
            // The disc, rim and hub: one alloy casting.
            float F(Vector3 q) => DiscField(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Quartered(F, new Vector3(0f, 0f, -0.084f), new Vector3(0.345f, 0.345f, 0.084f), h,
                                    light ? 2500 : 30000, Paint, light ? 0.0004f : 0.00006f, light ? 0.90f : 0.99f, light ? 0.030f : 0.012f), turn);
            // A nut at the inner end of each pocket.
            Gear.BoltCircle(m, 6, 0.118f, PocketFloor, across: 0.036f, headH: 0.022f, washerR: 0.025f, washerH: light ? 0f : 0.003f,
                            studR: 0.011f, studH: light ? 0f : 0.010f);
            // The dust cap's six bolts, on its flange between the dome and the rim, one toward each pocket.
            Gear.BoltCircle(m, 6, 0.055f, DiscFace + 0.032f + CapFlange, across: 0.018f, headH: 0.011f, washerR: 0.012f, washerH: light ? 0f : 0.0015f);
            return m;
        }

        private const float DiscFace = -0.012f, PocketFloor = -0.026f, CapFlange = 0.005f;

        /// <summary>The rubber tyre, axle on x: a band from the rim to the tread with rounded shoulders, the outer sidewall in
        /// 24 blocks split by radial grooves.</summary>
        private static float TyreField(Vector3 w)
        {
            const float mm = 0.001f;
            float r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(w.X, r);
            float s = Rect2(q, -0.070f, 0.066f, 0.318f, WheelR, 14f * mm);
            // Radial grooves on the outer sidewall, 24 round.
            float S = 2f * MathF.PI / 24f;
            float t = MathF.IEEERemainder(th, S);
            float groove = MathF.Max(MathF.Abs(r * MathF.Sin(t)) - 2.5f * mm, MathF.Max(0.058f - w.X, MathF.Max(0.334f - r, r - 0.368f)));
            s = Cast.Cut(s, groove, 1.2f * mm);
            // A shallow ring round the blocks' inner edge, where they meet the rim bead.
            s = Cast.Cut(s, new Vector2(w.X - 0.066f, r - 0.330f).Length() - 3f * mm, 1f * mm);
            return s;
        }

        /// <summary>The alloy disc, axle on x (a = axial, r = radius). The section runs from the rim band under the tyre,
        /// with a lip at the back and a heavy rounded bead at the front, down a steep dish wall to the flat disc face well
        /// behind the bead. The face rises gently toward the hub. It carries the six pockets and the hexagonal hub plate
        /// with its dome. Behind is the hub boss.</summary>
        private static float DiscField(Vector3 w)
        {
            const float mm = 0.001f;
            float r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(w.X, r);
            // The rim band under the tyre, the back lip, the front bead.
            float s = Rect2(q, -0.072f, 0.066f, 0.306f, 0.320f, 2f * mm);
            s = Cast.Union(s, Rect2(q, -WheelHalf, -0.066f, 0.306f, 0.330f, 3f * mm), 3f * mm);
            s = Cast.Union(s, new Vector2(w.X - 0.064f, r - 0.318f).Length() - 0.014f, 4f * mm);
            // The dish wall: from behind the bead down to the disc face, steep.
            s = Cast.Union(s, M26Seg(q, new Vector2(0.050f, 0.300f), new Vector2(DiscFace - 0.010f, 0.268f)) - 0.008f, 10f * mm);
            // The disc: a thick casting, its face rising gently from the dish toward the hub.
            float face = DiscFace + 0.014f * (1f - Math.Clamp((r - 0.100f) / 0.160f, 0f, 1f));
            float disc = MathF.Max(MathF.Max(w.X - face, -0.050f - w.X), r - 0.276f);
            s = Cast.Union(s, disc, 10f * mm);
            // The hub boss behind.
            s = Cast.Union(s, Rect2(q, -0.074f, -0.040f, 0f, 0.105f, 5f * mm), 8f * mm);
            // Six trapezoid pockets centred on th = 0, 60 ... degrees, sunk to the nut seats.
            float pocket = WheelPocket(r, th);
            pocket = -Cast.Union(-pocket, -(PocketFloor - w.X), 5f * mm);   // a rounded floor edge
            s = Cast.Cut(s, pocket, 4f * mm);
            // The hub plate: a hexagon, its flats facing the pockets, 15 mm proud of the face.
            float hex = float.MinValue;
            const float P = MathF.PI / 3f;
            for (int i = 0; i < 6; i++) { float ang = i * P; hex = MathF.Max(hex, w.Y * MathF.Cos(ang) + w.Z * MathF.Sin(ang)); }
            hex -= 0.068f;
            float plate = new Vector2(MathF.Max(hex + 5f * mm, 0f), MathF.Max(MathF.Abs(w.X - (DiscFace + 0.016f)) - 0.016f + 5f * mm, 0f)).Length()
                    + MathF.Min(MathF.Max(hex + 5f * mm, MathF.Abs(w.X - (DiscFace + 0.016f)) - 0.016f + 5f * mm), 0f) - 5f * mm;
            s = Cast.Union(s, plate, 6f * mm);
            // The dust cap (user: smaller): a round flange on the plate carrying six bolts, a small dome in its middle.
            float capA = DiscFace + 0.032f;
            float flange = Rect2(q, capA - 0.006f, capA + CapFlange, 0f, 0.069f, 2f * mm);
            s = Cast.Union(s, flange, 2f * mm);
            float dome = (new Vector2(r / 0.040f, MathF.Max(w.X - capA - CapFlange, 0f) / 0.018f).Length() - 1f) * 0.018f;
            dome = MathF.Max(dome, capA - w.X);
            s = Cast.Union(s, dome, 3f * mm);
            return s;
        }

        /// <summary>The six pockets in the face plane (negative inside), th = 0 a pocket centre. Used by the bake too.
        /// (refs, user) Trapezoids close round the hub: a flat inner end 52 mm wide at 92 mm, the sides opening to 102 mm
        /// wide at 229 mm, the corners rounded; sunk straight into the face (user: no rim).</summary>
        internal static float WheelPocket(float r, float th)
        {
            const float mm = 0.001f;
            float tp = MathF.IEEERemainder(th, MathF.PI / 3f);
            float px = r * MathF.Cos(tp), py = MathF.Abs(r * MathF.Sin(tp));
            const float i0 = 0.092f, o0 = 0.229f, w0 = 0.026f, w1 = 0.051f;
            const float k = (w1 - w0) / (o0 - i0);
            float sides = (py - w0 - (px - i0) * k) / MathF.Sqrt(1f + k * k);
            float body = -Cast.Union(-sides, -(px - o0), 10f * mm);
            return -Cast.Union(-body, -(i0 - px), 7f * mm);
        }

        private static float M26Seg(Vector2 q, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (q - a - ab * t).Length();
        }
    }
}
