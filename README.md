# Gatecrasher's Sprocket mods

BepInEx (IL2CPP) plugins for the game Sprocket.

> **Work in progress.** These mods are still being built. Back up your saves (`%USERPROFILE%\Documents\My Games\Sprocket`) before installing, and expect bugs.

- **AmmoOverhaul**: Ammunition Overhaul. New shell types, warheads, autocannons, launchers and missiles, a penetration simulator and replay, a live shell feed and new hit sounds.
- **AIOverhaul**: AI Overhaul.
- **PlateFixes**: Plate Fixes. Optional fixes for plate structures: correct camouflage on plates left of centre, and a Split mirror button that turns a mirrored add-on plate structure into two plates (one undo).
- **Prerender**: model and texture code shared by the mods, with a preview renderer.
- **tools**: small helper programs used while making the mods.

## Install

Download the zip from Releases and extract it into the Sprocket game folder, so each DLL and its asset folder (for example `ModuleOverhaul.dll` and `ModuleOverhaul\`) land in `BepInEx\plugins`. A mod's folder is required; the DLL alone does not work. BepInEx 6 (IL2CPP) must already be installed.

## Build

Needs the .NET SDK and a Sprocket install with BepInEx (the projects reference the game's interop assemblies).

    dotnet build -c Release

## Licence

The source code, models and textures are under the MIT licence (see `LICENSE`). The audio files in `AmmoOverhaul/Resources` are not covered by it and may not be reused under it.
