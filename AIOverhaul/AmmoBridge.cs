using System;
using System.Reflection;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace AIOverhaul
{
    /// <summary>
    /// Talks to the Ammunition Overhaul's public AiAmmoApi by reflection, so this mod also works
    /// without it (ammo switching is then off).
    /// </summary>
    internal static class AmmoBridge
    {
        private static bool resolved;
        private static Func<GameObject, LoadTask> taskForWeapon;
        private static Func<LoadTask, string[]> availableTypes;
        private static Func<LoadTask, string> loadedType, wantedType, preferredType;
        private static Func<string, int> penetrationRank;
        private static Func<GameObject, string, float, float> penetrationAt;
        private static Action<LoadTask, string> setPreferredType;
        private static Func<LoadTask, string, float> switchSeconds;   // API 3+
        private static Func<LoadTask, int> magazineRounds;            // API 3+
        private static Func<GameObject, int> guidedInFlight;          // API 4+

        internal static bool Available { get { Resolve(); return setPreferredType != null; } }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type api = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    api = asm.GetType("AmmoOverhaul.AiAmmoApi", false);
                    if (api != null) break;
                }
                if (api == null) return;
                taskForWeapon = Make<Func<GameObject, LoadTask>>(api, "TaskForWeapon");
                availableTypes = Make<Func<LoadTask, string[]>>(api, "AvailableTypes");
                loadedType = Make<Func<LoadTask, string>>(api, "LoadedType");
                wantedType = Make<Func<LoadTask, string>>(api, "WantedType");
                preferredType = Make<Func<LoadTask, string>>(api, "PreferredType");
                penetrationRank = Make<Func<string, int>>(api, "PenetrationRank");
                penetrationAt = Make<Func<GameObject, string, float, float>>(api, "PenetrationAt"); // API 2+
                setPreferredType = Make<Action<LoadTask, string>>(api, "SetPreferredType");
                switchSeconds = Make<Func<LoadTask, string, float>>(api, "SwitchSeconds");
                magazineRounds = Make<Func<LoadTask, int>>(api, "MagazineRounds");
                guidedInFlight = Make<Func<GameObject, int>>(api, "GuidedMissilesInFlight");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Ammunition Overhaul API could not be used: {e.Message}");
                setPreferredType = null;
            }
        }

        private static T Make<T>(Type api, string name) where T : Delegate
        {
            var m = api.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
            return m == null ? null : (T)Delegate.CreateDelegate(typeof(T), m, false);
        }

        internal static LoadTask TaskForWeapon(GameObject weapon) { Resolve(); try { return taskForWeapon?.Invoke(weapon); } catch { return null; } }
        internal static string[] AvailableTypes(LoadTask t) { Resolve(); try { return availableTypes?.Invoke(t) ?? Array.Empty<string>(); } catch { return Array.Empty<string>(); } }
        internal static string LoadedType(LoadTask t) { Resolve(); try { return loadedType?.Invoke(t); } catch { return null; } }
        internal static string WantedType(LoadTask t) { Resolve(); try { return wantedType?.Invoke(t); } catch { return null; } }
        internal static string PreferredType(LoadTask t) { Resolve(); try { return preferredType?.Invoke(t); } catch { return null; } }
        internal static void SetPreferredType(LoadTask t, string label) { Resolve(); try { setPreferredType?.Invoke(t, label); } catch { } }

        /// <summary>Armour (mm) this weapon's type gets through at this distance; -1 when unknown (older ammo mod).</summary>
        internal static float PenetrationAt(GameObject weapon, string label, float distance)
        {
            Resolve();
            if (penetrationAt == null || weapon == null) return -1f;
            try { return penetrationAt(weapon, label, distance); } catch { return -1f; }
        }

        /// <summary>Seconds a change to this type silences the gun (autocannon magazine change); 0 for other guns, -1 when none is left.</summary>
        internal static float SwitchSeconds(LoadTask t, string label) { Resolve(); try { return switchSeconds?.Invoke(t, label) ?? 0f; } catch { return 0f; } }

        /// <summary>Rounds ready without a loader trip, or -1 when the gun is not an autocannon.</summary>
        internal static int MagazineRounds(LoadTask t) { Resolve(); try { return magazineRounds?.Invoke(t) ?? -1; } catch { return -1; } }

        /// <summary>Guided missiles from this weapon still steering on its aim line.</summary>
        internal static int GuidedInFlight(GameObject weapon) { Resolve(); try { return guidedInFlight?.Invoke(weapon) ?? 0; } catch { return 0; } }

        internal static int PenetrationRank(string label)
        {
            Resolve();
            try { if (penetrationRank != null) return penetrationRank(label); } catch { }
            return label switch { "AP" => 3, "APHE" => 2, "HE" => 1, _ => 0 };
        }
    }
}
