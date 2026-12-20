using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Localization;
using Sprocket.PartImporting;
using Sprocket.Vehicles.PartImporting;

namespace TrackExpansion
{
    /// <summary>
    /// The mod's parts, registered with the game's own part loader (the Module Overhaul pattern): each part is built from
    /// its JSON by PartDefinitionIO.DeserializePartDefinitionJSON and appended to the part list. Each names a vanilla
    /// stand-in mesh and material (a part of the same kind) so the game's loaders have real assets; Look swaps in our
    /// baked mesh and maps where the game uses them.
    /// </summary>
    internal static class Parts
    {
        internal enum Kind { Wheel, Sprocket, Link }

        internal sealed class Def
        {
            internal string Guid, Name, Title, Description, Asset;   // Asset: the baked part's key in Assets
            internal Kind Kind;
            internal string StandInMesh, StandInMaterial;
            internal string Fields;                                  // the component's own JSON fields
            internal float Diameter, Width;                          // wheels: metres, as the mesh is built
        }

        // Stand-ins: US parts of the same kind (vvssRoadwheel, m4SprocketWheel, shermanTrackSegment).
        private const string WheelMesh = "cb6226c3037e6984ca57d92b1047df06", WheelMat = "8f03b0687d1a34841820566ec6198db2";
        private const string SprocketMesh = "718a4c0db17c7014b992894ec914cd5d", SprocketMat = "e92d08400decfe54ebaf695312049077";
        private const string LinkMesh = "d892ee313e4b08d4d941d610437f002e", LinkMat = "45d3ffb6d5462f54cb6415e3738bcf75";

        private static string WheelFields(bool toothed, float diameter, float width, float beltWidth, float beltDepth, float axleDepth, float axleDiameter) =>
            string.Format(CultureInfo.InvariantCulture,
                "\"toothed\":{0},\"axleOffset\":0,\"beltWidthFraction\":{1},\"beltDepthFraction\":{2},\"diameter\":{3},\"width\":{4}," +
                "\"axleConnectionDepthFraction\":{5},\"axleOffsetWidthFraction\":0.0,\"axleDiameterFraction\":{6}",
                toothed ? "true" : "false", beltWidth, beltDepth, diameter, width, axleDepth, axleDiameter);

        internal static readonly Def[] All =
        {
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a01", Name = "teM26RoadWheel", Title = "M26 Road Wheel",
                Description = "M26 Pershing road wheel.", Asset = "m26-road-wheel", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 660, 152, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.660f, Width = 0.152f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a03", Name = "teM26Sprocket", Title = "M26 Drive Sprocket",
                Description = "M26 Pershing drive sprocket.", Asset = "m26-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 724, 568, 1.0f, 0.9f, 0.4f, 0.3f), Diameter = 0.724f, Width = 0.568f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a04", Name = "teM26T80E1Track", Title = "T80E1 Track",
                Description = "M26 Pershing T80E1 track link.", Asset = "m26-t80e1-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":584,\"thickness\":92,\"length\":210,\"pitch\":152,\"toothLength\":72,\"pinHeight\":40," +
                         "\"sprocketWidthFraction\":0.97,\"sprocketAxleOffsetWidthScale\":0.0,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
        };

        private static readonly Dictionary<string, Def> byGuid = new(StringComparer.OrdinalIgnoreCase);
        static Parts() { foreach (var d in All) byGuid[d.Guid] = d; }
        internal static Def OfGuid(string guid) => guid != null && byGuid.TryGetValue(guid, out var d) ? d : null;

        internal static string Json(Def d)
        {
            string mesh = Injection.AssetGuid(d, "mesh"), mat = Injection.AssetGuid(d, "material");
            string tag = d.Kind switch { Kind.Wheel => "trackWheel", Kind.Sprocket => "sprocketWheel", _ => "trackBeltSegment" };
            string component = d.Kind == Kind.Link
                ? "{\"fileID\":\"trackBeltSegment\",\"type\":\"trackBeltSegment\",\"info\":{\"v\":\"0.0\",\"meshGuid\":\"" + mesh +
                  "\",\"alternatingMeshGuid\":\"\",\"materialGuid\":\"" + mat + "\"," + d.Fields + "}}"
                : "{\"fileID\":\"trackWheel\",\"type\":\"trackWheel\",\"info\":{\"v\":\"0.0\",\"meshGuid\":\"" + mesh +
                  "\",\"materialGuid\":\"" + mat + "\"," + d.Fields + "}}";
            return "{\"v\":\"0.0\",\"guid\":\"" + d.Guid + "\",\"name\":\"" + d.Name + "\",\"tags\":[\"" + tag + "\",\"us\"]," +
                   "\"components\":[" + component + "],\"transform\":null}";
        }
    }

    [HarmonyPatch(typeof(PartDefinitionIO), nameof(PartDefinitionIO.LoadAllPartDefinitions))]
    internal static class PartDatabasePatch
    {
        private const string VanillaWheelGuid = "ebbca166-59fe-4c0b-80e4-48922e996007";   // vvssRoadwheel: the full part list is loading

        private static void Postfix(GetComponentDefinitionType componentDefinitionSource, ref Il2CppReferenceArray<PartDefinition> __result)
        {
            try
            {
                var parts = new List<PartDefinition>();
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (__result != null)
                    foreach (var p in __result) { parts.Add(p); if (p?.guid != null) known.Add(p.guid); }
                if (!known.Contains(VanillaWheelGuid)) return;
                int added = 0;
                foreach (var d in Parts.All)
                {
                    if (known.Contains(d.Guid)) continue;
                    var def = PartDefinitionIO.DeserializePartDefinitionJSON(Parts.Json(d), componentDefinitionSource);
                    if (def == null) { Plugin.Logger.LogError($"Part {d.Name} deserialized to null."); continue; }
                    parts.Add(def);
                    added++;
                }
                __result = new Il2CppReferenceArray<PartDefinition>(parts.ToArray());
                Injection.BuildAll();
                Plugin.Logger.LogInfo($"Registered {added} Track Expansion part(s).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Failed to register Track Expansion parts: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(PartLocalizationIO), nameof(PartLocalizationIO.GetPartLocalization))]
    internal static class PartLocalizationPatch
    {
        private static bool Prefix(string localizationID, ref PartLocalization __result)
        {
            if (string.IsNullOrEmpty(localizationID)) return true;
            var id = System.IO.Path.GetFileNameWithoutExtension(localizationID.Replace('\\', '/'));
            foreach (var d in Parts.All)
            {
                if (!id.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) continue;
                __result = new PartLocalization { name = d.Title, description = d.Description };
                return false;
            }
            return true;
        }
    }
}
