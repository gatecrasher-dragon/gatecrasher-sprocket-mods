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

        internal static void Draw()
        {
            if (failed || Event.current == null || Event.current.type != EventType.Repaint) return;
            try
            {
                shapes.Clear();
                AutoloaderLook.Invalid(shapes);
                BustleLook.Invalid(shapes);
                if (shapes.Count == 0) return;
                var cam = Camera.main;
                if (cam == null) return;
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
            }
            catch (Exception e) { failed = true; Plugin.Logger.LogError($"Autoloader overlay stopped: {e}"); }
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
            var p = new Vector2(pa.x, UnityEngine.Screen.height - pa.y);
            var q = new Vector2(pb.x, UnityEngine.Screen.height - pb.y);
            var d = q - p;
            float len = d.magnitude;
            if (len < 0.5f) return;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, p);
            GUI.DrawTexture(new Rect(p.x, p.y - width * 0.5f, len, width), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }
    }
}
