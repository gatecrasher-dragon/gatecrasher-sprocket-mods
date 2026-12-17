# Gatecrasher's Sprocket mods

BepInEx (IL2CPP) plugins for the game Sprocket.

- **AmmoOverhaul**: Ammunition Overhaul. New shell types, warheads, autocannons, launchers and missiles, a penetration simulator and replay, a live shell feed and new hit sounds.
- **AIOverhaul**: AI Overhaul.
- **Prerender**: model and texture code shared by the mods, with a preview renderer.
- **tools**: small helper programs used while making the mods.

## Install

Download the zip from Releases and extract it into the Sprocket game folder, so the DLLs land in `BepInEx\plugins`. BepInEx 6 (IL2CPP) must already be installed.

## Build

Needs the .NET SDK and a Sprocket install with BepInEx (the projects reference the game's interop assemblies).

    dotnet build -c Release
