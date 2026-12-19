using System;
using System.Collections.Generic;
using Sprocket.Vehicles;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>A destroyed model for a part: one mesh and its materials (null materials keep the part's own).</summary>
    public sealed class DestroyedModel
    {
        public Mesh Mesh;
        public Material[] Materials;
        /// <summary>Local offset, rotation and scale against the part's own model.</summary>
        public Vector3 Offset;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
    }

    /// <summary>
    /// Destroyed state for parts (battle). A destroyed part's model is hidden and a loose copy takes its place in
    /// the destroyed state: the part's registered destroyed model if there is one, otherwise a procedural wreck
    /// (the part's own meshes dented and its finish charred). The copy can be thrown off the vehicle as a physics
    /// object; it never touches its own vehicle, does no damage, and is cleared after a while. The vehicle's own
    /// part stays where it is (only hidden), so nothing in the vehicle's bookkeeping changes.
    ///
    /// Real penetrations (PenetrationHoles) detach every decorative part (model-only, not damageable) whose model
    /// overlaps the hole or its lip, on either face.
    /// </summary>
    public static class PartDestruction
    {
        // ---- registry ----------------------------------------------------------------------------------

        private static readonly Dictionary<string, Func<DestroyedModel>> models = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DestroyedModel> built = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Registers the destroyed model of a part (by part GUID). The provider runs on first use.</summary>
        public static void RegisterDestroyedModel(string partGuid, Func<DestroyedModel> provider)
        {
            if (string.IsNullOrEmpty(partGuid)) return;
            if (provider == null) models.Remove(partGuid); else models[partGuid] = provider;
            built.Remove(partGuid);
        }

        public static bool HasDestroyedModel(string partGuid) => partGuid != null && models.ContainsKey(partGuid);

        private static DestroyedModel ModelOf(string guid)
        {
            if (guid == null) return null;
            if (built.TryGetValue(guid, out var m)) return m;
            if (!models.TryGetValue(guid, out var p)) return null;
            try { m = p(); } catch (Exception e) { Plugin.Logger.LogWarning($"Destroyed model of {guid} failed: {e.Message}"); m = null; }
            built[guid] = m;
            return m;
        }

        private static readonly HashSet<IntPtr> destroyed = new();

        /// <summary>True once a part (its VehicleObject's GameObject) is destroyed.</summary>
        public static bool IsDestroyed(GameObject part) => part != null && destroyed.Contains(part.Pointer);

        // ---- decorations ---------------------------------------------------------------------------------

        /// <summary>A model-only part that takes no damage (headlights, stowage, tools, fenders...).</summary>
        internal static bool IsDecorative(VehicleObject obj)
        {
            if (obj == null) return false;
            bool any = false;
            foreach (var c in obj.GetComponentsInChildren<VehicleComponent>(true))
            {
                if (c == null) continue;
                var model = c.TryCast<VehicleObjectModel>();
                if (model != null)
                {
                    if (model.generateDamageColliders) return false;
                    any = true;
                    continue;
                }
                string name = c.GetIl2CppType().Name;
                if (name.Contains("Texture") || name.Contains("IconModel") || name == "VehicleObject") continue;
                return false;                                  // anything functional on it, or attached to it
            }
            return any;
        }

        /// <summary>Detaches the decorative parts whose models overlap a real penetration (entry or exit face).</summary>
        internal static void OnHole(Transform root, Cutter.HoleInfo hole, PenetrationHoles.Shape shape, Vector3 dir, ShellEventInfo info)
        {
            float reach = shape.Entry * (1f + Math.Max(0f, shape.LipWidth)) + 0.03f;
            float exitReach = shape.Exit * (1f + (shape.Petals > 0 ? shape.PetalLength : 0f)) + 0.03f;
            var seen = new HashSet<IntPtr>();
            foreach (var model in root.GetComponentsInChildren<VehicleObjectModel>(false))
            {
                if (model == null) continue;
                VehicleObject obj = null;
                try { obj = model.VehicleObject; } catch { }
                if (obj == null || !seen.Add(obj.Pointer)) continue;
                var go = obj.gameObject;
                if (go == null || destroyed.Contains(go.Pointer)) continue;
                var renderers = go.GetComponentsInChildren<MeshRenderer>(false);
                bool near = false;
                foreach (var r in renderers)
                {
                    if (r == null || !r.enabled) continue;
                    var b = r.bounds;
                    if (b.SqrDistance(hole.Entry) < reach * reach || b.SqrDistance(hole.Exit) < exitReach * exitReach) { near = true; break; }
                }
                if (!near || !IsDecorative(obj)) continue;
                try
                {
                    Vector3 away = (BoundsOf(renderers).center - hole.Entry);
                    away -= dir * Vector3.Dot(away, dir);
                    Vector3 push = hole.Normal * UnityEngine.Random.Range(2f, 5f)
                                 + (away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.zero) * UnityEngine.Random.Range(1f, 3f)
                                 + Vector3.up * UnityEngine.Random.Range(1f, 3f);
                    if (shape.Decal == "he") push *= 1.8f;
                    Destroy(obj, push, root, info);
                }
                catch (Exception e) { Plugin.Verb($"Detaching {go.name} failed: {e.Message}"); }
            }
        }

        // ---- blast -------------------------------------------------------------------------------------

        internal static BepInEx.Configuration.ConfigEntry<bool> BlastEnabled;
        internal static BepInEx.Configuration.ConfigEntry<float> BlastReach, MinHeCalibre, AphePart;

        internal static void Bind(BepInEx.Configuration.ConfigFile cfg)
        {
            BlastEnabled = cfg.Bind("Part destruction", "Blasts knock off decorations", true, "Large HE shells (direct or fired as artillery) tear decorative parts off nearby vehicles.");
            BlastReach = cfg.Bind("Part destruction", "Blast reach per 100 mm (m)", 1.2f, "How far a burst tears parts off, per 100 mm of calibre (HE; HEAT counts half).");
            MinHeCalibre = cfg.Bind("Part destruction", "Smallest HE calibre (mm)", 75f, "Smaller HE and APHE shells do not tear parts off.");
            AphePart = cfg.Bind("Part destruction", "APHE blast share", 0.6f, "Reach of an APHE-type burst outside the armour (failed penetration) against HE of the same calibre: a smaller filler.");
        }

        internal static void Install() => ShellEffects.EventRaised += OnEvent;

        // The last armour outcome (main thread): an APHE-family burst right after a penetration is inside the vehicle.
        private static ShellEvent lastOutcome;
        private static Vector3 lastOutcomeAt;
        private static float lastOutcomeTime = -10f;

        private static void OnEvent(ShellEventInfo info)
        {
            if (info.Event is ShellEvent.Penetration or ShellEvent.NonPenetration or ShellEvent.Ricochet or ShellEvent.EdgeGlance)
            {
                lastOutcome = info.Event; lastOutcomeAt = info.Position; lastOutcomeTime = Time.time;
                return;
            }
            if (info.Event != ShellEvent.Explosion || BlastEnabled == null || !BlastEnabled.Value) return;
            try
            {
                string type = (info.AmmoType ?? "Unknown").ToUpperInvariant();
                float k;
                if (type == "HE") { if (info.CalibreMm < MinHeCalibre.Value) return; k = 1f; }
                else if (type == "HEAT" || type == "HEAT-FS") k = 0.5f;
                else if (type is "APHE" or "APC-HE" or "APCBC-HE")
                {
                    // Bursts outside after a failed penetration (stopped, ricochet, edge glance, ground); inside after a
                    // penetration, where there is nothing decorative to tear off.
                    bool afterPenetration = lastOutcome == ShellEvent.Penetration && Time.time - lastOutcomeTime < 0.5f
                                            && (lastOutcomeAt - info.Position).sqrMagnitude < 9f;
                    if (afterPenetration || info.CalibreMm < MinHeCalibre.Value) return;
                    k = AphePart.Value;
                }
                else return;                                    // kinetic shells; unidentified bursts
                float reach = BlastReach.Value * k * Math.Max(20f, info.CalibreMm) / 100f;
                if (reach < 0.2f) return;
                OnBlast(info.Position, reach, info);
            }
            catch (Exception e) { Plugin.Verb($"Blast part damage failed: {e.Message}"); }
        }

        /// <summary>
        /// Tears decorative parts off every vehicle near a burst: certain close in, less likely towards the edge of the
        /// reach; thrown away from the burst, harder the closer they were.
        /// </summary>
        internal static void OnBlast(Vector3 at, float reach, ShellEventInfo info)
        {
            var roots = new HashSet<IntPtr>();
            var rootList = new List<Transform>();
            foreach (var c in Physics.OverlapSphere(at, reach + 3f))
            {
                if (c == null) continue;
                var root = c.transform.root;
                if (root != null && roots.Add(root.Pointer)) rootList.Add(root);
            }
            foreach (var root in rootList)
            {
                var seen = new HashSet<IntPtr>();
                foreach (var model in root.GetComponentsInChildren<VehicleObjectModel>(false))
                {
                    if (model == null) continue;
                    VehicleObject obj = null;
                    try { obj = model.VehicleObject; } catch { }
                    if (obj == null || !seen.Add(obj.Pointer)) continue;
                    var go = obj.gameObject;
                    if (go == null || destroyed.Contains(go.Pointer)) continue;
                    var renderers = go.GetComponentsInChildren<MeshRenderer>(false);
                    if (renderers.Length == 0) continue;
                    var b = BoundsOf(renderers);
                    float dist = Mathf.Sqrt(b.SqrDistance(at));
                    if (dist >= reach) continue;
                    float closeness = 1f - dist / reach;
                    if (UnityEngine.Random.value > Mathf.Clamp01(closeness * 1.6f)) continue;
                    if (!IsDecorative(obj)) continue;
                    try
                    {
                        Vector3 away = b.center - at;
                        away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.up;
                        Vector3 push = away * (2f + 8f * closeness) * UnityEngine.Random.Range(0.8f, 1.2f) + Vector3.up * UnityEngine.Random.Range(1f, 3f) * closeness;
                        Destroy(obj, push, root, info);
                    }
                    catch (Exception e) { Plugin.Verb($"Blasting {go.name} off failed: {e.Message}"); }
                }
            }
        }

        // ---- destroying a part --------------------------------------------------------------------------

        private sealed class Loose { public GameObject Go; public List<Mesh> Meshes = new(); public float Born, Life; }
        private static readonly List<Loose> loose = new();
        private const int MaxLoose = 40;

        /// <summary>
        /// Destroys a part: hides its model and puts a loose copy in the destroyed state in its place, thrown with
        /// <paramref name="push"/> (plus the vehicle's own velocity). Zero push leaves it lying where it was.
        /// </summary>
        internal static void Destroy(VehicleObject obj, Vector3 push, Transform vehicleRoot, ShellEventInfo info)
        {
            var go = obj.gameObject;
            if (!destroyed.Add(go.Pointer)) return;
            string guid = null;
            try { guid = obj.GUID; } catch { }

            // What is drawn now: the nearest LOD only.
            var parts = new List<(MeshFilter f, MeshRenderer r)>();
            var lodGroups = go.GetComponentsInChildren<LODGroup>(false);
            var lod0 = new HashSet<IntPtr>();
            foreach (var g in lodGroups)
            {
                var lods = g.GetLODs();
                if (lods.Length > 0) foreach (var r in lods[0].renderers) if (r != null) lod0.Add(r.Pointer);
            }
            var all = go.GetComponentsInChildren<MeshRenderer>(false);
            foreach (var r in all)
            {
                if (r == null || !r.enabled) continue;
                if (lodGroups.Length > 0 && !lod0.Contains(r.Pointer) && InAnyLod(lodGroups, r)) continue;
                var f = r.GetComponent<MeshFilter>();
                if (f != null && f.sharedMesh != null) parts.Add((f, r));
            }
            if (parts.Count == 0) return;
            var bounds = BoundsOf(all);

            // The loose copy.
            var piece = new Loose { Born = Time.time, Life = UnityEngine.Random.Range(25f, 35f) };
            var root = new GameObject("AO_DestroyedPart " + go.name) { hideFlags = HideFlags.DontSave };
            root.transform.position = bounds.center;
            piece.Go = root;
            var model = ModelOf(guid);
            if (model != null && model.Mesh != null)
            {
                var src = parts[0];
                var child = new GameObject("destroyed");
                child.transform.SetParent(root.transform, false);
                var t = src.f.transform;
                child.transform.position = t.TransformPoint(model.Offset);
                child.transform.rotation = t.rotation * model.Rotation;
                child.transform.localScale = Vector3.Scale(t.lossyScale, model.Scale);
                child.AddComponent<MeshFilter>().sharedMesh = model.Mesh;
                child.AddComponent<MeshRenderer>().sharedMaterials = model.Materials ?? src.r.sharedMaterials;
            }
            else
            {
                var rng = new System.Random(go.GetInstanceID());
                foreach (var (f, r) in parts)
                {
                    var child = new GameObject(f.name);
                    child.transform.SetParent(root.transform, false);
                    child.transform.position = f.transform.position;
                    child.transform.rotation = f.transform.rotation;
                    child.transform.localScale = f.transform.lossyScale;
                    var mesh = Wreck(f.sharedMesh, rng);
                    if (mesh != f.sharedMesh) piece.Meshes.Add(mesh);
                    child.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = child.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = r.sharedMaterials;
                    Char(mr);
                }
            }

            // Hide the part on the vehicle.
            foreach (var m in go.GetComponentsInChildren<VehicleObjectModel>(true))
                try { m.SetVisible(false); } catch { }
            foreach (var r in all) if (r != null) r.enabled = false;

            // Physics.
            var box = root.AddComponent<BoxCollider>();
            box.size = Vector3.Max(bounds.size, Vector3.one * 0.02f);
            var rb = root.AddComponent<Rigidbody>();
            float vol = Math.Max(1e-4f, bounds.size.x * bounds.size.y * bounds.size.z);
            rb.mass = Mathf.Clamp(vol * 900f, 1f, 150f);
            rb.drag = 0.05f; rb.angularDrag = 0.2f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            Rigidbody body = null;
            try { body = vehicleRoot.GetComponentInChildren<Rigidbody>(); } catch { }
            if (body == null) try { body = info.Parent != null ? info.Parent.GetComponentInParent<Rigidbody>() : null; } catch { }
            rb.velocity = (body != null ? body.GetPointVelocity(bounds.center) : Vector3.zero) + push;
            rb.angularVelocity = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(1f, 6f) * Mathf.Clamp01(push.magnitude / 3f);
            try
            {
                var own = vehicleRoot.GetComponentsInChildren<Collider>(false);
                for (int i = 0; i < own.Length && i < 400; i++) if (own[i] != null) Physics.IgnoreCollision(box, own[i], true);
            }
            catch { }

            while (loose.Count >= MaxLoose) Remove(0);
            loose.Add(piece);
            Plugin.Verb($"Part destroyed: {go.name} ({(model != null ? "destroyed model" : "procedural wreck")}).");
        }

        private static bool InAnyLod(LODGroup[] groups, Renderer r)
        {
            foreach (var g in groups)
                foreach (var lod in g.GetLODs())
                    foreach (var x in lod.renderers)
                        if (x != null && x.Pointer == r.Pointer) return true;
            return false;
        }

        private static Bounds BoundsOf(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<MeshRenderer> rs)
        {
            bool any = false; var b = new Bounds();
            foreach (var r in rs)
            {
                if (r == null) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        // ---- procedural wreck ---------------------------------------------------------------------------

        /// <summary>A dented copy of a mesh: a few impacts push the surface in with a smooth falloff, plus a little warp.</summary>
        private static Mesh Wreck(Mesh src, System.Random rng)
        {
            if (src == null || !src.isReadable) return src;
            var mesh = UnityEngine.Object.Instantiate(src);
            mesh.name = src.name + " (destroyed)";
            mesh.hideFlags = HideFlags.DontSave;
            var v = mesh.vertices;
            int n = v.Length;
            var pos = new Vector3[n];
            for (int i = 0; i < n; i++) pos[i] = v[i];
            var b = src.bounds;
            float size = Math.Max(1e-3f, b.size.magnitude);
            float F() => (float)rng.NextDouble();
            int dents = 2 + rng.Next(3);
            for (int d = 0; d < dents; d++)
            {
                // A dent on the bounds' surface, pushed towards the centre.
                var c = b.center + Vector3.Scale(b.extents, new Vector3(F() * 2f - 1f, F() * 2f - 1f, F() * 2f - 1f));
                int axis = rng.Next(3);
                c[axis] = b.center[axis] + b.extents[axis] * (rng.Next(2) == 0 ? -1f : 1f);
                float radius = size * (0.15f + 0.2f * F()), depth = size * (0.04f + 0.06f * F());
                Vector3 inward = (b.center - c).normalized;
                for (int i = 0; i < n; i++)
                {
                    float dist = (pos[i] - c).magnitude;
                    if (dist >= radius) continue;
                    float k = 1f - dist / radius;
                    pos[i] += inward * depth * k * k;
                }
            }
            // Warp: a slight bend along the longest axis.
            int longest = b.size.x >= b.size.y && b.size.x >= b.size.z ? 0 : b.size.y >= b.size.z ? 1 : 2;
            int bendAxis = (longest + 1 + rng.Next(2)) % 3;
            float bend = size * 0.03f * (F() * 2f - 1f);
            for (int i = 0; i < n; i++)
            {
                float t = b.extents[longest] > 1e-5f ? (pos[i][longest] - b.center[longest]) / b.extents[longest] : 0f;
                pos[i][bendAxis] += bend * (1f - t * t);
            }
            mesh.vertices = pos;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static readonly int baseColor = Shader.PropertyToID("_BaseColor"), smoothness = Shader.PropertyToID("_Smoothness");

        /// <summary>Charred finish: darker, rougher (per renderer, the shared materials are untouched).</summary>
        private static void Char(MeshRenderer r)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                var block = new MaterialPropertyBlock();
                if (m.HasProperty(baseColor))
                {
                    var c = m.GetColor(baseColor);
                    block.SetColor(baseColor, new Color(c.r * 0.22f + 0.02f, c.g * 0.2f + 0.02f, c.b * 0.18f + 0.02f, c.a));
                }
                if (m.HasProperty(smoothness)) block.SetFloat(smoothness, 0.08f);
                r.SetPropertyBlock(block, i);
            }
        }

        // ---- upkeep -------------------------------------------------------------------------------------

        private static void Remove(int i)
        {
            var p = loose[i];
            loose.RemoveAt(i);
            try { if (p.Go != null) UnityEngine.Object.Destroy(p.Go); } catch { }
            foreach (var m in p.Meshes) try { if (m != null) UnityEngine.Object.Destroy(m); } catch { }
        }

        internal static void Tick()
        {
            float now = Time.time;
            for (int i = loose.Count - 1; i >= 0; i--)
            {
                var p = loose[i];
                if (p.Go == null) { Remove(i); continue; }
                float left = p.Born + p.Life - now;
                if (left <= 0f) { Remove(i); continue; }
                if (left < 1f) p.Go.transform.localScale = Vector3.one * Mathf.Max(0.01f, left);
            }
            if (destroyed.Count > 4096) destroyed.Clear();
        }
    }
}
