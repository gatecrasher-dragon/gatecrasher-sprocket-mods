using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>Designer: autoloaders that will not work, drawn in red over the scene (outline, distance lines).</summary>
    internal static class AutoloaderOverlay
    {
        internal sealed class Shape
        {
            public Transform Part;
            public readonly List<(Vector3 A, Vector3 B, string Label)> Lines = new();
        }

        private static readonly Color Red = new(0.95f, 0.15f, 0.12f, 0.95f);
        private static GUIStyle label;
        private static readonly List<Shape> shapes = new();
        private static readonly Vector3[] corner = new Vector3[8];
        private static bool failed;
        // Lines are uGUI images on an overlay canvas: IMGUI's DrawTexture is stripped from this game's build.
        private static GameObject canvasGo;
        private static readonly List<UnityEngine.UI.Image> pool = new();
        private static int used, lastDraw = -10;

        internal static void Draw()
        {
            if (failed || Event.current == null || Event.current.type != EventType.Repaint) return;
            used = 0;
            lastDraw = Time.frameCount;
            try
            {
                shapes.Clear();
                AutoloaderLook.Invalid(shapes);
                BustleLook.Invalid(shapes);
                var cam = Camera.main;
                if (shapes.Count == 0 || cam == null) { HideFrom(0); return; }
                label ??= new GUIStyle { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.LowerCenter };
                var old = GUI.color;
                GUI.color = Red;
                foreach (var s in shapes)
                {
                    Outline(cam, s.Part);
                    foreach (var (a, b, text) in s.Lines)
                    {
                        Line(cam, a, b, 2.5f);
                        if (text != null && Screen(cam, (a + b) * 0.5f, out var m))
                        {
                            GUI.color = Color.white;
                            label.normal.textColor = Color.black;
                            GUI.Label(new Rect(m.x - 59f, m.y - 23f, 120f, 20f), text, label);
                            label.normal.textColor = Red;
                            GUI.Label(new Rect(m.x - 60f, m.y - 24f, 120f, 20f), text, label);
                            GUI.color = Red;
                        }
                    }
                }
                GUI.color = old;
                HideFrom(used);
            }
            catch (Exception e) { failed = true; HideFrom(0); Plugin.Logger.LogError($"Autoloader overlay stopped: {e}"); }
        }

        /// <summary>Every frame: lines left from a frame whose GUI did not draw (the HUD gone, the scene changed) are hidden.</summary>
        internal static void Tick()
        {
            if (used > 0 && Time.frameCount - lastDraw > 2) { HideFrom(0); used = 0; }
        }

        private static void HideFrom(int n)
        {
            for (int i = n; i < pool.Count; i++)
                if (pool[i] != null && pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
        }

        private static UnityEngine.UI.Image Next()
        {
            if (canvasGo == null)
            {
                pool.Clear();
                canvasGo = new GameObject("Module Overhaul autoloader overlay");
                UnityEngine.Object.DontDestroyOnLoad(canvasGo);
                var canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 440;
            }
            while (pool.Count <= used)
            {
                var go = new GameObject("line");
                go.transform.SetParent(canvasGo.transform, false);
                var rt = go.AddComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = Vector2.zero;   // screen pixels from the bottom-left
                rt.pivot = new Vector2(0f, 0.5f);
                var img = go.AddComponent<UnityEngine.UI.Image>();
                img.raycastTarget = false;
                img.color = Red;
                pool.Add(img);
            }
            var line = pool[used++];
            if (!line.gameObject.activeSelf) line.gameObject.SetActive(true);
            return line;
        }

        /// <summary>The part's box (its renderers, in the part's own frame), as twelve edges.</summary>
        private static void Outline(Camera cam, Transform part)
        {
            if (part == null) return;
            var inv = part.worldToLocalMatrix;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            foreach (var r in part.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled) continue;
                var lb = r.localBounds;
                var m = inv * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(c);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                    any = true;
                }
            }
            if (!any) return;
            for (int i = 0; i < 8; i++)
                corner[i] = part.TransformPoint(new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
            for (int i = 0; i < 8; i++)
                for (int bit = 1; bit < 8; bit <<= 1)
                    if ((i & bit) == 0) Line(cam, corner[i], corner[i | bit], 2f);
        }

        private static bool Screen(Camera cam, Vector3 world, out Vector2 gui)
        {
            var p = cam.WorldToScreenPoint(world);
            gui = new Vector2(p.x, UnityEngine.Screen.height - p.y);
            return p.z > 0.05f;
        }

        private static void Line(Camera cam, Vector3 a, Vector3 b, float width)
        {
            // Clip to the near plane, so a line passing behind the camera still draws its visible part.
            var pa = cam.WorldToScreenPoint(a); var pb = cam.WorldToScreenPoint(b);
            const float near = 0.05f;
            if (pa.z < near && pb.z < near) return;
            if (pa.z < near || pb.z < near)
            {
                float t = (near - pa.z) / (pb.z - pa.z);
                var cut = cam.WorldToScreenPoint(Vector3.Lerp(a, b, t));
                if (pa.z < near) pa = cut; else pb = cut;
            }
            var p = new Vector2(pa.x, pa.y);   // screen space, y up (the canvas's)
            var d = new Vector2(pb.x, pb.y) - p;
            float len = d.magnitude;
            if (len < 0.5f) return;
            var rt = Next().rectTransform;
            rt.anchoredPosition = p;
            rt.sizeDelta = new Vector2(len, width);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }
    }
}
