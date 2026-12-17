using System;
using HarmonyLib;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /// <summary>
    /// The designer's number keys switch views even while a number is being typed into a text field (the
    /// penetration tester's threat values, any of the mod's panels). While a text field has the keyboard and a
    /// number key is down, a view change is dropped, at the view picker and at the vehicle's own overlay
    /// switch (whichever the key reaches). Mouse clicks on the view tabs still work.
    /// </summary>
    internal static class TypingGuard
    {
        private static bool logged, loggedMiss;

        /// <summary>A text field has the keyboard focus.</summary>
        internal static bool Typing
        {
            get
            {
                try
                {
                    var go = EventSystem.current?.currentSelectedGameObject;
                    if (go != null)
                    {
                        var tmp = go.GetComponent<TMPro.TMP_InputField>() ?? go.GetComponentInParent<TMPro.TMP_InputField>();
                        if (tmp != null) return true; // selected: it has the keyboard, focused flag or not
                        var old = go.GetComponent<UnityEngine.UI.InputField>() ?? go.GetComponentInParent<UnityEngine.UI.InputField>();
                        if (old != null) return true;
                    }
                }
                catch { }
                // The selection can sit elsewhere while a field is still being edited: look for any focused field.
                try
                {
                    foreach (var f in UnityEngine.Object.FindObjectsOfType<TMPro.TMP_InputField>())
                        if (f != null && f.isFocused) return true;
                }
                catch { }
                try
                {
                    foreach (var f in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.InputField>())
                        if (f != null && f.isFocused) return true;
                }
                catch { }
                return false;
            }
        }

        private static bool DigitDown()
        {
            try
            {
                var kb = Keyboard.current;
                if (kb == null) return false;
                foreach (var k in new[] { kb.digit0Key, kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key, kb.digit6Key, kb.digit7Key,
                                          kb.digit8Key, kb.digit9Key, kb.numpad0Key, kb.numpad1Key, kb.numpad2Key, kb.numpad3Key, kb.numpad4Key,
                                          kb.numpad5Key, kb.numpad6Key, kb.numpad7Key, kb.numpad8Key, kb.numpad9Key })
                    if (k != null && (k.isPressed || k.wasPressedThisFrame || k.wasReleasedThisFrame)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>True when a view change should be dropped: it came from a number key typed into a text field.</summary>
        internal static bool Block(string where)
        {
            if (!DigitDown()) return false;
            if (!Typing)
            {
                if (!loggedMiss)
                {
                    loggedMiss = true;
                    string sel = "nothing";
                    try { var go = EventSystem.current?.currentSelectedGameObject; if (go != null) sel = go.name; } catch { }
                    Plugin.Logger.LogInfo($"View switch by number key allowed (at {where}): no text field has the keyboard (selected: {sel}).");
                }
                return false;
            }
            if (!logged) { logged = true; Plugin.Logger.LogInfo($"View switch ignored while typing a number (at {where})."); }
            return true;
        }
    }

    [HarmonyPatch(typeof(DesignerFramework.Overlays.OverlaySelectUI), nameof(DesignerFramework.Overlays.OverlaySelectUI.OnOverlaySelected))]
    internal static class TypingGuardSelectPatch
    {
        private static bool Prefix() => !TypingGuard.Block("the view picker's key");
    }

    [HarmonyPatch(typeof(DesignerFramework.Overlays.OverlaySelectUI), nameof(DesignerFramework.Overlays.OverlaySelectUI.OnButtonPressed))]
    internal static class TypingGuardButtonPatch
    {
        private static bool Prefix() => !TypingGuard.Block("the view picker's tab");
    }

    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.UI.VehicleOverlayPickerPlugin), nameof(Sprocket.VehicleDesigner.UI.VehicleOverlayPickerPlugin.OnOverlayPicked))]
    internal static class TypingGuardPickedPatch
    {
        private static bool Prefix() => !TypingGuard.Block("the view change");
    }

    [HarmonyPatch(typeof(Sprocket.Vehicles.Overlays.VehicleOverlayPicker), nameof(Sprocket.Vehicles.Overlays.VehicleOverlayPicker.Apply), typeof(Sprocket.Vehicles.VehicleOverlay))]
    internal static class TypingGuardApplyPatch
    {
        private static bool Prefix() => !TypingGuard.Block("the vehicle's overlay switch");
    }

    [HarmonyPatch(typeof(Sprocket.Vehicles.Overlays.VehicleOverlayPicker), nameof(Sprocket.Vehicles.Overlays.VehicleOverlayPicker.Apply), typeof(string))]
    internal static class TypingGuardApplyNamePatch
    {
        private static bool Prefix() => !TypingGuard.Block("the vehicle's overlay switch by name");
    }
}
