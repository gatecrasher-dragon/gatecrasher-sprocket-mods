using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Player TV missile lock: the first fire press locks the point under the crosshair (following the
    /// part it hit), shows a green tracking square there and plays a lock tone. A second press within
    /// the lock time fires at that lock; otherwise the lock, square and tone are dropped and the Launcher
    /// is idle again. AI-fired TV missiles are unaffected.
    /// </summary>
    internal static class TvLock
    {
        internal sealed class Lock
        {
            public Cannon Cannon;
            public float Start;
            public int LastFrame;
            public Transform Target;
            public Vector3 Local, World;

            public Vector3 Point => Target != null && !Target.WasCollected ? Target.TransformPoint(Local) : World;
        }

        internal const float LockSeconds = 2f;
        private static Lock pending;
        private static readonly Dictionary<IntPtr, Lock> fired = new(); // cannon -> lock its last salvo flies to

        /// <summary>
        /// Called for a player Fire on a TV Launcher. True = let the shot go (second press); false = the
        /// press only made, or is still holding, the lock.
        /// </summary>
        internal static bool OnFirePress(Cannon cannon, WeaponBehaviour weapon)
        {
            int frame = Time.frameCount;
            if (pending != null && pending.Cannon != null && pending.Cannon.Pointer == cannon.Pointer)
            {
                // Still held from the press that made the lock (the game may call Fire every frame).
                if (frame - pending.LastFrame <= 1) { pending.LastFrame = frame; return false; }
                fired[cannon.Pointer] = pending;
                LauncherLog.Info($"TV: fired at the lock after {Time.time - pending.Start:0.00} s.");
                Clear();
                return true;
            }
            if (!weapon.CanFire) return true; // not loaded: nothing to lock for
            var l = Make(cannon);
            l.LastFrame = frame;
            pending = l;
            LockTone.Play();
            LauncherLog.Info($"TV: lock set at {l.World} on {(l.Target != null ? l.Target.name : "terrain/none")}; press again within {LockSeconds:0} s to fire.");
            return false;
        }

        /// <summary>The lock a player's TV round should fly to, if one was fired from this Launcher.</summary>
        internal static Lock FiredLock(Cannon cannon) =>
            cannon != null && fired.TryGetValue(cannon.Pointer, out var l) ? l : null;

        private static Lock Make(Cannon cannon)
        {
            var l = new Lock { Cannon = cannon, Start = Time.time };
            Ray ray;
            if (!LauncherRuntime.TryPlayerAim(out ray))
                ray = new Ray(cannon.transform.position, cannon.transform.forward);
            Transform own = cannon.transform.root;
            float best = float.MaxValue;
            RaycastHit hit = default;
            foreach (var h in Physics.RaycastAll(ray, 8000f))
            {
                var t = h.transform;
                if (t == null || t == own || t.IsChildOf(own)) continue;
                if (h.distance < best) { best = h.distance; hit = h; }
            }
            if (best < float.MaxValue)
            {
                l.World = hit.point;
                l.Target = hit.transform;
                l.Local = hit.transform.InverseTransformPoint(hit.point);
            }
            else l.World = ray.origin + ray.direction * 4000f;
            return l;
        }

        private static void Clear()
        {
            pending = null;
            LockTone.Stop();
            Square.Hide();
        }

        /// <summary>Per frame: drop an expired lock, keep the square on the track point.</summary>
        internal static void Update()
        {
            if (pending == null) { Square.Hide(); return; }
            bool gone = pending.Cannon == null || pending.Cannon.WasCollected || !LauncherRuntime.IsPlayer(pending.Cannon);
            if (gone || Time.time - pending.Start > LockSeconds)
            {
                if (!gone) LauncherLog.Info("TV: lock dropped (no second press); Launcher idle.");
                Clear();
                return;
            }
            Square.Show(pending.Point);
        }

        /// <summary>The green tracking square (screen-space UI, like the range scales).</summary>
        private static class Square
        {
            private static GameObject canvas;
            private static UnityEngine.UI.Image[] sides;
            private static readonly Color Green = new(0.2f, 1f, 0.2f, 0.95f);
            private const float Size = 20f, Thickness = 1f; // 20 x 20 px outline, 1 px lines

            internal static void Show(Vector3 world)
            {
                var cam = Camera.main;
                if (cam == null) { Hide(); return; }
                Vector3 s = cam.WorldToScreenPoint(world);
                if (s.z <= 0f) { Hide(); return; }
                Ensure();
                if (!canvas.activeSelf) canvas.SetActive(true);
                // Outer edge exactly Size x Size: lines run along the inside of the box.
                float x0 = Mathf.Round(s.x - Size * 0.5f), y0 = Mathf.Round(s.y - Size * 0.5f);
                Place(0, new Vector2(x0, y0 + Size - Thickness), new Vector2(Size, Thickness)); // top
                Place(1, new Vector2(x0, y0), new Vector2(Size, Thickness));                    // bottom
                Place(2, new Vector2(x0, y0), new Vector2(Thickness, Size));                    // left
                Place(3, new Vector2(x0 + Size - Thickness, y0), new Vector2(Thickness, Size)); // right
            }

            internal static void Hide()
            {
                if (canvas != null && canvas.activeSelf) canvas.SetActive(false);
            }

            /// <summary>Places a line by its bottom-left corner, in whole screen pixels.</summary>
            private static void Place(int i, Vector2 corner, Vector2 size)
            {
                var r = sides[i].rectTransform;
                r.anchoredPosition = corner;
                r.sizeDelta = size;
            }

            private static void Ensure()
            {
                if (canvas != null) return;
                canvas = new GameObject("AmmoOverhaul TV Lock Canvas");
                UnityEngine.Object.DontDestroyOnLoad(canvas);
                var c = canvas.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 410;
                sides = new UnityEngine.UI.Image[4];
                for (int i = 0; i < 4; i++)
                {
                    var go = new GameObject("TV lock side");
                    go.transform.SetParent(canvas.transform, false);
                    var rt = go.AddComponent<RectTransform>();
                    rt.anchorMin = rt.anchorMax = Vector2.zero;
                    rt.pivot = Vector2.zero;
                    var img = go.AddComponent<UnityEngine.UI.Image>();
                    img.color = Green;
                    img.raycastTarget = false;
                    sides[i] = img;
                }
            }
        }
    }

    /// <summary>The lock tone: a generated, pulsing 1 kHz beep, looped while a lock is held.</summary>
    internal static class LockTone
    {
        private static AudioSource source;
        private static bool failed;

        internal static void Play()
        {
            if (failed) return;
            try
            {
                Ensure();
                if (!source.isPlaying) source.Play();
            }
            catch (Exception e)
            {
                failed = true;
                LauncherLog.Warn($"Lock tone unavailable: {e.Message}");
            }
        }

        internal static void Stop()
        {
            try { if (source != null && !source.WasCollected && source.isPlaying) source.Stop(); } catch { }
        }

        private static void Ensure()
        {
            if (source != null && !source.WasCollected) return;
            const int rate = 44100;
            const float seconds = 0.5f;
            int n = (int)(rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                bool on = (t % 0.25f) < 0.15f; // 4 beeps a second
                float env = on ? Mathf.Clamp01(Math.Min(t % 0.25f, 0.15f - t % 0.25f) * 200f) : 0f;
                data[i] = 0.35f * env * Mathf.Sin(2f * Mathf.PI * 1000f * t);
            }
            var clip = AudioClip.Create("AmmoOverhaul TV lock tone", n, 1, rate, false);
            clip.SetData(new Il2CppStructArray<float>(data), 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            var go = new GameObject("AmmoOverhaul TV lock tone");
            UnityEngine.Object.DontDestroyOnLoad(go);
            source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0.6f;
            source.playOnAwake = false;
            source.ignoreListenerPause = true;
        }
    }
}
