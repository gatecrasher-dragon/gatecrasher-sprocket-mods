using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Radios;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using EraKit = ModuleOverhaul.Models.EraKit;
using EraState = ModuleOverhaul.Models.EraState;
using ModelMesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul
{
    /// <summary>
    /// The modelled ERA tiles' looks (Kontakt-1, Kontakt-5, Blazer and their variants; the Custom block keeps the
    /// placeholder and the old destroyed looks). The part sits on the vanilla radio component, whose placeholder renderers
    /// are hidden; a child object carries the EraKit model built to the part's size, baked (BakedLook) once per variant and
    /// size. One material: a copy of the exterior material of the structure the tile sits on (its own when on none),
    /// with the baked maps in place of the vanilla ones, so the vehicle's paint, camo, condition and grime go on the
    /// tile exactly as on a vanilla part (the DPM map says where paint goes, which wears first and where grime gathers).
    /// When a tile is set off its model is swapped for one of its type's spent models (picked at random), and when the
    /// blast took the cover off whole, the cover is thrown off as a physics prop. Spent models are baked ahead in battle.
    /// </summary>
    internal static class EraTileLook
    {
        private const int BakeSize = 1024;
        private const float RefreshSeconds = 1f, SettleSeconds = 0.4f;

        private sealed class Entry
        {
            public Radio Radio;
            public Parts.Def Def;
            public GameObject Look;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public Material Outer;
            public BakedLook.Baked Baked;
            public string BuiltKey, Source = "";
            public float L, W, SizeSince, NextRefresh;
            public EraState State = EraState.Intact;
            public Sprocket.Vehicles.Colliders.IVehicleBoxCollider[] Space;   // Kontakt-1: the stepped required-space boxes
            public float Inset = 1f;
            public int Steps;
            public string SpaceKey;
            public bool Waiting, WaitLogged, InactiveLogged;
            public float WaitSince;
        }

        private static readonly Dictionary<IntPtr, Entry> entries = new();
        private static readonly System.Random random = new();

        internal static bool Has(Parts.Def d) => d != null && d.Kind == ModuleKind.Era && d.Era is EraType.Kontakt1 or EraType.Kontakt5 or EraType.Blazer;

        /// <summary>Every tracked tile, set off or not (designer and battle).</summary>
        internal static IEnumerable<Radio> AllTiles()
        {
            foreach (var e in entries.Values)
                if (e.Radio != null && e.Radio) yield return e.Radio;
        }

        internal static void Track(Radio radio, Parts.Def def)
        {
            if (radio == null || !Has(def)) return;
            if (entries.TryGetValue(radio.Pointer, out var old) && old.Look != null) UnityEngine.Object.Destroy(old.Look);
            entries[radio.Pointer] = new Entry { Radio = radio, Def = def, L = -1f, W = -1f };
        }

        // ---- required space ----

        /// <summary>Space boxes per style: Kontakt-1 steps under its slope; the others are one box.</summary>
        internal static int Steps(Parts.Def d) => d?.Era == EraType.Kontakt1 ? 6 : 1;

        /// <summary>An ERA brick's required-space boxes, laid out now and again when its size, variant or mirror changes.</summary>
        internal static void Space(Radio radio, Sprocket.Vehicles.Colliders.IVehicleBoxCollider[] boxes, int steps, float inset)
        {
            if (radio == null || !entries.TryGetValue(radio.Pointer, out var e)) return;
            e.Space = boxes; e.Steps = Mathf.Min(steps, boxes.Length); e.Inset = inset; e.SpaceKey = null;
            LayoutSpace(e);
        }

        /// <summary>
        /// Sized in metres from the brick itself (its own size times the part scale), then put into each box's own units by
        /// the scale its transform carries, whatever that is: the box is the brick, a hair inside across its face so
        /// neighbours that touch do not obstruct each other. Kontakt-1: steps along its length (x), each as high as the
        /// cover's top at its lower end, so the space over the wedge's slope is free (a driver's view over it); the box
        /// variant is full height all along. Only the designer's space: the armour box stays the whole block.
        /// </summary>
        private static void LayoutSpace(Entry e)
        {
            if (e.Space == null || e.Steps < 1) return;
            float fx = 1f;
            try { if (e.Radio.model?.TryCast<VehicleObjectModel>()?.requestedFlip == true) fx = -1f; } catch { }
            var es = e.Radio.size; if (es.sqrMagnitude < 1e-6f) return;
            Vector3 S = Vector3.one;
            try { var vt = e.Radio.VehicleTransform; if (vt != null) S = vt.Scale; } catch { }
            var m = new Vector3(es.x * Mathf.Abs(S.x), es.y * Mathf.Abs(S.y), es.z * Mathf.Abs(S.z));   // the brick, metres
            string key = $"{e.Def.Guid} {fx} {m.x:0.0000} {m.y:0.0000} {m.z:0.0000}";
            if (key == e.SpaceKey) return;
            e.SpaceKey = key;
            bool k1 = e.Def.Era == EraType.Kontakt1;
            int n = k1 ? e.Steps : 1;
            float len = m.x * e.Inset, step = len / n, wid = m.z * e.Inset;
            for (int i = 0; i < e.Space.Length; i++)
            {
                var b = e.Space[i]; if (b == null) continue;
                int j = Mathf.Min(i, n - 1);   // spare boxes repeat the last
                float x0 = -len * 0.5f + j * step, x1 = x0 + step;
                // The model's x is the part's x, flipped when the part is mirrored.
                float h = k1 ? Mathf.Clamp(Mathf.Min(EraKit.Kontakt1Top(e.Def.EraPlates, fx * x0), EraKit.Kontakt1Top(e.Def.EraPlates, fx * x1)), 0.004f, m.y) : m.y;
                var ls = Vector3.one;
                try { var t = b.TryCast<Sprocket.Vehicles.Colliders.VehicleCollider>()?.Transform ?? e.Radio.transform; ls = t.lossyScale; } catch { }
                ls = new Vector3(Mathf.Max(1e-6f, Mathf.Abs(ls.x)), Mathf.Max(1e-6f, Mathf.Abs(ls.y)), Mathf.Max(1e-6f, Mathf.Abs(ls.z)));
                b.Set(new Vector3(step / ls.x, h / ls.y, wid / ls.z), new Vector3((x0 + x1) * 0.5f / ls.x, h * 0.5f / ls.y, 0f));
            }
            if (Plugin.Verbose.Value)
            {
                string bs = "";
                try { var t0 = e.Space[0].TryCast<Sprocket.Vehicles.Colliders.VehicleCollider>()?.Transform; bs = $", box transform scale {t0?.lossyScale}"; } catch { }
                Plugin.Logger.LogInfo($"{e.Def.Title} {e.Def.Variant}: space laid out at {m.x:0.###} x {m.y:0.###} x {m.z:0.###} m in {n} box(es){(fx < 0f ? ", mirrored" : "")}; part scale {S}{bs}.");
                try
                {
                    var cols = e.Radio.Colliders;
                    if (cols != null)
                        for (int i = 0, c = new Il2CppSystem.Collections.Generic.IReadOnlyCollection<Sprocket.Vehicles.Colliders.IVehicleCollider>(cols.Pointer).Count; i < c; i++)
                        {
                            var vc = cols[i]?.TryCast<Sprocket.Vehicles.Colliders.VehicleCollider>();
                            if (vc != null) Plugin.Logger.LogInfo($"  collider {i}: {vc.Type}, world size {vc.WorldBounds.size}");
                        }
                }
                catch { }
            }
        }

        // ---- models ----

        /// <summary>The spent states of a variant; launch: the cover came off whole and is thrown as a prop.</summary>
        private static (EraState State, bool Launch)[] Spent(Parts.Def d)
        {
            if (d.Era == EraType.Kontakt1) return new[] { (EraState.CoverGone, true), (EraState.Torn, false), (EraState.Peeled, false) };
            if (d.Era == EraType.Kontakt5 && d.EraHex) return new[] { (EraState.Torn, true) };
            if (d.Era == EraType.Kontakt5) return new[] { (EraState.CoverGone, true), (EraState.Torn, false), (EraState.Peeled, false) };
            return new[] { (EraState.CoverGone, true), (EraState.Torn, false), (EraState.Corners, false) };
        }

        // Built models by key: a model is the same every time for its key, and building a spent one (25-63k vertices) on the
        // frame a tile goes off stalls the game; the startup bakes build each one first.
        private static readonly Dictionary<string, ModelMesh> built = new();

        private static ModelMesh Build(Parts.Def d, float L, float W, EraState s)
        {
            string key = Key(d, L, W, s);
            lock (built) if (built.TryGetValue(key, out var have)) return have;   // the bakes build on worker threads
            var m = BuildNew(d, L, W, s);
            if (m != null) lock (built) built[key] = m;
            return m;
        }

        // Finished meshes by key (filled, tangents done): a tile takes a copy, which is a quick native copy, so a tile going off
        // costs no build on that frame. The spent ones are made ahead, one per frame (Warm).
        private static readonly Dictionary<string, Mesh> finished = new();
        private static int warmFrame = -1;

        private static Mesh Finished(string key, Parts.Def d, float L, float W, EraState s, BakedLook.Baked baked)
        {
            if (finished.TryGetValue(key, out var t) && t != null) return t;
            t = new Mesh { name = "MO " + key, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            BakedLook.Fill(t, Build(d, L, W, s), baked.Maps.UV);
            finished[key] = t;
            return t;
        }

        private static void Use(Entry e, string key, Mesh template)
        {
            var copy = UnityEngine.Object.Instantiate(template);
            copy.name = e.Def.Title;
            copy.hideFlags = HideFlags.None;
            var old = e.Mesh;
            e.Mesh = copy;
            var filter = e.Look.GetComponent<MeshFilter>();
            if (filter != null) filter.sharedMesh = copy;
            if (old != null && old != copy) UnityEngine.Object.Destroy(old);
        }

        /// <summary>An intact tile: makes one of its spent meshes ahead (at most one a frame across all tiles).</summary>
        private static void Warm(Entry e, float L, float W)
        {
            if (warmFrame == Time.frameCount) return;
            foreach (var (s, _) in Spent(e.Def))
            {
                string key = Key(e.Def, L, W, s);
                if (finished.TryGetValue(key, out var have) && have != null) continue;
                var baked = Get(e.Def, L, W, s);
                if (baked == null) continue;   // still baking: later
                warmFrame = Time.frameCount;
                Finished(key, e.Def, L, W, s, baked);
                return;
            }
        }

        private static ModelMesh BuildNew(Parts.Def d, float L, float W, EraState s) => d.Era switch
        {
            EraType.Kontakt1 => EraKit.Kontakt1(d.EraPlates, s),
            EraType.Kontakt5 when d.EraHex => EraKit.Kontakt5Hex(L, W, s),
            EraType.Kontakt5 => EraKit.Kontakt5(L, W, d.EraBolted && !Rescaled(d, L, W), s),   // resized: no bolts, no poles
            _ => EraKit.Blazer(L, W, d.EraBolted && !Rescaled(d, L, W), s),
        };

        /// <summary>A Kontakt-5 or Blazer resized from its own size: its bolts are hidden (the unbolted model).</summary>
        private static bool Rescaled(Parts.Def d, float L, float W) =>
            Mathf.Abs(L - Mathf.Round(d.Size.x * 1000f) / 1000f) > 0.0005f || Mathf.Abs(W - Mathf.Round(d.Size.z * 1000f) / 1000f) > 0.0005f;

        private static string Key(Parts.Def d, float L, float W, EraState s) =>
            d.Era == EraType.Kontakt1 ? $"era {d.Name} {s}" : $"era {d.Name} {L * 1000f:0}x{W * 1000f:0} {s}";

        private static BakedLook.Baked Get(Parts.Def d, float L, float W, EraState s) =>
            BakedLook.Get(Key(d, L, W, s), () => Build(d, L, W, s), Bake.Era, BakeSize);

        /// <summary>The tile's length and width (metres, to the mm).</summary>
        private static (float L, float W) Footprint(Radio r)
        {
            var s = Era.WorldSize(r);
            return (Mathf.Round(s.x * 1000f) / 1000f, Mathf.Round(s.z * 1000f) / 1000f);
        }

        /// <summary>Game load: starts every variant's bake at its default size.</summary>
        internal static void Prewarm()
        {
            // Every intact model first (the designer shows them), then every spent state and thrown cover (battle).
            foreach (var d in Parts.All)
                if (Has(d)) Get(d, Mathf.Round(d.Size.x * 1000f) / 1000f, Mathf.Round(d.Size.z * 1000f) / 1000f, EraState.Intact);
            foreach (var d in Parts.All)
            {
                if (!Has(d)) continue;
                float L = Mathf.Round(d.Size.x * 1000f) / 1000f, W = Mathf.Round(d.Size.z * 1000f) / 1000f;
                foreach (var (s, launch) in Spent(d))
                {
                    Get(d, L, W, s);
                    if (launch) Get(d, L, W, EraState.LooseCover);
                }
            }
        }

        /// <summary>Battle: starts the bakes of every spent model of the vehicle's tiles, so they are ready when set off.</summary>
        internal static void Prebake(Radio r)
        {
            var d = Parts.Of(r);
            if (!Has(d)) return;
            var (L, W) = Footprint(r);
            Get(d, L, W, EraState.Intact);
            foreach (var (s, launch) in Spent(d))
            {
                Get(d, L, W, s);
                if (launch) Get(d, L, W, EraState.LooseCover);
            }
        }

        // ---- per frame ----

        private sealed class Flyer
        {
            internal Transform T, Root;
            internal Vector3 V, W;
            internal float Until;
            internal IntPtr Tile;
            internal bool Landed;
        }

        private static readonly List<Flyer> flyers = new();

        /// <summary>Designer covers: gravity, spin, and a stop on the first surface that is not the vehicle.</summary>
        private static void TickFlyers()
        {
            if (flyers.Count == 0) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f), now = Time.time;
            for (int i = flyers.Count - 1; i >= 0; i--)
            {
                var f = flyers[i];
                if (f.T == null || !f.T || now > f.Until) { flyers.RemoveAt(i); continue; }
                if (f.Landed) continue;
                Vector3 from = f.T.position;
                f.V += Physics.gravity * dt;
                Vector3 step = f.V * dt;
                float len = step.magnitude;
                if (len > 1e-6f)
                {
                    RaycastHit[] hits = null;
                    try { hits = Physics.RaycastAll(from, step / len, len, ~0, QueryTriggerInteraction.Ignore); } catch { }
                    float best = float.PositiveInfinity; Vector3 at = default;
                    if (hits != null)
                        foreach (var h in hits)
                        {
                            if (h.collider == null || h.distance >= best) continue;
                            var ht = h.collider.transform;
                            if (f.Root != null && ht.IsChildOf(f.Root)) continue;
                            best = h.distance; at = h.point;
                        }
                    if (float.IsFinite(best)) { f.T.position = at; f.Landed = true; continue; }
                }
                f.T.position = from + step;
                f.T.rotation = Quaternion.Euler(f.W * Mathf.Rad2Deg * dt) * f.T.rotation;
            }
        }

        /// <summary>Removes the covers this tile threw (the replay starts over).</summary>
        private static void DropFlyers(IntPtr tile)
        {
            for (int i = flyers.Count - 1; i >= 0; i--)
            {
                if (flyers[i].Tile != tile) continue;
                if (flyers[i].T != null && flyers[i].T) UnityEngine.Object.Destroy(flyers[i].T.gameObject);
                flyers.RemoveAt(i);
            }
        }

        internal static void Tick()
        {
            TickFlyers();
            if (entries.Count == 0) return;
            List<IntPtr> drop = null;
            foreach (var kv in entries)
            {
                var e = kv.Value;
                if (e.Radio == null || !e.Radio)
                {
                    (drop ??= new()).Add(kv.Key);
                    if (e.Look != null) UnityEngine.Object.Destroy(e.Look);
                    continue;
                }
                try { Update(e); }
                catch (Exception ex)
                {
                    (drop ??= new()).Add(kv.Key);
                    Plugin.Logger.LogError($"ERA look ({e.Def.Title}) failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            var tr = e.Radio.transform;
            var ls = tr.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-5f || Mathf.Abs(ls.y) < 1e-5f || Mathf.Abs(ls.z) < 1e-5f) return;

            // The variant may have been switched in the part panel (EraVariants): follow the part.
            var now = Parts.Of(e.Radio);
            if (now != null && now != e.Def && Has(now)) e.Def = now;
            LayoutSpace(e);   // Kontakt-1: the space boxes follow the variant and the mirror

            // A resize in the designer: wait for the size to settle before baking the new one.
            var (L, W) = Footprint(e.Radio);
            if (L != e.L || W != e.W) { e.L = L; e.W = W; e.SizeSince = Time.unscaledTime; }
            string key = Key(e.Def, L, W, e.State);
            if (key != e.BuiltKey && (e.State != EraState.Intact || e.BuiltKey == null || Time.unscaledTime - e.SizeSince >= SettleSeconds))
            {
                var baked = Get(e.Def, L, W, e.State);
                if (baked != null)
                {
                    if (e.Look == null) Create(e);
                    Use(e, key, Finished(key, e.Def, L, W, e.State, baked));
                    e.Baked = baked;
                    e.BuiltKey = key;
                    e.NextRefresh = 0f;
                    e.Renderer.enabled = true;
                    Plugin.Verb($"{e.Def.Title}: {e.State} model, {L:0.000} x {W:0.000} m, {e.Mesh.vertexCount} vertices.");
                }
                else if (e.State != EraState.Intact && e.Renderer != null) e.Renderer.enabled = false; // spent, not baked yet: nothing
            }
            if (e.State == EraState.Intact && e.BuiltKey == key) Warm(e, L, W);
            if (e.Look == null)
            {
                if (!e.Waiting) { e.Waiting = true; e.WaitSince = Time.unscaledTime; }
                else if (!e.WaitLogged && Time.unscaledTime - e.WaitSince > 5f)
                {
                    e.WaitLogged = true;
                    Plugin.Logger.LogWarning($"{e.Def.Title}: no model after 5 s ({key}, built {e.BuiltKey ?? "none"}, bake failed {BakedLook.Failed(Key(e.Def, L, W, EraState.Intact))}, active {e.Radio.gameObject.activeInHierarchy}).");
                }
                if (!BakedLook.Failed(Key(e.Def, L, W, EraState.Intact))) Hide(e);   // first bake running: hidden
                return;
            }
            if (!e.Look.activeInHierarchy && !e.InactiveLogged)
            {
                e.InactiveLogged = true;
                Plugin.Logger.LogWarning($"{e.Def.Title}: model built but not active (part active {e.Radio.gameObject.activeInHierarchy}).");
            }
            // World scale ±1: the model is in metres, and a mirrored tile keeps its mirror. Undoing the mirror as well
            // (1 / ls) turned a mirrored tile upside down: its face went into the armour.
            BakedLook.PlaceLook(e.Look.transform, e.Radio); // world scale 1 (the model is in metres), turned and mirrored as the game's own model
            Hide(e);
            BakedLook.SyncHighlight(e.Renderer, e.Radio);
            if (Time.unscaledTime >= e.NextRefresh)
            {
                e.NextRefresh = Time.unscaledTime + RefreshSeconds;
                var m = Material(e, e.Baked, "MO " + e.Def.Title);
                if (m != null)
                {
                    if (e.Outer != null) UnityEngine.Object.Destroy(e.Outer);
                    e.Outer = m;
                    e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { m });
                }
            }
        }

        // ---- set off ----

        /// <summary>The tile was set off: swap in a spent model and throw the cover. False if the tile has no model here.</summary>
        internal static bool SetOff(Radio r)
        {
            if (r == null || !entries.TryGetValue(r.Pointer, out var e) || e.State != EraState.Intact) return false;
            var options = Spent(e.Def);
            var (state, launch) = options[random.Next(options.Length)];
            e.State = state;
            Update(e);
            if (launch && e.Look != null)
                try { Throw(e); }
                catch (Exception ex) { Plugin.Logger.LogError($"ERA cover throw failed: {ex.Message}"); }
            Plugin.Verb($"{e.Def.Title} set off: {state}{(launch ? ", cover thrown" : "")}.");
            return true;
        }

        /// <summary>Back to intact (the designer's penetration replay restarted or ended).</summary>
        internal static bool Reset(Radio r)
        {
            if (r != null) DropFlyers(r.Pointer);
            if (r == null || !entries.TryGetValue(r.Pointer, out var e) || e.State == EraState.Intact) return false;
            e.State = EraState.Intact;
            Update(e);
            return true;
        }

        private static void Throw(Entry e)
        {
            var baked = Get(e.Def, e.L, e.W, EraState.LooseCover);
            if (baked == null) { Plugin.Verb($"{e.Def.Title}: cover not baked yet, not thrown."); return; }
            float life = EraLook.CoverLifetime.Value;
            if (life <= 0f) return;
            var at = e.Look.transform;
            var go = new GameObject(e.Def.Title + " cover") { layer = e.Look.layer };
            // The cover is built in metres at the tile's own length and width: world scale exactly 1, at the look's pose. A
            // mirrored tile's look is flipped in x: the cover takes the same flip (a rotation and x scale -1).
            var M = at.localToWorldMatrix;
            bool flipped = M.determinant < 0f;
            if (flipped) M *= Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
            go.transform.SetPositionAndRotation(at.position, M.rotation);
            go.transform.localScale = new Vector3(flipped ? -1f : 1f, 1f, 1f);
            var mesh = new Mesh { name = e.Def.Title + " cover", indexFormat = IndexFormat.UInt32 };
            BakedLook.Fill(mesh, Build(e.Def, e.L, e.W, EraState.LooseCover), baked.Maps.UV);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.renderingLayerMask = e.Renderer.renderingLayerMask;
            var mat = Material(e, baked, "MO " + e.Def.Title + " cover");   // painted at its pose on the tile: the camo stays with it
            if (mat != null) mr.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { mat });

            var tr = e.Radio.transform;
            var hull = tr.GetComponentInParent<Rigidbody>();
            Vector3 jitter = new Vector3((float)random.NextDouble() - 0.5f, 0f, (float)random.NextDouble() - 0.5f) * 0.6f;
            Vector3 launchV = (tr.up + tr.rotation * jitter).normalized * EraLook.CoverSpeed.Value;
            Vector3 spin = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f) * 14f;
            if (hull == null)
            {
                // Designer (penetration replay): no physics body under the vehicle, and the cover would start inside the
                // tile's and hull's colliders. It flies on its own path instead, and lands on the first thing that is not
                // this vehicle.
                flyers.Add(new Flyer { T = go.transform, V = launchV, W = spin, Root = tr.root, Until = Time.time + life, Tile = e.Radio.Pointer });
            }
            else
            {
                var box = go.AddComponent<BoxCollider>();
                var body = go.AddComponent<Rigidbody>();
                var b = mesh.bounds;
                body.mass = Mathf.Clamp(b.size.x * b.size.z * (e.Def.Era == EraType.Kontakt5 ? 120f : 50f), 0.5f, 25f);
                body.velocity = hull.GetPointVelocity(go.transform.position) + launchV;
                body.angularVelocity = spin;
                foreach (var c in hull.GetComponentsInChildren<Collider>(true))
                    if (c != null) Physics.IgnoreCollision(box, c, true);
            }
            UnityEngine.Object.Destroy(go, life);
            UnityEngine.Object.Destroy(mesh, life + 0.5f);
            if (mat != null) UnityEngine.Object.Destroy(mat, life + 0.5f);
        }

        // ---- objects and materials ----

        private static VehicleRendererGroup Group(Radio r) =>
            r.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();

        private static Renderer FirstRenderer(Radio r)
        {
            var grp = Group(r);
            if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) return lod.renderer;
            return null;
        }

        private static void Create(Entry e)
        {
            var src = FirstRenderer(e.Radio);
            var go = new GameObject(e.Def.Title);
            go.layer = src != null ? src.gameObject.layer : e.Radio.gameObject.layer;
            go.transform.SetParent(e.Radio.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var filter = go.AddComponent<MeshFilter>();
            e.Renderer = go.AddComponent<MeshRenderer>();
            e.Renderer.shadowCastingMode = ShadowCastingMode.On;
            if (src != null) e.Renderer.renderingLayerMask = src.renderingLayerMask;
            e.Mesh = new Mesh { name = e.Def.Title, indexFormat = IndexFormat.UInt32 };
            filter.sharedMesh = e.Mesh;
            e.Look = go;
        }

        private static void Hide(Entry e)
        {
            var grp = Group(e.Radio);
            if (grp == null) return;
            if (grp.lods != null) foreach (var lod in grp.lods) lod?.SetVisibleRequest(false);
            grp.shadow?.SetVisibleRequest(false);
        }

        /// <summary>A painted copy of the material of the structure the tile sits on (else the tile's own), with the baked maps
        /// and its paint matrix moved to the look, so paint and camo carry on from the structure.</summary>
        private static Material Material(Entry e, BakedLook.Baked baked, string name)
        {
            Material src = null;
            Transform space = null;
            string from = "own";
            try
            {
                var comps = e.Radio.VehicleTransform?.Parent?.VehicleObject?.behaviours;
                if (comps != null)
                    foreach (var c in comps)
                    {
                        var p = c?.TryCast<PlateStructure>();
                        if (p == null) continue;
                        src = p.exteriorMaterial?.Material;
                        space = p.highDetailRenderer?.renderer?.transform;
                        from = "structure";
                        break;
                    }
            }
            catch { src = null; }
            if (src == null || space == null)
            {
                var own = FirstRenderer(e.Radio);
                src = own != null ? own.sharedMaterial : null;
                space = own != null ? own.transform : null;
                from = "own";
            }
            Material m = null;
            if (src != null)
            {
                m = BakedLook.Painted(src, baked, name);
                if (m != null && space != null && src.HasProperty("_PaintCoordMatrix"))
                    m.SetMatrix("_PaintCoordMatrix", src.GetMatrix("_PaintCoordMatrix") * space.worldToLocalMatrix * e.Look.transform.localToWorldMatrix);
            }
            if (m == null)
            {
                var u = BakedLook.Unpainted(e.BuiltKey ?? e.Def.Title, baked);
                m = u != null ? new Material(u) { name = name, hideFlags = HideFlags.DontSave } : null;
            }
            if (from != e.Source)
            {
                e.Source = from;
                Plugin.Verb($"{e.Def.Title}: paint from the {from} material ({src?.name ?? "none"}).");
            }
            return m;
        }
    }
}
