using System;
using System.Collections.Generic;
using Sprocket.SettingConfiguration;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The mods' own keys. Each action lives in an input action asset of its own, because the game's Options > Controls
/// rows take an action reference and a reference needs an action that belongs to an asset. Compiled into each plugin.
/// </summary>
internal static class ModKeys
{
    private static readonly List<InputActionAsset> keep = new();   // the assets stay alive with the plugin
    private static readonly Dictionary<IntPtr, InputActionReference> references = new();

    /// <summary>A button action on one key path, inside its own asset (a bare action if the asset cannot be made).</summary>
    internal static InputAction Make(string name, string path, Action<string> warn = null)
    {
        try
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            asset.name = name;
            asset.hideFlags = HideFlags.HideAndDontSave;
            var map = InputActionSetupExtensions.AddActionMap(asset, name);
            var action = InputActionSetupExtensions.AddAction(map, name, InputActionType.Button, path, null, null, null, null);
            if (action != null) { keep.Add(asset); return action; }
        }
        catch (Exception e) { warn?.Invoke($"Key '{name}' could not be put in an input asset ({e.Message}); it works but has no row in Options > Controls."); }
        return new InputAction(name, InputActionType.Button, path, null, null, null);
    }

    /// <summary>Options > Controls: copies the menu's last binding row and points it at the action. False if it could not.</summary>
    internal static bool Row(KeymappingSettingMenu menu, InputAction action, string label, string prefix, Action<string> say = null)
    {
        if (menu == null || action == null) return false;
        string rowName = prefix + " " + label;
        var root = menu.contentRoot;
        if (root == null) return false;
        var rows = root.GetComponentsInChildren<RebindActionUI>(true);
        if (rows == null || rows.Length == 0) return false;
        RebindActionUI template = null;
        foreach (var r in rows)
        {
            if (r == null) continue;
            if (r.gameObject.name == rowName) return true;   // already added
            if (!r.gameObject.name.StartsWith("AmmoOverhaul ") && !r.gameObject.name.StartsWith("ModuleOverhaul ")) template = r;   // a row of the game's
        }
        if (template == null) template = rows[rows.Length - 1];

        if (!references.TryGetValue(action.Pointer, out var reference) || reference == null || reference.WasCollected)
            references[action.Pointer] = reference = InputActionReference.Create(action);   // throws for an action outside an asset

        var copy = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
        copy.name = rowName;
        copy.transform.SetAsLastSibling();
        var ui = copy.GetComponent<RebindActionUI>() ?? copy.GetComponentInChildren<RebindActionUI>(true);
        if (ui == null) { UnityEngine.Object.Destroy(copy); return false; }
        ui.action = reference;
        ui.bindingId = action.bindings[0].id.ToString();
        try { ui.UpdateActionLabel(); } catch { }
        try { if (ui.actionLabel != null) ui.actionLabel.text = label; } catch { }
        try { ui.UpdateBindingDisplay(); } catch { }
        say?.Invoke($"Key row '{label}' added to Options > Controls (copied from '{template.gameObject.name}').");
        return true;
    }

    /// <summary>The key's name as the game shows it ("R", "6").</summary>
    internal static string Name(InputAction action, string fallback)
    {
        try { var s = action.GetBindingDisplayString(0, (InputBinding.DisplayStringOptions)0); return string.IsNullOrEmpty(s) ? fallback : s; }
        catch { return fallback; }
    }
}
