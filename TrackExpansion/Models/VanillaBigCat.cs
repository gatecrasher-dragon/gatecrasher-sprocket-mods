using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ big cat track link

        /// <summary>bigCatTrackBeltSegment (mesh BeltSegment02): the Panther's Kgs 64/660/150 track (user; 660 mm wide, 150 mm
        /// pitch, dry single pin; late pattern: six chevroned cleats, guide horn indented both sides), in the vanilla mesh's own frame and
        /// size (normalised to 1 m wide; its maps: all bare steel). Game frame: the running face at y = 0, the ground side
        /// +y, the guide horn toward -y; pins at y = 0.023, z = ±0.1085 (pitch 0.217). Single pin, dry: a cast shoe whose
        /// front is a full-width grouser bar carrying the pin, notched underneath for the next link's two pairs of rear
        /// lugs; a thin plate behind it with three angled cleats a side on its ground face (six, chevroned), a sprocket window near each end, and
        /// one central guide horn. The pin's domed heads on the bar's ends. Detail sizes: one real mm is 1/660.</summary>
        internal const float BigCatWidth = 1.000f, BigCatPitch = 0.217f;

        private const float BcMm = 1f / 660f;
        private const float BcPinY = 0.023f, BcPinZ = 0.1085f, BcPinR = 0.0105f, BcEyeR = 0.024f;
        private const float BcBarFront = 0.145f, BcBarBack = 0.070f, BcBarTop = 0.092f, BcPlate = 0.030f, BcCleat = 0.050f;
        private static readonly (float In, float Out)[] BcLugs = { (0.085f, 0.175f), (0.255f, 0.345f) };

        internal static Gear.Mesh BigCatLink() => BigCatLink(false);

        internal static Gear.Mesh BigCatLink(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.6f * BcMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(BcField, new Vector3(0f, -0.095f - 0.0013f, -0.150f - 0.0017f), new Vector3(0.5f + 0.0029f, BcBarTop + 0.0031f, BcBarFront + 0.0023f),
                                     h, light ? 2400 : 10000, Steel, (light ? 0.0004f : 0.00012f) / 0.660f, light ? 0.90f : 0.978f);
            // The bar's flat ends land a hair short of the plane after reduction: stretch across to the exact width.
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.5f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the bar, a domed head let into each end.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0.0005f, 0f), new(0.0005f, BcPinR), new(0.480f, BcPinR), new(0.480f, 0.016f), new(0.484f, 0.016f) };
            int n = light ? 2 : 6;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.484f + (0.4995f - 0.484f) * (float)Math.Sin(a), 0.016f * (float)Math.Cos(a)));
            }
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, BcPinY, BcPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The front bar's section (z, y): a flat crown sloping to its front and back edges.</summary>
        private static readonly Vector2[] BcBarSection =
            { new(BcBarBack - 0.004f, 0f), new(BcBarFront, 0f), new(BcBarFront, 0.070f), new(0.130f, BcBarTop), new(0.082f, BcBarTop), new(BcBarBack - 0.004f, 0.068f) };
        /// <summary>The horn's outlines: side (z, y) and front (x, y).</summary>
        private static readonly Vector2[] BcHornSide = { new(-0.046f, 0.004f), new(0.056f, 0.004f), new(0.040f, -0.092f), new(-0.030f, -0.092f) };
        private static readonly Vector2[] BcHornFront = { new(-0.046f, 0.004f), new(0.046f, 0.004f), new(0.016f, -0.092f), new(-0.016f, -0.092f) };

        /// <summary>The casting over x ≥ 0 (game frame, normalised).</summary>
        private static float BcField(Vector3 p)
        {
            float mm = BcMm, ax = p.X;
            // The front bar across the full width, its outer ends dropped (vanilla), notched under for the next link's lugs.
            float bar = Cast.PrismX(p, BcBarSection, -0.5f, 0.5f, 3f * mm);
            float endDrop = ((ax - 0.440f) * 0.012f + (p.Y - BcBarTop) * 0.060f) / 0.0612f;
            bar = -Cast.Union(-bar, -endDrop, 4f * mm);
            foreach (var (i, o) in BcLugs)
                bar = Cast.Cut(bar, Cast.Box(p, new Vector3((i + o) / 2f, 0.020f, BcPinZ), new Vector3((o - i) / 2f + 0.007f, 0.022f, 0.060f), 3f * mm), 2.5f * mm);
            // The plate behind it, its outer corners cut back.
            float plate = Cast.Box(p, new Vector3(0f, BcPlate / 2f, -0.005f), new Vector3(0.5f, BcPlate / 2f, 0.080f), 2.5f * mm);
            float cornerCut = ((ax - 0.470f) * 0.075f + (-p.Z - 0.035f) * 0.030f) / 0.0808f;
            plate = -Cast.Union(-plate, -cornerCut, 6f * mm);
            float s = Cast.Union(bar, plate, 6f * mm);

            // Three cleats a side on the plate's ground face, angled so the pairs form chevrons pointing forward (late pattern).
            foreach (float cx in new[] { 0.085f, 0.200f, 0.315f })
            {
                float x = ax - cx + p.Z * 0.45f;
                float cleat = Cast.Box(new Vector3(x, p.Y, p.Z), new Vector3(0f, (BcPlate + BcCleat) / 2f - 0.004f, -0.003f), new Vector3(0.0125f, (BcCleat - BcPlate) / 2f + 0.004f, 0.067f), 3f * mm);
                s = Cast.Union(s, cleat, 5f * mm);
            }

            // The rear lugs round the next link's pin.
            foreach (var (i, o) in BcLugs)
            {
                float lug = Cast.CylX(p, i, o, BcPinY, -BcPinZ, BcEyeR, 2.5f * mm);
                lug = Cast.Union(lug, Cast.Box(p, new Vector3((i + o) / 2f, BcPinY, -0.090f), new Vector3((o - i) / 2f, BcEyeR - 0.001f, 0.022f), 2.5f * mm), 4f * mm);
                lug = -Cast.Union(-lug, p.Y, 1.5f * mm);                                           // flat on the running face
                lug = MathF.Max(lug, -Cast.CylX(p, -1f, 1f, BcPinY, -BcPinZ, BcPinR + 0.0006f, 0f));  // the bore
                s = Cast.Union(s, lug, 5f * mm);
            }

            // Sprocket windows through the plate near each end.
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.410f, 0.03f, 0.015f), new Vector3(0.040f, 0.08f, 0.050f), 8f * mm), 2.5f * mm);
            // Flush faces: trim the running face back to its plane, then the bar's ends.
            s = -Cast.Union(-s, p.Y, 1.5f * mm);
            s = -Cast.Union(-s, 0.5f - ax, 1.5f * mm);

            // The guide horn, tapering in both views, filleted into the plate's underside.
            float hs = Cast.PrismX(p, BcHornSide, -0.06f, 0.06f, 5f * mm);
            float hf = Cast.PrismZ(p, BcHornFront, -0.06f, 0.07f, 4f * mm);
            s = Cast.Union(s, -Cast.Union(-hs, -hf, 4f * mm), 7f * mm);
            // The horn indented on both sides (late pattern).
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.052f, -0.048f, 0.008f), new Vector3(0.022f, 0.026f, 0.026f), 6f * mm), 2f * mm);

            // The pin's bore through the bar, a counterbore for its head at each end.
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, BcPinY, BcPinZ, BcPinR + 0.0006f, 0f));
            return Cast.Cut(s, Cast.CylX(p, 0.480f, 0.6f, BcPinY, BcPinZ, 0.0175f, 0f), 1f * mm);
        }
    }
}
