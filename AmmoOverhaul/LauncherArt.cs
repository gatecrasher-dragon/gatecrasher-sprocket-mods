using System;
using System.Collections.Generic;
using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Puts the textured models on a Launcher: per tube the launcher piece (rail or tube) and the loaded
    /// round, plus one sight beside the block for SACLOS and beam-riding. The plain tube block the game
    /// builds is kept for hit boxes but not drawn. Fired tubes show empty until reloaded; each launched
    /// round carries its own model in flight.
    /// </summary>
    internal static class LauncherArt
    {
        private sealed class Block
        {
            public Cannon Cannon;
            public GameObject Root;
            public GameObject[] Rounds;
            public CannonBarrelModel Model;
            public bool Shown, HasPiece;
        }

        private sealed class Load
        {
            public bool[] Full;
            public readonly Queue<int> Emptied = new();
        }

        private sealed class Flying
        {
            public GameObject Go;
            public float NoseZ; // metres from the root to the nose along +Z
            public AudioSource Loop;
            public float BurnOut, LoopVolume, MaxSpeed, Level, Speed, FadeTime = 0.4f;
        }

        private static readonly Dictionary<IntPtr, Block> blocks = new();
        private static readonly Dictionary<IntPtr, Load> loads = new();
        private static readonly Dictionary<IntPtr, bool> lastHeat = new();
        private static readonly Dictionary<int, Flying> flying = new();
        private static float nextHide;

        private static bool Heat(Cannon c) => c != null && lastHeat.TryGetValue(c.Pointer, out bool h) && h;

        /// <summary>After the barrel model is built: (re)make the art block on its front segment.</summary>
        internal static void Build(Cannon cannon, CannonBarrelModel model, CannonBlueprint bp)
        {
            if (cannon == null || bp == null) return;
            Remove(cannon);
            var f = LauncherModel.FrameOf(cannon);
            if (f == null || f.Offsets == null || f.Offsets.Length == 0) return;
            var s = LauncherData.For(bp);
            float cal = bp.Caliber / 1000f;
            if (cal <= 0f) return;
            var pick = MissileArt.For(s, cal, Heat(cannon));
            var missile = MissileArt.Get(pick.Missile);
            var piece = MissileArt.Get(pick.Launcher);
            if (missile == null && piece == null) return;

            float length = LauncherGeometry.RoundLength(s, cal);
            float artLen = missile != null ? Math.Max(0.1f, missile.MaxZ - missile.MinZ) : 10f;
            float axial = length / artLen; // metres per model unit along the axis
            float minZ = missile != null ? missile.MinZ : 0f;
            int layer = f.Segment.gameObject.layer;

            var root = new GameObject("AmmoOverhaul_LauncherArt");
            root.hideFlags = HideFlags.DontSave;
            root.layer = layer;
            root.transform.SetParent(f.Segment, false);
            // Block frame: origin at the rear of the round on the gun line, +Z forward, +Y up.
            Vector3 rear = f.Centre - f.Forward * length;
            root.transform.localPosition = rear;
            root.transform.localRotation = Quaternion.LookRotation(f.Forward, f.Up);

            var rounds = new GameObject[f.Offsets.Length];
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < f.Offsets.Length; i++)
            {
                var o = f.Offsets[i];
                maxX = Math.Max(maxX, o.x); maxY = Math.Max(maxY, o.y);
                // Model units: x across (cal), y up (cal), z along (axial). The missile's tail (minZ + offset) sits at the rear.
                Vector3 at = new Vector3(o.x, o.y, -(minZ + pick.Offset) * axial);
                Vector3 scale = new Vector3(cal, cal, axial);
                if (piece != null)
                {
                    var p = MissileArt.Spawn(piece, root.transform, "Launcher " + i, layer);
                    p.transform.localPosition = at;
                    p.transform.localScale = scale;
                }
                if (missile != null)
                {
                    var r = MissileArt.Spawn(missile, root.transform, "Round " + i, layer);
                    r.transform.localPosition = at + new Vector3(0f, 0f, pick.Offset * axial);
                    r.transform.localScale = scale;
                    rounds[i] = r;
                }
            }
            if (pick.Unit != null && MissileArt.Get(pick.Unit) is MissileArt.Art unit)
            {
                // One sight beside the block's top right tube, near its rear.
                var u = MissileArt.Spawn(unit, root.transform, "Sight", layer);
                float half = LauncherGeometry.Pitch(cal) * 0.5f;
                u.transform.localPosition = new Vector3(maxX + half + 0.65f * cal, maxY, length * 0.15f);
                u.transform.localScale = Vector3.one * cal;
            }

            var block = new Block { Cannon = cannon, Root = root, Rounds = rounds, Model = model, HasPiece = piece != null };
            blocks[cannon.Pointer] = block;
            ShowLoads(block);
            HideVanilla(block);
            try
            {
                int n = 0, drawn = 0;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true)) { n++; if (r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy) drawn++; }
                LauncherLog.Verb($"Art: block has {n} renderer(s), {drawn} drawn; root active {root.activeInHierarchy}, layer {root.layer}, " +
                                 $"world {root.transform.position}, scale {root.transform.lossyScale}.");
            }
            catch { }
            LauncherLog.Verb($"Art: {f.Offsets.Length} x '{pick.Missile}' on '{pick.Launcher}'{(pick.Unit != null ? $" with '{pick.Unit}'" : "")}, length {length:0.###} m.");
        }

        private static void Remove(Cannon cannon)
        {
            if (!blocks.TryGetValue(cannon.Pointer, out var b)) return;
            blocks.Remove(cannon.Pointer);
            try { if (b.Root != null && !b.Root.WasCollected) UnityEngine.Object.Destroy(b.Root); } catch { }
        }

        /// <summary>
        /// The game's own tube block stays (hit boxes, and clicking it selects the Launcher in the designer)
        /// but is not drawn: its renderers are forced off rather than the model hidden, which would also
        /// stop it being selectable.
        /// </summary>
        private static void HideVanilla(Block b)
        {
            var model = b.Model;
            if (model == null || model.WasCollected) return;
            // The game's rifled bore disc belongs to the old single barrel. It is switched off when the barrel is
            // built, but the game brings it back (its mesh loads later, and visibility changes re-show it): keep it
            // off, by its renderers too, since those survive the object being re-activated.
            try
            {
                var bore = model.boreModel;
                if (bore != null && !bore.WasCollected)
                {
                    foreach (var r in bore.GetComponentsInChildren<Renderer>(true))
                        if (r != null && !r.forceRenderingOff) r.forceRenderingOff = true;
                    if (bore.gameObject.activeSelf) bore.gameObject.SetActive(false);
                }
            }
            catch { }
            if (!b.HasPiece) return; // no launcher art: the game's block stays drawn
            var segs = model.segments;
            if (segs == null) return;
            var art = b.Root != null && !b.Root.WasCollected ? b.Root.transform : null;
            foreach (var seg in segs)
            {
                if (seg == null) continue;
                if (!b.Shown) try { seg.model?.SetVisible(true); } catch { }
                try
                {
                    foreach (var r in seg.GetComponentsInChildren<Renderer>(true))
                        if (r != null && (art == null || !r.transform.IsChildOf(art)) && !r.forceRenderingOff) r.forceRenderingOff = true;
                }
                catch { }
            }
            b.Shown = true;
            KeepArtDrawn(b);
        }

        private static readonly HashSet<string> artFixes = new();

        /// <summary>
        /// Our art lives inside the game's segment hierarchy; if anything turns its renderers off (the vanilla
        /// model's visibility, a mesh combiner), turn them back on and say once what had been changed.
        /// </summary>
        private static void KeepArtDrawn(Block b)
        {
            if (b.Root == null || b.Root.WasCollected) return;
            if (!b.Root.activeSelf) { b.Root.SetActive(true); Note("art root was inactive"); }
            if (!b.Root.activeInHierarchy) Note("art root's parent hierarchy is inactive");
            foreach (var r in b.Root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r.forceRenderingOff) { r.forceRenderingOff = false; Note($"'{r.name}' had rendering forced off"); }
                if (!r.enabled) { r.enabled = true; Note($"'{r.name}' renderer was disabled"); }
                if (!r.gameObject.activeSelf && b.Rounds != null && Array.IndexOf(b.Rounds, r.gameObject) < 0) { r.gameObject.SetActive(true); Note($"'{r.name}' was inactive"); }
            }
        }

        private static void Note(string what)
        {
            if (artFixes.Add(what)) LauncherLog.Info($"Art: {what}; turned back on.");
        }

        // ------------------------------------------------------------------ loading

        private static Load LoadOf(Cannon c, int tubes)
        {
            if (!loads.TryGetValue(c.Pointer, out var l) || l.Full == null || l.Full.Length != tubes)
            {
                l = new Load { Full = new bool[tubes] };
                for (int i = 0; i < tubes; i++) l.Full[i] = true;
                loads[c.Pointer] = l;
            }
            return l;
        }

        private static void ShowLoads(Block b)
        {
            var l = LoadOf(b.Cannon, b.Rounds.Length);
            for (int i = 0; i < b.Rounds.Length; i++)
                if (b.Rounds[i] != null && b.Rounds[i].activeSelf != l.Full[i]) b.Rounds[i].SetActive(l.Full[i]);
        }

        /// <summary>A round left this tube: show it empty, and fly its model with the projectile.</summary>
        internal static void Fired(Cannon cannon, LauncherSettings s, int tube, int projectileId, int kind)
        {
            try
            {
                bool heat = kind == AmmoKinds.HEAT;
                lastHeat[cannon.Pointer] = heat;
                int tubes = Math.Max(1, s.EffectiveSalvo);
                var l = LoadOf(cannon, tubes);
                int t = Math.Clamp(tube, 0, tubes - 1);
                if (l.Full[t]) { l.Full[t] = false; l.Emptied.Enqueue(t); }
                if (blocks.TryGetValue(cannon.Pointer, out var b)) ShowLoads(b);
                Launch(cannon, s, projectileId, heat);
            }
            catch (Exception e) { LauncherLog.Error($"Art: fire update failed: {e.Message}"); }
        }

        /// <summary>A reload finished: refill the tubes fired longest ago.</summary>
        internal static void Loaded(Cannon cannon, int rounds)
        {
            if (cannon == null || !loads.TryGetValue(cannon.Pointer, out var l)) return;
            for (int i = 0; i < rounds && l.Emptied.Count > 0; i++) l.Full[l.Emptied.Dequeue()] = true;
            if (blocks.TryGetValue(cannon.Pointer, out var b)) ShowLoads(b);
        }

        // ------------------------------------------------------------------ in flight

        private static void Launch(Cannon cannon, LauncherSettings s, int id, bool heat)
        {
            float cal = LauncherRuntime.CalibreOf(cannon);
            if (cal <= 0f) return;
            var pick = MissileArt.For(s, cal, heat);
            var art = MissileArt.Get(pick.Flight);
            if (art == null) return;
            // Same size as the loaded round (scaled to its folded model's length).
            var loadedArt = MissileArt.Get(pick.Missile) ?? art;
            float axial = LauncherGeometry.RoundLength(s, cal) / Math.Max(0.1f, loadedArt.MaxZ - loadedArt.MinZ);
            var go = MissileArt.Spawn(art, null, "AmmoOverhaul_Missile " + id, cannon.gameObject.layer);
            go.transform.localScale = new Vector3(cal, cal, axial);
            var f = new Flying { Go = go, NoseZ = art.MaxZ * axial };
            flying[id] = f;
            Place(id, f);
            LauncherAudio.PlayLaunch(go.transform.position + go.transform.forward * f.NoseZ);
            f.Loop = LauncherAudio.StartLoop(go);
            f.LoopVolume = LauncherAudio.LoopFull;
            var spec = MissileSpec.For(s, cal);
            f.BurnOut = Time.time + spec.BurnTime;
            f.MaxSpeed = Math.Max(1f, spec.MaxSpeed);
            if (s.Guidance == Guidance.Rocket) f.FadeTime = 1.5f;
        }

        private static bool Place(int id, Flying f)
        {
            if (f.Go == null || f.Go.WasCollected) return false;
            if (!ProjectileKill.TryReadMotion(id, out Vector3 p, out Vector3 v)) return false;
            if (v.sqrMagnitude > 1e-4f)
            {
                var rot = Quaternion.LookRotation(v.normalized);
                f.Go.transform.SetPositionAndRotation(p - rot * Vector3.forward * f.NoseZ, rot);
            }
            f.Speed = v.magnitude;
            return true;
        }

        /// <summary>
        /// The motor loop's level follows the round's speed (quiet as it leaves the tube under the launch
        /// sound, full at top speed), smoothed, and dies away at burnout (0.4 s; 1.5 s after a rocket's short burn).
        /// </summary>
        private static void Fade(Flying f)
        {
            var src = f.Loop;
            if (src == null || src.WasCollected) return;
            float k = Mathf.Clamp01(1f - (Time.time - f.BurnOut) / f.FadeTime);
            if (k <= 0f)
            {
                LauncherAudio.Destroy(src);
                f.Loop = null;
                LauncherAudio.LoopVoices = Math.Max(0, LauncherAudio.LoopVoices - 1);
                return;
            }
            float target = Mathf.Sqrt(Mathf.Clamp01(f.Speed / f.MaxSpeed));
            f.Level = Mathf.Lerp(f.Level, target, 1f - Mathf.Exp(-Time.deltaTime * 6f));
            LauncherAudio.SetLevel(src, f.LoopVolume, f.Level * k);
        }

        /// <summary>Every frame: move flying models, drop finished ones, keep the vanilla block hidden.</summary>
        /// <summary>Diagnostics: each launcher's art block, whether it still exists and how much of it is drawn.</summary>
        internal static string Status()
        {
            if (blocks.Count == 0) return "no blocks";
            var sb = new System.Text.StringBuilder();
            foreach (var kv in blocks)
            {
                var b = kv.Value;
                try
                {
                    if (b.Root == null || b.Root.WasCollected) { sb.Append("[root gone] "); continue; }
                    int n = 0, drawn = 0;
                    foreach (var r in b.Root.GetComponentsInChildren<Renderer>(true)) { n++; if (r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy) drawn++; }
                    var p = b.Root.transform.parent;
                    sb.Append($"[{(b.Cannon != null ? b.Cannon.name : "?")}: {drawn}/{n} drawn, active {b.Root.activeInHierarchy}, parent {(p != null ? p.name : "none")}, at {b.Root.transform.position}, scale {b.Root.transform.lossyScale}] ");
                }
                catch (Exception e) { sb.Append($"[{e.Message}] "); }
            }
            return sb.ToString();
        }

        internal static void Tick()
        {
            if (flying.Count > 0)
            {
                List<int> gone = null;
                foreach (var kv in flying)
                {
                    bool keep;
                    try { keep = Place(kv.Key, kv.Value); Fade(kv.Value); } catch { keep = false; }
                    if (!keep) (gone ??= new()).Add(kv.Key);
                }
                if (gone != null)
                    foreach (int id in gone)
                    {
                        try { var g = flying[id].Go; if (g != null && !g.WasCollected) UnityEngine.Object.Destroy(g); } catch { }
                        if (flying[id].Loop != null) { LauncherAudio.Forget(flying[id].Loop); LauncherAudio.LoopVoices = Math.Max(0, LauncherAudio.LoopVoices - 1); }
                        flying.Remove(id);
                    }
            }
            if (blocks.Count == 0 || Time.unscaledTime < nextHide) return;
            nextHide = Time.unscaledTime + 0.25f;
            List<IntPtr> dead = null;
            List<Block> lost = null;
            foreach (var kv in blocks)
            {
                var b = kv.Value;
                if (b.Root == null || b.Root.WasCollected || b.Cannon == null || b.Cannon.WasCollected) { (dead ??= new()).Add(kv.Key); continue; }
                // The block's pieces have been taken away under it (seen in battle: the root left with no renderers): make it again.
                bool empty = false;
                try { empty = b.Root.GetComponentsInChildren<Renderer>(true).Length == 0; } catch { }
                if (empty) { if (!nextRepair.TryGetValue(kv.Key, out float due) || Time.unscaledTime >= due) { nextRepair[kv.Key] = Time.unscaledTime + 2f; (lost ??= new()).Add(b); } continue; }
                HideVanilla(b);
            }
            if (dead != null) foreach (var k in dead) { blocks.Remove(k); loads.Remove(k); }
            if (lost != null)
                foreach (var b in lost)
                {
                    try
                    {
                        int kids = b.Root.transform.childCount;
                        if (repairs++ < 12) LauncherLog.Info($"Art: the block on '{b.Cannon.name}' had lost its pieces ({kids} child object(s) left); rebuilt.");
                        Build(b.Cannon, b.Model, b.Cannon.Blueprint);
                    }
                    catch (Exception e) { LauncherLog.Error($"Art rebuild failed: {e.Message}"); }
                }
        }

        private static int repairs;
        private static readonly Dictionary<IntPtr, float> nextRepair = new();
    }
}
