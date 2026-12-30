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
    /// The cast body: four dished spokes to the hub (a round flange with 8 bolts, a domed cap with a centre nut), the
    /// rim flange; behind them the drum (user sketch: broad, an S-step to a cylinder carrying the holed ring, a second
    /// S-step to the hub) and its flange. The two toothed rings are Soviet stampings (SovietTeeth) bolted to the flanges.
    /// </summary>
    internal static partial class T72
    {
        private const int Paint = 0;
        private const int SprTeeth = 14;
        private static readonly float SprPitchR = LinkPitch / (2f * MathF.Sin(MathF.PI / SprTeeth));   // 0.308
        private const float SprTipR = 0.350f, SprBore = 0.205f, SprGapR = 0.030f;

        internal static readonly Gear.Spec SprocketSpec = new() { Name = "T-72 drive sprocket", Diameter = 2f * SprTipR, Width = 0.604f, Symmetry = 1, Toothed = true, SizeTolerance = 0.0025f };   // cast mesh: vertex density uneven, so the vertex-mean centre drifts a fraction of a mm

        internal static Gear.Mesh Sprocket() => Sprocket(false);

        internal static Gear.Mesh Sprocket(bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            // The cast body: spoked wheel with its rim flange, hub, drum and the drum's flange.
            float F(Vector3 q) => SprocketField(new Vector3(-q.Z, q.Y, q.X));
            m.Append(Cast.Mirrored(F, new Vector3(0f, -0.272f, -0.350f), new Vector3(0.272f, 0.272f, 0.272f), light ? 0.0040f : 0.0018f,
                                   light ? 3000 : 30000, Paint, light ? 0.0004f : 0.00012f, light ? 0.90f : 0.985f, light ? 0.040f : 0.014f), turn);
            // The toothed rings: the Soviet stamping (SovietTeeth), bolted to the wheel rim and the drum flange.
            m.Append(SovietTeeth.Rings(Teeth, Paint, light), Matrix4x4.Identity);
            float wh = light ? 0f : 1f;
            // Hub: 8 bolts on the round flange, the centre nut on the cap.
            Gear.BoltCircle(m, 8, 0.075f, 0.237f, across: 0.017f, headH: 0.011f, washerR: 0.012f, washerH: 0.002f * wh, phase: Math.PI / 8);
            Gear.Bolt(m, new Vector3(0.258f, 0f, 0f), across: 0.026f, headH: 0.012f, washerR: 0f, washerH: 0f, studR: 0.008f, studH: 0.006f * wh);
            // The stampings' bolts are part of the stamping field: stadium heads, one on each tooth's line (user). The nuts
            // that clamp them are behind the flanges, hidden: culled.
            return m;
        }

        internal static readonly SovietTeeth.Spec Teeth = new() { Teeth = SprTeeth, PitchR = SprPitchR, TipR = SprTipR, GapR = SprGapR, Bore = SprBore };
        private const float StampWeb0 = 0.262f, RimFlange0 = 0.230f;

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
            // (user sketch) One body of revolution from the inner flange to the outer face: a broad drum that steps down
            // in an S-curve to a cylinder, the holed ring on it, then a second S-curve down to the hub at the spokes.
            static float Sm(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
            float bodyR = 0.250f - 0.084f * Sm((a + 0.170f) / 0.060f) - 0.070f * Sm((a - 0.100f) / 0.060f);
            float body = -Cast.Union(-(r - bodyR) * 0.45f, -(MathF.Abs(a + 0.0125f) - 0.2375f), 4f * mm);
            drum = Cast.Union(drum, body, 6f * mm);
            // The flat ring with ten round holes, on the hub between the dome and the spokes.
            float disc = Rect2(q, 0.035f, 0.055f, 0f, 0.252f, 3f * mm);
            float h10 = MathF.IEEERemainder(th - MathF.PI / 10f, MathF.PI / 5f);
            float hole = new Vector2(r * MathF.Cos(h10) - 0.210f, r * MathF.Sin(h10)).Length() - 0.024f;
            disc = Cast.Cut(disc, hole, 3f * mm);
            drum = Cast.Union(drum, disc, 6f * mm);
            s = Cast.Union(s, drum, 4f * mm);
            // The hub face (the body above ends in it): the round flange for the 8 bolts, the domed cap.
            float hub = Rect2(q, 0.219f, 0.237f, 0f, 0.100f, 2.5f * mm);
            float cap = Rect2(q, 0.229f, 0.249f, 0f, 0.058f, 3f * mm);
            float dome = (new Vector2(r / 0.050f, MathF.Max(a - 0.245f, 0f) / 0.012f).Length() - 1f) * 0.012f;
            cap = Cast.Union(cap, MathF.Max(dome, 0.239f - a), 3f * mm);
            hub = Cast.Union(hub, cap, 3f * mm);
            s = Cast.Union(s, hub, 8f * mm);

            // Four spokes (user) from the hub out to the outer ring's bore, tapering, the rim end set slightly further in.
            float t5 = MathF.IEEERemainder(th, MathF.PI / 2f);
            float along = r * MathF.Cos(t5), lat = MathF.Abs(r * MathF.Sin(t5));
            float f = Math.Clamp((along - 0.08f) / 0.14f, 0f, 1f);
            float ac = 0.190f + 0.056f * f, hw = 0.040f - 0.014f * f;
            float sec = Rect2(new Vector2(lat, a), -hw, hw, ac - 0.024f, ac + 0.024f, 12f * mm);
            float spoke = MathF.Max(sec, MathF.Max(0.06f - along, along - 0.235f));
            // The stamped pocket down the spoke's outer face, a rim left round it (user).
            float pocket = MathF.Max(MathF.Max(lat - (hw - 0.009f), ac - 0.004f - a), MathF.Max(0.105f - along, along - 0.205f));
            spoke = Cast.Cut(spoke, pocket, 4f * mm);
            s = Cast.Union(s, spoke, 9f * mm);
            return s;
        }
    }
}
