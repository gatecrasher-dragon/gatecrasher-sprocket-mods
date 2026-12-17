using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.ProceduralMeshGeneration;
using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Round and tube sizes of a Launcher. Length = calibre x (body calibres + grain calibres x propellant
    /// length), with fins folded so the diameter is the calibre. Tubes touch (gap 0, kept as a parameter
    /// for custom models); wall = max(4 mm, 6% of calibre).
    /// </summary>
    internal static class LauncherGeometry
    {
        internal static float TubeGap = 0f;

        internal static float BodyCalibres(Guidance g) => g == Guidance.Rocket ? 3.0f : 5.7f;

        internal static float GrainCalibres(Guidance g) => g switch
        {
            Guidance.Rocket => 14.0f,
            Guidance.Mclos => 1.2f,
            _ => 2.5f,
        };

        /// <summary>Round length in metres.</summary>
        internal static float RoundLength(LauncherSettings s, float calibreM) =>
            calibreM * (BodyCalibres(s.Guidance) + GrainCalibres(s.Guidance) * s.PropellantLength);

        internal static float Wall(float calibreM) => Math.Max(0.004f, 0.06f * calibreM);

        internal static float TubeOuterDiameter(float calibreM) => calibreM + 2f * Wall(calibreM);

        internal static float Pitch(float calibreM) => TubeOuterDiameter(calibreM) + TubeGap;

        /// <summary>Tube centre offsets (right, up) in metres, row by row from the top, left to right.</summary>
        internal static Vector2[] TubeOffsets(LauncherSettings s, float calibreM)
        {
            int n = s.EffectiveSalvo, cols = s.PerRow;
            int rows = (n + cols - 1) / cols; // rows actually used (the last may be shorter, centred)
            float p = Pitch(calibreM);
            var result = new Vector2[n];
            int i = 0;
            for (int r = 0; r < rows && i < n; r++)
            {
                int inRow = Math.Min(cols, n - r * cols);
                for (int c = 0; c < inRow; c++)
                    result[i++] = new Vector2((c - (inRow - 1) * 0.5f) * p, ((rows - 1) * 0.5f - r) * p);
            }
            return result;
        }

        /// <summary>Grid position of a tube index (row, column).</summary>

    }

    /// <summary>
    /// Procedural Launcher model. The cannon's barrel segments are built by the game into LOD meshes and a
    /// collision mesh from one MeshBuilder; on a Launcher the vanilla cylinder is replaced by the tube (or
    /// rail) block, in the same place and frame the vanilla barrel occupied, so hit boxes follow the tubes.
    /// The barrel blueprint's length is kept equal to the round length.
    /// </summary>
    internal static class LauncherModel
    {
        /// <summary>Muzzle frame of a Launcher's front barrel segment, for launch points.</summary>
        internal sealed class MuzzleFrame
        {
            public Transform Segment;
            public Vector3 Centre, Right, Up, Forward; // in the segment's local space
            public Vector2[] Offsets;
            public int Index;
        }

        internal static Cannon BuildingCannon;
        internal static CannonBlueprint BuildingBlueprint;
        private static readonly Dictionary<IntPtr, MuzzleFrame> frames = new();
        private static readonly HashSet<string> logged = new();

        internal static MuzzleFrame FrameOf(Cannon cannon) =>
            cannon != null && frames.TryGetValue(cannon.Pointer, out var f) && f.Segment != null && !f.Segment.WasCollected ? f : null;

        /// <summary>
        /// The gun line: launch point of tube 0 and the direction the tubes point before the Launcher's
        /// launch angle tilts them (what the AI aims along).
        /// </summary>
        internal static bool TryAimLine(Cannon cannon, out Vector3 position, out Vector3 direction)
        {
            if (!TryLaunchPoint(cannon, 0, out position, out direction)) return false;
            var f = FrameOf(cannon);
            int angle = 0;
            try { angle = LauncherData.Find(cannon.Blueprint)?.LaunchAngle ?? 0; } catch { }
            if (angle != 0 && f != null)
            {
                Vector3 axis = f.Segment.TransformDirection(Vector3.Cross(f.Forward, f.Up)).normalized;
                direction = (Quaternion.AngleAxis(-angle, axis) * direction).normalized;
            }
            return true;
        }

        private sealed class Tilted
        {
            public Transform T;
            public CannonBlueprint Blueprint;
            public Quaternion Base, Applied;
        }

        private static readonly Dictionary<IntPtr, Tilted> tilted = new();
        private static float nextPurge;

        /// <summary>
        /// Tilts the barrel model up by the launch angle (the tubes, their hit boxes and launch points). The
        /// model is remembered and the tilt reapplied every frame: if the game sets the model's rotation
        /// itself (it does when the designer is re-entered), that rotation becomes the new base.
        /// </summary>
        internal static void Tilt(CannonBarrelModel model, CannonBlueprint blueprint)
        {
            var t = model.transform;
            if (!tilted.TryGetValue(t.Pointer, out var e) || e.T == null || e.T.WasCollected)
            {
                e = new Tilted { T = t, Base = t.localRotation, Applied = t.localRotation };
                tilted[t.Pointer] = e;
            }
            e.Blueprint = blueprint;
            Apply(e);
        }

        private static void Apply(Tilted e)
        {
            var t = e.T;
            if (Quaternion.Angle(t.localRotation, e.Applied) > 0.01f) e.Base = t.localRotation; // the game moved it
            int angle = LauncherData.Find(e.Blueprint)?.LaunchAngle ?? 0;
            Vector3 dir = CannonBarrelSegment.MeshDirection;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            dir.Normalize();
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.9f ? Vector3.up : Vector3.forward;
            Vector3 axis = Vector3.Cross(dir, up).normalized; // rotating +angle about this lifts the muzzle
            e.Applied = e.Base * Quaternion.AngleAxis(angle, axis);
            t.localRotation = e.Applied;
        }

        /// <summary>Every frame: keep every Launcher's tilt (and its current launch angle) applied.</summary>
        internal static void KeepTilts()
        {
            if (tilted.Count == 0) return;
            List<IntPtr> gone = null;
            foreach (var kv in tilted)
            {
                var e = kv.Value;
                if (e.T == null || e.T.WasCollected || e.Blueprint == null || e.Blueprint.WasCollected) { (gone ??= new()).Add(kv.Key); continue; }
                try { Apply(e); } catch { (gone ??= new()).Add(kv.Key); }
            }
            if (gone != null) foreach (var k in gone) tilted.Remove(k);
        }

        /// <summary>World launch point and direction of a tube (index clamped to the layout).</summary>
        internal static bool TryLaunchPoint(Cannon cannon, int tube, out Vector3 position, out Vector3 direction)
        {
            position = default; direction = default;
            var f = FrameOf(cannon);
            if (f == null || f.Offsets == null || f.Offsets.Length == 0) return false;
            var o = f.Offsets[Math.Clamp(tube, 0, f.Offsets.Length - 1)];
            position = f.Segment.TransformPoint(f.Centre + f.Right * o.x + f.Up * o.y);
            direction = f.Segment.TransformDirection(f.Forward).normalized;
            return true;
        }

        /// <summary>Keeps the barrel as long as the round, one plain segment per barrel group.</summary>
        internal static void SyncBarrel(CannonBlueprint bp, LauncherSettings s)
        {
            var groups = bp.groups;
            if (groups == null || groups.Length == 0) return;
            float calibre = bp.Caliber / 1000f;
            if (calibre <= 0f) return;
            int total = (int)Math.Round(LauncherGeometry.RoundLength(s, calibre) * 1000f);
            ushort wall = (ushort)Math.Max(1, Math.Round(LauncherGeometry.Wall(calibre) * 1000f));
            int n = groups.Length;
            bool changed = false;
            for (int g = 0; g < n; g++)
            {
                var group = groups[g];
                if (group == null) continue;
                ushort len = (ushort)Math.Max(1, total / n + (g == n - 1 ? total % n : 0));
                var segs = group.segments;
                if (segs != null && segs.Length == 1 && segs[0] != null && segs[0].Length == len &&
                    segs[0].StartThickness == wall && segs[0].EndThickness == wall) continue;
                var seg = segs != null && segs.Length > 0 && segs[0] != null ? segs[0] : new BarrelSegmentBlueprint();
                seg.Length = len;
                seg.StartThickness = wall;
                seg.EndThickness = wall;
                var one = new Il2CppReferenceArray<BarrelSegmentBlueprint>(1);
                one[0] = seg;
                group.segments = one;
                changed = true;
            }
            if (changed)
            {
                bp.physicalPropertiesDirty = true;
                LauncherLog.Verb($"Model: barrel of '{LauncherData.SafeName(bp)}' set to {total} mm in {n} group(s), wall {wall} mm.");
            }
        }

        /// <summary>
        /// The Launcher's shell size follows its round: the slot's length is 3 calibres + propellant length,
        /// so the propellant length is set to make the slot (and every rack of it) as long as the round.
        /// </summary>
        internal static void SyncShell(Cannon cannon, CannonBlueprint bp, LauncherSettings s)
        {
            var slot = cannon?.ShellBlueprint;
            if (slot == null) return;
            int calibre = slot.Diameter;
            if (calibre <= 0) return;
            int total = (int)Math.Round(LauncherGeometry.RoundLength(s, calibre / 1000f) * 1000f);
            ushort prop = (ushort)Math.Clamp(total - 3 * calibre, 1, ushort.MaxValue);
            if (slot.PropellantLength == prop) return;
            ushort old = slot.PropellantLength;
            slot.PropellantLength = prop;
            try { slot.SyncPropellantLength(); } catch { }
            try { slot.MarkModified(); } catch { }
            LauncherLog.Verb($"Model: shell of '{LauncherData.SafeName(bp)}' propellant length {old} -> {prop} mm (round {total} mm).");
        }

        /// <summary>Replaces what the vanilla segment build put in the builder with the Launcher block.</summary>
        internal static void Rebuild(CannonBarrelSegment segment, MeshBuilder builder, float boreRadius, int resolution)
        {
            var cannon = BuildingCannon;
            var bp = BuildingBlueprint;
            if (cannon == null || bp == null || !Launchers.Is(cannon)) return;
            var s = LauncherData.For(bp);

            // The vanilla barrel's own frame: its axis and extent along it.
            var verts = builder.vertexBuffer;
            if (verts == null || verts.Count == 0) return;
            Vector3 dir = CannonBarrelSegment.MeshDirection;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            dir.Normalize();
            float lo = float.MaxValue, hi = float.MinValue;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < verts.Count; i++)
            {
                var v = verts[i];
                float t = Vector3.Dot(v, dir);
                if (t < lo) lo = t;
                if (t > hi) hi = t;
                sum += v;
            }
            Vector3 centre = sum / verts.Count;
            centre -= dir * Vector3.Dot(centre, dir); // axis point at t = 0
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.9f ? Vector3.up : Vector3.forward;
            up = (up - dir * Vector3.Dot(up, dir)).normalized;
            Vector3 right = Vector3.Cross(up, dir).normalized;

            float calibre = boreRadius * 2f;
            var offsets = LauncherGeometry.TubeOffsets(s, calibre);
            int sides = resolution >= 16 ? 8 : 6;

            builder.Clear();
            var mesh = new Quads(builder);
            foreach (var o in offsets)
            {
                Vector3 c = centre + right * o.x + up * o.y;
                Vector3 a = c + dir * lo, b = c + dir * hi;
                if (s.Rails) mesh.Rail(a, b, right, up, dir, calibre);
                else mesh.Tube(a, b, right, up, dir, calibre * 0.5f, LauncherGeometry.TubeOuterDiameter(calibre) * 0.5f, sides);
            }

            frames[cannon.Pointer] = BetterFrame(cannon, segment, centre + dir * hi, right, up, dir, offsets);

            string key = $"{cannon.Pointer}:{segment.index}:{resolution}:{s}:{calibre:0.000}";
            if (logged.Add(key) && logged.Count < 200)
                LauncherLog.Verb($"Model: segment {segment.index} (res {resolution}) rebuilt as {offsets.Length} {(s.Rails ? "rail" : "tube")}(s), " +
                                 $"axis {dir} from {lo:0.000} to {hi:0.000} m, centre {centre}, {builder.indicesBuffer.Count / 3} triangles.");
        }

        private static MuzzleFrame BetterFrame(Cannon cannon, CannonBarrelSegment segment, Vector3 muzzle, Vector3 right, Vector3 up, Vector3 dir, Vector2[] offsets)
        {
            // Keep the front-most segment (highest index): that is where the rounds leave.
            if (frames.TryGetValue(cannon.Pointer, out var old) && old.Segment != null && !old.Segment.WasCollected &&
                old.Index > segment.index && old.Offsets?.Length == offsets.Length)
                return old;
            return new MuzzleFrame
            {
                Segment = segment.transform, Centre = muzzle, Right = right, Up = up, Forward = dir,
                Offsets = offsets, Index = segment.index,
            };
        }

        /// <summary>Flat-shaded quads with outward faces, through the game's MeshBuilder.</summary>
        private readonly struct Quads
        {
            private readonly MeshBuilder b;
            public Quads(MeshBuilder builder) { b = builder; }

            /// <summary>Adds p0..p3 so the face points along 'outward' (Unity front face = clockwise).</summary>
            public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outward) < 0f) b.AddQuad(p3, p2, p1, p0);
                else b.AddQuad(p0, p1, p2, p3);
            }

            public void Tube(Vector3 a, Vector3 bEnd, Vector3 right, Vector3 up, Vector3 dir, float inner, float outer, int sides)
            {
                // Polygon corners are placed so the flat sides of neighbouring tubes touch.
                float step = Mathf.PI * 2f / sides;
                float ro = outer / Mathf.Cos(step * 0.5f), ri = inner / Mathf.Cos(step * 0.5f);
                for (int k = 0; k < sides; k++)
                {
                    float a0 = (k - 0.5f) * step, a1 = (k + 0.5f) * step;
                    Vector3 r0 = right * Mathf.Cos(a0) + up * Mathf.Sin(a0);
                    Vector3 r1 = right * Mathf.Cos(a1) + up * Mathf.Sin(a1);
                    Vector3 mid = (r0 + r1).normalized;
                    // outer wall
                    Quad(a + r0 * ro, a + r1 * ro, bEnd + r1 * ro, bEnd + r0 * ro, mid);
                    // bore (faces the axis)
                    Quad(a + r0 * ri, bEnd + r0 * ri, bEnd + r1 * ri, a + r1 * ri, -mid);
                    // muzzle and rear rings
                    Quad(bEnd + r0 * ri, bEnd + r0 * ro, bEnd + r1 * ro, bEnd + r1 * ri, dir);
                    Quad(a + r0 * ri, a + r1 * ri, a + r1 * ro, a + r0 * ro, -dir);
                }
            }

            public void Rail(Vector3 a, Vector3 bEnd, Vector3 right, Vector3 up, Vector3 dir, float calibre)
            {
                float wall = LauncherGeometry.Wall(calibre);
                float half = LauncherGeometry.Pitch(calibre) * 0.5f;
                // Bar the round sits on, then a web down to the bottom of the cell.
                Box(a, bEnd, right, up, dir, -calibre * 0.5f - wall * 0.5f, calibre * 0.3f, wall * 0.5f);
                float webTop = -calibre * 0.5f - wall, webBottom = -half;
                if (webBottom < webTop) Box(a, bEnd, right, up, dir, (webTop + webBottom) * 0.5f, wall * 0.5f, (webTop - webBottom) * 0.5f);
            }

            private void Box(Vector3 a, Vector3 bEnd, Vector3 right, Vector3 up, Vector3 dir, float y, float hw, float hh)
            {
                Vector3 o = up * y;
                Vector3 R = right * hw, U = up * hh;
                Vector3 a0 = a + o - R - U, a1 = a + o + R - U, a2 = a + o + R + U, a3 = a + o - R + U;
                Vector3 d = bEnd - a;
                Vector3 b0 = a0 + d, b1 = a1 + d, b2 = a2 + d, b3 = a3 + d;
                Quad(a0, a1, b1, b0, -up);
                Quad(a3, b3, b2, a2, up);
                Quad(a1, a2, b2, b1, right);
                Quad(a0, b0, b3, a3, -right);
                Quad(b0, b1, b2, b3, dir);
                Quad(a0, a3, a2, a1, -dir);
            }
        }
    }

    [HarmonyPatch(typeof(CannonBarrelModel), nameof(CannonBarrelModel.Build))]
    internal static class LauncherBarrelModelPatch
    {
        private static void Prefix(CannonBarrelModel __instance, CannonBlueprint blueprint)
        {
            LauncherModel.BuildingCannon = null;
            LauncherModel.BuildingBlueprint = null;
            try
            {
                var cannon = __instance.cannon;
                if (cannon == null || blueprint == null || !Launchers.Is(cannon)) return;
                LauncherModel.BuildingCannon = cannon;
                LauncherModel.BuildingBlueprint = blueprint;
                Launchers.NoteSlot(cannon);
                LauncherModel.SyncBarrel(blueprint, LauncherData.For(blueprint));
                LauncherModel.SyncShell(cannon, blueprint, LauncherData.For(blueprint));
            }
            catch (Exception e) { LauncherLog.Error($"Launcher barrel set-up failed: {e.Message}"); }
        }

        private static void Postfix(CannonBarrelModel __instance)
        {
            try
            {
                if (LauncherModel.BuildingCannon == null) return;
                // The single dark bore disc at the muzzle centre does not fit a tube block.
                var bore = __instance.boreModel;
                if (bore != null) bore.gameObject.SetActive(false);
                if (LauncherModel.BuildingBlueprint != null)
                {
                    LauncherData.For(LauncherModel.BuildingBlueprint);
                    LauncherModel.Tilt(__instance, LauncherModel.BuildingBlueprint);
                    try { LauncherArt.Build(LauncherModel.BuildingCannon, __instance, LauncherModel.BuildingBlueprint); }
                    catch (Exception e) { LauncherLog.Error($"Launcher art failed: {e.Message}"); }
                    LauncherSelect.Update(LauncherModel.BuildingCannon);
                }
            }
            catch (Exception e) { LauncherLog.Error($"Launcher bore hide failed: {e.Message}"); }
            finally
            {
                LauncherModel.BuildingCannon = null;
                LauncherModel.BuildingBlueprint = null;
            }
        }
    }

    [HarmonyPatch(typeof(CannonBarrelSegment), nameof(CannonBarrelSegment.Build),
        typeof(MeshBuilder), typeof(float), typeof(BarrelBlueprint), typeof(int))]
    internal static class LauncherSegmentMeshPatch
    {
        private static void Postfix(CannonBarrelSegment __instance, MeshBuilder builder, float boreRadius, int resolution)
        {
            if (LauncherModel.BuildingCannon == null) return;
            try { LauncherModel.Rebuild(__instance, builder, boreRadius, resolution); }
            catch (Exception e) { LauncherLog.Error($"Launcher mesh build failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CannonBarrelSegment), nameof(CannonBarrelSegment.BuildCap))]
    internal static class LauncherSegmentCapPatch
    {
        private static bool Prefix() => LauncherModel.BuildingCannon == null;
    }
}
