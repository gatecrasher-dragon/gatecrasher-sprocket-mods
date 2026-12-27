using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------- Soviet link

        /// <summary>sovietTrackSegment (mesh Segment00), to the vanilla mesh's proportions: 1.0 wide, pitch 0.21. Game frame:
        /// the running face at y = 0, the ground side +y, the horn toward -y; pins at z = ±0.105, y = 0.042. One steel
        /// casting after the IS-2's track (user's photos, design\vanilla\soviet-ref-is2*.webp): on the front pin a long
        /// knuckle bar each side, broad and flat on the ground face; on the back pin a centre knuckle carrying a chamfered
        /// lug and a short outer knuckle under the pin's head; between them a floored plate ribbed on the ground side by a
        /// grooved centre strut and two curved struts each side, the sprocket's window through it, and a flat end plate
        /// out to the edge. Detail sizes: one real mm is 1/500 (a 500 mm track).</summary>
        internal const float SovietWidth = 1.000f, SovietPitch = 0.210f;

        private const float SvMm = 1f / 500f;
        private const float SvPinY = 0.042f, SvPinZ = 0.105f, SvKnR = 0.046f, SvPinR = 0.019f;

        /// <summary>Knuckle spans over x ≥ 0: the front bar; the back centre knuckle and the back outer knuckle.</summary>
        private const float SvBarA = 0.100f, SvBarB = 0.400f, SvMidB = 0.094f, SvOutA = 0.406f, SvOutB = 0.482f;

        /// <summary>The sprocket's window, over x ≥ 0 (vanilla's), and its z range.</summary>
        private const float SvWinA = 0.259f, SvWinB = 0.338f, SvWinZ0 = -0.036f, SvWinZ1 = 0.044f;

        /// <summary>The plate's half length: everything between the pins stays inside ±this, clear of the neighbours' knuckles.</summary>
        private const float SvBody = 0.054f;

        internal static Gear.Mesh SovietLink() => SovietLink(false);

        internal static Gear.Mesh SovietLink(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * SvMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(SvField, new Vector3(0f, -0.135f, -0.180f), new Vector3(0.520f, 0.150f, 0.180f),
                                     h, light ? 3000 : 14000, Steel, light ? 0.0005f : 0.00035f, light ? 0.90f : 0.978f);
            m.Append(body, Matrix4x4.Identity);

            // The pin on the back line, through the centre and outer knuckles (and the next link's bar), headed past the
            // outer knuckle with a chamfered crown.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0005f, 0f), new(0.0005f, SvPinR), new(0.483f, SvPinR), new(0.483f, 0.031f), new(0.493f, 0.031f), new(0.500f, 0.024f), new(0.500f, 0f),
            };
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, SvPinY, -SvPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The chamfered lug on the back centre knuckle, in section (z, y): flat on top, sloped toward the plate.</summary>
        private static readonly Vector2[] SvLug = { new(-0.140f, 0.092f), new(-0.050f, 0.092f), new(-0.082f, 0.125f), new(-0.134f, 0.125f) };

        /// <summary>A curved strut over x ≥ 0: its centre line runs at cx at the back, stepping in by `bend` toward the front
        /// bar, as the photos' struts bend; drafted sides, a rounded top.</summary>
        private static float SvStrut(Vector3 p, float cx, float hw, float bendBy)
        {
            float mm = SvMm;
            float bend = Smooth(-0.045f, 0.050f, p.Z);
            float c = cx - bendBy * bend;
            float dx = MathF.Abs(p.X - c) - hw + (p.Y - 0.048f) * 0.12f;
            float dz = MathF.Abs(p.Z - 0.005f) - SvBody - 0.009f;   // back end clear of the next bar, front end well into this one
            float dy = MathF.Abs(p.Y - 0.048f) - 0.048f;
            const float r = 5f * SvMm;
            var q = new Vector3(MathF.Max(dx + r, 0f), MathF.Max(dy + r, 0f), MathF.Max(dz + r, 0f));
            float t = (q.Length() + MathF.Min(MathF.Max(dx + r, MathF.Max(dy + r, dz + r)), 0f) - r) * 0.93f;
            return t;
        }

        /// <summary>The link over x ≥ 0. Every join filleted, the walls drafted, as cast.</summary>
        private static float SvField(Vector3 p)
        {
            float mm = SvMm, ax = p.X;

            // The floored plate on the running side, the wheels' path; on it the pockets' floors, deepest at the back and
            // ramping up toward the front bar as in the photos.
            float s = Cast.Box(p, new Vector3(0f, 0.014f, 0f), new Vector3(0.485f, 0.014f, SvBody), 8f * mm);
            float rampTop = 0.030f + 0.030f * Smooth(-0.040f, SvBody, p.Z);
            float ramp = MathF.Max(Cast.Box(p, new Vector3(0f, 0.05f, 0f), new Vector3(0.485f, 0.05f, SvBody), 6f * mm), (p.Y - rampTop) * 0.8f);
            s = Cast.Union(s, ramp, 4f * mm);

            // The front bar: a knuckle round the pin, broad and flat on its ground face toward the plate.
            float bar = Cast.CylX(p, SvBarA, SvBarB, SvPinY, SvPinZ, SvKnR, 10f * mm);
            bar = Cast.Union(bar, Cast.Box(p, new Vector3((SvBarA + SvBarB) / 2, 0.051f, 0.090f), new Vector3((SvBarB - SvBarA) / 2, 0.051f, 0.032f), 12f * mm), 10f * mm);
            s = Cast.Union(s, bar, 12f * mm);

            // The back centre knuckle and its chamfered lug.
            float mid = Cast.CylX(p, -SvMidB, SvMidB, SvPinY, -SvPinZ, SvKnR, 10f * mm);
            mid = Cast.Union(mid, Cast.Box(p, new Vector3(0f, 0.050f, -0.088f), new Vector3(SvMidB, 0.050f, 0.036f), 10f * mm), 10f * mm);
            mid = Cast.Union(mid, Cast.PrismX(p, SvLug, -0.078f, 0.078f, 6f * mm), 10f * mm);
            s = Cast.Union(s, mid, 12f * mm);

            // The back outer knuckle under the pin's head.
            float outer = Cast.CylX(p, SvOutA, SvOutB, SvPinY, -SvPinZ, SvKnR, 10f * mm);
            outer = Cast.Union(outer, Cast.Box(p, new Vector3((SvOutA + SvOutB) / 2, 0.050f, -0.086f), new Vector3((SvOutB - SvOutA) / 2, 0.050f, 0.034f), 10f * mm), 10f * mm);
            s = Cast.Union(s, outer, 12f * mm);

            // The web closing the frame along the back of the plate.
            s = Cast.Union(s, Cast.Box(p, new Vector3(0f, 0.047f, -0.045f), new Vector3(SvBarB, 0.047f, 0.009f), 5f * mm), 8f * mm);

            // The ribs on the ground side, as the photos: a wide pocket across the centre, then a thin rib, a wide pocket and a
            // thick curved strut beside the sprocket's window each side.
            s = Cast.Union(s, SvStrut(p, 0.0775f, 0.0175f, 0.008f), 8f * mm);
            s = Cast.Union(s, SvStrut(p, 0.226f, 0.028f, 0.014f), 8f * mm);

            // The flat end plate out to the edge, joined to the bar's end and the outer knuckle.
            s = Cast.Union(s, Cast.Box(p, new Vector3(0.4115f, 0.050f, 0f), new Vector3(0.0735f, 0.050f, SvBody), 14f * mm), 12f * mm);

            // The sprocket's window, right through.
            s = Cast.Cut(s, Cast.Box(p, new Vector3((SvWinA + SvWinB) / 2, 0.05f, (SvWinZ0 + SvWinZ1) / 2), new Vector3((SvWinB - SvWinA) / 2, 0.12f, (SvWinZ1 - SvWinZ0) / 2), 9f * mm), 6f * mm);

            // The centre horn on the running side, drafted in both views, its tip rounded, its root filleted into the plate.
            float tt = Math.Clamp(-p.Y / 0.115f, 0f, 1f);
            float hx2 = ax - (0.038f - 0.018f * tt);
            float zc = -0.006f - 0.0045f * tt, hz = MathF.Abs(p.Z - zc) - (0.049f - 0.0225f * tt);
            var q = new Vector2(MathF.Max(hx2, 0f), MathF.Max(hz, 0f));
            float horn = (q.Length() + MathF.Min(MathF.Max(hx2, hz), 0f)) * 0.9f - 4f * mm;
            horn = -Cast.Union(-horn, -(-0.115f + 0.004f - p.Y), 8f * mm);
            horn = MathF.Max(horn, p.Y - 0.03f);
            s = Cast.Union(s, horn, 12f * mm);

            // Nothing past the running face but the horn: the plate's inner face flat for the wheels.
            s = MathF.Max(s, MathF.Min(-p.Y, horn + 0.001f));

            // The pins' bores through every knuckle, their mouths eased.
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, SvPinY, SvPinZ, SvPinR + 0.0015f, 0f), 2f * mm);
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, SvPinY, -SvPinZ, SvPinR + 0.0015f, 0f), 2f * mm);
            return s;
        }
    }
}
