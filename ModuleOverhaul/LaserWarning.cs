using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Laser warning sensor. It does nothing on its own: it only reacts to the two hooks in Api.
    /// - Api.LaserRangefinderActivated: a laser rangefinder (or a Digital FCS ranging) fired along a line.
    /// - Api.SaclosAimed: a SACLOS missile is being guided along a line.
    /// Each hook sends a narrow cone along that line. A sensor warns when its vehicle is inside the cone, the source is
    /// inside the sensor's own view angle (360 degrees for the standard sensor; smaller for later variants) and nothing
    /// stands between them. The sensor needs an FCS and power. The player gets a tone and a bearing marker; other mods
    /// get Api.LaserWarningRaised.
    /// </summary>
    internal static class LaserWarning
    {
        internal enum Threat { Rangefinder, Missile }

        internal static ConfigEntry<float> BeamHalfAngle, MissileHalfAngle, TargetRadius, MaxRange, LaseSeconds, MissileHold, DrawKw, Volume;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Laser warning";
            BeamHalfAngle = cfg.Bind(s, "Rangefinder cone half angle (deg)", 0.5f, "Half angle of the cone a laser rangefinder sends along its line.");
            MissileHalfAngle = cfg.Bind(s, "Missile guidance cone half angle (deg)", 1f, "Half angle of the cone along a SACLOS missile's aim line.");
            TargetRadius = cfg.Bind(s, "Vehicle radius (m)", 3f, "How far from the line a sensor may sit and still count as on the lased vehicle.");
            MaxRange = cfg.Bind(s, "Max range (m)", 6000f, "");
            LaseSeconds = cfg.Bind(s, "Rangefinder warning time (s)", 3f, "How long the marker stays after one lase.");
            MissileHold = cfg.Bind(s, "Missile warning hold (s)", 1f, "How long the missile warning lasts after the last guidance update.");
            DrawKw = cfg.Bind(s, "Sensor draw (kW)", 0.02f, "");
            Volume = cfg.Bind(s, "Warning volume", 0.6f, "");
        }

        internal sealed class Alert
        {
            internal Threat Kind;
            internal Vector3 Source;
            internal float Until;
            internal VehicleRecord Victim;
        }

        private static readonly Dictionary<IntPtr, List<Alert>> alerts = new();   // victim register -> live alerts

        /// <summary>The sensors work: an FCS and power.</summary>
        internal static bool Powered(VehicleRecord v) => Power.Has(v) && Fcs.Available(v);

        internal static float ViewOf(ModuleInfo m) => Parts.Of(m.Component)?.ViewDeg ?? 360f;

        /// <summary>Where a limited-view sensor looks: its model's +z (the window face), as the model is drawn.</summary>
        private static Vector3 Facing(ModuleInfo m)
        {
            try
            {
                var radio = m.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                if (radio != null) { BakedLook.Anchor(radio, out _, out var rot, out _); return rot * Vector3.forward; }
            }
            catch { }
            return m.Component.transform.forward;
        }

        /// <summary>Designer panel: the sensor's view angle.</summary>
        [HarmonyLib.HarmonyPatch(typeof(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor), nameof(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static void Postfix(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor __instance, Sprocket.UI.IGUILayout layout)
            {
                try
                {
                    var def = Parts.OfGuid(__instance.target?.GUID);
                    if (layout == null || def?.Kind != ModuleKind.LaserWarning) return;
                    var d = new Sprocket.UI.IGUIElementDrawer(layout.Pointer);
                    layout.BeginDropdown("Laser warning", true, null);
                    d.InfoField($"View: {def.ViewDeg:0}\u00b0", 1);
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Laser warning panel failed: {e.Message}"); }
            }
        }

        /// <summary>A cone along a line from the shooter: warns every sensor it reaches. Returns the vehicles warned.</summary>
        internal static int Emit(GameObject shooter, Vector3 origin, Vector3 direction, Threat kind)
        {
            if (direction.sqrMagnitude < 1e-6f) return 0;
            direction.Normalize();
            IntPtr own = IntPtr.Zero;
            try { if (shooter != null) own = shooter.transform.root.Pointer; } catch { }
            float tan = Mathf.Tan((kind == Threat.Missile ? MissileHalfAngle.Value : BeamHalfAngle.Value) * Mathf.Deg2Rad);
            float radius = TargetRadius.Value, max = MaxRange.Value;
            int warned = 0;
            foreach (var v in Registry.Vehicles.Values)
            {
                if (!v.Alive) continue;
                IntPtr root = v.Root.transform.Pointer;
                if (root == own) continue;
                bool any = false, powered = false, hit = false;
                foreach (var m in v.OfKind(ModuleKind.LaserWarning))
                {
                    if (m.Fraction <= 0f || m.Component == null) continue;
                    if (!any) { any = true; powered = Powered(v); }
                    if (!powered) break;
                    var t = m.Component.transform;
                    Vector3 rel = t.position - origin;
                    float along = Vector3.Dot(rel, direction);
                    if (along <= 1f || along > max) continue;
                    if ((rel - direction * along).magnitude > along * tan + radius) continue;
                    float view = ViewOf(m);
                    if (view < 359.5f && Vector3.Angle(Facing(m), -rel) > view * 0.5f) continue;   // outside this sensor's view
                    if (Blocked(origin, t.position, own, root)) continue;
                    hit = true;
                    break;
                }
                if (!hit) continue;
                warned++;
                // One warning per attack: hooks that keep coming (a missile's guidance, repeated lases) only extend it.
                if (Raise(v, origin, kind)) Api.RaiseLaserWarning(v.Root, shooter, kind.ToString());
            }
            return warned;
        }

        /// <summary>Something other than the two vehicles stands on the line.</summary>
        private static bool Blocked(Vector3 from, Vector3 to, IntPtr shooterRoot, IntPtr victimRoot)
        {
            Vector3 d = to - from;
            float dist = d.magnitude;
            if (dist < 0.5f) return false;
            var hits = Physics.RaycastAll(new Ray(from, d / dist), dist - 0.05f, -1, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                var t = h.transform;
                if (t == null) continue;
                IntPtr r = t.root.Pointer;
                if (r == shooterRoot || r == victimRoot) continue;
                return true;
            }
            return false;
        }

        /// <summary>Starts or extends the warning of this kind from this source (within 25 m). True when it is a new one.</summary>
        private static bool Raise(VehicleRecord v, Vector3 source, Threat kind)
        {
            if (!alerts.TryGetValue(v.Register.Pointer, out var list)) alerts[v.Register.Pointer] = list = new();
            float until = Time.time + (kind == Threat.Missile ? MissileHold.Value : LaseSeconds.Value);
            Alert found = null;
            foreach (var a in list)
                if (a.Kind == kind && (a.Source - source).sqrMagnitude < 25f * 25f) { found = a; break; }
            bool fresh = found == null;
            if (fresh) list.Add(found = new Alert { Kind = kind, Victim = v });
            found.Source = source; found.Until = until;
            if (fresh && v == Repair.PlayerVehicle())
            {
                Play(kind, false);
                if (kind == Threat.Missile) nextMissileTone = Time.unscaledTime + TickEvery;
            }
            return fresh;
        }

        internal static void Forget(VehicleRecord v) => alerts.Remove(v.Register.Pointer);

        /// <summary>Whether the vehicle's sensor is warning right now (for other mods).</summary>
        internal static bool Active(VehicleRecord v, out Threat kind, out Vector3 source)
        {
            kind = default; source = default;
            if (!alerts.TryGetValue(v.Register.Pointer, out var list)) return false;
            bool any = false;
            foreach (var a in list)
            {
                if (any && a.Kind != Threat.Missile) continue;   // a missile outranks a lase
                kind = a.Kind; source = a.Source; any = true;
            }
            return any;
        }

        // ---- player: tones ---------------------------------------------------------------------------------------

        private static AudioSource source;
        private static AudioClip laseClip, missileClip;
        private static float nextMissileTone, lastLaseTone = -10f;
        private static bool audioFailed;

        /// <summary>Once a frame: repeats the missile tone while a missile warning is live on the player's vehicle.</summary>
        private const float TickEvery = 1.5f;
        private static readonly List<IntPtr> empty = new();

        /// <summary>Once a frame: ends the warnings whose hooks stopped coming (one Api.LaserWarningEnded each), and on
        /// the player's vehicle keeps a quiet tick going while a missile warning lasts.</summary>
        internal static void Tick()
        {
            if (alerts.Count == 0) return;
            float now = Time.time;
            foreach (var kv in alerts)
            {
                var l = kv.Value;
                for (int i = l.Count - 1; i >= 0; i--)
                {
                    if (now < l[i].Until) continue;
                    var a = l[i];
                    l.RemoveAt(i);
                    if (a.Victim != null && a.Victim.Alive) Api.RaiseLaserWarningEnded(a.Victim.Root, a.Kind.ToString());
                }
                if (l.Count == 0) empty.Add(kv.Key);
            }
            foreach (var k in empty) alerts.Remove(k);
            empty.Clear();

            var v = Repair.PlayerVehicle();
            if (v == null || !alerts.TryGetValue(v.Register.Pointer, out var list)) return;
            bool missile = false;
            foreach (var a in list) if (a.Kind == Threat.Missile) missile = true;
            if (missile && Time.unscaledTime >= nextMissileTone)
            {
                nextMissileTone = Time.unscaledTime + TickEvery;
                Play(Threat.Missile, true);
            }
        }

        private static AudioClip tickClip;

        /// <summary>The alert tone of a new warning, or (quiet) the soft tick that marks a missile warning still running.</summary>
        private static void Play(Threat kind, bool quiet)
        {
            if (audioFailed) return;
            try
            {
                if (kind == Threat.Rangefinder)
                {
                    if (Time.unscaledTime - lastLaseTone < 0.3f) return;
                    lastLaseTone = Time.unscaledTime;
                }
                if (source == null)
                {
                    var go = new GameObject("ModuleOverhaul Laser Warning");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    go.hideFlags = HideFlags.HideAndDontSave;
                    source = go.AddComponent<AudioSource>();
                    source.spatialBlend = 0f;
                    source.playOnAwake = false;
                    laseClip = TurbineSound.MakeClip("laser warning", Tone(new[] { 1800f, 1800f }, 0.07f, 0.06f), 1, Rate);
                    missileClip = TurbineSound.MakeClip("missile warning", Tone(new[] { 1100f, 1500f, 1100f, 1500f }, 0.12f, 0.03f), 1, Rate);
                    tickClip = TurbineSound.MakeClip("missile warning tick", Tone(new[] { 900f }, 0.05f, 0.01f), 1, Rate);
                }
                float vol = Mathf.Clamp01(Volume.Value);
                if (quiet) source.PlayOneShot(tickClip, vol * 0.35f);
                else source.PlayOneShot(kind == Threat.Missile ? missileClip : laseClip, vol);
            }
            catch (Exception e) { audioFailed = true; Plugin.Logger.LogError($"Laser warning tone failed: {e.Message}"); }
        }

        private const int Rate = 22050;

        /// <summary>A row of beeps: each a soft tone (a little third harmonic) with faded edges, a gap after it.</summary>
        private static float[] Tone(float[] hz, float beep, float gap)
        {
            int nb = (int)(beep * Rate), ng = (int)(gap * Rate);
            var d = new float[hz.Length * (nb + ng)];
            for (int k = 0; k < hz.Length; k++)
                for (int i = 0; i < nb; i++)
                {
                    float t = i / (float)Rate, w = 2f * Mathf.PI * hz[k] * t;
                    float s = Mathf.Sin(w) + 0.12f * Mathf.Sin(3f * w);
                    float edge = Mathf.Min(1f, Mathf.Min(i, nb - 1 - i) / (0.012f * Rate));
                    d[k * (nb + ng) + i] = 0.45f * s * edge;
                }
            return d;
        }

        // ---- player: bearing marker ------------------------------------------------------------------------------

        private static GUIStyle label;
        private static readonly Color LaseColour = new(1f, 0.75f, 0.15f), MissileColour = new(1f, 0.2f, 0.15f);

        /// <summary>Repaint only: a marker on a ring round the screen centre at each source's bearing from the view.</summary>
        internal static void Draw()
        {
            var v = Repair.PlayerVehicle();
            if (v == null || !alerts.TryGetValue(v.Register.Pointer, out var list) || list.Count == 0) return;
            var cam = Camera.main;
            if (cam == null || !v.Alive) return;
            Vector3 f = cam.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) return;
            Vector3 at = v.Root.transform.position;
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f, ring = Screen.height * 0.24f;
            label ??= new GUIStyle { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            var old = GUI.color;
            foreach (var a in list)
            {
                if (Time.time >= a.Until) continue;
                Vector3 to = a.Source - at; to.y = 0f;
                if (to.sqrMagnitude < 1f) continue;
                float ang = Vector3.SignedAngle(f, to, Vector3.up) * Mathf.Deg2Rad;
                float x = cx + Mathf.Sin(ang) * ring, y = cy - Mathf.Cos(ang) * ring;
                var col = a.Kind == Threat.Missile ? MissileColour : LaseColour;
                if (a.Kind == Threat.Missile && Mathf.Repeat(Time.unscaledTime, 0.8f) > 0.55f) col.a = 0.45f;   // slow flash
                GUI.color = col;
                GUI.DrawTexture(new Rect(x - 7f, y - 7f, 14f, 14f), Texture2D.whiteTexture);
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(x - 3f, y - 3f, 6f, 6f), Texture2D.whiteTexture);
                label.normal.textColor = col;
                GUI.color = Color.white;
                GUI.Label(new Rect(x - 50f, y + 8f, 100f, 18f), a.Kind == Threat.Missile ? "MISSILE" : "LASER", label);
            }
            GUI.color = old;
        }
    }
}
