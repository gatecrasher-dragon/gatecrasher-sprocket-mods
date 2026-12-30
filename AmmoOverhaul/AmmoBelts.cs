using System;
using System.Collections.Generic;
using AmmoOverhaul.Belts;
using BepInEx.Configuration;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using UnityEngine;
using N = System.Numerics;

namespace AmmoOverhaul
{
    /// <summary>
    /// The belt of an ammo box (magazine style Belt), user 2026-12-29:
    ///  - it always leaves the box forward (the box's +z, from the top of its front); the player turns the box to send
    ///    it another way. The belt itself cannot be grabbed;
    ///  - it may meet the gun from any side (cannons cannot be rolled in the game); only the last round must lie along
    ///    the bore;
    ///  - it cannot clip armour, another part, another belt or itself;
    ///  - two boxes may feed one gun (AutocannonFeed swaps between them with no reload).
    /// The path comes from BeltPath, solved in the breech's own frame. In the designer it is solved again whenever the
    /// box or the gun moves, with the clearance test. In battle it is solved once without it (battle colliders are not
    /// the designer's), then follows the gun at the angle found, a few times a second while the gun moves.
    /// The rounds drawn are copies of the box's own round models; they are not part of its stock.
    /// </summary>
    internal static class AmmoBelts
    {
        internal static ConfigEntry<bool> Clearance, Follow;

        internal static void Bind(ConfigFile config)
        {
            Clearance = config.Bind("Autocannon", "Belt clearance check", true, "An ammo box's belt may not pass through armour or other parts (checked in the designer).");
            Follow = config.Bind("Autocannon", "Belt follows the gun in battle", true, "Off: the belt is drawn once when the vehicle spawns and left as it is.");
        }

        internal const string BeltName = "AmmoOverhaul belt";

        internal sealed class Belt
        {
            public AmmoRack Rack;
            public Magazines.Layout Layout;
            public int Nose;
            public Quaternion BaseRot;
            public Transform Host;
            public AmmoRackModel Model;
            public Cannon Cannon;
            public Transform Breech;
            public GameObject Go;
            public readonly List<Transform> Rounds = new();
            public readonly List<Transform> Links = new();
            public BeltPath.Result Result;
            public bool Solved, Battle;
            public string Key, Blocker;
            public CannonBreech BreechPart;
            public float Angle = 180f, Flip = 1f, Lo = float.NaN, Hi = float.NaN, FullLo, FullHi;
            /// <summary>The mount's own azimuth and the turret's traverse the belt fits over (NaN: not limited or not checked).</summary>
            public float AzLo = float.NaN, AzHi = float.NaN, AzFullLo, AzFullHi, TurLo = float.NaN, TurHi = float.NaN;
            public bool TurOnBox;
            public bool Verdict;
            /// <summary>The belt fits at rest but not over the whole elevation range.</summary>
            public bool Limited => !float.IsNaN(Lo) && !float.IsNaN(Hi) && (Lo > FullLo + 0.05f || Hi < FullHi - 0.05f);
            public bool AzLimited => !float.IsNaN(AzLo) && !float.IsNaN(AzHi) && (AzLo > AzFullLo + 0.05f || AzHi < AzFullHi - 0.05f);
            public string Held => (Limited ? $"; elevation held to {Lo:0.#} to {Hi:0.#} deg" : "") + (AzLimited ? $"; azimuth held to {AzLo:0.#} to {AzHi:0.#} deg" : "") + (!float.IsNaN(TurLo) ? $"; traverse held to {TurLo:0.#} to {TurHi:0.#} deg" : "");
            public float Next, NextFull;
            public bool Valid => Solved && Result != null && Result.Valid;
            public string State => !Solved ? "-" : Cannon == null ? "no gun" : Result == null ? "-" :
                Result.Valid ? $"fits, {Result.Rounds.Count} rounds" + Held : Result.Why + (Result.Issue == BeltPath.Issue.Blocked && Blocker != null ? $" ({Blocker})" : "");
        }

        private static readonly Dictionary<IntPtr, Belt> belts = new();
        private static readonly List<IntPtr> dead = new();

        internal static Belt Of(AmmoRack rack)
        {
            try { return rack != null && belts.TryGetValue(rack.Pointer, out var b) ? b : null; } catch { return null; }
        }

        /// <summary>Whether this magazine may feed its gun: any magazine but an ammo box, or an ammo box whose belt fits.</summary>
        internal static bool Feeds(AmmoRack rack)
        {
            try
            {
                if (rack == null) return false;
                if (Magazines.StyleOf(rack.shellSlotBlueprintSlot?.Blueprint) != MagazineStyle.Belt) return true;
                var b = Of(rack);
                if (b == null) return false;
                if (!b.Solved) Update(b, true);
                return b.Valid;
            }
            catch { return false; }
        }

        internal static void Register(AmmoRack rack, Magazines.Layout l, int nose, Quaternion baseRot, Transform host, AmmoRackModel model)
        {
            if (!belts.TryGetValue(rack.Pointer, out var b)) belts[rack.Pointer] = b = new Belt { Rack = rack };
            b.Layout = l; b.Nose = nose; b.BaseRot = baseRot; b.Host = host; b.Model = model;
            b.Battle = RackLod.InBattle(rack);
            b.Key = null; b.Next = 0f; b.NextFull = 0f;
            Clear(b); // the round models were rebuilt: copy them afresh
        }

        internal static void Remove(AmmoRack rack)
        {
            if (rack == null || !belts.TryGetValue(rack.Pointer, out var b)) return;
            try { if (b.Go != null) UnityEngine.Object.Destroy(b.Go); } catch { }
            belts.Remove(rack.Pointer);
            LoadingPosition.ClearLimits(rack.Pointer.ToInt64());
            try { var bp = rack.Blueprint; if (bp != null) Saved.Remove(bp.Pointer); } catch { }
        }

        private static void Clear(Belt b)
        {
            try { if (b.Go != null) UnityEngine.Object.Destroy(b.Go); } catch { }
            b.Go = null; b.Rounds.Clear(); b.Links.Clear();
        }

        internal static void Tick()
        {
            if (belts.Count == 0) return;
            dead.Clear();
            foreach (var kv in belts)
            {
                var b = kv.Value;
                bool alive = false;
                try { alive = b.Rack != null && b.Host != null && b.Rack.gameObject != null; } catch { }
                if (!alive) { dead.Add(kv.Key); continue; }
                try { Update(b, false); }
                catch (Exception e) { Plugin.Verb($"Belt update failed: {e.Message}"); b.Next = Time.unscaledTime + 2f; }
            }
            foreach (var k in dead) { try { if (belts[k].Go != null) UnityEngine.Object.Destroy(belts[k].Go); } catch { } belts.Remove(k); }
        }

        private static N.Vector3 V(Vector3 v) => new(v.x, v.y, v.z);
        private static Vector3 U(N.Vector3 v) => new(v.X, v.Y, v.Z);

        private static void FindGun(Belt b)
        {
            b.Cannon = null; b.Breech = null;
            var root = b.Rack.VehicleRoot;
            if (root == null) return;
            float best = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Cannon>(true))
            {
                try
                {
                    if (c == null || c.ShellSizeBlueprintID != b.Rack.ShellSizeBlueprintID || !Autocannons.Is(c)) continue;
                    var br = c.GetComponentInChildren<CannonBreech>(true);
                    if (br == null) continue;
                    float d = (br.transform.position - b.Host.position).sqrMagnitude;
                    if (d < best) { best = d; b.Cannon = c; b.Breech = br.transform; b.BreechPart = br; }
                }
                catch { }
            }
        }

        /// <summary>Saved with the rack (designer verdict, for battle): fits, arrival angle, which way round the rounds lie, usable elevation.</summary>
        internal sealed class Verdict { public bool Valid, TurOnBox; public float Angle, Flip = 1f, Lo = float.NaN, Hi = float.NaN, AzLo = float.NaN, AzHi = float.NaN, TurLo = float.NaN, TurHi = float.NaN; }
        internal const string SaveKey = "ammoOverhaulBelt";
        internal static readonly Dictionary<IntPtr, Verdict> Saved = new();   // AmmoRackBlueprint pointer

        internal static string Serialize(Verdict v)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            string F(float f) => f.ToString("0.##", c);
            return $"{(v.Valid ? 1 : 0)};{v.Angle.ToString("0.#", c)};{(v.Flip < 0 ? -1 : 1)};{F(v.Lo)};{F(v.Hi)};{F(v.AzLo)};{F(v.AzHi)};{F(v.TurLo)};{F(v.TurHi)};{(v.TurOnBox ? 1 : 0)}";
        }

        internal static Verdict Parse(string text)
        {
            try
            {
                var c = System.Globalization.CultureInfo.InvariantCulture;
                var p = text.Split(';');
                if (p.Length < 5) return null;
                var v = new Verdict { Valid = p[0] == "1", Angle = float.Parse(p[1], c), Flip = p[2] == "-1" ? -1f : 1f, Lo = float.Parse(p[3], c), Hi = float.Parse(p[4], c) };
                if (p.Length >= 10) { v.AzLo = float.Parse(p[5], c); v.AzHi = float.Parse(p[6], c); v.TurLo = float.Parse(p[7], c); v.TurHi = float.Parse(p[8], c); v.TurOnBox = p[9] == "1"; }
                return v;
            }
            catch { return null; }
        }

        private static void Update(Belt b, bool now)
        {
            float t = Time.unscaledTime;
            if (!now && t < b.Next) return;
            bool follow = !b.Battle || Follow == null || Follow.Value;
            b.Next = t + (b.Battle ? 0.1f : 0.25f);
            if (b.Battle && b.Solved && !follow) { Show(b); return; }
            if (b.Cannon == null || b.Breech == null) FindGun(b);
            if (b.Breech == null) { b.Solved = true; b.Result = null; if (b.Go != null) b.Go.SetActive(false); b.Next = t + 1f; return; }

            var l = b.Layout;
            var frame = b.Breech;
            if (!AutocannonFeed.LocalBox(frame, frame, null, out var lo, out var hi)) return;
            float zMid = 0.5f * (lo.z + hi.z);
            // The muzzle is on the far side of the transform from the breech's body.
            var bore = new N.Vector3(0, 0, zMid <= 0f ? 1f : -1f);
            var feed = new N.Vector3(0, 0, zMid);
            float halfX = Math.Max(Math.Abs(lo.x), Math.Abs(hi.x)), halfY = Math.Max(Math.Abs(lo.y), Math.Abs(hi.y));

            // The box's end, in the breech's frame: the belt leaves forward over the low front wall.
            float rd = l.RoundDia;
            Vector3 mouth = b.Host.TransformPoint(new Vector3(0f, l.Size.y - 0.8f * rd, l.Size.z / 2f + 0.6f * rd));
            var boxPos = V(frame.InverseTransformPoint(mouth));
            var boxDir = V(frame.InverseTransformDirection(b.Host.forward));
            var boxAxis = V(frame.InverseTransformDirection(b.Host.right));

            string key = $"{boxPos.X:0.000},{boxPos.Y:0.000},{boxPos.Z:0.000};{boxDir.X:0.00},{boxDir.Y:0.00},{boxDir.Z:0.00};{boxAxis.X:0.00},{boxAxis.Y:0.00},{boxAxis.Z:0.00};{rd:0.0000};{l.RoundLen:0.000};{halfX:0.000};{halfY:0.000}";
            if (key == b.Key && b.Solved && (b.Battle || t < b.NextFull)) { Show(b); return; }
            b.Key = key;
            b.NextFull = t + 2f; // the designer looks again every two seconds: another part may have moved into the way

            // Battle: the designer's verdict, saved with the rack, stands; a vehicle saved before belts gets one search.
            Verdict saved = null;
            if (b.Battle && !b.Solved)
            {
                try { var bp = b.Rack.Blueprint; if (bp != null) Saved.TryGetValue(bp.Pointer, out saved); } catch { }
                if (saved != null) { b.Angle = saved.Angle; b.Flip = saved.Flip; b.Lo = saved.Lo; b.Hi = saved.Hi; b.AzLo = saved.AzLo; b.AzHi = saved.AzHi; b.TurLo = saved.TurLo; b.TurHi = saved.TurHi; b.TurOnBox = saved.TurOnBox; }
            }
            bool full = !b.Battle || (!b.Solved && saved == null);

            BeltPath.Space space = null;
            if (!b.Battle)
            {
                space = SpaceFor(b, frame, null, Quaternion.identity, null);
            }

            BeltPath.Result best = null;
            if (full)
            {
                // The rounds may lie either way round in the box: take whichever belt is better.
                foreach (float flip in new[] { 1f, -1f })
                {
                    var box = new BeltPath.End { Pos = boxPos, Dir = boxDir, Axis = boxAxis * flip };
                    var r = BeltPath.SolveAround(box, feed, bore, N.Vector3.UnitY, halfX, halfY, rd, l.RoundLen, space);
                    if (r == null) continue;
                    if (best == null || (r.Valid && !best.Valid) || (r.Valid == best.Valid && (r.Valid ? r.Length < best.Length - 1e-4f : r.Strain < best.Strain))) { best = r; b.Flip = flip; }
                }
                if (best != null) b.Angle = best.Angle;
            }
            else
            {
                var box = new BeltPath.End { Pos = boxPos, Dir = boxDir, Axis = boxAxis * b.Flip };
                best = BeltPath.Solve(box, BeltPath.GunEnd(feed, bore, N.Vector3.UnitY, halfX, halfY, rd, b.Angle), rd, l.RoundLen);
                if (best != null) best.Angle = b.Angle;
            }
            bool first = !b.Solved;
            string was = b.Solved ? b.State : null;
            // In battle the belt was judged when it was first drawn (or in the designer): a later pose only redraws it.
            if (b.Battle && best != null)
            {
                if (first) { if (saved != null) best.Valid = saved.Valid; b.Verdict = best.Valid; }
                else best.Valid = b.Verdict;
            }
            b.Result = best; b.Solved = true;

            if (!b.Battle)
            {
                b.Lo = b.Hi = b.AzLo = b.AzHi = b.TurLo = b.TurHi = float.NaN;
                if (best != null && best.Valid) Range(b, mouth, feed, bore, halfX, halfY);
                Save(b);
            }
            else if (first) Limit(b);
            if (first || was != b.State) Plugin.Logger.LogInfo($"Ammo box belt '{b.Rack.name}': {b.State}{(best != null ? $", meets the gun at {best.Angle:0} deg" : "")}.");
            Draw(b);
            Show(b);
        }

        /// <summary>What the belt must clear. With a pivot, the belt is tested as it lies with the gun turned by that rotation in the pivot's frame; what moves with the gun is then no obstacle.</summary>
        private static BeltPath.Space SpaceFor(Belt b, Transform frame, Transform pivot, Quaternion turn, Transform moving)
        {
            var space = new BeltPath.Space();
            foreach (var other in belts.Values)
                if (other != b && other.Valid && other.Breech != null && other.Breech.Pointer == frame.Pointer && other.Rack.Pointer.ToInt64() < b.Rack.Pointer.ToInt64())
                    space.Belts.Add((other.Result, other.Layout.RoundDia, other.Layout.RoundLen));
            if (Clearance == null || Clearance.Value)
            {
                b.Blocker = null;
                if (pivot == null) space.Blocked = (p, q, rad) => Blocked(b, frame.TransformPoint(U(p)), frame.TransformPoint(U(q)), rad, null);
                else
                {
                    Vector3 W(N.Vector3 p) => pivot.TransformPoint(turn * pivot.InverseTransformPoint(frame.TransformPoint(U(p))));
                    space.Blocked = (p, q, rad) => Blocked(b, W(p), W(q), rad, moving);
                }
            }
            return space;
        }

        /// <summary>
        /// Where the belt still fits as the gun moves (user, 2026-12-29: checked across the whole range of elevation
        /// and of traverse; the player is warned, and in battle the motion is held to this range the way the loading
        /// angle holds the gun). Each motion is stepped outward from rest until the belt no longer fits, at the angle
        /// and round direction of the rest belt. The gun's own parts are not obstacles to it (the user's decision).
        ///  - elevation and the mount's own azimuth: about the trunnion (the box taken to stay still);
        ///  - turret traverse: when the box and the gun are not carried by the same turret ring.
        /// </summary>
        private static void Range(Belt b, Vector3 mouthWorld, N.Vector3 feed, N.Vector3 bore, float halfX, float halfY)
        {
            var frame = b.Breech; var l = b.Layout;
            // pivot: the frame the motion turns in; turn(a): the gun's rotation in it at a degrees from rest.
            void Sweep(Transform pivot, Transform moving, Func<float, Quaternion> turn, float min, float max, float step, out float lo, out float hi)
            {
                bool Fits(float a)
                {
                    var q = turn(a); var back = Quaternion.Inverse(q);
                    Vector3 P(Vector3 w) => frame.InverseTransformPoint(pivot.TransformPoint(back * pivot.InverseTransformPoint(w)));
                    Vector3 D(Vector3 d) => frame.InverseTransformDirection(pivot.TransformDirection(back * pivot.InverseTransformDirection(d)));
                    var box = new BeltPath.End { Pos = V(P(mouthWorld)), Dir = V(D(b.Host.forward)), Axis = V(D(b.Host.right)) * b.Flip };
                    var r = BeltPath.Solve(box, BeltPath.GunEnd(feed, bore, N.Vector3.UnitY, halfX, halfY, l.RoundDia, b.Angle), l.RoundDia, l.RoundLen, SpaceFor(b, frame, pivot, q, moving));
                    return r != null && r.Valid;
                }
                float rest = Mathf.Clamp(0f, min, max);
                lo = rest; hi = rest;
                for (float e = rest - step; ; e -= step) { float a = Math.Max(e, min); if (!Fits(a)) break; lo = a; if (a <= min) break; }
                for (float e = rest + step; ; e += step) { float a = Math.Min(e, max); if (!Fits(a)) break; hi = a; if (a >= max) break; }
            }
            try
            {
                var zone = LoadingZone.Of(b.BreechPart);
                var areaPart = zone?.Area;
                if (areaPart != null)
                {
                    var area = areaPart.transform;
                    var k = areaPart.constraints;
                    float yMin = Math.Min(k.YMin, k.YMax), yMax = Math.Max(k.YMin, k.YMax);
                    if (yMax - yMin > 0.01f)
                    {
                        Sweep(area, b.Cannon.transform, a => Quaternion.Euler(-a, 0f, 0f), yMin, yMax, Math.Max(1f, (yMax - yMin) / 16f), out b.Lo, out b.Hi);
                        b.FullLo = yMin; b.FullHi = yMax;
                    }
                    float xMin = Math.Min(k.XMin, k.XMax), xMax = Math.Max(k.XMin, k.XMax);
                    if (xMax - xMin > 0.01f && xMax - xMin < 359f)
                    {
                        Sweep(area, b.Cannon.transform, a => Quaternion.Euler(0f, a, 0f), xMin, xMax, Math.Max(1f, (xMax - xMin) / 16f), out b.AzLo, out b.AzHi);
                        b.AzFullLo = xMin; b.AzFullHi = xMax;
                    }
                }
            }
            catch (Exception e) { Plugin.Verb($"Belt elevation check failed: {e.Message}"); }
            try
            {
                if (!Rings(b, out var gunRing, out var boxRing)) return;
                // The gun's turret turns under a still box, or the box's turret turns away from a still gun.
                var ring = gunRing ?? boxRing;
                var ct = ring.ControlledTransform.transform;
                float sign = gunRing != null ? 1f : -1f;
                Sweep(ct, gunRing != null ? ct : null, a => Quaternion.AngleAxis(sign * a, Vector3.up), -180f, 180f, 7.5f, out float tl, out float th);
                if (tl > -179f || th < 179f) { b.TurLo = tl; b.TurHi = th; b.TurOnBox = gunRing == null; }
            }
            catch (Exception e) { Plugin.Verb($"Belt traverse check failed: {e.Message}"); }
        }

        /// <summary>The turret rings that turn the gun and the box apart: false when the same ring (or none) carries both.</summary>
        private static bool Rings(Belt b, out Sprocket.Vehicles.Turrets.TraverseMotor gunRing, out Sprocket.Vehicles.Turrets.TraverseMotor boxRing)
        {
            gunRing = null; boxRing = null;
            var root = b.Rack.VehicleRoot;
            if (root == null || b.Cannon == null) return false;
            var motors = root.GetComponentsInChildren<Sprocket.Vehicles.Turrets.TraverseMotor>(true);
            Sprocket.Vehicles.Turrets.TraverseMotor Outer(Transform part, Transform other)
            {
                // The outermost ring that carries the part but not the other: its turning moves them apart.
                Sprocket.Vehicles.Turrets.TraverseMotor best = null;
                foreach (var m in motors)
                {
                    var ct = m?.ControlledTransform;
                    if (ct == null || !part.IsChildOf(ct.transform) || other.IsChildOf(ct.transform)) continue;
                    if (best == null || best.ControlledTransform.transform.IsChildOf(ct.transform)) best = m;
                }
                return best;
            }
            gunRing = Outer(b.Cannon.transform, b.Rack.transform);
            boxRing = gunRing == null ? Outer(b.Rack.transform, b.Cannon.transform) : null;
            return gunRing != null || boxRing != null;
        }

        private static void Save(Belt b)
        {
            try
            {
                var bp = b.Rack.Blueprint;
                if (bp == null) return;
                var v = new Verdict { Valid = b.Valid, Angle = b.Angle, Flip = b.Flip, Lo = b.Lo, Hi = b.Hi, AzLo = b.AzLo, AzHi = b.AzHi, TurLo = b.TurLo, TurHi = b.TurHi, TurOnBox = b.TurOnBox };
                string text = Serialize(v);
                if (Saved.TryGetValue(bp.Pointer, out var old) && Serialize(old) == text) return;
                Saved[bp.Pointer] = v;
                try { bp.MarkModified(); } catch { }
            }
            catch { }
        }

        /// <summary>Battle: hold the gun's elevation, the mount's azimuth and the turret's traverse to where the belt fits.</summary>
        private static void Limit(Belt b)
        {
            if (!b.Valid || b.Cannon == null) return;
            long key = b.Rack.Pointer.ToInt64();
            string name = b.Cannon.name;
            var drive = LoadingPosition.DriveOf(b.Cannon);
            if (drive != null)
            {
                if (!float.IsNaN(b.Lo) && !float.IsNaN(b.Hi)) LoadingPosition.SetAxisLimit(key, $"elevation of '{name}'", () => drive.disposed ? -1 : drive.elevationHandle, b.Lo, b.Hi, false);
                if (!float.IsNaN(b.AzLo) && !float.IsNaN(b.AzHi)) LoadingPosition.SetAxisLimit(key + 1, $"azimuth of '{name}'", () => drive.disposed ? -1 : drive.azimuthHandle, b.AzLo, b.AzHi, false);
            }
            if (!float.IsNaN(b.TurLo) && !float.IsNaN(b.TurHi) && Rings(b, out var gunRing, out var boxRing))
            {
                var ring = b.TurOnBox ? boxRing : gunRing;
                var raw = ring != null ? ring.behaviour : null;
                var turret = raw != null ? new Il2CppSystem.Object(raw.Pointer).TryCast<Sprocket.Vehicles.Weapons.TurretBehaviour>() : null;
                if (turret != null) LoadingPosition.SetAxisLimit(key + 2, $"traverse of the turret {(b.TurOnBox ? "carrying the ammo box" : $"of '{name}'")}", () => ring == null ? -1 : turret.physicsHandle, b.TurLo, b.TurHi, true);
            }
        }

        /// <summary>Whether anything on the vehicle but the box, the breech and what moves with the gun lies in a round's way.</summary>
        private static bool Blocked(Belt b, Vector3 p, Vector3 q, float radius, Transform moving)
        {
            try
            {
                var hits = Physics.OverlapCapsule(p, q, radius * 0.9f, ~0, QueryTriggerInteraction.Ignore);
                if (hits == null) return false;
                var root = b.Rack.VehicleRoot != null ? b.Rack.VehicleRoot.transform : null;
                for (int i = 0; i < hits.Length; i++)
                {
                    var c = hits[i];
                    if (c == null) continue;
                    var tr = c.transform;
                    if (tr.IsChildOf(b.Rack.transform) || tr.IsChildOf(b.Breech)) continue;
                    if (moving != null && tr.IsChildOf(moving)) continue; // what moves with the gun is no obstacle to it
                    if (root != null && !tr.IsChildOf(root)) continue;
                    b.Blocker = c.gameObject.name;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void Show(Belt b)
        {
            if (b.Go == null) return;
            bool on = b.Result != null && b.Result.Rounds.Count > 0;
            try { if (on && b.Battle) { var beh = b.Rack.behaviour; if (beh != null && beh.AmountStored <= 0) on = false; } } catch { }
            if (b.Go.activeSelf != on) b.Go.SetActive(on);
        }

        private static Mesh cube;

        private static Mesh Cube()
        {
            if (cube != null) return cube;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var tr = new List<int>();
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            for (int a = 0; a < 3; a++)
                foreach (float s in new[] { 1f, -1f })
                {
                    Vector3 nn = axes[a] * s, u = axes[(a + 1) % 3], w = axes[(a + 2) % 3];
                    if (s < 0) (u, w) = (w, u);
                    int i = v.Count;
                    v.Add((nn - u - w) * 0.5f); v.Add((nn + u - w) * 0.5f); v.Add((nn + u + w) * 0.5f); v.Add((nn - u + w) * 0.5f);
                    for (int k = 0; k < 4; k++) n.Add(nn);
                    tr.Add(i); tr.Add(i + 1); tr.Add(i + 2); tr.Add(i); tr.Add(i + 2); tr.Add(i + 3);
                }
            cube = new Mesh { name = "AmmoOverhaul belt link", hideFlags = HideFlags.DontUnloadUnusedAsset };
            cube.vertices = v.ToArray(); cube.normals = n.ToArray(); cube.triangles = tr.ToArray();
            cube.RecalculateBounds();
            return cube;
        }

        /// <summary>A copy of one of the box's round models, with nothing on it but what draws it.</summary>
        private static Transform CopyRound(Belt b, int fireOrder)
        {
            var layout = b.Model?.shellVisualizations?.layout;
            if (layout == null || layout.Length == 0) return null;
            int n = Math.Min(layout.Length, b.Layout.Capacity);
            var src = layout[n - 1 - (fireOrder % n)]; // the highest index fires first
            if (src == null) return null;
            var go = UnityEngine.Object.Instantiate(src.gameObject, b.Go.transform, false);
            go.name = "belt round";
            go.hideFlags = HideFlags.DontSave;
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                if (c.TryCast<Transform>() != null || c.TryCast<MeshFilter>() != null || c.TryCast<MeshRenderer>() != null) continue;
                try { UnityEngine.Object.DestroyImmediate(c); } catch { }
            }
            foreach (var tr in go.GetComponentsInChildren<Transform>(true)) if (!tr.gameObject.activeSelf) tr.gameObject.SetActive(true);
            go.transform.localScale = src.localScale;
            return go.transform;
        }

        private static void Draw(Belt b)
        {
            var res = b.Result;
            if (res == null || res.Rounds.Count == 0) { if (b.Go != null) b.Go.SetActive(false); return; }
            if (b.Go == null)
            {
                b.Go = new GameObject(BeltName) { hideFlags = HideFlags.DontSave };
                b.Go.transform.SetParent(b.Host, false);
                b.Go.layer = b.Host.gameObject.layer;
            }
            int n = res.Rounds.Count;
            while (b.Rounds.Count > n) { var last = b.Rounds[^1]; b.Rounds.RemoveAt(b.Rounds.Count - 1); if (last != null) UnityEngine.Object.Destroy(last.gameObject); }
            while (b.Rounds.Count < n)
            {
                var tr = CopyRound(b, b.Rounds.Count);
                if (tr == null) break;
                b.Rounds.Add(tr);
            }
            var mats = MagazineArt.MaterialsFor(MagazineStyle.Belt);
            int links = Math.Max(0, n - 1) * 2;
            while (b.Links.Count > links) { var last = b.Links[^1]; b.Links.RemoveAt(b.Links.Count - 1); if (last != null) UnityEngine.Object.Destroy(last.gameObject); }
            while (b.Links.Count < links)
            {
                var go = new GameObject("belt link") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(b.Go.transform, false);
                go.layer = b.Go.layer;
                go.AddComponent<MeshFilter>().sharedMesh = Cube();
                var mr = go.AddComponent<MeshRenderer>();
                try { if (RackAssets.Ready) mr.renderingLayerMask = RackAssets.RenderingLayerMask; } catch { }
                if (mats != null && mats[0] != null) mr.sharedMaterial = mats[0];
                b.Links.Add(go.transform);
            }

            var frame = b.Breech; var host = b.Host;
            var l = b.Layout;
            float L = l.RoundLen;
            Vector3 Local(N.Vector3 p) => host.InverseTransformPoint(frame.TransformPoint(U(p)));
            Vector3 LocalDir(N.Vector3 d) => host.InverseTransformDirection(frame.TransformDirection(U(d))).normalized;
            // Round j from the gun is the j-th to fire.
            for (int j = 0; j < b.Rounds.Count; j++)
            {
                var r = res.Rounds[n - 1 - j];
                var tr = b.Rounds[j];
                if (tr == null) continue;
                Vector3 c = Local(r.Pos), a = LocalDir(r.Axis), d = LocalDir(r.Dir);
                float len = Math.Abs(tr.localScale.z);
                if (len < 0.2f * L || len > 3f * L) len = L;
                Vector3 rear = c - a * (L * 0.5f);
                tr.localPosition = b.Nose > 0 ? rear : rear + a * len;
                tr.localRotation = Quaternion.LookRotation(a * b.Nose, d) * b.BaseRot;
            }
            float rad = l.RoundDia * 0.5f;
            var places = BeltPath.LinkPlaces(L, l.BodyLen);
            for (int k = 1; k < n; k++)
            {
                var q = res.Rounds[k - 1]; var r = res.Rounds[k];
                Vector3 qc = Local(q.Pos), rc = Local(r.Pos), qa = LocalDir(q.Axis), ra = LocalDir(r.Axis);
                for (int s = 0; s < 2; s++)
                {
                    var tr = b.Links[(k - 1) * 2 + s];
                    if (tr == null) continue;
                    float f = (s == 0 ? places.A : places.B) / L - 0.5f;
                    Vector3 p0 = qc + qa * (f * L), p1 = rc + ra * (f * L), along = p1 - p0;
                    float al = along.magnitude;
                    if (al < 1e-5f) continue;
                    Vector3 ax = (qa + ra).normalized, up = Vector3.Cross(along / al, ax).normalized;
                    tr.localPosition = (p0 + p1) * 0.5f + up * (rad * 0.92f);
                    tr.localRotation = Quaternion.LookRotation(ax, up);
                    tr.localScale = new Vector3(al, Math.Max(0.0015f, rad * 0.12f), places.Width);
                }
            }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(AmmoRackBlueprint), nameof(AmmoRackBlueprint.Save))]
    internal static class AmmoBeltSavePatch
    {
        private static void Postfix(AmmoRackBlueprint __instance, Sprocket.Blueprints.IBlueprintSerializer info)
        {
            try { if (AmmoBelts.Saved.TryGetValue(__instance.Pointer, out var v)) info.AddValue(AmmoBelts.SaveKey, AmmoBelts.Serialize(v)); }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Saving the belt verdict failed: {e.Message}"); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(AmmoRackBlueprint), nameof(AmmoRackBlueprint.Load))]
    internal static class AmmoBeltLoadPatch
    {
        private static void Postfix(AmmoRackBlueprint __instance, Sprocket.Blueprints.IBlueprintDeserializer info)
        {
            try
            {
                string text = LauncherData.ReadOptionalString(info, AmmoBelts.SaveKey);
                var v = text != null ? AmmoBelts.Parse(text) : null;
                if (v != null) AmmoBelts.Saved[__instance.Pointer] = v; else AmmoBelts.Saved.Remove(__instance.Pointer);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Loading the belt verdict failed: {e.Message}"); }
        }
    }
}
