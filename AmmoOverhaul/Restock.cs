using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /*
     * Restocking (staged ammunition).
     *
     * Every cannon has a LoadTask, updated every frame by its loader. When that task has sat loaded
     * with nothing to do for "Idle time before restocking" seconds, and one of the cannon's racks
     * holds less than it did at spawn, the loader takes one item (complete round, projectile or
     * charge) from the furthest rack that has some and puts it in the closest rack that is short.
     * Items only move between racks of the same kind, shell size and (for rounds and projectiles)
     * ammo type, and only towards the breech. The move takes (distance of the source rack to the
     * breech + distance of the target rack to the breech) x "Restock seconds per metre".
     *
     * If the cannon needs loading meanwhile, the restock is abandoned and the item goes back to
     * its source rack. Restocking only advances while the loader is updating the task.
     */
    internal static class Restock
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> IdleSeconds;
        internal static ConfigEntry<float> TimeMultiplier;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Restocking";
            Enabled = config.Bind(s, "Enabled", true,
                "Idle loaders move ammunition from far racks to the racks closest to the breech.");
            IdleSeconds = config.Bind(s, "Idle time before restocking (s)", 5f,
                "How long the loader must have nothing to do before starting a restock.");
            TimeMultiplier = config.Bind(s, "Restock time multiplier", 1f,
                "Restock time = (time to load from the source rack + time to load from the target rack) x this. " +
                "Load times use the same rules as real loading (item weight, distance, the loader's speed).");
            ApheConfig.RemoveOrphan(config, s, "Restock seconds per metre");
            if (ApheConfig.ResetRestockEnabled && !Enabled.Value)
            {
                Enabled.Value = true;
                Plugin.Logger.LogInfo("Restocking switched back on (an earlier version turned it off after a display error).");
            }
        }

        internal sealed class Rack
        {
            public AmmoRackBehaviour Behaviour;
            public RackKind Kind;
            public float Distance;
            public string Group;
        }

        internal sealed class Job
        {
            public AmmoRackBehaviour Source, Target;
            public RackKind Kind;
            public float ManipulationWork, TravelWork; // both racks together, in LoadTask units
            public float Progress;                      // 0..1
            public float SourceDistance, TargetDistance;

            /// <summary>Seconds for the whole restock at the loader's current speeds.</summary>
            public float Seconds(float travelSpeed, float manipulationSpeed) =>
                (ManipulationWork / Math.Max(0.01f, manipulationSpeed) + TravelWork / Math.Max(0.01f, travelSpeed))
                * Math.Max(0.01f, TimeMultiplier.Value);
        }

        internal sealed class TaskState
        {
            public float Idle;
            public Job Job;
            public float LastTick;
            public bool Player;
            public float PlayerCheckTime = -10f;
            public float NextSearch;
            public bool StockRecorded;
            public float TravelSpeed = 1f, ManipulationSpeed = 1f;
        }

        internal static readonly Dictionary<IntPtr, TaskState> Tasks = new();

        /// <summary>Each weapon's loader task, by the weapon's GameObject instance id.</summary>
        internal static readonly Dictionary<int, LoadTask> TaskByWeapon = new();
        private static readonly HashSet<IntPtr> remembered = new();

        internal static void RememberWeapon(LoadTask task)
        {
            if (!remembered.Add(task.Pointer)) return;
            try
            {
                var component = task.rackLookup?.TryCast<VehicleAmmoRackFinder>()?.component;
                if (component != null) TaskByWeapon[component.gameObject.GetInstanceID()] = task;
            }
            catch { }
        }
        private static readonly Dictionary<IntPtr, int> initialStock = new();

        internal static TaskState StateFor(LoadTask task)
        {
            if (!Tasks.TryGetValue(task.Pointer, out var st)) Tasks[task.Pointer] = st = new TaskState();
            return st;
        }

        internal static bool Idle(LoadTask task)
        {
            try { return task.state == LoadState.Loaded && (int)task.currentRequest == 0; }
            catch { return false; }
        }

        /// <summary>All racks this cannon can load from, with their distance to the breech.</summary>
        internal static List<Rack> RacksOf(LoadTask task)
        {
            var list = new List<Rack>();
            var finder = task.rackLookup?.TryCast<VehicleAmmoRackFinder>();
            if (finder == null) return list;

            if (Loading.Finders.TryGetValue(finder.Pointer, out var data))
            {
                foreach (var e in data.Racks)
                {
                    AmmoRackBehaviour b = null;
                    try { b = e.Rack?.behaviour; RackMix.Track(e.Rack); } catch { }
                    if (b != null) list.Add(Make(b, e.Kind, e.Path));
                }
            }

            var magazine = AutocannonFeed.MagazineOf(finder);
            if (magazine != null)
            {
                AmmoRackBehaviour b = null;
                try { b = magazine.Rack?.behaviour; RackMix.Track(magazine.Rack); } catch { }
                if (b != null) list.Add(Make(b, RackKind.Magazine, magazine.Path));
            }

            var sources = finder.sources;
            var paths = finder.paths;
            if (sources != null)
            {
                for (int i = 0; i < sources.Length; i++)
                {
                    AmmoRackBehaviour b = null;
                    try { var ar = sources[i]?.TryCast<AmmoRack>(); b = ar?.behaviour; RackMix.Track(ar); } catch { }
                    if (b == null) continue;
                    var path = paths != null && i < paths.Length ? paths[i] : null;
                    list.Add(Make(b, RackKind.Vanilla, path));
                }
            }

            foreach (var r in list)
                if (!initialStock.ContainsKey(r.Behaviour.Pointer))
                    initialStock[r.Behaviour.Pointer] = r.Behaviour.AmountStored;
            return list;
        }

        private static Rack Make(AmmoRackBehaviour b, RackKind kind, VehicleComponentPath path)
        {
            float d = 0f;
            try { if (path != null) { path.Update(); d = path.Distance; } } catch { }
            string group = kind == RackKind.Charge
                ? $"C:{b.ShellSizeID.Value}"
                : $"{(kind == RackKind.Projectile ? "P" : "V")}:{b.ShellSizeID.Value}:{b.StoredTypeID.Value}";
            return new Rack { Behaviour = b, Kind = kind, Distance = d, Group = group };
        }

        /// <summary>
        /// How full a rack is restocked: its capacity. (The stock seen on the loader's first update is
        /// already one short, since the opening load happens inside that update.) A rack spawned with
        /// more than its nominal capacity keeps that larger figure.
        /// </summary>
        /// <summary>Stock first seen on the loader's first update (one less than spawn for the rack the opening round came from).</summary>
        internal static int SpawnStock(AmmoRackBehaviour b) =>
            initialStock.TryGetValue(b.Pointer, out int n) ? n : -1;

        internal static int Initial(AmmoRackBehaviour b)
        {
            int capacity = 0;
            try { capacity = b.Capacity; } catch { }
            int seen = initialStock.TryGetValue(b.Pointer, out int n) ? n : 0;
            return Math.Max(capacity, seen);
        }

        /// <summary>Starts a restock if a rack near the breech is short and a further rack of the same group has stock.</summary>
        internal static Job TryStart(LoadTask task, TaskState st)
        {
            var racks = RacksOf(task);
            if (racks.Count < 2) return null;
            racks.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            foreach (var target in racks)
            {
                if (RackMix.IsMixed(target.Behaviour)) continue;
                if (target.Behaviour.AmountStored >= Initial(target.Behaviour)) continue;
                Rack source = null;
                foreach (var r in racks)
                {
                    if (r.Group != target.Group || r.Behaviour.Pointer == target.Behaviour.Pointer) continue;
                    if (RackMix.IsMixed(r.Behaviour)) continue;
                    if (r.Distance <= target.Distance + 0.01f || r.Behaviour.AmountStored < 1) continue;
                    if (source == null || r.Distance > source.Distance) source = r;
                }
                if (source == null) continue;
                float sm, st1, tm, tt;
                try
                {
                    Loading.RackWork(source.Behaviour, source.Kind, source.Distance, out sm, out st1);
                    Loading.RackWork(target.Behaviour, target.Kind, target.Distance, out tm, out tt);
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning($"Restock timing failed: {e.Message}");
                    return null;
                }
                if (!source.Behaviour.TakeShell()) continue;
                var job = new Job
                {
                    Source = source.Behaviour,
                    Target = target.Behaviour,
                    Kind = target.Kind,
                    SourceDistance = source.Distance,
                    TargetDistance = target.Distance,
                    ManipulationWork = sm + tm,
                    TravelWork = st1 + tt,
                };
                float sourceSecs = sm / Math.Max(0.01f, st.ManipulationSpeed) + st1 / Math.Max(0.01f, st.TravelSpeed);
                float targetSecs = tm / Math.Max(0.01f, st.ManipulationSpeed) + tt / Math.Max(0.01f, st.TravelSpeed);
                Plugin.Verb($"Restock started: {Describe(job.Kind)} from rack at {source.Distance:0.00} m " +
                            $"({source.Behaviour.AmountStored} left, {sourceSecs:0.0} s to load from) to rack at {target.Distance:0.00} m " +
                            $"({target.Behaviour.AmountStored}/{Initial(target.Behaviour)}, {targetSecs:0.0} s to load from): " +
                            $"{job.Seconds(st.TravelSpeed, st.ManipulationSpeed):0.0} s.");
                return job;
            }
            return null;
        }

        internal static void Complete(Job job)
        {
            int before = job.Target.AmountStored;
            try { job.Target.LoadAmmo(1); } catch { }
            if (job.Target.AmountStored > before)
            {
                Plugin.Verb($"Restock done: {Describe(job.Kind)} now {job.Target.AmountStored} in the rack at {job.TargetDistance:0.00} m.");
                return;
            }
            try { job.Source.LoadAmmo(1); } catch { }
            Plugin.Verb($"Restock target rack would not take the {Describe(job.Kind)}; returned it.");
        }

        internal static void Abort(Job job, string reason)
        {
            try { job.Source.LoadAmmo(1); } catch { }
            Plugin.Verb($"Restock abandoned ({reason}); {Describe(job.Kind)} returned to its rack.");
        }

        private static string Describe(RackKind kind) => kind switch
        {
            RackKind.Projectile => "projectile",
            RackKind.Charge => "charge",
            _ => "round",
        };

        // --- player vehicle ---------------------------------------------------------------

        private static Sprocket.Gameplay.VehicleControl.VehicleController controller;
        private static float controllerSearch = -10f;

        internal static bool IsPlayerTask(LoadTask task)
        {
            try
            {
                var finder = task.rackLookup?.TryCast<VehicleAmmoRackFinder>();
                var cannon = finder?.component;
                if (cannon == null) return false;
                if ((controller == null || controller.WasCollected) && Time.unscaledTime - controllerSearch > 2f)
                {
                    controllerSearch = Time.unscaledTime;
                    controller = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.VehicleControl.VehicleController>();
                }
                if (controller == null) return false;
                var go = new IVehicleController(controller.Pointer).ControlledVehicleGameObject;
                if (go == null) return false;
                return cannon.transform.IsChildOf(go.transform) || cannon.transform.root == go.transform.root;
            }
            catch { return false; }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Update))]
    internal static class RestockUpdatePatch
    {
        /// <summary>The cannon needs loading: drop the restock first so the loader is free.</summary>
        private static void Prefix(LoadTask __instance)
        {
            try
            {
                if (!Restock.Tasks.TryGetValue(__instance.Pointer, out var st) || st.Job == null) return;
                if (Restock.Idle(__instance)) return;
                Restock.Abort(st.Job, "the cannon needs loading");
                st.Job = null;
                st.Idle = 0f;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Restock abort failed: {e.Message}"); }
        }

        private static void Postfix(LoadTask __instance, float travelSpeed, float manipulationSpeed, float deltaTime)
        {
            try
            {
                Restock.RememberWeapon(__instance);
                if (Restock.Enabled == null || !Restock.Enabled.Value) return;
                var st = Restock.StateFor(__instance);
                float now = Time.time;
                st.LastTick = now;
                if (travelSpeed > 0f) st.TravelSpeed = travelSpeed;
                if (manipulationSpeed > 0f) st.ManipulationSpeed = manipulationSpeed;
                if (!st.StockRecorded)
                {
                    st.StockRecorded = true;
                    Restock.RacksOf(__instance); // remembers every rack's stock at spawn
                }
                var feed = AutoloaderFeeds.Of(__instance);
                if (feed != null && AutoloaderFeeds.Refill(__instance, feed, deltaTime, Restock.Idle(__instance) && st.Idle >= Restock.IdleSeconds.Value)) return;
                if (now - st.PlayerCheckTime > 1f)
                {
                    st.PlayerCheckTime = now;
                    st.Player = Restock.IsPlayerTask(__instance);
                }

                if (!Restock.Idle(__instance)) { st.Idle = 0f; return; }
                st.Idle += deltaTime;

                if (st.Job != null)
                {
                    st.Job.Progress += deltaTime / Math.Max(0.05f, st.Job.Seconds(st.TravelSpeed, st.ManipulationSpeed));
                    if (st.Job.Progress >= 1f)
                    {
                        Restock.Complete(st.Job);
                        st.Job = null;
                        st.NextSearch = now; // look for the next item straight away
                    }
                    return;
                }

                if (st.Idle < Restock.IdleSeconds.Value || now < st.NextSearch) return;
                st.NextSearch = now + 1f; // nothing to do: check again in a second
                st.Job = Restock.TryStart(__instance, st);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Restock update failed: {e}"); }
        }
    }

    /// <summary>
    /// Loader icon inside a ring that empties counter-clockwise as the restock progresses, built
    /// from uGUI Images on an overlay canvas (IMGUI's DrawTexture is not in this game's build).
    /// The ring is a radial-filled Image: filled clockwise from 12 o'clock, so lowering the fill
    /// erases it counter-clockwise.
    /// </summary>
    public class RestockOverlay : MonoBehaviour
    {
        public RestockOverlay(IntPtr ptr) : base(ptr) { }

        private const float Size = 64f, Scale = 1.1f;

        private sealed class Indicator
        {
            public GameObject Root;
            public UnityEngine.UI.Image Ring, Icon;
        }

        private GameObject canvasObject;
        private readonly List<Indicator> indicators = new();
        private Sprite ringSprite, loaderIcon;
        private float iconSearch = -10f;
        private bool failed;

        private void Update()
        {
            if (failed) return;
            try
            {
                int shown = 0;
                if (Restock.Enabled != null && Restock.Enabled.Value)
                {
                    float now = Time.time;
                    foreach (var st in Restock.Tasks.Values)
                    {
                        var job = st.Job;
                        if (job == null || !st.Player || now - st.LastTick > 0.5f) continue;
                        Show(shown++, 1f - Mathf.Clamp01(job.Progress));
                    }
                }
                for (int i = shown; i < indicators.Count; i++)
                    if (indicators[i].Root.activeSelf) indicators[i].Root.SetActive(false);
            }
            catch (Exception e)
            {
                failed = true; // only the indicator is lost; restocking carries on
                Plugin.Logger.LogError($"Restock indicator disabled: {e}");
            }
        }

        private void Show(int index, float remaining)
        {
            while (indicators.Count <= index) indicators.Add(Create(indicators.Count));
            var ind = indicators[index];
            if (!ind.Root.activeSelf) ind.Root.SetActive(true);
            ind.Ring.fillAmount = remaining;
            if (ind.Icon.sprite == null)
            {
                var icon = LoaderIcon();
                if (icon != null) { ind.Icon.sprite = icon; ind.Icon.enabled = true; }
            }
        }

        private void EnsureCanvas()
        {
            if (canvasObject != null) return;
            canvasObject = new GameObject("AmmoOverhaul Restock Canvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            ringSprite = MakeRingSprite();
        }

        private Indicator Create(int index)
        {
            EnsureCanvas();
            var root = new GameObject($"Restock indicator {index}");
            root.transform.SetParent(canvasObject.transform, false);
            var rt = root.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(Size, Size);
            rt.localScale = new Vector3(Scale, Scale, 1f);
            rt.anchoredPosition = new Vector2(index * (Size + 14f) * Scale, 182f);

            var track = Child(root, "Track", Size);
            track.sprite = ringSprite;
            track.color = new Color(0f, 0f, 0f, 0.35f);
            track.raycastTarget = false;

            var ring = Child(root, "Ring", Size);
            ring.sprite = ringSprite;
            ring.color = Color.white;
            ring.type = UnityEngine.UI.Image.Type.Filled;
            ring.fillMethod = UnityEngine.UI.Image.FillMethod.Radial360;
            ring.fillOrigin = (int)UnityEngine.UI.Image.Origin360.Top;
            ring.fillClockwise = true;
            ring.fillAmount = 1f;
            ring.raycastTarget = false;

            var icon = Child(root, "Loader", Size * 0.56f);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            icon.enabled = false; // until the sprite is found

            return new Indicator { Root = root, Ring = ring, Icon = icon };
        }

        private static UnityEngine.UI.Image Child(GameObject parent, string name, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.anchoredPosition = Vector2.zero;
            return go.AddComponent<UnityEngine.UI.Image>();
        }

        /// <summary>A white anti-aliased ring, 8 px thick on a 96 px texture. Null if textures can't be made.</summary>
        private static Sprite MakeRingSprite()
        {
            const int n = 96;
            try
            {
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                float c = (n - 1) / 2f, outer = n / 2f - 1f, inner = outer - 9f;
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x - c, dy = y - c, r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - inner + 0.5f);
                        px[y * n + x] = new Color(1f, 1f, 1f, a);
                    }
                tex.SetPixels(px);
                tex.Apply(false);
                var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
                UnityEngine.Object.DontDestroyOnLoad(tex);
                UnityEngine.Object.DontDestroyOnLoad(sprite);
                return sprite;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Restock ring texture unavailable ({e.Message}); using a plain disc.");
                return null;
            }
        }

        private Sprite LoaderIcon()
        {
            if (loaderIcon != null || Time.unscaledTime - iconSearch < 5f) return loaderIcon;
            iconSearch = Time.unscaledTime;
            try
            {
                foreach (var id in new[] { "Loader", "loader", "Load", "CannonBreech", "Breech" })
                {
                    if (GameIcons.TryGet(id, out Sprite s) && s != null) { loaderIcon = s; Plugin.Verb($"Restock icon: '{id}'."); return s; }
                }
                var lookup = GameIcons.lookup;
                if (lookup != null)
                {
                    var names = new List<string>();
                    string picked = null;
                    foreach (var kv in lookup)
                    {
                        string key = kv.Key ?? "";
                        if (key.IndexOf("load", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        names.Add(key);
                        if (loaderIcon == null && key.IndexOf("unload", StringComparison.OrdinalIgnoreCase) < 0 && kv.Value.sprite != null)
                        {
                            loaderIcon = kv.Value.sprite;
                            picked = key;
                        }
                    }
                    Plugin.Verb($"Restock icon candidates: [{string.Join(", ", names)}] ({lookup.Count} icons in total); using '{picked ?? "none"}'.");
                }
            }
            catch (Exception e) { Plugin.Verb($"Restock icon lookup failed: {e.Message}"); }
            return loaderIcon;
        }
    }
}