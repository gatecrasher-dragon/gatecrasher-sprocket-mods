using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace AIOverhaul
{
    internal static class Util
    {
        internal const float MsToMph = 2.23694f;

        /// <summary>The design name: the game adds " (1)", " (2)" to copies of one design.</summary>
        internal static string Design(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            int open = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (open > 0 && name.EndsWith(")"))
            {
                bool digits = open + 2 < name.Length - 1;
                for (int i = open + 2; i < name.Length - 1 && digits; i++) digits = char.IsDigit(name[i]);
                if (digits) return name.Substring(0, open);
            }
            return name;
        }

        /// <summary>Log name that tells copies of one design apart: "M24 Heliot (1) #1-3" (team, vehicle).</summary>
        internal static string Tag(string name, int entityId) => $"{name} #{TeamOf(entityId)}-{entityId & 0xFF}";

        /// <summary>EntityID bytes: build, spawner, group, team.</summary>
        internal static int TeamOf(int entityId) => (entityId >> 24) & 0xFF;

        /// <summary>Which side of an object (position, forward) faces the viewer.</summary>
        internal static Side SideFacing(Vector3 pos, Vector3 forward, Vector3 viewer)
        {
            Vector3 to = viewer - pos; to.y = 0f;
            forward.y = 0f;
            if (to.sqrMagnitude < 0.01f || forward.sqrMagnitude < 0.0001f) return Side.Front;
            float a = Vector3.Angle(forward, to);
            return a <= 45f ? Side.Front : a >= 135f ? Side.Rear : Side.Side;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // What a tank (or its team) has learned: armour of enemy designs (§2b) and enemy guns (§2d).
    // ---------------------------------------------------------------------------------------------

    internal enum ReportKind : byte { Armour, Gun, Sighting }

    /// <summary>One finding, as it is passed between allies.</summary>
    internal struct Report
    {
        public ReportKind Kind;
        public string TargetDesign;   // Armour: the enemy design hit. Gun: the enemy design that fired.
        public string OwnDesign;      // Armour: the shooter's design. Gun: the design that was hit.
        public string Weapon, Ammo;   // Armour only
        public Side Side;
        public float Range, PenMm;    // PenMm: the round's penetration at that range (Armour; -1 unknown)
        public bool Penetrated;
        public int EnemyId;           // Sighting
        public Vector3 Position;      // Sighting
        public float Time;            // when it happened
        public float Due;             // when it reaches the team
        public string From;
    }

    internal sealed class Knowledge
    {
        /// <summary>Armour estimate of a design's side, in mm: blocked a round of BlockedBy, let through a round of PenBy.</summary>
        internal struct Armour { public float BlockedBy; public float PenBy; }
        /// <summary>Results of one weapon and ammo type of one design against one side of another design.</summary>
        internal struct Direct { public int Blocked, Pens; public float BlockedMinRange, PenMaxRange; }
        /// <summary>An enemy design's gun against one side of one of our designs.</summary>
        internal struct Gun { public int Blocked, Pens; public float BlockedMinRange, PenMaxRange; }

        public readonly Dictionary<(string, Side), Armour> ArmourOf = new();
        public readonly Dictionary<(string, Side, string, string, string), Direct> Results = new();
        public readonly Dictionary<(string, string, Side), Gun> Guns = new();
        public readonly Dictionary<int, (Vector3 Pos, float Time)> Sightings = new();
        public float LastSighting = -999f;

        internal void Apply(in Report r)
        {
            switch (r.Kind)
            {
                case ReportKind.Armour:
                {
                    var key = (r.TargetDesign, r.Side);
                    if (!ArmourOf.TryGetValue(key, out var a)) a = new Armour { BlockedBy = -1f, PenBy = float.MaxValue };
                    if (r.PenMm > 0f)
                    {
                        if (r.Penetrated) a.PenBy = Math.Min(a.PenBy, r.PenMm);
                        else a.BlockedBy = Math.Max(a.BlockedBy, r.PenMm);
                    }
                    ArmourOf[key] = a;
                    var dk = (r.TargetDesign, r.Side, r.OwnDesign, r.Weapon ?? "?", r.Ammo ?? "?");
                    if (!Results.TryGetValue(dk, out var d)) d = new Direct { BlockedMinRange = float.MaxValue, PenMaxRange = -1f };
                    if (r.Penetrated) { d.Pens++; d.PenMaxRange = Math.Max(d.PenMaxRange, r.Range); }
                    else { d.Blocked++; d.BlockedMinRange = Math.Min(d.BlockedMinRange, r.Range); }
                    Results[dk] = d;
                    break;
                }
                case ReportKind.Gun:
                {
                    var key = (r.TargetDesign, r.OwnDesign, r.Side);
                    if (!Guns.TryGetValue(key, out var g)) g = new Gun { BlockedMinRange = float.MaxValue, PenMaxRange = -1f };
                    if (r.Penetrated) { g.Pens++; g.PenMaxRange = Math.Max(g.PenMaxRange, r.Range); }
                    else { g.Blocked++; g.BlockedMinRange = Math.Min(g.BlockedMinRange, r.Range); }
                    Guns[key] = g;
                    break;
                }
                case ReportKind.Sighting:
                    if (!Sightings.TryGetValue(r.EnemyId, out var s) || s.Time < r.Time) Sightings[r.EnemyId] = (r.Position, r.Time);
                    if (r.Time > LastSighting) LastSighting = r.Time;
                    break;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Team: one per side. Shares findings between tanks that have a living commander (§2c).
    // ---------------------------------------------------------------------------------------------

    internal sealed class Team
    {
        private static readonly Dictionary<int, Team> all = new();

        public readonly int Id;
        public readonly Knowledge Know = new();
        public readonly List<Brain> Members = new();
        public int Active;
        private readonly List<Report> pending = new();
        private float nextUpdate;

        private Team(int id) { Id = id; }

        internal static Team Of(int id)
        {
            if (!all.TryGetValue(id, out var t)) all[id] = t = new Team(id);
            return t;
        }

        /// <summary>
        /// Every finding a tank passes to its allies goes through here (one place, so a future radio
        /// interception can hook in). Tanks without a living commander can never send.
        /// </summary>
        internal void Transmit(Brain from, Report r)
        {
            if (from == null || !from.CanShare) return;
            // TODO radio module (planned, not built yet): data travels through a radio fitted to the tank;
            // a destroyed radio cuts the tank off even with a living commander, and transmissions can be
            // intercepted here.
            // if (!from.HasWorkingRadio) return;
            r.From = from.Name;
            r.Due = Time.time + Math.Max(0f, Settings.ShareDelay.Value);
            if (pending.Count > 512) pending.RemoveAt(0);
            pending.Add(r);
        }

        /// <summary>Once per second: deliver findings that have arrived and recount the team.</summary>
        internal void Tick()
        {
            float now = Time.time;
            if (now < nextUpdate) return;
            nextUpdate = now + 1f;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (pending[i].Due > now) continue;
                var r = pending[i];
                pending.RemoveAt(i);
                Know.Apply(r);
                if (AiLog.On && r.Kind != ReportKind.Sighting)
                    AiLog.Info($"Team {Id}: {r.From} reports " + (r.Kind == ReportKind.Armour
                        ? $"{r.Ammo} from {r.OwnDesign} {(r.Penetrated ? "penetrated" : "was blocked by")} {r.TargetDesign} {r.Side.ToString().ToLower()} at {r.Range:0} m"
                        : $"{r.TargetDesign}'s gun {(r.Penetrated ? "penetrated" : "was blocked by")} {r.OwnDesign} {r.Side.ToString().ToLower()} at {r.Range:0} m") + ".");
            }
            Members.Clear();
            Active = 0;
            foreach (var b in Brain.All.Values)
            {
                if (b.TeamId != Id) continue;
                Members.Add(b);
                if (b.IsActive) Active++;
            }
            Coordinator.Tick(this);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The player's vehicle: never steered, aimed, fired or re-armed by this mod (§2e).
    // ---------------------------------------------------------------------------------------------

    internal static class Player
    {
        private static Sprocket.Gameplay.VehicleControl.VehicleController controller;
        private static float nextSearch = -10f, nextRead = -10f;
        private static IntPtr root;

        /// <summary>The root GameObject of the vehicle the player controls (refreshed at most once a second).</summary>
        internal static IntPtr Root
        {
            get
            {
                float now = Time.unscaledTime;
                if (now < nextRead) return root;
                nextRead = now + 1f;
                try
                {
                    if ((controller == null || controller.WasCollected) && now >= nextSearch)
                    {
                        nextSearch = now + 2f;
                        controller = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.VehicleControl.VehicleController>();
                    }
                    var go = controller == null ? null : new Sprocket.Vehicles.IVehicleController(controller.Pointer).ControlledVehicleGameObject;
                    root = go == null ? IntPtr.Zero : go.transform.root.gameObject.Pointer;
                }
                catch { root = IntPtr.Zero; }
                return root;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Cost meter: the mod's own time per frame, logged every 10 s (§1a).
    // ---------------------------------------------------------------------------------------------

    internal static class Cost
    {
        private static int frame = -1, startFrame = -1;
        private static long frameTicks, sumTicks, peakTicks;
        private static float nextLog;

        internal static long Start() => Stopwatch.GetTimestamp();

        internal static void Stop(long t0)
        {
            long d = Stopwatch.GetTimestamp() - t0;
            int f = Time.frameCount;
            if (f != frame)
            {
                sumTicks += frameTicks;
                if (frameTicks > peakTicks) peakTicks = frameTicks;
                frameTicks = 0;
                frame = f;
                if (startFrame < 0) startFrame = f;
                if (Time.time >= nextLog)
                {
                    int frames = Math.Max(1, f - startFrame);
                    if (AiLog.On && startFrame != f)
                        AiLog.Info($"AI cost: {Ms(sumTicks) / frames:0.000} ms/frame average, {Ms(peakTicks):0.00} ms peak " +
                                   $"({Brain.All.Count} AI vehicles, {frames} frames).");
                    nextLog = Time.time + 10f;
                    sumTicks = peakTicks = 0;
                    startFrame = f;
                }
            }
            frameTicks += d;
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
