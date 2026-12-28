using System;
using System.Collections.Generic;
using Sprocket.Validation;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.Radios;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using UnityEngine;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using BM = ModuleOverhaul.Models.BustleModel;
using Rules = ModuleOverhaul.Models.BustleRules;
using N = System.Numerics;

namespace ModuleOverhaul
{
    /// <summary>
    /// Bustle autoloader parts: a box the player sizes, behind the breech on the gun's turret. Each designer tick it finds
    /// the gun, works out the layout (BustleRules), sizes its clearance boxes to the shape and draws the mechanism built to
    /// fit (a new bake when the box, round or tray length changes). In battle it feeds the gun through Ammo Overhaul's
    /// AutoloaderFeed: the belt turns the nearest round of the wanted type to the station (the short way), the gun goes to
    /// the loading angle, the tray comes down, the round is rammed, and the gun may fire once the rammer is home and the
    /// tray stowed.
    /// </summary>
    internal static class BustleLook
    {
        internal enum Extra { None, NotOnTurret, NoGun, NoRound, NoBagCharge }

        internal sealed class Entry
        {
            public Radio Radio;
            public Parts.Def Def;
            public IVehicleBoxCollider[] Boxes;
            public BustleRig Rig;
            public string Key, Pending;
            public float PendingSince, NextCheck;
            public N.Vector3 BuiltSize;   // the box size the shown model was built for
            public Func<Models.StereoModel.Mesh> PendingBuild;
            public AL.Round PendingRound; public N.Vector3 PendingSize; public float PendingTray;
            // Last evaluation
            public Extra Problem;
            public Vector3 FrameO; public Quaternion FrameRot; public N.Vector3 PivotAt, BreechAt; // the check's frame, for the overlay
            public Cannon Cannon;
            public List<Cannon> Guns = new();   // the turret's cannons an autoloader may link to
            public AL.Round Round;
            public N.Vector3 Size;
            public Rules.Result Result;
            public string Clip, LastNote, PivotFrom;
            // Battle
            public bool Frozen;
            public bool NoFcs;           // no fire control system on the vehicle: it links, but will not run
            public string PanelSig;      // what the panel last showed: redrawn when it changes
            public float StillSince = -1f;
            public ModuleInfo Module;
            public AmmoOverhaul.AutoloaderFeed Feed;
            public int[] Seats;                 // ammo type per holder, -1 empty
            public float Belt;                  // how far the belt has moved from its built pose (m)
            public int CycleHolder = -1, CycleType = -1;
            public float Shift, IndexTime, RamStart, RamTime, RetractTime, Extend, Wait, CycSpeed = 1f;
            // Rounds drawn
            public int[] ShownType; public GameObject[] HolderProj, HolderCharge;
            public GameObject RideProj, RideCharge;
            public int[] DesignSeats; public string DesignKey;
        }

        private const int Size = 2048;
        private const float CheckEvery = 0.25f, Settle = 0.4f;
        private static readonly Dictionary<IntPtr, Entry> entries = new();

        internal static bool Has(Parts.Def def) => def != null && def.Kind == ModuleKind.BustleAutoloader;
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
                if (e.Radio == null || !e.Radio) { (drop ??= new()).Add(kv.Key); e.Rig?.Destroy(); continue; }
                try { Update(e); }
                catch (Exception ex) { (drop ??= new()).Add(kv.Key); Plugin.Logger.LogError($"Bustle autoloader failed: {ex}"); }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            float t = Time.unscaledTime;
            // Back in the designer (the vehicle is no longer a battle vehicle): editable again.
            if (e.Frozen && (!Registry.ByComponent.ContainsKey(e.Radio.Pointer) || AutoloaderLook.BackInDesigner(ref e.StillSince, e.Radio))) Unfreeze(e);
            if (e.Frozen) Battle(e);
            else if (t >= e.NextCheck)
            {
                e.NextCheck = t + CheckEvery;
                Evaluate(e);
                string sig = $"{e.Problem}|{e.NoFcs}|{(e.Cannon != null ? e.Cannon.Pointer : System.IntPtr.Zero)}|{e.Size}|{e.Clip}|{e.Result?.Rounds}|{e.Result?.Angle:0.0}|{e.Result?.Gap:0.00}|{e.Result?.Stages}|{(e.Result != null ? string.Join(",", e.Result.Issues) : "")}|{string.Join(",", e.Cannon != null ? AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon) : System.Array.Empty<int>())}";
                if (sig != e.PanelSig && !AutoloaderLook.MouseHeld()) {   // never mid-drag: the redraw would drop the slider
                    e.PanelSig = sig; BustlePanelPatch.Redraw(e); }
                WantModel(e, t);
                if (e.Result != null && e.Result.Valid && e.Problem == Extra.None && e.Clip == null && AutoloaderLook.Live(e.Radio) && Registry.ByComponent.TryGetValue(e.Radio.Pointer, out var mod)) Attach(e, mod);
            }
            if (e.Pending != null && e.Pending != e.Key && t - e.PendingSince >= Settle && !AutoloaderLook.MouseHeld())   // bake only the size let go at
            {
                var baked = BakedLook.Get(e.Pending, e.PendingBuild, Models.Bake.Autoloader, Size);
                if (baked != null)
                {
                    var mat = BakedLook.Unpainted(e.Pending, baked);
                    Renderer src = null;
                    var grp = ModelLook.Group(e.Radio);
                    if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
                    e.Rig?.Destroy();
                    e.Rig = BustleRig.Build(e.PendingRound, e.PendingSize, e.PendingTray, baked.Maps.UV, mat, e.Radio.transform,
                        src != null ? src.gameObject.layer : e.Radio.gameObject.layer, src != null ? src.renderingLayerMask : 1u);
                    e.ShownType = null; e.RideProj = e.RideCharge = null;
                    e.Key = e.Pending;
                    e.BuiltSize = e.PendingSize;
                    Plugin.Verb($"{e.Key}: model built as {e.Rig.Renderers.Count} moving parts.");
                }
            }
            bool partShown = e.Radio.gameObject.activeInHierarchy;
            if (e.Rig?.Root != null && e.Rig.Root.activeSelf != partShown) e.Rig.Root.SetActive(partShown);
            if (e.Rig?.Root != null)
            {
                BakedLook.PlaceLook(e.Rig.Root.transform, e.Radio);
                // Until the new size's model is baked, the last one stretches to the box as it is now (seen while resizing).
                if (e.BuiltSize.X > 0f)
                {
                    var w = Era.WorldSize(e.Radio);
                    var k = new Vector3(Mathf.Abs(w.x) / e.BuiltSize.X, Mathf.Abs(w.y) / e.BuiltSize.Y, Mathf.Abs(w.z) / e.BuiltSize.Z);
                    if ((k - Vector3.one).sqrMagnitude > 1e-6f) e.Rig.Root.transform.localScale = Vector3.Scale(e.Rig.Root.transform.localScale, k);
                }
                // The rig and the rounds drawn in it (spawned on the rig's layer) follow the part's highlight.
                if (!e.Frozen) foreach (var r in e.Rig.Root.GetComponentsInChildren<Renderer>(true)) BakedLook.SyncHighlight(r, e.Radio);
                else foreach (var r in e.Rig.Renderers) BakedLook.SyncHighlight(r, e.Radio);
                Animate(e);
                ModelLook.HidePlaceholder(e.Radio);
            }
        }

        // ------------------------------------------------------------------ designer

        /// <summary>A world point in the part's frame (x right, y up from the floor, z forward, origin at the floor's centre).</summary>
        private static N.Vector3 Local(Vector3 world, Vector3 origin, Quaternion rot)
        {
            var p = Quaternion.Inverse(rot) * (world - origin);
            return new N.Vector3(p.x, p.y, p.z);
        }

        /// <summary>The gun's elevation pivot: its laying drive's trunnions when the drive is there (battle), else the gun's origin.</summary>
        private static Vector3 Pivot(Cannon c, out string from)
        {
            try
            {
                var mech = c.VerticalAimingMechanism;
                var drive = mech != null ? new Il2CppSystem.Object(mech.Pointer).TryCast<LayingDriveBehaviour>() : null;
                var tr = drive?.trunnions;
                if (tr != null) { from = "trunnions"; return tr.position; }
            }
            catch { }
            from = "gun origin";
            return c.transform.position;
        }

        /// <summary>Length the box needs for its round: walls, nose gap, the round end to end, rear gap.</summary>
        internal static float NeededLength(AL.Round r) => BM.Wall + BM.NoseGap + BM.Length(r) + BM.RearGap + 0.005f;

        /// <summary>
        /// The box takes the length its round needs (not while a handle is held). Its front face (+z, toward the gun) stays
        /// where it is: the part moves back by half the change. True when it changed.
        /// </summary>
        private static bool FitLength(Entry e)
        {
            if (AutoloaderLook.MouseHeld()) return false;
            var vt = e.Radio.VehicleTransform;
            if (vt == null) return false;
            float want = Mathf.Clamp(NeededLength(e.Round), e.Def.MinSize.z, e.Def.MaxSize.z);
            float have = Mathf.Abs(Era.WorldSize(e.Radio).z);
            if (Mathf.Abs(have - want) < 0.005f) return false;
            var tf = e.Radio.transform;
            var fwd = tf.TransformDirection(Vector3.forward).normalized * Mathf.Sign(tf.lossyScale.z);
            var s = vt.Scale;
            vt.Scale = new Vector3(s.x, s.y, s.z * want / Mathf.Max(1e-4f, have));
            vt.ReclampScale();
            var to = tf.position - fwd * ((want - have) * 0.5f);
            var pvt = vt.Parent;
            if (pvt != null) { var pw = pvt.transform; vt.SetLocalPositionAndRotation(pw.InverseTransformPoint(to), Quaternion.Inverse(pw.rotation) * tf.rotation); }
            else vt.Position = to;
            Plugin.Verb($"Bustle autoloader: length set to {want:0.00} m for its round (was {have:0.00} m).");
            return true;
        }

        private static void Evaluate(Entry e)
        {
            e.Problem = Extra.None; e.Cannon = null; e.Result = null; e.Clip = null;
            var w = Era.WorldSize(e.Radio);
            e.Size = new N.Vector3(Mathf.Round(Mathf.Abs(w.x) * 100f) / 100f, Mathf.Round(Mathf.Abs(w.y) * 100f) / 100f, Mathf.Round(Mathf.Abs(w.z) * 100f) / 100f);
            var root = e.Radio.transform.root;
            var motors = root.GetComponentsInChildren<TraverseMotor>(true);
            BakedLook.Anchor(e.Radio, out var origin, out var rot, out _);
            var ring = AutoloaderLook.RingOf(e.Radio.transform, motors);
            if (ring == null) { e.Problem = Extra.NotOnTurret; return; }
            // The gun on the same turret whose breech is nearest the front of the box.
            var front = origin + rot * new Vector3(0f, e.Size.Y * 0.3f, e.Size.Z * 0.5f);
            e.Guns.Clear();
            Cannon best = null; CannonBreech bestBreech = null; float bestD = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Cannon>(true))
            {
                if (c == null || AutoloaderLook.IsLauncher(c) || AutoloaderLook.RingOf(c.transform, motors) != ring) continue;
                var br = c.GetComponentInChildren<CannonBreech>(true);
                if (br == null) continue;
                float d = (br.transform.position - front).magnitude;
                e.Guns.Add(c);
                if (!AutoloaderLook.Connected(c)) d += 1e6f;   // a gun connected by hand wins
                if (d < bestD) { bestD = d; best = c; bestBreech = br; }
            }
            if (best == null) { e.Problem = Extra.NoGun; return; }
            e.Cannon = best;
            e.NoFcs = true;
            foreach (var radio in root.GetComponentsInChildren<Sprocket.Vehicles.Radios.Radio>(true))
                if (Parts.Of(radio)?.Kind == ModuleKind.Fcs) { e.NoFcs = false; break; }
            if (!AmmoOverhaul.AutoloaderApi.RoundOf(best, out float cal, out float caseM, out _, out _, out _, out _)) { e.Problem = Extra.NoRound; return; }
            // Cased or bagged charges: either rides in the autoloader.
            var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(best);
            // Cased charges make fixed rounds: each projectile's tail sits in its case. The holders take the longest
            // projectile, and the inset that leaves the longest round of the loadout still fitting.
            bool fixedRound = !AmmoOverhaul.AutoloaderApi.BagCharge(best);
            float proj = 0f, outMost = 0f;
            for (int k = 0; k < counts.Length; k++)
            {
                if (counts[k] <= 0) continue;
                float pk = AmmoOverhaul.AutoloaderApi.ProjectileLength(best, k);
                proj = Mathf.Max(proj, pk);
                outMost = Mathf.Max(outMost, pk - (fixedRound ? AmmoOverhaul.AutoloaderApi.InsetLength(best, k) : 0f));
            }
            if (proj <= 0f) { proj = AmmoOverhaul.AutoloaderApi.ProjectileLength(best, 0); outMost = proj - (fixedRound ? AmmoOverhaul.AutoloaderApi.InsetLength(best, 0) : 0f); }
            e.Round = new AL.Round { Cal = cal, Proj = Mathf.Round(proj * 1000f) / 1000f, Charge = Mathf.Round(caseM * 1000f) / 1000f,
                Inset = Mathf.Round(Mathf.Max(0f, proj - outMost) * 1000f) / 1000f };
            if (FitLength(e)) { e.NextCheck = 0f; return; }   // re-measured on the next check

            var pivot = Local(Pivot(best, out e.PivotFrom), origin, rot);
            var breech = Local(AutoloaderLook.BreechFace(bestBreech), origin, rot);   // the rear face, where the round goes in
            e.FrameO = origin; e.FrameRot = rot; e.PivotAt = pivot; e.BreechAt = breech;
            e.Result = Rules.Check(e.Round, e.Size, pivot, breech);
            if (e.Result.Valid) e.Clip = Clipping(e, origin, rot);
            string note = $"Bustle autoloader: box {e.Size.X:0.00} x {e.Size.Y:0.00} x {e.Size.Z:0.00}, round {e.Round.Cal * 1000f:0}x{e.Round.Charge * 1000f:0} proj {e.Round.Proj * 1000f:0}, " +
                          $"pivot ({pivot.X:0.00}, {pivot.Y:0.00}, {pivot.Z:0.00}) from the {e.PivotFrom}, breech ({breech.X:0.00}, {breech.Y:0.00}, {breech.Z:0.00}), rounds {e.Result.Rounds}, " +
                          $"angle {e.Result.Angle:0.0} deg, gap {e.Result.Gap:0.00} m (recoil {e.Result.Recoil:0.00}), issues: {string.Join(",", e.Result.Issues)}{(e.Clip != null ? ", armour: " + e.Clip : "")}.";
            if (note != e.LastNote) { e.LastNote = note; Plugin.Logger.LogInfo(note); }
        }

        /// <summary>Armour in the tray's swing and the ramming corridor in front of the box, up to the breech.</summary>
        private static string Clipping(Entry e, Vector3 origin, Quaternion rot)
        {
            var colliders = e.Radio.Vehicle?.Colliders;
            var res = e.Result;
            if (colliders == null || res == null) return null;
            var info = BM.Measure(e.Round, e.Size, res.Tray);
            float half = info.Pitch * 0.5f + 0.06f, front = e.Size.Z * 0.5f;
            Vector3 W(Vector3 p) => origin + rot * p;
            // The tray's swing and stowed place: stowed it stands res.Stowed high on its pivot and swings down short.
            float py = info.TrayPivot.Y, hz = front + info.Guide;
            var swing = Grid(colliders, W, new Vector3(-half, py - 0.02f, front + 0.005f), new Vector3(2f * half, 0f, 0f),
                new Vector3(0f, res.Stowed + 0.05f, 0f), new Vector3(0f, 0f, info.Guide + info.StageLen + 0.02f - 0.005f));
            if (swing != null) return swing;
            // The ramming corridor: along the tray at the loading angle, from the hinge to just short of the breech.
            float te = res.Angle * Mathf.Deg2Rad;
            var d = new Vector3(0f, Mathf.Sin(te), Mathf.Cos(te));
            var n = new Vector3(0f, Mathf.Cos(te), -Mathf.Sin(te));
            float below = info.RamY - py + 0.04f, above = info.Pitch * 0.5f + 0.02f;
            return Grid(colliders, W, new Vector3(-half, info.RamY, hz) - n * below, new Vector3(2f * half, 0f, 0f), n * (below + above),
                d * Mathf.Max(0.05f, res.Tray - 0.03f));
        }

        /// <summary>Rays along each edge direction of the box o + a·s + b·t + c·u (part frame), on a 3 x 5 x 5 grid; the first armour hit.</summary>
        private static string Grid(IVehicleColliderCollection colliders, Func<Vector3, Vector3> world, Vector3 o, Vector3 a, Vector3 b, Vector3 c)
        {
            const int na = 3, nb = 5, nc = 5;
            for (int i = 0; i < nb; i++) for (int j = 0; j < nc; j++)
            {
                var p = o + b * (i / (nb - 1f)) + c * (j / (nc - 1f));
                var hit = AutoloaderLook.Line(colliders, world(p), world(p + a)); if (hit != null) return hit;
            }
            for (int i = 0; i < na; i++) for (int j = 0; j < nc; j++)
            {
                var p = o + a * (i / (na - 1f)) + c * (j / (nc - 1f));
                var hit = AutoloaderLook.Line(colliders, world(p), world(p + b)); if (hit != null) return hit;
            }
            for (int i = 0; i < na; i++) for (int j = 0; j < nb; j++)
            {
                var p = o + a * (i / (na - 1f)) + b * (j / (nb - 1f));
                var hit = AutoloaderLook.Line(colliders, world(p), world(p + c)); if (hit != null) return hit;
            }
            return null;
        }

        private static void WantModel(Entry e, float t)
        {
            if (e.Problem != Extra.None || e.Result == null || e.Result.Rounds <= 0) return;
            var r = e.Round; var s = e.Size; float tray = e.Result.Tray > 0f ? e.Result.Tray : 0.4f;
            string key = $"bustle c{r.Cal * 1000f:0} p{r.Proj * 1000f:0} k{r.Charge * 1000f:0} i{r.Inset * 1000f:0} w{s.X * 100f:0} h{s.Y * 100f:0} l{s.Z * 100f:0} t{tray * 100f:0}";
            if (key == e.Key || key == e.Pending) return;
            e.Pending = key;
            e.PendingSince = t;
            e.PendingBuild = () => BM.Build(r, BM.Measure(r, s, tray));
            e.PendingRound = r; e.PendingSize = s; e.PendingTray = tray;
            SetBoxes(e, BM.Measure(r, s, tray));
        }

        /// <summary>Clearance: the box itself, and each piece that stands out behind it (rammer housing, drive, controller).</summary>
        private static void SetBoxes(Entry e, BM.Info info)
        {
            if (e.Boxes == null || e.Boxes.Length < 1) return;
            var ls = e.Radio.transform.lossyScale;
            float ax = Mathf.Abs(ls.x), ay = Mathf.Abs(ls.y), az = Mathf.Abs(ls.z);
            if (ax < 1e-5f || ay < 1e-5f || az < 1e-5f) return;
            void Box(int i, Vector3 lo, Vector3 hi)
            {
                if (i >= e.Boxes.Length) return;
                var size = hi - lo; var c = (lo + hi) * 0.5f;
                e.Boxes[i].Set(new Vector3(size.x / ax, size.y / ay, size.z / az), new Vector3(c.x / ax, c.y / ay, c.z / az));
            }
            Box(0, new Vector3(-info.W * 0.5f, 0f, -info.L * 0.5f), new Vector3(info.W * 0.5f, info.H, info.L * 0.5f));
            for (int k = 0; k < info.Protrusions.Count; k++)
            {
                var (lo, hi) = info.Protrusions[k];
                // Model frame to the part's: x mirrored, z = L/2 - z.
                Box(k + 1, new Vector3(-hi.X, lo.Y, info.L * 0.5f - hi.Z), new Vector3(-lo.X, hi.Y, info.L * 0.5f - lo.Z));
            }
        }

        /// <summary>Designer overlay: every bustle autoloader that will not work, outlined, with its tray line to the breech
        /// (labelled with its length) and its line to the gun's trunnions.</summary>
        internal static void Invalid(List<AutoloaderOverlay.Shape> shapes)
        {
            foreach (var e in entries.Values)
            {
                if (e == null || e.Frozen || e.Radio == null || e.Radio.WasCollected || Issues(e).Count == 0) continue;
                var s = new AutoloaderOverlay.Shape { Part = e.Radio.transform };
                if (e.Result != null && e.Problem == Extra.None && e.Result.Rounds > 0)
                {
                    Vector3 W(N.Vector3 p) => e.FrameO + e.FrameRot * new Vector3(p.X, p.Y, p.Z);
                    var h = W(Rules.Hinge(BM.Measure(e.Round, e.Size, 0f)));
                    var b = W(e.BreechAt);
                    s.Lines.Add((h, b, $"{(b - h).magnitude:0.00} m"));
                    s.Lines.Add((h, W(e.PivotAt), null));
                }
                shapes.Add(s);
            }
        }

        internal static List<string> Issues(Entry e)
        {
            var list = new List<string>();
            switch (e.Problem)
            {
                case Extra.NotOnTurret: list.Add("not on a turret"); return list;
                case Extra.NoGun: list.Add("no gun on its turret"); return list;
                case Extra.NoRound: list.Add("gun has no round"); return list;
                case Extra.NoBagCharge: list.Add("gun needs combustible cases"); return list;
            }
            if (e.NoFcs) list.Add("needs a fire control system");
            if (e.Result == null) return list;
            foreach (var i in e.Result.Issues)
                list.Add(i switch
                {
                    Rules.Issue.NoLoop => "no rounds fit",
                    Rules.Issue.TooShort => $"too short for the round: needs {BM.Wall + BM.NoseGap + BM.Length(e.Round) + BM.RearGap:0.00} m long",
                    Rules.Issue.GunBehind => "gun not in front",
                    Rules.Issue.NotFacingGun => "not facing the gun",
                    Rules.Issue.BreechOffCentre => "breech off centre",
                    Rules.Issue.TooSteep => "loading angle too steep",
                    Rules.Issue.BreechTooClose => "breech too close (recoil)",
                    Rules.Issue.BreechTooFar => "breech too far",
                    _ => i.ToString(),
                });
            if (e.Clip != null) list.Add("armour in the way");
            return list;
        }

        // ------------------------------------------------------------------ battle

        private const float DrawKwCycling = 3f, DrawKwIdle = 0.1f;

        private static int[] Loadout(Entry e)
        {
            var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon);
            int n = e.Result?.Rounds ?? 0, total = 0;
            for (int k = 0; k < counts.Length; k++) { counts[k] = Mathf.Min(counts[k], Mathf.Max(0, n - total)); total += counts[k]; }
            if (total == 0 && n > 0) counts[0] = n;
            return counts;
        }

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

        private static void Unfreeze(Entry e)
        {
            e.Frozen = false;
            try { if (e.Cannon != null) AmmoOverhaul.AutoloaderApi.Attach(e.Cannon, null); } catch { }
            e.Feed = null; e.Module = null; e.NextCheck = 0f; e.PanelSig = null; e.StillSince = -1f;
            e.Seats = null; e.ShownType = null;
            // Rounds drawn for the battle go: the designer draws its own.
            if (e.HolderProj != null) foreach (var g in e.HolderProj) if (g != null) UnityEngine.Object.Destroy(g);
            if (e.HolderCharge != null) foreach (var g in e.HolderCharge) if (g != null) UnityEngine.Object.Destroy(g);
            if (e.RideProj != null) UnityEngine.Object.Destroy(e.RideProj);
            if (e.RideCharge != null) UnityEngine.Object.Destroy(e.RideCharge);
            e.HolderProj = e.HolderCharge = null; e.RideProj = e.RideCharge = null;
            Plugin.Verb("Bustle autoloader: unlinked for editing.");
        }

        private static void Attach(Entry e, ModuleInfo mod)
        {
            e.Frozen = true;
            e.Module = mod;
            int n = e.Result.Rounds;
            var counts = Loadout(e);
            int total = 0; foreach (var c in counts) total += c;
            e.Seats = AutoloaderLook.Spread(counts, n);
            var feed = new AmmoOverhaul.AutoloaderFeed { Name = "Bustle autoloader", LoadAngle = e.Result.Angle };
            for (int k = 0; k < counts.Length && k < feed.Stock.Length; k++) feed.Stock[k] = counts[k];
            feed.Full = (int[])counts.Clone();
            feed.Begin = k => Begin(e, k);
            feed.Returned = k => { for (int i = 0; i < e.Seats.Length; i++) if (e.Seats[i] < 0) { e.Seats[i] = k; return; } };
            feed.Rammed = k => { e.Belt += e.Shift; e.Shift = 0f; e.CycleHolder = -1; };
            feed.Rounds = () => AutoloaderLook.SeatRounds(e.ShownType, e.Seats, e.HolderProj, e.HolderCharge, e.CycleHolder);
            feed.Aborted = k =>
            {
                if (e.CycleHolder >= 0 && e.CycleHolder < e.Seats.Length && e.Seats[e.CycleHolder] < 0) e.Seats[e.CycleHolder] = k;
                else feed.Returned(k);
                e.CycleHolder = -1; e.Shift = 0f;   // the belt goes back to its last rest position
            };
            feed.Destroyed = seat => { if (e.Seats != null && seat >= 0 && seat < e.Seats.Length) e.Seats[seat] = -1; };
            e.Feed = feed;
            AmmoOverhaul.AutoloaderApi.Attach(e.Cannon, feed);
            // Battle knows the gun's real trunnions: log the angle from them against the designer's.
            string pivotFrom = e.PivotFrom;
            Plugin.Logger.LogInfo($"Bustle autoloader on {e.Cannon.name}: {total} rounds in {n} holders, loading angle {feed.LoadAngle:0.0} deg (pivot from the {pivotFrom}), tray {e.Result.Tray:0.00} m.");
        }

        private static float Speed(Entry e) => e.Module != null ? Mathf.Max(0.25f, e.Module.Performance) : 1f;

        private static float Wrap(float d, float p)
        {
            d %= p; if (d > p * 0.5f) d -= p; if (d < -p * 0.5f) d += p;
            return d;
        }

        /// <summary>A cycle for type k: the nearest holder of it, either way round; seconds until the gun may fire.</summary>
        private static float Begin(Entry e, int k)
        {
            var info = e.Rig?.Info ?? BM.Measure(e.Round, e.Size, e.Result.Tray);
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < e.Seats.Length; i++)
            {
                if (e.Seats[i] != k) continue;
                float d = Wrap(info.Station - (info.Seat(i) + e.Belt), info.Perimeter);
                if (Mathf.Abs(d) < Mathf.Abs(bestD)) { bestD = d; best = i; }
            }
            e.Shift = best >= 0 ? bestD : 0f;
            if (best >= 0) e.Seats[best] = -1;
            e.CycleHolder = best;
            e.CycleType = k;
            float steps = info.Spacing > 0f ? Mathf.Abs(e.Shift) / info.Spacing : 0f;
            e.IndexTime = Rules.StepTime * steps;
            e.Extend = e.Result.Extend;   // the tray swings down stowed, then runs out
            e.RamStart = Rules.Start + Mathf.Max(e.IndexTime, Rules.FoldTime + e.Extend) + Rules.Settle;
            e.RamTime = Rules.RamTime(e.Result.Stroke);
            e.RetractTime = Rules.RetractTime(e.Result.Stroke);
            e.Wait = 0f;
            e.CycSpeed = Speed(e);
            e.Feed.GunBy = e.RamStart / e.CycSpeed;   // the ram waits for the gun
            StartRide(e);
            return (e.RamStart + e.RamTime + e.RetractTime + e.Extend + Rules.FoldTime) / e.CycSpeed;
        }

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        private static float Seg(float t, float a, float b) => Mathf.Clamp01((t - a) / Mathf.Max(1e-4f, b - a));

        /// <summary>The cycle from the feed's clock (it holds at the ram until the gun is in position); at rest otherwise.</summary>
        private static void Animate(Entry e)
        {
            var rig = e.Rig;
            if (rig == null) return;
            float up = Mathf.PI * 0.5f;
            var f = e.Feed;
            if (f != null && f.Cycling && e.CycleHolder >= 0)
            {
                float tau = f.Elapsed * e.CycSpeed;
                float te0 = e.Result.Angle * Mathf.Deg2Rad;
                float ramEnd = e.RamStart + e.RamTime, home = ramEnd + e.RetractTime;
                float belt = e.Belt + e.Shift * Ease(Seg(tau, Rules.Start, Rules.Start + Mathf.Max(0.05f, e.IndexTime)));
                float down = Rules.Start + Rules.FoldTime, inAt = home + e.Extend;
                float tray = up + (te0 - up) * Ease(Seg(tau, Rules.Start, down)) + (up - te0) * Ease(Seg(tau, inAt, inAt + Rules.FoldTime));
                float ext = e.Extend > 0f ? Ease(Seg(tau, down, down + e.Extend)) - Ease(Seg(tau, home, inAt)) : (tau < inAt ? 1f : 0f);
                float stroke = e.Result.Stroke;
                float u = tau < ramEnd ? stroke * Ease(Seg(tau, e.RamStart, ramEnd)) : stroke * (1f - Ease(Seg(tau, ramEnd, home)));
                rig.Pose(belt, tray, u, ext);
                Rounds(e, tau >= e.RamStart, tau >= e.RamStart && tau < ramEnd, u, Mathf.Min(tray, Mathf.PI * 0.25f));
                return;
            }
            rig.Pose(e.Belt, up, 0f, 0f);
            Rounds(e, false, false, 0f, 0f);
        }

        private static void StartRide(Entry e)
        {
            if (e.RideProj != null) UnityEngine.Object.Destroy(e.RideProj);
            if (e.RideCharge != null) UnityEngine.Object.Destroy(e.RideCharge);
            e.RideProj = e.RideCharge = null;
            if (e.Cannon == null || e.CycleType < 0 || e.Rig == null) return;
            int layer = e.Rig.Root.layer;
            e.RideProj = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, e.CycleType, false, e.Rig.Frame, layer, out _);
            e.RideCharge = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, e.CycleType, true, e.Rig.Frame, layer, out _);
            e.RideProj?.SetActive(false); e.RideCharge?.SetActive(false);
        }

        /// <summary>A complete round in every filled holder (riding with it), and the cycle's round on its way to the breech.</summary>
        private static void Rounds(Entry e, bool taken, bool riding, float u, float te)
        {
            var rig = e.Rig;
            if (e.Cannon == null || rig.Info.Count <= 0) return;
            int n = rig.Info.Count;
            int[] types = e.Seats;
            if (types == null)
            {
                if (e.Result == null) return;
                var counts = Loadout(e);
                string key = string.Join(",", counts) + "/" + n;
                if (key != e.DesignKey) { e.DesignKey = key; e.DesignSeats = AutoloaderLook.Spread(counts, n); }
                types = e.DesignSeats;
            }
            if (e.ShownType == null || e.ShownType.Length != n)
            {
                e.ShownType = new int[n]; for (int i = 0; i < n; i++) e.ShownType[i] = -1;
                e.HolderProj = new GameObject[n]; e.HolderCharge = new GameObject[n];
            }
            int layer = rig.Root.layer;
            var back = Quaternion.Euler(0f, 180f, 0f);   // nose toward the front plate (-z in the model)
            for (int i = 0; i < n && i < types.Length; i++)
            {
                // The cycle's holder keeps showing its round until the ram takes it.
                int want = e.CycleHolder == i && !taken ? e.CycleType : types[i];
                if (e.ShownType[i] == want) continue;
                if (e.HolderProj[i] != null) UnityEngine.Object.Destroy(e.HolderProj[i]);
                if (e.HolderCharge[i] != null) UnityEngine.Object.Destroy(e.HolderCharge[i]);
                e.HolderProj[i] = e.HolderCharge[i] = null;
                e.ShownType[i] = want;
                if (want < 0) continue;
                var holder = rig.PartT("h" + i);
                if (holder == null) continue;
                var c = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, want, true, holder, layer, out float caseLen);
                if (c != null) { c.transform.localPosition = new Vector3(0f, 0f, rig.Info.ZBase); c.transform.localRotation = back; }
                var p = AmmoOverhaul.AutoloaderApi.SpawnPiece(e.Cannon, want, false, holder, layer, out _);
                float sunk = e.Round.Inset > 0f ? AmmoOverhaul.AutoloaderApi.InsetLength(e.Cannon, want) : 0f;   // this type's tail in the case
                if (p != null) { p.transform.localPosition = new Vector3(0f, 0f, rig.Info.ZBase - Mathf.Max(caseLen, e.Round.Charge) + sunk); p.transform.localRotation = back; }
                e.HolderProj[i] = p; e.HolderCharge[i] = c;
            }
            bool show = riding && e.RideProj != null;
            e.RideProj?.SetActive(show);
            e.RideCharge?.SetActive(show && e.RideCharge != null);
            if (!show) return;
            rig.RamPath(u, te, out var bas, out var dir);
            var d = new Vector3(dir.X, dir.Y, dir.Z);
            var rotR = Quaternion.LookRotation(d, Vector3.up);
            var b = new Vector3(bas.X, bas.Y, bas.Z);
            e.RideCharge.transform.localPosition = b; e.RideCharge.transform.localRotation = rotR;
            float rideSunk = e.Round.Inset > 0f ? AmmoOverhaul.AutoloaderApi.InsetLength(e.Cannon, e.CycleType) : 0f;
            e.RideProj.transform.localPosition = b + d * (e.Round.Charge - rideSunk); e.RideProj.transform.localRotation = rotR;
        }

        private static void Battle(Entry e)
        {
            if (e.Feed == null) return;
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
    }

    [HarmonyLib.HarmonyPatch(typeof(AllComponentsUnobstructedCriterion), nameof(AllComponentsUnobstructedCriterion.Validate))]
    internal static class BustleValidPatch
    {
        private static void Postfix(IValidationIssueCollection collection)
        {
            try
            {
                if (collection == null) return;
                foreach (var e in BustleLook.All)
                {
                    if (e.Radio == null || !e.Radio) continue;
                    foreach (var text in BustleLook.Issues(e)) collection.Add(new ValidationIssue("Bustle autoloader: " + text));
                }
            }
            catch (Exception ex) { Plugin.Logger.LogError($"Bustle autoloader check failed: {ex.Message}"); }
        }
    }
}

namespace ModuleOverhaul
{
    using Il2CppInterop.Runtime;
    using Sprocket.UI;
    using Sprocket.VehicleDesigner.Modules;
    using UnityEngine;
    using UnityEngine.Events;
    using Il2CppGeneric = Il2CppSystem.Collections.Generic;

    /// <summary>The bustle autoloader's part panel: what it fits, the loading angle and breech gap, what is wrong, and the
    /// loadout (rounds per type, saved on the linked gun).</summary>
    [HarmonyLib.HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
    internal static class BustlePanelPatch
    {
        private static VehicleObjectEditor shown;
        private static Il2CppSystem.Action<float>[] sets;
        private static UnityAction<int> add;
        private static readonly System.Collections.Generic.List<int> addable = new();
        private static readonly Color Bad = new(0.9f, 0.45f, 0.35f, 1f);

        /// <summary>Redraws the open panel when it shows this autoloader (its check finished or changed).</summary>
        internal static void Redraw(BustleLook.Entry e)
        {
            try { if (shown != null && shown.target != null && EntryOf(shown.target) == e) shown.RequestRedraw(); } catch { }
        }

        private static BustleLook.Entry EntryOf(Sprocket.Vehicles.VehicleObject target)
        {
            foreach (var e in BustleLook.All)
                if (e.Radio != null && e.Radio && e.Radio.VehicleObject != null && e.Radio.VehicleObject.Pointer == target.Pointer) return e;
            return null;
        }

        private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
        {
            try
            {
                var target = __instance.target;
                var def = Parts.OfGuid(target?.GUID);
                if (def == null || def.Kind != ModuleKind.BustleAutoloader || layout == null) return;
                shown = __instance;
                var e = EntryOf(target);
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Header("Bustle Autoloader");
                if (e == null) return;
                AutoloaderLook.GunPick.Draw(drawer, e.Guns, () => { e.NextCheck = 0f; try { shown?.RequestRedraw(); } catch { } });
                var r = e.Result;
                if (e.Cannon != null) drawer.InfoField($"Gun: {e.Round.Cal * 1000f:0} mm", 1);
                if (r != null)
                {
                    drawer.InfoField($"Rounds: {r.Rounds}", 1);
                    if (r.Rounds > 0)
                    {
                        drawer.InfoField($"Loading angle: {r.Angle:0.0} deg (max {r.MaxAngle:0.0})", 1);
                        drawer.InfoField($"Breech gap: {r.Gap:0.00} m (min {r.Recoil + Models.BustleRules.Margin + Models.BustleRules.TrayThickness:0.00}, max {Models.BustleRules.MaxTray:0.0})", 1);
                        if (r.Stages > 1) drawer.InfoField($"Tray: {r.Stages} stages, {r.Stowed:0.00} m stowed", 1);
                    }
                }
                foreach (var text in BustleLook.Issues(e)) drawer.InfoField(text, 1, Bad);
                if (e.Cannon == null) return;
                int rounds = r?.Rounds ?? 0;

                var labels = AmmoOverhaul.AutoloaderApi.Labels();
                if (sets == null)
                {
                    sets = new Il2CppSystem.Action<float>[labels.Length];
                    for (int k = 0; k < labels.Length; k++)
                    {
                        int type = k;
                        sets[k] = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new System.Action<float>(v => Set(type, v)));
                    }
                    add = DelegateSupport.ConvertDelegate<UnityAction<int>>(new System.Action<int>(i => { if (i > 0 && i - 1 < addable.Count) Set(addable[i - 1], 1f); }));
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
            catch (System.Exception ex) { Plugin.Logger.LogError($"Bustle autoloader panel failed: {ex.Message}"); }
        }

        private static void Set(int type, float value)
        {
            try
            {
                var e = shown?.target != null ? EntryOf(shown.target) : null;
                if (e?.Cannon == null) return;
                var counts = AmmoOverhaul.AutoloaderApi.GetLoadout(e.Cannon);
                int others = 0; for (int k = 0; k < counts.Length; k++) if (k != type) others += counts[k];
                int n = Mathf.Clamp(Mathf.RoundToInt(value), 0, Mathf.Max(1, (e.Result?.Rounds ?? 0) - others));
                if (n == counts[type]) return;
                counts[type] = n;
                AmmoOverhaul.AutoloaderApi.SetLoadout(e.Cannon, counts);
                e.NextCheck = 0f;
            }
            catch (System.Exception ex) { Plugin.Logger.LogError($"Bustle autoloader loadout change failed: {ex.Message}"); }
        }
    }
}
