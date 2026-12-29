using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using AmmoOverhaul;
using V = Prerender.V;

namespace Prerender;

/// <summary>
/// Material surface relief under paint (AmmoOverhaul.SurfaceRelief): a curved turret-side patch in the game's olive
/// paint, plain, cast and anti-radiation lining, with the light raking across and from the front, and close-ups.
/// </summary>
static class ReliefPreview
{
    static readonly V Top = V.Hex("9a9fa6"), Bottom = V.Hex("62666c");
    const float Tile = 0.594f;   // metres per texture tile, as measured on the plates in game

    static LitMaterial Painted(string name, SurfaceRelief.Kind? kind, float smoothness)
    {
        int n = kind == null ? 4 : SurfaceRelief.Size(kind.Value);
        var m = new LitMaterial { Name = name, W = n, H = n, Colour = new Vector4[n * n], Surface = new Vector4[n * n], UScale = 1f / Tile, VScale = 1f / Tile };
        var olive = new Vector4(LitRenderer.Linear(0.33f), LitRenderer.Linear(0.36f), LitRenderer.Linear(0.25f), 1f);
        float[] nx = new float[n * n], ny = new float[n * n];
        if (kind != null) SurfaceRelief.Normals(SurfaceRelief.Height(kind.Value, n, Tile), n, Tile, 1f, nx, ny);
        for (int i = 0; i < n * n; i++) { m.Colour[i] = olive; m.Surface[i] = new Vector4(nx[i], ny[i], 0f, smoothness); }
        return m;
    }

    /// <summary>A vertical curved patch (part of a 1.2 m radius turret side), 1.3 m round and 0.9 m tall, uv in metres.</summary>
    static LitMesh Patch(int mat, float x0)
    {
        var mesh = new LitMesh();
        const float R = 1.2f, Arc = 1.3f, Hgt = 0.9f; const int Seg = 48;
        for (int i = 0; i < Seg; i++)
        {
            float a0 = (i / (float)Seg - 0.5f) * Arc / R, a1 = ((i + 1) / (float)Seg - 0.5f) * Arc / R;
            Vector3 P(float a, float y) => new Vector3(x0 + R * MathF.Sin(a), y, R * MathF.Cos(a) - R);
            Vector3 N(float a) => new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
            float u0 = a0 * R + Arc / 2, u1 = a1 * R + Arc / 2;
            void Tri(Vector3 p, Vector3 q, Vector3 r, Vector3 np, Vector3 nq, Vector3 nr, Vector2 tp, Vector2 tq, Vector2 tr)
            {
                mesh.P.Add(p); mesh.P.Add(q); mesh.P.Add(r); mesh.N.Add(np); mesh.N.Add(nq); mesh.N.Add(nr);
                mesh.UV.Add(tp); mesh.UV.Add(tq); mesh.UV.Add(tr); mesh.Material.Add(mat);
            }
            Tri(P(a0, 0), P(a1, 0), P(a1, Hgt), N(a0), N(a1), N(a1), new(u0, 0), new(u1, 0), new(u1, Hgt));
            Tri(P(a0, 0), P(a1, Hgt), P(a0, Hgt), N(a0), N(a1), N(a0), new(u0, 0), new(u1, Hgt), new(u0, Hgt));
        }
        return mesh;
    }

    public static void Run(string o)
    {
        var mats = new List<LitMaterial>
        {
            Painted("plain", null, 0.35f),
            Painted("cast", SurfaceRelief.Kind.Cast, 0.35f),
            Painted("lining", SurfaceRelief.Kind.Grit, 0.12f),
        };
        string[] names = { "RHA (no relief)", "Cast armour", "Anti-radiation lining" };
        var cells = new List<(string, string, Image)>();
        for (int k = 0; k < 3; k++)
        {
            var mesh = Patch(k, 0f);
            var focus = new Vector3(0f, 0.45f, 0f);
            cells.Add((names[k], "raking light", LitRenderer.Render(mesh, mats, new LitView(new Vector3(1.7f, 0.15f, 1f), 1f, focus), 560, 460, Top, Bottom, 0.6f)));
            cells.Add((names[k], "front", LitRenderer.Render(mesh, mats, new LitView(new Vector3(0.1f, 0.3f, 1f), 1f, focus), 560, 460, Top, Bottom, 0.6f)));
            cells.Add((names[k], "close-up, 25 cm", LitRenderer.Render(mesh, mats, new LitView(new Vector3(1.2f, 0.2f, 1f), 1f, new Vector3(0.15f, 0.45f, -0.01f)), 560, 460, Top, Bottom, 0.14f)));
            Console.WriteLine("rendered " + names[k]);
        }
        LitRenderer.Sheet(Path.Combine(o, "material_relief.png"), "Material relief under paint (0.594 m tile, as in game)", cells, 3);
    }
}
