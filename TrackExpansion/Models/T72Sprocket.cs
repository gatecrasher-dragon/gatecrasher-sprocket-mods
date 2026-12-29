using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-72 drive sprocket (design\reference\t72-sprocket-render.webp, t72-sprocket-photo*.webp). 14 teeth (FAS T-72
    /// data) for the 137 mm single-pin track; the teeth take the link ends outside the pins. Metres, axle on X, +x
    /// the outer face.
    ///
    /// One casting: the outer toothed ring (a raised lip following the tooth outline and the bore, the web recessed
    /// between them, 14 oblong bolt bosses on the web under the teeth), four tapered spokes to the hub (an octagonal
    /// flange with 8 bolts, a domed cap with a centre nut), behind them the drum's end disc with round holes, the drum,
    /// and at the inner end the second toothed ring bolted to the drum's flange.
    /// </summary>
    internal static partial class T72
    {
        private const int Paint = 0;
        private const int SprTeeth = 14;
        private static readonly float SprPitchR = LinkPitch / (2f * MathF.Sin(MathF.PI / SprTeeth));   // 0.308
        private const float SprTipR = 0.350f, SprBore = 0.205f, SprGapR = 0.030f;

        internal static readonly Gear.Spec SprocketSpec = new() { Name = "T-72 drive sprocket", Diameter = 2f * SprTipR, Width = 0.639f, Symmetry = 1, Toothed = true, SizeTolerance = 0.0025f };   // cast mesh: vertex density uneven, so the vertex-mean centre drifts a fraction of a mm

        internal static Gear.Mesh Sprocket() => Sprocket(false);

        internal static Gear.Mesh Sprocket(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            // The cast body: spoked wheel with its rim flange, hub, drum and the drum's flange.
            float F(Vector3 q) => SprocketField(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Mirrored(F, new Vector3(0f, -0.272f, -0.350f), new Vector3(0.272f, 0.272f, 0.272f), light ? 0.0040f : 0.0018f,
                                   light ? 3000 : 30000, Paint, light ? 0.0004f : 0.00012f, light ? 0.90f : 0.985f, light ? 0.040f : 0.014f), turn);
            // The toothed rings: one stamping each (user), bolted to the wheel rim and the drum flange; the inner one is
            // the outer one turned round.
            float G(Vector3 q) => Stamping(new Vector3(-q.Z, q.Y, q.X));
            var ring = new Gear.Mesh { Current = Paint };
            ring.Append(Cast.Mirrored(G, new Vector3(0f, -0.358f, -0.310f), new Vector3(0.358f, 0.358f, -0.254f), light ? 0.0035f : 0.0015f,
                                      light ? 2500 : 15000, Paint, light ? 0.0004f : 0.00012f, light ? 0.90f : 0.985f, light ? 0.040f : 0.014f), turn);
            m.Append(ring, Matrix4x4.Identity);
            m.AppendMirrorX(ring);
            float wh = light ? 0f : 1f;
            // Hub: 8 bolts on the octagonal flange, the centre nut on the cap.
            Gear.BoltCircle(m, 8, 0.075f, 0.237f, across: 0.017f, headH: 0.011f, washerR: 0.012f, washerH: 0.002f * wh, phase: Math.PI / 8);
            Gear.Bolt(m, new Vector3(0.258f, 0f, 0f), across: 0.026f, headH: 0.012f, washerR: 0f, washerH: 0f, studR: 0.008f, studH: 0.006f * wh);
            // The stampings' bolts, one under each tooth through the web: heads out, nuts on the flanges behind.
            double ph = Math.PI / SprTeeth;
            Gear.BoltCircle(m, SprTeeth, SprBoltR, StampWeb1, across: 0.022f, headH: 0.013f, washerR: 0.016f, washerH: 0.003f * wh, phase: ph);
            Gear.BoltCircle(m, SprTeeth, SprBoltR, -StampWeb1, across: 0.022f, headH: 0.013f, washerR: 0.016f, washerH: 0.003f * wh, facing: -1, phase: ph);
            Gear.BoltCircle(m, SprTeeth, SprBoltR, RimFlange0, across: 0.022f, headH: 0.014f, washerR: 0f, washerH: 0f, facing: -1, phase: ph, studR: 0.0065f, studH: 0.006f * wh);
            Gear.BoltCircle(m, SprTeeth, SprBoltR, -RimFlange0, across: 0.022f, headH: 0.014f, washerR: 0f, washerH: 0f, phase: ph, studR: 0.0065f, studH: 0.006f * wh);
            return m;
        }

        // The stamping (user, photo): a flat plate StampWeb0..StampWeb1 on the flange, its toothed edge folded outward to StampTop;
        // the bore edge plain. The teeth sit in the link ends just inside the pin caps.
        private const float StampBack = 0.262f, StampWeb0 = 0.262f, StampWeb1 = 0.272f, StampTop = 0.302f, StampT = 0.010f;
        private const float RimFlange0 = 0.230f, SprBoltR = 0.240f;

        /// <summary>One toothed stamping (the outer one, +x): a pan pressed from 10 mm plate, its edges (round the teeth
        /// and round the bore) a deep lip, the web between flat; open at the back.</summary>
        private static float Stamping(Vector3 w)
        {
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            float teeth = ToothOutline(r, th);
            static float SMax(float x, float y, float k) => -Cast.Union(-x, -y, k);
            // Outside: the toothed outline from the back edge to the face, the fold round the toothed edge well rounded;
            // the bore a plain cut.
            float outer = SMax(teeth, SMax(StampBack - a, a - StampTop, 0.002f), 0.006f);
            outer = Cast.Cut(outer, r - SprBore, 0.002f);
            // In front of the plate it is open out to the folded edge (one plate thickness in from the outline).
            float inner = SMax(teeth + StampT, StampWeb1 - a, 0.004f);
            return SMax(outer, -inner, 0.002f);
        }

        private static float Rect2(Vector2 q, float a0, float a1, float r0, float r1, float rad)
        {
            float dx = MathF.Abs(q.X - (a0 + a1) / 2) - (a1 - a0) / 2 + rad, dy = MathF.Abs(q.Y - (r0 + r1) / 2) - (r1 - r0) / 2 + rad;
            return new Vector2(MathF.Max(dx, 0f), MathF.Max(dy, 0f)).Length() + MathF.Min(MathF.Max(dx, dy), 0f) - rad;
        }

        /// <summary>A 2D field extruded along a between a0 and a1, edges rounded by rad.</summary>
        private static float Extrude(float d2, float a, float a0, float a1, float rad)
        {
            float da = MathF.Abs(a - (a0 + a1) / 2) - (a1 - a0) / 2;
            d2 += rad; da += rad;
            return new Vector2(MathF.Max(d2, 0f), MathF.Max(da, 0f)).Length() + MathF.Min(MathF.Max(d2, da), 0f) - rad;
        }

        /// <summary>The toothed ring in its plane: tip circle less 14 gaps (a round bottom for the link end, straight
        /// flanks opening to the tips), tips rounded, a round bore. th = 0 is a gap's centre.</summary>
        private static float ToothRing(float r, float th) => Cast.Cut(ToothOutline(r, th), r - SprBore, 0.003f);

        private static float ToothOutline(float r, float th)
        {
            float S = 2f * MathF.PI / SprTeeth;
            float t = MathF.IEEERemainder(th, S);
            float X = r * MathF.Cos(t), Y = MathF.Abs(r * MathF.Sin(t));
            float circle = new Vector2(X - SprPitchR, Y).Length() - SprGapR;
            const float k = 0.50f;
            float wedge = MathF.Max((Y - SprGapR - (X - SprPitchR) * k) / MathF.Sqrt(1f + k * k), SprPitchR - X);
            float gap = Cast.Union(circle, wedge, 0.004f);
            return Cast.Cut(r - SprTipR, gap, 0.012f);   // round tips, round shoulders
        }

        /// <summary>The sprocket as one casting, axle on x (a = axial, r = radius).</summary>
        private static float SprocketField(Vector3 w)
        {
            const float mm = 0.001f;
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            var q = new Vector2(a, r);
            // The wheel rim: a flange the outer stamping bolts onto.
            float s = Rect2(q, RimFlange0, StampWeb0, 0.200f, 0.262f, 3f * mm);
            // The drum: its flange (the inner stamping bolts onto it), the tube, the end disc with ten round holes.
            float drum = Rect2(q, -StampWeb0, -RimFlange0, 0f, 0.262f, 3f * mm);
            // (user) A cone from the flange in to halfway through the depth, then a flat ring with round holes stamped in it.
            var c0 = new Vector2(-0.236f, 0.248f); var c1 = new Vector2(0.000f, 0.110f);
            var cd = c1 - c0; float ct = Math.Clamp(Vector2.Dot(q - c0, cd) / cd.LengthSquared(), 0f, 1f);
            drum = Cast.Union(drum, (q - c0 - cd * ct).Length() - 0.007f, 6f * mm);
            float disc = Rect2(q, -0.006f, 0.012f, 0f, 0.252f, 3f * mm);
            float h10 = MathF.IEEERemainder(th - MathF.PI / 10f, MathF.PI / 5f);
            float hole = new Vector2(r * MathF.Cos(h10) - 0.160f, r * MathF.Sin(h10)).Length() - 0.030f;
            disc = Cast.Cut(disc, hole, 3f * mm);
            drum = Cast.Union(drum, disc, 6f * mm);
            s = Cast.Union(s, drum, 4f * mm);

            // The hub on the end disc: boss, octagonal flange, domed cap.
            float hub = Rect2(q, -0.004f, 0.225f, 0f, 0.086f, 5f * mm);
            float oct = 0f;
            for (int i = 0; i < 8; i++)
            {
                float ang = i * MathF.PI / 4f;
                oct = i == 0 ? w.Y * MathF.Cos(ang) + w.Z * MathF.Sin(ang) - 0.094f : MathF.Max(oct, w.Y * MathF.Cos(ang) + w.Z * MathF.Sin(ang) - 0.094f);
            }
            hub = Cast.Union(hub, Extrude(oct, a, 0.219f, 0.237f, 2.5f * mm), 3f * mm);
            float cap = Rect2(q, 0.229f, 0.249f, 0f, 0.058f, 3f * mm);
            float dome = (new Vector2(r / 0.050f, MathF.Max(a - 0.245f, 0f) / 0.012f).Length() - 1f) * 0.012f;
            cap = Cast.Union(cap, MathF.Max(dome, 0.239f - a), 3f * mm);
            hub = Cast.Union(hub, cap, 3f * mm);
            s = Cast.Union(s, hub, 8f * mm);

            // Four spokes (user) from the hub out to the outer ring's bore, tapering, the rim end set slightly further in.
            float t5 = MathF.IEEERemainder(th, MathF.PI / 2f);
            float along = r * MathF.Cos(t5), lat = MathF.Abs(r * MathF.Sin(t5));
            float f = Math.Clamp((along - 0.08f) / 0.14f, 0f, 1f);
            float ac = 0.205f + 0.041f * f, hw = 0.040f - 0.014f * f;
            float sec = Rect2(new Vector2(lat, a), -hw, hw, ac - 0.024f, ac + 0.024f, 12f * mm);
            float spoke = MathF.Max(sec, MathF.Max(0.06f - along, along - 0.235f));
            s = Cast.Union(s, spoke, 9f * mm);
            return s;
        }
    }
}
