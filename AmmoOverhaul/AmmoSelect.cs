using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /*
     * Ammunition selection.
     *
     * Every loader (LoadTask) has a wanted ammo type. For the player's cannons it is the type picked
     * with the number keys (first type alphabetically by default); for AI cannons it is the type
     * with the highest AI priority (ties: alphabetical). Loading.TrySelectPair and the vanilla rack
     * filter in LoadTaskUpdateRequestPatch only fetch rounds of that type. When the wanted type runs
     * out, the next type (player: alphabetical, AI: by priority) takes over.
     *
     * Types are named by label ("AP", "APHE"); new ammo types only need a label and an AI priority.
     */
    internal static class AmmoSelect
    {
        /// <summary>
        /// Ammo types a gun can switch between (keys 1-5). A gun fed more types than this only shows
        /// and switches between the first five (alphabetical); the rest are loaded when those run out.
        /// </summary>
        internal const int MaxTypes = 5;

        private static ConfigEntry<int> apPriority, aphePriority, hePriority, heatPriority, apcPriority, apcHePriority, apcrPriority;
        private static ConfigEntry<int> apcbcPriority, apcbcHePriority, apdsPriority, apfsdsPriority, heatFsPriority;
        private static ConfigEntry<string>[] keyOverrides;
        private static string[] savedKeys;

        /// <summary>Keys 1-5 (rebindable under Options > Controls as "Ammo selection 1".."Ammo selection 5").</summary>
        internal static InputAction[] Keys;

        internal static void EnsureKeys()
        {
            if (Keys != null) return;
            Keys = new InputAction[MaxTypes];
            savedKeys = new string[MaxTypes];
            for (int i = 0; i < MaxTypes; i++)
            {
                var a = new InputAction($"Ammo selection {i + 1}", InputActionType.Button, $"<Keyboard>/{i + 1}", null, null, null);
                string json = keyOverrides?[i].Value;
                if (!string.IsNullOrEmpty(json))
                {
                    try { a.LoadBindingOverridesFromJson(json, true); }
                    catch (Exception e) { Plugin.Logger.LogWarning($"Ammo selection {i + 1} key binding could not be loaded ({e.Message}); using {i + 1}."); }
                }
                a.Enable();
                Keys[i] = a;
                savedKeys[i] = json;
            }
        }

        /// <summary>Stores rebinds made in the Controls menu in the mod's config.</summary>
        internal static void SaveIfRebound()
        {
            if (Keys == null || keyOverrides == null) return;
            for (int i = 0; i < Keys.Length; i++)
            {
                string json;
                try { json = Keys[i].SaveBindingOverridesAsJson(); } catch { continue; }
                if (json == null || json == savedKeys[i]) continue;
                savedKeys[i] = json;
                keyOverrides[i].Value = json;
                Plugin.Verb($"Ammo selection {i + 1} key rebound.");
            }
        }

        internal static void Bind(ConfigFile config)
        {
            keyOverrides = new ConfigEntry<string>[MaxTypes];
            for (int i = 0; i < MaxTypes; i++)
                keyOverrides[i] = config.Bind("Ammo selection", $"Ammo selection {i + 1} key binding overrides", "",
                    $"Saved by the mod when the key is rebound under Options > Controls (default: {i + 1}). Clear it to go back to {i + 1}.");
            apPriority = config.Bind("Ammo selection", "AI priority AP", 75,
                "How much AI crews prefer AP. The AI loads the available type with the highest priority; ties go alphabetically.");
            aphePriority = config.Bind("Ammo selection", "AI priority APHE", 100,
                "How much AI crews prefer APHE. The AI loads the available type with the highest priority; ties go alphabetically.");
            hePriority = config.Bind("Ammo selection", "AI priority HE", 25,
                "How much AI crews prefer HE. The AI loads the available type with the highest priority; ties go alphabetically.");
            heatPriority = config.Bind("Ammo selection", "AI priority HEAT", 50,
                "How much AI crews prefer HEAT. The AI loads the available type with the highest priority; ties go alphabetically.");
            apcPriority = config.Bind("Ammo selection", "AI priority APC", 75,
                "How much AI crews prefer APC. The AI loads the available type with the highest priority; ties go alphabetically.");
            apcHePriority = config.Bind("Ammo selection", "AI priority APC-HE", 100,
                "How much AI crews prefer APC-HE. The AI loads the available type with the highest priority; ties go alphabetically.");
            apcrPriority = config.Bind("Ammo selection", "AI priority APCR", 90,
                "How much AI crews prefer APCR. The AI loads the available type with the highest priority; ties go alphabetically.");
            apcbcPriority = config.Bind("Ammo selection", "AI priority APCBC", 80, "How much AI crews prefer APCBC.");
            apcbcHePriority = config.Bind("Ammo selection", "AI priority APCBC-HE", 105, "How much AI crews prefer APCBC-HE.");
            apdsPriority = config.Bind("Ammo selection", "AI priority APDS", 110, "How much AI crews prefer APDS.");
            apfsdsPriority = config.Bind("Ammo selection", "AI priority APFSDS", 120, "How much AI crews prefer APFSDS.");
            heatFsPriority = config.Bind("Ammo selection", "AI priority HEAT-FS", 55, "How much AI crews prefer HEAT-FS.");
        }

        internal static string Label(int storedTypeId) => AmmoKinds.Label(AmmoKinds.OfTypeId(storedTypeId));

        internal static int Priority(string label) => label switch
        {
            "APHE" => aphePriority?.Value ?? 100,
            "HE" => hePriority?.Value ?? 25,
            "HEAT" => heatPriority?.Value ?? 50,
            "AP" => apPriority?.Value ?? 75,
            "APC" => apcPriority?.Value ?? 75,
            "APC-HE" => apcHePriority?.Value ?? 100,
            "APCR" => apcrPriority?.Value ?? 90,
            "APCBC" => apcbcPriority?.Value ?? 80,
            "APCBC-HE" => apcbcHePriority?.Value ?? 105,
            "APDS" => apdsPriority?.Value ?? 110,
            "APFSDS" => apfsdsPriority?.Value ?? 120,
            "HEAT-FS" => heatFsPriority?.Value ?? 55,
            _ => 0,
        };

        internal static string LabelOf(AmmoRackBehaviour b)
        {
            try { return Label(b.StoredTypeID.Value); } catch { return null; }
        }

        // --- what a cannon has ---------------------------------------------------------------

        /// <summary>
        /// Rounds of each type this loader can still load, alphabetical. Projectiles from Projectile
        /// Racks only count as far as there are charges for them; vanilla racks hold complete rounds.
        /// </summary>
        internal static SortedDictionary<string, int> Stock(LoadTask task)
        {
            var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int size;
            try { size = task.Request.SizeID.Value; } catch { return result; }

            var projectiles = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int charges = 0;
            foreach (var r in Restock.RacksOf(task))
            {
                int n;
                try { n = r.Behaviour.AmountStored; if (r.Behaviour.ShellSizeID.Value != size) continue; }
                catch { continue; }
                if (n < 1) continue;
                if (r.Kind == RackKind.Charge) { charges += n; continue; }
                var into0 = r.Kind == RackKind.Projectile ? projectiles : result;
                if (RackMix.Of(r.Behaviour) is RackMix.Live mix)
                {
                    for (int k = 0; k < mix.Counts.Length; k++)
                    {
                        if (mix.Counts[k] <= 0 || !mix.Has[k]) continue;
                        string lk = AmmoKinds.Label(k);
                        into0.TryGetValue(lk, out int had);
                        into0[lk] = had + mix.Counts[k];
                    }
                    continue;
                }
                string label = LabelOf(r.Behaviour);
                if (label == null) continue;
                var into = r.Kind == RackKind.Projectile ? projectiles : result;
                into.TryGetValue(label, out int have);
                into[label] = have + n;
            }
            foreach (var kv in projectiles)
            {
                int usable = Math.Min(kv.Value, charges);
                if (usable < 1) continue;
                result.TryGetValue(kv.Key, out int have);
                result[kv.Key] = have + usable;
            }
            AutoloaderFeeds.AddStock(task, result);   // rounds in a working autoloader
            return result;
        }

        // --- what a cannon wants -------------------------------------------------------------

        /// <summary>The player's pick per loader (LoadTask pointer).</summary>
        private static readonly Dictionary<IntPtr, string> chosen = new();
        private static readonly Dictionary<IntPtr, bool> playerTask = new();
        private static readonly Dictionary<IntPtr, string> lastWant = new();
        private static readonly Dictionary<IntPtr, float> wantSince = new();

        /// <summary>Seconds this loader has wanted its current type without a change.</summary>
        internal static float WantedFor(LoadTask task) =>
            wantSince.TryGetValue(task.Pointer, out float since) ? Math.Max(0f, UnityEngine.Time.time - since) : 0f;

        internal static bool IsPlayer(LoadTask task)
        {
            if (playerTask.TryGetValue(task.Pointer, out bool p)) return p;
            p = Restock.IsPlayerTask(task);
            // Only remember a positive answer; the player's vehicle may not be known yet at spawn.
            if (p) playerTask[task.Pointer] = true;
            return p;
        }

        /// <summary>The type this loader should fetch next, or null when it has nothing to load.</summary>
        internal static string Want(LoadTask task) => Want(task, Stock(task));

        internal static string Want(LoadTask task, SortedDictionary<string, int> stock)
        {
            if (stock.Count == 0) return null;
            string want;
            if (IsPlayer(task)) want = PlayerChoice(task, stock);
            else if (aiOverride.TryGetValue(task.Pointer, out var forced) && stock.ContainsKey(forced)) want = forced;
            else
            {
                want = null;
                int best = int.MinValue;
                foreach (var label in stock.Keys) // alphabetical, so the first of equal priorities wins
                {
                    int p = Priority(label);
                    if (p > best) { best = p; want = label; }
                }
            }
            if (!lastWant.TryGetValue(task.Pointer, out var last) || last != want)
            {
                lastWant[task.Pointer] = want;
                wantSince[task.Pointer] = UnityEngine.Time.time;
                Plugin.Verb($"Ammo selection: {(IsPlayer(task) ? "player" : "AI")} cannon will load {want} (available: {Describe(stock)}).");
            }
            return want;
        }

        /// <summary>The player's pick, or the first type alphabetically when none was picked or it ran out.</summary>
        internal static string PlayerChoice(LoadTask task, SortedDictionary<string, int> stock)
        {
            if (chosen.TryGetValue(task.Pointer, out var pick) && stock.ContainsKey(pick)) return pick;
            foreach (var label in stock.Keys) { chosen[task.Pointer] = label; return label; }
            return null;
        }

        /// <summary>The player picks a type. A load of another type in progress starts over with the new type.</summary>
        internal static void Choose(LoadTask task, string label)
        {
            if (chosen.TryGetValue(task.Pointer, out var old) && old == label) return;
            chosen[task.Pointer] = label;
            string loading = null;
            try
            {
                if (task.state == LoadState.Loading)
                {
                    var b = task.rack?.TryCast<AmmoRackBehaviour>();
                    loading = b != null ? LabelOf(b) : null;
                }
            }
            catch { }
            Plugin.Verb($"Ammo selection: player picked {label}{(loading != null ? $" while loading {loading}" : "")}.");
            if (loading == null || loading == label) return;
            try
            {
                // UpdateRequest (patched) puts the round being fetched back and starts a new load.
                task.RequestReload(LoadRequest.Unused);
                Plugin.Verb($"Ammo selection: {loading} load abandoned; loading {label} instead.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Could not restart the load: {e.Message}"); }
        }

        // --- AI preference set by other mods (AiAmmoApi) ---------------------------------------

        private static readonly Dictionary<IntPtr, string> aiOverride = new();

        internal static string AiOverride(LoadTask task) =>
            aiOverride.TryGetValue(task.Pointer, out var l) ? l : null;

        internal static void SetAiOverride(LoadTask task, string label)
        {
            if (IsPlayer(task)) return;
            string old = AiOverride(task);
            if (old == label) return;
            if (label == null) aiOverride.Remove(task.Pointer); else aiOverride[task.Pointer] = label;
            Plugin.Verb($"Ammo selection: AI cannon told to prefer {label ?? "its default priorities"}.");
            try { Want(task); } catch { } // stamps when the wanted type changed
            if (label == null) return;
            try
            {
                if (task.state != LoadState.Loading) return;
                var b = task.rack?.TryCast<AmmoRackBehaviour>();
                string loading = b != null ? LabelOf(b) : null;
                if (loading == null || loading == label || !Stock(task).ContainsKey(label)) return;
                task.RequestReload(LoadRequest.Unused);
                Plugin.Verb($"Ammo selection: AI {loading} load abandoned; loading {label} instead.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Could not restart the AI load: {e.Message}"); }
        }

        private static string Describe(SortedDictionary<string, int> stock)
        {
            var parts = new List<string>();
            foreach (var kv in stock) parts.Add($"{kv.Key} {kv.Value}");
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        // --- vanilla (complete round) racks --------------------------------------------------

        internal sealed class VanillaFilter
        {
            public VehicleAmmoRackFinder Finder;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IAmmoSourceComponent> Sources;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VehicleComponentPath> Paths;
        }

        /// <summary>
        /// Hides vanilla racks of other types from the vanilla rack search for one UpdateRequest call,
        /// and stops vanilla reusing the last rack if it holds another type. Undone by Restore.
        /// </summary>
        internal static VanillaFilter FilterVanilla(LoadTask task, string want)
        {
            if (want == null) return null;
            var finder = task.rackLookup?.TryCast<VehicleAmmoRackFinder>();
            if (finder == null) return null;

            try
            {
                var current = task.rack?.TryCast<AmmoRackBehaviour>();
                var state = task.state;
                bool returnsRound = state == LoadState.Loading ||
                                    (state == LoadState.Loaded && task.currentRequest == LoadRequest.Unused);
                if (current != null && !returnsRound && !RackMix.Prefer(current, want) && LabelOf(current) != want) task.rack = null;
            }
            catch { }

            var sources = finder.sources;
            var paths = finder.paths;
            if (sources == null || sources.Length == 0) return null;
            var keepS = new List<IAmmoSourceComponent>();
            var keepP = new List<VehicleComponentPath>();
            bool removed = false;
            for (int i = 0; i < sources.Length; i++)
            {
                var s = sources[i];
                AmmoRackBehaviour b = null;
                try { var ar = s?.TryCast<AmmoRack>(); b = ar?.behaviour; RackMix.Track(ar); RackMix.Prefer(b, want); } catch { }
                if (b != null && LabelOf(b) != want) { removed = true; continue; }
                keepS.Add(s);
                keepP.Add(paths != null && i < paths.Length ? paths[i] : null);
            }
            if (!removed) return null;
            var saved = new VanillaFilter { Finder = finder, Sources = sources, Paths = paths };
            finder.sources = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IAmmoSourceComponent>(keepS.ToArray());
            finder.paths = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VehicleComponentPath>(keepP.ToArray());
            return saved;
        }

        internal static void Restore(VanillaFilter f)
        {
            if (f == null) return;
            try { f.Finder.sources = f.Sources; f.Finder.paths = f.Paths; } catch { }
        }

        // --- player's active cannon ----------------------------------------------------------

        /// <summary>
        /// The icon to show for a stocked type: a Launcher shows its rocket or missile (by guidance and warhead),
        /// anything else its own type.
        /// </summary>
        internal static string IconKey(LoadTask task, string label)
        {
            try
            {
                var weapon = GunSight.ActiveWeapon();
                var cannon = weapon != null ? GunSight.CannonOf(weapon) : null;
                if (cannon == null || !Launchers.Is(cannon)) return label;
                var g = LauncherData.Find(cannon.Blueprint)?.Guidance ?? Guidance.Rocket;
                if (g == Guidance.Tv) return "MissileTV";
                if (g == Guidance.Rocket) return label == "HE" ? "RocketHE" : label == "HEAT" ? "HEAT-FS" : label;
                if (label == "HE") return "RocketHE";
                if (label != "HEAT") return label;
                foreach (var r in Restock.RacksOf(task))
                {
                    try { if (r.Behaviour.AmountStored > 0 && LauncherWarheads.IsTandemTypeId(r.Behaviour.StoredTypeID.Value)) return "MissileTandem"; }
                    catch { }
                }
                return "MissileHEAT";
            }
            catch { return label; }
        }

        /// <summary>The loader of the cannon the player is controlling (its active sight's weapon).</summary>
        internal static LoadTask ActiveTask()
        {
            var weapon = GunSight.ActiveWeapon();
            if (weapon == null) return null;
            try
            {
                var cannon = GunSight.CannonOf(weapon);
                if (cannon != null && Restock.TaskByWeapon.TryGetValue(cannon.gameObject.GetInstanceID(), out var t) && Alive(t)) return t;
                if (Restock.TaskByWeapon.TryGetValue(weapon.gameObject.GetInstanceID(), out t) && Alive(t)) return t;
            }
            catch { }
            return null;
        }

        private static bool Alive(LoadTask t)
        {
            try { return t != null && !t.WasCollected && t.rackLookup != null; } catch { return false; }
        }
    }

    /// <summary>
    /// The ammo boxes at the bottom centre in battle: one per available type of the player's active
    /// cannon (alphabetical, at most five, keys 1-5), the selected one outlined, with the number of
    /// rounds left in each box's corner. Shown only when the cannon has more than one type.
    /// </summary>
    public class AmmoSelectOverlay : MonoBehaviour
    {
        public AmmoSelectOverlay(IntPtr ptr) : base(ptr) { }

        // Sized so a 100 px ammo icon fits inside the 2 px outline.
        private const float BoxW = 104f, BoxH = 104f, Gap = 6f, Margin = 24f, Border = 2f;
        private static readonly Color Track = new Color(0f, 0f, 0f, 0.35f);
        private static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);

        private sealed class Box
        {
            public GameObject Root;
            public UnityEngine.UI.Image Back;
            public UnityEngine.UI.Image[] Edges;
            public UnityEngine.UI.Image Icon;
            public TMPro.TMP_Text Name, Count, Key;
        }

        private GameObject canvasObject;
        private readonly List<Box> boxes = new();
        private TMPro.TMP_Text fontSource;
        private float fontSearch = -10f;
        private bool failed;

        private float nextRefresh;
        private LoadTask task;
        private readonly List<KeyValuePair<string, int>> shown = new();
        private string selected;
        private string statusText;
        private TMPro.TMP_Text status;

        private void Update()
        {
            if (failed) return;
            try
            {
                AmmoSelect.EnsureKeys();
                AmmoSelect.SaveIfRebound();
                var keys = AmmoSelect.Keys;
                if (Time.unscaledTime >= nextRefresh)
                {
                    nextRefresh = Time.unscaledTime + 0.2f;
                    Refresh();
                }
                if (task == null || shown.Count < 2) return;
                if (CtrlHeld()) return; // Left Ctrl + number keys is left to the game (no ammo switch)
                for (int i = 0; i < shown.Count && i < keys.Length; i++)
                {
                    if (!keys[i].WasPressedThisFrame()) continue;
                    AmmoSelect.Choose(task, shown[i].Key);
                    selected = shown[i].Key;
                    Draw();
                }
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Ammo selection display failed and is off until restart: {e}");
                if (canvasObject != null) canvasObject.SetActive(false);
            }
        }

        private static bool CtrlHeld()
        {
            try { return Keyboard.current != null && Keyboard.current.leftCtrlKey.isPressed; }
            catch { return false; }
        }

        private void Refresh()
        {
            task = AmmoSelect.ActiveTask();
            shown.Clear();
            selected = null;
            statusText = task != null ? AutocannonFeed.HudText(task) : null;
            if (task != null && LoadingPosition.Moving(task.Pointer)) statusText = statusText == null ? "Loading position" : statusText + "     Loading position";
            if (task != null)
            {
                var stock = AmmoSelect.Stock(task);
                foreach (var kv in stock)
                {
                    if (shown.Count >= AmmoSelect.MaxTypes) break;
                    shown.Add(kv);
                }
                if (shown.Count > 1) selected = AmmoSelect.PlayerChoice(task, stock);
            }
            Draw();
        }

        private void Draw()
        {
            bool row = shown.Count > 1;
            bool visible = task != null && (row || statusText != null) && EnsureFont();
            if (!visible)
            {
                if (canvasObject != null && canvasObject.activeSelf) canvasObject.SetActive(false);
                return;
            }
            EnsureCanvas();
            if (!canvasObject.activeSelf) canvasObject.SetActive(true);
            while (row && boxes.Count < shown.Count) boxes.Add(MakeBox(boxes.Count));

            // Autocannon line (rounds in the magazine, barrel heat): above the boxes, or alone at the bottom.
            if (statusText != null && (status == null || status.WasCollected))
            {
                status = Text(canvasObject, "Autocannon Status", Vector2.zero, new Vector2(420f, 20f), 15f, false, TMPro.TextAlignmentOptions.Center);
                status.rectTransform.anchorMin = status.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            }
            if (status != null && !status.WasCollected)
            {
                bool on = statusText != null;
                if (status.gameObject.activeSelf != on) status.gameObject.SetActive(on);
                if (on)
                {
                    status.rectTransform.anchoredPosition = new Vector2(0f, row ? Margin + BoxH + 16f : Margin + 10f);
                    Set(status, statusText, Color.white);
                }
            }

            // Row centred on the screen's vertical centreline, Margin px above the bottom edge.
            float rowWidth = shown.Count * BoxW + (shown.Count - 1) * Gap;
            float x0 = Screen.width / 2f - rowWidth / 2f;
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                bool on = row && i < shown.Count;
                if (b.Root.activeSelf != on) b.Root.SetActive(on);
                if (!on) continue;
                var rt = b.Root.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(x0 + i * (BoxW + Gap) + BoxW / 2f, Margin + BoxH / 2f);
                bool sel = shown[i].Key == selected;
                // A type with its own icon shows the icon; others show their name in large letters.
                var icon = AmmoIcons.For(AmmoSelect.IconKey(task, shown[i].Key));
                if (icon != null)
                {
                    if (b.Icon.sprite != icon) b.Icon.sprite = icon;
                    b.Icon.color = sel ? Color.white : Dim;
                    if (!b.Icon.gameObject.activeSelf) b.Icon.gameObject.SetActive(true);
                    Set(b.Name, "", Color.white);
                }
                else
                {
                    if (b.Icon.gameObject.activeSelf) b.Icon.gameObject.SetActive(false);
                    Set(b.Name, shown[i].Key, sel ? Color.white : Dim);
                }
                Set(b.Count, shown[i].Value.ToString(), sel ? Color.white : Dim);
                Set(b.Key, (i + 1).ToString(), sel ? Color.white : Dim);
                foreach (var e in b.Edges) if (e.gameObject.activeSelf != sel) e.gameObject.SetActive(sel);
            }
        }

        private static void Set(TMPro.TMP_Text t, string text, Color c)
        {
            if (t.text != text) t.text = text;
            t.color = c;
        }

        private void EnsureCanvas()
        {
            if (canvasObject != null) return;
            canvasObject = new GameObject("AmmoOverhaul Ammo Selection Canvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
        }

        /// <summary>The game's reload timer text, whose font the boxes use. Found once in battle.</summary>
        private bool EnsureFont()
        {
            if (fontSource != null && !fontSource.WasCollected) return true;
            fontSource = null;
            if (Time.unscaledTime - fontSearch < 2f) return false;
            fontSearch = Time.unscaledTime;
            var display = UnityEngine.Object.FindObjectOfType<Sprocket.Cannons.UI.LoadProgressDisplay>();
            fontSource = display != null ? display.mainTimerDisplay : null;
            if (fontSource != null)
                Plugin.Verb($"Ammo selection: using the reload timer font '{(fontSource.font != null ? fontSource.font.name : "?")}'.");
            return fontSource != null;
        }

        private Box MakeBox(int index)
        {
            var root = new GameObject($"Ammo Box {index + 1}");
            root.transform.SetParent(canvasObject.transform, false);
            var rt = root.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(BoxW, BoxH);

            var box = new Box { Root = root };
            box.Back = Rect(root, "Back", Vector2.zero, new Vector2(BoxW, BoxH), Track);
            float hx = BoxW / 2f - Border / 2f, hy = BoxH / 2f - Border / 2f;
            box.Edges = new[]
            {
                Rect(root, "Top", new Vector2(0, hy), new Vector2(BoxW, Border), Color.white),
                Rect(root, "Bottom", new Vector2(0, -hy), new Vector2(BoxW, Border), Color.white),
                Rect(root, "Left", new Vector2(-hx, 0), new Vector2(Border, BoxH), Color.white),
                Rect(root, "Right", new Vector2(hx, 0), new Vector2(Border, BoxH), Color.white),
            };
            box.Icon = Rect(root, "Icon", Vector2.zero, new Vector2(AmmoIcons.Size, AmmoIcons.Size), Color.white);
            box.Icon.preserveAspect = true;
            box.Icon.gameObject.SetActive(false);
            box.Name = Text(root, "Name", Vector2.zero, new Vector2(BoxW, BoxH), 24f, true, TMPro.TextAlignmentOptions.Center);
            box.Count = Text(root, "Count", new Vector2(BoxW / 2f - 5f - 30f, -BoxH / 2f + 4f + 8f), new Vector2(60f, 16f), 13f, false, TMPro.TextAlignmentOptions.BottomRight);
            box.Key = Text(root, "Key", new Vector2(-BoxW / 2f + 5f + 10f, BoxH / 2f - 4f - 8f), new Vector2(20f, 16f), 12f, false, TMPro.TextAlignmentOptions.TopLeft);
            return box;
        }

        private static UnityEngine.UI.Image Rect(GameObject parent, string name, Vector2 pos, Vector2 size, Color colour)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var img = go.AddComponent<UnityEngine.UI.Image>();
            img.color = colour;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return img;
        }

        private TMPro.TMP_Text Text(GameObject parent, string name, Vector2 pos, Vector2 size, float fontSize, bool bold, TMPro.TextAlignmentOptions align)
        {
            var copy = UnityEngine.Object.Instantiate(fontSource.gameObject, parent.transform, false);
            copy.name = name;
            for (int i = copy.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(copy.transform.GetChild(i).gameObject);
            var t = copy.GetComponent<TMPro.TMP_Text>();
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            t.enableAutoSizing = false;
            t.fontSize = fontSize;
            t.fontStyle = bold ? TMPro.FontStyles.Bold : TMPro.FontStyles.Normal;
            t.alignment = align;
            t.enableWordWrapping = false;
            t.overflowMode = TMPro.TextOverflowModes.Overflow;
            t.raycastTarget = false;
            t.color = Color.white;
            t.text = "";
            copy.SetActive(true);
            return t;
        }
    }
}
