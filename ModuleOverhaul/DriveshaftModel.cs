using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;
using T = ModuleOverhaul.Models.TurbineEngineModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Driveshaft pieces in aluminium, to the vanilla meshes' sizes (measured from the game's bundles, 2026-12-28):
    ///  - Tube: DriveShaft, radius 0.05, z 0 to 1 (the game stretches it along z).
    ///  - EndCap: DriveShaftConnection, radius 0.082, z -0.05 to 0: the flange where a shaft meets a part.
    ///  - JointCap: DriveShaftJunctionConnection, radius 0.059, z -0.05 to 0: the collar where a shaft meets a joint. Ours
    ///    runs 0.035 deeper at the joint end, into the ball.
    ///  - Joint: Junction, +-0.107 on every axis: the joint itself.
    /// Each cap is built at `at` running back along -dir for 0.05; the shaft carries on from `at` along dir.
    /// Sub ids (Bake.Driveshaft): 0 machined aluminium, 2 dark, 3 fasteners, 7 cast aluminium.
    /// </summary>
    internal static class DriveshaftModel
    {
        internal const float TubeRadius = 0.05f, CapLength = 0.05f, EndRadius = 0.082f, JointCapRadius = 0.059f, JointRadius = 0.107f, JointCapDepth = 0.035f;
        private const int Alu = 0, Dark = 2, Cast = 7;
        private static Vector2 V2(float x, float y) => new(x, y);

        internal static Mesh Tube() { var m = new Mesh(); Tube(m, Vector3.Zero, Vector3.UnitZ); return m; }
        internal static Mesh EndCap() { var m = new Mesh(); EndCap(m, Vector3.Zero, Vector3.UnitZ); return m; }
        internal static Mesh JointCap() { var m = new Mesh(); JointCap(m, Vector3.Zero, Vector3.UnitZ); return m; }
        internal static Mesh Joint() { var m = new Mesh(); Joint(m, Vector3.Zero); return m; }

        /// <summary>A plain drawn tube from a to b: nothing on it that a stretch would distort.</summary>
        internal static void Tube(Mesh m, Vector3 a, Vector3 b)
        {
            m.Current = Alu;
            E.Lathe(m, a, b - a, new[] { V2(0f, TubeRadius), V2((b - a).Length(), TubeRadius) }, 48);
        }

        /// <summary>The companion flange: a bolted disc against the part, its neck turned down to the tube with a
        /// weld collar where the tube enters.</summary>
        internal static void EndCap(Mesh m, Vector3 at, Vector3 dir)
        {
            dir = Vector3.Normalize(dir);
            var o = at - dir * CapLength;
            m.Current = Alu;
            E.Lathe(m, o, dir, new[] { V2(0f, 0.078f), V2(0.002f, EndRadius), V2(0.012f, EndRadius), V2(0.014f, 0.08f), V2(0.016f, 0.066f), V2(0.022f, 0.06f), V2(0.036f, 0.056f),
                                       V2(0.04f, 0.058f), V2(0.046f, 0.058f), V2(0.05f, 0.052f) }, 64);
            T.BoltCircle(m, o + dir * 0.014f, dir, 0.0725f, 8, 0.0042f);
        }

        /// <summary>The joint's collar: a sleeve off the joint housing, a clamp band round it, the tube entering.</summary>
        internal static void JointCap(Mesh m, Vector3 at, Vector3 dir)
        {
            dir = Vector3.Normalize(dir);
            var o = at - dir * CapLength;
            m.Current = Alu;
            // The sleeve starts JointCapDepth deeper than vanilla's 0.05 (user, 2026-12-28), so its end is always buried in the ball.
            E.Lathe(m, o, dir, new[] { V2(-JointCapDepth, JointCapRadius), V2(0.01f, JointCapRadius), V2(0.014f, 0.055f), V2(0.024f, 0.055f), V2(0.026f, 0.0585f), V2(0.038f, 0.0585f), V2(0.04f, 0.055f),
                                       V2(0.046f, 0.055f), V2(0.05f, 0.051f) }, 56);
            // The band's pinch bolt.
            var (u, w) = Frame(dir);
            m.Current = Alu;
            E.CastOBox(m, o + dir * 0.032f + u * 0.062f, w, u, dir, 0.012f, 0.006f, 0.006f);
            T.Hex(m, o + dir * 0.032f + u * 0.062f + w * 0.012f, w, 0.005f, 0.005f);
        }

        /// <summary>The joint: a cast ball housing in two halves, bolted round its seam.</summary>
        internal static void Joint(Mesh m, Vector3 c)
        {
            m.Current = Cast;
            var prof = new System.Collections.Generic.List<Vector2>();
            const float r = 0.098f;
            float tmax = MathF.Acos(0.007f / r);
            for (int i = 0; i <= 14; i++) { float t = tmax * i / 14f; prof.Add(V2(-r * MathF.Cos(t), r * MathF.Sin(t))); }
            prof.Add(V2(-0.007f, JointRadius)); prof.Add(V2(0.007f, JointRadius));   // the seam flange takes the equator
            for (int i = 14; i >= 0; i--) { float t = tmax * i / 14f; prof.Add(V2(r * MathF.Cos(t), r * MathF.Sin(t))); }
            E.Lathe(m, c, Vector3.UnitY, prof.ToArray(), 64);
            T.BoltCircle(m, c + Vector3.UnitY * 0.007f, Vector3.UnitY, 0.1025f, 10, 0.0032f);
        }

        private static (Vector3, Vector3) Frame(Vector3 d)
        {
            var u = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            return (u, Vector3.Cross(d, u));
        }

        /// <summary>A run for the preview: part flange, shaft, joint, a second shaft turned a quarter, part flange.</summary>
        internal static Mesh Demo()
        {
            var m = new Mesh();
            var c = new Vector3(0f, 0f, 0.6f + CapLength + JointRadius);
            EndCap(m, new Vector3(0f, 0f, CapLength), Vector3.UnitZ);
            Tube(m, new Vector3(0f, 0f, CapLength), new Vector3(0f, 0f, 0.6f));
            JointCap(m, new Vector3(0f, 0f, 0.6f), -Vector3.UnitZ);
            Joint(m, c);
            JointCap(m, c + Vector3.UnitX * (JointRadius + CapLength), Vector3.UnitX);
            Tube(m, c + Vector3.UnitX * (JointRadius + CapLength), c + Vector3.UnitX * 0.6f);
            EndCap(m, c + Vector3.UnitX * 0.6f, -Vector3.UnitX);
            return m;
        }
    }
}
