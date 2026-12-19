using System;
using System.Collections.Generic;
using Sprocket.Vehicles.Weapons;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace AmmoOverhaul
{
    /// <summary>
    /// What goes with a real penetration hole (PenetrationHoles): a decal over it, and for HE breaches, pieces of
    /// armour thrown off. The decal is the game's own penetration decal material with textures generated here per
    /// shell type (soot, freshly cut metal, heat tint, a normal map of torn metal) and the vanilla heat glow, fading
    /// over the vanilla glow time. It replaces the vanilla decal for that hit. Its box is only as deep as the plate
    /// (plus the lip), so it marks the face, the hole wall and the inside face without staining anything behind.
    /// Fragments are short-lived physics objects that never touch their own vehicle and do no damage.
    /// </summary>
    internal static class HoleEffects
    {
        // ---- vanilla template --------------------------------------------------------------------------

        private static bool looked;
        private static Material baseMaterial;
        private static DecalProjector template;
        private static string colourSlot, normalSlot;
        private static int emissiveId = -1;
        private static Color glowColour = Color.black;
        private static float glowTime = 2f;

        private static bool Template()
        {
            if (looked) return baseMaterial != null && colourSlot != null;
            looked = true;
            try
            {
                foreach (var m in Resources.FindObjectsOfTypeAll<ProjectileImpactMark>())
                {
                    if (m == null) continue;
                    Material mat = null;
                    try { mat = m.penetrationAssets.DecalMaterial; } catch { }
                    if (mat == null) continue;
                    baseMaterial = mat;
                    template = m.decalProjector;
                    try { emissiveId = ProjectileImpactMark.emmissiveColourID; glowColour = m.penetrationEmissiveColour; glowTime = Math.Max(0.2f, m.penetrationGlowTime); } catch { }
                    break;
                }
                if (baseMaterial == null) { Plugin.Logger.LogWarning("Real penetrations: no vanilla penetration decal found; holes keep the vanilla mark."); return false; }
                var names = baseMaterial.GetTexturePropertyNames();
                var log = new List<string>();
                foreach (var name in names)
                {
                    var tex = baseMaterial.GetTexture(name);
                    log.Add($"{name}={(tex != null ? tex.name : "-")}");
                    if (tex == null) continue;
                    string l = name.ToLowerInvariant();
                    if (l.Contains("normal") || l.Contains("bump")) normalSlot ??= name;
                    else if (!l.Contains("emiss") && !l.Contains("mask") && (l.Contains("base") || l.Contains("color") || l.Contains("colour") || l.Contains("albedo") || l.Contains("main")))
                        colourSlot ??= name;
                }
                if (emissiveId != -1 && !baseMaterial.HasProperty(emissiveId)) emissiveId = -1;
                Plugin.Logger.LogInfo($"Real penetrations: decal shader '{baseMaterial.shader?.name}', textures {string.Join(", ", log)}; " +
                                      $"colour slot {colourSlot ?? "none"}, normal slot {normalSlot ?? "none"}, glow {(emissiveId != -1 ? "yes" : "no")}.");
                if (colourSlot == null) Plugin.Logger.LogWarning("Real penetrations: decal has no colour texture slot; holes keep the vanilla mark.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Real penetrations: decal template failed: {e.Message}"); baseMaterial = null; }
            return baseMaterial != null && colourSlot != null;
        }

        // ---- per-type looks ----------------------------------------------------------------------------

        private sealed class Look
        {
            public float Scale;                 // decal half-size over the lip's outer radius
            public float Band, Temper;          // bright cut-metal band and heat-tint band (shares of the decal radius)
            public Color Metal = new(0.62f, 0.60f, 0.56f), Tint = new(0.34f, 0.27f, 0.19f);
            public float Soot, SootFall, Streaks;
            public float Glow;
            public float Bump;                  // normal-map strength
        }

        private static Look LookOf(string type) => type switch
        {
            "sub" => new Look { Scale = 1.9f, Band = 0.05f, Temper = 0.06f, Soot = 0.55f, SootFall = 2.2f, Streaks = 0.2f, Glow = 1.2f, Bump = 1.0f },
            "rod" => new Look { Scale = 2.0f, Band = 0.06f, Temper = 0.08f, Soot = 0.7f, SootFall = 1.8f, Streaks = 0.35f, Glow = 1.4f, Bump = 1.4f },
            "heat" => new Look { Scale = 3.2f, Band = 0.025f, Temper = 0.05f, Metal = new(0.45f, 0.40f, 0.34f), Soot = 0.92f, SootFall = 1.0f, Streaks = 0.7f, Glow = 1.0f, Bump = 0.8f },
            "he" => new Look { Scale = 2.3f, Band = 0.0f, Temper = 0.04f, Soot = 0.95f, SootFall = 0.9f, Streaks = 0.8f, Glow = 0.6f, Bump = 1.6f },
            _ => new Look { Scale = 1.8f, Band = 0.05f, Temper = 0.07f, Soot = 0.65f, SootFall = 2.0f, Streaks = 0.25f, Glow = 1.0f, Bump = 1.2f },
        };

        private static readonly Dictionary<string, Material> typeMaterials = new();

        private static Material MaterialFor(PenetrationHoles.Shape shape, Look look, float holeShare)
        {
            string key = shape.Decal ?? "kinetic";
            if (typeMaterials.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(baseMaterial) { name = "AO hole decal " + key, hideFlags = HideFlags.DontUnloadUnusedAsset };
            var rng = new System.Random(key.GetHashCode());
            m.SetTexture(colourSlot, ColourTexture(look, holeShare, rng));
            if (normalSlot != null) m.SetTexture(normalSlot, NormalTexture(look, holeShare, shape.LipWidth, rng));
            typeMaterials[key] = m;
            return m;
        }

        private const int Size = 256;

        private static float Hash(int x) { x = (x << 13) ^ x; return 1f - ((x * (x * x * 15731 + 789221) + 1376312589) & 0x7fffffff) / 1073741824f; }

        /// <summary>Smooth value noise over angle (streaks) and radius.</summary>
        private static float Streak(float angle, int seed, int buckets)
        {
            float f = (angle / (Mathf.PI * 2f) + 0.5f) * buckets;
            int i = Mathf.FloorToInt(f);
            float t = f - i, s = t * t * (3f - 2f * t);
            float a = Hash(((i % buckets) + buckets) % buckets + seed), b = Hash((((i + 1) % buckets) + buckets) % buckets + seed);
            return 0.5f + 0.5f * Mathf.Lerp(a, b, s);
        }

        private static Texture2D ColourTexture(Look k, float h, System.Random rng)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false) { wrapMode = TextureWrapMode.Clamp, name = "AO hole colour", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var px = new Color[Size * Size];
            int seed = rng.Next(1000);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f, v = (y + 0.5f) / Size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v), ang = Mathf.Atan2(v, u);
                    Color c;
                    if (r >= 1f) c = new Color(0, 0, 0, 0);
                    else if (r < h) c = new Color(0.03f, 0.03f, 0.03f, 0.95f);                      // the hole wall: dark
                    else if (r < h + k.Band) c = new Color(k.Metal.r, k.Metal.g, k.Metal.b, 0.85f);   // freshly cut metal
                    else
                    {
                        float x01 = (r - h) / Math.Max(0.01f, 1f - h);
                        float soot = k.Soot * Mathf.Pow(1f - x01, k.SootFall);
                        float streak = Streak(ang, seed, 48) * 0.6f + Streak(ang * 1.7f, seed + 77, 23) * 0.4f;
                        soot *= Mathf.Lerp(1f, 0.25f + 1.1f * streak, k.Streaks);
                        soot *= 0.8f + 0.2f * Hash(x * 73 + y * 151 + seed);
                        soot *= Mathf.Clamp01((1f - r) * 6f);                                         // soft outer edge
                        var sootCol = new Color(0.05f, 0.045f, 0.04f);
                        float tint = r < h + k.Band + k.Temper ? 1f - (r - h - k.Band) / Math.Max(0.001f, k.Temper) : 0f;
                        var col = Color.Lerp(sootCol, k.Tint, tint * 0.8f);
                        c = new Color(col.r, col.g, col.b, Mathf.Clamp01(Math.Max(soot, tint * 0.6f)));
                    }
                    px[y * Size + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        /// <summary>Tangent-space normal map (RGB, alpha 1) of the torn metal: a crest at the lip plus fine ripples.</summary>
        private static Texture2D NormalTexture(Look k, float h, float lipWidth, System.Random rng)
        {
            var height = new float[Size * Size];
            int seed = rng.Next(1000);
            float crest = h * (1f + 0.35f * lipWidth), width = Math.Max(0.01f, h * lipWidth * 0.45f);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f, v = (y + 0.5f) / Size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v), ang = Mathf.Atan2(v, u);
                    float g = (r - crest) / width;
                    float hgt = Mathf.Exp(-g * g) * (0.6f + 0.4f * Streak(ang, seed, 31));
                    hgt += 0.25f * Streak(ang * 3f + r * 20f, seed + 5, 64) * Mathf.Clamp01(1f - (r - h) * 2.5f) * (r > h ? 1f : 0f);
                    height[y * Size + x] = r < 1f ? hgt : 0f;
                }
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Clamp, name = "AO hole normal", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var px = new Color[Size * Size];
            float s = k.Bump * 6f;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float hl = height[y * Size + Math.Max(0, x - 1)], hr = height[y * Size + Math.Min(Size - 1, x + 1)];
                    float hd = height[Math.Max(0, y - 1) * Size + x], hu = height[Math.Min(Size - 1, y + 1) * Size + x];
                    var n = new Vector3((hl - hr) * s, (hd - hu) * s, 1f).normalized;
                    px[y * Size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        // ---- holes -------------------------------------------------------------------------------------

        private sealed class Glow { public Material M; public float Start, Duration; public Color Colour; public GameObject Owner; }
        private static readonly List<Glow> glows = new();
        private static readonly List<(GameObject go, Material m)> decals = new();

        internal static void OnHole(ShellEventInfo info, PenetrationHoles.Shape shape, Cutter.HoleInfo hole, Vector3 dir, MeshRenderer renderer, Transform root)
        {
            // Parallax surround on both faces when the marks are loaded; else the flat generated decal (entry only).
            if (ParallaxMarks.HoleRing(info.AmmoType, shape, hole.Entry, hole.Normal, dir, renderer.transform))
            {
                ParallaxMarks.HoleRing(info.AmmoType, shape, hole.Exit, -hole.Normal, -dir, renderer.transform, true);
                ShellEffectsAccess.HideVanillaMark();
            }
            else if (Template()) Decal(shape, hole, dir, renderer);
            if (shape.Decal == "he") Fragments(shape, hole, dir, renderer, root, info);
        }

        private static void Decal(PenetrationHoles.Shape shape, Cutter.HoleInfo hole, Vector3 dir, MeshRenderer renderer)
        {
            var look = LookOf(shape.Decal);
            float outer = shape.Entry * (1f + Math.Max(0f, shape.LipWidth));
            float half = outer * look.Scale;
            float holeShare = shape.Entry / half;
            var typeMat = MaterialFor(shape, look, holeShare);

            var go = new GameObject("AO_HoleDecal") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(renderer.transform, false);
            float lift = shape.LipHeight * shape.Entry + 0.03f;
            go.transform.position = hole.Entry - dir * lift;
            Vector3 upHint = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.95f ? Vector3.up : Vector3.forward;
            go.transform.rotation = Quaternion.LookRotation(dir, upHint) * Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(0f, 360f));

            var proj = go.AddComponent<DecalProjector>();
            Material mat = typeMat;
            if (emissiveId != -1 && look.Glow > 0f)
            {
                mat = new Material(typeMat) { name = typeMat.name + " (glow)" };
                var c = glowColour * look.Glow;
                mat.SetColor(emissiveId, c);
                glows.Add(new Glow { M = mat, Start = Time.time, Duration = glowTime, Colour = c, Owner = go });
                decals.Add((go, mat));
            }
            proj.material = mat;
            float depth = hole.Thickness + lift + 0.05f;
            proj.size = new Vector3(half * 2f, half * 2f, depth);
            proj.pivot = new Vector3(0f, 0f, depth * 0.5f);
            if (template != null)
            {
                try { proj.decalLayerMask = template.decalLayerMask; } catch { }
                try { proj.drawDistance = template.drawDistance; proj.fadeScale = template.fadeScale; } catch { }
            }
            proj.startAngleFade = 180f;                // no angle fade: the hole wall takes the soot too
            proj.endAngleFade = 180f;
            ShellEffectsAccess.HideVanillaMark();
        }

        // ---- HE fragments ------------------------------------------------------------------------------

        private sealed class Piece { public GameObject Go; public Mesh Mesh; public float Born, Life; public Vector3 Scale; }
        private static readonly List<Piece> pieces = new();
        private const int MaxPieces = 80;

        private static void Fragments(PenetrationHoles.Shape shape, Cutter.HoleInfo hole, Vector3 dir, MeshRenderer renderer, Transform root, ShellEventInfo info)
        {
            var material = renderer.sharedMaterial;
            if (material == null) return;
            var rng = new System.Random();
            float U(float a, float b) => a + (b - a) * (float)rng.NextDouble();
            int count = 6 + rng.Next(7);
            float plate = Mathf.Clamp(hole.Thickness, 0.004f, 0.06f);
            Vector3 nrm = hole.Normal.sqrMagnitude > 0.5f ? hole.Normal : -dir;
            Vector3 t1 = Vector3.Cross(nrm, Mathf.Abs(nrm.y) < 0.9f ? Vector3.up : Vector3.right).normalized, t2 = Vector3.Cross(nrm, t1);

            Rigidbody body = null;
            try { body = info.Parent != null ? info.Parent.GetComponentInParent<Rigidbody>() : null; } catch { }
            Vector3 carry = body != null ? body.velocity : Vector3.zero;
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<Collider> own = null;
            try { own = root.GetComponentsInChildren<Collider>(false); } catch { }

            while (pieces.Count + count > MaxPieces && pieces.Count > 0) Remove(0);
            for (int i = 0; i < count; i++)
            {
                float size = shape.Entry * U(0.15f, 0.4f);
                var mesh = FragmentMesh(size, plate, rng);
                float a = U(0f, Mathf.PI * 2f), rr = shape.Entry * Mathf.Sqrt(U(0f, 1f)) * 0.8f;
                Vector3 radial = Mathf.Cos(a) * t1 + Mathf.Sin(a) * t2;

                var go = new GameObject("AO_ArmourFragment") { hideFlags = HideFlags.DontSave };
                go.transform.position = hole.Entry + radial * rr;
                go.transform.rotation = Quaternion.LookRotation(nrm) * Quaternion.Euler(0f, 0f, U(0f, 360f));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(size * 1.6f, size * 1.6f, plate);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = Mathf.Clamp(7850f * size * size * 2.5f * plate, 0.05f, 25f);
                rb.drag = 0.15f; rb.angularDrag = 0.1f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
                bool outward = rng.NextDouble() < 0.65;
                Vector3 v = outward
                    ? nrm * U(5f, 14f) + radial * U(1f, 5f) + Vector3.up * U(1f, 4f)
                    : dir * U(3f, 9f) + radial * U(1f, 3f);
                rb.velocity = carry + v;
                rb.angularVelocity = new Vector3(U(-1f, 1f), U(-1f, 1f), U(-1f, 1f)).normalized * U(5f, 25f);
                if (own != null)
                    for (int c = 0; c < own.Length && c < 400; c++)
                        try { if (own[c] != null) Physics.IgnoreCollision(box, own[c], true); } catch { }
                pieces.Add(new Piece { Go = go, Mesh = mesh, Born = Time.time, Life = U(60f, 70f), Scale = Vector3.one });
            }
        }

        /// <summary>An irregular convex slab of plate: random polygon outline, flat faces.</summary>
        private static Mesh FragmentMesh(float size, float thick, System.Random rng)
        {
            int k = 5 + rng.Next(3);
            var outline = new Vector2[k];
            float start = (float)rng.NextDouble() * Mathf.PI * 2f;
            for (int i = 0; i < k; i++)
            {
                float a = start + i * Mathf.PI * 2f / k + ((float)rng.NextDouble() - 0.5f) * 0.6f;
                float r = size * (0.6f + 0.4f * (float)rng.NextDouble());
                outline[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float hz = thick * 0.5f;
            foreach (var (z, nz) in new[] { (hz, 1f), (-hz, -1f) })
            {
                int b = v.Count;
                for (int i = 0; i < k; i++) { v.Add(new Vector3(outline[i].x, outline[i].y, z)); n.Add(new Vector3(0, 0, nz)); uv.Add(outline[i] / (size * 4f) + new Vector2(0.5f, 0.5f)); }
                for (int i = 1; i + 1 < k; i++)
                    if (nz > 0f) { t.Add(b); t.Add(b + i + 1); t.Add(b + i); }
                    else { t.Add(b); t.Add(b + i); t.Add(b + i + 1); }
            }
            for (int i = 0; i < k; i++)
            {
                var p = outline[i]; var q = outline[(i + 1) % k];
                var side = new Vector3(q.y - p.y, -(q.x - p.x), 0f).normalized;
                if (Vector2.Dot(new Vector2(side.x, side.y), p + q) < 0f) side = -side;
                int b = v.Count;
                v.Add(new Vector3(p.x, p.y, hz)); v.Add(new Vector3(q.x, q.y, hz)); v.Add(new Vector3(q.x, q.y, -hz)); v.Add(new Vector3(p.x, p.y, -hz));
                for (int j = 0; j < 4; j++) n.Add(side);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 0.1f)); uv.Add(new Vector2(0, 0.1f));
                Vector3 g = Vector3.Cross(v[b + 1] - v[b], v[b + 2] - v[b]);
                if (Vector3.Dot(g, side) >= 0f) { t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3); }
                else { t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2); }
            }
            var mesh = new Mesh { name = "AO armour fragment", hideFlags = HideFlags.DontSave };
            mesh.vertices = v.ToArray(); mesh.normals = n.ToArray(); mesh.uv = uv.ToArray();
            mesh.triangles = t.ToArray();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static void Remove(int i)
        {
            var p = pieces[i];
            pieces.RemoveAt(i);
            try { if (p.Go != null) UnityEngine.Object.Destroy(p.Go); } catch { }
            try { if (p.Mesh != null) UnityEngine.Object.Destroy(p.Mesh); } catch { }
        }

        // ---- per frame ---------------------------------------------------------------------------------

        internal static void Tick()
        {
            float now = Time.time;
            for (int i = glows.Count - 1; i >= 0; i--)
            {
                var g = glows[i];
                if (g.M == null || g.Owner == null) { glows.RemoveAt(i); continue; }
                float f = 1f - (now - g.Start) / g.Duration;
                if (f <= 0f) { g.M.SetColor(emissiveId, Color.black); glows.RemoveAt(i); continue; }
                g.M.SetColor(emissiveId, g.Colour * (f * f));
            }
            for (int i = decals.Count - 1; i >= 0; i--)
            {
                if (decals[i].go != null) continue;                 // vehicle gone: free its decal material
                try { if (decals[i].m != null) UnityEngine.Object.Destroy(decals[i].m); } catch { }
                decals.RemoveAt(i);
            }
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                var p = pieces[i];
                if (p.Go == null) { Remove(i); continue; }
                float age = now - p.Born;
                if (age >= p.Life) { Remove(i); continue; }
                float left = p.Life - age;
                if (left < 0.6f) p.Go.transform.localScale = p.Scale * Mathf.Max(0.01f, left / 0.6f);
            }
        }
    }

    internal static class ShellEffectsAccess
    {
        internal static void HideVanillaMark() => EffectDetours.HideLastMarkDecal();
    }
}
