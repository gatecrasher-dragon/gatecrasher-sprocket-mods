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
            internal string VanillaName, AltAsset, Template;          // a vanilla overhaul: the vanilla name, alternating mesh, part file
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
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a12", Name = "teT34SteelRoadWheel", Title = "T-34 Steel Road Wheel",
                Description = "T-34 all-steel road wheel, Stalingrad type.", Asset = "t34-steel", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 1000, 212, 1.0f, 1.0f, 0.0f, 0.15f), Diameter = 1.000f, Width = 0.212f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0a", Name = "teBradleyRoadWheel", Title = "M2 Bradley Road Wheel",
                Description = "M2 Bradley road wheel.", Asset = "bradley-road-wheel", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 610, 140, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.610f, Width = 0.140f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a03", Name = "teM26Sprocket", Title = "M26 Drive Sprocket",
                Description = "M26 Pershing drive sprocket.", Asset = "m26-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 724, 568, 0.89f, 0.797f, 0.4f, 0.3f), Diameter = 0.724f, Width = 0.568f },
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
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a11", Name = "teT72Track", Title = "T-72 Track",
                Description = "T-72 cast single-pin track link.", Asset = "t72-link", Kind = Kind.Link,
                StandInMesh = LinkMesh, StandInMaterial = LinkMat,
                Fields = "\"width\":580,\"thickness\":56,\"length\":187,\"pitch\":137,\"toothLength\":92,\"pinHeight\":25," +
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
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a13", Name = "teT72Sprocket", Title = "T-72 Drive Sprocket",
                Description = "T-72 drive sprocket.", Asset = "t72-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 700, 604, 0.89f, 0.794f, 0.4f, 0.3f), Diameter = 0.700f, Width = 0.604f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a14", Name = "teT72RoadWheel", Title = "T-72 Road Wheel",
                Description = "T-72 road wheel.", Asset = "t72-roadwheel", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 750, 156, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.750f, Width = 0.156f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a15", Name = "teT55Sprocket", Title = "T-55 Drive Sprocket",
                Description = "T-55 drive sprocket.", Asset = "t55-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 700, 604, 0.89f, 0.794f, 0.4f, 0.3f), Diameter = 0.700f, Width = 0.604f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a16", Name = "teT55Idler", Title = "T-55 Idler",
                Description = "T-55 idler.", Asset = "t55-idler", Kind = Kind.Wheel,
                StandInMesh = WheelMesh, StandInMaterial = WheelMat,
                Fields = WheelFields(false, 660, 170, 1.0f, 1.0f, 0.2f, 0.15f), Diameter = 0.660f, Width = 0.170f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a17", Name = "teT64Sprocket", Title = "T-64 Drive Sprocket",
                Description = "T-64 drive sprocket.", Asset = "t64-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 632, 330, 0.89f, 0.705f, 0.4f, 0.3f), Diameter = 0.632f, Width = 0.330f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a18", Name = "teType90Sprocket", Title = "Type 90 Drive Sprocket",
                Description = "Type 90 drive sprocket.", Asset = "type90-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 730, 380, 0.89f, 0.767f, 0.4f, 0.3f), Diameter = 0.730f, Width = 0.380f },
            new Def { Guid = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a19", Name = "teLeopard2Sprocket", Title = "Leopard 2 Drive Sprocket",
                Description = "Leopard 2 drive sprocket.", Asset = "leopard2-sprocket", Kind = Kind.Sprocket,
                StandInMesh = SprocketMesh, StandInMaterial = SprocketMat,
                Fields = WheelFields(true, 744, 574, 0.89f, 0.744f, 0.4f, 0.3f), Diameter = 0.744f, Width = 0.574f },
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
        /// Our overhauls of the vanilla running gear (design\vanilla\plan.md), as parts of their own beside the vanilla
        /// ones (user, 2026-12-28: vanilla parts stay as they are). Each is the vanilla part file with our GUID, name and
        /// assets put in: same sizes, nation tag and icon setup. File: the vanilla part file in StreamingAssets\Parts.
        /// AltAsset: our mesh for the vanilla alternating mesh (the BT's plain link).
        /// </summary>
        internal static readonly (string File, string Asset, string AltAsset, Kind Kind)[] Vanilla =
        {
            ("6HoleWheel", "vanilla-6hole", null, Kind.Wheel),
            ("airTyreWheel", "vanilla-airtyre", null, Kind.Wheel),
            ("celeresaharianoRoadwheel", "vanilla-celere", null, Kind.Wheel),
            ("chiHeRoadwheel", "vanilla-chihe", null, Kind.Wheel),
            ("covenanterRoadwheel", "vanilla-covenanter", null, Kind.Wheel),
            ("italianPostWarRoadWheel", "vanilla-italianpostwar", null, Kind.Wheel),
            ("pantherRoadwheel", "vanilla-panther", null, Kind.Wheel),
            ("spokedRoadwheel", "vanilla-spoked", null, Kind.Wheel),
            ("spokedWheel", "vanilla-ninespoke", null, Kind.Wheel),
            ("t34Roadwheel", "vanilla-t34", null, Kind.Wheel),
            ("t55RoadwheelModel", "vanilla-t55", null, Kind.Wheel),
            ("vvssRoadwheel", "vanilla-vvss", null, Kind.Wheel),
            ("wheel1", "vanilla-wheel1", null, Kind.Wheel),
            ("wheel2", "vanilla-wheel2", null, Kind.Wheel),
            ("wheel3", "vanilla-wheel3", null, Kind.Wheel),
            ("cometSprocketWheel", "vanilla-comet", null, Kind.Sprocket),
            ("m4SprocketWheel", "vanilla-m4sprocket", null, Kind.Sprocket),
            ("smoothDriveSprocketWheel", "vanilla-smoothdrive", null, Kind.Sprocket),
            ("strvM42SprocketWheel", "vanilla-strvm42", null, Kind.Sprocket),
            ("tigerISprocketWheel", "vanilla-tigeri", null, Kind.Sprocket),
            ("valentineSprocketWheel", "vanilla-valentine", null, Kind.Sprocket),
            ("amx13TrackBeltSegment", "vanilla-amx13", null, Kind.Link),
            ("b1TrackBeltSegmentModel", "vanilla-b1", null, Kind.Link),
            ("bigCatTrackBeltSegment", "vanilla-bigcat", null, Kind.Link),
            ("btTrackBeltSegmentModel", "vanilla-bthorn", "vanilla-btblank", Kind.Link),
            ("centredTrackBeltSegment", "vanilla-centred", null, Kind.Link),
            ("markIVTrackBeltSegment", "vanilla-markiv", null, Kind.Link),
            ("reinforcedTrackBeltSegmentModel", "vanilla-reinforced", null, Kind.Link),
            ("shermanTrackBeltSegment", "vanilla-sherman", null, Kind.Link),
            ("sovietTrackBeltSegment", "vanilla-soviet", "vanilla-soviet-plain", Kind.Link),   // the plain link alternates with the horned one, as the IS-2
            ("t66TrackBeltSegment", "vanilla-t66", null, Kind.Link),
            ("triplePadTrackBeltSegment", "vanilla-triplepad", null, Kind.Link),
        };

        /// <summary>Every part we register: our own, then the vanilla overhauls (read from their vanilla part files).</summary>
        internal static readonly List<Def> Every = new();

        private static readonly Dictionary<string, Def> byGuid = new(StringComparer.OrdinalIgnoreCase);
        static Parts()
        {
            Every.AddRange(All);
            string dir = System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "Sprocket_Data", "StreamingAssets", "Parts");
            foreach (var v in Vanilla)
            {
                try { Every.Add(FromVanilla(v, System.IO.File.ReadAllText(System.IO.Path.Combine(dir, v.File + ".json")))); }
                catch (Exception e) { Plugin.Logger.LogError($"Vanilla part file {v.File}: {e.Message}; its overhaul is not added."); }
            }
            foreach (var d in Every) byGuid[d.Guid] = d;
        }
        internal static Def OfGuid(string guid) => guid != null && byGuid.TryGetValue(guid, out var d) ? d : null;

        private static string Field(string json, string key)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
        }

        /// <summary>A part GUID fixed for a name: the MD5 of it, as 8-4-4-4-12.</summary>
        private static string PartGuid(string key)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var h = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes("TrackExpansion/part/" + key));
            var s = string.Concat(Array.ConvertAll(h, b => b.ToString("x2")));
            return $"{s[..8]}-{s[8..12]}-{s[12..16]}-{s[16..20]}-{s[20..]}";
        }

        /// <summary>Where our rebuilt sprockets seat the track: the game wraps the track's inner face at diameter/2 x
        /// beltDepthFraction, and it belongs on the tooth root (user, 2026-12-29). Root radius over the part file's radius,
        /// from each model's own root (Models\Vanilla*.cs).</summary>
        private static readonly Dictionary<string, float> RootDepth = new()
        {
            ["cometSprocketWheel"] = 0.865f,      // 432.3 mm root, 1000 mm part
            ["m4SprocketWheel"] = 0.793f,         // 261.6 mm root (gap centre 286.3 less 24.7), 660 mm part
            ["strvM42SprocketWheel"] = 0.863f,    // 356.7 mm root, 827 mm part
            ["tigerISprocketWheel"] = 0.896f,     // 448 mm root, 1000 mm part
            ["valentineSprocketWheel"] = 0.878f,  // 439 mm root, 1000 mm part
        };

        private static Def FromVanilla((string File, string Asset, string AltAsset, Kind Kind) v, string json)
        {
            string vName = Field(json, "name");
            var d = new Def
            {
                Guid = PartGuid(v.File), Name = "te" + char.ToUpperInvariant(vName[0]) + vName[1..], VanillaName = vName,
                Asset = v.Asset, AltAsset = v.AltAsset, Kind = v.Kind,
                StandInMesh = Field(json, "meshGuid"), StandInMaterial = Field(json, "materialGuid"),
            };
            if (RootDepth.TryGetValue(v.File, out var depth))
                d.Template = System.Text.RegularExpressions.Regex.Replace(json, "\"beltDepthFraction\"\\s*:\\s*[0-9.]+",
                    "\"beltDepthFraction\": " + depth.ToString(CultureInfo.InvariantCulture));
            else d.Template = json;
            return d;
        }

        /// <summary>A vanilla part file made ours: our GUID and name, our assets wherever its own are named, and an icon
        /// model if it had none.</summary>
        private static string FromTemplate(Def d)
        {
            string j = d.Template, mesh = Injection.AssetGuid(d, "mesh"), mat = Injection.AssetGuid(d, "material");
            string alt = Field(j, "alternatingMeshGuid");
            j = System.Text.RegularExpressions.Regex.Replace(j, "\"guid\"\\s*:\\s*\"[^\"]*\"", "\"guid\": \"" + d.Guid + "\"");
            j = System.Text.RegularExpressions.Regex.Replace(j, "\"name\"\\s*:\\s*\"[^\"]*\"", "\"name\": \"" + d.Name + "\"");
            j = j.Replace(d.StandInMesh, mesh).Replace(d.StandInMaterial, mat);
            if (alt.Length > 0) j = j.Replace(alt, d.AltAsset != null ? Injection.AltGuid(d) : "");
            else if (d.AltAsset != null)   // ours alternates where the vanilla part does not
                j = System.Text.RegularExpressions.Regex.Replace(j, "\"alternatingMeshGuid\"\\s*:\\s*\"\"", "\"alternatingMeshGuid\": \"" + Injection.AltGuid(d) + "\"");
            if (!j.Contains("\"iconModel\""))
                j = System.Text.RegularExpressions.Regex.Replace(j, "\\]\\s*,\\s*\"transform\"", "," + IconModel(mesh, mat) + "],\"transform\"");
            return j;
        }

        private static string IconModel(string mesh, string mat) =>
            "{\"fileID\":\"iconModel\",\"type\":\"iconModel\",\"info\":{\"v\":\"0.0\",\"meshGuid\":\"" + mesh + "\",\"materialGuids\":[\"" + mat + "\"]}}";

        /// <summary>The icon view as the vanilla parts of each kind have it.</summary>
        private static string IconView(Kind k) => k switch
        {
            Kind.Wheel => "\"iconOffset\":[0.1,-0.025],\"iconRotation\":[-45.0,0.0,0.0],\"iconScale\":3.5,",
            Kind.Sprocket => "\"iconOffset\":[0.1,0.0],\"iconRotation\":[-45.0,0.0,0.0],\"iconScale\":2.5,",
            _ => "\"iconOffset\":[0.0,0.0],\"iconRotation\":[],\"iconScale\":3.5,",
        };

        internal static string Json(Def d)
        {
            if (d.Template != null) return FromTemplate(d);
            string mesh = Injection.AssetGuid(d, "mesh"), mat = Injection.AssetGuid(d, "material");
            string tag = d.Kind switch { Kind.Wheel => "trackWheel", Kind.Sprocket => "sprocketWheel", _ => "trackBeltSegment" };
            string component = d.Kind == Kind.Link
                ? "{\"fileID\":\"trackBeltSegment\",\"type\":\"trackBeltSegment\",\"info\":{\"v\":\"0.0\",\"meshGuid\":\"" + mesh +
                  "\",\"alternatingMeshGuid\":\"\",\"materialGuid\":\"" + mat + "\"," + d.Fields + "}}"
                : "{\"fileID\":\"trackWheel\",\"type\":\"trackWheel\",\"info\":{\"v\":\"0.0\",\"meshGuid\":\"" + mesh +
                  "\",\"materialGuid\":\"" + mat + "\"," + d.Fields + "}}";
            return "{\"v\":\"0.0\",\"guid\":\"" + d.Guid + "\",\"name\":\"" + d.Name + "\"," + IconView(d.Kind) + "\"tags\":[\"" + tag + "\",\"us\"]," +
                   "\"components\":[" + component + "," + IconModel(mesh, mat) + "],\"transform\":null}";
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
                foreach (var d in Parts.Every)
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
            foreach (var d in Parts.Every)
            {
                if (!id.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (d.VanillaName != null)
                {
                    // The vanilla part's own name and description, marked as ours.
                    int at = localizationID.LastIndexOf(id, StringComparison.OrdinalIgnoreCase);
                    var v = PartLocalizationIO.GetPartLocalization(localizationID[..at] + d.VanillaName + localizationID[(at + id.Length)..]);
                    __result = new PartLocalization { name = (v?.name ?? d.VanillaName) + " (TE)", description = v?.description ?? "" };
                    return false;
                }
                __result = new PartLocalization { name = d.Title, description = d.Description };
                return false;
            }
            return true;
        }
    }
}
