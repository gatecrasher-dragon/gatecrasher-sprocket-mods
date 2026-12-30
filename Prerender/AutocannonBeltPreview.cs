using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using AmmoOverhaul.Belts;
using Prerender.Lit;

namespace Prerender.Breeches;

/// <summary>
/// A 25 mm autocannon as the mod draws it: the small autocannon breech, an ammo box beside it and the belt
/// between them (BeltPath's own solution; rounds at the belt pitch, two link plates per joint, placed by
/// BeltPath.LinkPlaces and sized as AmmoBelts.Draw sizes them), for a straight case and for necked cases
/// (NeckedCase's defaults: body 1.35 calibres, shoulder 0.35, neck 0.5). Run: dotnet run -c Release -- [out folder] acbelt
/// </summary>
internal static class AutocannonBeltPreview
{
    static readonly V Top = V.Hex("d4d7db"), Bottom = V.Hex("9da1a7");
    const float BodyCalibres = 1.35f, ShoulderCalibres = 0.35f, NeckCalibres = 0.5f;

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "ammobox");
        Directory.CreateDirectory(o);
        BreechPreview.BuildMaterials();
        var mats = new List<LitMaterial>(BreechPreview.materials);
        var edge = mats[(int)Look.BlackEdge];
        mats.Add(new LitMaterial { Name = "magazine edge", W = edge.W, H = edge.H, Colour = edge.Colour, Surface = edge.Surface, Occlusion = edge.Occlusion, UScale = edge.UScale, VScale = edge.VScale, Overlay = true, Opaque = true });
        int surfaceMat = (int)Look.Black, edgeMat = mats.Count - 1;
        int brass = mats.Count; mats.Add(LitMaterial.Flat("brass", 0.72f, 0.55f, 0.24f, 0.9f, 0.55f));
        int shot = mats.Count; mats.Add(LitMaterial.Flat("projectile", 0.20f, 0.21f, 0.22f, 0.6f, 0.4f));
        const float cal = 0.025f, units = 1f / cal;
        float edgeV = cal / MagazineModel.EdgeTile / edge.VScale;

        float exposure = LitRenderer.Exposure;
        LitRenderer.Exposure = 2.2f;
        var cells = new List<(string, string, Image)>();
        foreach (var (name, caseLen, necked, wide) in new[] { ("25 x 250, straight case", 0.250f, false, true), ("25 x 250, necked case", 0.250f, true, true), ("25 x 100, necked case (short body)", 0.100f, true, false) })
        {
            // Round: the case, then a 3.5 calibre projectile. A necked round is as wide as its case body.
            float rl = caseLen + 3.5f * cal, rd = necked ? BodyCalibres * cal : cal;
            float sh = ShoulderCalibres * cal, nk = NeckCalibres * cal;
            if (sh + nk > 0.5f * caseLen) { float f = 0.5f * caseLen / (sh + nk); sh *= f; nk *= f; }
            float bodyLen = necked ? caseLen - sh - nk : rl;
            float propellant = caseLen / cal, depth = Breech.DefaultBlockDepth + propellant;
            var e = Autocannon.SmallEnvelope;

            var mesh = BreechPreview.ForRender(Autocannon.BuildSmall(propellant));   // calibres, x mirrored
            Vector3 Scene(Vector3 metres) { var q = metres * units; return new Vector3(-q.X, q.Y, q.Z); }

            // The box: 8 rounds along it, 5 layers; its rounds lie along the bore, its mouth faces the gun.
            var box = AmmoBoxModel.Build(rd, rl, 8, 5);
            Vector3 bx = Vector3.UnitZ, by = Vector3.UnitY, bz = -Vector3.UnitX;
            var origin = new Vector3(0.20f + box.Size.Z / 2f, -0.20f, -depth * cal / 2f);
            Vector3 Place(Vector3 p) => origin + bx * p.X + by * p.Y + bz * p.Z;
            MagazineModel.Append(mesh, box, p => Scene(Place(p)), units, surfaceMat, edgeMat, edgeV, 30f);

            // The belt, solved as in the game: from the box mouth to the best point round the breech.
            var mouth = new BeltPath.End { Pos = Place(new Vector3(0f, box.Size.Y - 0.8f * rd, box.Size.Z / 2f + 0.6f * rd)), Axis = bx, Dir = bz };
            var feed = new Vector3(0f, 0f, -depth * cal / 2f);
            float halfX = MathF.Max(MathF.Abs(e.x0), MathF.Abs(e.x1)) * cal, halfY = MathF.Max(MathF.Abs(e.y0), MathF.Abs(e.y1)) * cal;
            var res = BeltPath.SolveAround(mouth, feed, Vector3.UnitZ, Vector3.UnitY, halfX, halfY, rd, rl, new BeltPath.Space { Blocked = (a, b, r) => false });
            var places = BeltPath.LinkPlaces(rl, bodyLen);
            Console.WriteLine($"{name}: round {rd * 1000f:0.#} x {rl * 1000f:0} mm, body {bodyLen * 1000f:0} mm, links at {places.A * 1000f:0} and {places.B * 1000f:0} mm, {places.Width * 1000f:0} mm wide; belt {(res.Valid ? "fits" : res.Why)}, {res.Rounds.Count} rounds, at {res.Angle:0} deg");
            float L = rl * units, cr = rd / 2f * units, pr = cal / 2f * units, cl = caseLen * units;
            for (int i = 0; i < res.Rounds.Count; i++)
            {
                var r = res.Rounds[i];
                Vector3 c = Scene(r.Pos), ax = Vector3.Normalize(new Vector3(-r.Axis.X, r.Axis.Y, r.Axis.Z));
                var rear = c - ax * (L * 0.5f);
                var prof = new List<(float, float)> { (0f, 0f), (0f, cr), (0.02f * L, cr), (0.02f * L, cr * 0.86f), (0.035f * L, cr * 0.86f), (0.035f * L, cr) };
                if (necked) { prof.Add((bodyLen * units, cr * 0.97f)); prof.Add(((bodyLen + sh) * units, pr * 1.04f)); prof.Add((cl, pr * 1.04f)); prof.Add((cl, pr * 0.9f)); }
                else { prof.Add((cl, cr * 0.97f)); prof.Add((cl, cr * 0.9f)); }
                BeltPreview.Lathe(mesh, rear, ax, prof.ToArray(), brass, 24);
                BeltPreview.Lathe(mesh, rear, ax, new[] { (cl, pr * 0.96f), (cl + 0.35f * (L - cl), pr * 0.96f), (cl + 0.7f * (L - cl), pr * 0.66f), (L, pr * 0.12f), (L, 0f) }, shot, 24);
                if (i == 0) continue;
                var q = res.Rounds[i - 1];
                Vector3 qc = Scene(q.Pos), qa = Vector3.Normalize(new Vector3(-q.Axis.X, q.Axis.Y, q.Axis.Z));
                foreach (float at in new[] { places.A, places.B })
                {
                    float f = at / rl - 0.5f;
                    Vector3 p0 = qc + qa * (f * L), p1 = c + ax * (f * L), along = p1 - p0;
                    float al = along.Length();
                    if (al < 1e-5f) continue;
                    along /= al;
                    var mid = Vector3.Normalize(qa + ax);
                    var up = Vector3.Normalize(Vector3.Cross(along, mid));
                    BeltPreview.Box(mesh, (p0 + p1) * 0.5f + up * (cr * 0.92f), along, up, mid, new Vector3(al * 0.5f, MathF.Max(0.0015f * units, cr * 0.12f) * 0.5f, places.Width * units * 0.5f), surfaceMat);
                }
            }

            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in mesh.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            Vector3 focus = (lo + hi) * 0.5f; float radius = (hi - lo).Length() * 0.5f;
            string note = $"round {rd * 1000f:0.#} x {rl * 1000f:0} mm, belt of {res.Rounds.Count} rounds ({(res.Valid ? "fits" : res.Why)})";
            if (wide) cells.Add((name, "from the muzzle end - " + note, LitRenderer.Render(mesh, mats, new LitView(new Vector3(-0.55f, 0.45f, 1f), 1.2f, focus), 1500, 800, Top, Bottom, radius)));
            cells.Add((name, "the belt and its links, from above the gun - " + note, LitRenderer.Render(mesh, mats, new LitView(new Vector3(-0.25f, 1f, 0.35f), wide ? 2.2f : 1.5f, Scene((mouth.Pos + feed) * 0.5f)), 1500, 800, Top, Bottom, radius)));
        }
        LitRenderer.Exposure = exposure;
        string path = Path.Combine(o, "autocannon_25x250.png");
        LitRenderer.Sheet(path, "25 mm autocannon: breech, ammo box and belt, straight and necked cases", cells, 1);
        Console.WriteLine("written to " + path);
    }
}
