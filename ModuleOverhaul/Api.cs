using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Public entry points for the other mods (Ammunition Overhaul: FCS gating of rangefinding and guided missiles;
    /// AI Overhaul: radio sharing, repair as a special task, smoke). Find it by reflection so the mods stay
    /// independent: Type.GetType("ModuleOverhaul.Api, ModuleOverhaul"). Every call takes any GameObject of the
    /// vehicle (its root is looked up) and is safe to call with an unknown vehicle.
    /// </summary>
    public static class Api
    {
        /// <summary>An active protection system destroyed an incoming round: the defended vehicle, where the round was,
        /// and the way it was flying. A subscriber draws the explosion (without one the mod plays its own flash and pop).</summary>
        /// <summary>An active protection launcher fired: the vehicle, the muzzle, the way it fired. The mod plays its own
        /// flash and sound; a subscriber may add smoke.</summary>
        public static event System.Action<GameObject, Vector3, Vector3> ApsLaunched;

        internal static void RaiseApsLaunched(GameObject vehicle, Vector3 muzzle, Vector3 direction)
        {
            try { ApsLaunched?.Invoke(vehicle, muzzle, direction); } catch (System.Exception e) { Plugin.Logger.LogError($"ApsLaunched handler failed: {e.Message}"); }
        }

        public static event System.Action<GameObject, Vector3, Vector3> ApsIntercepted;

        /// <summary>Set by the plugin that knows the rounds: what an interception does to the projectile with this ID.
        /// 0: it has no filler, nothing happens to it (the launcher still spends its charge). 1: it is destroyed.
        /// 2: its filler goes off and its solid slug flies on (the answering plugin handles the slug). Unset: 1.</summary>
        public static System.Func<int, int> ApsRoundQuery;

        internal static bool RaiseApsIntercepted(GameObject vehicle, Vector3 at, Vector3 direction)
        {
            var h = ApsIntercepted;
            if (h == null) return false;
            try { h.Invoke(vehicle, at, direction); } catch (System.Exception e) { Plugin.Logger.LogError($"ApsIntercepted handler failed: {e.Message}"); }
            return true;
        }
        public static bool IsTracked(GameObject vehicle) => Find(vehicle) != null;

        /// <summary>A working FCS with power. Vehicles not tracked by this mod count as having one.</summary>
        public static bool FcsAvailable(GameObject vehicle) => Find(vehicle) is not VehicleRecord v || Fcs.Available(v);

        /// <summary>Electrical power available (battery charge left).</summary>
        public static bool HasPower(GameObject vehicle) => Find(vehicle) is not VehicleRecord v || Power.Has(v);

        /// <summary>A working, powered radio.</summary>
        public static bool RadioWorking(GameObject vehicle)
        {
            if (Find(vehicle) is not VehicleRecord v) return true;
            if (!Power.Has(v)) return false;
            foreach (var m in v.OfKind(ModuleKind.Radio)) if (m.Fraction > 0f) return true;
            return false;
        }

        /// <summary>
        /// The best working rangefinder on the vehicle: type "Digital" (the FCS itself), "Laser" or "Stereoscopic", seconds per reading, and the
        /// random error bound (fraction of range plus metres). False when none works: the gunner estimates by eye.
        /// </summary>
        public static bool Rangefinder(GameObject vehicle, out string type, out float delay, out float errorFraction, out float errorMetres)
        {
            type = null; delay = 0f; errorFraction = 0f; errorMetres = 0f;
            if (Find(vehicle) is not VehicleRecord v || !Rangefinders.Best(v, out var r)) return false;
            type = r.Type.ToString(); delay = r.Delay; errorFraction = r.ErrorFraction; errorMetres = r.ErrorMetres;
            return true;
        }

        /// <summary>
        /// Hook: a rangefinder was activated along a line (world origin and direction). Call it for every ranging; it only
        /// counts when the vehicle's working rangefinder is a laser (the Laser Rangefinder part, or a Digital FCS ranging
        /// on its own). It raises LaserRangefinderFired, then sends a narrow cone along the line: every laser warning
        /// sensor it reaches warns its vehicle. Returns the number of vehicles warned.
        /// </summary>
        public static int LaserRangefinderActivated(GameObject shooter, Vector3 origin, Vector3 direction)
        {
            try
            {
                if (Find(shooter) is not VehicleRecord v || !Rangefinders.Best(v, out var r)) return 0;
                if (r.Type != RangefinderType.Laser && r.Type != RangefinderType.Digital) return 0;
                try { LaserRangefinderFired?.Invoke(shooter, origin, direction); }
                catch (System.Exception e) { Plugin.Logger.LogError($"Laser rangefinder listener failed: {e.Message}"); }
                return LaserWarning.Emit(shooter, origin, direction, LaserWarning.Threat.Rangefinder);
            }
            catch (System.Exception e) { Plugin.Logger.LogError($"Laser rangefinder hook failed: {e.Message}"); return 0; }
        }

        /// <summary>
        /// Hook: a SACLOS missile is being guided along this aim line (the launcher's sight line, player or AI). Call it
        /// a few times a second while the missile flies. Laser warning sensors inside the cone warn their vehicle for as
        /// long as the calls keep coming: the repeated calls extend one warning, they do not raise new ones. Returns the
        /// number of vehicles inside the cone on this call.
        /// </summary>
        public static int SaclosAimed(GameObject shooter, Vector3 origin, Vector3 direction)
        {
            try { return LaserWarning.Emit(shooter, origin, direction, LaserWarning.Threat.Missile); }
            catch (System.Exception e) { Plugin.Logger.LogError($"SACLOS hook failed: {e.Message}"); return 0; }
        }

        /// <summary>Raised for each laser rangefinder activation (shooter, world origin, direction), before any sensor reacts.</summary>
        public static event System.Action<GameObject, Vector3, Vector3> LaserRangefinderFired;

        /// <summary>
        /// Raised ONCE when a vehicle's laser warning sensor starts warning: (warned vehicle, source vehicle,
        /// "Rangefinder" or "Missile"). Further hooks of the same kind from the same source only keep that warning
        /// alive; nothing is raised again until it has ended (LaserWarningEnded) and a new one starts. A second source,
        /// or the other kind, is its own warning with its own pair of events.
        /// </summary>
        public static event System.Action<GameObject, GameObject, string> LaserWarningRaised;

        /// <summary>Raised once when a warning ends: (warned vehicle, kind). A rangefinder warning ends a few seconds
        /// after the lase; a missile warning ends about a second after its guidance stops pointing at the vehicle.</summary>
        public static event System.Action<GameObject, string> LaserWarningEnded;

        internal static void RaiseLaserWarningEnded(GameObject victim, string kind)
        {
            try { LaserWarningEnded?.Invoke(victim, kind); }
            catch (System.Exception e) { Plugin.Logger.LogError($"Laser warning listener failed: {e.Message}"); }
        }

        internal static void RaiseLaserWarning(GameObject victim, GameObject source, string kind)
        {
            try { LaserWarningRaised?.Invoke(victim, source, kind); }
            catch (System.Exception e) { Plugin.Logger.LogError($"Laser warning listener failed: {e.Message}"); }
        }

        /// <summary>Whether the vehicle's laser warning sensor is warning right now, of what, and where from.</summary>
        public static bool LaserWarningActive(GameObject vehicle, out string kind, out Vector3 source)
        {
            kind = null; source = default;
            if (Find(vehicle) is not VehicleRecord v || !LaserWarning.Active(v, out var k, out source)) return false;
            kind = k.ToString();
            return true;
        }

        public static bool NeedsRepair(GameObject vehicle) => Find(vehicle) is VehicleRecord v && Repair.NeedsRepair(v);
        public static bool IsRepairing(GameObject vehicle) => Find(vehicle) is VehicleRecord v && v.Repairing;

        /// <summary>Starts a repair (the AI never cancels it; it ends when nothing is left to repair).</summary>
        public static bool StartRepair(GameObject vehicle) => Find(vehicle) is VehicleRecord v && Repair.Start(v);

        /// <summary>An add-on plate structure parented to an ERA tile: decoration only, not armour (previews should skip it).</summary>
        public static bool IsEraDecoration(Component plateStructure) =>
            plateStructure != null && Era.IsDecoration(plateStructure.TryCast<Sprocket.Vehicles.PlateStructures.PlateStructure>());

        /// <summary>An ERA tile's armour box (world centre, rotation, size in metres) and its damage-model material.</summary>
        public static bool EraBox(Component part, out Vector3 centre, out Quaternion rotation, out Vector3 size, out float rhaFactor, out float density)
        {
            centre = default; rotation = Quaternion.identity; size = default; rhaFactor = 0f; density = 0f;
            var radio = part != null ? part.TryCast<Sprocket.Vehicles.Radios.Radio>() : null;
            if (radio == null) return false;
            var type = Era.TypeOf(radio);
            if (type == EraType.None) return false;
            size = Era.WorldSize(radio);
            BakedLook.Anchor(radio, out var at, out rotation, out _);   // where the model is drawn (as the damage model's box)
            centre = at + rotation * new Vector3(0f, size.y * 0.5f, 0f);
            var mat = Era.Material(type, Era.ThicknessMm(size));
            rhaFactor = mat.RhaFactor; density = mat.Density;
            return true;
        }

        /// <summary>The designer's penetration replay reached this ERA tile: its spent model (and thrown cover).</summary>
        public static bool EraReplaySetOff(Component part)
        {
            var radio = part != null ? part.TryCast<Sprocket.Vehicles.Radios.Radio>() : null;
            try { return radio != null && EraTileLook.SetOff(radio); } catch (System.Exception e) { Plugin.Logger.LogError($"ERA replay set-off failed: {e.Message}"); return false; }
        }

        /// <summary>The replay restarted or ended: the tile is intact again.</summary>
        public static bool EraReplayReset(Component part)
        {
            var radio = part != null ? part.TryCast<Sprocket.Vehicles.Radios.Radio>() : null;
            try { return radio != null && EraTileLook.Reset(radio); } catch { return false; }
        }

        /// <summary>Raised in battle as an ERA tile goes off (the tile's part), after its spent look is shown.</summary>
        public static event System.Action<Component> EraSetOff;

        internal static void RaiseEraSetOff(Component part)
        {
            try { EraSetOff?.Invoke(part); }
            catch (System.Exception e) { Plugin.Logger.LogError($"ERA set-off listener failed: {e.Message}"); }
        }

        /// <summary>Whether a world point is inside an intact ERA tile (a shell's fuze meets the tile, not the hull behind it).</summary>
        public static bool InEraTile(Vector3 point) => Era.InIntactTile(point);

        /// <summary>The title of a Module Overhaul part (they are all radios underneath), or null for any other part.</summary>
        public static string PartTitle(Component part)
        {
            try { return part != null ? Parts.Of(part.TryCast<Sprocket.Vehicles.VehicleComponent>())?.Title : null; } catch { return null; }
        }

        /// <summary>Hidden heat rating of a part (kW of waste heat at full load); 0 when untracked or cold.</summary>
        public static float HeatRating(Component part) =>
            part != null && Registry.ByComponent.TryGetValue(part.Pointer, out var m) ? Heat.RatingOf(m) : 0f;

        /// <summary>Sum of the heat ratings of every tracked part on the vehicle.</summary>
        public static float VehicleHeatRating(GameObject vehicle) => Find(vehicle) is VehicleRecord v ? Heat.VehicleRating(v) : 0f;

        /// <summary>Every engine sound type key (turbine/..., piston/fuel/stroke/layout).</summary>
        public static string[] EngineSoundTypes() => (string[])EngineSound.KnownTypes.Clone();

        /// <summary>Sound type key of an engine (a CombustionEngine component); null for anything else.</summary>
        public static string EngineSoundType(Component engine)
        {
            var ce = (engine as Sprocket.Vehicles.VehicleComponent)?.TryCast<Sprocket.Vehicles.Engines.CombustionEngine>();
            return ce == null ? null : EngineSound.TypeOf(FuelTypes.EngineBp(ce));
        }

        /// <summary>Replaces the sound of an engine type (or a shorter key, covering every type under it, e.g.
        /// "piston/diesel"). Null clips keep the vanilla ones. Applies to engines spawned afterwards.</summary>
        public static void RegisterEngineSound(string typeKey, EngineSoundSet sound) =>
            EngineSound.Register(typeKey, () => sound);

        /// <summary>Sets the exhaust emission of an engine type (or a shorter key covering every type under it, e.g.
        /// "piston/diesel"); null removes it. Applies to exhausts spawned afterwards.</summary>
        public static void RegisterEngineEmission(string typeKey, EmissionProfile profile) =>
            EngineEmission.Register(typeKey, profile);

        internal static VehicleRecord Find(GameObject go)
        {
            if (go == null) return null;
            var root = go.transform.root.gameObject;
            foreach (var v in Registry.Vehicles.Values)
                if (v.Root != null && v.Root.Pointer == root.Pointer) return v;
            return null;
        }
    }

    /// <summary>FCS types, lowest to highest. Requirements are minimums: a higher type does what a lower one does.</summary>
    internal enum FcsType { None, Mechanical, Electronic, Digital }

    /// <summary>
    /// The FCS (design §4b): the brain for accessories. Three types: Mechanical (no power), Electronic and Digital
    /// (powered). The vehicle's FCS is its best working one. Digital ranges on its own, without a rangefinder module.
    /// </summary>
    internal static class Fcs
    {
        internal static FcsType TypeOf(ModuleInfo m) => Parts.Of(m.Component)?.Fcs ?? FcsType.Electronic;

        internal static bool Powered(FcsType t) => t >= FcsType.Electronic;

        /// <summary>The best working FCS on the vehicle (a powered one counts only with power).</summary>
        internal static FcsType Level(VehicleRecord v)
        {
            if (v == null) return FcsType.None;
            bool power = Power.Has(v);
            var best = FcsType.None;
            foreach (var m in v.OfKind(ModuleKind.Fcs))
            {
                if (m.Fraction <= 0f) continue;
                var t = TypeOf(m);
                if (Powered(t) && !power) continue;
                if (t > best) best = t;
            }
            return best;
        }

        internal static bool Available(VehicleRecord v) => Level(v) != FcsType.None;

        internal static bool AtLeast(VehicleRecord v, FcsType t) => Level(v) >= t;
    }
}
