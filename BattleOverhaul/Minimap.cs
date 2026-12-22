using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Gameplay;
using Sprocket.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleOverhaul
{
    /// <summary>
    /// Battle minimap (bottom right) and a large map on the M key. The map image is drawn once per battle from the terrain:
    /// hill shading, contour lines, forests from the tree instances and roads from the generated road network. The grid
    /// squares fit the battle area (round sizes, columns lettered west to east, rows numbered north to south). Allies are
    /// arrows pointing along their hull; the player's tank is yellow. The large map frees the mouse and switches off the
    /// mouse and camera controls (turret, gun, camera) while it is open; the driving keys keep working.
    /// </summary>
    public partial class Minimap : MonoBehaviour
    {
        private const int Res = 512;

        // Battle state
        private static Texture2D map;
        private static float x0, z0, size, grid;
        internal static (float x0, float z0, float size) Area => (x0, z0, size);
        private static int builtFor = int.MinValue, buildRow = -1;
        private static float[] heights;
        private static float lostAt = -1f;
        private static bool open, failed;

        private struct Mark { public float X, Z, Yaw; public byte Kind; public Transform T; public IntPtr Root; } // Kind: 0 ally, 1 player, 2 knocked-out ally
        private static readonly List<Mark> marks = new();

        // Callsigns: one word per group of four, numbered 1-4; the player leads the first group.
        private static readonly string[] Words = { "Ashby", "Brannock", "Corwin", "Garrow", "Hadley", "Kestrel", "Thorne", "Wexley" };
        private static readonly Dictionary<IntPtr, string> callsign = new();
        private static int callsignNext;
        private static string Callsign(IntPtr root, bool player)
        {
            if (callsign.TryGetValue(root, out var s)) return s;
            int n = player ? 0 : Math.Max(1, callsignNext);
            if (!player) callsignNext = n + 1; else if (callsignNext == 0) callsignNext = 1;
            int start = (GeneratedMap.LastSeed & 0x7FFF) % Words.Length;
            s = $"{Words[(start + n / 4) % Words.Length]}-{n % 4 + 1}";
            callsign[root] = s;
            return s;
        }

        // Commanders by vehicle root, from their own tick.
        private static readonly Dictionary<IntPtr, Sprocket.ArtificialIntelligence.CommanderAI> commanders = new();
        private static void AfterSlowTick(Sprocket.ArtificialIntelligence.CommanderAI __instance)
        {
            try { var go = __instance?.controlTarget?.gameObject; if (go != null) commanders[go.transform.root.Pointer] = __instance; } catch { }
        }

        // Orders given from the map: destination per vehicle root.
        private static readonly Dictionary<IntPtr, Vector3> orders = new();
        private static IntPtr selected, hovered, debugHover;
        private static float nextScan;
        private static GUIStyle label, labelLarge, tipStyle;
        private static bool loggedVehicles;

        public static bool Open => open;

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.PlayerControl.Player), nameof(Sprocket.PlayerControl.Player.GameUpdate)),
                postfix: new HarmonyMethod(typeof(Minimap), nameof(AfterPlayerUpdate)));
            try { h.Patch(AccessTools.Method(typeof(Sprocket.PhotomodeController), nameof(Sprocket.PhotomodeController.Update)), postfix: new HarmonyMethod(typeof(Minimap), nameof(AfterPhotomodeUpdate))); }
            catch (Exception e) { Plugin.Logger.LogWarning("Minimap: photo mode hook failed: " + e.Message); }
            h.Patch(AccessTools.Method(typeof(Sprocket.ArtificialIntelligence.CommanderAI), nameof(Sprocket.ArtificialIntelligence.CommanderAI.SlowTick)),
                postfix: new HarmonyMethod(typeof(Minimap), nameof(AfterSlowTick)));
        }

        // Photo mode: the controller updates every frame while a battle runs; the map hides while its state is not Inactive.
        private static float photoSeen = -1f;
        private static void AfterPhotomodeUpdate(Sprocket.PhotomodeController __instance)
        {
            try { var p = __instance.photomode; if (p != null && p.State != Sprocket.PhotomodeState.Inactive) photoSeen = Time.unscaledTime; } catch { }
        }
        public static bool PhotoMode => photoSeen >= 0f && Time.unscaledTime - photoSeen < 0.5f;

        /// <summary>The player state sets the cursor every frame; while the large map is open it is freed again right after.</summary>
        private static void AfterPlayerUpdate()
        {
            if (!open) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Update()
        {
            if (failed) return;
            try { Tick(); }
            catch (Exception e) { failed = true; Close(); Plugin.Logger.LogError("Minimap disabled: " + e); }
        }

        private static void Tick()
        {
            ApplyPendingScale(); // the options menu works outside battles too
            float now = Time.unscaledTime;
            if (!Plugin.MinimapOn.Value)
            {
                Close();
                if (Plugin.KillfeedOn.Value && now >= nextScan) { nextScan = now + 0.5f; Scan(); } // the killfeed works without the map
                return;
            }
            if (now >= nextScan) { nextScan = now + 0.5f; Scan(); }
            bool inBattle = marks.Count > 0 && playerIn;
            if (!inBattle)
            {
                Close();
                if (lostAt < 0f) lostAt = now;
                if (now - lostAt > 3f && builtFor != int.MinValue) // battle left: the next one draws its own map
                { builtFor = int.MinValue; buildRow = -1; shotAt = -1f; callsign.Clear(); callsignNext = 0; commanders.Clear(); orders.Clear(); selected = IntPtr.Zero; }
                return;
            }
            lostAt = -1f;
            Follow();

            int key = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle * 397 ^ GeneratedMap.LastSeed;
            if (builtFor != key) { if (!StartBuild()) return; builtFor = key; }
            if (buildRow >= 0) Build();

            var kb = Keyboard.current;
            if (kb != null && kb.mKey.wasPressedThisFrame && buildRow < 0 && !PhotoMode) { if (open) Close(); else { open = true; InputBlock.Set(true); } }
            Shots();
            if (open) { InputBlock.Set(true); Clicks(); } // re-applied every frame: the game re-enables its actions on state changes
        }

        /// <summary>Markers follow their tanks every frame; the list itself is refreshed by Scan.</summary>
        private static void Follow()
        {
            for (int i = 0; i < marks.Count; i++)
            {
                var m = marks[i];
                try
                {
                    if (m.T == null || m.T.WasCollected) continue;
                    var p = m.T.position; var f = m.T.forward;
                    m.X = p.x; m.Z = p.z; m.Yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                    marks[i] = m;
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------------------------------ large map clicks

        private static Vector2 MousePos()
        {
            try { var m = Mouse.current; if (m != null) return m.position.ReadValue(); } catch { }
            return new Vector2(-1f, -1f);
        }

        /// <summary>Right-click an ally to select it, then click where it should drive. A click off the map cancels.</summary>
        private static void Clicks()
        {
            var mouse = Mouse.current;
            if (mouse == null || buildRow >= 0) return;
            var mp = MousePos();
            hovered = debugHover;
            float best = 14f;
            foreach (var m in marks)
            {
                if (m.Kind != 0) continue;
                var at = ToScreen(m.X, m.Z);
                float d = Vector2.Distance(at, mp);
                if (d < best) { best = d; hovered = m.Root; }
            }
            bool right = mouse.rightButton.wasPressedThisFrame, left = mouse.leftButton.wasPressedThisFrame;
            if (!right && !left) return;
            if (right && hovered != IntPtr.Zero && marks.Exists(m => m.Root == hovered && m.Kind == 0)) { selected = hovered; return; }
            if (selected == IntPtr.Zero) return;
            if (!mapRect.Contains(mp)) { selected = IntPtr.Zero; return; }
            float x = x0 + (mp.x - mapRect.x) / mapRect.width * size, z = z0 + (mp.y - mapRect.y) / mapRect.height * size;
            if (Order(selected, x, z)) selected = IntPtr.Zero;
        }

        private static Vector2 ToScreen(float x, float z) => new(mapRect.x + (x - x0) / size * mapRect.width, mapRect.y + (z - z0) / size * mapRect.height);

        /// <summary>A move order the way mission stages send them: neutral priority, replaced by the next order.</summary>
        private static bool Order(IntPtr root, float x, float z)
        {
            if (!commanders.TryGetValue(root, out var c) || c == null || c.WasCollected) { Plugin.Logger.LogWarning("Map order: no commander for that tank."); return false; }
            float y = 0f;
            var t = Find(Terrain.activeTerrains, x, z);
            if (t != null) y = t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
            var pos = new Vector3(x, y, z);
            if (UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 40f, UnityEngine.AI.NavMesh.AllAreas)) pos = hit.position;
            var target = new Sprocket.Orders.PositionTarget(pos, 15f, 0f);
            c.Order(new Sprocket.Orders.MoveToPositionOrder(ref target, Sprocket.Orders.Order.NeutralPriority, Sprocket.Orders.OrderCancellationType.CancelOnNextOrder));
            orders[root] = pos;
            Plugin.Logger.LogInfo($"Map order: {Callsign(root, false)} to {GridRef(pos.x, pos.z)} ({pos.x:0}, {pos.z:0}).");
            return true;
        }

        private static string GridRef(float x, float z)
        {
            int col = Mathf.Clamp(Mathf.FloorToInt((x - x0) / grid), 0, 25);
            int row = Mathf.FloorToInt((z0 + size - z) / grid) + 1;
            return $"{(char)('A' + col)}{Math.Max(1, row)}";
        }

        /// <summary>What an ally is doing, for the hover tooltip.</summary>
        private static string Task(Mark m)
        {
            if (m.Kind == 2) return "Knocked out";
            if (!commanders.TryGetValue(m.Root, out var c) || c == null || c.WasCollected) return "No orders";
            bool moving = false;
            try { var cts = c.oneOffMoveOrderCts; moving = cts != null && !cts.IsCancellationRequested; } catch { }
            if (!moving) orders.Remove(m.Root);
            GameObject go = null;
            try { go = m.T != null ? m.T.root.gameObject : null; } catch { }
            if (ModBridge.Repairing(go)) return "Repairing";
            try { if (c.HaltReason == Sprocket.ArtificialIntelligence.HaltReason.Ordered) return "Halted"; } catch { }
            string fight = "";
            try
            {
                var cb = c.combat;
                int seen = cb.VisibleHostileVehicleCount;
                if (c.HaltReason == Sprocket.ArtificialIntelligence.HaltReason.Firing) fight = "Stopped to fire";
                else fight = cb.Plan switch
                {
                    Sprocket.ArtificialIntelligence.CommanderPlan.HoldPosition => "Holding position",
                    Sprocket.ArtificialIntelligence.CommanderPlan.FallBack => "Falling back",
                    Sprocket.ArtificialIntelligence.CommanderPlan.Flank => "Flanking",
                    Sprocket.ArtificialIntelligence.CommanderPlan.CloseDistance => "Closing in",
                    Sprocket.ArtificialIntelligence.CommanderPlan.Scout => "Scouting",
                    _ => seen > 0 ? "Engaging" : "",
                };
                if (c.HaltReason != Sprocket.ArtificialIntelligence.HaltReason.Firing && ModBridge.Doing(go) is string ours) fight = ours; // AI Overhaul's own moves and tactics
                if (seen > 0) fight += $", {seen} enem{(seen == 1 ? "y" : "ies")} in sight";
            }
            catch { }
            if (moving)
            {
                string where = orders.TryGetValue(m.Root, out var d) ? $"Moving to {GridRef(d.x, d.z)}" : "Moving (mission order)";
                return fight.Length > 0 ? $"{where}; {fight}" : where;
            }
            return fight.Length > 0 ? fight : "Waiting";
        }

        // ------------------------------------------------------------------------------------------ map scale option

        private static float? pendingScale;
        private static Il2CppSystem.Action<float> onScale;
        private static Il2CppSystem.Action<bool> onShow;
        private static Il2CppSystem.Action<bool> onKills;

        /// <summary>Gameplay options get a "Show map" toggle (minimap and large map) and a "Map scale (%)" slider. The value is kept while the slider is dragged and applied on release.</summary>
        private static void OptionsGUI(Sprocket.UI.IGUILayout layout)
        {
            try
            {
                if (layout == null) return;
                onScale ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => pendingScale = v));
                int shown = (int)Math.Clamp(pendingScale ?? Plugin.MinimapScale.Value, 75f, 200f);
                onShow ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => Plugin.MinimapOn.Value = v));
                var d = new Sprocket.UI.IGUIElementDrawer(layout.Pointer);
                d.ToggleField("Show map", Plugin.MinimapOn.Value, onShow, "");
                onKills ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => Plugin.KillfeedOn.Value = v));
                d.ToggleField("Show killfeed", Plugin.KillfeedOn.Value, onKills, "");
                d.Slider("Map scale (%)", shown, 75, 200, onScale);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Map scale option: " + e.Message); }
        }

        internal static void ApplyPendingScale()
        {
            if (!pendingScale.HasValue) return;
            try { if (Mouse.current != null && Mouse.current.leftButton.isPressed) return; } catch { }
            Plugin.MinimapScale.Value = Mathf.Clamp(Mathf.Round(pendingScale.Value / 5f) * 5f, 75f, 200f);
            pendingScale = null;
        }


        internal static void PatchOptions(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.SettingConfiguration.GameplaySettingsMenu), "DisplayGUI"),
                postfix: new HarmonyMethod(typeof(Minimap), nameof(OptionsGUI)));
        }

#pragma warning disable CS0414, CS0169, CS0649 // debug screenshot state: used in playtest builds only
        // Debug: screenshots of the minimap, then of the large map, 25 s after the map is drawn.
        private static float shotAt = -1f; private static int shotStep;
        private static void Shots()
        {
#if PLAYTEST
            if (!Plugin.MinimapShots.Value || map == null || buildRow >= 0) return;
            float now = Time.unscaledTime;
            if (shotAt < 0f) { shotAt = now + 25f; shotStep = 0; }
            if (now < shotAt || shotStep > 4) return;
            string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-minimap");
            if (shotStep == 0) { AutoStart.Capture(dir + "-small.png"); shotStep = 1; shotAt = now + 1f; }
            else if (shotStep == 1)
            {
                open = true; InputBlock.Set(true);
                foreach (var m in marks) if (m.Kind == 0) { debugHover = m.Root; break; }
                if (debugHover != IntPtr.Zero) Order(debugHover, x0 + size * 0.5f, z0 + size * 0.5f);
                shotStep = 2; shotAt = now + 4f;
            }
            else if (shotStep == 2)
            {
                foreach (var m in marks) if (m.Root == debugHover) Plugin.Logger.LogInfo($"Minimap tooltip: {Callsign(m.Root, false)} / {Task(m)}");
                AutoStart.Capture(dir + "-large.png"); shotStep = 3; shotAt = now + 1f;
            }
            else if (shotStep == 3) { Plugin.Logger.LogInfo($"Large map open: cursor {Cursor.lockState} visible {Cursor.visible}"); debugHover = IntPtr.Zero; Close(); shotStep = 4; shotAt = now + 0.5f; }
            else { Plugin.Logger.LogInfo($"Large map closed: cursor {Cursor.lockState} visible {Cursor.visible}"); shotStep = 5; }
#endif
        }

#pragma warning restore CS0414, CS0169, CS0649
        private static void Close()
        {
            if (!open) return;
            open = false;
            InputBlock.Set(false);
            selected = hovered = IntPtr.Zero;
            // Back to aiming: the pointer goes to the screen centre, hidden and locked (the game re-locks it next frame too).
            try { Mouse.current?.WarpCursorPosition(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)); } catch { }
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // ------------------------------------------------------------------------------------------ vehicles

        private static void Scan()
        {
            marks.Clear();
            playerIn = false;
            var all = UnityEngine.Object.FindObjectsOfType<VehicleBehaviour>();
            if (all == null || all.Length == 0) return;
            int team = -1;
            foreach (var v in all) if (v != null && v.ControlType == Sprocket.Vehicles.Control.ControlType.Player) { team = (Id(v) >> 24) & 0xFF; break; }
            playerIn = team >= 0;
            if (team < 0) return;
            KillScan(all, team);
            var seen = new HashSet<IntPtr>();
            var log = loggedVehicles ? null : new System.Text.StringBuilder();
            foreach (var v in all)
            {
                if (v == null) continue;
                var root = v.transform.root;
                if (!seen.Add(root.Pointer)) continue;
                int id = Id(v);
                var ct = v.ControlType;
                var flags = v.Flags;
                log?.Append($" {root.name} team {(id >> 24) & 0xFF} {ct} {flags};");
                if (((id >> 24) & 0xFF) != team) continue;
                var body = v.Rigidbody;
                var tr = body != null ? body.transform : v.transform;
                var p = tr.position; var f = tr.forward;
                bool dead = ct == Sprocket.Vehicles.Control.ControlType.None || ModBridge.KnockedOut(root.gameObject);
                byte kind = dead ? (byte)2 : ct == Sprocket.Vehicles.Control.ControlType.Player ? (byte)1 : (byte)0;
                Callsign(root.Pointer, kind == 1);
                marks.Add(new Mark { X = p.x, Z = p.z, Yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, Kind = kind, T = tr, Root = root.Pointer });
            }
            try { Intel(all, team); } catch (Exception e) { Plugin.Logger.LogWarning("Minimap intel: " + e.Message); }
            if (log != null) { loggedVehicles = true; Plugin.Logger.LogInfo($"Minimap: player team {team}; vehicles:{log}"); }
        }

        /// <summary>A player-controlled vehicle is in the battle (alive or knocked out): the map shows while it is.</summary>
        private static bool playerIn;

        private static unsafe int Id(VehicleBehaviour v) { var e = v.ID; return *(int*)&e; }

        // ------------------------------------------------------------------------------------------ map image

        /// <summary>The play area inside the world-border walls; the map is the square around it.</summary>
        private static bool StartBuild()
        {
            ResetIntel();
            return StartBuildArea();
        }

        private static bool StartBuildArea()
        {
            WorldBounds wb = null;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<WorldBounds>())) { wb = o.TryCast<WorldBounds>(); if (wb != null) break; }
            var cols = wb?.colliders;
            if (cols == null || cols.Length < 4) return false;
            var u = cols[0].bounds;
            for (int i = 1; i < cols.Length; i++) u.Encapsulate(cols[i].bounds);
            float th = wb.thickness;
            float w = u.size.x - 2f * th, d = u.size.z - 2f * th;
            size = Math.Max(w, d);
            x0 = u.center.x - size * 0.5f; z0 = u.center.z - size * 0.5f;
            grid = GridFor(size);
            heights = new float[Res * Res];
            buildRow = 0;
            loggedVehicles = false;
            return true;
        }

        /// <summary>Round square size giving at most 12 squares across.</summary>
        internal static float GridFor(float s)
        {
            foreach (float g in new[] { 50f, 100f, 200f, 250f, 500f, 1000f, 2000f }) if (s / g <= 12f) return g;
            return 5000f;
        }

        private static void Build()
        {
            var terrains = Terrain.activeTerrains;
            float px = size / Res;
            int rows = Math.Min(Res - buildRow, 48);
            for (int j = buildRow; j < buildRow + rows; j++)
            {
                float z = z0 + (j + 0.5f) * px;
                Terrain last = null;
                for (int i = 0; i < Res; i++)
                {
                    float x = x0 + (i + 0.5f) * px;
                    var t = last != null && Inside(last, x, z) ? last : Find(terrains, x, z);
                    last = t;
                    heights[j * Res + i] = t == null ? float.NaN : t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
                }
            }
            buildRow += rows;
            if (buildRow < Res) return;
            buildRow = -1;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Compose(terrains);
            Plugin.Logger.LogInfo($"Minimap: {size:0} m map, grid {grid:0} m ({Math.Ceiling(size / grid - 0.01f)} squares), drawn in {sw.ElapsedMilliseconds} ms after the height pass.");
        }

        private static bool Inside(Terrain t, float x, float z)
        {
            var p = t.transform.position; var s = t.terrainData.size;
            return x >= p.x && x < p.x + s.x && z >= p.z && z < p.z + s.z;
        }

        private static Terrain Find(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Terrain> ts, float x, float z)
        {
            if (ts == null) return null;
            foreach (var t in ts) if (t != null && t.terrainData != null && Inside(t, x, z)) return t;
            return null;
        }

        private static void Compose(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Terrain> terrains)
        {
            float px = size / Res;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var h in heights) if (!float.IsNaN(h)) { lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
            if (lo > hi) { lo = 0f; hi = 1f; }
            for (int k = 0; k < heights.Length; k++) if (float.IsNaN(heights[k])) heights[k] = lo;
            float contour = NiceStep((hi - lo) / 14f);

            // Forest cover: tree instances counted per pixel, then spread one pixel.
            var trees = new float[Res * Res];
            if (terrains != null)
                foreach (var t in terrains)
                {
                    if (t == null || t.terrainData == null) continue;
                    var tp = t.transform.position; var ts = t.terrainData.size;
                    var inst = t.terrainData.treeInstances;
                    if (inst == null) continue;
                    for (int n = 0; n < inst.Length; n++)
                    {
                        var p = inst[n].position;
                        int i = (int)((tp.x + p.x * ts.x - x0) / px), j = (int)((tp.z + p.z * ts.z - z0) / px);
                        if ((uint)i < Res && (uint)j < Res) trees[j * Res + i] += 1f;
                    }
                }
            float perTree = 0.45f * Math.Max(1f, 25f / (px * px)); // about one tree per 5 m square reads as full forest
            var cover = new float[Res * Res];
            for (int j = 0; j < Res; j++)
                for (int i = 0; i < Res; i++)
                {
                    float s = 0f;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int a = Math.Clamp(i + di, 0, Res - 1), b = Math.Clamp(j + dj, 0, Res - 1);
                            s += trees[b * Res + a] * (di == 0 && dj == 0 ? 0.4f : 0.075f);
                        }
                    cover[j * Res + i] = Mathf.Clamp01(s * perTree);
                }

            var px32 = new Color32[Res * Res];
            var light = new Vector3(-0.5f, 0.75f, 0.45f).normalized; // from the north-west
            var field = new Color(0.80f, 0.80f, 0.64f);
            var upland = new Color(0.78f, 0.72f, 0.56f);
            var forest = new Color(0.47f, 0.60f, 0.40f);
            var line = new Color(0.55f, 0.40f, 0.24f);
            for (int j = 0; j < Res; j++)
                for (int i = 0; i < Res; i++)
                {
                    int k = j * Res + i;
                    float h = heights[k];
                    float hx = heights[j * Res + Math.Min(i + 1, Res - 1)] - heights[j * Res + Math.Max(i - 1, 0)];
                    float hz = heights[Math.Min(j + 1, Res - 1) * Res + i] - heights[Math.Max(j - 1, 0) * Res + i];
                    var n = new Vector3(-hx, 2f * px, -hz).normalized;
                    float shade = Mathf.Lerp(0.72f, 1.12f, Mathf.Clamp01(Vector3.Dot(n, light) * 1.15f));
                    var c = Color.Lerp(field, upland, Mathf.Clamp01((h - lo) / Math.Max(1f, hi - lo)));
                    c = Color.Lerp(c, forest, cover[k] * 0.9f);
                    c *= shade;
                    // Contour where the step band changes against the east or north neighbour; every fifth is bolder.
                    int band = Mathf.FloorToInt(h / contour);
                    int be = i + 1 < Res ? Mathf.FloorToInt(heights[k + 1] / contour) : band;
                    int bn = j + 1 < Res ? Mathf.FloorToInt(heights[k + Res] / contour) : band;
                    if (band != be || band != bn)
                    {
                        int top = Math.Max(band, Math.Max(be, bn));
                        c = Color.Lerp(c, line, top % 5 == 0 ? 0.65f : 0.35f);
                    }
                    c.a = 1f;
                    px32[k] = c;
                }

            // Watercourses and forest paths, under the roads (a road crossing a channel is a culvert).
            var ways = Ways.Current;
            if (ways != null && GeneratedMap.Active)
            {
                foreach (var l in ways.Creeks.Lines) Stroke(px32, l, 0.6f, new Color32(96, 128, 140, 255));
                foreach (var l in ways.Streams.Lines) Stroke(px32, l, Math.Max(0.9f, Ways.StreamHalf / px), new Color32(52, 104, 168, 255));
                foreach (var l in ways.Paths.Lines) Stroke(px32, l, 0.6f, new Color32(150, 112, 70, 255));
            }

            // Roads: dark casing, then a pale centre.
            var roads = Roads.Current;
            if (roads != null && GeneratedMap.Active)
            {
                float halfPx = Math.Max(1.2f, Roads.HalfWidth / px);
                foreach (var l in roads.Lines) Stroke(px32, l, halfPx + 1.1f, new Color32(70, 60, 50, 255));
                foreach (var l in roads.Lines) Stroke(px32, l, halfPx, new Color32(238, 226, 200, 255));
            }

            // Buildings: dark blocks at their true footprint and heading.
            if (GeneratedMap.Active)
                foreach (var f in Structures.Footprints) Block(px32, f.c, f.half, f.yaw, new Color32(78, 64, 58, 255));

            if (map == null) { map = new Texture2D(Res, Res, TextureFormat.RGBA32, true); map.wrapMode = TextureWrapMode.Clamp; map.filterMode = FilterMode.Trilinear; map.anisoLevel = 4; UnityEngine.Object.DontDestroyOnLoad(map); map.hideFlags = HideFlags.HideAndDontSave; }
            map.SetPixels32(px32);
            map.Apply(true);
            heights = null;
        }

        private static float NiceStep(float s)
        {
            foreach (float g in new[] { 1f, 2f, 2.5f, 5f, 10f, 20f, 25f, 50f, 100f }) if (g >= s) return g;
            return 200f;
        }

        /// <summary>A filled rotated rectangle (world centre, half size in metres, Unity yaw), 4x4 supersampled,
        /// at least about one pixel across so small huts still show.</summary>
        private static void Block(Color32[] img, Vector2 c, Vector2 half, float yaw, Color32 col)
        {
            float px = size / Res;
            float hx = Math.Max(half.x, 0.6f * px), hz = Math.Max(half.y, 0.6f * px);
            float r = yaw * Mathf.Deg2Rad, cs = Mathf.Cos(r), sn = Mathf.Sin(r);
            float ext = (float)Math.Sqrt(hx * hx + hz * hz) / px + 1f;
            float ci = (c.x - x0) / px, cj = (c.y - z0) / px;
            for (int j = Math.Max(0, (int)(cj - ext)); j <= Math.Min(Res - 1, (int)(cj + ext)); j++)
                for (int i = Math.Max(0, (int)(ci - ext)); i <= Math.Min(Res - 1, (int)(ci + ext)); i++)
                {
                    int hit = 0;
                    for (int sj = 0; sj < 4; sj++)
                        for (int si = 0; si < 4; si++)
                        {
                            float dx = (i + (si + 0.5f) / 4f - ci) * px, dz = (j + (sj + 0.5f) / 4f - cj) * px;
                            // world offset into the building's own axes (inverse of the yaw rotation)
                            float lx = dx * cs - dz * sn, lz = dx * sn + dz * cs;
                            if (Math.Abs(lx) <= hx && Math.Abs(lz) <= hz) hit++;
                        }
                    if (hit == 0) continue;
                    int k = j * Res + i;
                    img[k] = Color32.Lerp(img[k], col, hit / 16f);
                }
        }

        private static void Stroke(Color32[] img, Vector2[] pts, float halfPx, Color32 col)
        {
            float px = size / Res;
            for (int s = 0; s + 1 < pts.Length; s++)
            {
                var a = new Vector2((pts[s].x - x0) / px, (pts[s].y - z0) / px);
                var b = new Vector2((pts[s + 1].x - x0) / px, (pts[s + 1].y - z0) / px);
                int i0 = (int)Math.Floor(Math.Min(a.x, b.x) - halfPx - 1), i1 = (int)Math.Ceiling(Math.Max(a.x, b.x) + halfPx + 1);
                int j0 = (int)Math.Floor(Math.Min(a.y, b.y) - halfPx - 1), j1 = (int)Math.Ceiling(Math.Max(a.y, b.y) + halfPx + 1);
                var ab = b - a; float len2 = Math.Max(1e-6f, ab.sqrMagnitude);
                for (int j = Math.Max(0, j0); j <= Math.Min(Res - 1, j1); j++)
                    for (int i = Math.Max(0, i0); i <= Math.Min(Res - 1, i1); i++)
                    {
                        var p = new Vector2(i + 0.5f, j + 0.5f);
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                        float dist = (a + ab * t - p).magnitude;
                        float cov = Mathf.Clamp01(halfPx + 0.5f - dist);
                        if (cov <= 0f) continue;
                        int k = j * Res + i;
                        img[k] = Color32.Lerp(img[k], col, cov);
                    }
            }
        }

        // ------------------------------------------------------------------------------------------ drawing
        // Unity UI images on an overlay canvas (IMGUI texture drawing is stripped from this build); IMGUI only for text.

        private static GameObject canvasGo;
        private static RectTransform backdrop, frame;
        private static UnityEngine.UI.RawImage mapImage;
        private static readonly List<UnityEngine.UI.Image> lines = new();
        private static readonly List<UnityEngine.UI.RawImage> pins = new();
        private static Texture2D arrowTex;
        private static Rect mapRect; // screen pixels, y up
        private static bool showing;

        private void LateUpdate()
        {
            if (failed) return;
            try { Layout(); }
            catch (Exception e) { failed = true; Close(); if (canvasGo != null) canvasGo.SetActive(false); Plugin.Logger.LogError("Minimap drawing disabled: " + e); }
        }

        private static void Layout()
        {
            showing = map != null && buildRow < 0 && playerIn && Plugin.MinimapOn.Value && !PhotoMode;
            if (PhotoMode && open) Close();
            if (!showing) { if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false); return; }
            EnsureCanvas();
            if (!canvasGo.activeSelf) canvasGo.SetActive(true);
            float sw = Screen.width, sh = Screen.height;
            if (open)
            {
                float pw = Mathf.Round(sw * 0.7f), ph = Mathf.Round(sh * 0.7f);
                Place(backdrop, new Rect(Mathf.Round((sw - pw) * 0.5f), Mathf.Round((sh - ph) * 0.5f), pw, ph));
                backdrop.gameObject.SetActive(true);
                float side = ph - 64f;
                mapRect = new Rect(Mathf.Round((sw - side) * 0.5f), Mathf.Round((sh - ph) * 0.5f) + 30f, side, side);
            }
            else
            {
                backdrop.gameObject.SetActive(false);
                float side = Mathf.Round(sh * 0.26f * Plugin.MinimapScale.Value / 100f), m = 14f;
                mapRect = new Rect(sw - side - m, Mathf.Round(sh * 0.125f), side, side); // above the game's crew and control icons
            }
            Place(frame, new Rect(mapRect.x - 2f, mapRect.y - 2f, mapRect.width + 4f, mapRect.height + 4f));
            if (mapImage.texture != map) mapImage.texture = map;
            Place(mapImage.rectTransform, mapRect);

            // Grid from the north-west corner, where the labels are.
            float k = mapRect.width / size;
            int cols = Mathf.CeilToInt(size / grid - 0.01f), used = 0;
            for (int n = 1; n < cols; n++)
            {
                float x = Mathf.Round(mapRect.x + n * grid * k), y = Mathf.Round(mapRect.yMax - n * grid * k);
                Place(Line(used++), new Rect(x, mapRect.y, 1f, mapRect.height));
                Place(Line(used++), new Rect(mapRect.x, y, mapRect.width, 1f));
            }
            for (int i = used; i < lines.Count; i++) if (lines[i].gameObject.activeSelf) lines[i].gameObject.SetActive(false);

            // Allies, the player last so it draws on top.
            float mark = open ? 18f : Math.Max(9f, mapRect.width / 22f);
            int p = 0;
            for (int pass = 0; pass < 2; pass++)
                foreach (var m in marks)
                {
                    if (m.Kind == 2 || (m.Kind == 1) != (pass == 1)) continue;
                    float u = (m.X - x0) / size, v = (m.Z - z0) / size;
                    if (u < 0f || u > 1f || v < 0f || v > 1f) continue;
                    float s = m.Kind == 1 ? mark * 1.25f : mark;
                    var img = Pin(p++); img.texture = arrowTex;
                    bool sel = open && m.Root == selected;
                    if (sel || (open && m.Root == hovered)) s *= 1.3f;
                    img.color = sel ? Color.white : m.Kind == 1 ? new Color(1f, 0.84f, 0.18f) : m.Kind == 2 ? new Color(0.45f, 0.45f, 0.45f) : new Color(0.28f, 0.58f, 1f);
                    var rt = img.rectTransform;
                    rt.sizeDelta = new Vector2(s, s);
                    rt.anchoredPosition = new Vector2(mapRect.x + u * mapRect.width, mapRect.y + v * mapRect.height);
                    rt.localEulerAngles = new Vector3(0f, 0f, -m.Yaw);
                }
            p = DrawIntel(p, mark);
            for (int i = p; i < pins.Count; i++) if (pins[i].gameObject.activeSelf) pins[i].gameObject.SetActive(false);

            // Destinations of map orders (large map only), and the tooltip box behind the hover text.
            int dn = 0;
            if (open)
                foreach (var kv in orders)
                {
                    var at = ToScreen(kv.Value.x, kv.Value.z);
                    var d = Dest(dn++);
                    d.color = kv.Key == hovered ? Color.white : new Color(0.28f, 0.58f, 1f, 0.95f);
                    Place(d.rectTransform, new Rect(Mathf.Round(at.x) - 4f, Mathf.Round(at.y) - 4f, 8f, 8f));
                }
            for (int i = dn; i < dests.Count; i++) if (dests[i].gameObject.activeSelf) dests[i].gameObject.SetActive(false);

            tipText = null;
            if (open && hovered != IntPtr.Zero)
                foreach (var m in marks)
                    if (m.Root == hovered)
                    {
                        string name = Callsign(m.Root, false), task = Task(m);
                        tipText = $"{name}\n{task}";
                        float w = Math.Max(name.Length, task.Length) * 7.6f + 18f, h = 44f;
                        var at = ToScreen(m.X, m.Z);
                        float x = at.x + 16f, y = at.y + 10f;
                        if (x + w > Screen.width - 4f) x = at.x - 16f - w;
                        tipRect = new Rect(Mathf.Round(x), Mathf.Round(y), w, h);
                        Place(tip, tipRect);
                        tip.SetAsLastSibling();
                        break;
                    }
            if (tipText == null && tip.gameObject.activeSelf) tip.gameObject.SetActive(false);
        }

        private static readonly List<UnityEngine.UI.Image> dests = new();
        private static RectTransform tip;
        private static string tipText;
        private static Rect tipRect;

        private static UnityEngine.UI.Image Dest(int i)
        {
            while (dests.Count <= i) dests.Add(NewImage<UnityEngine.UI.Image>("destination", Vector2.zero));
            return dests[i];
        }

        private static void Place(RectTransform rt, Rect r)
        {
            if (!rt.gameObject.activeSelf) rt.gameObject.SetActive(true);
            rt.anchoredPosition = new Vector2(r.x, r.y);
            rt.sizeDelta = new Vector2(r.width, r.height);
        }

        private static RectTransform Line(int i)
        {
            while (lines.Count <= i)
            {
                var img = NewImage<UnityEngine.UI.Image>("grid line", Vector2.zero);
                img.color = new Color(0.1f, 0.1f, 0.12f, 0.42f);
                img.transform.SetSiblingIndex(mapImage.transform.GetSiblingIndex() + 1);
                lines.Add(img);
            }
            return lines[i].rectTransform;
        }

        private static UnityEngine.UI.RawImage Pin(int i)
        {
            while (pins.Count <= i)
            {
                var img = NewImage<UnityEngine.UI.RawImage>("marker", new Vector2(0.5f, 0.5f));
                img.texture = arrowTex;
                pins.Add(img);
            }
            var r = pins[i];
            if (!r.gameObject.activeSelf) r.gameObject.SetActive(true);
            return r;
        }

        private static T NewImage<T>(string name, Vector2 pivot) where T : UnityEngine.UI.Graphic
        {
            var go = new GameObject("BattleOverhaul minimap " + name);
            go.transform.SetParent(canvasGo.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero; // screen pixels from the bottom-left
            rt.pivot = pivot;
            var g = go.AddComponent<T>();
            g.raycastTarget = false;
            return g;
        }

        private static void EnsureCanvas()
        {
            if (canvasGo != null) return;
            canvasGo = new GameObject("BattleOverhaul Minimap Canvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 450;
            var bd = NewImage<UnityEngine.UI.Image>("backdrop", Vector2.zero); bd.color = new Color(0.07f, 0.08f, 0.07f, 0.94f); backdrop = bd.rectTransform;
            var fr = NewImage<UnityEngine.UI.Image>("frame", Vector2.zero); fr.color = new Color(0.05f, 0.05f, 0.05f, 0.9f); frame = fr.rectTransform;
            mapImage = NewImage<UnityEngine.UI.RawImage>("map", Vector2.zero);
            var tp = NewImage<UnityEngine.UI.Image>("tooltip", Vector2.zero); tp.color = new Color(0.06f, 0.07f, 0.06f, 0.92f); tip = tp.rectTransform; tip.gameObject.SetActive(false);
            arrowTex = MakeArrow();
        }

        private static Texture2D MakeArrow()
        {
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float a = 0f, o = 0f;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            float qx = (x + (sx + 0.5f) / 3f) / S * 2f - 1f, qy = (y + (sy + 0.5f) / 3f) / S * 2f - 1f;
                            if (InArrow(qx, qy, 0f)) a += 1f / 9f; else if (InArrow(qx, qy, 0.16f)) o += 1f / 9f;
                        }
                    byte v = (byte)(255 * a), al = (byte)(255 * Mathf.Clamp01(a + o));
                    px[y * S + x] = new Color32(v, v, v, al); // white fill (tinted by the image colour), black outline
                }
            tex.SetPixels32(px); tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex); tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        /// <summary>Arrow pointing to +y in a unit square: a triangle with a notched tail, grown by <paramref name="g"/>.</summary>
        private static bool InArrow(float x, float y, float g)
        {
            if (y > 0.78f + g || y < -0.62f - g) return false;
            float halfW = (0.78f + g - y) * 0.52f;
            if (Math.Abs(x) > halfW) return false;
            return y >= -0.62f - g + Math.Abs(x) * 0.6f;
        }

        /// <summary>Grid letters and numbers, and the grid size on the large map (IMGUI text, y down).</summary>
        private void OnGUI()
        {
            if (failed) return;
            try { if (Event.current != null && Event.current.type == EventType.Repaint) DrawKills(); } catch (Exception e) { Plugin.Logger.LogWarning("Killfeed: " + e.Message); }
            if (!showing) return;
            try
            {
                if (Event.current == null || Event.current.type != EventType.Repaint) return;
                var style = open ? (labelLarge ??= new GUIStyle { fontSize = 15, fontStyle = FontStyle.Bold }) : (label ??= new GUIStyle { fontSize = 10, fontStyle = FontStyle.Bold });
                float sh = Screen.height;
                float top = sh - mapRect.yMax, cell = grid * mapRect.width / size;
                int cols = Mathf.CeilToInt(size / grid - 0.01f);
                style.normal.textColor = new Color(0.08f, 0.08f, 0.1f, 0.95f);
                for (int n = 0; n < cols; n++)
                {
                    float cx = mapRect.x + (n + 0.5f) * cell;
                    if (cx < mapRect.xMax - 4f)
                    {
                        style.alignment = TextAnchor.UpperCenter;
                        GUI.Label(new Rect(cx - 20f, top + 1f, 40f, 20f), ((char)('A' + n)).ToString(), style);
                    }
                    float cy = top + (n + 0.5f) * cell;
                    if (cy < top + mapRect.height - 4f)
                    {
                        style.alignment = TextAnchor.MiddleLeft;
                        GUI.Label(new Rect(mapRect.x + 3f, cy - 10f, 30f, 20f), (n + 1).ToString(), style);
                    }
                }
                if (open)
                {
                    style.normal.textColor = new Color(0.85f, 0.85f, 0.8f);
                    style.alignment = TextAnchor.MiddleLeft;
                    GUI.Label(new Rect(mapRect.x, sh - mapRect.y + 6f, 300f, 20f), $"Grid {grid:0} m", style);
                    if (selected != IntPtr.Zero)
                    {
                        style.alignment = TextAnchor.MiddleRight;
                        GUI.Label(new Rect(mapRect.xMax - 400f, sh - mapRect.y + 6f, 400f, 20f), $"{Callsign(selected, false)}: click destination", style);
                    }
                    if (tipText != null)
                    {
                        tipStyle ??= new GUIStyle { fontSize = 14, richText = false };
                        tipStyle.normal.textColor = new Color(0.92f, 0.92f, 0.88f);
                        tipStyle.alignment = TextAnchor.UpperLeft;
                        GUI.Label(new Rect(tipRect.x + 9f, sh - tipRect.yMax + 5f, tipRect.width, tipRect.height), tipText, tipStyle);
                    }
                }
            }
            catch (Exception e) { failed = true; Close(); Plugin.Logger.LogError("Minimap labels disabled: " + e); }
        }
    }

    /// <summary>Switches off every vehicle-control and camera action bound to the mouse while the large map is open, and
    /// switches back on exactly the ones it switched off.</summary>
    internal static class InputBlock
    {
        private static readonly List<InputAction> off = new();
        private static Sprocket.VehicleControl.VehicleControlPlayerState state;
        private static bool logged;

        public static void Set(bool block)
        {
            if (!block)
            {
                foreach (var a in off) try { a?.Enable(); } catch { }
                off.Clear();
                return;
            }
            if (state == null || state.WasCollected) state = UnityEngine.Object.FindObjectOfType<Sprocket.VehicleControl.VehicleControlPlayerState>();
            if (state == null) return;
            var sb = logged ? null : new System.Text.StringBuilder();
            Sweep(state.vehicleControls?.asset, false, sb);
            Sweep(state.tpcControls?.asset, true, sb);
            if (sb != null) { logged = true; Plugin.Logger.LogInfo("Large map: switched off" + sb); }
        }

        private static void Sweep(InputActionAsset asset, bool everything, System.Text.StringBuilder sb)
        {
            if (asset == null) return;
            var maps = asset.actionMaps;
            for (int m = 0; m < maps.Count; m++)
            {
                var acts = maps[m].actions;
                for (int i = 0; i < acts.Count; i++)
                {
                    var a = acts[i];
                    if (a == null || !a.enabled) continue;
                    if (!everything && !Mouse(a)) continue;
                    a.Disable();
                    if (!off.Contains(a)) off.Add(a);
                    sb?.Append($" {maps[m].name}/{a.name}");
                }
            }
        }

        private static bool Mouse(InputAction a)
        {
            var b = a.bindings;
            for (int i = 0; i < b.Count; i++)
            {
                string p = b[i].effectivePath ?? b[i].path ?? "";
                if (p.IndexOf("<Mouse>", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("<Pointer>", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }
    }
}
