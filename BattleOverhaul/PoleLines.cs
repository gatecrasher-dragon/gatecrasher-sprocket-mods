using System;
using System.Collections.Generic;
using System.IO;
using Sprocket.TreeDestruction;
using UnityEngine;
using UnityEngine.Rendering;

namespace BattleOverhaul
{
    /// <summary>
    /// Telephone poles and their wires, once placed (RoadProps places them):
    ///   - Health: a shell that hits a pole, or HE that bursts near it, wears it down (house damage units). At zero it
    ///     snaps near the base with a burst of splinters and a crack: the stump stays (much easier to push over than the
    ///     pole was), the rest becomes a physics body that topples away from the hit, and after a minute it sinks into
    ///     the ground and is gone.
    ///   - Wires: each of the four wires of a span hangs from both poles. When one pole breaks or is knocked flat, the wire
    ///     lets go at that end and swings down limp from the other pole; when both ends go, it drops to the ground. A
    ///     verlet rope (gravity, length, the ground) gives the motion; spans sleep while nothing moves.
    /// </summary>
    internal static class PoleLines
    {
        public const float WireY = 7.86f, CrossY = 7.7f, BreakY = 0.95f, Height = 8.3f;
        private static readonly float[] WireX = { -0.75f, -0.3f, 0.3f, 0.75f };
        private const float Hp = 150f, KnockAngle = 25f, SinkAfter = 60f;
        private const int Pts = 17;

        internal sealed class Pole
        {
            public Transform T; public GameObject Look, Stump; public Quaternion Rest; public float Hp = PoleLines.Hp;
            public bool Down; public readonly List<(Span s, bool a)> Ends = new();
            public Vector3 Attach(int w) => T.TransformPoint(new Vector3(WireX[w], WireY, 0f));
        }

        internal sealed class Span
        {
            public Pole A, B; public bool AttA = true, AttB = true, Awake; public float Still;
            public readonly Vector3[][] P = new Vector3[4][], Old = new Vector3[4][]; public readonly float[] Seg = new float[4];
            public Mesh Mesh; public Vector3[] LastA = new Vector3[4], LastB = new Vector3[4];
        }

        private static readonly List<Pole> poles = new();
        private static readonly List<Span> spans = new();
        private static readonly Dictionary<int, Pole> byCollider = new();
        private static readonly List<(GameObject go, Rigidbody rb, float t)> tops = new();
        private static MapGen gen; private static float baseY;
        private static Mesh topMesh; private static Material[] topMats;
        private static Material wireMat;
        private static readonly List<AudioClip> cracks = new();
        private static bool cracksTried;
        public static int Broken, Hits;

        public static void Begin(MapGen g, float by)
        {
            poles.Clear(); spans.Clear(); byCollider.Clear(); tops.Clear(); gen = g; baseY = by; Broken = Hits = 0;
        }

        /// <summary>The piece that falls when a pole breaks (the pole asset's @top), and its materials.</summary>
        public static void SetTop(Mesh mesh, Material[] mats) { topMesh = mesh; topMats = mats; }

        public static Pole AddPole(GameObject go)
        {
            var p = new Pole { T = go.transform, Rest = go.transform.rotation, Look = go.transform.Find("pole")?.gameObject, Stump = go.transform.Find("stump")?.gameObject };
            if (p.Stump != null) p.Stump.SetActive(false);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) byCollider[c.GetInstanceID()] = p;
            poles.Add(p);
            return p;
        }

        public static Span AddSpan(Pole a, Pole b, Transform parent)
        {
            if (WireMat() == null) return null;
            var s = new Span { A = a, B = b };
            for (int w = 0; w < 4; w++)
            {
                s.P[w] = new Vector3[Pts]; s.Old[w] = new Vector3[Pts];
                Vector3 p0 = a.Attach(w), p1 = b.Attach(w);
                float len = 0f;
                for (int k = 0; k < Pts; k++)
                {
                    float t = k / (Pts - 1f);
                    s.P[w][k] = s.Old[w][k] = Vector3.Lerp(p0, p1, t) + Vector3.down * (0.4f * 4f * t * (1f - t)); // the hang as strung
                    if (k > 0) len += Vector3.Distance(s.P[w][k], s.P[w][k - 1]);
                }
                s.Seg[w] = len / (Pts - 1);
                s.LastA[w] = p0; s.LastB[w] = p1;
            }
            var go = new GameObject(RoadProps.Marker + "wires");
            go.transform.SetParent(parent, false);
            s.Mesh = new Mesh { name = "wires" };
            s.Mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = wireMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            Build(s);
            a.Ends.Add((s, true)); b.Ends.Add((s, false));
            spans.Add(s);
            return s;
        }

        private static Material WireMat()
        {
            if (wireMat != null) return wireMat;
            var lit = Shader.Find("HDRP/Lit");
            if (lit == null) return null;
            wireMat = new Material(lit) { name = "BattleOverhaul wire", hideFlags = HideFlags.DontUnloadUnusedAsset };
            wireMat.SetColor("_BaseColor", new Color(0.08f, 0.08f, 0.075f));
            if (wireMat.HasProperty("_Smoothness")) wireMat.SetFloat("_Smoothness", 0.45f);
            if (wireMat.HasProperty("_Metallic")) wireMat.SetFloat("_Metallic", 0.6f);
            return wireMat;
        }

        // ------------------------------------------------------------------ damage

        /// <summary>A shell hit a collider: true if it was a pole (damage applied).</summary>
        public static bool Hit(Collider c, float amount, Vector3 point, Vector3 dir)
        {
            if (c == null || !byCollider.TryGetValue(c.GetInstanceID(), out var p)) return false;
            Damage(p, amount, point, dir, "shot");
            return true;
        }

        /// <summary>HE burst at point: every standing pole within reach, by its distance to the trunk.</summary>
        public static void Blast(Vector3 point, float power)
        {
            if (poles.Count == 0) return;
            float reach = Mathf.Sqrt(Mathf.Max(0f, power) / 10f);
            foreach (var p in poles)
            {
                if (p.Down || p.T == null) continue;
                var a = p.T.position; var b = p.T.TransformPoint(new Vector3(0f, Height, 0f));
                var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude);
                var near = a + ab * t; float d = Vector3.Distance(point, near);
                if (d > reach) continue;
                var away = near - point; away.y = 0f;
                Damage(p, Mathf.Min(power, power / Mathf.Max(0.01f, d * d)) * Plugin.HouseBlastFactor.Value, point, away.sqrMagnitude > 1e-4f ? away.normalized : p.T.forward, $"blast {power:0} at {d:0.0} m");
            }
        }

        private static void Damage(Pole p, float amount, Vector3 from, Vector3 dir, string why)
        {
            if (p.Down || amount <= 0f) return;
            p.Hp -= amount; Hits++;
            if (Hits <= 20 || p.Hp <= 0f) Plugin.Logger.LogInfo($"Telephone pole: {why} {amount:0} → {Mathf.Max(0f, p.Hp):0}/{Hp:0}");
            if (p.Hp <= 0f) Break(p, dir);
        }

        /// <summary>Snaps the pole near the base: stump stays, the rest falls as a body, wires let go of it.</summary>
        internal static void Break(Pole p, Vector3 dir)
        {
            if (p.Down || p.T == null) return;
            p.Down = true; Broken++;
            dir.y = 0f; dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : p.T.right;
            var at = p.T.TransformPoint(new Vector3(0.03f, BreakY + 0.1f, 0f));
            // The stump: the same tree set-up, far weaker, a short capsule.
            if (p.Look != null) p.Look.SetActive(false);
            if (p.Stump != null) p.Stump.SetActive(true);
            var dt = p.T.GetComponentInChildren<DestructableTree>(true);
            if (dt != null) { dt.mass *= 0.15f; dt.maxBendBackForce *= 0.12f; }
            var cap = p.T.GetComponentInChildren<CapsuleCollider>(true);
            if (cap != null) { cap.height = BreakY + 0.6f; cap.center = new Vector3(0f, (BreakY + 0.6f) * 0.5f - 0.3f, 0f); }
            // The top: a body that topples away from the hit.
            if (topMesh != null)
            {
                var go = new GameObject(RoadProps.Marker + "pole top");
                go.transform.SetPositionAndRotation(p.T.position, p.T.rotation);
                go.AddComponent<MeshFilter>().sharedMesh = topMesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = topMats;
                var cc = go.AddComponent<CapsuleCollider>();
                cc.direction = 1; cc.radius = 0.14f; cc.height = Height - BreakY - 0.2f; cc.center = new Vector3(0.04f, (Height + BreakY + 0.2f) * 0.5f, 0f);
                var bc = go.AddComponent<BoxCollider>(); bc.center = new Vector3(0.05f, CrossY, 0.05f); bc.size = new Vector3(1.75f, 0.14f, 0.14f);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 320f; rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.maxDepenetrationVelocity = 3f;
                rb.velocity = dir * 2.5f + Vector3.up * 0.8f;
                rb.angularVelocity = Vector3.Cross(Vector3.up, dir) * 0.9f; // tips over, away from the hit
                tops.Add((go, rb, Time.time));
            }
            // Splinters and dust, and the crack.
            try
            {
                var wood = new Gradient { mode = GradientMode.Blend };
                float k = Plugin.HouseDustBrightness.Value;
                wood.SetKeys(new[] { new GradientColorKey(new Color(0.62f, 0.5f, 0.36f) * k, 0f), new GradientColorKey(new Color(0.45f, 0.4f, 0.33f) * k, 1f) },
                             new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.05f), new GradientAlphaKey(0.3f, 0.6f), new GradientAlphaKey(0f, 1f) });
                HouseFx.Emit(at, dir * 6f + Vector3.up * 3f, 0.8f, 0.12f, 0.05f, 0f, 0.1f, 1.4f, 260f, new Vector3(0f, -9.8f, 0f), 1f, wood, 0.6f);   // splinters
                HouseFx.Emit(at, dir * 1.2f + Vector3.up * 0.6f, 1.4f, 0.8f, 2.6f, 0f, 0.35f, 3.5f, 40f, new Vector3(0f, -0.05f, 0f), 0.7f, wood);    // dust
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Pole splinters: " + e.Message); }
            try { Crack(at); } catch (Exception e) { Plugin.Logger.LogWarning("Pole sound: " + e.Message); }
            Let(p);
            Plugin.Logger.LogInfo($"Telephone pole breaks at {at}");
        }

        /// <summary>The wires let go of this pole.</summary>
        private static void Let(Pole p)
        {
            foreach (var (s, a) in p.Ends) { if (a) s.AttA = false; else s.AttB = false; s.Awake = true; s.Still = 0f; }
        }

        // ------------------------------------------------------------------ sound

        private static void Crack(Vector3 at)
        {
            if (!cracksTried)
            {
                cracksTried = true;
                try
                {
                    string dir = Path.Combine(AssetFolder.Root, "Sounds");
                    if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "polebreak*.wav")) { var c = HouseFx.Wav(f); if (c != null) cracks.Add(c); }
                }
                catch { }
                if (cracks.Count == 0) for (int i = 0; i < 3; i++) cracks.Add(HouseFx.MakeClip("pole crack " + i, CrackSynth(700 + i), 1, 44100));
            }
            HouseFx.Play(cracks[UnityEngine.Random.Range(0, cracks.Count)], at, 1f, UnityEngine.Random.Range(0.92f, 1.08f), 12f, 1500f);
        }

        /// <summary>Timber snapping: a hard crack, a ragged run of fibres tearing, a dull body under it.</summary>
        private static float[] CrackSynth(int seed)
        {
            const int Rate = 44100; int n = (int)(Rate * 1.1f);
            var r = new System.Random(seed); var o = new float[n];
            float lp = 0f, body = 0f;
            var clicks = new List<(int at, float amp)>();
            int c0 = (int)(Rate * 0.004f);
            for (int i = 0; i < 26; i++) { float t = 0.01f + (float)Math.Pow(r.NextDouble(), 1.8) * 0.45f; clicks.Add(((int)(t * Rate), (float)(0.25 + 0.6 * r.NextDouble()) * (1f - t * 1.4f))); }
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, noise = (float)(r.NextDouble() * 2 - 1);
                float crack = noise * Mathf.Exp(-t / 0.012f) * (i > c0 ? 1f : i / (float)c0);
                float tear = 0f;
                foreach (var (at, amp) in clicks) { int d = i - at; if (d >= 0 && d < 500) tear += noise * amp * Mathf.Exp(-d / 90f); }
                lp += (noise - lp) * 0.04f;
                body += ((lp * 3f) - body) * 0.2f;
                float thud = body * Mathf.Exp(-t / 0.18f) * 0.7f;
                o[i] = Mathf.Clamp((crack * 1.1f + tear * 0.55f + thud) * 0.8f * (t > 0.9f ? (1.1f - t) / 0.2f : 1f), -1f, 1f);
            }
            return o;
        }

        // ------------------------------------------------------------------ per frame

        public static void Tick()
        {
            if (poles.Count == 0) return;
            float dt = Mathf.Min(Time.deltaTime, 0.04f);
            if (dt <= 0f) return;
            // Poles a tank knocked flat let go of their wires too.
            foreach (var p in poles)
                if (!p.Down && (p.T == null || Quaternion.Angle(p.T.rotation, p.Rest) > KnockAngle)) { p.Down = true; Let(p); }
            foreach (var s in spans) Step(s, dt);
            for (int i = tops.Count - 1; i >= 0; i--)
            {
                var (go, rb, t) = tops[i];
                if (go == null) { tops.RemoveAt(i); continue; }
                float age = Time.time - t;
                if (age > SinkAfter && rb != null && rb.detectCollisions) { rb.detectCollisions = false; rb.isKinematic = false; rb.WakeUp(); rb.velocity = Vector3.down * 0.3f; rb.drag = 4f; }
                if (age > SinkAfter + 6f) { UnityEngine.Object.Destroy(go); tops.RemoveAt(i); }
            }
        }

        private static float Ground(Vector3 p) => gen != null ? baseY + gen.Height(p.x, p.z) + 0.025f : float.MinValue;

        private static void Step(Span s, float dt)
        {
            // Wake when an end that still holds has moved (a pole bending under a tank).
            for (int w = 0; w < 4 && !s.Awake; w++)
            {
                if (s.AttA && s.A.T != null && (s.A.Attach(w) - s.LastA[w]).sqrMagnitude > 1e-4f) s.Awake = true;
                if (s.AttB && s.B.T != null && (s.B.Attach(w) - s.LastB[w]).sqrMagnitude > 1e-4f) s.Awake = true;
            }
            if (!s.Awake) return;
            const int Sub = 3; float h = dt / Sub; var g = new Vector3(0f, -9.81f, 0f) * h * h;
            float moved = 0f;
            for (int sub = 0; sub < Sub; sub++)
                for (int w = 0; w < 4; w++)
                {
                    var P = s.P[w]; var O = s.Old[w];
                    for (int k = 0; k < Pts; k++)
                    {
                        var v = (P[k] - O[k]) * 0.985f; O[k] = P[k];
                        P[k] += v + g;
                        float gy = Ground(P[k]);
                        if (P[k].y < gy) { P[k].y = gy; O[k] = Vector3.Lerp(O[k], P[k], 0.6f) with { y = gy }; } // friction on the ground
                    }
                    for (int it = 0; it < 14; it++)
                    {
                        if (s.AttA && s.A.T != null) P[0] = s.A.Attach(w);
                        if (s.AttB && s.B.T != null) P[Pts - 1] = s.B.Attach(w);
                        for (int k = 0; k + 1 < Pts; k++)
                        {
                            var d = P[k + 1] - P[k]; float len = d.magnitude;
                            if (len < 1e-5f) continue;
                            float diff = (len - s.Seg[w]) / len;
                            bool fixA = k == 0 && s.AttA, fixB = k + 1 == Pts - 1 && s.AttB;
                            if (fixA && fixB) continue;
                            if (fixA) P[k + 1] -= d * diff; else if (fixB) P[k] += d * diff; else { P[k] += d * diff * 0.5f; P[k + 1] -= d * diff * 0.5f; }
                        }
                    }
                    if (sub == Sub - 1) for (int k = 0; k < Pts; k++) moved = Mathf.Max(moved, (P[k] - O[k]).sqrMagnitude);
                }
            for (int w = 0; w < 4; w++) { if (s.A.T != null) s.LastA[w] = s.A.Attach(w); if (s.B.T != null) s.LastB[w] = s.B.Attach(w); }
            Build(s);
            s.Still = moved < 1e-7f ? s.Still + dt : 0f;
            if (s.Still > 1.5f) s.Awake = false;
        }

        /// <summary>Each wire as two crossed ribbons, drawn from both sides.</summary>
        private static void Build(Span s)
        {
            const float W = 0.012f;
            var v = new List<Vector3>(4 * Pts * 4); var n = new List<Vector3>(v.Capacity); var tri = new List<int>(4 * (Pts - 1) * 24);
            for (int w = 0; w < 4; w++)
            {
                var P = s.P[w];
                var along = P[Pts - 1] - P[0]; along.y = 0f; along = along.sqrMagnitude > 1e-4f ? along.normalized : Vector3.forward;
                var side = Vector3.Cross(along, Vector3.up).normalized;
                foreach (var off in new[] { side * W, Vector3.up * W })
                {
                    int b = v.Count;
                    var nrm = Vector3.Cross(off, along).normalized;
                    for (int k = 0; k < Pts; k++) { v.Add(P[k] - off * 0.5f); n.Add(nrm); v.Add(P[k] + off * 0.5f); n.Add(nrm); }
                    for (int k = 0; k + 1 < Pts; k++)
                    {
                        int i = b + k * 2;
                        tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i + 1); tri.Add(i + 3); tri.Add(i + 2);
                        tri.Add(i); tri.Add(i + 2); tri.Add(i + 1); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i + 3);
                    }
                }
            }
            var m = s.Mesh;
            m.Clear();
            m.vertices = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(v.ToArray());
            m.normals = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(n.ToArray());
            m.triangles = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(tri.ToArray());
            m.RecalculateBounds();
        }

        // ------------------------------------------------------------------ debug

        /// <summary>Debug: breaks the standing pole nearest p that has wires on both sides; returns it.</summary>
        internal static Pole DebugBreakNear(Vector3 p, Vector3 dir)
        {
            Pole best = null; float bd = float.MaxValue;
            foreach (var q in poles)
            {
                if (q.Down || q.T == null || q.Ends.Count < 2) continue;
                float d = (q.T.position - p).sqrMagnitude; if (d < bd) { bd = d; best = q; }
            }
            if (best != null) Break(best, dir);
            return best;
        }

        /// <summary>Debug: the standing pole with wires both sides nearest p.</summary>
        internal static Pole PickTest(Vector3 p)
        {
            Pole best = null; float bd = float.MaxValue;
            foreach (var q in poles) { if (q.Down || q.T == null || q.Ends.Count < 2) continue; float d = (q.T.position - p).sqrMagnitude; if (d < bd) { bd = d; best = q; } }
            return best;
        }

        internal static int Count => poles.Count;
    }
}
