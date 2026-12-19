using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>How a destroyed piece is shown.</summary>
    internal enum DestroyMethod
    {
        /// <summary>Swap to a destroyed variant and animate it with scripted motion (hinges, throws, squashes). No physics.</summary>
        Swap,
        /// <summary>Loose pieces become physics props (rigidbodies) that fall and are removed after a while.</summary>
        Physics,
        /// <summary>Each destruction picks one of the two.</summary>
        Random,
    }

    /// <summary>
    /// Destroyed looks for ERA tiles and their decorations (design §4e). A destroyed look is a list of variants per
    /// look key ("era.Kontakt1", "era.Custom", "decoration", …); each destruction draws the next variant from a
    /// shuffled bag so the same variant does not show up twice in a row and repeats are spread out. A variant
    /// builds pieces: meshes placed in an unscaled frame at the destroyed object (metres, origin at the object's
    /// origin, axes along it), each with an optional scripted animation. Placeholder variants are built from
    /// cubes (tiles) or a copy of the decoration's own mesh; a real destroyed model plugs in as another variant
    /// whose pieces carry that model's mesh.
    /// The physics method is kept as an alternative: <see cref="EraLook"/> (tiles) and
    /// <see cref="DecorationPhysics"/> (decorations).
    /// </summary>
    internal static class DestroyedLooks
    {
        internal static ConfigEntry<DestroyMethod> TileMethod, DecorationMethod;

        internal static void Bind(ConfigFile cfg)
        {
            TileMethod = cfg.Bind("ERA", "Destroyed tile look", DestroyMethod.Swap, "Swap: animated destroyed model. Physics: debris props. Random: either.");
            DecorationMethod = cfg.Bind("ERA", "Destroyed decoration look", DestroyMethod.Swap, "Swap: animated destroyed model. Physics: debris props. Random: either.");
        }

        internal static bool UsePhysics(DestroyMethod m) => m == DestroyMethod.Physics || (m == DestroyMethod.Random && rng.NextDouble() < 0.5);

        // ---- variants ----

        /// <summary>What a variant gets to build from.</summary>
        internal sealed class Context
        {
            /// <summary>Unscaled frame at the destroyed object (child of it, so it rides with the vehicle).</summary>
            internal Transform Frame;
            /// <summary>Size of the object's box in metres, in Frame axes (tiles: origin at the bottom face centre).</summary>
            internal Vector3 Size;
            /// <summary>The object's own mesh, in Frame space (decorations), else null.</summary>
            internal Mesh SourceMesh;
            internal Material Material;
            internal int Layer;
            /// <summary>The vehicle's rigidbody (thrown pieces inherit its velocity), may be null.</summary>
            internal Rigidbody Hull;
            /// <summary>0..1, varies each destruction (small angle / speed variations within a variant).</summary>
            internal float Jitter;
        }

        internal sealed class Variant
        {
            internal string Name;
            internal Action<Context> Build;
        }

        private static readonly Dictionary<string, List<Variant>> variants = new();
        private static readonly Dictionary<string, List<int>> bags = new();
        private static readonly Dictionary<string, int> lastDrawn = new();
        private static readonly System.Random rng = new();

        internal static void Add(string key, string name, Action<Context> build)
        {
            if (!variants.TryGetValue(key, out var list)) variants[key] = list = new List<Variant>();
            list.Add(new Variant { Name = name, Build = build });
            bags.Remove(key);
        }

        /// <summary>The next variant for this key (falls back to "default" variants of the key's family, e.g. "era").</summary>
        internal static Variant Draw(string key)
        {
            if (!variants.TryGetValue(key, out var list) || list.Count == 0)
            {
                int dot = key.IndexOf('.');
                if (dot < 0 || !variants.TryGetValue(key.Substring(0, dot), out list) || list.Count == 0) return null;
                key = key.Substring(0, dot);
            }
            if (!bags.TryGetValue(key, out var bag) || bag.Count == 0)
            {
                bag = new List<int>();
                for (int i = 0; i < list.Count; i++) bag.Add(i);
                for (int i = bag.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (bag[i], bag[j]) = (bag[j], bag[i]); }
                // No immediate repeat across a refill.
                if (bag.Count > 1 && lastDrawn.TryGetValue(key, out int last) && bag[bag.Count - 1] == last)
                    (bag[0], bag[bag.Count - 1]) = (bag[bag.Count - 1], bag[0]);
                bags[key] = bag;
            }
            int pick = bag[bag.Count - 1];
            bag.RemoveAt(bag.Count - 1);
            lastDrawn[key] = pick;
            return list[pick];
        }

        /// <summary>Builds the next variant for this key at the object. Returns the variant's name, or null.</summary>
        /// <summary>unscaled: build in metres in a frame with no world scale (box pieces); false: in the object's own
        /// frame, scale included (pieces that copy the object's mesh).</summary>
        internal static string Show(string key, Transform at, Vector3 sizeM, Mesh source, Material material, int layer, Rigidbody hull, bool unscaled = true)
        {
            var v = Draw(key);
            if (v == null || at == null) return null;
            var ctx = new Context
            {
                Frame = unscaled ? UnscaledFrame(at) : OwnFrame(at), Size = sizeM, SourceMesh = source, Material = material, Layer = layer, Hull = hull,
                Jitter = (float)rng.NextDouble(),
            };
            v.Build(ctx);
            return v.Name;
        }

        /// <summary>A child of the object with no scale of its own in the world, so pieces are sized in metres and
        /// hinges do not shear under a stretched part.</summary>
        internal static Transform UnscaledFrame(Transform at)
        {
            var go = new GameObject("destroyed look");
            var t = go.transform;
            t.SetParent(at, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            var ls = at.lossyScale;
            t.localScale = new Vector3(Inv(ls.x), Inv(ls.y), Inv(ls.z));
            return t;
        }

        internal static Transform OwnFrame(Transform at)
        {
            var t = new GameObject("destroyed look").transform;
            t.SetParent(at, false);
            return t;
        }

        private static float Inv(float v) => Mathf.Abs(v) < 1e-6f ? 1f : 1f / v;

        // ---- piece helpers for variants ----

        private static Mesh cube;

        /// <summary>A box piece (min..max in Frame space) under a parent (Frame or a pivot).</summary>
        internal static GameObject Box(Context c, Transform parent, Vector3 min, Vector3 max, string name = "piece")
        {
            cube ??= CubeMesh();
            var go = MeshPiece(c, parent, cube, name);
            go.transform.localPosition = (min + max) * 0.5f;
            go.transform.localScale = max - min;
            return go;
        }

        internal static GameObject MeshPiece(Context c, Transform parent, Mesh mesh, string name)
        {
            var go = new GameObject(name);
            go.layer = c.Layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (c.Material != null) r.sharedMaterial = c.Material;
            return go;
        }

        /// <summary>A pivot at a point of the frame, for hinge animations.</summary>
        internal static Transform Pivot(Context c, Vector3 at)
        {
            var t = new GameObject("pivot").transform;
            t.SetParent(c.Frame, false);
            t.localPosition = at;
            return t;
        }

        /// <summary>Moves a piece under a pivot, keeping its place.</summary>
        internal static void Hang(GameObject piece, Transform pivot) => piece.transform.SetParent(pivot, true);

        private static Mesh CubeMesh()
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var m = tmp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.Destroy(tmp);
            return m;
        }

        // ---- scripted animations (no physics) ----

        private abstract class Anim
        {
            internal Transform T;
            internal float Start, Duration;
            /// <summary>Applies the pose at time u (0..1 of Duration); returns false when finished.</summary>
            internal abstract void Pose(float u);
            internal virtual void End() { }
        }

        private sealed class HingeAnim : Anim
        {
            internal Vector3 Axis; internal float Angle;
            internal override void Pose(float u) => T.localRotation = Quaternion.AngleAxis(Angle * EaseOutBack(u), Axis);
        }

        private sealed class ScaleAnim : Anim
        {
            internal Vector3 From, To;
            internal override void Pose(float u) => T.localScale = Vector3.LerpUnclamped(From, To, EaseOutBack(u));
        }

        private sealed class ThrowAnim : Anim
        {
            internal Vector3 P0, V, Spin; internal Quaternion R0; internal Vector3 S0;
            internal override void Pose(float u)
            {
                float t = u * Duration;
                T.position = P0 + V * t + 0.5f * Physics.gravity * t * t;
                T.rotation = Quaternion.Euler(Spin * t) * R0;
                float fade = Mathf.Clamp01((1f - u) / 0.3f);              // shrinks away over the last 30%
                T.localScale = S0 * fade;
            }
            internal override void End() { if (T != null) UnityEngine.Object.Destroy(T.gameObject); }
        }

        private static readonly List<Anim> running = new();

        /// <summary>Swings a pivot about a local axis by angle degrees (eases out with a small overshoot).</summary>
        internal static void Hinge(Transform pivot, Vector3 axis, float angle, float duration) =>
            running.Add(new HingeAnim { T = pivot, Axis = axis, Angle = angle, Duration = Mathf.Max(0.01f, duration), Start = Time.time });

        internal static void Squash(Transform t, Vector3 from, Vector3 to, float duration)
        {
            t.localScale = from;
            running.Add(new ScaleAnim { T = t, From = from, To = to, Duration = Mathf.Max(0.01f, duration), Start = Time.time });
        }

        /// <summary>Detaches a piece and flies it on a ballistic arc (world space, inherits the hull's velocity),
        /// spinning, then shrinks it away and removes it. No collider, no rigidbody.</summary>
        internal static void Throw(Context c, GameObject piece, Vector3 localDirection, float speed, float spinDeg, float lifetime)
        {
            var t = piece.transform;
            Vector3 worldScale = t.lossyScale;
            t.SetParent(null, true);
            t.localScale = worldScale;
            Vector3 inherited = c.Hull != null ? c.Hull.GetPointVelocity(t.position) : Vector3.zero;
            var dir = c.Frame.TransformDirection(localDirection).normalized;
            var spin = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 2f * spinDeg;
            running.Add(new ThrowAnim
            {
                T = t, P0 = t.position, R0 = t.rotation, S0 = worldScale, V = inherited + dir * speed, Spin = spin,
                Duration = Mathf.Max(0.1f, lifetime), Start = Time.time,
            });
        }

        /// <summary>Advances every running animation (called every frame).</summary>
        internal static void Tick()
        {
            if (running.Count == 0) return;
            float now = Time.time;
            for (int i = running.Count - 1; i >= 0; i--)
            {
                var a = running[i];
                if (a.T == null || !a.T) { running.RemoveAt(i); continue; }
                float u = Mathf.Clamp01((now - a.Start) / a.Duration);
                try { a.Pose(u); } catch { }
                if (u >= 1f) { try { a.End(); } catch { } running.RemoveAt(i); }
            }
        }

        private static float EaseOutBack(float u)
        {
            const float c1 = 1.4f, c3 = c1 + 1f;
            float x = u - 1f;
            return 1f + c3 * x * x * x + c1 * x * x;
        }

        internal static float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ---- materials ----

        /// <summary>A darkened copy of a material (copied, not a property block: the overlay code may overwrite blocks).</summary>
        internal static Material Scorched(Renderer source, float darken)
        {
            try
            {
                var m = source != null ? source.sharedMaterial : null;
                if (m == null) return null;
                var copy = new Material(m) { name = m.name + " (destroyed)" };
                float k = Mathf.Clamp01(darken);
                if (copy.HasProperty("_BaseColor")) copy.SetColor("_BaseColor", copy.GetColor("_BaseColor") * new Color(k, k, k, 1f));
                return copy;
            }
            catch { return null; }
        }

        // ---- the placeholder variants ----

        internal static void RegisterDefaults()
        {
            // ERA tiles ("era" = every type; add "era.Kontakt5" etc. for type-specific models). Frame origin: the
            // bottom face centre; Size: the block in metres.
            Add("era", "cover hinged open", c =>
            {
                var s = c.Size;
                Remnant(c);
                float h = s.y * 0.15f, top = s.y - h;
                // The cover swings up about one long edge, as if blown open on that edge.
                float side = c.Jitter < 0.5f ? 1f : -1f;
                var pivot = Pivot(c, new Vector3(0f, top, side * s.z * 0.5f));
                var cover = Box(c, c.Frame, new Vector3(-s.x * 0.5f, top, -s.z * 0.5f), new Vector3(s.x * 0.5f, top + h, s.z * 0.5f), "cover");
                Hang(cover, pivot);
                Hinge(pivot, Vector3.right, side * Rand(95f, 125f), 0.22f);
            });
            Add("era", "cover split", c =>
            {
                var s = c.Size;
                Remnant(c);
                float h = s.y * 0.15f, top = s.y - h;
                for (int k = -1; k <= 1; k += 2)
                {
                    var pivot = Pivot(c, new Vector3(k * s.x * 0.5f, top, 0f));
                    var half = Box(c, c.Frame, new Vector3(k < 0 ? -s.x * 0.5f : 0f, top, -s.z * 0.5f),
                                   new Vector3(k < 0 ? 0f : s.x * 0.5f, top + h, s.z * 0.5f), "cover half");
                    Hang(half, pivot);
                    Hinge(pivot, Vector3.forward, -k * Rand(70f, 110f), 0.2f);
                }
            });
            Add("era", "cover thrown", c =>
            {
                var s = c.Size;
                Remnant(c);
                float h = s.y * 0.15f;
                var cover = Box(c, c.Frame, new Vector3(-s.x * 0.5f, s.y - h, -s.z * 0.5f), new Vector3(s.x * 0.5f, s.y, s.z * 0.5f), "cover");
                Throw(c, cover, new Vector3(Rand(-0.3f, 0.3f), 1f, Rand(-0.3f, 0.3f)), Rand(5f, 9f), 540f, 1.6f);
            });
            Add("era", "walls peeled", c =>
            {
                var s = c.Size;
                Remnant(c);
                float wall = Mathf.Min(s.x, s.z) * 0.06f, h = s.y * 0.45f, base0 = s.y * 0.2f;
                // Four side-wall stubs folding outward from the back plate.
                (Vector3 at, Vector3 min, Vector3 max, Vector3 axis)[] walls =
                {
                    (new Vector3(0f, base0, s.z * 0.5f), new Vector3(-s.x * 0.5f, base0, s.z * 0.5f - wall), new Vector3(s.x * 0.5f, base0 + h, s.z * 0.5f), Vector3.right),
                    (new Vector3(0f, base0, -s.z * 0.5f), new Vector3(-s.x * 0.5f, base0, -s.z * 0.5f), new Vector3(s.x * 0.5f, base0 + h, -s.z * 0.5f + wall), -Vector3.right),
                    (new Vector3(s.x * 0.5f, base0, 0f), new Vector3(s.x * 0.5f - wall, base0, -s.z * 0.5f), new Vector3(s.x * 0.5f, base0 + h, s.z * 0.5f), -Vector3.forward),
                    (new Vector3(-s.x * 0.5f, base0, 0f), new Vector3(-s.x * 0.5f, base0, -s.z * 0.5f), new Vector3(-s.x * 0.5f + wall, base0 + h, s.z * 0.5f), Vector3.forward),
                };
                foreach (var w in walls)
                {
                    var pivot = Pivot(c, w.at);
                    var piece = Box(c, c.Frame, w.min, w.max, "wall");
                    Hang(piece, pivot);
                    Hinge(pivot, w.axis, Rand(45f, 80f), 0.18f);
                }
            });

            // Decorations: a copy of the player's own plate mesh, in the plate's renderer frame.
            Add("decoration", "peeled back", c =>
            {
                if (c.SourceMesh == null) return;
                var b = c.SourceMesh.bounds;
                // Hinge along one edge of the plate's base, chosen per destruction.
                bool alongX = c.Jitter < 0.5f;
                float sign = (c.Jitter * 4f) % 2f < 1f ? 1f : -1f;
                var edge = alongX ? new Vector3(b.center.x, b.min.y, b.center.z + sign * b.extents.z)
                                  : new Vector3(b.center.x + sign * b.extents.x, b.min.y, b.center.z);
                var pivot = Pivot(c, edge);
                var copy = MeshPiece(c, c.Frame, c.SourceMesh, "decoration");
                Hang(copy, pivot);
                Hinge(pivot, alongX ? Vector3.right : Vector3.forward, (alongX ? sign : -sign) * Rand(60f, 110f), 0.25f);
            });
            Add("decoration", "blown off", c =>
            {
                if (c.SourceMesh == null) return;
                var copy = MeshPiece(c, c.Frame, c.SourceMesh, "decoration");
                Throw(c, copy, new Vector3(Rand(-0.4f, 0.4f), 1f, Rand(-0.4f, 0.4f)), Rand(4f, 8f), 360f, 1.8f);
            });
            Add("decoration", "crumpled", c =>
            {
                if (c.SourceMesh == null) return;
                var b = c.SourceMesh.bounds;
                // Squashed toward its base: a pivot at the base centre scales the copy down.
                var pivot = Pivot(c, new Vector3(b.center.x, b.min.y, b.center.z));
                var copy = MeshPiece(c, c.Frame, c.SourceMesh, "decoration");
                Hang(copy, pivot);
                Squash(pivot, Vector3.one, new Vector3(Rand(0.8f, 0.95f), Rand(0.25f, 0.45f), Rand(0.8f, 0.95f)), 0.15f);
            });
            Add("decoration", "gone", c => { });
        }

        /// <summary>The tile's back plate, left in place (bottom 20% of the block).</summary>
        private static void Remnant(Context c)
        {
            var s = c.Size;
            Box(c, c.Frame, new Vector3(-s.x * 0.5f, 0f, -s.z * 0.5f), new Vector3(s.x * 0.5f, s.y * 0.2f, s.z * 0.5f), "remnant");
        }
    }

    /// <summary>The physics method for decorations: a copy of the plate mesh as a falling prop (box collider from its
    /// bounds, inherits the hull's velocity, ignores the hull's colliders), removed after a while.</summary>
    internal static class DecorationPhysics
    {
        internal static void Throw(Transform at, Mesh mesh, Material material, int layer, Rigidbody hull, float speed, float lifetime)
        {
            if (at == null || mesh == null) return;
            var go = new GameObject("decoration debris");
            go.layer = layer;
            go.transform.SetPositionAndRotation(at.position, at.rotation);
            go.transform.localScale = at.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (material != null) r.sharedMaterial = material;
            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.01f);
            var body = go.AddComponent<Rigidbody>();
            body.mass = 5f;
            Vector3 inherited = hull != null ? hull.GetPointVelocity(go.transform.position) : Vector3.zero;
            body.velocity = inherited + at.up * speed;
            body.angularVelocity = UnityEngine.Random.insideUnitSphere * 10f;
            if (hull != null)
                foreach (var c in hull.GetComponentsInChildren<Collider>(true))
                    if (c != null) Physics.IgnoreCollision(box, c, true);
            UnityEngine.Object.Destroy(go, lifetime);
        }
    }
}
