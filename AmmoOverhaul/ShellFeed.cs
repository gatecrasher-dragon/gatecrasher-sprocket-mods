using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket;
using Sprocket.DamageModelling;
using Sprocket.SettingConfiguration;
using Sprocket.UI;
using Sprocket.Vehicles;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>One shell hitting one vehicle: everything the live feed shows about it.</summary>
    internal sealed class ShellRecord
    {
        internal enum Severity { Info, Damaged, Destroyed }

        internal sealed class ModuleHit
        {
            public string Name;
            public float Damage;
            public float HealthAfter, MaxHealth;
            public bool Destroyed;
            public bool Crew; // a crew seat: "killed" rather than "destroyed"
            public readonly HashSet<string> Sources = new HashSet<string>();

            public string Lost => Crew ? "killed" : "destroyed";
        }

        public int ProjectileId;
        public int Kind = -1;
        public string Name;
        public float Mass, DiameterMm;
        public float MuzzleSpeed = -1f;
        public float ImpactSpeed;
        public float AngleDeg = -1f;
        public float PenetrationMm;
        public bool IsAphe;

        public bool HasPath;
        public float PlateLosMm, PlateEffMm, PlateNominalMm;
        public float PathLosMm, PathEffMm;
        public bool ExitedVehicle;
        public readonly List<float> PlatesPenetratedMm = new List<float>(); // line-of-sight, each plate the shell came out of
        public float StoppedInMm = -1f; // line-of-sight of the plate the shell stopped in, -1 if none
        public bool Stopped;            // the shell came to rest (in a plate or anywhere else on its path)
        public float JetPlateMm = -1f;  // HEAT: line of sight through the plate the jet met (measured, not the shell body's dent)
        public string JetPlateName;     // its material, where known
        public float JetMm = -1f;       // the jet's penetration at the plate
        public bool JetPlateReactive;   // HEAT: the plate the jet met is ERA
        public float JetPlateHeatMm = -1f; // HEAT: that plate's rated HEAT protection (mm RHA)

        /// <summary>"ERA stopped jet: Kontakt-1"; a Custom block, whose protection is its own: "ERA stopped jet: Custom ERA, 300 mm".</summary>
        private string EraStopped()
        {
            if (string.IsNullOrEmpty(JetPlateName)) return "ERA stopped jet";
            bool custom = JetPlateName.StartsWith("Custom", StringComparison.OrdinalIgnoreCase);
            return custom && JetPlateHeatMm > 0f ? $"ERA stopped jet: {JetPlateName}, {JetPlateHeatMm:0} mm" : $"ERA stopped jet: {JetPlateName}";
        }
        public string PathDump = "";    // the shell's own path as the game recorded it, for the log

        public string Result = "";
        public string Aphe;
        public string BurstWhere; // explosive shells: "on the armour", "inside" or "after exiting"

        public int FragmentsFired, FragmentsStruckArmour, FragmentsPenetrated;
        public readonly List<string> FragmentPenetrations = new List<string>();
        public readonly Dictionary<string, ModuleHit> Modules = new Dictionary<string, ModuleHit>();

        /// <summary>Reads armour along the original penetrator's path from the simulation.</summary>
        public void ReadPath(IPenetrationSimulation sim)
        {
            if (sim == null) return;
            try
            {
                var materials = new PenetrationSimulation(sim.Pointer).materials;
                int n = sim.FragmentCount;
                bool any = false;
                // The shell's own path, in order: (armour?, line of sight, effective, speed at its end, start, end, flags).
                var path = new List<(bool Armour, float Los, float Eff, float Speed, Vector3 Start, Vector3 End, PenetrationFragmentFlag Flags)>();
                var dump = new StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    var f = SimInterop.GetFragment(sim, i);
                    if (f == null) break;
                    var flags = f.Flags;
                    if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;
                    any = true;
                    bool inMat = (flags & PenetrationFragmentFlag.InMaterial) != 0 && float.IsFinite(f.TravelDistance);
                    float los = inMat ? f.TravelDistance * 1000f : 0f, rha = 1f;
                    // Only player armour (5 mm or more; steel-like or one of the armour materials): skips module casings and crew.
                    bool armour = inMat && ArmourLayer(materials, f.MaterialIndex, out rha) && los >= ApheDetonation.ArmourFloorMm;
                    path.Add((armour, los, los * rha, f.Speed, f.SpawnPoint, f.SpawnPoint + f.Direction * f.TravelDistance, flags));
                    if (path.Count <= 12) dump.Append($" [{i}: {flags}, {f.TravelDistance * 1000f:0.#} mm, {f.Speed:0} m/s]");
                }

                // Plates: armour segments that touch (no air between them) are one plate. The game splits a plate
                // where meshes overlap, and a shell that dies in the second piece never came out of the first.
                // A plate was penetrated only if the shell left its last piece still moving and carried on; the
                // game's Penetrated and ModelExit flags are set on shells that stopped as well, so they are not used.
                bool first = true;
                var exits = new List<(Vector3 Start, Vector3 End)>();   // plates after the first that the shell went through
                bool firstPassed = false;                               // no holes further in unless the shell got through the first plate
                Vector3 firstStart = default;
                for (int i = 0; i < path.Count; i++)
                {
                    if (!path[i].Armour) continue;
                    int last = i;
                    float los = path[i].Los, eff = path[i].Eff;
                    bool alive = path[i].Speed > 1f;
                    while (last + 1 < path.Count && path[last + 1].Armour && Vector3.Distance(path[last].End, path[last + 1].Start) < 0.002f)
                    {
                        last++;
                        los += path[last].Los; eff += path[last].Eff;
                        alive &= path[last].Speed > 1f;
                    }
                    bool bounced = (path[i].Flags & PenetrationFragmentFlag.Bounced) != 0;
                    bool passed = alive && !bounced && last < path.Count - 1 && !Stopped;
                    dump.Append($" [plate {i}-{last}: alive {alive}, bounced {bounced}, passed {passed}]");
                    PathLosMm += los;
                    PathEffMm += eff;
                    // the last plate of a shell that left the vehicle still flying counts as gone through
                    bool outOfVehicle = alive && !bounced && !Stopped && last == path.Count - 1 && (path[last].Flags & PenetrationFragmentFlag.ModelExit) != 0;
                    // Holes go by the game's path alone: the shell carried on past this plate (a later segment), and did not bounce.
                    if (!first && firstPassed && !bounced && (last < path.Count - 1 || outOfVehicle)) exits.Add((path[i].Start, path[last].End));
                    if (passed || outOfVehicle) PlatesPenetratedMm.Add(los);
                    else if (!Stopped && !bounced) { Stopped = true; StoppedInMm = los; }
                    if (first)
                    {
                        first = false;
                        firstPassed = passed;
                        firstStart = path[i].Start;
                        PlateLosMm = path[i].Los;
                        PlateEffMm = path[i].Eff;
                        PlateNominalMm = AngleDeg >= 0f ? path[i].Los * MathF.Cos(AngleDeg * MathF.PI / 180f) : path[i].Los;
                    }
                    i = last;
                }
                if (path.Count > 0)
                {
                    var end = path[path.Count - 1];
                    if (end.Speed <= 1f) Stopped = true;
                    ExitedVehicle = !Stopped && (end.Flags & PenetrationFragmentFlag.ModelExit) != 0;
                }
                PathDump = dump.ToString();
                if (exits.Count > 0) PenetrationHoles.QueueExits(exits, firstStart);
                HasPath = any;
            }
            catch (Exception e)
            {
                Plugin.Verb($"Shell feed: path read failed: {e.Message}");
            }
        }

        /// <summary>
        /// Whether a simulation material is player armour, and its RHA factor against this channel: one of the
        /// mod's armour materials (by its own channel factors: 0 Ke for the shell, 1 Heat for jets, 2 Blast for fragments), or a
        /// steel-like vanilla material (RHA factor 0.5 or more). Module casings and crew are neither.
        /// </summary>
        private static bool ArmourLayer(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<MaterialInfo> materials, int m, out float rha, int channel = 0)
        {
            rha = 1f;
            if (materials == null || m < 0 || m >= materials.Length) return true;
            var info = materials[m];
            var def = ArmourCatalog.Match(info.rhaFactor, info.density);
            if (def != null && !def.Vanilla) { rha = Channel(def, channel); return true; }
            rha = info.rhaFactor > 0f ? info.rhaFactor : 1f;
            if (def != null && def.Vanilla) rha = Channel(def, channel);
            return def != null || info.rhaFactor >= 0.5f; // structural steel (0.4) is armour too
        }

        private static float Channel(ArmourDef d, int c) => c == 1 ? d.Heat : c == 2 ? d.Blast : d.Ke;

        /// <summary>Records which plates one APHE fragment (or HEAT jet fragment: jet) struck and went through.</summary>
        public void AddFragment(IPenetrationSimulation sim, bool jet = false)
        {
            FragmentsFired++;
            if (sim == null) return;
            try
            {
                var materials = new PenetrationSimulation(sim.Pointer).materials;
                var path = new List<(float Los, float Eff, bool InMaterial, bool Penetrated, float Speed)>();
                int n = sim.FragmentCount;
                for (int i = 0; i < n; i++)
                {
                    var f = SimInterop.GetFragment(sim, i);
                    if (f == null) break;
                    var flags = f.Flags;
                    if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;
                    bool inMat = (flags & PenetrationFragmentFlag.InMaterial) != 0;
                    float los = f.TravelDistance * 1000f, rha = 1f;
                    int m = f.MaterialIndex;
                    bool plate = inMat && ArmourLayer(materials, m, out rha, jet ? 1 : 2);
                    // Only player armour counts as a plate (5 mm or more); module casings and crew are skipped.
                    bool armour = plate && los >= ApheDetonation.ArmourFloorMm && float.IsFinite(los);
                    path.Add((los, los * rha, armour, (flags & PenetrationFragmentFlag.Penetrated) != 0, f.Speed));
                }
                var through = new List<string>();
                bool struck = false;
                float exitSpeed = 0f;
                for (int i = 0; i < path.Count; i++)
                {
                    if (!path[i].InMaterial) continue;
                    struck = true;
                    // A plate was penetrated if the fragment carried on past it.
                    bool passed = path[i].Penetrated || i < path.Count - 1;
                    if (!passed) continue;
                    through.Add($"{path[i].Los:0} mm (eff {path[i].Eff:0})");
                    exitSpeed = i + 1 < path.Count ? path[i + 1].Speed : path[i].Speed;
                }
                if (struck) FragmentsStruckArmour++;
                if (through.Count == 0) return;
                FragmentsPenetrated++;
                FragmentPenetrations.Add($"Fragment {FragmentsFired} penetrated {string.Join(" + ", through)}, {exitSpeed:0} m/s after");
            }
            catch (Exception e)
            {
                Plugin.Verb($"Shell feed: fragment read failed: {e.Message}");
            }
        }

        public void AddDamage(string name, float damage, float after, float max, bool destroyed, string source, bool crew = false)
        {
            if (!Modules.TryGetValue(name, out var hit)) Modules[name] = hit = new ModuleHit { Name = name, Crew = crew };
            hit.Damage += damage;
            hit.HealthAfter = after;
            hit.MaxHealth = max;
            hit.Destroyed |= destroyed;
            hit.Sources.Add(source);
        }

        public List<(string Text, Severity Level)> BuildLines()
        {
            var lines = new List<(string, Severity)>();
            string mv = MuzzleSpeed > 0f ? $"MV {MuzzleSpeed:0} m/s" : "MV ?";
            lines.Add(($"#{ProjectileId} {Name}  |  {mv}, impact {ImpactSpeed:0} m/s", Severity.Info));

            string angle = AngleDeg >= 0f ? $"{AngleDeg:0}°" : "?";
            string plate = HasPath && PlateLosMm > 0f
                ? $"plate ~{PlateNominalMm:0} mm, LOS {PlateLosMm:0} mm, effective {PlateEffMm:0} mm"
                : "no plate data";
            lines.Add(($"Impact angle {angle}  |  {plate}  |  pen {PenetrationMm:0} mm", Severity.Info));

            string path = HasPath ? $"  |  path {PathLosMm:0} mm LOS / {PathEffMm:0} mm effective{(ExitedVehicle ? ", exited vehicle" : Stopped ? ", stopped" : "")}" : "";
            lines.Add(($"{Describe(Result)}{path}", Severity.Info));
            if (HasPath)
            {
                var through = new List<string>();
                foreach (float mm in PlatesPenetratedMm) through.Add($"{mm:0}");
                string went = through.Count > 0 ? $"through {string.Join(" + ", through)} mm" : "through no plate";
                lines.Add(($"Plates: {went}{(StoppedInMm > 0f ? $", stopped by {StoppedInMm:0} mm" : "")}", Severity.Info));
            }

            if (JetPlateMm > 0f)
                lines.Add(($"Jet plate: {JetPlateMm:0} mm LOS{(string.IsNullOrEmpty(JetPlateName) ? "" : " " + JetPlateName)}{(JetMm > 0f ? $", jet {JetMm:0} mm" : "")}, {(FragmentsPenetrated > 0 ? "penetrated" : JetPlateReactive ? EraStopped() : "not penetrated")}", Severity.Info));
            if (!string.IsNullOrEmpty(Aphe)) lines.Add((Aphe, Severity.Info));
            if (FragmentsFired > 0)
            {
                lines.Add(($"Fragments: {FragmentsFired} fired, {FragmentsStruckArmour} struck armour, {FragmentsPenetrated} penetrated armour", Severity.Info));
                const int maxShown = 8;
                for (int i = 0; i < FragmentPenetrations.Count && i < maxShown; i++)
                    lines.Add(("  " + FragmentPenetrations[i], Severity.Info));
                if (FragmentPenetrations.Count > maxShown)
                    lines.Add(($"  +{FragmentPenetrations.Count - maxShown} more fragment penetrations", Severity.Info));
            }

            foreach (var m in Modules.Values)
            {
                string src = string.Join("+", m.Sources);
                if (m.Destroyed)
                    lines.Add(($"{m.Name}: {m.Lost.ToUpperInvariant()} ({src}, {m.Damage:0} dmg)", Severity.Destroyed));
                else
                    lines.Add(($"{m.Name}: -{m.Damage:0} hp ({src}), {m.HealthAfter:0}/{m.MaxHealth:0} left", Severity.Damaged));
            }
            if (Modules.Count == 0) lines.Add(("No modules or crew damaged", Severity.Info));
            return lines;
        }

        /// <summary>
        /// The live shell feed: what the shell did and what it damaged, nothing else.
        ///   122 mm APCR: penetrated 151 mm
        ///   Loader destroyed
        ///   Engine -120 hp (380/500)
        /// </summary>
        public List<(string Text, Severity Level)> BuildLiveLines()
        {
            var lines = new List<(string, Severity)>();
            string what = Name;
            string result = Result ?? "";
            string outcome = result switch
            {
                "Detonated" => Burst(),
                "HEAT ricochet" => "ricochet",
                _ when result.EndsWith("detonated") => Burst(),
                _ when result.Contains("burst") => Jet(),
                _ => Kinetic(),
            };
            lines.Add(($"{what}: {outcome}", Severity.Info));
            foreach (var m in Modules.Values)
            {
                if (m.Destroyed) lines.Add(($"{m.Name} {m.Lost}", Severity.Destroyed));
                else lines.Add(($"{m.Name} -{m.Damage:0} hp ({m.HealthAfter:0}/{m.MaxHealth:0})", Severity.Damaged));
            }
            if (Modules.Count == 0) lines.Add(("no damage", Severity.Info));
            return lines;

            // Decided from the shell's path, not the game's result flags: the game reports "Penetrated,
            // Absorbed" for a shell that entered the hit box and stopped, whether or not it got through any armour.
            //   "penetrated 85 + 20 mm", "penetrated 85 mm, stopped by 40 mm", "stopped by 85 mm", "ricochet"
            string Kinetic()
            {
                bool armour = HasPath && PlateLosMm > 0f;
                if (PlatesPenetratedMm.Count == 0)
                {
                    if (result.Contains("Deflected")) return "ricochet";
                    if (result == "Miss") return "miss";
                    if (armour) return $"stopped by {(StoppedInMm > 0f ? StoppedInMm : PlateLosMm):0} mm";
                    return Stopped || (result.Contains("Absorbed") && !result.Contains("Penetrated")) ? "stopped" : "penetrated";
                }
                var parts = new List<string>();
                foreach (float mm in PlatesPenetratedMm) parts.Add($"{mm:0}");
                // Stopped by a plate further in: that is the outcome, with what it got through first after it.
                if (StoppedInMm > 0f) return $"stopped by {StoppedInMm:0} mm, after {string.Join(" + ", parts)} mm";
                return $"penetrated {string.Join(" + ", parts)} mm";
            }

            // HEAT: what the jet did to the plate it burst on. "jet penetrated 25 mm Aluminium", "jet stopped by 300 mm".
            string Jet()
            {
                bool through = FragmentsPenetrated > 0;
                if (JetPlateReactive && FragmentsFired > 0 && !through) return EraStopped();
                string plate = JetPlateMm > 0f ? $"{JetPlateMm:0} mm{(string.IsNullOrEmpty(JetPlateName) ? "" : " " + JetPlateName)}" : null;
                if (FragmentsFired == 0) return plate != null ? $"burst on {plate}" : "burst"; // jets not recorded (missiles)
                if (plate == null) return through ? "jet penetrated" : FragmentsStruckArmour > 0 ? "jet stopped" : "burst";
                return through ? $"jet penetrated {plate}" : $"jet stopped by {plate}";
            }

            string Burst() => BurstWhere == "on the armour" && HasPath && PlateLosMm > 0f
                ? $"detonated on {PlateLosMm:0} mm"
                : $"detonated {BurstWhere ?? "inside"}";
        }

        private static string Describe(string result) => result switch
        {
            "Penetrated" => "Penetrated",
            "Deflected" => "Ricochet",
            "Absorbed" => "Stopped in armour",
            "Detonated" => "APHE detonated",
            "Hit" => "Hit",
            "PassThrough" => "Passed through",
            "Miss" => "Miss",
            _ => string.IsNullOrEmpty(result) ? "?" : result,
        };
    }

    /// <summary>
    /// Collects shell hit records and launch speeds; feeds the on-screen overlay. Two views of the same
    /// records: the live shell feed (outcome and damage, 20 s) and the shell debug feed (everything, 60 s).
    /// </summary>
    internal static class ShellFeed
    {
        internal const float EntryLifetime = 60f;     // debug feed
        internal const float LiveLifetime = 20f;      // live feed
        internal static ConfigEntry<bool> Enabled;     // shell debug feed
        internal static ConfigEntry<bool> LiveEnabled; // live shell feed
        internal static bool Any => (Enabled?.Value ?? false) || (LiveEnabled?.Value ?? false);

        [ThreadStatic] internal static ShellRecord Current;
        [ThreadStatic] internal static string Phase;

        internal static readonly Dictionary<int, float> MuzzleSpeed = new Dictionary<int, float>();

        internal sealed class Entry
        {
            public float Time;
            public List<(string Text, ShellRecord.Severity Level)> Lines;
            public List<(string Text, ShellRecord.Severity Level)> Live;
        }

        internal static readonly List<Entry> Entries = new List<Entry>();
        private static readonly object gate = new object();

        internal static void Bind(ConfigFile config)
        {
            LiveEnabled = config.Bind("Display", "Show live shell feed", true,
                "Show what every shell that hits a vehicle did (penetrated, ricochet, stopped, detonated) and what it damaged, " +
                "in the top right corner of the screen for 20 seconds. Also toggled in Options > Gameplay > Ammo Overhaul.");
            Enabled = config.Bind("Display", "Show shell debug feed", false,
                "Show everything recorded about every shell hit (speeds, angle, armour along the path, warhead and fragment details, " +
                "module damage) for 60 seconds. For debugging. Also toggled in Options > Gameplay > Ammo Overhaul.");
        }

        internal static void RecordLaunch(int id, float speed)
        {
            lock (gate)
            {
                if (MuzzleSpeed.Count > 4096) MuzzleSpeed.Clear();
                MuzzleSpeed[id] = speed;
            }
        }

        internal static ShellRecord Begin(int projectileId, int kind, float mass, float diameterM, Vector3 velocity,
            Vector3 normal, ushort penetratorConstant, bool aphe)
        {
            var r = new ShellRecord
            {
                ProjectileId = projectileId,
                Kind = kind,
                // The mod's own label: the game names every variant of a shell slot after its AP entry.
                Name = $"{diameterM * 1000f:0} mm {AmmoKinds.Label(kind)}",
                Mass = mass,
                DiameterMm = diameterM * 1000f,
                ImpactSpeed = velocity.magnitude,
                IsAphe = aphe,
            };
            lock (gate) { if (MuzzleSpeed.TryGetValue(projectileId, out float mv)) r.MuzzleSpeed = mv; }
            if (normal.sqrMagnitude > 1e-6f && velocity.sqrMagnitude > 1e-6f)
            {
                float cos = Math.Abs(Vector3.Dot(velocity.normalized, normal.normalized));
                r.AngleDeg = MathF.Acos(Math.Clamp(cos, 0f, 1f)) * 180f / MathF.PI;
            }
            if (penetratorConstant > 0)
            {
                try { r.PenetrationMm = PenetrationUtils.ComputePenetration(r.DiameterMm, mass, r.ImpactSpeed, penetratorConstant); }
                catch { }
            }
            Current = r;
            Phase = "shell";
            return r;
        }

        internal static void End(ShellRecord record)
        {
            if (Current == record) { Current = null; Phase = null; }
            if (record == null) return;
            var lines = record.BuildLines();
            var live = record.BuildLiveLines();
            lock (gate)
            {
                Entries.Insert(0, new Entry { Time = UnityEngine.Time.unscaledTime, Lines = lines, Live = live });
                if (Entries.Count > 40) Entries.RemoveRange(40, Entries.Count - 40);
            }
            if (Plugin.Verbose.Value)
            {
                var sb = new StringBuilder("Shell feed:");
                foreach (var (text, _) in lines) sb.Append("\n    ").Append(text);
                if (!string.IsNullOrEmpty(record.PathDump)) sb.Append("\n    Path:").Append(record.PathDump);
                Plugin.Logger.LogInfo(sb.ToString());
            }
        }

        internal static List<Entry> Snapshot(float now)
        {
            lock (gate)
            {
                Entries.RemoveAll(e => now - e.Time > EntryLifetime || now < e.Time - 1f);
                return new List<Entry>(Entries);
            }
        }

        /// <summary>"CrewSeatBehaviour" -> "Crew seat".</summary>
        internal static string Pretty(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return "Module";
            foreach (var suffix in new[] { "Behaviour", "Component", "Controller" })
                if (typeName.Length > suffix.Length && typeName.EndsWith(suffix)) typeName = typeName.Substring(0, typeName.Length - suffix.Length);
            var sb = new StringBuilder();
            for (int i = 0; i < typeName.Length; i++)
            {
                char c = typeName[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(typeName[i - 1])) sb.Append(' ').Append(char.ToLowerInvariant(c));
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }

    /// <summary>Records muzzle velocity: reads the new projectile's velocity right after launch.</summary>
    [HarmonyPatch]
    internal static class ShellLaunchPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ProjectileRegister), nameof(ProjectileRegister.Launch));
            yield return AccessTools.Method(typeof(ProjectileRegister),
                nameof(ProjectileRegister.Sprocket_DamageModelling_IProjectileFactory_Launch));
        }

        private static void Prefix(ProjectileRegister __instance, object[] __args, out int __state)
        {
            __state = -1;
            KillCredit.BeginLaunch(__args);
            try { __state = __instance.nextID; ProjectileKill.Track(__instance); } catch { }
        }

        private static readonly Dictionary<IntPtr, int> scaledUpTo = new Dictionary<IntPtr, int>();
        private static readonly HashSet<int> loggedFactor = new HashSet<int>();

        private static void Postfix(ProjectileRegister __instance, int __state)
        {
            if (__state < 0) return;
            try
            {
                int next = __instance.nextID;
                if (!scaledUpTo.TryGetValue(__instance.Pointer, out int done)) done = -1;
                if (next < done) done = -1; // register restarted its IDs
                for (int id = __state; id <= next && id - __state < 8; id++)
                {
                    // Both patched Launch methods can run for one shot (one calls the other): scale once.
                    float factor = 1f;
                    int kind = AmmoKinds.AP;
                    bool fresh = id > done;
                    if (fresh) factor = ProjectileKill.ScaleLaunchVelocity(id, out kind);
                    if (!ProjectileKill.TryReadVelocity(id, out Vector3 v)) continue;
                    if (fresh) done = id;
                    if (factor != 1f && loggedFactor.Add(kind))
                        Plugin.Verb($"{AmmoKinds.Label(kind)} launch: muzzle velocity x{factor:0.###} for its projectile mass, now {v.magnitude:0} m/s.");
                    ShellFeed.RecordLaunch(id, v.magnitude);
                    if (fresh) KillCredit.Launched(id);
                    GunSight.OnLaunch(v, kind, fresh);
                }
                scaledUpTo[__instance.Pointer] = done;
            }
            catch { }
        }
    }

    /// <summary>
    /// Module and crew damage while a shell's hit is being processed (kinetic path, APHE fragments
    /// and blast all run inside the hit). Health pools update immediately, so reading the pool
    /// before and after each HealthDelta gives the real damage and whether it was destroyed.
    /// </summary>
    [HarmonyPatch(typeof(VehicleHealthRegister), nameof(VehicleHealthRegister.Sprocket_DamageModelling_IDamageApplier_HealthDelta),
        new[] { typeof(int), typeof(float), typeof(DamageModelDamageModifiers) })]
    internal static class ShellDamagePatch
    {
        private static readonly Dictionary<(IntPtr, int), string> names = new Dictionary<(IntPtr, int), string>();
        private static readonly HashSet<(IntPtr, int)> crewKeys = new HashSet<(IntPtr, int)>(); // health pools that are crew seats

        private static HealthPool Pool(VehicleHealthRegister register, int id)
        {
            var lookup = register?.register?.lookup;
            if (lookup == null) return null;
            return lookup.TryGetValue(id, out HealthPool pool) ? pool : null;
        }

        private static void Prefix(VehicleHealthRegister __instance, int id, ref float value, out float __state)
        {
            __state = float.NaN;
            if (value < 0f) KillCredit.Damaged(__instance);
            if (HeatHit.ApplyingJet)
            {
                float mult = Math.Max(0f, HeatConfig.JetModuleDamageMultiplier.Value);
                if (mult != 1f) value *= mult;
            }
            if (ShellFeed.Current == null) return;
            try { var pool = Pool(__instance, id); if (pool != null) __state = pool.current; } catch { }
        }

        private static void Postfix(VehicleHealthRegister __instance, int id, float __state)
        {
            var record = ShellFeed.Current;
            if (record == null || float.IsNaN(__state)) return;
            try
            {
                var pool = Pool(__instance, id);
                if (pool == null) return;
                float after = pool.current;
                float damage = __state - after;
                if (damage <= 0.001f) return;
                bool destroyed = __state > 0f && after <= 0f;
                string name = NameOf(__instance, id, pool);
                record.AddDamage(name, damage, after, pool.max, destroyed, ShellFeed.Phase ?? "shell", crewKeys.Contains((__instance.Pointer, id)));
            }
            catch (Exception e)
            {
                Plugin.Verb($"Shell feed: damage tracking failed: {e.Message}");
            }
        }

        private static string NameOf(VehicleHealthRegister register, int id, HealthPool pool)
        {
            var key = (register.Pointer, id);
            if (names.TryGetValue(key, out var cached)) return cached;
            string name = $"Module {id}";
            try
            {
                var entries = register.entries;
                if (entries != null)
                {
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        var hp = e.HealthPool;
                        if (hp == null || hp.Pointer != pool.Pointer) continue;
                        var owner = e.Owner;
                        if (owner != null)
                        {
                            var seat = owner.TryCast<Sprocket.Vehicles.CrewSystems.CrewSeat>();
                            name = seat != null ? CrewRoles.Name(seat) : ModuleOverhaulLink.NameOf(owner, owner.GetIl2CppType().Name);
                            if (seat != null) crewKeys.Add(key);
                        }
                        break;
                    }
                }
            }
            catch { }
            if (names.Count > 2048) { names.Clear(); crewKeys.Clear(); }
            names[key] = name;
            return name;
        }
    }

    /// <summary>Names a crew seat by the jobs its crew member is assigned.</summary>
    internal static class CrewRoles
    {
        private static string commanderTask;
        private static int logged;

        internal static string Name(Sprocket.Vehicles.CrewSystems.CrewSeat seat)
        {
            bool driver = false, gunner = false, loader = false, commander = false;
            var raw = new List<string>();
            try
            {
                if (commanderTask == null)
                {
                    try { commanderTask = Sprocket.Vehicles.CrewSystems.CommanderRole.TaskID ?? ""; } catch { commanderTask = ""; }
                }
                var op = seat.Operator;
                var targets = op?.operateTargets;
                if (targets != null)
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        var t = targets[i];
                        if (t == null) continue;
                        string task = t.TaskIdentifier ?? "", ui = t.InterfaceIdentifier ?? "";
                        string comp = "";
                        try { comp = t.Component?.GetIl2CppType().Name ?? ""; } catch { }
                        raw.Add($"{task}/{ui}/{comp}");
                        // The game's task names ("Driver", "Gunner", "Gun Layer", "Loader", ...) decide the role.
                        // Part names are only a fallback: "Laying Drive" belongs to the gunner, not the driver.
                        string tl = task.ToLowerInvariant();
                        if ((commanderTask.Length > 0 && task == commanderTask) || tl.Contains("command")) { commander = true; continue; }
                        if (tl.Contains("gun")) { gunner = true; continue; }
                        if (tl.Contains("load")) { loader = true; continue; }
                        if (tl.Contains("driv")) { driver = true; continue; }
                        if (tl.Length > 0) continue; // a named task we don't recognise: don't guess from part names
                        string all = (ui + " " + comp).ToLowerInvariant();
                        if (all.Contains("command")) commander = true;
                        else if (all.Contains("load") || all.Contains("ammo")) loader = true;
                        else if (all.Contains("driv") || all.Contains("engine") || all.Contains("transmission") ||
                                 all.Contains("track") || all.Contains("steer") || all.Contains("brake")) driver = true;
                        else if (all.Contains("gun") || all.Contains("aim") || all.Contains("fire") || all.Contains("cannon") ||
                                 all.Contains("turret") || all.Contains("traverse") || all.Contains("sight") || all.Contains("weapon")) gunner = true;
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Verb($"Shell feed: crew role read failed: {e.Message}");
            }
            string name = driver ? "Driver" : gunner ? "Gunner" : loader ? "Loader" : commander ? "Commander" : "Occupant";
            if (Plugin.Verbose.Value && logged < 30)
            {
                logged++;
                Plugin.Logger.LogInfo($"Crew seat named {name}: tasks [{string.Join(", ", raw)}]");
            }
            return name;
        }
    }

    /// <summary>Draws the feed in the top right corner (Unity IMGUI).</summary>
    public class ShellFeedOverlay : MonoBehaviour
    {
        public ShellFeedOverlay(IntPtr ptr) : base(ptr) { }

        private static readonly Color White = Color.white;
        private static readonly Color Orange = new Color(1f, 0.6f, 0.1f);
        private static readonly Color Red = new Color(1f, 0.25f, 0.2f);
        private static readonly Color Shadow = new Color(0f, 0f, 0f, 0.85f);

        private GUIStyle style;
        private bool failed;

        private void OnGUI()
        {
            if (failed) return;
            try
            {
                if (!ShellFeed.Any) return;
                if (Event.current == null || Event.current.type != EventType.Repaint) return;
                float now = Time.unscaledTime;
                var entries = ShellFeed.Snapshot(now);
                if (entries.Count == 0) return;
                bool live = ShellFeed.LiveEnabled?.Value ?? false, debug = ShellFeed.Enabled?.Value ?? false;

                if (style == null)
                {
                    style = new GUIStyle();
                    style.fontSize = 14;
                    style.alignment = TextAnchor.UpperRight;
                    style.wordWrap = false;
                    style.richText = false;
                }

                const float width = 900f, lineHeight = 18f, margin = 12f, gap = 8f;
                float x = Screen.width - width - margin;
                float y = margin;
                float maxY = Screen.height * 0.85f;
                // Live feed first (recent hits only), then the debug feed below it if that is on too.
                if (live)
                {
                    foreach (var entry in entries)
                    {
                        if (now - entry.Time > ShellFeed.LiveLifetime || entry.Live == null) continue;
                        if (!Draw(entry.Live, x, ref y, width, lineHeight, maxY)) return;
                        y += gap * 0.5f;
                    }
                    y += gap;
                }
                if (!debug) return;
                foreach (var entry in entries)
                {
                    if (!Draw(entry.Lines, x, ref y, width, lineHeight, maxY)) return;
                    y += gap;
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Shell feed overlay failed: {e.Message}");
                failed = true; // stop drawing, but leave the player's setting alone
            }
        }

        /// <summary>Draws one entry's lines; false once the screen space is used up.</summary>
        private bool Draw(List<(string Text, ShellRecord.Severity Level)> lines, float x, ref float y, float width, float lineHeight, float maxY)
        {
            foreach (var (text, level) in lines)
            {
                if (y + lineHeight > maxY) return false;
                var rect = new Rect(x, y, width, lineHeight);
                style.normal.textColor = Shadow;
                GUI.Label(new Rect(x + 1f, y + 1f, width, lineHeight), text, style);
                style.normal.textColor = level switch
                {
                    ShellRecord.Severity.Destroyed => Red,
                    ShellRecord.Severity.Damaged => Orange,
                    _ => White,
                };
                GUI.Label(rect, text, style);
                y += lineHeight;
            }
            return true;
        }
    }

    /// <summary>Options > Gameplay: "Ammo Overhaul" section with the shell feed and verbose logging toggles.</summary>
    [HarmonyPatch(typeof(GameplaySettingsMenu), nameof(GameplaySettingsMenu.DisplayGUI))]
    internal static class GameplaySettingsPatch
    {
        private static Il2CppSystem.Action<bool> onToggle, onLive, onVerbose, onIgnoreEra;
        private static GameplaySettingsMenu lastMenu;

        private static void Postfix(GameplaySettingsMenu __instance, IGUILayout layout)
        {
            try
            {
                if (layout == null || ShellFeed.Enabled == null) return;
                lastMenu = __instance;
                onToggle ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    ShellFeed.Enabled.Value = v;
                    try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                }));
                onVerbose ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    Plugin.Verbose.Value = v;
                    Plugin.Logger.LogInfo($"Verbose logging {(v ? "on" : "off")}.");
                    try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                }));
                onLive ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    ShellFeed.LiveEnabled.Value = v;
                    try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                }));
                onIgnoreEra ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    Plugin.IgnoreEra.Value = v;
                    Plugin.Logger.LogInfo($"Ignore era requirements {(v ? "on" : "off")}.");
                    try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                }));
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Header("Ammo Overhaul");
                if (Plugin.IgnoreEra != null) drawer.ToggleField("Ignore era requirements", Plugin.IgnoreEra.Value, onIgnoreEra, null);
                if (ShellFeed.LiveEnabled != null)
                    drawer.ToggleField("Live shell feed", ShellFeed.LiveEnabled.Value, onLive,
                        "What each shell did and what it damaged, in the top right corner for 20 seconds.");
                drawer.ToggleField("Shell debug feed", ShellFeed.Enabled.Value, onToggle,
                    "Everything recorded about each shell hit, for 60 seconds. For debugging.");
                if (Plugin.Verbose != null)
                    drawer.ToggleField("Verbose logging", Plugin.Verbose.Value, onVerbose,
                        "Write detailed Ammo Overhaul information (rack pairing, load times, every shell hit) to " +
                        "BepInEx\\LogOutput.log. Useful for reporting problems; leave it off otherwise.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Ammo Overhaul options row failed: {e.Message}");
            }
        }
    }
}
