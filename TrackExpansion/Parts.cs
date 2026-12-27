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
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0a", Name = "teBradleyRoadWheel", Title = "M2 Bradley Road Wheel",
                Description = "M2 Bradley road wheel.", Asset = "bradley-road-wheel", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 610, 140, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.610f, Width = 0.140f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a03", Name = "teM26Sprocket", Title = "M26 Drive Sprocket",
                Description = "M26 Pershing drive sprocket.", Asset = "m26-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 724, 568, 0.89f, 0.9f, 0.4f, 0.3f), Diameter = 0.724f, Width = 0.568f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a04", Name = "teM26T80E1Track", Title = "T80E1 Track",
                Description = "M26 Pershing T80E1 track link.", Asset = "m26-t80e1-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":584,\"thickness\":92,\"length\":210,\"pitch\":152,\"toothLength\":72,\"pinHeight\":40," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a07", Name = "teT64Track", Title = "T-64 Track",
                Description = "T-64 cast track link.", Asset = "t64-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":540,\"thickness\":75,\"length\":185,\"pitch\":137,\"toothLength\":78,\"pinHeight\":32," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a08", Name = "te2S3Track", Title = "2S3 Track",
                Description = "2S3 Akatsiya cast single-pin track link.", Asset = "2s3-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":482,\"thickness\":62,\"length\":175,\"pitch\":125,\"toothLength\":85,\"pinHeight\":24," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a09", Name = "teBmpTrack", Title = "BMP-1 Track",
                Description = "BMP-1 double-pin track link.", Asset = "bmp-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":300,\"thickness\":50,\"length\":138,\"pitch\":100,\"toothLength\":72,\"pinHeight\":23," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0b", Name = "teBradleyIdler", Title = "M2 Bradley Idler",
                Description = "M2 Bradley idler.", Asset = "bradley-idler", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 559, 140, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.559f, Width = 0.140f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0c", Name = "teBradleySprocket", Title = "M2 Bradley Drive Sprocket",
                Description = "M2 Bradley drive sprocket.", Asset = "bradley-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 702, 414, 0.89f, 0.785f, 0.4f, 0.3f), Diameter = 0.702f, Width = 0.414f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0f", Name = "teTigerIISprocket", Title = "Tiger II Sprocket",
                Description = "Tiger II drive sprocket.", Asset = "tiger2-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 1000, 200, 0.89f, 0.9f, 0.4f, 0.3f), Diameter = 1.000f, Width = 0.200f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a10", Name = "teShermanT51Track", Title = "T51 Track",
                Description = "M4 Sherman T51 smooth rubber block track link.", Asset = "sherman-t51-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":1000,\"thickness\":118,\"length\":356,\"pitch\":250,\"toothLength\":107,\"pinHeight\":51," +
                         "\"sprocketWidthFraction\":1.1,\"sprocketAxleOffsetWidthScale\":0.0,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0d", Name = "teT157ITrack", Title = "T157I Track",
                Description = "M2 Bradley T157I Bigfoot single-pin track link.", Asset = "t157i-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":533,\"thickness\":101,\"length\":224,\"pitch\":152,\"toothLength\":80,\"pinHeight\":30," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0e", Name = "teT161Track", Title = "T161 Track",
                Description = "M2 Bradley T161 double-pin track link.", Asset = "t161-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":533,\"thickness\":82,\"length\":203,\"pitch\":152,\"toothLength\":82,\"pinHeight\":30," +
                         "\"sprocketWidthFraction\":1.123,\"sprocketAxleOffsetWidthScale\":-0.017,\"sprocketAxleOffset\":0.0,\"sprocketOffsetThicknessMultiplier\":0.0" },
        };

        /// <summary>
        /// The vanilla running gear our overhauls replace (design\vanilla\plan.md): each entry takes over the vanilla
        /// part's own mesh and material GUIDs (read from its part file), so every vehicle using the part, saved ones
        /// included, gets ours. Not registered as parts. The vanilla material is the stand-in (its slot, flags and shader
        /// source); Width and Diameter come from the baked mesh, which is built to the vanilla mesh's size.
        /// </summary>
        internal static readonly (string Part, string Mesh, string Material, string Asset, Kind Kind)[] Vanilla =
        {
            ("6HoleWheel", "87376f75b4ae293458f4537f0dd65d02", "e7880c9dec6728c489a15afb455494dc", "vanilla-6hole", Kind.Wheel),
            ("airTyreWheel", "cfdda3c1c8490524f89f517142fa8e70", "fd37ae8396f0b994c82f4497f34306a0", "vanilla-airtyre", Kind.Wheel),
            ("celeresaharianoRoadwheel", "bf7d5a31743014a448eb3801af4c6a09", "31730015457517147950f53bf3d4d9b7", "vanilla-celere", Kind.Wheel),
            ("chiHeRoadwheel", "24f831de73d6c7d4b9c4e5ad9534027b", "5eef31bb69d9f944b86d5b94c808ad21", "vanilla-chihe", Kind.Wheel),
            ("covenanterRoadwheel", "ca30b5443649ac346aa7d8b5b5f6a6a1", "510305fb696fb394aa5a96271fc0d35e", "vanilla-covenanter", Kind.Wheel),
            ("italianPostWarRoadWheel", "c1a4337e28b9e67468f79154922a369d", "ef20717085be6f145ba5253df5f9496e", "vanilla-italianpostwar", Kind.Wheel),
            ("pantherRoadwheel", "6a8679c49c353154d904cc2bafd4096c", "f8d95586f8613a641a60eed7118521b1", "vanilla-panther", Kind.Wheel),
            ("spokedRoadwheel", "69336143c6459e64dae4d01129e0c673", "45277a2df8e30b64491385ced3400528", "vanilla-spoked", Kind.Wheel),
            ("spokedWheel", "54270534fc3d7bd4fbaad72e81a01ba6", "bee61e9f1142ce9488eea1c0968168b3", "vanilla-ninespoke", Kind.Wheel),
            ("t34Roadwheel", "1dc135497d6b67a4d8cbb80009a18787", "5bf8573ef3698c64f8075a070b10448c", "vanilla-t34", Kind.Wheel),
            ("t55RoadwheelModel", "787b607097caff44aac162e9f2d8ca96", "f29642bf71ba96949b4421c91c17a1cf", "vanilla-t55", Kind.Wheel),
            ("vvssRoadwheel", "cb6226c3037e6984ca57d92b1047df06", "8f03b0687d1a34841820566ec6198db2", "vanilla-vvss", Kind.Wheel),
            ("wheel1", "8637b68ed3d5d5f4c89a76c63c5062e7", "642b98b74e16b9b4c8974b02b86a4be4", "vanilla-wheel1", Kind.Wheel),
            ("wheel2", "575c6799eb976b94e8c5c6d66dd1ffef", "8cc93ed51c661aa4fa37387136cd4836", "vanilla-wheel2", Kind.Wheel),
            ("wheel3", "739c19880ab79a74eb68c74be11863e9", "2c69bb2ffb30d0b40beb03e732a29b54", "vanilla-wheel3", Kind.Wheel),
            ("cometSprocketWheel", "9011c1b59f078c9428370777afb2661d", "d65248251d6122f48a42f5e001a9f507", "vanilla-comet", Kind.Sprocket),
            ("m4SprocketWheel", "718a4c0db17c7014b992894ec914cd5d", "e92d08400decfe54ebaf695312049077", "vanilla-m4sprocket", Kind.Sprocket),
            ("smoothDriveSprocketWheel", "1dc09c9a3284a284888411284ce50974", "efbbf6ae7ab40aa42a094b50171e475b", "vanilla-smoothdrive", Kind.Sprocket),
            ("strvM42SprocketWheel", "6b929a91931b77f41b4a2ac6261250dd", "262b2972e185d1c4f879ec1d9c542166", "vanilla-strvm42", Kind.Sprocket),
            ("tigerISprocketWheel", "9723ec0df239be746acc57e3f81b175d", "1ce216867226a1a4f82a095a04434f0b", "vanilla-tigeri", Kind.Sprocket),
            ("valentineSprocketWheel", "8bb75a994bb556843827ed29f33df8fa", "d60b9e9c45f20a44d841d7dbed6420ac", "vanilla-valentine", Kind.Sprocket),
            ("amx13TrackBeltSegment", "d755e06e89df63949b229d841a5cf71c", "495b3b4269cdb3d4780ed01db481b26a", "vanilla-amx13", Kind.Link),
            ("b1TrackBeltSegmentModel", "99d4712c85a9b004785a71006ce9068c", "7eb1d41eb26b0344e9fa4f4f1f0f745c", "vanilla-b1", Kind.Link),
            ("bigCatTrackBeltSegment", "85855b9fa5fb1024ebb016c6aeba7c2e", "533e26fcf251c9a40b72ce336e0f3ba8", "vanilla-bigcat", Kind.Link),
            ("btTrackBeltSegmentModel", "3c4bab67c426c1e429b2988698cb733d", "2670efd57c074734bbc903ce244600df", "vanilla-bthorn", Kind.Link),
            // The alternating mesh: same material, its uv carried over from the horn link's atlas (the same maps).
            ("btTrackBeltSegmentModel", "7458a78bd18bbf84ba49194da30d2f46", "2670efd57c074734bbc903ce244600df", "vanilla-btblank", Kind.Link),
            ("centredTrackBeltSegment", "9518e84f864b2fe4685cff228d330d79", "e36b32b0fd0f82f43ac3fd76f925bee8", "vanilla-centred", Kind.Link),
            // Centred on its pins (the vanilla mesh sits 50 mm off them).
            ("markIVTrackSegment", "48bce037fe6633846ab247913b458aac", "dd431dfccac741b4c9e4176ed094f30d", "vanilla-markiv", Kind.Link),
            ("reinforcedTrackBeltSegment", "86a0f9bf0b68cd949a03a540f7457bef", "a0e4552bc25d55d4ba5b591567b589ed", "vanilla-reinforced", Kind.Link),
            ("shermanTrackSegment", "d892ee313e4b08d4d941d610437f002e", "45d3ffb6d5462f54cb6415e3738bcf75", "vanilla-sherman", Kind.Link),
            ("sovietTrackSegment", "2e9f06c1d6a3c404a990a6396bd3dd1a", "b3b47d9f67a19b049bb13a8257bfcabb", "vanilla-soviet", Kind.Link),
            ("t66TrackBeltSegment", "04be5b73062e32b4eab1250b086adc05", "aca2e67bee9e51a4983ac9291bbf2b46", "vanilla-t66", Kind.Link),
            ("triplePadTrackBeltSegment", "8150d80c65a47a645a40d67e97eb2a86", "a52a2417ead58f0439628d5eeef75e5f", "vanilla-triplepad", Kind.Link),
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
