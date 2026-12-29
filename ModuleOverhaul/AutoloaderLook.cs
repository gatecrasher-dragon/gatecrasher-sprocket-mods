using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Validation;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Radios;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons.Cannons;
using UnityEngine;
using UnityEngine.Rendering;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using Rules = ModuleOverhaul.Models.AutoloaderRules;

namespace ModuleOverhaul
{
    /// <summary>
    /// Autoloader carousels: finds the gun on the part's own turret, measures its breech and the turret ring, checks the
    /// layout (AutoloaderRules), and draws the mechanism built to fit (a new bake when the round, radius or lift height
    /// changes). The result also feeds the designer's validation and the part panel.
    /// </summary>
    internal static class AutoloaderLook
    {
        internal enum Extra { None, NotOnTurret, NotCentred, NoGun, NoRound, NoBagCharge }

        internal sealed class Entry
        {
            public Radio Radio;
            public Parts.Def Def;
            public IVehicleBoxCollider[] Boxes;
            public GameObject Look;
            public AutoloaderRig Rig;
            // Animation: carousel angle (turn from, to, seconds), the cycle's seat, the seat being drawn as moving, the
            // cycle's wait for the last return and its speed, and when the last round was rammed.
            public float Phi, PhiFrom, PhiTo, TurnTime = 1f, Wait, CycSpeed = 1f, RamClock = -1f;
            public int CycleSeat = -1, AnimSeat = -1, CycleType = -1;
            // Rounds drawn: per seat (type shown, projectile, charge), the cycle's riding pieces, the designer's spread.
            public int[] ShownType; public GameObject[] SeatProj, SeatCharge;
            public GameObject RideProj, RideCharge;
            public int[] DesignSeats; public string DesignKey;
            public string Key, Pending;
            public float PendingSince, NextCheck;
            public Func<Models.StereoModel.Mesh> PendingBuild;
            public AL.Variant PendingV; public AL.Round PendingRound; public float PendingRadius, PendingLift;
            // Last evaluation
            public Extra Problem;
            public Vector3 FrameO, FrameS, FrameU, FrameZ; public System.Numerics.Vector3 BreechAt; // the check's frame, for the overlay
            public Cannon Cannon;
            public List<Cannon> Guns = new();   // the turret's cannons an autoloader may link to
            public AL.Round Round;
            public Rules.Result Result;
            public float Radius, Yaw;
            public float LastWidth;      // the carousel's width (x = z) last seen, to tell which handle the player dragged
            public float NextFit;       // next basket fit
            public bool Unlinked;        // in battle and not linked to its gun (said once)
            public string PanelSig;      // what the panel last showed: redrawn when it changes
            public bool NoFcs;           // no fire control system on the vehicle: it links, but will not run
            public bool SeatWarned;
            public float StillSince = -1f, NextPose;   // since when the vehicle has been still (back in the designer); pose log
            // Battle
            public bool Frozen;
            public ModuleInfo Module;
            public AmmoOverhaul.AutoloaderFeed Feed;
            public int[] Seats;          // ammo type per seat, -1 empty
            public int Station;          // seat index at the loading station
            public float ReadyAt;        // the mechanism is back down and ready for the next cycle
            public Transform Breech;
            public string LastNote;
            public string Clip;   // armour inside the mechanism's working space (what and where), or null
        }

        private const int Size = 1024;
        private const float CheckEvery = 0.25f, Settle = 0.4f;
        private static readonly Dictionary<IntPtr, Entry> entries = new();

        internal static bool Has(Parts.Def def) => def != null && def.Kind == ModuleKind.Autoloader;

        internal static IEnumerable<Entry> All => entries.Values;

        internal static Entry Of(Radio radio) => radio != null && entries.TryGetValue(radio.Pointer, out var e) ? e : null;

        internal static void Track(Radio radio, Parts.Def def, List<IVehicleBoxCollider> boxes)
        {
            if (radio == null || !Has(def)) return;
            if (entries.TryGetValue(radio.Pointer, out var old)) old.Rig?.Destroy();
            entries[radio.Pointer] = new Entry { Radio = radio, Def = def, Boxes = boxes?.ToArray() };
        }

        internal static void Tick()
        {
            if (entries.Count == 0) return;
            List<IntPtr> drop = null;
            foreach (var kv in entries)
            {
                var e = kv.Value;
                if (e.Radio == null || !e.Radio)
                {
                    (drop ??= new()).Add(kv.Key);
                    e.Rig?.Destroy();
                    continue;
                }
                try { Update(e); }
                catch (Exception ex)
                {
                    (drop ??= new()).Add(kv.Key);
                    Plugin.Logger.LogError($"Autoloader look failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            var now = Parts.Of(e.Radio);   // the Model dropdown swaps T-72 / T-64
            bool switched = now != null && now != e.Def && Has(now);
            if (switched) { e.Def = now; e.NextCheck = 0f; }
            // Back in the designer (the model switched, or the vehicle is no longer a battle vehicle): editable again.
            if (e.Frozen && (switched || !Registry.ByComponent.ContainsKey(e.Radio.Pointer) || BackInDesigner(ref e.StillSince, e.Radio))) Unfreeze(e);
            if (e.Rig != null && Time.unscaledTime >= e.NextPose) { e.NextPose = Time.unscaledTime + (e.Frozen ? 3f : 10f); LogPose(e); }
            float t = Time.unscaledTime;
            if (!e.Frozen) KeepRound(e);
            if (e.Frozen) Battle(e);
            else if (t >= e.NextCheck)
            {
                e.NextCheck = t + CheckEvery;
                Evaluate(e);
                string sig = $"{e.Problem}|{(e.Cannon != null ? e.Cannon.Pointer : IntPtr.Zero)}|{e.Result?.Rounds}|{(e.Result != null ? string.Join(",", e.Result.Issues) : "")}|{e.Clip}|{e.NoFcs}|{e.Radius:0.00}|{e.Round.Cal:0.000}|{e.Result?.Roof:0.00}|{e.Result?.Rear:0.00}|{string.Join(",", e.Cannon != null ? AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon) : Array.Empty<int>())}";
                if (sig != e.PanelSig && !MouseHeld()) {   // never mid-drag: the redraw would drop the slider
                    e.PanelSig = sig; AutoloaderPanelPatch.Redraw(e); }
                WantModel(e, t);
                // In battle the layout is fixed at spawn (the gun is at its designed elevation then).
                if (Registry.ByComponent.TryGetValue(e.Radio.Pointer, out var mod))
                {
                    if (!Live(e.Radio)) { }   // the designer's vehicle: never linked there
                    else if (e.Result != null && e.Result.Valid) Attach(e, mod);
                    else if (!e.Unlinked)
                    {
                        // In battle with a layout it cannot work in: the gun is left to the crew.
                        e.Unlinked = true;
                        string why = string.Join(", ", Issues(e));
                        Plugin.Logger.LogWarning($"Autoloader: not linked to the gun ({why}).");
                        if (mod.Vehicle != null && mod.Vehicle == Repair.PlayerVehicle()) Repair.Say($"Autoloader not linked: {why}.");
                    }
                }
            }
            // Switch to a new build only once its parameters have held still (the player may still be resizing).
            if (e.Pending != null && e.Pending != e.Key && t - e.PendingSince >= Settle)
            {
                var baked = BakedLook.Get(e.Pending, e.PendingBuild, Models.Bake.Autoloader, Size);
                if (baked != null)
                {
                    var mat = BakedLook.Unpainted(e.Pending, baked);
                    Renderer src = null;
                    var grp = ModelLook.Group(e.Radio);
                    if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
                    e.Rig?.Destroy();
                    e.Rig = AutoloaderRig.Build(e.PendingV, e.PendingRound, e.PendingRadius, e.PendingLift, baked.Maps.UV, mat, e.Radio.transform,
                        src != null ? src.gameObject.layer : e.Radio.gameObject.layer, src != null ? src.renderingLayerMask : 1u);
                    e.Rig.SwingStart = e.Result?.SwingStart ?? 0f; e.Rig.SwingTime = e.Result?.SwingTime ?? 0.5f;
                    e.Look = e.Rig.Root;
                    e.AnimSeat = -1;
                    e.ShownType = null; e.RideProj = e.RideCharge = null;
                    e.Key = e.Pending;
                    Plugin.Logger.LogInfo($"{e.Key}: model built as {e.Rig.Renderers.Count} moving parts on part #{e.Radio.Pointer.ToInt64():X} '{e.Radio.transform.root.name}' at {e.Radio.transform.position} ({(e.Frozen ? "battle" : "designer")}), {entries.Count} carousel(s) tracked.");
                }
            }
            // Shown only while the part is (the look is not under it any more).
            bool partShown = e.Radio.gameObject.activeInHierarchy;
            if (e.Rig?.Root != null && e.Rig.Root.activeSelf != partShown) e.Rig.Root.SetActive(partShown);
            if (e.Look != null)
            {
                if (e.Result != null) e.Rig.Gap = Mathf.Max(0f, e.Rig.Info.BreechZ - e.Result.BreechZ);
                BakedLook.PlaceLook(e.Look.transform, e.Radio);
                BakedLook.Anchor(e.Radio, out _, out var rot, out _);
                e.Look.transform.rotation = Quaternion.AngleAxis(e.Yaw, rot * Vector3.up) * e.Look.transform.rotation;
                // The rig and the rounds drawn in it (spawned on the rig's layer) follow the part's highlight.
                if (!e.Frozen) foreach (var r in e.Look.GetComponentsInChildren<Renderer>(true)) BakedLook.SyncHighlight(r, e.Radio);
                else foreach (var r in e.Rig.Renderers) BakedLook.SyncHighlight(r, e.Radio);
                Animate(e);
                ModelLook.HidePlaceholder(e.Radio);
            }
        }

        /// <summary>The innermost turret ring whose turning part carries this transform, or null (on the hull).</summary>
        internal static TraverseMotor RingOf(Transform part, TraverseMotor[] motors)
        {
            TraverseMotor ring = null;
            if (part == null || motors == null) return null;
            foreach (var m in motors)
            {
                var ct = m?.ControlledTransform;
                if (ct == null || !part.IsChildOf(ct.transform)) continue;
                if (ring == null || ct.transform.IsChildOf(ring.ControlledTransform.transform)) ring = m;   // deeper = nested turret
            }
            return ring;
        }

        private static readonly Vector3 RadioSize = new(0.317f, 0.178f, 0.206f);

        /// <summary>The breech's rear face, where the round goes in: its transform is the front, where the barrel joins.</summary>
        internal static Vector3 BreechFace(CannonBreech br)
        {
            var t = br.transform;
            float depth = 0f;
            try { depth = br.breechSize.z; } catch { }
            return t.TransformPoint(new Vector3(0f, 0f, -Mathf.Max(0f, depth)));
        }

        /// <summary>The carousel's width: while width and depth differ (a handle is being dragged), the one that moved.</summary>
        private static float Width(Entry e)
        {
            var w = Era.WorldSize(e.Radio);
            float wx = Mathf.Abs(w.x), wz = Mathf.Abs(w.z);
            if (Mathf.Abs(wx - wz) < 0.001f || e.LastWidth <= 0f) return Mathf.Min(wx, wz);
            return Mathf.Abs(wx - e.LastWidth) >= Mathf.Abs(wz - e.LastWidth) ? wx : wz;
        }

        /// <summary>
        /// A carousel is never resized by hand: in the designer it takes its basket's width by itself (BasketWidth).
        /// </summary>
        private static void KeepRound(Entry e)
        {
            try
            {
                float now = Time.unscaledTime;
                if (now < e.NextFit || MouseHeld() || Live(e.Radio)) return;
                e.NextFit = now + CheckEvery;
                var vt = e.Radio.VehicleTransform;
                if (vt == null) return;
                float w = BasketWidth(e);
                if (w <= 0f) return;   // no turret under or over it: left as it is (it is invalid there anyway)
                w = Mathf.Clamp(w, e.Def.MinSize.x, e.Def.MaxSize.x);
                // The handles do nothing: the size is the basket's.
                var want = new Vector3(w / RadioSize.x, Parts.AutoloaderSizeY / RadioSize.y, w / RadioSize.z);
                if ((vt.minScale - want).sqrMagnitude > 1e-8f) vt.minScale = want;
                if ((vt.maxScale - want).sqrMagnitude > 1e-8f) vt.maxScale = want;
                var s = vt.Scale;
                e.LastWidth = w;
                if (Mathf.Abs(Mathf.Abs(s.x) - want.x) < 1e-4f && Mathf.Abs(Mathf.Abs(s.z) - want.z) < 1e-4f && Mathf.Abs(Mathf.Abs(s.y) - want.y) < 1e-4f) return;
                vt.Scale = new Vector3(Mathf.Sign(s.x) * want.x, Mathf.Sign(s.y) * want.y, Mathf.Sign(s.z) * want.z);
                vt.ReclampScale();
                e.NextCheck = 0f;
                Plugin.Logger.LogInfo($"Autoloader: carousel sized to its basket, {w:0.00} m.");
            }
            catch (Exception ex) { Plugin.Logger.LogWarning($"Autoloader: basket fit failed ({ex.Message})."); }
        }

        /// <summary>
        /// The width a carousel takes by itself: its turret's basket floor (the ring where there is no basket), made smaller
        /// only as far as its lift needs to reach the breech. 0 when it is on no turret's axis.
        /// </summary>
        private static float BasketWidth(Entry e)
        {
            var root = e.Radio.transform.root;
            var motors = root.GetComponentsInChildren<TraverseMotor>(true);
            BakedLook.Anchor(e.Radio, out var origin, out var rot, out _);
            var up = rot * Vector3.up;
            var ring = RingOf(e.Radio.transform, motors);
            if (ring == null)
            {
                // On the hull: the turret whose ring is above it.
                float bestOff = float.MaxValue;
                foreach (var m in motors)
                {
                    var ct = m?.ControlledTransform;
                    if (ct == null) continue;
                    var d = ct.transform.position - origin;
                    if (Vector3.Dot(d, up) <= 0f) continue;
                    float off = (d - Vector3.Dot(d, up) * up).magnitude, rr = 0f;
                    try { rr = m.RingRadius; } catch { }
                    if (off < bestOff && (rr <= 0f || off < rr)) { bestOff = off; ring = m; }
                }
                if (ring == null) return 0f;
            }
            TurretRing turretRing = null;
            foreach (var tr in root.GetComponentsInChildren<TurretRing>(true))
            {
                var m = tr?.motor;
                if (m != null && m.Pointer == ring.Pointer) { turretRing = tr; break; }
            }
            float width = 0f;
            if (turretRing != null) AutoloaderPlace.Floor(turretRing, out _, out _, out width);
            if (width <= 0f) try { width = ring.RingRadius * 2f; } catch { }
            if (width <= 0f) return 0f;
            width = Mathf.Clamp(width, e.Def.MinSize.x, e.Def.MaxSize.x);
            float fit = FitRadius(e.Def.Al, ring, origin, up, width * 0.5f, out _);
            return fit > 0f ? Mathf.Max(e.Def.MinSize.x, fit * 2f) : width;
        }

        private static readonly Dictionary<string, float> fitCache = new();
        private static readonly Dictionary<string, string> fitWhy = new();

        /// <summary>A gun no autoloader device links to: a Launcher or an autocannon (Ammunition Overhaul).</summary>
        internal static bool IsLauncher(Cannon c) { try { return !AmmoOverhaul.AutoloaderApi.TakesAutoloader(c); } catch { return false; } }

        /// <summary>The design connects its autoloader to this gun by hand: it wins over the nearest gun.</summary>
        internal static bool Connected(Cannon c) { try { return AmmoOverhaul.AutoloaderApi.Connected(c); } catch { return false; } }

        /// <summary>The "Cannon" dropdown of an autoloader panel: Automatic (the nearest gun) or one of the turret's cannons.</summary>
        internal static class GunPick
        {
            private static List<Cannon> guns;
            private static Action changed;
            private static UnityEngine.Events.UnityAction<int> pick;

            internal static void Draw(Sprocket.UI.IGUIElementDrawer drawer, List<Cannon> list, Action onChange)
            {
                if (list == null || list.Count == 0) return;
                guns = list; changed = onChange;
                pick ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i =>
                {
                    try
                    {
                        if (guns == null) return;
                        for (int k = 0; k < guns.Count; k++)
                            if (guns[k] != null) AmmoOverhaul.AutoloaderApi.SetConnected(guns[k], k == i - 1);
                        Plugin.Logger.LogInfo($"Autoloader cannon: {(i <= 0 || i - 1 >= guns.Count ? "automatic" : AmmoOverhaul.AutoloaderApi.Describe(guns[i - 1]))}.");
                        changed?.Invoke();
                    }
                    catch (Exception ex) { Plugin.Logger.LogError($"Autoloader cannon pick failed: {ex.Message}"); }
                }));
                var names = new Il2CppSystem.Collections.Generic.List<string>();
                names.Add("Automatic");
                int index = 0;
                for (int k = 0; k < list.Count; k++)
                {
                    names.Add(AmmoOverhaul.AutoloaderApi.Describe(list[k]));
                    if (index == 0 && Connected(list[k])) index = k + 1;
                }
                drawer.Dropdown("Cannon", new Il2CppSystem.Collections.Generic.IReadOnlyList<string>(names.Pointer), index, pick, null);
            }
        }

        /// <summary>The round a carousel for this gun must hold: its calibre, longest projectile in the loadout, and charge.</summary>
        private static Extra RoundOf(Cannon gun, out AL.Round round)
        {
            round = default;
            if (!AmmoOverhaul.AutoloaderApi.RoundOf(gun, out float cal, out float caseM, out bool necked, out float body, out float shoulder, out float neck))
                return Extra.NoRound;
            // Cased or bagged charges: either rides in the autoloader.
            // Seats fit the longest projectile the loadout carries (AP when nothing is set yet).
            var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(gun);
            float proj = 0f;
            for (int k = 0; k < counts.Length; k++) if (counts[k] > 0) proj = Mathf.Max(proj, AmmoOverhaul.AutoloaderApi.ProjectileLength(gun, k));
            if (proj <= 0f) proj = AmmoOverhaul.AutoloaderApi.ProjectileLength(gun, 0);
            round = new AL.Round
            {
                Cal = cal, Proj = Mathf.Round(proj * 1000f) / 1000f, Charge = Mathf.Round(caseM * 1000f) / 1000f,
                Necked = necked, BodyCal = body, ShoulderCal = shoulder, NeckCal = neck,
            };
            return Extra.None;
        }

        /// <summary>
        /// The largest radius, to the centimetre and at most maxRadius, at which a carousel of this variant with its floor
        /// centre at origin (on the ring's axis) passes every rule for the gun on that ring: a bigger carousel lifts its
        /// round further behind the breech. 0 when none fits; why then says what stops it.
        /// </summary>
        internal static float FitRadius(AL.Variant v, TraverseMotor ring, Vector3 origin, Vector3 up, float maxRadius, out string why)
        {
            why = null;
            var root = ring.transform.root;
            var motors = root.GetComponentsInChildren<TraverseMotor>(true);
            Cannon gun = null; CannonBreech breech = null; float bestD = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Cannon>(true))
            {
                if (c == null || IsLauncher(c) || RingOf(c.transform, motors) != ring) continue;
                var br = c.GetComponentInChildren<CannonBreech>(true);
                if (br == null) continue;
                var off = br.transform.position - origin;
                float d = (off - Vector3.Dot(off, up) * up).magnitude;
                if (!Connected(c)) d += 1e6f;   // a gun connected by hand wins
                if (d < bestD) { bestD = d; gun = c; breech = br; }
            }
            if (gun == null) { why = "no gun on this turret"; return 0f; }
            var problem = RoundOf(gun, out var round);
            if (problem == Extra.NoRound) { why = "no round"; return 0f; }
            if (problem == Extra.NoBagCharge) { why = "gun needs combustible cases"; return 0f; }
            var bt = breech.transform;
            var fwd = bt.forward - Vector3.Dot(bt.forward, up) * up;
            if (fwd.sqrMagnitude < 1e-6f) { why = "gun points straight up"; return 0f; }
            var station = -fwd.normalized;
            var side = Vector3.Cross(up, station);
            var b = BreechFace(breech) - origin;
            var at = new System.Numerics.Vector3(Vector3.Dot(b, side), Vector3.Dot(b, up), Vector3.Dot(b, station));
            float ringY = Vector3.Dot(ring.ControlledTransform.transform.position - origin, up), ringR = 0f;
            try { ringR = ring.RingRadius; } catch { }
            // The same question comes every check while nothing moves: answered once.
            string key = $"{v}|{maxRadius:0.00}|{ringY:0.000}|{ringR:0.000}|{at.X:0.000},{at.Y:0.000},{at.Z:0.000}|{round.Cal:0.0000}|{round.Proj:0.000}|{round.Charge:0.000}|{round.Necked}|{round.BodyCal:0.000}|{round.ShoulderCal:0.000}|{round.NeckCal:0.000}";
            if (fitCache.TryGetValue(key, out float known)) { if (known <= 0f) fitWhy.TryGetValue(key, out why); return known; }
            Rules.Result first = null;
            if (fitCache.Count > 64) { fitCache.Clear(); fitWhy.Clear(); }
            for (float r = Mathf.Floor(maxRadius * 100f) / 100f; r >= 0.4f - 1e-4f; r -= 0.01f)
            {
                var res = Rules.Check(v, round, r, ringY, ringR, at, 0f);
                first ??= res;
                if (res.Valid) { fitCache[key] = r; return r; }
            }
            why = first != null ? string.Join(", ", first.Issues) : "too small";
            fitCache[key] = 0f; fitWhy[key] = why;
            return 0f;
        }

        private static void Evaluate(Entry e)
        {
            e.Problem = Extra.None; e.Cannon = null; e.Result = null;
            var v = e.Def.Al;
            e.Radius = Mathf.Round(Width(e) * 50f) / 100f;   // radius to the centimetre   // radius to the centimetre
            var root = e.Radio.transform.root;
            var motors = root.GetComponentsInChildren<TraverseMotor>(true);
            BakedLook.Anchor(e.Radio, out var origin, out var rot, out _);
            var up = rot * Vector3.up;
            var ring = RingOf(e.Radio.transform, motors);
            bool onHull = ring == null;
            if (onHull)
            {
                // On the hull: it turns with the turret whose ring is above it, so it must sit on that ring's axis.
                float bestOff = float.MaxValue;
                foreach (var m in motors)
                {
                    var ct = m?.ControlledTransform;
                    if (ct == null) continue;
                    var d = ct.transform.position - origin;
                    if (Vector3.Dot(d, up) <= 0f) continue;
                    float off = (d - Vector3.Dot(d, up) * up).magnitude, rr = 0f;
                    try { rr = m.RingRadius; } catch { }
                    if (off < bestOff && (rr <= 0f || off < rr)) { bestOff = off; ring = m; }
                }
                if (ring == null) { e.Problem = Extra.NotOnTurret; return; }
                if (bestOff > 0.05f) { e.Problem = Extra.NotCentred; return; }
            }
            else
            {
                // Carried by the turret but off its ring axis: put there by hand.
                var rd0 = ring.ControlledTransform.transform.position - origin;
                if ((rd0 - Vector3.Dot(rd0, up) * up).magnitude > 0.05f) { e.Problem = Extra.NotCentred; return; }
            }
            // The gun on the same turret (not on a nested one) whose breech is nearest the carousel's axis.
            e.Guns.Clear();
            Cannon best = null; CannonBreech bestBreech = null; float bestD = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Cannon>(true))
            {
                if (c == null || IsLauncher(c) || RingOf(c.transform, motors) != ring) continue;
                var br = c.GetComponentInChildren<CannonBreech>(true);
                if (br == null) continue;
                var off = br.transform.position - origin;
                float d = (off - Vector3.Dot(off, up) * up).magnitude;
                e.Guns.Add(c);
                if (!Connected(c)) d += 1e6f;   // a gun connected by hand wins
                if (d < bestD) { bestD = d; best = c; bestBreech = br; }
            }
            if (best == null) { e.Problem = Extra.NoGun; return; }
            e.Cannon = best;

            e.NoFcs = true;
            foreach (var radio in root.GetComponentsInChildren<Radio>(true))
                if (Parts.Of(radio)?.Kind == ModuleKind.Fcs) { e.NoFcs = false; break; }
            e.Problem = RoundOf(best, out e.Round);
            if (e.Problem != Extra.None) return;

            // The carousel frame: the station faces the breech from behind, the ram line runs toward the muzzle.
            var bt = bestBreech.transform;
            e.Breech = bt;
            var fwd = bt.forward - Vector3.Dot(bt.forward, up) * up;
            var station = fwd.sqrMagnitude > 1e-6f ? -fwd.normalized : rot * Vector3.forward;
            var side = Vector3.Cross(up, station);
            var b = BreechFace(bestBreech) - origin;
            var breech = new System.Numerics.Vector3(Vector3.Dot(b, side), Vector3.Dot(b, up), Vector3.Dot(b, station));
            var modelFwd = rot * Vector3.forward;
            e.Yaw = Vector3.SignedAngle(modelFwd - Vector3.Dot(modelFwd, up) * up, station, up);
            var rd = ring.ControlledTransform.transform.position - origin;
            float ringY = Vector3.Dot(rd, up), axisOff = onHull ? 0f : (rd - ringY * up).magnitude;
            float ringR = 0f;
            try { ringR = ring.RingRadius; } catch { }
            e.FrameO = origin; e.FrameS = side; e.FrameU = up; e.FrameZ = station; e.BreechAt = breech;
            e.Result = Rules.Check(v, e.Round, e.Radius, ringY, ringR, breech, axisOff);
            e.Clip = null;
            if (e.Result.Issues.Count == 0) e.Clip = Clipping(e, origin, side, up, station, ringY);
            string note = $"Autoloader: radius {e.Radius:0.00}, ring {ringR:0.00} at {ringY:0.00} m (axis offset {axisOff:0.00}{(onHull ? ", on the hull" : "")}), breech ({breech.X:0.00}, {breech.Y:0.00}, {breech.Z:0.00}), round {e.Round.Cal * 1000f:0}x{e.Round.Charge * 1000f:0} proj {e.Round.Proj * 1000f:0}, rounds {e.Result.Rounds}, issues: {string.Join(",", e.Result.Issues)}{(e.Clip != null ? ", armour: " + e.Clip : "")}.";
            if (note != e.LastNote) { e.LastNote = note; Plugin.Logger.LogInfo(note); }
        }

        // Armour: plate structures (outer and interior layers). Rays hit any collider type except required-space boxes.
        private const int PlateLayers = (1 << 1) | (1 << 2);
        private const ColliderType SolidTypes = (ColliderType)(1 | 2 | 4 | 16);

        /// <summary>
        /// Armour inside the mechanism's working space: the corridor at the loading station from the carousel's top up to the
        /// roof it needs, from the round's nose back to the rammer housing; below the turret ring it is held inside the
        /// carousel's cylinder (the rules keep everything there). Rays run both ways along a grid of lines through it.
        /// Returns what is hit and where (carousel frame), or null.
        /// </summary>
        private static string Clipping(Entry e, Vector3 origin, Vector3 side, Vector3 up, Vector3 station, float ringY)
        {
            var res = e.Result;
            var colliders = e.Radio.Vehicle?.Colliders;
            if (colliders == null || res == null) return null;
            var r = e.Round;
            float w = Mathf.Max(AL.ChargeDia(r) * 0.5f + 0.08f, 0.2f);
            float y0 = AL.Height(e.Def.Al, r) + 0.02f, y1 = Mathf.Max(res.Roof, y0 + 0.05f);
            float z0 = res.NoseZ - 0.02f, z1 = res.Rear;
            float cyl = AL.Inner(e.Radius);
            Vector3 W(float x, float y, float z) => origin + side * x + up * y + station * z;
            // Below the ring: inside the cylinder; above it: the whole corridor.
            var boxes = new List<(float x0, float x1, float y0, float y1, float z0, float z1)>();
            if (y0 < ringY) boxes.Add((-w, w, y0, Mathf.Min(ringY, y1), z0, Mathf.Min(z1, Mathf.Sqrt(Mathf.Max(0f, cyl * cyl - w * w)))));
            if (y1 > ringY) boxes.Add((-w, w, Mathf.Max(y0, ringY), y1, z0, z1));
            foreach (var b in boxes)
            {
                if (b.y1 - b.y0 < 0.01f || b.z1 - b.z0 < 0.01f) continue;
                const int nx = 3, ny = 5, nz = 6;
                for (int i = 0; i < ny; i++) for (int j = 0; j < nz; j++)
                {
                    float y = Mathf.Lerp(b.y0, b.y1, i / (ny - 1f)), z = Mathf.Lerp(b.z0, b.z1, j / (nz - 1f));
                    var hit = Line(colliders, W(b.x0, y, z), W(b.x1, y, z)); if (hit != null) return hit;
                }
                for (int i = 0; i < nx; i++) for (int j = 0; j < nz; j++)
                {
                    float x = Mathf.Lerp(b.x0, b.x1, i / (nx - 1f)), z = Mathf.Lerp(b.z0, b.z1, j / (nz - 1f));
                    var hit = Line(colliders, W(x, b.y0, z), W(x, b.y1, z)); if (hit != null) return hit;
                }
                for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++)
                {
                    float x = Mathf.Lerp(b.x0, b.x1, i / (nx - 1f)), y = Mathf.Lerp(b.y0, b.y1, j / (ny - 1f));
                    var hit = Line(colliders, W(x, y, b.z0), W(x, y, b.z1)); if (hit != null) return hit;
                }
            }
            return null;
        }

        /// <summary>A plate crossing the segment a-b (cast both ways, so faces turned either way count).</summary>
        internal static string Line(IVehicleColliderCollection colliders, Vector3 a, Vector3 b)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 1e-4f) return null;
            d /= len;
            foreach (var (o, dir) in new[] { (a, d), (b, -d) })
            {
                // The game's raycast can throw on a collider being rebuilt mid-edit: that line counts as clear this time.
                PartCastHit hit;
                try { if (!colliders.Raycast(o, dir, out hit, len, PlateLayers, SolidTypes, VehicleRaycastOptions.InstalledPartsOnly)) continue; }
                catch (NullReferenceException) { continue; }
                string owner = null;
                try { owner = hit?.Collider?.Owner?.name; } catch { }
                float dist = 0f; try { dist = hit?.Distance ?? 0f; } catch { }
                return (owner ?? "a plate") + $" {dist:0.00} m along";
            }
            return null;
        }

        private static void WantModel(Entry e, float t)
        {
            if (e.Result == null) return;
            var v = e.Def.Al; var r = e.Round; float radius = e.Radius;
            float lift = Mathf.Clamp(e.Result.LiftHeight, AL.Height(v, r) + 0.2f, 4f);
            lift = Mathf.Round(lift * 100f) / 100f;
            string key = $"autoloader {v} r{radius * 100f:0} c{r.Cal * 1000f:0} p{r.Proj * 1000f:0} k{r.Charge * 1000f:0} {(r.Necked ? $"n{r.BodyCal:0.00}" : "s")} h{lift * 100f:0}";
            if (key == e.Key || key == e.Pending) return;
            if (AL.Capacity(v, r, radius) <= 0) return;   // nothing to draw: keep the last model
            e.Pending = key;
            e.PendingSince = t;
            e.PendingBuild = () => AL.Build(v, r, radius, lift);
            e.PendingV = v; e.PendingRound = r; e.PendingRadius = radius; e.PendingLift = lift;
            SetBoxes(e, v, r, radius);
        }

        /// <summary>The required-space boxes: the carousel's cylinder as three crossing boxes, in the part's scaled frame.</summary>
        /// <summary>The most boxes in the MZ's charge ring.</summary>
        internal const int RingBoxes = 40;

        private static void SetBoxes(Entry e, AL.Variant v, AL.Round r, float radius)
        {
            if (e.Boxes == null || e.Boxes.Length < 3) return;
            var ls = e.Radio.transform.lossyScale;
            float ax = Mathf.Abs(ls.x), ay = Mathf.Abs(ls.y), az = Mathf.Abs(ls.z);
            if (ax < 1e-5f || ay < 1e-5f || az < 1e-5f) return;
            float h = AL.Height(v, r), d = 2f * radius;
            bool mz = v != AL.Variant.T72;
            // The MZ: the full width only up to the projectile tiers; above them the charges stand round the rim, centre open.
            float low = mz ? AL.FloorHeight + AL.Slot(r) * AL.Tiers(v) : h;
            var c = new Vector3(0f, low * 0.5f / ay, 0f);
            h = low;
            // Inscribed in the cylinder (corners on its edge at 15, 45 and 75 degrees), so nothing outside it counts.
            float lo = d * 0.2588f, mid = d * 0.7071f, hi = d * 0.9659f;
            e.Boxes[0].Set(new Vector3(hi / ax, h / ay, lo / az), c);
            e.Boxes[1].Set(new Vector3(mid / ax, h / ay, mid / az), c);
            e.Boxes[2].Set(new Vector3(lo / ax, h / ay, hi / az), c);
            int n = 0;
            if (mz)
            {
                float cd = AL.ChargeDia(r), cr = AL.ChargeRadius(r, AL.Inner(radius)), top = AL.Height(v, r) - low;
                float w = cd * 1.04f;
                // Square boxes on the charge circle, close enough that the ring has no gap wider than a third of a charge.
                n = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * cr / (w * 0.67f)), 8, RingBoxes);
                for (int i = 0; i < n && 3 + i < e.Boxes.Length; i++)
                {
                    float a = i * 2f * Mathf.PI / n;
                    var pc = new Vector3(Mathf.Sin(a) * cr / ax, (low + top * 0.5f) / ay, Mathf.Cos(a) * cr / az);
                    e.Boxes[3 + i].Set(new Vector3(w / ax, top / ay, w / az), pc);
                }
            }
            // Unused ring boxes sit inside the low tier (no extra space).
            for (int i = 3 + n; i < e.Boxes.Length; i++) e.Boxes[i].Set(new Vector3(lo / ax, h / ay, lo / az), c);
        }

        // ------------------------------------------------------------------ battle

        private const float DrawKwCycling = 3f, DrawKwIdle = 0.1f;

        /// <summary>The loadout as it goes into the carousel: what the player set, capped at the seats; AP in every seat when unset.</summary>
        private static int[] Loadout(Entry e)
        {
            var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon);
            int n = e.Result?.Rounds ?? 0, total = 0;
            for (int k = 0; k < counts.Length; k++) { counts[k] = Mathf.Min(counts[k], Mathf.Max(0, n - total)); total += counts[k]; }
            if (total == 0 && n > 0) counts[0] = n;
            return counts;
        }

        /// <summary>Mass (kg) of the rounds the carousel holds at its current layout (none until it is evaluated).</summary>
        internal static float RoundsMass(Radio r)
        {
            var e = Of(r);
            if (e?.Cannon == null || e.Result == null) return 0f;
            float kg = 0f;
            try
            {
                var counts = Loadout(e);
                for (int k = 0; k < counts.Length; k++) if (counts[k] > 0) kg += counts[k] * AmmoOverhaul.AutoloaderApi.RoundMass(e.Cannon, k);
            }
            catch { }
            return kg;
        }

        internal static float DrawKw(ModuleInfo m)
        {
            var e = m?.Component != null ? Of(m.Component.TryCast<Radio>()) : null;
            return e?.Feed == null ? 0f : e.Feed.Cycling ? DrawKwCycling : DrawKwIdle;
        }

        /// <summary>Whether the part's vehicle is being simulated (a battle); the designer's vehicle is not.</summary>
        /// <summary>Whether the left mouse button is down (a slider drag in progress).</summary>
        internal static bool MouseHeld()
        {
            try { return UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false; } catch { return false; }
        }

        internal static bool Live(Component part)
        {
            try
            {
                var rb = part.transform.root.GetComponentInChildren<Rigidbody>();
                return rb != null && !rb.isKinematic;
            }
            catch { return false; }
        }

        /// <summary>True once the vehicle has stopped being simulated for a second (back in the designer).</summary>
        internal static bool BackInDesigner(ref float since, Component part)
        {
            if (Live(part)) { since = -1f; return false; }
            if (since < 0f) since = Time.unscaledTime;
            return Time.unscaledTime - since > 1f;
        }

        private static void LogPose(Entry e)
        {
            try
            {
                var src = BakedLook.GameModel(e.Radio);
                BakedLook.Anchor(e.Radio, out var at, out _, out _);
                var mf = src != null ? src.GetComponent<MeshFilter>() : null;
                string mesh = mf?.sharedMesh != null ? $"'{mf.sharedMesh.name}' bounds {mf.sharedMesh.bounds.center} size {mf.sharedMesh.bounds.size}" : "none";
                string parts = "";
                if (e.Rig != null) foreach (var r in e.Rig.Renderers) if (r != null) parts += $" [{r.name}: at {r.transform.position} local {r.transform.localPosition} rot {r.transform.localRotation.eulerAngles} bounds {r.bounds.center}]";
                if (e.SeatProj != null && e.SeatProj.Length > 0 && e.SeatProj[0] != null) parts += $" [seat 0 round at {e.SeatProj[0].transform.position}, parent '{e.SeatProj[0].transform.parent?.name}']";
                if (e.Look != null) parts += $" [root scale {e.Look.transform.localScale} lossy {e.Look.transform.lossyScale}]";
                string loc = ""; try { var vt = e.Radio.VehicleTransform; loc = $" local {vt.LocalPosition} rot {vt.LocalRotation.eulerAngles} under '{vt.Parent?.name}' at {vt.Parent?.transform.position} rot {vt.Parent?.transform.rotation.eulerAngles},"; } catch { }
                Plugin.Logger.LogInfo($"Autoloader pose ({(e.Frozen ? "battle" : "designer")}): part {e.Radio.transform.position}, parent '{e.Radio.transform.parent?.name}',{loc} game model {(src != null ? src.transform.position.ToString() : "none")} mesh {mesh}, model at {at}, look {(e.Look != null ? e.Look.transform.position.ToString() : "none")};{parts}");
            }
            catch (Exception ex) { Plugin.Logger.LogInfo($"Autoloader pose (battle): {ex.Message}"); }
        }

        private static void Unfreeze(Entry e)
        {
            e.Frozen = false;
            try { if (e.Cannon != null) AmmoOverhaul.AutoloaderApi.Attach(e.Cannon, null); } catch { }
            e.Feed = null; e.Module = null; e.Unlinked = false; e.NextCheck = 0f; e.PanelSig = null; e.StillSince = -1f;
            e.Seats = null; e.ShownType = null; e.AnimSeat = -1;
            // Rounds drawn for the battle go: the designer draws its own.
            if (e.SeatProj != null) foreach (var g in e.SeatProj) if (g != null) UnityEngine.Object.Destroy(g);
            if (e.SeatCharge != null) foreach (var g in e.SeatCharge) if (g != null) UnityEngine.Object.Destroy(g);
            if (e.RideProj != null) UnityEngine.Object.Destroy(e.RideProj);
            if (e.RideCharge != null) UnityEngine.Object.Destroy(e.RideCharge);
            e.SeatProj = e.SeatCharge = null; e.RideProj = e.RideCharge = null;
            Plugin.Logger.LogInfo("Autoloader: back in the designer, unlinked.");
            Plugin.Verb("Autoloader: unlinked for editing.");
        }

        private static void Attach(Entry e, ModuleInfo mod)
        {
            e.Frozen = true;
            e.Module = mod;
            int n = e.Result.Rounds;
            var counts = Loadout(e);
            int total = 0; foreach (var c in counts) total += c;
            e.Seats = Spread(counts, n);   // even spread
            var feed = new AmmoOverhaul.AutoloaderFeed { Name = e.Def.Al == AL.Variant.T64 ? "MZ carousel" : "AZ carousel", LoadAngle = 0f };
            for (int k = 0; k < counts.Length && k < feed.Stock.Length; k++) feed.Stock[k] = counts[k];
            feed.Full = (int[])counts.Clone();
            feed.Begin = k => Begin(e, k);
            feed.Returned = k => { for (int i = 0; i < e.Seats.Length; i++) if (e.Seats[i] < 0) { e.Seats[i] = k; return; } };
            feed.Rammed = k => { e.RamClock = Time.time; e.ReadyAt = Time.time + ReturnSeconds(e) / Speed(e); };
            feed.Rounds = () => SeatRounds(e.ShownType, e.Seats, e.SeatProj, e.SeatCharge, e.Feed != null && e.Feed.Cycling ? e.CycleSeat : -1);
            feed.Aborted = k =>
            {
                if (e.CycleSeat >= 0 && e.CycleSeat < e.Seats.Length && e.Seats[e.CycleSeat] < 0) e.Seats[e.CycleSeat] = k;
                else feed.Returned(k);
                e.CycleSeat = -1; e.AnimSeat = -1;
                e.Rig?.SetActive(-1);
            };
            feed.Destroyed = seat => { if (e.Seats != null && seat >= 0 && seat < e.Seats.Length) e.Seats[seat] = -1; };
            e.Feed = feed;
            AmmoOverhaul.AutoloaderApi.Attach(e.Cannon, feed);
            Plugin.Logger.LogInfo($"Autoloader: {feed.Name} on {e.Cannon.name}, {total} rounds in {n} seats ({string.Join(", ", Describe(counts))}).");
        }

        /// <summary>The rounds drawn in the seats, for hits (Ammo Overhaul); the seat being cycled is left out.</summary>
        internal static List<AmmoOverhaul.SeatRound> SeatRounds(int[] shown, int[] seats, GameObject[] proj, GameObject[] charge, int cycling)
        {
            var list = new List<AmmoOverhaul.SeatRound>();
            if (shown == null || proj == null || charge == null) return list;
            for (int i = 0; i < shown.Length && i < proj.Length && i < charge.Length; i++)
                // A seat already emptied (a round destroyed this frame, before the drawn pieces catch up) is skipped.
                if (shown[i] >= 0 && i != cycling && (seats == null || i >= seats.Length || seats[i] >= 0) && (proj[i] != null || charge[i] != null))
                    list.Add(new AmmoOverhaul.SeatRound { Seat = i, Type = shown[i], Projectile = proj[i], Charge = charge[i] });
            return list;
        }

        private static IEnumerable<string> Describe(int[] counts)
        {
            var labels = AmmoOverhaul.AutoloaderApi.Labels();
            for (int k = 0; k < counts.Length; k++) if (counts[k] > 0) yield return $"{counts[k]} {labels[k]}";
        }

        // Cycle times from the approved animations: after the carousel turns, lift and ram take (T-72) 3.2 s, (T-64) 1.9 s;
        // the empty mechanism then needs 1.5 s / 1.8 s to get back down before the next cycle.
        // (From the rig when it is built: the MZ's depend on its planned charge swing.)
        private static float Pause => Mathf.Max(0f, Plugin.CarouselPause?.Value ?? 0.15f);
        private static float RamSeconds(Entry e) => e.Rig != null ? e.Rig.Real(e.Rig.RamEnd, Pause) : e.Def.Al == AL.Variant.T64 ? 1.92f : 3.2f;
        private static float ReturnSeconds(Entry e) => e.Rig != null ? e.Rig.RestAt - e.Rig.RamEnd : e.Def.Al == AL.Variant.T64 ? 1.76f : 1.5f;

        /// <summary>Damage slows the mechanism (Working 1, falling to a quarter as it nears destruction).</summary>
        private static float Speed(Entry e) => e.Module != null ? Mathf.Max(0.25f, e.Module.Performance) : 1f;

        /// <summary>A cycle for type k: turn the carousel to the nearest seat holding it; seconds until rammed.</summary>
        private static float Begin(Entry e, int k)
        {
            int n = e.Seats.Length, best = -1, bestD = int.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (e.Seats[i] != k) continue;
                int d = Mathf.Abs(i - e.Station); d = Mathf.Min(d, n - d);
                if (d < bestD) { bestD = d; best = i; }
            }
            float turn = 0.2f;
            if (best >= 0)
            {
                // the turn rate (config); without a model to measure, the seats' spacing
                turn += 360f * bestD / Mathf.Max(1, n) / Mathf.Max(1f, Plugin.CarouselTurnRate?.Value ?? 12f);
                e.Seats[best] = -1;
                e.Station = best;
            }
            float wait = Mathf.Max(0f, e.ReadyAt - Time.time);
            e.CycleSeat = best;
            e.CycleType = k;
            e.TurnTime = turn;
            e.Wait = wait;
            e.CycSpeed = Speed(e);
            // The ram waits for the gun: the feed holds its clock at the stroke's start until the gun is at the loading angle.
            if (e.Feed != null && e.Rig != null) e.Feed.GunBy = wait + (turn + e.Rig.Real(e.Rig.RamStart, Pause)) / e.CycSpeed;
            if (e.Rig != null && best >= 0)
            {
                float to = e.Rig.StationAngle(best);
                while (to - e.Phi > Mathf.PI) to -= 2f * Mathf.PI;   // the short way round
                while (to - e.Phi < -Mathf.PI) to += 2f * Mathf.PI;
                e.PhiTo = to;
            }
            else e.PhiTo = e.Phi;
            return wait + (turn + RamSeconds(e)) / e.CycSpeed;
        }

        /// <summary>
        /// Poses the mechanism: during a cycle (after any wait for the last return) the carousel turns the seat to the
        /// station, then the lift, swing and ram play out to the moment the feed rams; after the ram the return plays.
        /// Paused when the feed pauses (its elapsed time stops). The designer shows the rest pose.
        /// </summary>
        private static void Animate(Entry e)
        {
            var rig = e.Rig;
            if (rig == null) return;
            var f = e.Feed;
            if (f != null && f.Cycling && e.CycleSeat >= 0)
            {
                float tau = (f.Elapsed - e.Wait) * e.CycSpeed;
                if (tau >= 0f)
                {
                    if (e.AnimSeat != e.CycleSeat) { e.AnimSeat = e.CycleSeat; rig.SetActive(e.CycleSeat); e.PhiFrom = e.Phi; StartRide(e); }
                    float turn = Mathf.Max(0.05f, e.TurnTime);
                    float x = Mathf.Clamp01(tau / turn);
                    e.Phi = Mathf.Lerp(e.PhiFrom, e.PhiTo, x * x * (3f - 2f * x));
                    float tp = tau < turn ? 1.19f : Mathf.Min(rig.Preview(tau - turn, Pause), rig.RamEnd - 0.001f);
                    rig.Pose(tp, e.Phi);
                    Rounds(e);
                    return;
                }
            }
            float back = e.RamClock >= 0f ? rig.RamEnd + (Time.time - e.RamClock) * e.CycSpeed : 0f;
            rig.Pose(back >= rig.RestAt ? 0f : back, e.Phi);
            Rounds(e);
        }

        /// <summary>Spreads a loadout evenly over n seats: each seat goes to the type furthest behind its share so far.</summary>
        internal static int[] Spread(int[] counts, int n)
        {
            var seats = new int[n];
            var placed = new int[counts.Length];
            for (int i = 0; i < n; i++)
            {
                int best = -1; float lag = float.MinValue;
                for (int k = 0; k < counts.Length; k++)
                {
                    if (placed[k] >= counts[k]) continue;
                    float l = counts[k] * (i + 1f) / n - placed[k];
                    if (l > lag) { lag = l; best = k; }
                }
                seats[i] = best;
                if (best >= 0) placed[best]++;
            }
            return seats;
        }

        /// <summary>The cycle's round leaves its seat for the tray (and, MZ, the charge for its holder).</summary>
        private static void StartRide(Entry e)
        {
            if (e.RideProj != null) UnityEngine.Object.Destroy(e.RideProj);
            if (e.RideCharge != null) UnityEngine.Object.Destroy(e.RideCharge);
            e.RideProj = e.RideCharge = null;
            if (e.Cannon == null || e.CycleType < 0) return;
            int layer = e.Rig.Root.layer;
            e.RideProj = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, e.CycleType, false, e.Rig.Root.transform, layer, out _);
            e.RideCharge = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, e.CycleType, true, e.Rig.Root.transform, layer, out _);
        }

        /// <summary>The rounds: one per filled seat on the turning carousel, and the cycle's pieces riding the mechanism.</summary>
        private static void Rounds(Entry e)
        {
            var rig = e.Rig;
            if (e.Cannon == null || rig.Seats == null) return;
            int n = rig.Seats.Count;
            int[] types = e.Seats;
            if (types == null)
            {
                // Designer: the loadout as it would go in.
                if (e.Result == null) return;
                var counts = Loadout(e);
                string key = string.Join(",", counts) + "/" + n;
                if (key != e.DesignKey) { e.DesignKey = key; e.DesignSeats = Spread(counts, n); }
                types = e.DesignSeats;
            }
            if (e.ShownType == null || e.ShownType.Length != n)
            {
                e.ShownType = new int[n]; for (int i = 0; i < n; i++) e.ShownType[i] = -1;
                e.SeatProj = new GameObject[n]; e.SeatCharge = new GameObject[n];
            }
            var carousel = rig.PartT("carousel");
            int layer = rig.Root.layer;
            bool waiting = e.Feed != null && e.Feed.Cycling && e.AnimSeat != e.CycleSeat;   // the round stays in its seat until the turn starts
            for (int i = 0; i < n && i < types.Length; i++)
            {
                int want = waiting && i == e.CycleSeat ? e.CycleType : types[i];
                if (e.ShownType[i] == want) continue;
                if (e.SeatProj[i] != null) UnityEngine.Object.Destroy(e.SeatProj[i]);
                if (e.SeatCharge[i] != null) UnityEngine.Object.Destroy(e.SeatCharge[i]);
                e.SeatProj[i] = e.SeatCharge[i] = null;
                e.ShownType[i] = want;
                if (want < 0) continue;
                var s = rig.Seats[i];
                var p = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, want, false, carousel, layer, out _);
                if (p != null) { p.transform.localPosition = V(s.Base); p.transform.localRotation = AutoloaderRig.SeatRotation(s.Nose - s.Base); }
                var c = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, want, true, carousel, layer, out _);
                if (c != null) { c.transform.localPosition = V(s.ChargeBase); c.transform.localRotation = AutoloaderRig.SeatRotation(s.ChargeTip - s.ChargeBase); }
                e.SeatProj[i] = p; e.SeatCharge[i] = c;
                if ((p == null || c == null) && !e.SeatWarned) { e.SeatWarned = true; Plugin.Logger.LogWarning($"Autoloader: no {(p == null ? "projectile" : "charge")} model for ammo type {want} in seat {i} ({(e.Frozen ? "battle" : "designer")})."); }
            }
            // The cycle's round, on the tray and holder until it is rammed.
            bool cycling = e.Feed != null && e.Feed.Cycling && e.AnimSeat == e.CycleSeat && e.AnimSeat >= 0;
            int a = e.AnimSeat;
            if (e.RideProj != null)
            {
                bool show = cycling && rig.ProjIn && a < n;
                e.RideProj.SetActive(show);
                if (show) rig.PlaceRiding(e.RideProj.transform, rig.Seats[a].Base, rig.Seats[a].Nose - rig.Seats[a].Base, rig.ProjBody, rig.ProjShift);
            }
            if (e.RideCharge != null)
            {
                bool show = cycling && rig.ChargeIn && a < n;
                e.RideCharge.SetActive(show);
                if (show) rig.PlaceRiding(e.RideCharge.transform, rig.Seats[a].ChargeBase, rig.Seats[a].ChargeTip - rig.Seats[a].ChargeBase, rig.ChargeBody, rig.ChargeShift);
            }
        }

        private static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

        /// <summary>Each battle frame: the gates, and the look kept facing the gun (a hull carousel turns with the turret).</summary>
        private static void Battle(Entry e)
        {
            if (e.Feed != null)
            {
                var v = e.Module?.Vehicle;
                e.Feed.Intact = e.Module != null && e.Module.Fraction > 0f;
                bool working = e.Module != null && e.Module.Fraction > 0f && v != null && Power.Has(v) && Fcs.Available(v);
                if (working != e.Feed.Working)
                {
                    e.Feed.Working = working;
                    Plugin.Verb($"Autoloader: {e.Feed.Name} {(working ? "working" : "not working: the crew loads by hand")}.");
                    if (v == Repair.PlayerVehicle()) Repair.Say(working ? "Autoloader working." : "Autoloader down: loading by hand.");
                }
            }
            if (e.Breech == null) return;
            BakedLook.Anchor(e.Radio, out _, out var rot, out _);
            var up = rot * Vector3.up;
            var fwd = e.Breech.forward - Vector3.Dot(e.Breech.forward, up) * up;
            if (fwd.sqrMagnitude < 1e-6f) return;
            var modelFwd = rot * Vector3.forward;
            e.Yaw = Vector3.SignedAngle(modelFwd - Vector3.Dot(modelFwd, up) * up, -fwd.normalized, up);
        }

        /// <summary>Designer issue texts for a carousel (labels only).</summary>
        /// <summary>Designer overlay: every autoloader that will not work, outlined, with its ram line to the breech and the breech's
        /// way to the nearest spot that would work (labelled with the distance).</summary>
        internal static void Invalid(List<AutoloaderOverlay.Shape> shapes)
        {
            foreach (var e in entries.Values)
            {
                if (e == null || e.Frozen || e.Radio == null || e.Radio.WasCollected || Issues(e).Count == 0) continue;
                var s = new AutoloaderOverlay.Shape { Part = e.Radio.transform };
                var r = e.Result;
                if (r != null && e.Problem == Extra.None)
                {
                    Vector3 W(float x, float y, float z) => e.FrameO + e.FrameS * x + e.FrameU * y + e.FrameZ * z;
                    var b = e.BreechAt;
                    var at = W(b.X, b.Y, b.Z);
                    s.Lines.Add((W(0f, r.RamY, r.NoseZ), at, null));
                    float tx = Mathf.Clamp(b.X, -Rules.MaxOffset, Rules.MaxOffset);
                    float ty = Mathf.Clamp(b.Y, r.RamYMin, Mathf.Max(r.RamYMin, r.RamYMax));
                    float tz = Mathf.Clamp(b.Z, r.BreechZMin, r.BreechZMax);
                    var to = W(tx, ty, tz);
                    float d = (to - at).magnitude;
                    if (d > 0.005f) s.Lines.Add((at, to, $"{d:0.00} m"));
                }
                shapes.Add(s);
            }
        }

        internal static List<string> Issues(Entry e)
        {
            var list = new List<string>();
            switch (e.Problem)
            {
                case Extra.NotOnTurret: list.Add("carousel must be placed using turret UI"); return list;
                case Extra.NotCentred: list.Add("carousel must be placed using turret UI"); return list;
                case Extra.NoGun: list.Add("no gun on its turret"); return list;
                case Extra.NoRound: list.Add("gun has no round"); return list;
                case Extra.NoBagCharge: list.Add("gun needs combustible cases"); return list;
            }
            if (e.NoFcs) list.Add("needs a fire control system");
            if (e.Result == null) return list;
            if (e.Clip != null) list.Add("armour in the way");
            foreach (var i in e.Result.Issues)
                list.Add(i switch
                {
                    Rules.Issue.NoRounds => "no rounds fit",
                    Rules.Issue.TooWide => "wider than the turret ring",
                    Rules.Issue.AboveRing => "taller than the turret ring",
                    Rules.Issue.BreechOffCentre => "breech off centre",
                    Rules.Issue.BreechTooClose => "breech too close",
                    Rules.Issue.BreechTooFar => "breech too far",
                    Rules.Issue.BreechTooLow => "breech too low",
                    Rules.Issue.BreechTooHigh => "breech too high",
                    _ => i.ToString(),
                });
            return list;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(AllComponentsUnobstructedCriterion), nameof(AllComponentsUnobstructedCriterion.Validate))]
    internal static class AutoloaderValidPatch
    {
        private static void Postfix(IValidationIssueCollection collection)
        {
            try
            {
                if (collection == null) return;
                foreach (var e in AutoloaderLook.All)
                {
                    if (e.Radio == null || !e.Radio) continue;
                    foreach (var text in AutoloaderLook.Issues(e))
                        collection.Add(new ValidationIssue("Carousel autoloader: " + text));
                }
            }
            catch (Exception ex) { Plugin.Logger.LogError($"Autoloader check failed: {ex.Message}"); }
        }
    }
}

namespace ModuleOverhaul
{
    using Il2CppInterop.Runtime;
    using Sprocket.UI;
    using Sprocket.VehicleDesigner.Modules;
    using UnityEngine.Events;
    using Il2CppGeneric = Il2CppSystem.Collections.Generic;

    /// <summary>The carousel's part panel: what it fits, what it needs, what is wrong, and its loadout (rounds per type,
    /// saved on the linked gun).</summary>
    [HarmonyLib.HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
    internal static class AutoloaderPanelPatch
    {
        private static VehicleObjectEditor shown;
        private static Il2CppSystem.Action<float>[] sets;
        private static UnityAction<int> add;
        private static readonly List<int> addable = new();
        private static readonly Color Bad = new(0.9f, 0.45f, 0.35f, 1f);

        private static AutoloaderLook.Entry EntryOf(Sprocket.Vehicles.VehicleObject target)
        {
            foreach (var e in AutoloaderLook.All)
                if (e.Radio != null && e.Radio && e.Radio.VehicleObject != null && e.Radio.VehicleObject.Pointer == target.Pointer) return e;
            return null;
        }

        /// <summary>Redraws the open panel when it shows this carousel (its check finished or changed).</summary>
        internal static void Redraw(AutoloaderLook.Entry e)
        {
            try { if (shown != null && shown.target != null && EntryOf(shown.target) == e) shown.RequestRedraw(); } catch { }
        }

        private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
        {
            try
            {
                var target = __instance.target;
                var def = Parts.OfGuid(target?.GUID);
                if (def == null || def.Kind != ModuleKind.Autoloader || layout == null) return;
                shown = __instance;
                var e = EntryOf(target);
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Header("Carousel Autoloader");
                if (e == null) return;
                AutoloaderLook.GunPick.Draw(drawer, e.Guns, () => { e.NextCheck = 0f; try { shown?.RequestRedraw(); } catch { } });
                var r = e.Result;
                if (e.Cannon != null) drawer.InfoField($"Gun: {e.Round.Cal * 1000f:0} mm", 1);
                if (r != null)
                {
                    drawer.InfoField($"Rounds: {r.Rounds}", 1);
                    drawer.InfoField($"Roof needed: {r.Roof:0.00} m", 1);
                    drawer.InfoField($"Behind the station: {Mathf.Max(0f, r.Rear - Models.AutoloaderModel.Inner(e.Radius)):0.00} m", 1);
                }
                foreach (var text in AutoloaderLook.Issues(e)) drawer.InfoField(text, 1, Bad);
                if (e.Cannon == null) return;
                int rounds = r?.Rounds ?? 0;

                // Loadout: a slider per type carried, and a dropdown to add another type.
                var labels = AmmoOverhaul.AutoloaderApi.Labels();
                if (sets == null)
                {
                    sets = new Il2CppSystem.Action<float>[labels.Length];
                    for (int k = 0; k < labels.Length; k++)
                    {
                        int type = k;
                        sets[k] = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Set(type, v)));
                    }
                    add = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => { if (i > 0 && i - 1 < addable.Count) Set(addable[i - 1], 1f); }));
                }
                var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon);
                int total = 0; foreach (var c in counts) total += c;
                drawer.Header($"Loadout  {total} / {rounds}");
                if (total > rounds) drawer.InfoField("more rounds than fit", 1, Bad);
                addable.Clear();
                var names = new Il2CppGeneric.List<string>();
                names.Add("Add type");
                for (int k = 0; k < labels.Length; k++)
                {
                    if (counts[k] > 0) drawer.Slider(labels[k], counts[k], 0, Mathf.Max(1, rounds, counts[k]), sets[k]);
                    else if (AmmoOverhaul.AutoloaderApi.Invented(k)) { addable.Add(k); names.Add(labels[k]); }
                }
                if (addable.Count > 0)
                    drawer.Dropdown("Add", new Il2CppGeneric.IReadOnlyList<string>(names.Pointer), 0, add, null);
            }
            catch (Exception ex) { Plugin.Logger.LogError($"Autoloader panel failed: {ex.Message}"); }
        }

        /// <summary>Sets one type's count, held to what is left of the carousel after the other types.</summary>
        private static void Set(int type, float value)
        {
            try
            {
                var e = shown?.target != null ? EntryOf(shown.target) : null;
                if (e?.Cannon == null) return;
                var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon);
                int others = 0; for (int k = 0; k < counts.Length; k++) if (k != type) others += counts[k];
                // Held to what is left after the other types; a type can always be added (the issues say when it does not fit).
                int n = Mathf.Clamp(Mathf.RoundToInt(value), 0, Mathf.Max(1, (e.Result?.Rounds ?? 0) - others));
                if (n == counts[type]) return;
                counts[type] = n;
                AmmoOverhaul.AutoloaderApi.SetLoadout(e.Cannon, counts);
                e.NextCheck = 0f;   // the longest projectile may have changed: the seats and capacity follow
            }
            catch (Exception ex) { Plugin.Logger.LogError($"Autoloader loadout change failed: {ex.Message}"); }
        }
    }
}
