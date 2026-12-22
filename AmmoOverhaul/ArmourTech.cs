using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.TechTrees;
using Sprocket.UI;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.PlateStructures.Design;
using UnityEngine.Events;

namespace AmmoOverhaul
{
    /// <summary>
    /// One armour material, per damage channel as War Thunder's armour classes rate them (datamine
    /// armor_classes.blkx): Ke against kinetic shells, Heat against shaped-charge jets, Blast against HE
    /// overpressure, shell fragments and spall. GameRha is the tech entry's rhaFactor (= Ke for the mod's
    /// materials); the simulation scales it to the channel's factor for each step. NoRicochet: shells never
    /// ricochet off it; NoSpall: it throws no spall. Density sets the plate's weight.
    /// </summary>
    internal sealed class ArmourDef : IArmourMaterial
    {
        public string Id, Label;
        public float Ke, Heat, Blast, Density, Cost, Spall;
        public bool Vanilla, NoRicochet, NoSpall, Hidden;
        /// <summary>Explosive reactive armour: a tandem main jet meets it as plain steel of its physical thickness.</summary>
        public bool Reactive;
        /// <summary>The tech entry's rhaFactor (vanilla entries keep the game's; 0 = Ke).</summary>
        public float GameRhaValue;
        /// <summary>A retired material kept so saved plates load: shown and edited as this one.</summary>
        public string AliasOf;

        public string Name => Label;
        public float GameRha => GameRhaValue > 0f ? GameRhaValue : Ke;

        public float Multiplier(Threat t)
        {
            if (t == null) return Ke;
            if (AmmoKinds.IsHeat(t.Kind)) return Heat;
            return Ke;
        }
    }

    /// <summary>
    /// The armour materials. RHA and structural steel are the game's own tech entries; the rest are
    /// tech entries the mod adds to the game's technology list when it loads (nothing is written to
    /// the game's files), so a plate structure stores them in armourTechID like the vanilla two.
    /// </summary>
    internal static class ArmourCatalog
    {
        internal const string RhaId = "rha", StructuralId = "sheetMetal";

        /// <summary>The material's key in tech-dates.txt (vanilla materials have none: always available).</summary>
        internal static string EraKey(string id) => id switch
        {
            "ammoOverhaul.castSteel" => "armour.castSteel", "ammoOverhaul.hha" => "armour.hha",
            "ammoOverhaul.aluminium" => "armour.al5083", "ammoOverhaul.aluminium7039" => "armour.al7039",
            "ammoOverhaul.titanium" => "armour.titanium", "ammoOverhaul.textolite" => "armour.textolite",
            "ammoOverhaul.ultraPorcelain" => "armour.porcelain", "ammoOverhaul.rubber" => "armour.rubber",
            "ammoOverhaul.quartz" => "armour.quartz", "ammoOverhaul.du" => "armour.du",
            "ammoOverhaul.aramid" => "armour.aramid", "ammoOverhaul.leadPlastic" => "armour.antirad",
            _ => null,
        };

        internal static readonly ArmourDef[] All =
        {
            new ArmourDef { Id = RhaId, Label = "RHA", Ke = 1.0f, Heat = 1.0f, Blast = 1.0f, Density = 7850f, Cost = 2.0f, Spall = 0.0005f, Vanilla = true },
            new ArmourDef { Id = StructuralId, Label = "Structural steel", Ke = 0.45f, Heat = 0.45f, Blast = 0.45f, Density = 7850f, Cost = 1.0f, Spall = 0.001f,
                            Vanilla = true, GameRhaValue = 0.4f },
            new ArmourDef { Id = "ammoOverhaul.castSteel", Label = "Cast steel", Ke = 0.94f, Heat = 0.94f, Blast = 0.94f, Density = 7850f, Cost = 1.6f, Spall = 0.0007f },
            new ArmourDef { Id = "ammoOverhaul.hha", Label = "High-hardness armour", Ke = 1.25f, Heat = 1.25f, Blast = 1.25f, Density = 7850f, Cost = 2.6f, Spall = 0.001f },
            new ArmourDef { Id = "ammoOverhaul.aluminium", Label = "Aluminium 5083", Ke = 0.32f, Heat = 0.32f, Blast = 0.32f, Density = 2660f, Cost = 2.0f, Spall = 0.0004f },
            new ArmourDef { Id = "ammoOverhaul.aluminium7039", Label = "Aluminium 7039", Ke = 0.5f, Heat = 0.5f, Blast = 0.5f, Density = 2780f, Cost = 2.6f, Spall = 0.0004f },
            new ArmourDef { Id = "ammoOverhaul.titanium", Label = "Titanium", Ke = 0.7f, Heat = 0.7f, Blast = 0.7f, Density = 4430f, Cost = 5.0f, Spall = 0.0004f },
            new ArmourDef { Id = "ammoOverhaul.textolite", Label = "Textolite", Ke = 0.16f, Heat = 0.65f, Blast = 1.0f, Density = 1850f, Cost = 1.5f, Spall = 0f,
                            NoRicochet = true, NoSpall = true },
            new ArmourDef { Id = "ammoOverhaul.ultraPorcelain", Label = "Ultra porcelain", Ke = 0.85f, Heat = 1.0f, Blast = 1.0f, Density = 3900f, Cost = 4.0f, Spall = 0f,
                            NoRicochet = true, NoSpall = true },
            new ArmourDef { Id = "ammoOverhaul.rubber", Label = "Rubber", Ke = 0.05f, Heat = 0.05f, Blast = 0.05f, Density = 1150f, Cost = 0.5f, Spall = 0f, NoSpall = true },
            new ArmourDef { Id = "ammoOverhaul.quartz", Label = "Quartz core", Ke = 0.35f, Heat = 0.80f, Blast = 1.0f, Density = 2200f, Cost = 3.0f, Spall = 0f,
                            NoRicochet = true, NoSpall = true },
            new ArmourDef { Id = "ammoOverhaul.du", Label = "Depleted uranium", Ke = 2.3f, Heat = 2.4f, Blast = 2.3f, Density = 18600f, Cost = 6.0f, Spall = 0.0005f },
            // Liners: soft, light, made to stop spall and fragments (Blast) rather than shells.
            new ArmourDef { Id = "ammoOverhaul.aramid", Label = "Aramid spall liner", Ke = 0.08f, Heat = 0.12f, Blast = 0.45f, Density = 1440f, Cost = 3.0f, Spall = 0f,
                            NoRicochet = true, NoSpall = true },
            new ArmourDef { Id = "ammoOverhaul.leadPlastic", Label = "Anti-radiation lining", Ke = 0.08f, Heat = 0.2f, Blast = 0.3f, Density = 2400f, Cost = 1.2f, Spall = 0f,
                            NoRicochet = true, NoSpall = true },
            // Retired: Combination K plates load as Textolite (its filler). Same values, so the damage model matches it as Textolite.
            new ArmourDef { Id = "ammoOverhaul.combinationK", Label = "Textolite", Ke = 0.16f, Heat = 0.65f, Blast = 1.0f, Density = 1850f, Cost = 1.5f, Spall = 0f,
                            NoRicochet = true, NoSpall = true, Hidden = true, AliasOf = "ammoOverhaul.textolite" },
        };

        internal static bool Installed { get; private set; }

        internal static ArmourDef ById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var d in All) if (string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        /// <summary>The material with this RHA factor and density (as the damage model carries them), or null.</summary>
        internal static ArmourDef Match(float rha, float density)
        {
            foreach (var d in All)
                if (!d.Hidden && Math.Abs(d.GameRha - rha) < 1e-3f && Math.Abs(d.Density - density) < 1f) return d;
            lock (External)
                foreach (var d in External)
                    if (Math.Abs(d.GameRha - rha) < 1e-3f && Math.Abs(d.Density - density) < 0.5f) return d;
            return null;
        }

        /// <summary>Materials other mods register (Module Overhaul ERA tiles). Never listed in the designer or
        /// added to the tech list; only matched in the simulation and the previews.</summary>
        internal static readonly List<ArmourDef> External = new();

        /// <summary>The material shown and picked for this one (itself, or what a retired one became).</summary>
        internal static ArmourDef Shown(ArmourDef d) => d?.AliasOf != null ? ById(d.AliasOf) ?? d : d;

        private static unsafe Il2CppSystem.Object Box(float v) =>
            new Il2CppSystem.Object(IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<float>.NativeClassPtr, (IntPtr)(&v)));

        private static Tech Make(ArmourDef d)
        {
            var fields = new Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Object>();
            fields["rhaFactor"] = Box(d.GameRha);
            fields["costMultiplier"] = Box(d.Cost);
            fields["spallFactor"] = Box(d.Spall);
            fields["density"] = Box(d.Density);
            return new Tech(d.Id, d.Id, new TechDate(1900, 1, 1), fields);
        }

        /// <summary>The technology list with the mod's materials added (unchanged if they are there).</summary>
        internal static Il2CppReferenceArray<Tech> With(Il2CppReferenceArray<Tech> techs)
        {
            if (techs == null) return null;
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < techs.Length; i++)
            {
                try { if (techs[i] != null) { have.Add(techs[i].Identifier ?? ""); have.Add(techs[i].Type ?? ""); } } catch { }
            }
            var add = new List<Tech>();
            foreach (var d in All)
                if (!d.Vanilla && !have.Contains(d.Id)) add.Add(Make(d));
            foreach (var t in ColdWarEras.CannonTech())
                if (!have.Contains(t.Identifier)) add.Add(t);
            Installed = true;
            if (add.Count == 0) return techs;
            var grown = new Il2CppReferenceArray<Tech>(techs.Length + add.Count);
            for (int i = 0; i < techs.Length; i++) grown[i] = techs[i];
            for (int i = 0; i < add.Count; i++) grown[techs.Length + i] = add[i];
            Plugin.Logger.LogInfo($"Armour materials: added {add.Count} tech entries ({string.Join(", ", add.ConvertAll(t => t.Identifier))}).");
            return grown;
        }

        [HarmonyPatch(typeof(TechTreeLoader), nameof(TechTreeLoader.LoadTechnologies))]
        internal static class LoadPatch
        {
            private static void Postfix(ref Il2CppReferenceArray<Tech> __result)
            {
                try { __result = With(__result); }
                catch (Exception e) { Plugin.Logger.LogError($"Adding armour materials failed: {e}"); }
            }
        }

        /// <summary>If the technologies were loaded before the mod, add the materials before the next tech frame is built.</summary>
        [HarmonyPatch(typeof(TechTreeLoader), nameof(TechTreeLoader.GetTechFrameAtDate))]
        internal static class FramePatch
        {
            private static bool checkedLoader;

            private static void Prefix(TechTreeLoader __instance)
            {
                if (checkedLoader) return;
                checkedLoader = true;
                try
                {
                    var techs = __instance.technologies;
                    var grown = With(techs);
                    if (grown != null && grown.Pointer != techs.Pointer) __instance.technologies = grown;
                }
                catch (Exception e) { Plugin.Logger.LogError($"Adding armour materials to the tech list failed: {e}"); }
            }
        }
    }

    /// <summary>
    /// The plate structure's material: the steel / structural steel toggle is replaced by a dropdown of
    /// every material. A pick goes through the game's own toggle (so the editor applies, saves and
    /// undoes it as usual), with the toggle's callback writing the picked material's tech ID.
    /// </summary>
    internal static class MaterialSelect
    {
        private static string pending;
        private static readonly Dictionary<IntPtr, UnityAction<int>> actions = new();
        private static readonly Dictionary<IntPtr, List<ArmourDef>> shown = new();

        [HarmonyPatch(typeof(PlateStructureEditor), nameof(PlateStructureEditor.DrawMaterialSelect))]
        internal static class DrawPatch
        {
            private static bool Prefix(PlateStructureEditor __instance, IGUILayout layout)
            {
                if (layout == null) return true;
                return !Draw(__instance, new IGUIElementDrawer(layout.Pointer), "the editor's material row");
            }
        }

        private static readonly HashSet<string> routes = new();

        /// <summary>Draws the material dropdown for this editor. False if it could not (the game's toggle is drawn instead).</summary>
        private static bool Draw(PlateStructureEditor __instance, IGUIElementDrawer drawer, string route)
        {
            {
                try
                {
                    if (drawer == null || __instance.properties == null) return false;
                    var target = __instance.properties.Target;
                    string current = target?.armourTechID;
                    string shownId = ArmourCatalog.Shown(ArmourCatalog.ById(current))?.Id ?? current;
                    var list = new List<ArmourDef>();
                    foreach (var d in ArmourCatalog.All)
                    {
                        if (d.Hidden) continue;
                        // Not yet invented in the design's era (tech-dates.txt), unless it is the plate's own material.
                        string key = ArmourCatalog.EraKey(d.Id);
                        if (key != null && !string.Equals(shownId, d.Id, StringComparison.OrdinalIgnoreCase) && !Gatecrasher.Shared.TechDates.Available(key)) continue;
                        if (d.Id == ArmourCatalog.RhaId && !__instance.rhaInvented && !string.Equals(current, d.Id, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!d.Vanilla && !ArmourCatalog.Installed) continue;
                        list.Add(d);
                    }
                    int selected = list.FindIndex(d => string.Equals(d.Id, shownId, StringComparison.OrdinalIgnoreCase));
                    if (selected < 0) selected = list.FindIndex(d => d.Id == ArmourCatalog.StructuralId);
                    shown[__instance.Pointer] = list;
                    if (!actions.TryGetValue(__instance.Pointer, out var onSelect))
                    {
                        var editor = __instance;
                        onSelect = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => Pick(editor, i)));
                        actions[__instance.Pointer] = onSelect;
                    }
                    var labels = list.ConvertAll(d => d.Label).ToArray();
                    drawer.Dropdown("Material", GuiUtil.Options(labels), Math.Max(0, selected), onSelect, null);
                    if (routes.Add(route)) Plugin.Logger.LogInfo($"Material dropdown drawn through {route}.");
                    return true;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Material dropdown failed, showing the game's toggle: {e.Message}");
                    return false;
                }
            }
        }

        // The game does not always go through DrawMaterialSelect (the call is compiled into its callers), so the
        // toggle is also caught where every panel ends up drawing it: the layout's Bool row for the structure's
        // own "Use RHA" property. Editors are noted as they update, by that property.
        private static readonly Dictionary<IntPtr, PlateStructureEditor> byToggle = new();

        private static void Note(PlateStructureEditor editor)
        {
            try
            {
                var toggle = editor?.properties?.UseRHA;
                if (toggle == null) return;
                if (byToggle.Count > 64) byToggle.Clear();
                byToggle[toggle.Pointer] = editor;
            }
            catch { }
        }

        [HarmonyPatch(typeof(PlateStructureEditor), nameof(PlateStructureEditor.Update), typeof(float))]
        internal static class NoteUpdatePatch { private static void Prefix(PlateStructureEditor __instance) => Note(__instance); }

        [HarmonyPatch(typeof(PlateStructureEditor), nameof(PlateStructureEditor.OnGUI))]
        internal static class NoteGuiPatch { private static void Prefix(PlateStructureEditor __instance) => Note(__instance); }

        [HarmonyPatch(typeof(DynamicGUI.DynamicGUILayout), nameof(DynamicGUI.DynamicGUILayout.Bool))]
        internal static class BoolRowPatch
        {
            private static bool Prefix(DynamicGUI.DynamicGUILayout __instance, Properties.BoolProperty prop)
            {
                try
                {
                    if (prop == null || byToggle.Count == 0 || !byToggle.TryGetValue(prop.Pointer, out var editor)) return true;
                    if (editor == null || editor.WasCollected) { byToggle.Remove(prop.Pointer); return true; }
                    return !Draw(editor, new IGUIElementDrawer(__instance.Pointer), "the panel's Use RHA row");
                }
                catch { return true; }
            }
        }

        private static void Pick(PlateStructureEditor editor, int index)
        {
            try
            {
                if (!shown.TryGetValue(editor.Pointer, out var list) || index < 0 || index >= list.Count) return;
                var def = list[index];
                var props = editor.properties;
                var target = props?.Target;
                if (target == null) return;
                if (string.Equals(target.armourTechID, def.Id, StringComparison.OrdinalIgnoreCase)) return;
                var toggle = props.UseRHA;
                pending = def.Id;
                try { toggle.Value = !toggle.Value; }
                finally { pending = null; }
                if (!string.Equals(target.armourTechID, def.Id, StringComparison.OrdinalIgnoreCase)) target.armourTechID = def.Id;
                var component = editor.Component;
                if (component != null && !string.Equals(component.armourTechID, def.Id, StringComparison.OrdinalIgnoreCase))
                {
                    component.SetArmourMaterial(def.Id);
                    Plugin.Verb($"Material: applied {def.Label} to the plate structure directly.");
                }
                if (component != null)
                {
                    MaterialApply.Force(component, def, "pick");
                    try { component.RequestRebuild(); } catch { }
                }
                Plugin.Verb($"Material set to {def.Label} ({def.Id}): KE {def.Ke:0.##}, HEAT {def.Heat:0.##}, {def.Density:0} kg/m3.");
                PlateMap.Dirty();
            }
            catch (Exception e) { Plugin.Logger.LogError($"Setting the material failed: {e}"); }
        }

        /// <summary>The game's steel toggle callback: while a dropdown pick is in progress, write the picked material.</summary>
        [HarmonyPatch(typeof(PlateStructureProperties), "__ctor_b__3_2")]
        internal static class TogglePatch
        {
            private static void Postfix(PlateStructureProperties __instance)
            {
                if (pending == null) return;
                try { var t = __instance.Target; if (t != null) t.armourTechID = pending; }
                catch (Exception e) { Plugin.Logger.LogError($"Material toggle override failed: {e.Message}"); }
            }
        }
    }

    /// <summary>
    /// The game only knows its own two materials: asked for any other, a plate structure falls back to one of
    /// them, so it kept steel's density (and mass), cost and resistance. After the game has set a structure's
    /// material, and before each build, the mod writes its own material's values onto the structure.
    /// </summary>
    internal static class MaterialApply
    {
        private static readonly HashSet<string> logged = new();

        internal static void Force(PlateStructure plate, ArmourDef def, string when)
        {
            if (plate == null || def == null || def.Vanilla) return;
            try
            {
                string hadId = plate.armourTechID;
                float hadDensity = plate.armourDensity;
                if (!string.Equals(hadId, def.Id, StringComparison.OrdinalIgnoreCase)) plate.armourTechID = def.Id;
                plate.armourDensity = def.Density;
                plate.armourCostMultiplier = def.Cost;
                var p = plate.damageModelParameters;
                plate.damageModelParameters = new Sprocket.Vehicles.Colliders.DamageModelParameters(def.GameRha, def.Spall, def.Density, p.Priority);
                if (logged.Add($"{def.Id}:{when}"))
                    Plugin.Logger.LogInfo($"Material {def.Label} written to a plate structure ({when}): the game had set '{hadId}' at {hadDensity:0} kg/m3; now {def.Density:0} kg/m3.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Writing the material to a plate structure failed: {e.Message}"); }
        }

        private static ArmourDef Wanted(PlateStructure plate, string requested)
        {
            var d = ArmourCatalog.ById(requested);
            if (d == null) { try { d = ArmourCatalog.ById(plate.Blueprint?.armourTechID); } catch { } }
            return d;
        }

        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.SetArmourMaterial))]
        internal static class SetPatch
        {
            private static void Postfix(PlateStructure __instance, string requestedMaterial) =>
                Force(__instance, Wanted(__instance, requestedMaterial), "after the game set it");
        }

        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.Build))]
        internal static class BuildPatch
        {
            private static void Prefix(PlateStructure __instance) => Force(__instance, Wanted(__instance, null), "before a build");
            private static void Postfix(PlateStructure __instance) => Force(__instance, Wanted(__instance, null), "after a build");
        }
    }

    internal static class ArmourMaterials
    {
        internal static readonly IArmourMaterial Steel = ArmourCatalog.All[0];

        /// <summary>The material of a plate structure, from its armour tech ID (density and RHA factor as a fallback).</summary>
        internal static IArmourMaterial Of(PlateStructure plate)
        {
            if (plate == null) return Steel;
            try
            {
                var d = ArmourCatalog.ById(plate.armourTechID);
                if (d != null) return d;
                var p = plate.damageModelParameters;
                d = ArmourCatalog.Match(p.RhaFactor, plate.armourDensity);
                if (d != null) return d;
                if (Math.Abs(p.RhaFactor - 0.4f) < 1e-3f) return ArmourCatalog.All[1];
            }
            catch { }
            return Steel;
        }
    }
}

namespace AmmoOverhaul
{
    /// <summary>
    /// For other mods: a damage-model material (matched by its rhaFactor and density) with its own kinetic, HEAT
    /// and blast factors. Called by reflection (primitives only), e.g. Module Overhaul's ERA tiles:
    /// Type.GetType("AmmoOverhaul.ExternalArmour, AmmoOverhaul").GetMethod("Register").
    /// Registering the same id again replaces it.
    /// </summary>
    public static class ExternalArmour
    {
        public static void Register(string id, string label, float gameRha, float density, float ke, float heat, float blast, bool noSpall)
        {
            var d = new ArmourDef
            {
                Id = id, Label = label, GameRhaValue = gameRha, Density = density,
                Ke = ke, Heat = heat, Blast = blast, NoSpall = noSpall, Spall = noSpall ? 0f : 0.0005f, Hidden = true,
            };
            lock (ArmourCatalog.External)
            {
                ArmourCatalog.External.RemoveAll(x => x.Id == id);
                ArmourCatalog.External.Add(d);
            }
        }

        /// <summary>Marks a registered entry as explosive reactive armour (tandem main jets pass it as plain steel).</summary>
        public static void MarkReactive(string id)
        {
            lock (ArmourCatalog.External)
                foreach (var d in ArmourCatalog.External) if (d.Id == id) d.Reactive = true;
        }
    }
}
