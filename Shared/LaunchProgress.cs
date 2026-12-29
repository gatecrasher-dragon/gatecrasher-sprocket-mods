using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The launch loading screen: each mod reports the launch work it is doing (what, and how far), and one of them draws
/// a black screen with a bar for every mod still working, over the main menu, until all of it is done. So the work can
/// be spread over frames without the menu stuttering in view, and a long first launch does not look like a frozen game.
/// Compiled into each plugin; the plugins share the list through the app domain (plain .NET types only), and the first
/// to draw owns the screen. If nothing moves for 20 s the black backdrop is dropped, so nobody is left behind it.
/// Panels are canvas images and text is GUI.Label, as the minimap does it: GUI.DrawTexture is stripped from this game.
/// </summary>
internal static class LaunchProgress
{
    private const string ListKey = "SprocketMods.LaunchProgress", OwnerKey = "SprocketMods.LaunchProgress.Owner";
    private const int MaxRows = 4;
    private static ConcurrentDictionary<string, object[]> list;
    private static GUIStyle text, title;
    private static string lastState;
    private static float lastChange;
    private static bool drawn, complained;
    private static GameObject canvasGo;
    private static RectTransform backdrop, strip;
    private static readonly RectTransform[] tracks = new RectTransform[MaxRows], fills = new RectTransform[MaxRows];

    private static ConcurrentDictionary<string, object[]> List()
    {
        if (list != null) return list;
        lock (typeof(AppDomain))
        {
            list = AppDomain.CurrentDomain.GetData(ListKey) as ConcurrentDictionary<string, object[]>;
            if (list == null) AppDomain.CurrentDomain.SetData(ListKey, list = new ConcurrentDictionary<string, object[]>());
        }
        return list;
    }

    /// <summary>What a mod is doing now (any thread).</summary>
    internal static void Report(string mod, string what, int done, int total) => List()[mod] = new object[] { what, done, total };

    internal static void Done(string mod) => List().TryRemove(mod, out _);

    /// <summary>Whether any mod still has launch work (the loading screen is up): work may then take longer frames.</summary>
    internal static bool Busy => !List().IsEmpty;

    private static RectTransform Panel(string name, Color colour)
    {
        var go = new GameObject("Launch screen " + name);
        go.transform.SetParent(canvasGo.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = Vector2.zero;   // screen pixels from the bottom-left
        rt.pivot = Vector2.zero;
        var img = go.AddComponent<UnityEngine.UI.Image>();
        img.color = colour;
        img.raycastTarget = false;
        return rt;
    }

    private static void Place(RectTransform rt, float x, float yTop, float w, float h, bool show)
    {
        if (rt.gameObject.activeSelf != show) rt.gameObject.SetActive(show);
        if (!show) return;
        rt.anchoredPosition = new Vector2(x, Screen.height - yTop - h);
        rt.sizeDelta = new Vector2(w, h);
    }

    private static void EnsureCanvas()
    {
        if (canvasGo != null) return;
        canvasGo = new GameObject("Mod launch screen");
        UnityEngine.Object.DontDestroyOnLoad(canvasGo);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        backdrop = Panel("backdrop", Color.black);
        strip = Panel("strip", new Color(0f, 0f, 0f, 0.78f));
        for (int i = 0; i < MaxRows; i++)
        {
            tracks[i] = Panel("track " + i, new Color(1f, 1f, 1f, 0.16f));
            fills[i] = Panel("fill " + i, new Color(0.95f, 0.72f, 0.2f, 1f));
        }
    }

    /// <summary>Call from OnGUI. Draws only in the plugin that claimed the screen first.</summary>
    internal static void Draw(string me, Action<string> log)
    {
        try
        {
            var l = List();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var owner = AppDomain.CurrentDomain.GetData(OwnerKey) as string;
            if (l.IsEmpty)
            {
                if (owner == me && canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }
            if (owner == null) AppDomain.CurrentDomain.SetData(OwnerKey, owner = me);
            if (owner != me) return;

            var rows = new List<KeyValuePair<string, object[]>>(l);
            rows.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            if (rows.Count > MaxRows) rows.RemoveRange(MaxRows, rows.Count - MaxRows);
            string state = "";
            foreach (var r in rows) state += r.Key + r.Value[0] + r.Value[1];
            if (state != lastState) { lastState = state; lastChange = Time.realtimeSinceStartup; }
            bool stuck = Time.realtimeSinceStartup - lastChange > 20f;

            EnsureCanvas();
            if (!canvasGo.activeSelf) canvasGo.SetActive(true);
            if (text == null)
            {
                text = new GUIStyle { fontSize = 15 }; text.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
                title = new GUIStyle { fontSize = 22 }; title.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
            }
            float w = Mathf.Min(640f, Screen.width - 40f), rowH = 44f, h = rows.Count * rowH + 12f;
            float x = (Screen.width - w) * 0.5f, y = stuck ? Screen.height - h - 48f : (Screen.height - h) * 0.5f;
            Place(backdrop, 0f, 0f, Screen.width, Screen.height, !stuck);
            Place(strip, x - 12f, y - 6f, w + 24f, h, stuck);
            if (!stuck) GUI.Label(new Rect(x, y - 52f, w, 30f), "Preparing mod assets", title);
            for (int i = 0; i < MaxRows; i++)
            {
                bool on = i < rows.Count;
                float frac = 0f;
                if (on)
                {
                    var r = rows[i];
                    string what = r.Value[0] as string ?? "";
                    int done = (int)r.Value[1], total = Math.Max(1, (int)r.Value[2]);
                    frac = Mathf.Clamp01((float)done / total);
                    GUI.Label(new Rect(x, y, w, 22f), $"{r.Key}: {what}  ({done} / {total})", text);
                }
                Place(tracks[i], x, y + 26f, w, 6f, on);
                Place(fills[i], x, y + 26f, Mathf.Max(1f, w * frac), 6f, on);
                if (on) y += rowH;
            }
            if (!drawn) { drawn = true; log?.Invoke($"Launch screen: first drawn by {me} at {Time.realtimeSinceStartup:0.0} s ({Screen.width}x{Screen.height}, {rows.Count} mod(s) working)."); }
        }
        catch (Exception e)
        {
            if (!complained) { complained = true; log?.Invoke($"Launch screen could not be drawn: {e}"); }
        }
    }
}
