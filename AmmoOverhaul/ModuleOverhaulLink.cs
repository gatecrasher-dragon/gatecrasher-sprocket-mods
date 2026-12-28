using System;
using System.Reflection;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Optional link to Module Overhaul (found by reflection; everything answers "no" without it): ERA tiles are
    /// armour boxes with their own kinetic/HEAT material, and plate structures sitting on a tile are decoration
    /// only (not armour) — the penetration simulator's plate picture follows both.
    /// </summary>
    internal static class ModuleOverhaulLink
    {
        private static bool resolved;
        private static MethodInfo isDecoration, eraBox, rangefinder, eraSetOff, eraReset;
        private static Func<GameObject, Vector3, Vector3, int> laserFired, saclosAimed;

        /// <summary>Module Overhaul's hook for a rangefinder activation along a line (it decides whether it was a laser).</summary>
        internal static void LaserRangefinderActivated(GameObject vehicle, Vector3 origin, Vector3 direction)
        {
            Resolve();
            if (laserFired == null || vehicle == null) return;
            try { laserFired(vehicle, origin, direction); } catch { }
        }

        /// <summary>Module Overhaul's hook for a SACLOS missile guided along an aim line.</summary>
        internal static void SaclosAimed(GameObject vehicle, Vector3 origin, Vector3 direction)
        {
            Resolve();
            if (saclosAimed == null || vehicle == null) return;
            try { saclosAimed(vehicle, origin, direction); } catch { }
        }

        internal static bool Present { get { Resolve(); return eraBox != null; } }

        /// <summary>Module Overhaul has rangefinder modules (manual estimation then gets its range error).</summary>
        internal static bool HasRangefinders { get { Resolve(); return rangefinder != null; } }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                var api = Type.GetType("ModuleOverhaul.Api, ModuleOverhaul");
                if (api == null) return;
                isDecoration = api.GetMethod("IsEraDecoration");
                eraBox = api.GetMethod("EraBox");
                rangefinder = api.GetMethod("Rangefinder");
                eraSetOff = api.GetMethod("EraReplaySetOff");
                eraReset = api.GetMethod("EraReplayReset");
                try
                {
                    var lf = api.GetMethod("LaserRangefinderActivated");
                    if (lf != null) laserFired = (Func<GameObject, Vector3, Vector3, int>)Delegate.CreateDelegate(typeof(Func<GameObject, Vector3, Vector3, int>), lf, false);
                    var sa = api.GetMethod("SaclosAimed");
                    if (sa != null) saclosAimed = (Func<GameObject, Vector3, Vector3, int>)Delegate.CreateDelegate(typeof(Func<GameObject, Vector3, Vector3, int>), sa, false);
                }
                catch { }
                var setOff = api.GetEvent("EraSetOff");
                if (setOff != null) setOff.AddEventHandler(null, new Action<Component>(OnBattleSetOff));
                var query = api.GetField("ApsRoundQuery");
                if (query != null) query.SetValue(null, new Func<int, int>(ApsRound));
                var launched = api.GetEvent("ApsLaunched");
                if (launched != null) launched.AddEventHandler(null, new Action<GameObject, Vector3, Vector3>(OnApsLaunched));
                var aps = api.GetEvent("ApsIntercepted");
                if (aps != null) aps.AddEventHandler(null, new Action<GameObject, Vector3, Vector3>(OnApsIntercepted));
                Plugin.Verb($"Module Overhaul found: ERA {(eraBox != null ? "linked" : "not available")}.");
            }
            catch (Exception e) { Plugin.Verb($"Module Overhaul link failed: {e.Message}"); }
        }

        /// <summary>Hooks Module Overhaul's battle set-off event (once; called from the first shell event).</summary>
        internal static void Hook() => Resolve();

        /// <summary>An active protection launcher fired: a small puff at its muzzle.</summary>
        private static void OnApsLaunched(GameObject vehicle, Vector3 muzzle, Vector3 dir)
        {
            try
            {
                ImpactEffects.OnEvent(new ShellEventInfo
                {
                    Event = ShellEvent.Explosion, AmmoType = "HE",
                    Position = muzzle, Normal = dir, Velocity = dir, Departure = dir, CalibreMm = 25f,
                });
            }
            catch (Exception e) { Plugin.Verb($"APS launch effect failed: {e.Message}"); }
        }

        private static readonly System.Collections.Generic.HashSet<int> stripped = new();

        /// <summary>An APHE round an active protection system has set off in flight: it arrives as its solid slug (once).</summary>
        internal static bool TakeStripped(int projectileId) => stripped.Count > 0 && stripped.Remove(projectileId);

        /// <summary>What an active protection interception does to this round: 0 no filler (not stopped), 1 destroyed,
        /// 2 an APHE round: the filler is gone and the slug flies on.</summary>
        private static int ApsRound(int projectileId)
        {
            try
            {
                int type = ProjectileKill.TypeIdOf(projectileId);
                if (type < 0) return 1;
                int kind = LauncherWarheads.IsTandemTypeId(type) ? AmmoKinds.HEAT : AmmoKinds.OfTypeId(type);
                if (!ShellFiller.HasFiller(kind)) return 0;
                if (!ApheDetonation.HasSlug(kind)) return 1;
                if (stripped.Count > 256) stripped.Clear();
                stripped.Add(projectileId);
                return 2;
            }
            catch { return 1; }
        }

        /// <summary>Module Overhaul's active protection destroyed a round in flight: a small explosion where it was.</summary>
        private static void OnApsIntercepted(GameObject vehicle, Vector3 at, Vector3 dir)
        {
            try
            {
                ImpactEffects.OnEvent(new ShellEventInfo
                {
                    Event = ShellEvent.Explosion, AmmoType = "HE",
                    Position = at, Normal = -dir, Velocity = dir, Departure = dir, CalibreMm = 75f,
                });
            }
            catch (Exception e) { Plugin.Verb($"APS interception effect failed: {e.Message}"); }
        }

        private static void OnBattleSetOff(Component c)
        {
            Transform root = null;
            try { root = c != null ? c.transform.root : null; } catch { }
            EraBlast(c, Vector3.zero, root);
        }

        /// <summary>An ERA tile going off: our explosion at its face and a scorch on the plate it sat on.</summary>
        internal static void EraBlast(Component c, Vector3 shotDir, Transform parent)
        {
            using var _t = Hitch.Time("ERA blast");
            try
            {
                if (!EraBox(c, out var centre, out var rot, out var size, out _, out _)) return;
                Vector3 up = rot * Vector3.up, dir = shotDir.sqrMagnitude > 1e-6f ? shotDir.normalized : -up;
                ImpactEffects.OnEvent(new ShellEventInfo
                {
                    Event = ShellEvent.Explosion, AmmoType = "HE",
                    Position = centre + up * (size.y * 0.5f), Normal = up,
                    Velocity = dir, Departure = dir,
                    CalibreMm = Mathf.Clamp(Mathf.Max(size.x, size.z) * 450f, 60f, 180f),   // 1.5x: the blast sits behind the brick
                });
                ParallaxMarks.EraScorch(centre - up * (size.y * 0.5f), up, size, parent);
                Plugin.Verb($"ERA blast at {centre}: effect and scorch{(parent != null ? $" under '{parent.name}'" : ", no vehicle")}.");
            }
            catch (Exception e) { Plugin.Verb($"ERA blast failed: {e.Message}"); }
        }

        internal static bool IsEraDecoration(Component plate)
        {
            Resolve();
            if (isDecoration == null || plate == null) return false;
            try { return (bool)isDecoration.Invoke(null, new object[] { plate }); }
            catch { return false; }
        }

        /// <summary>The vehicle's best working rangefinder module: type, seconds per reading, error bound (fraction of range + metres).</summary>
        internal static bool Rangefinder(GameObject vehicle, out string type, out float delay, out float errorFraction, out float errorMetres)
        {
            type = null; delay = 0f; errorFraction = 0f; errorMetres = 0f;
            Resolve();
            if (rangefinder == null || vehicle == null) return false;
            try
            {
                var args = new object[] { vehicle, null, null, null, null };
                if (!(bool)rangefinder.Invoke(null, args)) return false;
                type = (string)args[1]; delay = (float)args[2]; errorFraction = (float)args[3]; errorMetres = (float)args[4];
                return true;
            }
            catch { return false; }
        }

        /// <summary>The penetration replay reached this ERA tile: Module Overhaul shows it going off.</summary>
        internal static bool EraReplaySetOff(Component c)
        {
            Resolve();
            if (eraSetOff == null || c == null) return false;
            try { return (bool)eraSetOff.Invoke(null, new object[] { c }); } catch { return false; }
        }

        /// <summary>The replay restarted or ended: the tile is shown intact again.</summary>
        internal static void EraReplayReset(Component c)
        {
            Resolve();
            if (eraReset == null || c == null) return;
            try { eraReset.Invoke(null, new object[] { c }); } catch { }
        }

        private static Func<Vector3, bool> inEra;
        private static bool inEraResolved;

        /// <summary>Whether a world point is inside an intact ERA tile (false without Module Overhaul).</summary>
        internal static bool InEraTile(Vector3 p)
        {
            if (!inEraResolved)
            {
                inEraResolved = true;
                try
                {
                    var m = Type.GetType("ModuleOverhaul.Api, ModuleOverhaul")?.GetMethod("InEraTile");
                    if (m != null) inEra = (Func<Vector3, bool>)Delegate.CreateDelegate(typeof(Func<Vector3, bool>), m);
                }
                catch { }
            }
            if (inEra == null) return false;
            try { return inEra(p); } catch { return false; }
        }

        private static int eraDiagCount;

        /// <summary>Diagnostic: logs (verbose, first 120) a shell event on an ERA brick or the face just behind one.</summary>
        internal static void EraDiag(string where, ShellEventInfo info, string what)
        {
            if (!Plugin.Verbose.Value || eraDiagCount >= 120) return;
            Vector3 p = info.Position, n = info.Normal.sqrMagnitude > 1e-8f ? info.Normal.normalized : Vector3.up;
            bool inBrick = InEraTile(p) || InEraTile(p - n * 0.02f), behind = !inBrick && InEraTile(p + n * 0.02f);
            if (!inBrick && !behind) return;
            eraDiagCount++;
            Plugin.Logger.LogInfo($"ERA diag {where}: {info.AmmoType} {info.Event} {(inBrick ? "on brick" : "behind brick")} at {p.x:0.000},{p.y:0.000},{p.z:0.000} " +
                                  $"parent '{(info.Parent != null ? info.Parent.name : "none")}'{(info.Parent != null ? $" active {info.Parent.gameObject.activeInHierarchy}, root '{info.Parent.root.name}'" : "")}: {what}");
        }

        private static MethodInfo partTitle;
        private static bool titleResolved;

        /// <summary>A Module Overhaul part's own title (its parts are radios underneath), else null.</summary>
        internal static string PartTitle(Component c)
        {
            if (c == null) return null;
            if (!titleResolved)
            {
                titleResolved = true;
                try { partTitle = Type.GetType("ModuleOverhaul.Api, ModuleOverhaul")?.GetMethod("PartTitle"); } catch { }
            }
            if (partTitle == null) return null;
            try { return partTitle.Invoke(null, new object[] { c }) as string; } catch { return null; }
        }

        /// <summary>A part's display name: Module Overhaul's title, else the game type made readable.</summary>
        internal static string NameOf(Component c, string typeName) => PartTitle(c) ?? ShellFeed.Pretty(typeName);

        internal static bool IsEraTile(Component c) => EraBox(c, out _, out _, out _, out _, out _);

        /// <summary>A tile's armour box in world space and its damage-model material (rhaFactor, density).</summary>
        internal static bool EraBox(Component c, out Vector3 centre, out Quaternion rotation, out Vector3 size, out float rhaFactor, out float density)
        {
            centre = default; rotation = Quaternion.identity; size = default; rhaFactor = 0f; density = 0f;
            Resolve();
            if (eraBox == null || c == null) return false;
            try
            {
                var args = new object[] { c, null, null, null, null, null };
                if (!(bool)eraBox.Invoke(null, args)) return false;
                centre = (Vector3)args[1]; rotation = (Quaternion)args[2]; size = (Vector3)args[3];
                rhaFactor = (float)args[4]; density = (float)args[5];
                return true;
            }
            catch { return false; }
        }
    }
}
