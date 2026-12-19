using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using Sprocket.DamageModelling;
using Sprocket.GizmoRendering;
using Sprocket.PointerOperators;
using Sprocket.Vehicles;
using Sprocket.VehicleDesigner.ArmourEditing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /// <summary>
    /// The replay's own gizmo renderer: a copy of the game's Visualizer (its modules keep their
    /// materials), cleared and redrawn every frame by the replay itself. The game's visualizer only
    /// redraws on its own triggers, which stop after the vehicle's overlay is re-applied.
    /// </summary>
    internal static class ReplayCanvas
    {
        private static Visualizer viz;
        private static bool failed, dirty;

        internal static bool Ok => viz != null && !failed;

        private static bool Ensure(IntPtr gameDrawer)
        {
            if (failed) return false;
            if (viz != null && viz) return true;
            viz = null;
            try
            {
                Visualizer source = null;
                var all = UnityEngine.Object.FindObjectsOfType<Visualizer>();
                if (all != null)
                    foreach (var v in all)
                    {
                        if (v == null) continue;
                        source ??= v;
                        try { if (gameDrawer != IntPtr.Zero && v.Drawer != null && v.Drawer.Pointer == gameDrawer) { source = v; break; } } catch { }
                    }
                if (source == null) return false; // try again later
                var go = UnityEngine.Object.Instantiate(source.gameObject);
                go.name = "AmmoOverhaul_ReplayVisualizer";
                go.hideFlags = HideFlags.DontSave;
                viz = go.GetComponent<Visualizer>();
                try { viz.Initiate(); } catch (Exception e) { Plugin.Verb($"Penetration replay: renderer Initiate: {e.Message}"); }
                Camera cam = Camera.main;
                try { if (cam != null) viz.SetActiveCamera(cam); } catch { }
                viz.Clear();
                viz.Apply();
                Plugin.Verb($"Penetration replay: own gizmo renderer created from '{source.gameObject.name}'.");
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                viz = null;
                Plugin.Logger.LogWarning($"Penetration replay: own gizmo renderer unavailable ({e.Message}); drawing through the game (freezes until the mouse moves).");
                return false;
            }
        }

        /// <summary>Clear and redraw the replay (every frame while it is shown).</summary>
        internal static void Render(IntPtr gameDrawer)
        {
            if (!Ensure(gameDrawer)) return;
            try
            {
                viz.Clear();
                PenReplay.Draw(viz.Drawer);
                viz.Apply();
                dirty = true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Penetration replay: own gizmo renderer failed ({e.Message}); drawing through the game.");
                Blank();
            }
        }

        internal static void Blank()
        {
            if (!dirty || viz == null) return;
            dirty = false;
            try { if (viz) { viz.Clear(); viz.Apply(); } } catch { }
        }
    }

    /// <summary>Drives the penetration replay every frame (clicks, recomputation, redraws).</summary>
    public class ReplayTicker : MonoBehaviour
    {
        public ReplayTicker(IntPtr ptr) : base(ptr) { }

        private bool failed;

        private void Update()
        {
            if (failed) return;
            try { RodUi.Tick(); } catch { }
            try { PenReplay.Tick(); }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Penetration replay ticker stopped: {e}");
            }
        }
    }

    /// <summary>
    /// Slow-motion penetration replay for the designer's armour view. Clicking the vehicle fires the
    /// selected shell at that spot; the whole hit is worked out once, with the same code and rules as
    /// a battle hit (volumetric edge contact, kinetic penetration and spall, fuze, detonation,
    /// fragments, HEAT jet, blast and its armour shielding), then played back slowly: the shell flies
    /// in, fragments spread as they are made, blasts grow, and module boxes change colour as damage
    /// lands. Clicking again fires a new shot (a new random roll, as every battle shot is different);
    /// clicking empty space returns to the hover preview. Leaving the armour view and coming back
    /// replays the same shot, with the same roll, from the start.
    /// </summary>
    internal static class PenReplay
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> SlowMotion, ApproachM, MinVisualSpeed, BlastFrontSpeed, SimSpeed;

        internal const float MinSpeed = 0.25f, MaxSpeed = 2.5f;

        /// <summary>The Sim Speed multiplier on the base slow motion.</summary>
        internal static float Speed => SimSpeed == null ? 1f : Math.Clamp(SimSpeed.Value, MinSpeed, MaxSpeed);

        /// <summary>Real seconds per second of the hit.</summary>
        private static float Slow() => Math.Max(1f, SlowMotion.Value) / Speed;

        /// <summary>A new Sim Speed: a replay in progress carries on from where it is, at the new rate.</summary>
        internal static void SetSpeed(float v)
        {
            if (SimSpeed == null) return;
            v = Math.Clamp(v, MinSpeed, MaxSpeed);
            if (Math.Abs(v - SimSpeed.Value) < 1e-4f) return;
            float elapsed = Elapsed();
            SimSpeed.Value = v;
            if (shotSet) startReal = Time.unscaledTime - elapsed * Slow();
        }

        internal static void Bind(ConfigFile config)
        {
            const string s = "Penetration replay";
            Enabled = config.Bind(s, "Replay on click", true,
                "In the designer's armour view, clicking the vehicle fires the selected test shell at that spot and plays the hit " +
                "back in slow motion, worked out exactly as a battle hit. Click again for a new shot; click empty space to go back to the hover preview.");
            SlowMotion = config.Bind(s, "Slow motion factor", 300f,
                "Playback runs this many times slower than real time (300: one millisecond of the hit takes 0.3 seconds).");
            // The first builds defaulted to 1000 (too slow); move an untouched value to the new default.
            if (Math.Abs(SlowMotion.Value - 1000f) < 1e-3f)
            {
                SlowMotion.Value = 300f;
                Plugin.Logger.LogInfo("Penetration replay: slow motion factor set to 300 (new default).");
            }
            SimSpeed = config.Bind(s, "Sim speed", 1f, new ConfigDescription("Sim Speed",
                new AcceptableValueRange<float>(MinSpeed, MaxSpeed)));
            ApproachM = config.Bind(s, "Shell approach distance (m)", 1f,
                "The shell is shown flying in from this far in front of the first armour any part of it touches.");
            MinVisualSpeed = config.Bind(s, "Slowest drawn fragment speed (m/s)", 150f,
                "Fragments slower than this are drawn at this speed, so slow spall does not keep the replay running for long.");
            BlastFrontSpeed = config.Bind(s, "Blast front speed (m/s)", 1500f, "How fast the drawn blast sphere grows; blast damage lands on a module when the front reaches it.");
        }

        private enum Kind { Shell, ShellArmour, Spall, Fragment, Jet, Ghost, Bounce, Slug }

        /// <summary>What rides the head of a path: the shell model, the APHE slug, a steel chunk, or nothing (a plain ray).</summary>
        private enum Piece { None, Shell, Slug, Chunk }

        private sealed class Track
        {
            public Vector3 A, B;
            public float T0, Dur;
            public Kind Kind;
            public bool Head;
            public Piece Piece;
            /// <summary>Mass in kg (chunks are sized by it).</summary>
            public float Mass;
            /// <summary>Per-path random number: chunk shape, start orientation and spin.</summary>
            public int Seed;
        }

        /// <summary>A sound of the replay: played once when the replay passes its time.</summary>
        private sealed class Sound { public float T; public ShellSounds.Bank Bank; public Vector3 P; }
        private static readonly List<Sound> sounds = new List<Sound>();
        private static float soundClock = -1f;

        /// <summary>Replay time from which an APFSDS rod is drawn bent (+inf: it stays straight).</summary>
        private static float bendTime = float.PositiveInfinity;
        /// <summary>Where the bent rod's nose turns: away from the plate's inward normal, across the flight (world).</summary>
        private static Vector3 bendSide = Vector3.up;

        private sealed class Burst { public Vector3 P; public float T0, Radius, Filler; }

        private sealed class Hit { public float T; public int Id; public float Damage; public string Source; }

        private sealed class Module
        {
            public int Id;
            public string Name;
            public float Max;
            public bool Known;
            public Vector3 Centre, Size;
            public Quaternion Rotation;
            public float Total;
        }

        // ---- the shot, kept while the designer is open ----
        private static bool shotSet;
        private static Vector3 localOrigin, localDir;
        private static int seed;
        // Test penetrator properties from the game's own hover preview (calibre / speed settings).
        private static bool havePen;
        private static float penMass, penDiameter, penDensity, penMaxNorm, penSpeed;

        // ---- the computed hit ----
        private static readonly List<Track> tracks = new List<Track>();
        private static readonly List<Burst> bursts = new List<Burst>();
        private static readonly List<Hit> hits = new List<Hit>();
        private static readonly Dictionary<int, Module> modules = new Dictionary<int, Module>();
        /// <summary>ERA tiles on the vehicle (by object id): set off when the replay reaches their first hit, intact again on a restart.</summary>
        private static readonly Dictionary<int, Component> eraTiles = new Dictionary<int, Component>();
        private static readonly HashSet<int> eraFired = new HashSet<int>();
        private static Vector3 shotDir = Vector3.forward;

        /// <summary>A plate the shell (or the lead HEAT jet) passes into: a real hole or parallax mark when the replay gets there.</summary>
        private sealed class PlatePass { public float T; public Vector3 Entry, Dir; public bool Penetrated, Done; }
        private static readonly List<PlatePass> plates = new List<PlatePass>();
        private static bool recordPlates;
        private static string shotLabel = "";
        private static float shotPenetratorMm;
        private static Transform vehicleRoot;
        private static float endTime, calibre;
        /// <summary>Replay time at which the shell or a fragment first comes out through armour (+inf: never).</summary>
        private static float penTime = float.PositiveInfinity;
        private static int computedMode = -1, computedHash, computedKey;
        private static string summary = "";

        // ---- playback ----
        private static float startReal, lastDraw = -10f, lastHoverRedraw;
        private static int lastDrawFrame = -100;

        /// <summary>The simulator view is shown: drawn within the last few frames OR the last 0.3 s.
        /// Both are needed: a reapplied overlay causes one long frame (time gap, no frame gap); the
        /// hover preview only redraws every 0.1 s (frame gap, no time gap).</summary>
        internal static bool ViewIsOpen => ViewOpen();
        internal static ArmourOverlayPointerOperator LastOperator => lastOp;
        internal static bool PointerOverGui => lastOverGui;

        private static bool ViewOpen()
        {
            if (lastOp == null) return false;
            var armour = OverlayOf();
            // Direct: the vehicle's current overlay (the game's own view selection).
            var applier = ReplayView.Applier;
            if (armour != null && applier != null)
            {
                try
                {
                    var cur = applier.Current;
                    if (cur == null) return false;
                    if (cur.Pointer == armour.Pointer) return true;
                    return ReplayView.InteriorShown && ReplayView.Interior != null && cur.Pointer == ReplayView.Interior.Pointer;
                }
                catch { }
            }
            // Next best: the overlay applied to the vehicle's parts.
            var comp = AnyComponent();
            if (armour != null && comp != null)
            {
                try
                {
                    var current = comp.CurrentOverlay;
                    if (current == null) return false;
                    if (current.Pointer == armour.Pointer) return true;
                    // The replay itself switched to the game's interior view after penetration.
                    return ReplayView.InteriorShown && ReplayView.Interior != null && current.Pointer == ReplayView.Interior.Pointer;
                }
                catch { }
            }
            // Fallback: the simulator drew recently.
            if (Time.frameCount - lastDrawFrame <= 3 || Time.unscaledTime - lastDraw < 0.3f) return true;
            return Time.unscaledTime - ReplayView.LastReapply < 2f;
        }

        /// <summary>The vehicle's overlay switch and its interior view (the game's own objects).</summary>
        private static void FindOverlays()
        {
            try
            {
                var vehicle = lastOp?.structure?.TryCast<Vehicle>();
                if (vehicle == null) { ReplayView.Applier = null; return; }
                ReplayView.Applier = vehicle.OverlayApplier;
                if (ReplayView.Interior == null)
                {
                    VehicleOverlay found = null;
                    if (vehicle.OverlayReader != null &&
                        vehicle.OverlayReader.TryGet(Il2CppInterop.Runtime.Il2CppType.Of<Sprocket.Vehicles.Overlays.InteriorOverlay>(), out found) && found != null)
                    {
                        ReplayView.Interior = found.TryCast<Sprocket.Vehicles.Overlays.InteriorOverlay>();
                        if (ReplayView.Interior != null) Plugin.Verb("Penetration replay: found the game's interior view.");
                    }
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration replay: overlay lookup failed: {e.Message}"); }
        }

        private static VehicleComponent component;
        private static VehicleComponent AnyComponent()
        {
            try
            {
                if (component != null && component.Pointer != IntPtr.Zero && component) return component;
                var space = Space(lastOp);
                component = space != null ? space.GetComponentInChildren<VehicleComponent>(true) : null;
                return component;
            }
            catch { component = null; return null; }
        }

        /// <summary>Frame the replay was last drawn in (avoids drawing it twice in one pass).</summary>
        internal static int DrawnFrame = -1;

        /// <summary>The editor's applied view is the armour (simulator) overlay.</summary>
        internal static bool ArmourViewApplied()
        {
            var armour = OverlayOf();
            return armour != null && ReplayView.LastApplied != IntPtr.Zero && ReplayView.LastApplied == armour.Pointer;
        }

        private static bool wasOpen;
        private static void NoteOpen(bool open)
        {
            if (wasOpen && !open)
                Plugin.Verb($"Penetration replay: view closed (frames since draw {Time.frameCount - lastDrawFrame}, " +
                            $"{Time.unscaledTime - lastDraw:0.00} s since draw, {Time.unscaledTime - ReplayView.LastReapply:0.00} s since refresh, " +
                            $"other overlay applied: {ReplayView.LastApplied != IntPtr.Zero && OverlayOf() != null && ReplayView.LastApplied != OverlayOf().Pointer}).");
            wasOpen = open;
        }
        private static bool pressed;
        private static Vector2 pressPos;
        private static int shotKind;
        // Latest state of the armour overlay's pointer operator (its Update only runs on pointer events).
        private static ArmourOverlayPointerOperator lastOp;
        private static IPenetrationSimulation lastHover;
        private static ushort lastBase;
        private static bool lastOverGui;

        internal static bool Active => shotSet && Enabled.Value;

        /// <summary>A shot is playing (its action, then a second's hold); after that its result stays shown, but the hover works again.</summary>
        internal static bool Playing => Active && Time.unscaledTime - startReal <= endTime * Slow() + 1f;

        /// <summary>From the armour overlay's Update (after the game's own preview): remember what it shows.</summary>
        internal static void Update(ArmourOverlayPointerOperator op, IPointerOperatorContext context, IPenetrationSimulation hoverSim, ushort baseConstant)
        {
            lastOp = op;
            lastHover = hoverSim;
            lastBase = baseConstant;
            try { lastOverGui = context != null && context.PointerOverGUI; } catch { }
            if (hoverSim != null)
            {
                try
                {
                    var p = new PenetrationSimulation(hoverSim.Pointer).Penetrator;
                    penMass = p.Mass; penDiameter = p.Diameter; penDensity = p.Density; penMaxNorm = p.MaxNormalizationAngle;
                    penSpeed = p.Velocity.magnitude;
                    havePen = penSpeed > 1f && penMass > 0f;
                }
                catch { }
            }
        }

        /// <summary>
        /// Every frame (ReplayTicker). The pointer operator's Update only runs on pointer events, so
        /// clicks, recomputation and redraw requests are driven from here. The armour view counts as
        /// open while its gizmos keep being drawn (each redraw requested here is answered by a draw).
        /// </summary>
        internal static void Tick()
        {
            try { PenSim.Tick(); } catch (Exception e) { Plugin.Logger.LogError($"Penetration simulator tick failed: {e.Message}"); }
            try { ComHide.Update(); } catch (Exception e) { Plugin.Verb($"Penetration replay: centre of mass hiding failed: {e.Message}"); }
            try { DamageModelHide.Update(); } catch (Exception e) { Plugin.Verb($"Penetration simulator: damage model hiding failed: {e.Message}"); }
            ReplayShellObject.HideIfStale();
            ReplayPieces.HideIfStale();
            if (Enabled == null || !Enabled.Value) { if (shotSet) Clear(lastOp); return; }
            float now = Time.unscaledTime;
            FindOverlays();
            bool open = ViewOpen();
            bool reopened = open && !wasOpen;
            NoteOpen(open);
            if (!open)
            {
                pressed = false;
                ReplayShellObject.Hide();
                ReplayPieces.HideAll();
                ReplayCanvas.Blank();
                ReplayView.Set(ReplayView.Phase.Armour, null, false);
                ResetEra();   // the designer shows the tiles intact
                return;
            }
            if (reopened && shotSet) { startReal = now; ResetEra(); } // the simulator was opened again: replay from the start

            if (Clicked())
            {
                // In the interior view the simulator's hover is not updated: a click ends the replay
                // (back to the armour simulator), as does a click away from the vehicle.
                if (lastHover == null || ReplayView.InteriorShown) Clear(lastOp);
                else NewShot(lastOp, lastHover);
            }

            if (shotSet)
            {
                int hash = 0;
                try { hash = lastOp.structure?.DamageModel?.StructureHash ?? 0; } catch { }
                int key = HashCode.Combine(Mathf.RoundToInt(penMass * 1000f), Mathf.RoundToInt(penDiameter * 10000f), Mathf.RoundToInt(penSpeed), lastBase);
                if (computedMode != ApheOverlay.Mode || hash != computedHash || key != computedKey)
                {
                    Compute(lastOp, lastBase);
                    computedMode = ApheOverlay.Mode;
                    computedHash = hash;
                    computedKey = key;
                    startReal = now;
                    ResetEra();
                }
                EraReplay(Elapsed());
                PlateReplay(Elapsed());
                Redraw(); // every frame while a replay is shown (also keeps "open" fresh)
                // Normal look while the shell flies in; the interior from the moment armour is penetrated.
                var phase = shotSet && Elapsed() >= penTime ? ReplayView.Phase.Interior : ReplayView.Phase.Exterior;
                ReplayView.Set(shotSet ? phase : ReplayView.Phase.Armour, OverlayOf(), true);
                // Drawn every frame into the replay's own gizmo renderer: the game stops redrawing its
                // gizmos after the overlay is re-applied, until the mouse moves.
                if (shotSet) ReplayCanvas.Render(lastGizmos);
                if (shotSet) PlaySounds(Elapsed());
            }
            else if (now - lastHoverRedraw > 0.1f)
            {
                lastHoverRedraw = now; // hover preview: a light redraw keeps the open-view check alive
                Redraw();
            }
        }

        /// <summary>From the overlay's DrawGizmos: a gap in drawing means the view was closed; restart then.</summary>
        internal static void NoteDraw(IGizmoDrawer gizmos = null)
        {
            lastDraw = Time.unscaledTime;
            lastDrawFrame = Time.frameCount;
            if (gizmos != null) lastGizmos = gizmos.Pointer;
        }

        /// <summary>The game's gizmo drawer the simulator draws with (to find its renderer).</summary>
        private static IntPtr lastGizmos;

        private static void NewShot(ArmourOverlayPointerOperator op, IPenetrationSimulation hoverSim)
        {
            try
            {
                var p = new PenetrationSimulation(hoverSim.Pointer).Penetrator;
                var space = Space(op);
                Vector3 dir = p.Velocity.normalized;
                localOrigin = space != null ? space.InverseTransformPoint(p.Position) : p.Position;
                localDir = space != null ? space.InverseTransformDirection(dir) : dir;
                seed = Environment.TickCount & 0x7FFFFFFF;
                shotSet = true;
                computedMode = -1; // force a new computation
                Plugin.Verb("Penetration replay: new shot.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Penetration replay: could not set the shot: {e}"); }
        }

        private static float Elapsed() => (Time.unscaledTime - startReal) / Slow();

        /// <summary>Each ERA tile goes off when the replay reaches its first hit: Module Overhaul's spent model and thrown
        /// cover, and our impact effect at the tile.</summary>
        private static void EraReplay(float t)
        {
            if (eraTiles.Count == 0) return;
            foreach (var h in hits)
            {
                if (eraFired.Contains(h.Id) || !eraTiles.TryGetValue(h.Id, out var c) || c == null) continue;
                if (EraTime(h.Id, c, h.T) > t) continue;
                eraFired.Add(h.Id);
                if (!ModuleOverhaulLink.EraReplaySetOff(c)) continue;
                PenetrationHoles.ReplayMode = true;   // the scorch is the replay's: cleared with its marks
                try { ModuleOverhaulLink.EraBlast(c, shotDir, vehicleRoot); }
                finally { PenetrationHoles.ReplayMode = false; }
                Plugin.Verb($"Penetration replay: ERA tile {h.Id} set off at {t * 1000f:0.00} ms.");
            }
        }

        private static readonly Dictionary<int, float> eraTime = new Dictionary<int, float>();

        /// <summary>
        /// When the replay first reaches a tile: the earliest moment any drawn path (shell, jet, fragment) enters its armour
        /// box. The game files a hit under the fragment that made it, timed from where that fragment started (the shell
        /// starts in front of the vehicle), so the hit's own time is too early. Falls back to it when no path is found.
        /// </summary>
        private static float EraTime(int id, Component c, float fallback)
        {
            if (eraTime.TryGetValue(id, out float known)) return known;
            float best = float.PositiveInfinity;
            try
            {
                if (ModuleOverhaulLink.EraBox(c, out var centre, out var rot, out var size, out _, out _))
                {
                    var inv = Quaternion.Inverse(rot);
                    Vector3 half = size * 0.5f + new Vector3(0.005f, 0.005f, 0.005f);
                    foreach (var tr in tracks)
                    {
                        if (tr.Kind == Kind.Ghost) continue;
                        Vector3 a = inv * (tr.A - centre), d = inv * (tr.B - tr.A);
                        float f0 = 0f, f1 = 1f;
                        bool hit = true;
                        for (int k = 0; k < 3 && hit; k++)
                        {
                            if (Mathf.Abs(d[k]) < 1e-9f) { if (Mathf.Abs(a[k]) > half[k]) hit = false; continue; }
                            float u = (-half[k] - a[k]) / d[k], v = (half[k] - a[k]) / d[k];
                            if (u > v) (u, v) = (v, u);
                            f0 = Mathf.Max(f0, u); f1 = Mathf.Min(f1, v);
                            if (f0 > f1) hit = false;
                        }
                        if (hit) best = Mathf.Min(best, tr.T0 + tr.Dur * f0);
                    }
                }
            }
            catch { }
            float time = float.IsFinite(best) ? best : fallback;
            eraTime[id] = time;
            return time;
        }

        /// <summary>Back to the untouched vehicle: every tile the replay set off is intact again, and its holes and marks are
        /// taken away (the plates get their own meshes back).</summary>
        private static void ResetEra()
        {
            eraTime.Clear();
            foreach (var p in plates) p.Done = false;
            try { PenetrationHoles.ReplayRestore(); } catch (Exception e) { Plugin.Verb($"Penetration replay: hole restore failed: {e.Message}"); }
            try { ParallaxMarks.ReplayClear(); } catch { }
            if (eraFired.Count == 0) return;
            foreach (var id in eraFired)
                if (eraTiles.TryGetValue(id, out var c) && c != null) ModuleOverhaulLink.EraReplayReset(c);
            eraFired.Clear();
        }

        /// <summary>Each plate the shell or the lead jet goes into gets a real hole or our parallax mark (the battle's own,
        /// by the graphics setting) and our impact effect, when the replay reaches it.</summary>
        private static void PlateReplay(float t)
        {
            if (plates.Count == 0 || vehicleRoot == null) return;
            foreach (var p in plates)
            {
                if (p.Done || p.T > t) continue;
                p.Done = true;
                Vector3 n = -p.Dir;
                try
                {
                    // The struck face's own normal, where a collider gives it.
                    if (Physics.Raycast(p.Entry - p.Dir * 0.1f, p.Dir, out var rh, 0.25f, ~0, QueryTriggerInteraction.Ignore)) n = rh.normal;
                }
                catch { }
                var info = new ShellEventInfo
                {
                    Event = p.Penetrated ? ShellEvent.Penetration : ShellEvent.NonPenetration,
                    AmmoType = shotLabel, Position = p.Entry, Normal = n,
                    Velocity = p.Dir, Departure = p.Dir, Parent = vehicleRoot,
                    CalibreMm = calibre * 1000f, PenetratorMm = shotPenetratorMm,
                };
                ModuleOverhaulLink.EraDiag("replay", info, "plate event");
                PenetrationHoles.ReplayMode = true;
                try
                {
                    try { PenetrationHoles.OnEvent(info); } catch (Exception e) { Plugin.Verb($"Penetration replay: hole failed: {e.Message}"); }
                    try { ParallaxMarks.OnEvent(info); } catch (Exception e) { Plugin.Verb($"Penetration replay: mark failed: {e.Message}"); }
                    try { ImpactEffects.OnEvent(info); } catch { }
                }
                finally { PenetrationHoles.ReplayMode = false; }
                Plugin.Verb($"Penetration replay: plate {(p.Penetrated ? "penetrated" : "stopped")} at {t * 1000f:0.00} ms.");
            }
        }

        private static void Redraw()
        {
            try { ApheOverlay.LastConfig.overlay.RedrawRequired = true; } catch { }
        }

        internal static Sprocket.VehicleDesigner.ArmourEditing.ArmourOverlay ArmourOverlay() => OverlayOf();

        private static Sprocket.VehicleDesigner.ArmourEditing.ArmourOverlay OverlayOf()
        {
            try { return ApheOverlay.LastConfig?.overlay; } catch { return null; }
        }

        internal static void Clear(ArmourOverlayPointerOperator op)
        {
            if (!shotSet) return;
            shotSet = false;
            penTime = float.PositiveInfinity;
            ReplayShellObject.Hide();
            ReplayPieces.HideAll();
            ReplayCanvas.Blank();
            ReplayView.Set(ReplayView.Phase.Armour, OverlayOf(), ViewOpen());
            ResetEra();
            eraTiles.Clear();
            tracks.Clear(); bursts.Clear(); hits.Clear(); modules.Clear();
            summary = "";
            computedMode = -1;
            ApheOverlay.ComputedFor = IntPtr.Zero; // let the hover preview rebuild its text
            ApheOverlay.SetResult("");
            Redraw();
            Plugin.Verb("Penetration replay: cleared (back to the hover preview).");
        }

        /// <summary>A left click (press and release without dragging) on the 3D view, not on the GUI.</summary>
        private static bool Clicked()
        {
            try
            {
                var mouse = Mouse.current;
                if (mouse == null) return false;
                Vector2 pos = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    pressed = !lastOverGui;
                    pressPos = pos;
                }
                if (pressed && mouse.leftButton.wasReleasedThisFrame)
                {
                    pressed = false;
                    return (pos - pressPos).magnitude < 6f;
                }
            }
            catch { }
            return false;
        }

        private static Transform Space(ArmourOverlayPointerOperator op)
        {
            try
            {
                var v = op.structure?.TryCast<Vehicle>();
                if (v != null) return v.transform;
            }
            catch { }
            return null;
        }

        // =====================================================================================
        // Working out the hit
        // =====================================================================================

        private static void Compute(ArmourOverlayPointerOperator op, ushort baseConstant)
        {
            // Battle penetration rules (HEAT line of sight, cap normalisation, special armour) for this shot.
            int previousKind = SimRules.Kind;
            var previousRole = SimRules.Role;
            SimRules.Begin(ApheOverlay.Mode);
            try { ComputeShot(op, baseConstant); }
            finally
            {
                if (previousKind >= 0) { SimRules.Begin(previousKind); SimRules.Role = previousRole; }
                else SimRules.End();
            }
        }

        private static void ComputeShot(ArmourOverlayPointerOperator op, ushort baseConstant)
        {
            tracks.Clear(); bursts.Clear(); hits.Clear(); modules.Clear(); sounds.Clear();
            plates.Clear();
            endTime = 0f;
            penTime = float.PositiveInfinity;
            bendTime = float.PositiveInfinity;
            bendSide = Vector3.up;
            soundClock = -1f;
            int kind = ApheOverlay.Mode;
            var sb = new StringBuilder();
            try
            {
                var structure = op.structure?.DamageModel;
                if (structure == null || !havePen) { summary = "Penetration replay: no test penetrator yet (hover over the vehicle first)."; ApheOverlay.SetResult(summary); return; }
                var space = Space(op);
                Vector3 origin = space != null ? space.TransformPoint(localOrigin) : localOrigin;
                Vector3 dir = (space != null ? space.TransformDirection(localDir) : localDir).normalized;
                shotDir = dir;

                var rng = new System.Random(seed);
                int simCount = 0;
                Func<PenetratorInfo, IPenetrationSimulation> penetrate = pi =>
                {
                    UnityEngine.Random.InitState(seed + 7919 * ++simCount); // spall is random: same roll on every replay
                    return structure.Penetrate(ref pi, PenetrationSimulationOptions.Default);
                };
                Func<PenetratorInfo, IPenetrationSimulation> probeSim = SimRules.As(SimRole.Probe, pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default));

                float mass = penMass * PenSim.MassFactor(kind); // the threat's own shell: its length and APCR core
                float speed = penSpeed * PenSim.VelocityFactor(kind, penMass, penDiameter);
                calibre = penDiameter;
                if (AmmoKinds.IsRod(kind))
                {
                    // The rod flies: its own diameter and mass, launched faster (penetration: SimRules, long-rod model).
                    var rod = PenSim.RodSpec(kind);
                    speed = penSpeed * rod.VelocityMultiplier(penMass);
                    mass = rod.FlightMassKg;
                    calibre = rod.DiameterM;
                }
                // HEAT: the preview's penetrator crawls (its speed only sets the small kinetic penetration); the replay
                // flies the shell in at its real speed. The constant below is solved for that speed, so the kinetic
                // penetration is unchanged.
                // Every shell strikes at its real speed: muzzle velocity less drag over the set range (the panel's figure).
                // The hover preview's own speed is not it. Penetration is worked out from this speed below.
                {
                    float impact = PenSim.ImpactSpeed(kind);
                    if (float.IsFinite(impact) && impact > 1f) speed = impact;
                }
                ushort constant = kind switch
                {
                    AmmoKinds.AP or AmmoKinds.APC or AmmoKinds.APCBC or AmmoKinds.APCR or AmmoKinds.APHE or AmmoKinds.APCHE or AmmoKinds.APCBCHE =>
                        PenSim.Constant(kind, baseConstant, calibre, mass, penMass), // mass and speed set the rest
                    AmmoKinds.HE => HeConfig.ConstantForTarget(calibre, mass, speed, baseConstant, HeConfig.PenetrationMm(mass, calibre, speed)),
                    AmmoKinds.HEAT or AmmoKinds.HEATFS => HeConfig.ConstantForTarget(calibre, mass, speed, baseConstant, Math.Max(0.01f, HeatConfig.KineticPenetrationMm.Value)),
                    _ => baseConstant,
                };
                string label = AmmoKinds.Label(kind);
                shotLabel = label;
                shotPenetratorMm = calibre * 1000f;
                sb.Append($"{label} {calibre * 1000f:0} mm, {mass:0.##} kg at {speed:0} m/s");
                if (AmmoKinds.IsRod(kind))
                {
                    var rodPen = PenSim.RodSpec(kind);
                    sb.Append($", {rodPen.PenetrationMm(speed):0} mm penetration");
                }
                else if (AmmoKinds.Base(kind) == AmmoKinds.AP || AmmoKinds.Base(kind) == AmmoKinds.APHE)
                {
                    float pen = HeConfig.Penetration(calibre, mass, speed, constant);
                    sb.Append($", {pen:0} mm penetration");
                }
                else if (kind == AmmoKinds.HE) sb.Append($", {HeConfig.PenetrationMm(mass, calibre, speed):0.#} mm kinetic penetration");
                sb.Append('\n');

                // First armour any part of the shell's face meets (centre or rim); the shell comes in
                // from the approach distance before it, never from the far-away camera ray origin.
                float contactDist = FirstContact(probeSim, origin, dir, calibre * 0.5f * Math.Max(1f, ShellVolume.WidthMultiplier.Value));
                if (float.IsPositiveInfinity(contactDist))
                {
                    summary = sb + "The shot misses the vehicle.";
                    ApheOverlay.SetResult(summary);
                    return;
                }
                Vector3 start = origin + dir * Math.Max(0f, contactDist - Math.Max(0.1f, ApproachM.Value));
                shotKind = kind;

                BuildModules(op, structure);

                // ---- volumetric edge contact (as ShellVolume / EdgeContact in battle) ----
                Vector3 simStart = start, velocity = dir * speed;
                float tStart = 0f;
                bool heatAxis = false;
                Vector3 heatOffset = Vector3.zero;
                EdgeCheck(probeSim, penetrate, start, dir, speed, mass, kind, rng, sb, ref simStart, ref velocity, ref constant, ref tStart, ref heatAxis, ref heatOffset);

                // ---- ricochet (War Thunder's tables, as ShellRicochet in battle) ----
                bool rodBounced = ShellRicochet.Table(kind) != null && RodBounce(probeSim, simStart, velocity, tStart, kind, rng, sb);

                // ---- the kinetic hit ----
                var info = new PenetratorInfo(mass, calibre, penDensity, penMaxNorm, constant, simStart, velocity);
                SpallDetour.Active = !AmmoKinds.IsKinetic(kind);
                IPenetrationSimulation sim = null;
                if (!rodBounced)
                {
                    try { sim = penetrate(info); }
                    finally { SpallDetour.Active = false; }
                    if (sim == null) { summary = sb + "Simulation failed."; ApheOverlay.SetResult(summary); return; }
                }
                SpallDetour.Active = false;

                if (rodBounced) { }
                else if (AmmoKinds.IsKinetic(kind))
                {
                    recordPlates = true;
                    AddSim(sim, tStart, simStart, speed, true, Kind.Spall, 1f, "shell");
                    recordPlates = false;
                    sb.Append(Outcome(sim));
                }
                else if (AmmoKinds.IsHeat(kind))
                    Heat(sim, probeSim, penetrate, simStart, velocity, tStart, heatAxis, heatOffset, rng, sb);
                else
                    Explosive(sim, penetrate, probeSim, simStart, velocity, tStart, mass, kind, rng, sb, constant);

                if (kind == AmmoKinds.APFSDS && !rodBounced) FindBend(probeSim, sb);
                FinishTracks(mass);
                AddSounds();
                // Build the models now (once each), not in the middle of drawing the replay.
                ReplayPieces.Art(ReplayPieces.ShellKey(kind));
                if (!float.IsPositiveInfinity(bendTime)) ReplayPieces.Art(ReplayPieces.BentKey());
                if (tracks.Exists(x => x.Piece == Piece.Slug)) ReplayPieces.Art("shell-aphe-slug");
                if (tracks.Exists(x => x.Piece == Piece.Chunk))
                    for (int v = 0; v < Prerender.ShellShapes.FragmentVariants; v++) ReplayPieces.Art("fragment-" + v);

                foreach (var t in tracks) endTime = Math.Max(endTime, t.T0 + t.Dur);
                foreach (var h in hits) endTime = Math.Max(endTime, h.T);
                foreach (var b in bursts) endTime = Math.Max(endTime, b.T0 + b.Radius / Math.Max(1f, BlastFrontSpeed.Value));

                foreach (var h in hits)
                {
                    if (!modules.TryGetValue(h.Id, out var m)) continue;
                    m.Total += h.Damage;
                }
                sb.Append(ModuleSummary());
                summary = sb.ToString().TrimEnd();
                ApheOverlay.SetResult(summary);
                Plugin.Verb($"Penetration replay ({label}, seed {seed}): {tracks.Count} paths, {hits.Count} damage events, {bursts.Count} burst(s), " +
                            $"{modules.Count} modules, {endTime * 1000f:0.#} ms of action, " +
                            $"{(float.IsPositiveInfinity(penTime) ? "no penetration" : $"interior view from {penTime * 1000f:0.#} ms")}. {summary.Replace('\n', ' ')}");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Penetration replay failed: {e}");
                summary = "Penetration replay failed (see the log).";
                ApheOverlay.SetResult(summary);
            }
            finally { SpallDetour.Active = false; }
        }

        /// <summary>Distance along the ray to the first armour met by the shell's centre line or rim (+inf: none).</summary>
        private static float FirstContact(Func<PenetratorInfo, IPenetrationSimulation> probeSim, Vector3 origin, Vector3 dir, float radius)
        {
            float best = float.PositiveInfinity;
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(dir, u).normalized;
            for (int i = -1; i < 8; i++)
            {
                Vector3 offset = i < 0 ? Vector3.zero : (u * Mathf.Cos(i * Mathf.PI / 4f) + w * Mathf.Sin(i * Mathf.PI / 4f)) * radius;
                var s = HeatContact.Probe(probeSim, origin + offset, dir);
                if (!s.Found) continue;
                float d = Vector3.Dot(s.Point - origin, dir);
                if (d < best) best = d;
            }
            return best;
        }

        private static void EdgeCheck(Func<PenetratorInfo, IPenetrationSimulation> probeSim, Func<PenetratorInfo, IPenetrationSimulation> penetrate,
            Vector3 start, Vector3 dir, float speed, float mass, int kind,
            System.Random rng, StringBuilder sb, ref Vector3 simStart, ref Vector3 velocity, ref ushort constant, ref float tStart,
            ref bool heatAxis, ref Vector3 heatOffset)
        {
            if (!ShellVolume.Enabled.Value || calibre * 1000f < ShellVolume.MinCalibreMm.Value) return;
            float radius = calibre * 0.5f * Math.Max(0f, ShellVolume.WidthMultiplier.Value);
            if (radius <= 0f) return;
            Func<Vector3, float> probe = lateral =>
            {
                var s = HeatContact.Probe(probeSim, start + lateral, dir);
                return s.Found ? Vector3.Dot(s.Point - start, dir) : float.PositiveInfinity;
            };
            float centre = probe(Vector3.zero);
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(dir, u).normalized;
            int rays = Math.Clamp(ShellVolume.EdgeRays.Value, 4, 16);
            float best = float.PositiveInfinity;
            Vector3 bestOffset = Vector3.zero;
            for (int i = 0; i < rays; i++)
            {
                float a = i * (2f * Mathf.PI / rays);
                Vector3 offset = (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * radius;
                float d = probe(offset);
                if (d < best) { best = d; bestOffset = offset; }
            }
            float tolerance = Math.Max(0f, ShellVolume.DepthToleranceCalibres.Value) * calibre;
            if (!(best < float.PositiveInfinity && best + tolerance < centre)) return;

            var edge = EdgeContact.Evaluate(probe, dir, radius, best, calibre, kind, rng);
            EdgeContact.Clip clip = default;
            List<PenetratorInfo> clipFragments = null;
            if (edge.Outcome == EdgeContact.Kind.Glance)
            {
                float pen = AmmoKinds.IsRod(kind) ? PenSim.RodSpec(kind).PenetrationMm(speed) : GamePen.Mm(calibre, mass, speed, constant);
                clip = EdgeContact.MeasureClip(probeSim, start, dir, edge, radius, pen);
                edge.GlanceSpeedFactor = clip.SpeedFactor;
                clipFragments = EdgeContact.ClipFragments(clip, dir, speed * clip.SpeedFactor, rng);
                edge.ClipVolumeCm3 = clip.VolumeM3 * 1e6f;
                edge.ClipFragments = clipFragments.Count;
            }
            sb.Append(edge.Outcome == EdgeContact.Kind.None ? "Edge contact: caught on the rim.\n" : edge.Describe() + "\n");

            // The shell's centre line, drawn faintly so the user sees where the shot was aimed.
            float ghostLen = float.IsPositiveInfinity(centre) ? best + 2f : centre + 0.3f;
            tracks.Add(new Track { A = start, B = start + dir * ghostLen, T0 = 0f, Dur = 0f, Kind = Kind.Ghost });

            if (edge.Outcome == EdgeContact.Kind.Glance)
            {
                Vector3 contact = start + dir * best;
                float t = best / Math.Max(1f, speed);
                tracks.Add(new Track { A = start, B = contact, T0 = 0f, Dur = t, Kind = Kind.Shell, Head = true });
                tStart = t;
                simStart = contact + edge.GlanceShift;
                velocity = edge.GlanceDirection * (speed * edge.GlanceSpeedFactor);
                constant = EdgeContact.ScaleConstant(constant, edge.TumbleMultiplier);
                if (clipFragments != null && clipFragments.Count > 0)
                {
                    var fly = SimRules.As(SimRole.Fragment, penetrate);
                    float tClip = t + clip.LosM / Math.Max(1f, speed);
                    foreach (var f in clipFragments)
                    {
                        var fs = fly(f);
                        if (fs != null && fs.Hit) AddSim(fs, tClip, f.Position, f.Velocity.magnitude, false, Kind.Fragment, 1f, "clip fragment");
                        else MissTrack(f, tClip, Kind.Fragment);
                    }
                }
            }
            else
            {
                Vector3 line = edge.Outcome == EdgeContact.Kind.None ? bestOffset : edge.Offset;
                simStart = start + line;
                if (AmmoKinds.IsHeat(kind)) { heatAxis = true; heatOffset = line; }
                else constant = EdgeContact.ScaleConstant(constant, edge.PenetrationMultiplier);
            }
        }

        private static void Explosive(IPenetrationSimulation sim, Func<PenetratorInfo, IPenetrationSimulation> penetrate,
            Func<PenetratorInfo, IPenetrationSimulation> probeSim, Vector3 simStart, Vector3 velocity, float tStart, float mass, int kind,
            System.Random rng, StringBuilder sb, ushort constant)
        {
            var w = AmmoKinds.WarheadOf(kind) ?? Warhead.Aphe;
            var plan = ApheDetonation.Analyse(sim, velocity, velocity.magnitude, w);
            if (plan.Armed && plan.CutSegment >= 0)
            {
                SimInterop.CutAfterDetonation(sim, plan.PathFragments, plan.CutSegment);
                SimInterop.TrimForDisplay(sim, plan.PathFragments, plan.CutSegment, plan.CutFraction);
            }
            recordPlates = true;
            AddSim(sim, tStart, simStart, velocity.magnitude, true, Kind.Spall, 1f, "shell");
            recordPlates = false;
            if (!plan.Armed)
            {
                sb.Append($"{w.Label}: {plan.Note}.\n");
                sb.Append(Outcome(sim));
                return;
            }
            float tBurst = TimeAt(plan.Point, tStart);
            bool hasSlug = ApheDetonation.HasSlug(kind);
            float setFiller = PenSim.FillerKg(kind, w, mass, calibre);
            float slugKg = hasSlug ? mass * ApheDetonation.SlugFraction(setFiller >= 0f ? setFiller : w.FillerKg(mass, calibre), mass) : 0f;
            var fragments = ApheDetonation.Fragments(plan, mass, rng, out float fillerKg, out float burstSpeed, w, calibre, setFiller, slugKg);
            int hitCount = 0;
            foreach (var f in fragments)
            {
                var fs = ApheDetonation.TraceFragment(penetrate, f, w, out _);
                if (fs != null && fs.Hit) { hitCount++; AddSim(fs, tBurst, f.Position, f.Velocity.magnitude, false, Kind.Fragment, 1f, "fragment"); }
                else MissTrack(f, tBurst, Kind.Fragment);
            }
            string slugText = "";
            if (hasSlug && ApheDetonation.Slug(plan, mass, fillerKg, calibre, constant, out var slug))
            {
                var ss = SimRules.As(SimRole.Fragment, penetrate)(slug);
                bool slugHit = ss != null && ss.Hit;
                if (slugHit) AddSim(ss, tBurst, slug.Position, slug.Velocity.magnitude, false, Kind.Slug, 1f, "slug");
                else MissTrack(slug, tBurst, Kind.Slug);
                slugText = $" Slug {slug.Mass:0.##} kg at {plan.Speed:0} m/s{(slugHit ? "" : " (hit nothing)")}.";
            }
            sb.Append($"{w.Label} {plan.Note}; filler {fillerKg * 1000f:0} g, {fragments.Count} fragments ({hitCount} hit something).{slugText}\n");
            Blast(plan.Point, tBurst, w, fillerKg, probeSim, sb);
        }

        /// <summary>Rod ricochet: measures the face ahead and rolls Tate's rule; on a ricochet draws the approach and the bounce.</summary>
        private static bool RodBounce(Func<PenetratorInfo, IPenetrationSimulation> probeSim, Vector3 simStart, Vector3 velocity, float tStart,
            int kind, System.Random rng, StringBuilder sb)
        {
            float speed = velocity.magnitude;
            if (speed < 1f) return false;
            Vector3 flight = velocity / speed;
            var surface = HeatContact.Probe(probeSim, simStart, flight);
            if (!surface.Found) return false;
            var plate = HeatContact.Measure(probeSim, surface.Point - flight * 0.5f, flight);
            if (!plate.HasAngle) return false;
            var rod = AmmoKinds.IsRod(kind) ? PenSim.RodSpec(kind) : null;
            float calibre = rod != null ? rod.DiameterM : PenSim.T.CalibreMm / 1000f;
            float thickness = plate.NormalThicknessM;
            float chance = ShellRicochet.Chance(kind, plate.AngleDeg, calibre, thickness, plate.Material);
            bool ricochet = chance > 0f && rng.NextDouble() < chance;
            string on = $"{thickness * 1000f:0} mm {plate.Material?.Label ?? "armour"}";
            if (!ricochet)
            {
                sb.Append($"Struck {on} at {plate.AngleDeg:0.#} deg ({chance * 100f:0}% ricochet chance): bites.\n");
                return false;
            }
            Vector3 point = plate.Found ? plate.Point : surface.Point;
            float tHit = tStart + Vector3.Distance(simStart, point) / speed;
            tracks.Add(new Track { A = simStart, B = point, T0 = tStart, Dur = tHit - tStart, Kind = Kind.Shell, Head = true });
            Vector3 n = plate.Normal.normalized;
            if (Vector3.Dot(velocity, n) > 0f) n = -n;
            float into = Vector3.Dot(velocity, n);
            Vector3 bounced = velocity - n * into - n * into * Math.Clamp(rod != null ? RodConfig.RicochetBounce?.Value ?? 0.15f : ShellRicochet.Bounce?.Value ?? 0.3f, 0f, 1f);
            float len = 2f;
            tracks.Add(new Track { A = point + n * 0.02f, B = point + n * 0.02f + bounced.normalized * len, T0 = tHit,
                                   Dur = len / Math.Max(MinVisualSpeed.Value, bounced.magnitude), Kind = Kind.Bounce, Head = true });
            sb.Append($"Ricocheted off {on} at {plate.AngleDeg:0.#} deg ({chance * 100f:0}% chance).\n");
            return true;
        }

        private static void Heat(IPenetrationSimulation sim, Func<PenetratorInfo, IPenetrationSimulation> probeSim,
            Func<PenetratorInfo, IPenetrationSimulation> penetrate, Vector3 simStart, Vector3 velocity, float tStart,
            bool heatAxis, Vector3 heatOffset, System.Random rng, StringBuilder sb)
        {
            var surface = HeatContact.Find(sim);
            var path = HeatContact.Path(sim);
            if (surface.Found && surface.Segment >= 0)
            {
                SimInterop.CutAfterDetonation(sim, path, surface.Segment);
                SimInterop.TrimForDisplay(sim, path, surface.Segment, 0f);
            }
            AddSim(sim, tStart, simStart, velocity.magnitude, true, Kind.Spall, 1f, "shell");
            if (!surface.Found) { sb.Append("HEAT: the shell meets no armour.\n"); return; }

            Vector3 flight = velocity.normalized;
            Vector3 point = surface.Point;
            float tHit = TimeAt(surface.Point, tStart);
            if (heatAxis)
            {
                point -= heatOffset;
                sb.Append($"HEAT fuzed on the edge; the jet forms on the shell's axis, {heatOffset.magnitude * 1000f:0} mm away.\n");
            }
            else
            {
                var plate = HeatContact.Measure(probeSim, surface.Point - flight * 0.5f, flight);
                if (plate.Found) point = plate.Point;
                Vector3 normal = plate.HasAngle ? plate.Normal : -flight;
                float angle = plate.HasAngle ? plate.AngleDeg : 0f;
                float chance = plate.Material != null && plate.Material.NoRicochet ? 0f
                    : shotKind == AmmoKinds.HEATFS ? RodConfig.HeatFsRicochetChance(angle) : HeatConfig.RicochetChance(angle);
                bool ricochet = chance > 0f && rng.NextDouble() < chance;
                if (ricochet)
                {
                    Vector3 n = normal.normalized;
                    if (Vector3.Dot(velocity, n) > 0f) n = -n;
                    float into = Vector3.Dot(velocity, n);
                    Vector3 bounced = velocity - n * into - n * into * Math.Clamp(HeatConfig.RicochetRestitution.Value, 0f, 1f);
                    float len = 2f;
                    tracks.Add(new Track { A = point + n * 0.02f, B = point + n * 0.02f + bounced.normalized * len, T0 = tHit,
                                           Dur = len / Math.Max(MinVisualSpeed.Value, bounced.magnitude), Kind = Kind.Bounce, Head = true });
                    sb.Append($"HEAT ricocheted at {angle:0.#} deg ({chance * 100f:0}% chance): no burst.\n");
                    return;
                }
                sb.Append($"HEAT struck at {angle:0.#} deg ({(chance > 0f ? $"{chance * 100f:0}% ricochet chance" : "no ricochet")}).\n");
            }

            Vector3 burst = point - flight * 0.003f;
            // The blast follows the filler setting and the length; the jet the filler setting and its own size.
            var jet = HeatJet.Make(burst, flight, calibre, rng, PenSim.FillerRatio * PenSim.LengthOf(shotKind), shotKind == AmmoKinds.HEATFS,
                PenSim.JetCal(shotKind), PenSim.FillerRatio);
            float mult = Math.Max(0f, HeatConfig.JetModuleDamageMultiplier.Value);
            int hitCount = 0;
            foreach (var f in jet.Fragments)
            {
                var js = HeatJet.Trace(penetrate, f, out _);
                if (js != null && js.Hit)
                {
                    recordPlates = hitCount == 0;   // the lead jet makes the hole (the battle's one hole for the hit)
                    hitCount++;
                    AddSim(js, tHit, f.Position, f.Velocity.magnitude, false, Kind.Jet, mult, "jet");
                    recordPlates = false;
                }
                else MissTrack(f, tHit, Kind.Jet);
            }
            sb.Append($"Jet {jet.PenetrationMm:0} mm, {jet.Fragments.Count} jet fragments ({hitCount} hit something); filler {jet.FillerKg * 1000f:0} g.\n");
            Blast(burst, tHit, Warhead.Heat, jet.FillerKg, probeSim, sb);
        }

        private static void Blast(Vector3 point, float t0, Warhead w, float fillerKg, Func<PenetratorInfo, IPenetrationSimulation> probeSim, StringBuilder sb)
        {
            float power = w.Power(fillerKg), overpressure = w.OverpressureMm(fillerKg), radius = w.Radius(fillerKg);
            float mult = ApheConfig.BlastDamageMultiplier.Value;
            bursts.Add(new Burst { P = point, T0 = t0, Radius = radius, Filler = fillerKg });
            int reached = 0, shielded = 0;
            if (power > 0f && mult > 0f && radius > 0f)
            {
                foreach (var m in modules.Values)
                {
                    float d = Vector3.Distance(point, m.Centre);
                    if (d > radius) continue;
                    float damage = Math.Min(power, power / Math.Max(1e-4f, d * d)) * mult;
                    if (damage < 0.5f) continue;
                    float armour = ApheDetonation.ArmourBetween(probeSim, point, m.Centre);
                    if (armour > overpressure) { shielded++; continue; }
                    hits.Add(new Hit { T = t0 + d / Math.Max(1f, BlastFrontSpeed.Value), Id = m.Id, Damage = damage, Source = "blast" });
                    reached++;
                }
            }
            sb.Append($"Blast: radius {radius:0.0} m, overpressure {overpressure:0.0} mm; reached {reached} module(s), {shielded} shielded by armour.\n");
        }

        /// <summary>
        /// Adds every path segment of a simulation as a timed track and every object hit as a damage event.
        /// A segment starts when its parent reaches its spawn point (root segments: from the sim's origin).
        /// </summary>
        private static void AddSim(IPenetrationSimulation sim, float t0, Vector3 origin, float speed0, bool isShell, Kind spallKind, float damageMult, string source)
        {
            int n = sim.FragmentCount;
            var start = new Vector3[n];
            var times = new float[n];
            var speeds = new float[n];
            var valid = new bool[n];
            var inMat = new bool[n];
            float minSpeed = Math.Max(1f, MinVisualSpeed.Value);
            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                var flags = f.Flags;
                bool original = (flags & PenetrationFragmentFlag.OriginalPenetrator) != 0;
                Vector3 s = sim.SimToWorldSpacePoint(f.SpawnPoint);
                Vector3 d = sim.SimToWorldSpaceDirection(f.Direction);
                if (!float.IsFinite(s.x) || d.sqrMagnitude < 1e-10f) continue;
                d.Normalize();
                float travel = f.TravelDistance;
                float len = float.IsFinite(travel) ? travel : (original && isShell ? 1.5f : 0.6f);
                if (len > 50f) len = original && isShell ? 1.5f : 0.6f;
                float sp = Math.Max(minSpeed, f.Speed);
                int p = f.ParentIndex;
                float t = p >= 0 && p < i && valid[p]
                    ? times[p] + Vector3.Distance(start[p], s) / speeds[p]
                    : t0 + Vector3.Distance(origin, s) / Math.Max(minSpeed, speed0);
                start[i] = s; times[i] = t; speeds[i] = sp; valid[i] = true;
                inMat[i] = (flags & PenetrationFragmentFlag.InMaterial) != 0;
                // Penetration: a path that leaves armour into open space (the shell or a fragment came out).
                if (!inMat[i] && p >= 0 && p < i && valid[p] && inMat[p]) penTime = Math.Min(penTime, t);
                if (travel <= 0f && float.IsFinite(travel)) continue; // cut away (past a detonation)
                if ((flags & PenetrationFragmentFlag.InMaterial) != 0 && (flags & PenetrationFragmentFlag.Penetrated) != 0)
                    penTime = Math.Min(penTime, t + len / sp); // came out of the far side of this plate
                Kind kind = original
                    ? (isShell ? ((flags & PenetrationFragmentFlag.InMaterial) != 0 ? Kind.ShellArmour : Kind.Shell) : spallKind)
                    : Kind.Spall;
                float fm = 0f;
                try { fm = f.Mass; } catch { }
                tracks.Add(new Track { A = s, B = s + d * len, T0 = t, Dur = len / sp, Kind = kind, Head = original && isShell, Mass = fm });
                if (recordPlates && original && inMat[i])
                    plates.Add(new PlatePass { T = t, Entry = s, Dir = d, Penetrated = (flags & PenetrationFragmentFlag.Penetrated) != 0 });
            }
            foreach (var h in SimInterop.ReadHits(sim))
            {
                float t = h.Index < n && valid[h.Index] ? times[h.Index] : t0;
                foreach (int id in h.Ids)
                    hits.Add(new Hit { T = t, Id = id, Damage = h.Damage * damageMult, Source = source });
            }
        }

        private static void MissTrack(PenetratorInfo f, float t0, Kind kind)
        {
            float len = 0.6f;
            tracks.Add(new Track { A = f.Position, B = f.Position + f.Velocity.normalized * len, T0 = t0,
                                   Dur = len / Math.Max(MinVisualSpeed.Value, f.Velocity.magnitude), Kind = kind, Mass = f.Mass });
        }

        /// <summary>
        /// APFSDS: after it goes through more than 80 mm of armour (along its path) struck at more than 30
        /// degrees, the rod is drawn bent with its tip gone, from the moment it leaves that plate.
        /// </summary>
        private static void FindBend(Func<PenetratorInfo, IPenetrationSimulation> probeSim, StringBuilder sb)
        {
            foreach (var tr in tracks)
            {
                if (!tr.Head || tr.Kind != Kind.ShellArmour) continue;
                Vector3 path = tr.B - tr.A;
                float los = path.magnitude;
                if (los <= 0.08f) continue;
                Vector3 flight = path / los;
                float angle = 0f;
                Vector3 normal;
                try
                {
                    var plate = HeatContact.Measure(probeSim, tr.A - flight * 0.5f, flight);
                    if (!plate.HasAngle) continue;
                    angle = plate.AngleDeg;
                    normal = plate.Normal;
                }
                catch { continue; }
                if (angle <= 30f) continue;
                float exit = tr.T0 + tr.Dur;
                if (exit < bendTime)
                {
                    bendTime = exit;
                    // A long rod on an oblique plate turns away from the normal: the plate pushes the nose round
                    // towards its face, the body bows the other way.
                    Vector3 inward = Vector3.Dot(normal, flight) > 0f ? normal : -normal;
                    Vector3 side = -Vector3.ProjectOnPlane(inward, flight);
                    bendSide = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.up;
                    sb.Append($"The rod bent and lost its tip in {los * 1000f:0} mm of armour at {angle:0} deg.\n");
                }
            }
        }

        /// <summary>Which piece rides each path, a fallback mass, and a random number per path.</summary>
        private static void FinishTracks(float shellMass)
        {
            var rng = new System.Random(seed ^ 0x5bd1e995);
            foreach (var tr in tracks)
            {
                tr.Seed = rng.Next();
                tr.Piece = tr.Head ? Piece.Shell
                         : tr.Kind == Kind.Slug ? Piece.Slug
                         : tr.Kind == Kind.Spall || tr.Kind == Kind.Fragment ? Piece.Chunk
                         : Piece.None;
                if (!(tr.Mass > 0f) || !float.IsFinite(tr.Mass)) tr.Mass = tr.Head ? shellMass : 0.02f;
            }
        }

        private const int ModuleSounds = 4;

        /// <summary>
        /// Impact, ricochet, burst and module hit sounds at the replay times they happen. Penetrations and
        /// ricochets are sized by the gun's bore (APDS / APFSDS too: the gun's calibre, not the rod's), one
        /// size smaller through a plate much thinner than the bore; bursts by their filler; the first few
        /// modules damaged each get a module hit.
        /// </summary>
        private static void AddSounds()
        {
            float bore = penDiameter * 1000f;
            Track first = null;
            foreach (var tr in tracks)
            {
                if (tr.Head && tr.Kind == Kind.ShellArmour && (first == null || tr.T0 < first.T0)) first = tr;
                if (tr.Kind == Kind.Bounce) sounds.Add(new Sound { T = tr.T0, Bank = ShellSounds.Ricochet(bore), P = tr.A });
            }
            if (first != null)
            {
                float plateMm = Vector3.Distance(first.A, first.B) * 1000f; // line of sight through the first plate
                sounds.Add(new Sound { T = first.T0, P = first.A,
                    Bank = float.IsPositiveInfinity(penTime) ? ShellSounds.Bank.NonPenetration : ShellSounds.Penetration(bore, plateMm) });
            }
            foreach (var b in bursts) sounds.Add(new Sound { T = b.T0, Bank = ShellSounds.Explosion(b.Filler), P = b.P });
            var heard = new HashSet<int>();
            var byTime = new List<Hit>(hits);
            byTime.Sort((x, y) => x.T.CompareTo(y.T));
            foreach (var h in byTime)
            {
                if (heard.Count >= ModuleSounds) break;
                if (h.Damage <= 0f || !modules.TryGetValue(h.Id, out var m) || !heard.Add(h.Id)) continue;
                sounds.Add(new Sound { T = h.T, Bank = ShellSounds.Bank.ModuleHit, P = m.Centre });
            }
            sounds.Sort((x, y) => x.T.CompareTo(y.T));
        }

        /// <summary>Every frame while the replay runs: plays the sounds the replay has just passed (again after a restart).</summary>
        private static void PlaySounds(float t)
        {
            if (t < soundClock) soundClock = -1f; // the replay started over
            foreach (var s in sounds)
                if (s.T > soundClock && s.T <= t) ShellSounds.PlayReplay(s.Bank, s.P);
            soundClock = t;
        }

        /// <summary>When the shell reaches a point on its own path.</summary>
        private static float TimeAt(Vector3 point, float fallback)
        {
            float best = float.PositiveInfinity, time = fallback;
            foreach (var t in tracks)
            {
                if (!t.Head) continue;
                Vector3 ab = t.B - t.A;
                float l2 = ab.sqrMagnitude;
                float f = l2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(point - t.A, ab) / l2) : 0f;
                float d = Vector3.Distance(point, t.A + ab * f);
                if (d < best) { best = d; time = t.T0 + t.Dur * f; }
            }
            return time;
        }

        private static string Outcome(IPenetrationSimulation sim)
        {
            var path = HeatContact.Path(sim);
            if (path.Count == 0) return "";
            var last = SimInterop.GetFragment(sim, path[path.Count - 1]);
            if (last == null) return "";
            var flags = last.Flags;
            if ((flags & PenetrationFragmentFlag.Bounced) != 0) return "The shell bounced off.\n";
            bool inMaterial = (flags & PenetrationFragmentFlag.InMaterial) != 0 && (flags & PenetrationFragmentFlag.Penetrated) == 0;
            if (inMaterial || last.Speed < 1f) return "The shell stopped in the armour.\n";
            return (flags & PenetrationFragmentFlag.ModelExit) != 0 ? "The shell went through and left the vehicle.\n" : "";
        }

        // =====================================================================================
        // Modules
        // =====================================================================================

        private static void BuildModules(ArmourOverlayPointerOperator op, IReadOnlyCompoundStructure structure)
        {
            modules.Clear();
            ResetEra();
            eraTiles.Clear();
            try
            {
                var vehicle = op.structure?.TryCast<Vehicle>();
                vehicleRoot = vehicle != null ? vehicle.transform : null;
                if (vehicle == null) { Plugin.Verb("Penetration replay: designer vehicle not found; modules are not shown."); return; }
                foreach (var c in vehicle.GetComponentsInChildren<VehicleComponent>(true))
                {
                    if (c == null) continue;
                    string type = c.GetIl2CppType().Name;
                    bool track = type == "TrackAssembly"; // health set per vehicle: shown as raw damage, only when hit
                    if (!track && !ModuleHealth.IsModuleType(type)) continue;
                    int id = c.VUID.Value; // the damage model's object id = the battle health id
                    if (modules.ContainsKey(id)) continue;
                    if (ModuleOverhaulLink.IsEraTile(c)) { eraTiles[id] = c; continue; }   // set off in the replay, not a damaged module
                    var vt = c.VehicleTransform;
                    if (vt == null) continue;
                    var tr = vt.transform;
                    var bounds = c.LocalBounds;
                    string name;
                    var seat = c.TryCast<Sprocket.Vehicles.CrewSystems.CrewSeat>();
                    try { name = seat != null ? CrewRoles.Name(seat) : ModuleOverhaulLink.NameOf(c, type); } catch { name = ShellFeed.Pretty(type); }
                    float max = 0f;
                    bool known = !track && ModuleHealth.TryGet(type, out max);
                    modules[id] = new Module
                    {
                        Id = id, Name = name, Max = max, Known = known,
                        Centre = tr.TransformPoint(bounds.center),
                        Rotation = tr.rotation,
                        Size = Vector3.Scale(bounds.size, tr.lossyScale),
                    };
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration replay: module list failed: {e.Message}"); }
        }

        private static string ModuleSummary()
        {
            var parts = new List<(float, string)>();
            int unmatched = 0;
            var unmatchedIds = new HashSet<int>();
            foreach (var h in hits) if (!modules.ContainsKey(h.Id)) unmatchedIds.Add(h.Id);
            unmatched = unmatchedIds.Count;
            foreach (var m in modules.Values)
            {
                if (m.Total < 0.05f) continue;
                string state = m.Known
                    ? (m.Total >= m.Max ? $"{m.Max:0}/{m.Max:0} DESTROYED" : $"{m.Total:0}/{m.Max:0}")
                    : $"{m.Total:0} damage";
                string extra = m.Known && m.Total >= m.Max && m.Name.Contains("Ammo") ? " (may detonate)" : "";
                parts.Add((m.Known ? m.Total / Math.Max(1f, m.Max) : 0f, $"{m.Name}: {state}{extra}"));
            }
            parts.Sort((a, b) => b.Item1.CompareTo(a.Item1));
            var sb = new StringBuilder();
            if (parts.Count == 0) sb.Append("No module damaged.");
            else
            {
                sb.Append("Damage: ");
                for (int i = 0; i < parts.Count; i++) sb.Append(i == 0 ? "" : "; ").Append(parts[i].Item2);
            }
            if (unmatched > 0) Plugin.Verb($"Penetration replay: {unmatched} damaged object id(s) not matched to a designer module: {string.Join(", ", unmatchedIds)}.");
            return sb.ToString();
        }

        // =====================================================================================
        // Drawing
        // =====================================================================================

        // Tracers at 75% opacity where they are newest, fading out behind the piece.
        private const float TracerOpacity = 0.75f;
        private static readonly Color TracerColour = new Color(0.62f, 0.63f, 0.64f, 1f);
        private static readonly Color JetYoung = new Color(1f, 0.08f, 0.04f, 1f);
        private static readonly Color JetOld = new Color(1f, 0.55f, 0.08f, 1f);
        private static readonly Color GhostColour = new Color(0.8f, 0.8f, 0.8f, 0.3f);
        /// <summary>How long (real seconds) a tracer and a jet take to fade.</summary>
        private const float TracerSeconds = 0.35f, JetSeconds = 0.6f;
        /// <summary>Drawn spin of rifled rounds, turns per real second (slow enough to see).</summary>
        private const float ShellSpinRps = 0.75f;
        private const float SteelDensity = 7850f;
        /// <summary>Chunk size limits (largest extent, m): mass sets the size between these.</summary>
        private const float ChunkMin = 0.012f, ChunkMax = 0.06f;
        private const int TrailSteps = 6;

        /// <summary>
        /// The part of a path covered in the last <paramref name="window"/> of replay time, drawn in steps whose
        /// opacity falls with age (and colour runs young to old); after <paramref name="hold"/> of the window
        /// the colour has fully aged and the rest fades out.
        /// </summary>
        private static void Trail(IDrawer drawer, IEdgeDrawer edges, Track tr, float t, float window, Color young, Color old, float hold, float width)
        {
            if (window <= 0f) return;
            float head = Math.Min(t, tr.T0 + tr.Dur), tail = Math.Max(tr.T0, t - window);
            if (head <= tail) return;
            Vector3 ab = tr.B - tr.A;
            Vector3 At(float time) => tr.A + ab * Mathf.Clamp01((time - tr.T0) / tr.Dur);
            for (int i = 0; i < TrailSteps; i++)
            {
                float t0 = tail + (head - tail) * i / TrailSteps, t1 = tail + (head - tail) * (i + 1) / TrailSteps;
                float age = Mathf.Clamp01((t - 0.5f * (t0 + t1)) / window);
                Color c = hold > 0f ? Color.Lerp(young, old, Mathf.Clamp01(age / hold)) : young;
                float fade = hold > 0f ? (age <= hold ? 1f : 1f - (age - hold) / (1f - hold)) : 1f - age;
                c.a = TracerOpacity * Mathf.Clamp01(fade);
                if (c.a <= 0.01f) continue;
                Vector3 a = At(t0), b = At(t1);
                if ((b - a).sqrMagnitude < 1e-12f) continue;
                drawer.Colour = c;
                edges.DrawEdge(a, b, width, false, null);
            }
        }

        /// <summary>A shell-type model with its nose at <paramref name="nose"/>, flying along <paramref name="dir"/>, rolled by <paramref name="turns"/>.</summary>
        private static bool ShowShell(string key, float scale, Vector3 nose, Vector3 dir, float turns, int seed)
        {
            var art = ReplayPieces.Art(key);
            if (art == null) return false;
            float roll = turns * 360f + (seed & 0xff) * (360f / 256f);
            var rot = Quaternion.LookRotation(dir) * Quaternion.AngleAxis(roll, Vector3.forward);
            return ReplayPieces.Place(art, nose, rot, scale, new Vector3(0f, 0f, art.MaxZ));
        }

        /// <summary>The bent rod, nose at <paramref name="nose"/>, rolled so its nose turns away from the normal of the plate it bent in (model up = bendSide).</summary>
        private static bool ShowBent(float scale, Vector3 nose, Vector3 dir)
        {
            var art = ReplayPieces.Art(ReplayPieces.BentKey());
            if (art == null) return false;
            Vector3 up = Vector3.ProjectOnPlane(bendSide, dir);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.up, dir);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.right, dir);
            return ReplayPieces.Place(art, nose, Quaternion.LookRotation(dir, up.normalized), scale, new Vector3(0f, 0f, art.MaxZ));
        }

        /// <summary>Chunk model and its size (largest extent, m) for a piece of steel of this mass.</summary>
        private static float ChunkSize(float massKg, out MissileArt.Art art, int seed)
        {
            art = ReplayPieces.Art("fragment-" + ((seed >> 3) & 3));
            if (art == null || art.Volume <= 1e-6f || art.Size <= 1e-6f) return Mathf.Clamp(Mathf.Pow(Math.Max(1e-5f, massKg) / SteelDensity, 1f / 3f), ChunkMin, ChunkMax);
            float unit = Mathf.Pow(Math.Max(1e-5f, massKg) / (SteelDensity * art.Volume), 1f / 3f); // metres per model unit
            return Mathf.Clamp(unit * art.Size, ChunkMin, ChunkMax);
        }

        /// <summary>A chunk centred on <paramref name="at"/>, tumbling about a random axis.</summary>
        private static void ShowChunk(MissileArt.Art art, float size, Vector3 at, float realTime, int seed)
        {
            var r = new System.Random(seed);
            var axis = new Vector3((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f);
            if (axis.sqrMagnitude < 1e-4f) axis = Vector3.up;
            var start = Quaternion.Euler((float)r.NextDouble() * 360f, (float)r.NextDouble() * 360f, (float)r.NextDouble() * 360f);
            float rps = 0.6f + (float)r.NextDouble() * 1.6f;
            var rot = Quaternion.AngleAxis(realTime * rps * 360f, axis.normalized) * start;
            ReplayPieces.Place(art, at, rot, size / art.Size, art.Centre);
        }
        private static bool labelsFailed;

        internal static void Draw(IGizmoDrawer gizmos)
        {
            if (!Active) return;
            float t = Elapsed();
            var drawer = new IDrawer(gizmos.Pointer);
            var edges = new IEdgeDrawer(gizmos.Pointer);
            var prims = new IPrimitiveDrawer(gizmos.Pointer);
            drawer.Matrix = Matrix4x4.identity;

            // Pieces ride the heads of their paths while they move: the shell (bent rod after a hard oblique
            // plate), the APHE slug, steel chunks for spall and fragments. Behind each runs a fading grey
            // tracer; HEAT jets stay rays, red ageing to orange, then fading out.
            float realSpin = Time.unscaledTime - startReal;
            float slow = Slow();
            float tracerWindow = TracerSeconds / slow, jetWindow = JetSeconds / slow;
            string shellKey = ReplayPieces.ShellKey(shotKind);
            float shellScale = ReplayPieces.UnitScale(shotKind, calibre);
            bool shellDrawn = false;
            ReplayPieces.Begin();

            foreach (var tr in tracks)
            {
                Vector3 ab = tr.B - tr.A;
                if (tr.Kind == Kind.Ghost)
                {
                    drawer.Colour = GhostColour;
                    if (ab.sqrMagnitude > 1e-10f) edges.DrawEdge(tr.A, tr.B, 0.004f, false, null);
                    continue;
                }
                if (tr.Dur <= 0f || t < tr.T0 || ab.sqrMagnitude < 1e-10f) continue;
                float end = tr.T0 + tr.Dur;
                if (tr.Kind == Kind.Jet)
                {
                    Trail(drawer, edges, tr, t, jetWindow, JetYoung, JetOld, 0.5f, 0.02f);
                    continue;
                }
                if (t > end + tracerWindow) continue;
                float f = Mathf.Clamp01((t - tr.T0) / tr.Dur);
                Vector3 b = tr.A + ab * f;
                Vector3 dir = ab.normalized;
                bool moving = f < 1f;

                float tracerWidth = 0.012f;
                switch (tr.Piece)
                {
                    case Piece.Shell:
                        tracerWidth = Math.Max(0.005f, calibre * 0.4f);
                        if (moving && !shellDrawn)
                        {
                            shellDrawn = true;
                            bool bent = shotKind == AmmoKinds.APFSDS && tr.T0 >= bendTime - 1e-6f;
                            float spin = ReplayPieces.Spins(shotKind) ? realSpin * ShellSpinRps : 0f;
                            bool shown = bent ? ShowBent(shellScale, b, dir) : ShowShell(shellKey, shellScale, b, dir, spin, tr.Seed);
                            if (!shown && bent) shown = ShowShell(shellKey, shellScale, b, dir, spin, tr.Seed);
                            if (!shown)
                            {
                                // No art: the game's rack projectile, else the plain gizmo model.
                                var model = ShellModels.For(shotKind, calibre);
                                if (model != null && !ReplayShellObject.Show(shotKind, calibre, model.Length, b, dir) && model.Parts.Count > 0)
                                    DrawModel(gizmos, drawer, model, b, dir);
                            }
                        }
                        break;
                    case Piece.Slug:
                        tracerWidth = Math.Max(0.005f, calibre * 0.4f);
                        if (moving) ShowShell("shell-aphe-slug", calibre, b, dir, realSpin * ShellSpinRps * 0.6f, tr.Seed);
                        break;
                    case Piece.Chunk:
                        float size = ChunkSize(tr.Mass, out var art, tr.Seed);
                        tracerWidth = Mathf.Clamp(size * 0.45f, 0.004f, 0.02f);
                        if (moving && art != null) ShowChunk(art, size, b, realSpin, tr.Seed);
                        break;
                }
                Trail(drawer, edges, tr, t, tracerWindow, TracerColour, TracerColour, 0f, tracerWidth);
            }
            ReplayPieces.End();

            // Blasts: solid red at 25% opacity, growing to full size, removed 0.1 s (real time) after.
            float hold = 0.1f / Slow();
            foreach (var bu in bursts)
            {
                if (t < bu.T0) continue;
                float grow = bu.Radius / Math.Max(1f, BlastFrontSpeed.Value);
                if (t > bu.T0 + grow + hold) continue;
                float r = Math.Min(bu.Radius, (t - bu.T0) * Math.Max(1f, BlastFrontSpeed.Value));
                drawer.Colour = new Color(1f, 0f, 0f, 0.25f);
                if (!solidFailed)
                {
                    try { prims.DrawSphere(bu.P, Math.Max(0.02f, r), null); }
                    catch (Exception e) { solidFailed = true; Plugin.Logger.LogWarning($"Penetration replay: solid blast sphere unavailable ({e.Message}); drawing it as a wire sphere."); }
                }
                if (solidFailed) prims.DrawWireSphere(bu.P, Math.Max(0.02f, r), false, 32);
            }

            // Modules render normally until something damages them; then they are covered by a
            // translucent box in the colour of their remaining health.
            var taken = new Dictionary<int, float>();
            foreach (var h in hits)
                if (h.T <= t) taken[h.Id] = (taken.TryGetValue(h.Id, out float v) ? v : 0f) + h.Damage;
            IGUIDrawer gui = labelsFailed ? null : new IGUIDrawer(gizmos.Pointer);
            foreach (var m in modules.Values)
            {
                taken.TryGetValue(m.Id, out float dmg);
                if (dmg <= 0.05f) continue;
                float frac = m.Known ? Mathf.Clamp01(dmg / Math.Max(1f, m.Max)) : 0.5f;
                bool destroyed = m.Known && dmg >= m.Max;
                Color c = ModuleColour(frac, destroyed, true);
                // Destroyed: a near-black, almost solid box with a red outline.
                drawer.Colour = destroyed ? new Color(0.04f, 0.04f, 0.04f, 0.92f) : new Color(c.r, c.g, c.b, 0.55f);
                if (!cubeFailed)
                {
                    try { prims.DrawCube(m.Centre, m.Rotation, m.Size * 1.02f, null); }
                    catch (Exception e) { cubeFailed = true; Plugin.Logger.LogWarning($"Penetration replay: solid module boxes unavailable ({e.Message})."); }
                }
                drawer.Colour = destroyed ? new Color(1f, 0.08f, 0.05f, 1f) : c;
                prims.DrawWireCube(m.Centre, m.Rotation, m.Size * (destroyed ? 1.04f : 1.02f), false);
                if (gui != null)
                {
                    string text = m.Known
                        ? (dmg >= m.Max ? $"{m.Name}: destroyed" : $"{m.Name}: -{dmg:0} ({m.Max - dmg:0}/{m.Max:0})")
                        : $"{m.Name}: -{dmg:0}";
                    try { gui.DrawScreenText(m.Centre, text, 14f, GUIDrawOptions.None); }
                    catch (Exception e) { labelsFailed = true; gui = null; Plugin.Verb($"Penetration replay: module labels unavailable: {e.Message}"); }
                }
            }
            gizmos.ResetOptions();
        }

        private static bool solidFailed, modelFailed, cubeFailed;

        /// <summary>The shell model at the head of its path, nose forward (gizmo meshes: tinted by Colour).</summary>
        private static void DrawModel(IGizmoDrawer gizmos, IDrawer drawer, ShellModels.Model model, Vector3 nose, Vector3 flight)
        {
            if (modelFailed || flight.sqrMagnitude < 1e-10f) return;
            try
            {
                var meshes = new IMeshDrawer(gizmos.Pointer);
                Quaternion rotation = Quaternion.LookRotation(flight.normalized);
                foreach (var (mesh, colour) in model.Parts)
                {
                    drawer.Colour = colour;
                    meshes.DrawMesh(mesh, nose, ref rotation, null);
                }
            }
            catch (Exception e)
            {
                modelFailed = true;
                Plugin.Logger.LogWarning($"Penetration replay: shell model unavailable ({e.Message}).");
            }
        }

        private static Color ModuleColour(float frac, bool destroyed, bool hit)
        {
            if (destroyed) return new Color(0.05f, 0.05f, 0.05f, 1f);
            if (!hit) return new Color(0.2f, 0.9f, 0.35f, 0.45f);
            return frac < 0.5f
                ? Color.Lerp(new Color(0.2f, 0.9f, 0.35f, 1f), new Color(1f, 0.9f, 0.1f, 1f), frac * 2f)
                : Color.Lerp(new Color(1f, 0.9f, 0.1f, 1f), new Color(0.95f, 0.1f, 0.05f, 1f), (frac - 0.5f) * 2f);
        }
    }
}
