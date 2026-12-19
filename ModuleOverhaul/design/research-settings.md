# Settings menu research: adding "Module repair" to Options > Gameplay

Game: Sprocket, Unity 6000.3.21f1, IL2CPP, BepInEx 6 be.788. Read-only research, 2026-12-17.

## How the settings screen is built

- Assemblies: `Sprocket.SettingsMenu.dll` (menu UI) and `Sprocket.SettingsConfiguration.dll` (data + save/load).
- `Sprocket.SettingConfiguration.SettingsMenu` (MonoBehaviour) owns one `DynamicGUI.DynamicGUILayout content`,
  the tab buttons (`menuTabs`, `Sprocket.UI.Tab`) and fixed sub-menu fields: `generalSettingsMenu`,
  `gameplaySettingsMenu`, `graphicsMenu`, `displaySettingsMenu`, `cameraSettingsMenu`, `audioMenu`,
  `keymappingMenu`, collected in `subMenus`. Tabs are hard-coded in code, not a data-driven option list.
- Each tab is a `SettingsSubMenu` subclass (`MenuName`, `GUIRepaint`, `DisplayGUI(IGUILayout)`, `Update`,
  `Apply`, `Cancel`). `DisplayGUI` is immediate-mode: it calls `IGUIElementDrawer` methods (`Header`,
  `ToggleField`, `Dropdown`, `Slider`...) on the layout. Setting `GUIRepaint = true` makes the menu redraw.
- `GameplaySettingsMenu`: `.ctor(GameplaySettings target)`, `BoolProperty` fields holdScope /
  enterScopeAtMinZoom / holdAimLock / staticCrosshair, `Set*(bool)` callbacks. Edits go to the menu's
  `editProfile` copy; `SettingsMenu.Accept/Apply` commits, `Cancel` reverts.

## Dropdown / enum control

Yes. `Sprocket.UI.IGUIElementDrawer.Dropdown(string label, Il2CppSystem.Collections.Generic.IReadOnlyList<string>
options, int selected, UnityEngine.Events.UnityAction<int> onSelect, string labelTooltip)`.
The game's own enum settings use it: `GraphicsSettingsMenu` holds `List<string>` name lists
(`shadowQualityNames`, `aaQualityNames`, `textureResolutionNames`, `dynamicResolutionOptionNames`...) paired
with `Set*(int)` handlers (`SetAntiAliasingMode(int)`, `SetDynamicResolutionMode(int)`, `SetTerrainQuality(int)`).
Enums are stored as ints. The Ammo Overhaul mod already calls the same `Dropdown` successfully
(ApheEditor.cs:113/132, ArmourTech.cs:210, helper `GuiUtil.Options` in ApheEditor.cs:21).

## Storage

- `Sprocket.SettingConfiguration.Settings.Save(SettingsProfile)` -> `SprocketIO.SerializeToJSON` ->
  `File.WriteAllText(Settings.FilePath)`; FilePath is built from `SprocketIO.DocumentsDirectory`.
- File: `%USERPROFILE%\Documents\My Games\Sprocket\Settings.json` (this machine: OneDrive-redirected,
  `%USERPROFILE%\OneDrive\Documents\My Games\Sprocket\Settings.json`). Sections General, Graphics, Gameplay,
  Display, Audio, Camera, Rebinds. Not under `AppData\LocalLow\HD\Sprocket` (that only holds logs,
  CurrentFaction, CustomBattleSetup.json).
- `SettingsProfile` serializes through `ISerializable.GetObjectData` with a fixed key set, and
  `GameplaySettings` has fixed properties (HoldScope, HoldAimLock, EnterScopeAtMinZoom, StaticCrosshair,
  PartDestroyRange). No extension slot: a mod value cannot ride in Settings.json without patching
  serialization. Use a BepInEx `ConfigEntry` (BepInEx\config\<guid>.cfg).

## Hook point

Postfix `GameplaySettingsMenu.DisplayGUI(IGUILayout layout)` (same as Ammo Overhaul ShellFeed.cs ~line 720).
Two mods postfixing it coexist: Harmony runs both postfixes; order follows patch order unless set.
To keep a stable order put `[HarmonyAfter("sprocket.ammooverhaul")]` (or `[HarmonyPriority]`) on the
new postfix. Each mod draws its own `Header(...)` so sections stay separate.

```csharp
[HarmonyPatch(typeof(GameplaySettingsMenu), nameof(GameplaySettingsMenu.DisplayGUI))]
[HarmonyAfter("sprocket.ammooverhaul")]
static class ModuleRepairSettingsPatch
{
    static readonly string[] Labels = { "Full repair", "Damaged only", "No repair" };
    static UnityAction<int> onSelect;
    static GameplaySettingsMenu lastMenu;

    static void Postfix(GameplaySettingsMenu __instance, IGUILayout layout)
    {
        try
        {
            if (layout == null) return;
            lastMenu = __instance;
            onSelect ??= DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
            {
                Plugin.RepairMode.Value = (RepairMode)i;          // ConfigEntry<RepairMode>, auto-saved
                try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
            }));
            var list = new Il2CppSystem.Collections.Generic.List<string>();
            foreach (var s in Labels) list.Add(s);
            var drawer = new IGUIElementDrawer(layout.Pointer);
            drawer.Header("Module Overhaul");
            drawer.Dropdown("Module repair",
                new Il2CppSystem.Collections.Generic.IReadOnlyList<string>(list.Pointer),
                (int)Plugin.RepairMode.Value, onSelect, null);   // label only, no tooltip
        }
        catch (Exception e) { Plugin.Logger.LogError($"Module repair option failed: {e.Message}"); }
    }
}
// Plugin.Load: RepairMode = Config.Bind("Gameplay", "ModuleRepair", RepairMode.Full, "...");
// enum RepairMode { Full = 0, DamagedOnly = 1, NoRepair = 2 }
```

Battle time: read `Plugin.RepairMode.Value` wherever repair is decided (plain managed read, no game call).

Caveat: writing the ConfigEntry on select bypasses the menu's Cancel. If Cancel must revert, keep a pending
value in the postfix and commit it in a postfix on `SettingsMenu.Accept`/`Apply`, discard on `Cancel`.

## Do not patch

Do not Harmony-patch tiny native methods (few instructions, short jumps), e.g. `SettingsSubMenu.get_GUIRepaint`/
`set_GUIRepaint`, `GameplaySettings` property getters/setters, `Settings.get_FilePath`. Set fields/properties
instead. `GameplaySettingsMenu.DisplayGUI` is a full method and is already patched safely by Ammo Overhaul.
