using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------- T66 link

        /// <summary>t66TrackBeltSegment (mesh T66TrackBeltSegment), to the vanilla mesh's proportions, detailed after the user's
        /// photos (design\vanilla\t66-ref-*.png): 0.587 wide, pitch 0.146, 0.057 thick. Game frame: the running face at y = 0,
        /// the ground side +y, the horn toward -y; pins at z = ±0.073, y = 0.026. One steel casting: on the front pin a long
        /// bar each side under one grouser bowed forward mid-half, stepping back and lower across the centre (user: the halves
        /// joined, dipping under the pin cutout); on the back pin a centre knuckle carrying a raised block (in the next
        /// link's cutout) and an open-frame end connector each side with a bolt head over the joint;
        /// between them a plate with a row of deep cells behind the grouser; a drafted horn pierced along the track. Bare steel
        /// (vanilla maps: TrackBeltSegment_German).
        /// Detail sizes: one detail mm is 0.0012, so the fillets span several mesh cells.</summary>
        internal const float T66Width = 0.587f, T66Pitch = 0.146f;

        private const float T6Mm = 0.0012f;
        private const float T6PinY = 0.026f, T6PinZ = 0.073f, T6KnR = 0.0245f, T6PinR = 0.0085f;
        private const float T6BarA = 0.047f, T6BarB = 0.230f, T6MidB = 0.042f, T6EndA = 0.236f, T6EndB = 0.2915f;
        private const float T6Face = 0.044f, T6Cleat = 0.057f, T6Floor = 0.016f;
        private const float T6Front = 0.046f, T6Back = -0.042f;

        /// <summary>The ladder's cells over x ≥ 0 (vanilla's ribs at 0.097, 0.139 and 0.177).</summary>
        private static readonly (float A, float B)[] T6Cells = { (0.052f, 0.093f), (0.101f, 0.135f), (0.143f, 0.173f), (0.181f, 0.225f) };

        internal static Gear.Mesh T66Link() => T66Link(false);

        internal static Gear.Mesh T66Link(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 20;
            float h = 0.6f * 0.002f;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(T6Field, new Vector3(0f, -0.105f, -0.115f), new Vector3(0.315f, 0.080f, 0.115f),
                                     h, light ? 2500 : 12000, Steel, light ? 0.00025f : 0.00008f, light ? 0.90f : 0.985f);
            m.Append(body, Matrix4x4.Identity);

            // The pin on the back line through the centre knuckle, the next link's bars and the end blocks, its round head
            // proud of the end block with a chamfered crown.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0003f, 0f), new(0.0003f, T6PinR), new(0.2805f, T6PinR), new(0.2805f, 0.0115f), new(0.2905f, 0.0115f), new(0.2935f, 0.0085f), new(0.2935f, 0f),
            };
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, T6PinY, -T6PinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The link over x ≥ 0. Every join filleted, the walls drafted, as cast.</summary>
        private static float T6Field(Vector3 p)
        {
            float mm = T6Mm, ax = p.X;

            // The plate: running face flat at y = 0, ground face at T6Face.
            float s = Cast.Box(p, new Vector3(0f, T6Face / 2, (T6Front + T6Back) / 2), new Vector3(T6EndA, T6Face / 2, (T6Front - T6Back) / 2), 3f * mm);

            // The front bar: a knuckle round the pin each side, merged into the plate's front edge.
            float bar = Cast.CylX(p, T6BarA, T6BarB, T6PinY, T6PinZ, T6KnR, 4f * mm);
            bar = Cast.Union(bar, Cast.Box(p, new Vector3((T6BarA + T6BarB) / 2, T6Face / 2, 0.058f), new Vector3((T6BarB - T6BarA) / 2, T6Face / 2, 0.016f), 4f * mm), 4f * mm);
            s = Cast.Union(s, bar, 5f * mm);

            // The grouser over the front bar (user's photos): one raised bar right across, bowed forward in the middle of each
            // half; at the centre it steps back and dips lower, behind the cutout where the next link's centre knuckle and
            // its block sit (user: the halves joined); drafted, its crown and ends rounded.
            float u = Math.Clamp((ax - T6BarA) / (T6BarB - T6BarA), 0f, 1f), side = Smooth(0.036f, 0.068f, ax);
            float gc = 0.034f + 0.025f * side + 0.016f * MathF.Sin(MathF.PI * u), gw = 0.012f + 0.001f * side;
            float crown = 0.050f + 0.007f * side;
            float gz = (MathF.Abs(p.Z - gc) - gw + (p.Y - crown) * 0.10f) * 0.85f;
            float gx = ax - T6BarB + 0.002f;
            float gy = p.Y - crown;
            const float gr = 4f * T6Mm;
            var gq = new Vector3(MathF.Max(gx + gr, 0f), MathF.Max(gy + gr, 0f), MathF.Max(gz + gr, 0f));
            float grouser = gq.Length() + MathF.Min(MathF.Max(gx + gr, MathF.Max(gy + gr, gz + gr)), 0f) - gr;
            grouser = MathF.Max(grouser, -p.Y);
            s = Cast.Union(s, grouser, 5f * mm);

            // The back centre knuckle, carrying the raised centre block that sits in the next link's grouser cutout.
            float mid = Cast.CylX(p, -T6MidB, T6MidB, T6PinY, -T6PinZ, T6KnR, 4f * mm);
            mid = Cast.Union(mid, Cast.Box(p, new Vector3(0f, T6Face / 2, -0.058f), new Vector3(T6MidB, T6Face / 2, 0.016f), 4f * mm), 4f * mm);
            mid = Cast.Union(mid, Cast.Box(p, new Vector3(0f, 0.0275f, -0.073f), new Vector3(0.039f, 0.0275f, 0.021f), 5f * mm), 4f * mm);
            s = Cast.Union(s, mid, 5f * mm);

            // The end connectors: an open frame from the back knuckle to the plate's front edge, a round bolt head on its
            // ground face over the joint.
            float end = Cast.CylX(p, T6EndA, T6EndB, T6PinY, -T6PinZ, T6KnR, 4f * mm);
            end = Cast.Union(end, Cast.Box(p, new Vector3((T6EndA + T6EndB) / 2, 0.0255f, (-T6PinZ + T6Front) / 2), new Vector3((T6EndB - T6EndA) / 2, 0.0255f, (T6Front + T6PinZ) / 2), 4f * mm), 4f * mm);
            end = Cast.Cut(end, Cast.Box(p, new Vector3(0.264f, 0.03f, -0.006f), new Vector3(0.0155f, 0.05f, 0.033f), 4f * mm), 3f * mm);
            float bolt = MathF.Max(MathF.Sqrt(MathF.Pow(ax - 0.2635f, 2) + MathF.Pow(p.Z + T6PinZ, 2)) - 0.0095f, MathF.Abs(p.Y - 0.051f) - 0.0045f);
            bolt = -Cast.Union(-bolt, -(MathF.Sqrt(MathF.Pow(ax - 0.2635f, 2) + MathF.Pow(p.Z + T6PinZ, 2)) + (p.Y - 0.0555f) - 0.0075f), 1.5f * mm);
            end = Cast.Union(end, bolt, 2.5f * mm);
            s = Cast.Union(s, end, 5f * mm);

            // The cells behind the grouser: deep, drafted, thin ribs between, walls front and back.
            float cells = float.MaxValue;
            foreach (var (a, b) in T6Cells)
                cells = MathF.Min(cells, Cast.Box(p, new Vector3((a + b) / 2, T6Face, -0.001f), new Vector3((b - a) / 2 + (p.Y - T6Floor) * 0.06f, T6Face - T6Floor, 0.034f + (p.Y - T6Floor) * 0.06f), 3f * mm));
            s = Cast.Cut(s, cells, 2f * mm);

            // The horn on the running side: drafted in both views, pierced along the track by a drafted window, its tip
            // and edges rounded, its root filleted into the plate.
            float tt = Math.Clamp(-p.Y / 0.089f, 0f, 1f);
            float hw = 0.047f - 0.009f * tt, zc = -0.0095f - 0.0000f * tt, hz = 0.0325f - 0.0115f * tt;
            const float er = 3.5f * T6Mm;   // the horn's edge radius: several mesh cells, so its flat faces shade clean
            float hx = ax - hw + er, hzz = MathF.Abs(p.Z - (zc + 0.0005f * tt)) - hz + er;
            var q = new Vector2(MathF.Max(hx, 0f), MathF.Max(hzz, 0f));
            float horn = (q.Length() + MathF.Min(MathF.Max(hx, hzz), 0f) - er) * 0.95f;
            horn = -Cast.Union(-horn, -(-0.0925f + 0.003f - p.Y), 3f * mm);
            horn = MathF.Max(horn, p.Y - 0.02f);
            float wt = Math.Clamp((-p.Y - 0.017f) / 0.055f, 0f, 1f);
            float win = MathF.Max(ax - (0.0265f - 0.0045f * wt), MathF.Max(p.Y + 0.017f, -0.072f - p.Y));
            horn = Cast.Cut(horn, win - 3f * mm, 3f * mm);
            s = Cast.Union(s, horn, 5f * mm);

            // Nothing past the running face but the horn: the plate's inner face flat for the wheels.
            s = MathF.Max(s, MathF.Min(-p.Y, horn + 0.0005f));

            // The pins' bores through every knuckle, their mouths eased.
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, T6PinY, T6PinZ, T6PinR + 0.001f, 0f), 1f * mm);
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, T6PinY, -T6PinZ, T6PinR + 0.001f, 0f), 1f * mm);
            return s;
        }
    }
}
