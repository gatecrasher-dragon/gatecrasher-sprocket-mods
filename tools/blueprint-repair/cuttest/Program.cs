using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
// cuttest <before.blueprint> <cut.blueprint> <out.blueprint> [weld mm] [new name]: cleans the hull (mesh vuid 0) of <cut>.
static JsonObject Hull(JsonNode bp) => bp["meshes"].AsArray().Select(m => m.AsObject()).First(m => (int)m["vuid"] == 0)["meshData"].AsObject();
var before = JsonNode.Parse(File.ReadAllText(args[0]));
var cut = JsonNode.Parse(File.ReadAllText(args[1]));
double mm = args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : 1.5;
var r = PlateFixes.CutCleanup.Clean(Hull(cut), PlateFixes.CutCleanup.Positions(Hull(before)), mm * 0.001);
if (args.Length > 4) cut["header"]["name"] = args[4];
File.WriteAllText(args[2], cut.ToJsonString());
Console.WriteLine($"merged {r.Welded}, faces removed {r.Faces}, faces that lost a corner {r.Corners}, vertices dropped {r.Vertices}, edges dropped {r.Edges}, rivets removed {r.Rivets}");
