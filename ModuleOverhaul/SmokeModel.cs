using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Smoke grenade launcher (System.Numerics only: compiled into the plugin and into Prerender). A plain tube on a
    /// wider base with a bevelled edge; the open muzzle shows the dark bore and the grenade's cap inside.
    /// Built from the base centre, then centred like every part model; y up along the bore (the part is placed with its up on the surface
    /// normal), metres. Subs as PanelKit.
    /// </summary>
    internal static class SmokeModel
    {
        internal const float Length = 0.32f, Radius = 0.042f, Bore = 0.034f, BaseRadius = 0.066f, BaseHeight = 0.022f, Bevel = 0.012f;
        private const int Segs = 32;

        internal static Mesh Build()
        {
            var m = new Mesh();
            // Base: a flat foot, its top edge bevelled in to the tube.
            m.Current = Body;
            B.YCylinder(m, Vector2.Zero, BaseRadius, BaseRadius, 0f, BaseHeight - Bevel, Segs);
            B.YCylinder(m, Vector2.Zero, BaseRadius, Radius + 0.004f, BaseHeight - Bevel, BaseHeight, Segs);
            B.YDisc(m, Vector2.Zero, 0f, BaseRadius, 0f, Segs);   // underside, on the surface
            // Tube, a thin reinforcing band near the muzzle, and the muzzle lip.
            B.YCylinder(m, Vector2.Zero, Radius, Radius, BaseHeight, Length - 0.03f, Segs);
            B.YCylinder(m, Vector2.Zero, Radius + 0.003f, Radius + 0.003f, Length - 0.03f, Length - 0.012f, Segs);
            B.YDisc(m, Vector2.Zero, Radius, Radius + 0.003f, Length - 0.03f, Segs);
            B.YCylinder(m, Vector2.Zero, Radius, Radius, Length - 0.012f, Length, Segs);
            B.YDisc(m, Vector2.Zero, Bore, Radius, Length, Segs);
            // Bore: the inner wall (dark) down to the grenade's cap.
            m.Current = Black;
            B.YCylinder(m, Vector2.Zero, Bore, Bore, Length - 0.06f, Length, Segs);
            FlipLast(m, Segs * 6);
            m.Current = Dark;
            B.YDisc(m, Vector2.Zero, 0f, Bore, Length - 0.06f, Segs);
            return FcsModel.Centred(m);
        }

        /// <summary>Turns the last n vertices' normals and winding inward (the bore wall is seen from inside).</summary>
        private static void FlipLast(Mesh m, int n)
        {
            n = Math.Min(n, m.P.Count);
            int v0 = m.P.Count - n;
            for (int i = v0; i < m.P.Count; i++) m.N[i] = -m.N[i];
            for (int t = m.T.Count - 3; t >= 0; t -= 3)
            {
                if (m.T[t] < v0) break;
                (m.T[t + 1], m.T[t + 2]) = (m.T[t + 2], m.T[t + 1]);
            }
        }

        /// <summary>The bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 Size() => new(BaseRadius * 2f, Length, BaseRadius * 2f);
    }
}
