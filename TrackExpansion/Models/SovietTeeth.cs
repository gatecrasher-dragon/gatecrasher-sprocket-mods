using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// The "Soviet" sprocket tooth type (user, approved on the T-72 sprocket 2026-12-28). One pressed stamping per
    /// tooth ring, bolted to a flange on the wheel:
    ///  - a flat plate on the flange, its toothed edge folded outward into a pan; the bore a plain cut;
    ///  - teeth with straight flanks opening from a round link-end gap, tapered to about half width at the tip;
    ///  - the teeth also taper in width along the axle: the outer face stays flat, the inner face rises toward the tip;
    ///  - a stadium bolt head on the plate in line with each tooth, long across the tooth; the clamping nuts sit
    ///    behind the flange, hidden, and are culled.
    /// Describe a new sprocket's ring with a <see cref="Spec"/> and call <see cref="Rings"/>; the defaults are the T-72's.
    /// Axial a is measured outward from the wheel centre; the outer ring faces +a, the inner one is its mirror.
    /// </summary>
    internal static class SovietTeeth
    {
        internal sealed class Spec
        {
            public int Teeth = 14;
            public float PitchR = 0.308f;        // centre of the link-end gaps
            public float TipR = 0.350f;
            public float GapR = 0.030f;          // round gap bottom for the link end
            public float Flank = 0.84f;          // flank slope: higher = narrower tips (0.84 = half width)
            public float TipRound = 0.008f;
            public float Bore = 0.205f;
            public float Back = 0.262f;          // axial: the plate's back face, on the flange
            public float Plate = 0.010f;         // plate thickness
            public float Top = 0.302f;           // axial: the teeth's flat outer face
            public float TaperFrom = 0.282f;     // radius where the axial taper starts
            public float TaperRise = 0.020f;     // how far the inner face rises by the tip (half the tooth's 40 mm)
            public float BoltR = 0.240f;         // bolt circle
            public float BoltLong = 0.048f, BoltWide = 0.030f, BoltH = 0.018f;
        }

        /// <summary>Both rings, meshed: the outer one at +a and its mirror at -a. Axle on x, as the kit's wheels.</summary>
        internal static Gear.Mesh Rings(Spec s, int material, bool light)
        {
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float G(Vector3 q) => Field(s, new Vector3(-q.Z, q.Y, q.X));
            float R = s.TipR + 0.008f;
            var ring = new Gear.Mesh { Current = material };
            ring.Append(Cast.Mirrored(G, new Vector3(0f, -R, -(s.Top + 0.008f)), new Vector3(R, R, -(s.Back - 0.008f)), light ? 0.0035f : 0.0015f,
                                      light ? 2500 : 15000, material, light ? 0.0004f : 0.00012f, light ? 0.90f : 0.985f, light ? 0.040f : 0.014f), turn);
            var m = new Gear.Mesh { Current = material };
            m.Append(ring, Matrix4x4.Identity);
            m.AppendMirrorX(ring);
            return m;
        }

        /// <summary>The outer ring's field; w.X axial, th = 0 a gap's centre.</summary>
        internal static float Field(Spec s, Vector3 w)
        {
            float a = w.X, r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z), th = MathF.Atan2(w.Z, w.Y);
            float teeth = Outline(s, r, th);
            static float SMax(float x, float y, float k) => -Cast.Union(-x, -y, k);
            float tr = Math.Clamp((r - s.TaperFrom) / (s.TipR - s.TaperFrom), 0f, 1f);
            float baseA = s.Back + s.TaperRise * tr * tr * (3f - 2f * tr);
            float outer = SMax(teeth, SMax(baseA - a, a - s.Top, 0.002f), 0.006f);
            outer = Cast.Cut(outer, r - s.Bore, 0.002f);
            float inner = SMax(teeth + s.Plate, baseA + s.Plate - a, 0.004f);
            float shell = SMax(outer, -inner, 0.002f);
            float S = 2f * MathF.PI / s.Teeth;
            float tb = MathF.IEEERemainder(th - S / 2f, S);
            float bx = r * MathF.Cos(tb) - s.BoltR, by = r * MathF.Sin(tb);
            float rad = s.BoltWide / 2f;
            float head2 = new Vector2(bx, MathF.Max(MathF.Abs(by) - (s.BoltLong / 2f - rad), 0f)).Length() - rad;
            float web = s.Back + s.Plate;
            float head = SMax(head2, MathF.Abs(a - (web + s.BoltH / 2f)) - s.BoltH / 2f, 0.003f);
            return Cast.Union(shell, head, 0.0008f);
        }

        /// <summary>The tooth outline in the ring's plane (negative inside the metal).</summary>
        internal static float Outline(Spec s, float r, float th)
        {
            float S = 2f * MathF.PI / s.Teeth;
            float t = MathF.IEEERemainder(th, S);
            float X = r * MathF.Cos(t), Y = MathF.Abs(r * MathF.Sin(t));
            float circle = new Vector2(X - s.PitchR, Y).Length() - s.GapR;
            float k = s.Flank;
            float wedge = MathF.Max((Y - s.GapR - (X - s.PitchR) * k) / MathF.Sqrt(1f + k * k), s.PitchR - X);
            float gap = Cast.Union(circle, wedge, 0.004f);
            return Cast.Cut(r - s.TipR, gap, s.TipRound);
        }
    }
}
