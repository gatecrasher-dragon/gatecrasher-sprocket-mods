using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// 3D shell models for the penetration replay, built in code (lathed profiles), so nothing has
    /// to ship beside the DLL. Each ammo type has a <see cref="Design"/>: its outline in calibres and
    /// the colour of each part. To give a type its own look, change or add its entry in
    /// <see cref="Designs"/>; models are rebuilt per calibre and cached.
    ///
    /// The model's nose tip is at the origin and the shell extends along -Z, so drawing it at the
    /// shell's position with LookRotation(flight direction) puts the nose on the drawn path's head.
    /// </summary>
    internal static class ShellModels
    {
        internal static Design DesignFor(int kind) =>
            Designs.TryGetValue(kind, out var d) ? d : Designs[AmmoKinds.AP];

        internal sealed class Part
        {
            /// <summary>Lathe profile: (distance behind the nose tip, radius), both in calibres.</summary>
            public (float z, float r)[] Profile;
            public Color Colour;
        }

        internal enum Source
        {
            /// <summary>The game's projectile mesh and material, as the projectile rack draws it.</summary>
            RackProjectile,
            /// <summary>The lathed outline in <see cref="Design.Parts"/>, tinted gizmo colours (fallback).</summary>
            Lathe,
        }

        internal sealed class Design
        {
            public string Name;
            public Source Source = Source.RackProjectile;
            /// <summary>Optional per-type mesh/material; null = the rack projectile's.</summary>
            public Func<Mesh> MeshOverride;
            public Func<Material> MaterialOverride;
            /// <summary>Lathe parts: used when Source is Lathe, or when the rack assets are not available.</summary>
            public Part[] Parts;
            /// <summary>Overall length in calibres (for the drawn trail to end at the shell's base).</summary>
            public float LengthCalibres;
        }

        internal sealed class Model
        {
            public Design Design;
            public List<(Mesh mesh, Color colour)> Parts = new List<(Mesh, Color)>();
            public float Length;
        }

        private static readonly Color Steel = new Color(0.32f, 0.33f, 0.35f, 1f);
        private static readonly Color Gold = new Color(0.6f, 0.43f, 0.05f, 1f);   // driving band (#986d0e family)
        private static readonly Color FuzeGrey = new Color(0.62f, 0.63f, 0.64f, 1f);
        private static readonly Color White = new Color(0.92f, 0.92f, 0.9f, 1f);

        // Shared outlines (calibres). Nose tip at 0; body to the base.
        private static (float, float)[] OgiveNose(float length, float tip = 0.04f, float end = 0.5f)
        {
            var p = new List<(float, float)>();
            const int steps = 8;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float r = tip + (end - tip) * (1f - (1f - t) * (1f - t)); // parabolic ogive
                p.Add((t * length, r));
            }
            return p.ToArray();
        }

        private static (float, float)[] Cylinder(float from, float to, float r) => new[] { (from, r), (to, r) };

        private static (float, float)[] Concat(params (float, float)[][] parts)
        {
            var list = new List<(float, float)>();
            foreach (var p in parts) list.AddRange(p);
            return list.ToArray();
        }

        /// <summary>Per ammo type (AmmoKinds index). Add or change entries here to restyle a type.</summary>
        internal static readonly Dictionary<int, Design> Designs = new Dictionary<int, Design>
        {
            [AmmoKinds.AP] = new Design
            {
                Name = "AP shot", LengthCalibres = 3.4f,
                Parts = new[]
                {
                    new Part { Profile = Concat(OgiveNose(1.3f), Cylinder(1.3f, 3.4f, 0.5f)), Colour = Steel },
                    new Part { Profile = Cylinder(2.85f, 3.0f, 0.515f), Colour = Gold },
                },
            },
            [AmmoKinds.APHE] = new Design
            {
                Name = "APHE shell", LengthCalibres = 3.6f,
                Parts = new[]
                {
                    new Part { Profile = Concat(OgiveNose(1.3f), Cylinder(1.3f, 3.6f, 0.5f)), Colour = new Color(0.28f, 0.29f, 0.25f, 1f) },
                    new Part { Profile = Cylinder(1.8f, 1.9f, 0.505f), Colour = new Color(0.75f, 0.15f, 0.1f, 1f) },
                    new Part { Profile = Cylinder(3.05f, 3.2f, 0.515f), Colour = Gold },
                },
            },
            [AmmoKinds.HE] = new Design
            {
                Name = "HE shell", LengthCalibres = 4.0f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(0.45f, 0.02f, 0.2f), Colour = FuzeGrey },
                    new Part { Profile = Concat(OgiveNose(1.4f, 0.2f).AsSpanShift(0.45f), Cylinder(1.85f, 4.0f, 0.5f)), Colour = new Color(0.36f, 0.38f, 0.2f, 1f) },
                    new Part { Profile = Cylinder(3.45f, 3.6f, 0.515f), Colour = Gold },
                },
            },
            [AmmoKinds.HEAT] = new Design
            {
                Name = "HEAT shell", LengthCalibres = 4.2f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(0.5f, 0.02f, 0.15f), Colour = FuzeGrey },
                    new Part { Profile = Concat(OgiveNose(1.6f, 0.15f).AsSpanShift(0.5f), Cylinder(2.1f, 4.2f, 0.5f)),
                               Colour = new Color(0x24 / 255f, 0x4c / 255f, 0x4b / 255f, 1f) },
                    new Part { Profile = Cylinder(2.6f, 2.8f, 0.505f), Colour = White },
                    new Part { Profile = Cylinder(3.65f, 3.8f, 0.515f), Colour = Gold },
                },
            },
            // Capped: a blunt hardened cap ahead of the body (lathe fallback; the 3D view uses the rack projectile).
            [AmmoKinds.APC] = new Design
            {
                Name = "APC shot", LengthCalibres = 3.5f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(0.35f, 0.18f, 0.48f), Colour = new Color(0.45f, 0.46f, 0.48f, 1f) },
                    new Part { Profile = Concat(Cylinder(0.35f, 1.2f, 0.48f), Cylinder(1.2f, 3.5f, 0.5f)), Colour = Steel },
                    new Part { Profile = Cylinder(2.95f, 3.1f, 0.515f), Colour = Gold },
                },
            },
            [AmmoKinds.APCHE] = new Design
            {
                Name = "APC-HE shell", LengthCalibres = 3.7f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(0.35f, 0.18f, 0.48f), Colour = new Color(0.45f, 0.46f, 0.48f, 1f) },
                    new Part { Profile = Concat(Cylinder(0.35f, 1.2f, 0.48f), Cylinder(1.2f, 3.7f, 0.5f)), Colour = new Color(0.28f, 0.29f, 0.25f, 1f) },
                    new Part { Profile = Cylinder(1.9f, 2.0f, 0.505f), Colour = new Color(0.75f, 0.15f, 0.1f, 1f) },
                    new Part { Profile = Cylinder(3.15f, 3.3f, 0.515f), Colour = Gold },
                },
            },
            // Ballistic-capped: a thin pointed windshield over the blunt cap.
            [AmmoKinds.APCBC] = new Design
            {
                Name = "APCBC shot", LengthCalibres = 4.1f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(1.0f, 0.03f, 0.48f), Colour = new Color(0.20f, 0.20f, 0.21f, 1f) },
                    new Part { Profile = Cylinder(1.0f, 1.8f, 0.48f), Colour = new Color(0.45f, 0.46f, 0.48f, 1f) },
                    new Part { Profile = Cylinder(1.8f, 4.1f, 0.5f), Colour = Steel },
                    new Part { Profile = Cylinder(3.55f, 3.7f, 0.515f), Colour = Gold },
                },
            },
            [AmmoKinds.APCBCHE] = new Design
            {
                Name = "APCBC-HE shell", LengthCalibres = 4.3f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(1.0f, 0.03f, 0.48f), Colour = new Color(0.20f, 0.20f, 0.21f, 1f) },
                    new Part { Profile = Cylinder(1.0f, 1.8f, 0.48f), Colour = new Color(0.45f, 0.46f, 0.48f, 1f) },
                    new Part { Profile = Cylinder(1.8f, 4.3f, 0.5f), Colour = new Color(0.28f, 0.29f, 0.25f, 1f) },
                    new Part { Profile = Cylinder(2.5f, 2.6f, 0.505f), Colour = new Color(0.75f, 0.15f, 0.1f, 1f) },
                    new Part { Profile = Cylinder(3.75f, 3.9f, 0.515f), Colour = Gold },
                },
            },
            // APCR: light alloy body, a dark core tip showing at the nose.
            [AmmoKinds.APCR] = new Design
            {
                Name = "APCR shot", LengthCalibres = 3.2f,
                Parts = new[]
                {
                    new Part { Profile = OgiveNose(0.3f, 0.02f, 0.22f), Colour = new Color(0.16f, 0.16f, 0.17f, 1f) },
                    new Part { Profile = Concat(OgiveNose(1.0f, 0.22f).AsSpanShift(0.3f), Cylinder(1.3f, 3.2f, 0.5f)),
                               Colour = new Color(0.62f, 0.63f, 0.65f, 1f) },
                    new Part { Profile = Cylinder(2.65f, 2.8f, 0.515f), Colour = Gold },
                },
            },
            // Sub-calibre rounds are drawn at the rod's own diameter (the registered calibre), in rod diameters.
            [AmmoKinds.APDS] = new Design
            {
                Name = "APDS core", LengthCalibres = 5.5f,
                Parts = new[]
                {
                    new Part { Profile = Concat(OgiveNose(1.2f, 0.05f), Cylinder(1.2f, 5.0f, 0.5f)), Colour = new Color(0.16f, 0.16f, 0.17f, 1f) },
                    new Part { Profile = Cylinder(4.2f, 5.5f, 0.56f), Colour = new Color(0.62f, 0.63f, 0.65f, 1f) },
                },
            },
            [AmmoKinds.APFSDS] = new Design
            {
                Name = "APFSDS dart", LengthCalibres = 20f,
                Parts = new[]
                {
                    new Part { Profile = Concat(OgiveNose(2.5f, 0.05f), Cylinder(2.5f, 20f, 0.5f)), Colour = new Color(0.24f, 0.24f, 0.26f, 1f) },
                    new Part { Profile = Concat(Cylinder(17f, 18f, 0.5f), Cylinder(18f, 20f, 1.3f)), Colour = new Color(0.55f, 0.56f, 0.58f, 1f) },
                },
            },
            [AmmoKinds.HEATFS] = new Design
            {
                Name = "HEAT-FS shell", LengthCalibres = 5.5f,
                Parts = new[]
                {
                    new Part { Profile = Concat(Cylinder(0f, 1.2f, 0.06f), OgiveNose(1.0f, 0.06f, 0.4f).AsSpanShift(1.2f)), Colour = FuzeGrey },
                    new Part { Profile = Concat(Cylinder(2.2f, 3.8f, 0.4f), Cylinder(3.8f, 4.6f, 0.15f)),
                               Colour = new Color(0x24 / 255f, 0x4c / 255f, 0x4b / 255f, 1f) },
                    new Part { Profile = Cylinder(4.6f, 5.5f, 0.5f), Colour = new Color(0.45f, 0.46f, 0.48f, 1f) },
                },
            },
        };

        private static readonly Dictionary<(int, int), Model> cache = new Dictionary<(int, int), Model>();

        /// <summary>The model of this ammo type at this calibre (metres), built once and cached.</summary>
        internal static Model For(int kind, float calibreM)
        {
            if (!Designs.TryGetValue(kind, out var design)) design = Designs[AmmoKinds.AP];
            int key = Mathf.RoundToInt(calibreM * 10000f);
            if (cache.TryGetValue((kind, key), out var model) && model.Parts.TrueForAll(p => p.mesh != null)) return model;
            model = new Model { Design = design, Length = design.LengthCalibres * calibreM };
            foreach (var part in design.Parts)
            {
                var mesh = Lathe(part.Profile, calibreM, 16);
                if (mesh != null) model.Parts.Add((mesh, part.Colour));
            }
            if (cache.Count > 64) cache.Clear();
            cache[(kind, key)] = model;
            return model;
        }

        /// <summary>Solid of revolution about Z (closed at both ends), scaled by the calibre.</summary>
        private static Mesh Lathe((float z, float r)[] profile, float calibre, int sides)
        {
            try
            {
                var verts = new List<Vector3>();
                var tris = new List<int>();
                int n = profile.Length;
                for (int i = 0; i < n; i++)
                    for (int s = 0; s < sides; s++)
                    {
                        float a = s * Mathf.PI * 2f / sides;
                        float r = profile[i].r * calibre;
                        verts.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, -profile[i].z * calibre));
                    }
                for (int i = 0; i < n - 1; i++)
                    for (int s = 0; s < sides; s++)
                    {
                        int a = i * sides + s, b = i * sides + (s + 1) % sides;
                        int c = (i + 1) * sides + s, d = (i + 1) * sides + (s + 1) % sides;
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                // Caps.
                int front = verts.Count; verts.Add(new Vector3(0f, 0f, -profile[0].z * calibre));
                int back = verts.Count; verts.Add(new Vector3(0f, 0f, -profile[n - 1].z * calibre));
                for (int s = 0; s < sides; s++)
                {
                    int s1 = (s + 1) % sides;
                    tris.Add(front); tris.Add(s1); tris.Add(s);
                    int o = (n - 1) * sides;
                    tris.Add(back); tris.Add(o + s); tris.Add(o + s1);
                }
                var mesh = new Mesh();
                mesh.vertices = new Il2CppStructArray<Vector3>(verts.ToArray());
                mesh.triangles = new Il2CppStructArray<int>(tris.ToArray());
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                UnityEngine.Object.DontDestroyOnLoad(mesh);
                mesh.hideFlags = HideFlags.HideAndDontSave;
                return mesh;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Shell model could not be built: {e.Message}");
                return null;
            }
        }

        private static (float, float)[] AsSpanShift(this (float, float)[] p, float dz)
        {
            var o = new (float, float)[p.Length];
            for (int i = 0; i < p.Length; i++) o[i] = (p[i].Item1 + dz, p[i].Item2);
            return o;
        }
    }

    /// <summary>The game's projectile mesh and material, taken from any built ammo rack model.</summary>
    internal static class RackAssets
    {
        internal static Mesh ProjectileMesh;
        internal static Material Material;
        internal static int Layer;
        internal static uint RenderingLayerMask = 1;
        private static float nextSearch;

        internal static bool Ready => ProjectileMesh != null && Material != null;

        internal static void Capture(AmmoRackModel rack)
        {
            if (Ready || rack == null) return;
            try
            {
                Material mat = rack.loadedMaterial != null ? rack.loadedMaterial : rack.material;
                Mesh mesh = rack.projectileMeshLOD;
                var models = rack.models;
                if (models != null)
                    for (int i = 0; i < models.Count && (mesh == null || mat == null); i++)
                    {
                        var shell = models[i];
                        if (shell == null) continue;
                        if (mesh == null && shell.ProjectileMeshFilter != null) mesh = shell.ProjectileMeshFilter.sharedMesh;
                        if (mat == null && shell.ProjectileRenderer != null) mat = shell.ProjectileRenderer.sharedMaterial;
                    }
                if (mesh == null || mat == null) return;
                ProjectileMesh = mesh;
                Material = mat;
                if (models != null && models.Count > 0 && models[0]?.ProjectileRenderer != null)
                {
                    var r = models[0].ProjectileRenderer;
                    Layer = r.gameObject.layer;
                    RenderingLayerMask = r.renderingLayerMask;
                }
                Plugin.Verb($"Shell model: using the rack projectile mesh '{mesh.name}' (bounds {mesh.bounds.size}) and material '{mat.name}'.");
            }
            catch (Exception e) { Plugin.Verb($"Shell model: rack assets not readable: {e.Message}"); }
        }

        /// <summary>Look for a built rack in the scene (at most twice a second).</summary>
        internal static bool TryFind()
        {
            if (Ready) return true;
            if (Time.unscaledTime < nextSearch) return false;
            nextSearch = Time.unscaledTime + 0.5f;
            try
            {
                var found = UnityEngine.Object.FindObjectsOfType<AmmoRackModel>();
                if (found != null)
                    foreach (var r in found) { Capture(r); if (Ready) break; }
            }
            catch (Exception e) { Plugin.Verb($"Shell model: rack search failed: {e.Message}"); }
            return Ready;
        }
    }

    /// <summary>
    /// The shell in flight: a real renderer with the rack projectile's mesh and material, created
    /// while the shell flies and destroyed when it stops, detonates, leaves or the replay ends.
    /// </summary>
    internal static class ReplayShellObject
    {
        private static GameObject root;
        private static Transform body;
        private static MeshFilter filter;
        private static MeshRenderer renderer;
        private static (int kind, int calibre) shownKey = (-1, -1);
        private static int shownFrame = -10;
        private static readonly System.Collections.Generic.Dictionary<IntPtr, int> noseSign = new();

        /// <summary>Place the shell's nose at <paramref name="nose"/>, pointing along <paramref name="flight"/>. False: no textured model available.</summary>
        internal static bool Show(int kind, float calibre, float length, Vector3 nose, Vector3 flight)
        {
            var design = ShellModels.DesignFor(kind);
            if (design.Source != ShellModels.Source.RackProjectile) return false;
            Mesh mesh = design.MeshOverride?.Invoke();
            Material mat = design.MaterialOverride?.Invoke();
            if (mesh == null || mat == null)
            {
                if (!RackAssets.TryFind()) return false;
                mesh ??= RackAssets.ProjectileMesh;
                mat ??= RackAssets.Material;
            }
            try
            {
                if (root == null)
                {
                    root = new GameObject("AmmoOverhaul_ReplayShell");
                    root.hideFlags = HideFlags.DontSave;
                    var child = new GameObject("Body");
                    child.hideFlags = HideFlags.DontSave;
                    body = child.transform;
                    body.SetParent(root.transform, false);
                    filter = child.AddComponent<MeshFilter>();
                    renderer = child.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    root.layer = child.layer = RackAssets.Layer;
                    try { renderer.renderingLayerMask = RackAssets.RenderingLayerMask; } catch { }
                    shownKey = (-1, -1);
                }
                var key = (kind, Mathf.RoundToInt(calibre * 10000f));
                if (key != shownKey || filter.sharedMesh != mesh)
                {
                    filter.sharedMesh = mesh;
                    renderer.sharedMaterial = mat;
                    Fit(mesh, calibre, length);
                    shownKey = key;
                }
                root.transform.SetPositionAndRotation(nose, Quaternion.LookRotation(flight.normalized));
                if (!root.activeSelf) root.SetActive(true);
                shownFrame = Time.frameCount;
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Penetration replay: textured shell model failed ({e.Message}); using the plain one.");
                Hide();
                design.Source = ShellModels.Source.Lathe;
                return false;
            }
        }

        /// <summary>Scale and turn the mesh so its nose tip sits at the root and points along +Z.</summary>
        private static void Fit(Mesh mesh, float calibre, float length)
        {
            Bounds b = mesh.bounds;
            Vector3 size = b.size;
            int ax = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Vector3 axis = ax == 0 ? Vector3.right : ax == 1 ? Vector3.up : Vector3.forward;
            float meshLen = Math.Max(1e-5f, size[ax]);
            float meshDia = Math.Max(1e-5f, Math.Max(size[(ax + 1) % 3], size[(ax + 2) % 3]));
            int sign = NoseSign(mesh, b, ax);
            Vector3 scale = Vector3.one * (calibre / meshDia);
            scale[ax] = length / meshLen;
            Quaternion r = Quaternion.FromToRotation(axis * sign, Vector3.forward);
            Vector3 tip = b.center + axis * (sign * meshLen * 0.5f);
            body.localRotation = r;
            body.localScale = scale;
            body.localPosition = -(r * Vector3.Scale(tip, scale));
        }

        /// <summary>+1 if the nose is at the +axis end of the mesh, -1 if at the -axis end (narrower end = nose).</summary>
        private static int NoseSign(Mesh mesh, Bounds b, int ax)
        {
            if (noseSign.TryGetValue(mesh.Pointer, out int s)) return s;
            s = 1;
            try
            {
                if (mesh.isReadable)
                {
                    var verts = mesh.vertices;
                    float lo = b.min[ax], hi = b.max[ax], band = (hi - lo) * 0.15f;
                    float rLo = 0f, rHi = 0f;
                    Vector3 c = b.center;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i] - c;
                        float along = verts[i][ax];
                        v[ax] = 0f;
                        float rad = v.magnitude;
                        if (along <= lo + band) rLo = Math.Max(rLo, rad);
                        if (along >= hi - band) rHi = Math.Max(rHi, rad);
                    }
                    s = rHi < rLo ? 1 : -1;
                    Plugin.Verb($"Shell model: mesh '{mesh.name}' axis {"XYZ"[ax]}, end radii {rLo:0.###} / {rHi:0.###}, nose at {(s > 0 ? "+" : "-")}{"XYZ"[ax]}.");
                }
                else Plugin.Verb($"Shell model: mesh '{mesh.name}' is not readable; assuming the nose is at +{"XYZ"[ax]}.");
            }
            catch (Exception e) { Plugin.Verb($"Shell model: nose check failed: {e.Message}"); }
            noseSign[mesh.Pointer] = s;
            return s;
        }

        internal static void Hide()
        {
            try { if (root != null) UnityEngine.Object.Destroy(root); } catch { }
            root = null; body = null; filter = null; renderer = null;
            shownKey = (-1, -1);
        }

        /// <summary>Every frame: delete the model if it was not placed in the last frame (shell gone, view closed).</summary>
        internal static void HideIfStale()
        {
            if (root != null && Time.frameCount - shownFrame > 1) Hide();
            else if (root == null && body != null) Hide(); // destroyed with the scene
        }
    }
}
