using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Bake = ModuleOverhaul.Models.Bake;
using TrackExpansion.Models;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace Prerender;

/// <summary>
/// Track Expansion texture bake: each part unwrapped into one atlas and baked into the four vanilla maps (base
/// colour, ARM, normal, DPM) with the Module Overhaul baker. Sub 0 tank paint, 1 the shared rubber (Rubber.cs),
/// 2 bare track steel. All three take grime. Writes the maps and a review sheet per part. Lower LODs are the same
/// design built with fewer segments; they reuse LOD 0's atlas (each triangle mapped through the LOD 0 chart it lies
/// on), so every LOD carries the full texture set.
/// </summary>
static class TrackBake
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");

    static readonly Bake.Finish Paint = new() { Name = "tank paint", Colour = new(0.36f, 0.38f, 0.27f), Smooth = 0.45f, TankPaint = true, Grime = true, Wear = Bake.Wear.PaintChip };
    /// <summary>Bare track steel: the game's own RHA steel (Sprocket's RHAMetal base colour and ARM, read from its
    /// rhamaterial bundle into TrackExpansion\Assets\source, kept out of the repo) as the base layer, tiled once a metre,
    /// so our links sit with the game's unpainted plates. Never painted (user, 2026-12-19).</summary>
    static readonly Bake.Finish TrackSteel = new() { Name = "track steel", Colour = new(0.31f, 0.31f, 0.31f), Metal = 0.95f, Smooth = 0.33f, Grime = true, Wear = Bake.Wear.Metal, BaseLayer = Rha };

    const float RhaTileMetres = 1f;
    const float RhaShade = 0.8f;   // the RHA colour a little darker for track steel (user, 2026-12-20)
    static (int W, byte[] Px)? rhaBase, rhaArm;

    static (int W, byte[] Px) Bmp(string name)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TrackExpansion", "Assets", "source", name + ".bmp"));
        var b = File.ReadAllBytes(path);
        int off = BitConverter.ToInt32(b, 10), w = BitConverter.ToInt32(b, 18);
        return (w, b[off..]);   // BGRA, bottom row first
    }

    /// <summary>Bilinear, wrapped sample of a BGRA map at uv (tiles), channel c (0 B, 1 G, 2 R), 0..1.</summary>
    static float Sample((int W, byte[] Px) m, Vector2 uv, int c)
    {
        int w = m.W;
        float fx = (uv.X - MathF.Floor(uv.X)) * w - 0.5f, fy = (uv.Y - MathF.Floor(uv.Y)) * w - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float P(int x, int y) => m.Px[4 * ((((y % w) + w) % w) * w + (((x % w) + w) % w)) + c] / 255f;
        return (P(x0, y0) * (1 - tx) + P(x0 + 1, y0) * tx) * (1 - ty) + (P(x0, y0 + 1) * (1 - tx) + P(x0 + 1, y0 + 1) * tx) * ty;
    }

    static (Vector3 Colour, float Smooth, float Metal) Rha(Vector2 uvMetres)
    {
        rhaBase ??= Bmp("RHAMetal_BaseColour"); rhaArm ??= Bmp("RHAMetal_ARM");
        var uv = uvMetres / RhaTileMetres;
        var col = new Vector3(Sample(rhaBase.Value, uv, 2), Sample(rhaBase.Value, uv, 1), Sample(rhaBase.Value, uv, 0));
        return (col * RhaShade, 1f - Sample(rhaArm.Value, uv, 1), Sample(rhaArm.Value, uv, 0));
    }

    /// <summary>The shared rubber; tread(position, normal) says which points are the worn running face.</summary>
    static Bake.Finish RubberFinish(Func<Vector3, Vector3, bool> tread) => new()
    {
        Name = "rubber", Colour = Rubber.Colour, Smooth = Rubber.Smoothness, Grime = true, Wear = Bake.Wear.None,
        Surface = (uv, p, n) => Rubber.Sample(uv, tread(p, n)),
    };

    /// <summary>Wheels turn about X: the running face is the rubber facing outward from the axle.</summary>
    static bool WheelTread(Vector3 p, Vector3 n)
    {
        var radial = new Vector3(0f, p.Y, p.Z);
        return radial.LengthSquared() > 1e-8f && Vector3.Dot(n, Vector3.Normalize(radial)) > 0.8f;
    }

    /// <summary>The packed normal map (x in alpha, y in green) as an ordinary x, y, z picture.</summary>
    static byte[] NormalRgb(byte[] n) { var o = (byte[])n.Clone(); for (int i = 0; i < o.Length; i += 4) { o[i] = n[i + 3]; o[i + 2] = 255; } return o; }

    /// <summary>
    /// Sprocket teeth: the track's connectors rub the tooth flanks, gap bottoms and tips bare long before the rest.
    /// Full wear on the tooth's edge faces, fading over 45 mm into the plate faces. Only the two tooth plates.
    /// </summary>
    static float ToothWear(Vector3 p, Vector3 n)
    {
        if (MathF.Abs(p.X) < 0.240f) return 0f;
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float d = (float)M26.SprocketOutline(Math.Atan2(p.Z, p.Y)) - r;            // metres in from the toothed edge
        float face = Math.Clamp(1f - d / 0.045f, 0f, 1f);
        return face * MathF.Sqrt(face);
    }

    static float Smooth01(float a, float b, float v) { float t = Math.Clamp((v - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }

    /// <summary>
    /// Bradley road wheel (user, 2026-12-23): paint wears along the rim first (the front lip and bead, r from 210 mm,
    /// x from 30 mm), then the dust cover and nuts (everything standing off the cup bottom inside r 104 mm), then inside
    /// the inner rim (the back skirt the guide horns rub, r from 210 mm, x behind -40 mm). Everything else keeps the
    /// ordinary edge wear, which comes later.
    /// </summary>
    static float BradleyWheelWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        const float Seat = -0.037f;
        float rim = Smooth01(0.205f, 0.220f, r) * Smooth01(0.025f, 0.045f, p.X);
        float hub = (1f - Smooth01(0.100f, 0.108f, r)) * Smooth01(Seat + 0.0005f, Seat + 0.002f, p.X);
        float inner = Smooth01(0.205f, 0.220f, r) * Smooth01(0.035f, 0.050f, -p.X);
        // A head start, not a strip: patchy (chip-sized noise), so the rim chips first and wears through bit by bit while
        // the dish starts chipping too, instead of every point on the rim crossing the paint line at once.
        float patch = 0.65f * ValueNoise(p * 90f) + 0.35f * ValueNoise(p * 260f + new Vector3(7.1f));
        float boost = Smooth01(0.30f, 0.80f, patch);
        // The crest of the dish's pressed ring (r 137 mm, 24 mm off the cup bottom): starts chipping at hard used.
        float dr = (r - 0.137f) / 0.012f;
        float crest = MathF.Exp(-dr * dr) * Smooth01(Seat + 0.016f, Seat + 0.022f, p.X);
        // The crest starts from no edge wear of its own (a smooth swell), so its head start is bigger than the edges'.
        return MathF.Max(boost * MathF.Max(0.40f * MathF.Max(MathF.Max(rim, 0.8f * hub), 0.6f * inner), MathF.Min(0.42f, 0.75f * crest)), Scuff(p, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), 0.222f));
    }

    /// <summary>
    /// Bradley road wheel grime (user, 2026-12-23): dirt collects in the dish first, most deeply in its bottom round the
    /// hub drum and fading up the dish wall; the raised cover, the nuts and the rim stay cleaner and grime last.
    /// </summary>
    static float BradleyWheelGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float dish = Smooth01(0.060f, 0.080f, r) * (1f - Smooth01(0.170f, 0.215f, r));
        float deep = 1f - Smooth01(0.090f, 0.180f, r);                    // heaviest at the bottom, round the hub drum
        float cover = (1f - Smooth01(0.100f, 0.108f, r)) * Smooth01(-0.036f, -0.034f, p.X);   // the cover and nuts, standing off the dish
        float dr = (r - 0.137f) / 0.012f;
        float crest = MathF.Exp(-dr * dr) * Smooth01(-0.021f, -0.015f, p.X);   // the pressed ring's crest: rubbed, stays clean
        return MathF.Max(0f, 0.55f * dish * (0.5f + 0.5f * deep) - 0.6f * cover - 0.6f * crest);
    }

    /// <summary>Patchy head start (chip-sized noise, 0..1): rubbed areas wear bit by bit, never all at once.</summary>
    static float Patch(Vector3 p) => Smooth01(0.30f, 0.80f, 0.65f * ValueNoise(p * 90f) + 0.35f * ValueNoise(p * 260f + new Vector3(7.1f)));

    /// <summary>Scuffing over every painted surface (user: no piece keeps full paint when hard used): broad patches from
    /// stones, track pins and handling, heavier toward the rim (rOut) where the wheel is struck; never zero anywhere, so
    /// every face, dish, hub, nut and back wears through by hard use.</summary>
    static float Scuff(Vector3 p, float r, float rOut) => (0.50f + 0.22f * Smooth01(0.35f * rOut, 0.9f * rOut, r)) * Patch(p * 0.6f + new Vector3(3.3f));

    static float Radial(Vector3 p, Vector3 n, out float r)
    {
        r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        return r > 1e-6f ? (n.Y * p.Y + n.Z * p.Z) / r : 0f;
    }

    // ---- Bradley idler: the tread rolls on the track's inside face; the cover and nuts as on the road wheel.
    const float IdlerTreadR = 0.2795f, IdlerPlateX = -0.062f;

    static float BradleyIdlerWear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float tread = Smooth01(IdlerTreadR - 0.008f, IdlerTreadR - 0.003f, r) * Smooth01(0.6f, 0.9f, nr);
        float cover = (1f - Smooth01(0.100f, 0.108f, r)) * Smooth01(IdlerPlateX + 0.001f, IdlerPlateX + 0.003f, p.X);
        // The rolling surface strips almost at once (condition just under new); a little noise leaves the odd fleck.
        return MathF.Max(tread * (1.15f + 0.2f * Patch(p)), Patch(p) * 0.32f * cover);
    }

    /// <summary>Dirt settles on the back plate and the web between the spokes, heaviest round the hub; the cover, the
    /// nuts and the tread stay cleaner.</summary>
    static float BradleyIdlerGrime(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float plate = 1f - Smooth01(0.180f, 0.250f, r);
        float deep = 1f - Smooth01(0.090f, 0.200f, r);
        float cover = (1f - Smooth01(0.100f, 0.108f, r)) * Smooth01(IdlerPlateX + 0.001f, IdlerPlateX + 0.003f, p.X);
        float tread = Smooth01(IdlerTreadR - 0.008f, IdlerTreadR - 0.003f, r);
        return MathF.Max(0f, 0.5f * plate * (0.5f + 0.5f * deep) - 0.6f * cover - 0.6f * tread);
    }

    // ---- Bradley sprocket: the teeth rubbed bare first; mud packs in the bowl and on the drum between the rings.
    static float BradleySprocketTooth(Vector3 p)
    {
        if (MathF.Abs(p.X) < 0.165f) return 0f;
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float d = (float)TrackExpansion.Models.Bradley.SpOutline(Math.Atan2(p.Z, p.Y)) - r;
        float face = Math.Clamp(1f - d / 0.045f, 0f, 1f);
        return face * MathF.Sqrt(face);
    }

    static float BradleySprocketWear(Vector3 p, Vector3 n) => BradleySprocketTooth(p);

    static float BradleySprocketGrime(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float bowl = 1f - Smooth01(0.215f, 0.240f, r);
        float drum = Smooth01(0.238f, 0.243f, r) * (1f - Smooth01(0.250f, 0.262f, r)) * (1f - Smooth01(0.165f, 0.170f, MathF.Abs(p.X)));
        return MathF.Max(0f, MathF.Max(0.45f * bowl, 0.55f * drum) - 0.7f * BradleySprocketTooth(p));
    }

    // ---- Links (game frame: running face y = 0, ground side +y, horn toward -y). The road wheels polish the running
    // face and the horn's flanks; the sprocket rubs where its teeth drive; mud packs into the ground side.
    static float LinkRun(Vector3 p, Vector3 n) => Smooth01(0.80f, 0.95f, -n.Y) * (1f - Smooth01(0.002f, 0.006f, -p.Y)) * Smooth01(-0.006f, -0.002f, p.Y + 0.004f);
    static float LinkHornFlank(Vector3 p, Vector3 n) => Smooth01(0.010f, 0.020f, -p.Y) * Smooth01(0.7f, 0.9f, MathF.Abs(n.X)) * (1f - Smooth01(0.030f, 0.040f, MathF.Abs(p.X)));

    /// <summary>
    /// Link grime (user, 2026-12-23): dirt packs into the pockets and round the hinges, while the contact surfaces
    /// (running face, horn flanks, the ground face of the pads or grousers) stay clean for longer: they only take a
    /// light film late. Pins lie across the link at y = pin height, z = ±pitch/2, and for a double pin also at
    /// pitch/2 - pinGap. Thickness: running face to ground face.
    /// </summary>
    static Func<Vector3, Vector3, float> LinkGrime(float pinHeight, float thickness, float pitch, float pinGap = 0f)
    {
        var pins = pinGap > 0f && MathF.Abs(pinGap - pitch) > 1e-4f
            ? new[] { pinGap / 2f, -pinGap / 2f, -pitch + pinGap / 2f }   // double pin, shoe centred: its two pins and the connectors' far eyes
            : new[] { pitch / 2f, -pitch / 2f };
        float reach = MathF.Max(pinHeight, 0.022f) + 0.010f;           // round the tube, the bushing and the connector eyes
        return (p, n) =>
        {
            float hinge = 0f;
            foreach (float z in pins)
            {
                float dy = p.Y - pinHeight, dz = p.Z - z;
                hinge = MathF.Max(hinge, 1f - Smooth01(reach - 0.012f, reach + 0.006f, MathF.Sqrt(dy * dy + dz * dz)));
            }
            // Pockets: everything between the running face and the ground face, on either side of the body.
            float pocket = Smooth01(0.003f, 0.010f, p.Y) * (1f - Smooth01(thickness - 0.012f, thickness - 0.004f, p.Y));
            float ground = Smooth01(thickness - 0.010f, thickness - 0.003f, p.Y) * Smooth01(0.55f, 0.85f, n.Y);
            float contact = MathF.Max(MathF.Max(LinkRun(p, n), LinkHornFlank(p, n)), ground);
            float packed = MathF.Max(0.40f * pocket, 0.55f * hinge);
            // The bake counts down-facing faces (the wheel side here) as shaded and starts them grimy; contact faces
            // cancel most of that, keeping a light film for heavy grime only.
            return packed * (1f - contact) - 0.95f * contact;
        };
    }

    /// <summary>T157I: the tooth slots' end walls take the sprocket's drive.</summary>
    static float T157Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float slot = Smooth01(0.190f, 0.195f, ax) * (1f - Smooth01(0.222f, 0.227f, ax)) * Smooth01(0.6f, 0.9f, MathF.Abs(n.Z));
        return Patch(p) * MathF.Max(0.45f * MathF.Max(LinkRun(p, n), LinkHornFlank(p, n)), 0.5f * slot);
    }

    /// <summary>T161: the sprocket drives on the end and centre connectors' faces between the pins.</summary>
    static float T161Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float ends = Smooth01(0.226f, 0.230f, ax) * (1f - Smooth01(0.254f, 0.258f, ax));
        float centre = (1f - Smooth01(0.032f, 0.036f, ax)) * Smooth01(-0.010f, -0.004f, p.Y);
        float drive = MathF.Max(ends, centre) * Smooth01(0.5f, 0.85f, MathF.Abs(n.Z));
        return Patch(p) * MathF.Max(0.45f * MathF.Max(LinkRun(p, n), LinkHornFlank(p, n)), 0.45f * drive);
    }

    // ---- Vanilla 6-hole wheel (all steel), user 2026-12-23: the painted steel tyre's tread (the contact face) wears
    // clean almost at once; the rest of the rim (the tyre's sides, the wheel's rim lip) wears off by half condition,
    // patchily from about 0.75; the hub nuts later.
    static float SixHoleWear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        float patch = Patch(p);
        // The contact patch rolls on the track: bare steel.
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        // The rim's side faces (user: worn, not masked): bare at the outer corner beside the tread, where the track's
        // guides and stones rub, chipping in patches down the face and along its inner edge; the paint holds over most of it
        // until hard used.
        float face = Smooth01(0.436f, 0.442f, r) * Smooth01(0.080f, 0.088f, ax) * (1f - tread);
        float corner = Smooth01(0.486f, 0.497f, r);
        float down = (0.28f + 0.38f * Smooth01(0.445f, 0.490f, r)) * Patch(p * 1.3f + new Vector3(1.7f));
        float innerEdge = Smooth01(0.436f, 0.440f, r) * (1f - Smooth01(0.444f, 0.450f, r)) * 0.6f * patch;
        float rim = face * MathF.Max(corner * (0.85f + 0.25f * patch), MathF.Max(down, innerEdge));
        float hub = (1f - Smooth01(0.140f, 0.150f, r)) * Smooth01(0.080f, 0.090f, ax);
        return MathF.Max(MathF.Max(tread * (1.15f + 0.2f * patch), MathF.Max(rim, 0.30f * hub * patch)), Scuff(p, r, 0.440f));
    }

    // ---- Vanilla air-tyre wheel. The rubber stays as is (no paint); the paint chips off the rim flange lip first (stones
    // and kerbs at the tyre's edge), then the cap crown and the nut corners.
    static bool AirRubber(float x, float r) => r > 0.2765f || (r > 0.2675f && MathF.Abs(x) < 0.069f);
    static float AirTyreWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        if (AirRubber(p.X, r)) return 0f;
        float patch = Patch(p);
        float lip = Smooth01(0.255f, 0.268f, r) * Smooth01(0.075f, 0.080f, MathF.Abs(p.X));
        float cap = (1f - Smooth01(0.040f, 0.055f, r)) * Smooth01(0.030f, 0.045f, p.X);
        float nuts = Smooth01(0.070f, 0.075f, r) * (1f - Smooth01(0.120f, 0.125f, r)) * Smooth01(-0.050f, -0.044f, p.X);
        return MathF.Max(MathF.Max(lip * (0.75f + 0.3f * patch), MathF.Max(0.45f * cap * patch, 0.4f * nuts * patch)), Scuff(p, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), 0.2675f));
    }

    /// <summary>Mud packs into the tread grooves and the shoulder notches and collects deep in the dish round the nuts;
    /// the crown that rolls on the track stays clean.</summary>
    static float AirTyreGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (AirRubber(p.X, r))
        {
            float crown = Smooth01(0.4985f, 0.4998f, r) * Smooth01(0.8f, 0.95f, nr) * (1f - Smooth01(0.074f, 0.080f, ax));
            float groove = (1f - Smooth01(0.495f, 0.499f, r)) * Smooth01(0.486f, 0.490f, r) * (1f - Smooth01(0.074f, 0.078f, ax));
            float notch = Smooth01(0.455f, 0.465f, r) * (1f - Smooth01(0.490f, 0.496f, r)) * Smooth01(0.090f, 0.096f, ax);
            float bead = 1f - Smooth01(0.285f, 0.330f, r);
            return MathF.Max(MathF.Max(0.6f * groove, 0.25f * notch), 0.35f * bead) - 0.9f * crown;
        }
        if (p.X < -0.058f) return 0.2f * (1f - Smooth01(0.150f, 0.245f, r));           // the back plate: a little
        float dish = (1f - Smooth01(0.175f, 0.250f, r)) * (1f - Smooth01(0.030f, 0.060f, p.X));
        float hub = (1f - Smooth01(0.120f, 0.150f, r)) * (1f - Smooth01(-0.040f, -0.020f, p.X));
        return MathF.Max(0.55f * dish, 0.7f * hub);
    }

    // ---- Vanilla Celere Sahariano wheel. The band and its bolts stay as they are; the paint chips off the rim's face
    // just inside the rubber first (stones), then the hub drum's edge and cap, then the flange rings and their nuts.
    static float CelereWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4155f) return 0f;
        float patch = Patch(p);
        float rim = Smooth01(0.354f, 0.362f, r) * (1f - Smooth01(0.370f, 0.380f, r)) * Smooth01(0.062f, 0.069f, ax);   // the rim face's inner edge
        float hub = Smooth01(0.150f, 0.166f, r) * (1f - Smooth01(0.166f, 0.170f, r)) * Smooth01(0.080f, 0.094f, ax)
                  + (1f - Smooth01(0.060f, 0.068f, r)) * Smooth01(0.100f, 0.108f, p.X);
        float flange = Smooth01(0.188f, 0.194f, r) * (1f - Smooth01(0.236f, 0.242f, r)) * Smooth01(0.024f, 0.032f, ax);
        return MathF.Max(MathF.Max(rim * (0.6f + 0.3f * patch), MathF.Max(0.5f * MathF.Min(hub, 1f) * patch, 0.35f * flange * patch)), Scuff(p, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), 0.4155f));
    }

    /// <summary>Mud fills the dish between rim and hub, deepest in the corner under the rim, and packs round the
    /// flange nuts; a little settles on the rubber faces' lower half; the tread stays clean.</summary>
    static float CelereGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4155f)
        {
            float tread = Smooth01(0.497f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.096f, 0.0995f, ax) * (1f - Smooth01(0.45f, 0.49f, r));
            return 0.3f * face - 0.9f * tread;
        }
        float dish = Smooth01(0.168f, 0.185f, r) * (1f - Smooth01(0.395f, 0.414f, r)) * (1f - Smooth01(0.068f, 0.072f, ax));
        float corner = Smooth01(0.300f, 0.360f, r);
        float nuts = Smooth01(0.185f, 0.195f, r) * (1f - Smooth01(0.238f, 0.248f, r));
        return MathF.Max(dish * (0.4f + 0.3f * corner), 0.6f * nuts * (1f - Smooth01(0.045f, 0.06f, ax)));
    }

    // ---- Vanilla Chi-He wheel. Paint goes first off the rim's lips beside the rubber (stones) and the bolt heads and
    // gusset tops on the ring, then the hub flange's edge and the dust cap, then the hub bolts.
    static float ChiHeWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4525f) return 0f;
        float patch = Patch(p);
        float lips = Smooth01(0.434f, 0.444f, r) * Smooth01(0.092f, 0.098f, ax);
        float proud = Smooth01(0.046f, 0.052f, p.X) * Smooth01(0.355f, 0.361f, r) * (1f - Smooth01(0.428f, 0.432f, r));                      // bolt heads, gusset tops
        float hub = Smooth01(0.138f, 0.148f, r) * (1f - Smooth01(0.150f, 0.156f, r)) * Smooth01(0.020f, 0.028f, p.X)
                  + (1f - Smooth01(0.070f, 0.088f, r)) * Smooth01(0.096f, 0.106f, p.X);
        float bolts = Smooth01(0.104f, 0.108f, r) * (1f - Smooth01(0.136f, 0.140f, r)) * Smooth01(0.031f, 0.035f, p.X);
        return MathF.Max(MathF.Max(MathF.Max(lips, MathF.Min(proud, 1f)) * (0.65f + 0.3f * patch),
                         MathF.Max(0.5f * MathF.Min(hub, 1f) * patch, 0.35f * bolts * patch)), Scuff(p, r, 0.4525f));
    }

    /// <summary>Mud fills the bowl, deepest at its bottom round the hub flange, packs round the ring's bolts and in the
    /// corner under the rim; a little on the rubber faces' lower half; the tread stays clean.</summary>
    static float ChiHeGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4525f)
        {
            float tread = Smooth01(0.497f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.096f, 0.0995f, ax) * (1f - Smooth01(0.46f, 0.49f, r));
            return 0.3f * face - 0.9f * tread;
        }
        float bowl = Smooth01(0.150f, 0.165f, r) * (1f - Smooth01(0.343f, 0.355f, r)) * (0.45f + 0.35f * (1f - Smooth01(0.170f, 0.320f, r)));
        float ring = Smooth01(0.355f, 0.361f, r) * (1f - Smooth01(0.436f, 0.442f, r)) * (0.3f + 0.3f * Smooth01(0.405f, 0.432f, r))
                   * (1f - Smooth01(0.082f, 0.092f, ax));
        float foot = Smooth01(0.146f, 0.152f, r) * (1f - Smooth01(0.165f, 0.185f, r));
        return MathF.Max(MathF.Max(bowl, ring), 0.7f * foot);
    }

    // ---- Vanilla Covenanter wheel. Paint goes first off the crown of the rolled rim lip and the stamped steps' edges,
    // then the ten bolts, the hub cone's top edge, collar and cap, then the collar bolts.
    static float CovenanterWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        if (r > 0.4315f) return 0f;
        float patch = Patch(p);
        float lip = Smooth01(0.086f, 0.092f, p.X) * Smooth01(0.400f, 0.406f, r);
        float steps = Smooth01(0.034f, 0.040f, p.X) * Smooth01(0.344f, 0.348f, r) * (1f - Smooth01(0.356f, 0.360f, r));   // the step's top edge
        float band = Smooth01(0.224f, 0.228f, r) * (1f - Smooth01(0.284f, 0.288f, r));
        float bolts = band * (Smooth01(0.6f, 0.8f, n.X) * Smooth01(-0.016f, -0.010f, p.X) + Smooth01(0.6f, 0.8f, -n.X) * (1f - Smooth01(-0.064f, -0.058f, p.X)));
        float hub = Smooth01(0.164f, 0.168f, r) * (1f - Smooth01(0.172f, 0.178f, r)) * Smooth01(0.040f, 0.046f, p.X)
                  + Smooth01(0.066f, 0.074f, p.X) * Smooth01(0.108f, 0.114f, r) * (1f - Smooth01(0.118f, 0.122f, r))
                  + (1f - Smooth01(0.050f, 0.075f, r)) * Smooth01(0.103f, 0.107f, p.X);
        float hubBolts = Smooth01(0.090f, 0.093f, r) * (1f - Smooth01(0.112f, 0.115f, r)) * Smooth01(0.080f, 0.083f, p.X);
        return MathF.Max(MathF.Max(MathF.Max(MathF.Min(lip + 0.8f * steps, 1f), 0.8f * MathF.Min(bolts, 1f)) * (0.65f + 0.3f * patch),
                         MathF.Max(0.5f * MathF.Min(hub, 1f) * patch, 0.35f * hubBolts * patch)), Scuff(p, r, 0.4315f));
    }

    /// <summary>Mud lies over the deep flat disc, thickest in the corner at the foot of the hub cone, packs into the
    /// stamped steps' inside corners and under the rim lip, round the ten bolts; in the dimples and on the bore; the tread
    /// stays clean.</summary>
    static float CovenanterGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4315f)
        {
            float tread = Smooth01(0.497f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.096f, 0.0995f, ax) * (1f - Smooth01(0.47f, 0.49f, r));
            float dimple = (1f - Smooth01(0.090f, 0.095f, ax)) * Smooth01(0.447f, 0.452f, r) * (1f - Smooth01(0.479f, 0.484f, r));
            float bore = 1f - Smooth01(0.434f, 0.439f, r);
            return MathF.Max(MathF.Max(0.3f * face, 0.7f * dimple), 0.6f * bore) - 0.9f * tread;
        }
        float front = Smooth01(-0.2f, 0.2f, n.X * MathF.Sign(p.X) + 0.3f);
        float disc = Smooth01(0.196f, 0.204f, r) * (1f - Smooth01(0.330f, 0.338f, r)) * (0.4f + 0.45f * (1f - Smooth01(0.205f, 0.300f, r)));
        float pockets = Smooth01(0.318f, 0.326f, r) * (1f - Smooth01(0.336f, 0.342f, r)) * (1f - Smooth01(-0.020f, -0.005f, p.X))   // the step's foot
                      + Smooth01(0.386f, 0.390f, r) * (1f - Smooth01(0.396f, 0.400f, r)) * (1f - Smooth01(0.058f, 0.066f, p.X));
        float under = Smooth01(0.392f, 0.398f, r) * (1f - Smooth01(0.402f, 0.408f, r)) * Smooth01(0.060f, 0.075f, p.X);
        float cone = Smooth01(0.172f, 0.178f, r) * (1f - Smooth01(0.200f, 0.204f, r)) * (0.3f + 0.5f * (1f - Smooth01(-0.030f, 0.020f, p.X)));
        float back = (1f - front) * Smooth01(0.105f, 0.120f, r) * (1f - Smooth01(0.385f, 0.398f, r)) * 0.45f;
        return MathF.Max(MathF.Max(front * MathF.Max(disc, MathF.Min(pockets, 1f)), 0.8f * under), MathF.Max(front * cone, back));
    }

    // ---- Vanilla Italian post-war wheel (PT-76 style). Paint goes first off the rim's lips beside the tyre and the lands
    // between the flutes, then the hub flange's edge, the cap and the bolt heads.
    static float ItalianPostWarWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4515f) return 0f;
        float patch = Patch(p);
        float lips = Smooth01(0.418f, 0.424f, r) * Smooth01(0.063f, 0.066f, ax);
        float rib = p.X > 0f && r > 0.200f && r < 0.380f ? 0.55f * (1f - Smooth01(0.0005f, 0.003f, TrackExpansion.Models.Vanilla.PtDome(r) - p.X)) * Smooth01(0.30f, 0.70f, Patch(p * 1.7f)) : 0f;   // the lands between the flutes
        float hub = Smooth01(0.158f, 0.163f, r) * (1f - Smooth01(0.166f, 0.170f, r)) * Smooth01(0.100f, 0.105f, p.X)
                  + (1f - Smooth01(0.050f, 0.070f, r)) * Smooth01(0.130f, 0.133f, p.X)
                  + Smooth01(0.112f, 0.115f, p.X) * Smooth01(0.110f, 0.114f, r) * (1f - Smooth01(0.142f, 0.146f, r));
        return MathF.Max(MathF.Max(MathF.Max(lips, 0.85f * rib) * (0.65f + 0.3f * patch), 0.5f * MathF.Min(hub, 1f) * patch), Scuff(p, MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), 0.4515f));
    }

    /// <summary>Mud packs into the flutes, deepest at their hub ends and in the corner under the rim
    /// lip; round the flange's foot and its bolts; a little on the tyre's faces; the tread stays clean.</summary>
    static float ItalianPostWarGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4515f)
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.056f, 0.0595f, ax) * (1f - Smooth01(0.46f, 0.485f, r));
            return 0.3f * face - 0.9f * tread;
        }
        float lift = p.X > 0f && r > 0.175f && r < 0.405f ? TrackExpansion.Models.Vanilla.PtDome(r) - p.X : 0f;   // depth into a flute
        float valley = p.X > 0f ? Smooth01(0.170f, 0.185f, r) * (1f - Smooth01(0.400f, 0.410f, r)) * (0.35f + 0.65f * Smooth01(0.002f, 0.009f, lift))
                     * (0.4f + 0.45f * (1f - Smooth01(0.200f, 0.330f, r))) : 0f;
        float corner = Smooth01(0.390f, 0.412f, r) * (1f - Smooth01(0.420f, 0.426f, r)) * 0.7f;
        float foot = p.X > 0f ? Smooth01(0.160f, 0.168f, r) * (1f - Smooth01(0.178f, 0.190f, r)) * 0.8f : 0f;
        float back = p.X < 0f ? Smooth01(0.170f, 0.200f, r) * (1f - Smooth01(0.400f, 0.420f, r)) * 0.4f : 0f;
        float bolts = Smooth01(0.106f, 0.1085f, p.X) * (1f - Smooth01(0.111f, 0.114f, p.X)) * Smooth01(0.110f, 0.114f, r) * (1f - Smooth01(0.142f, 0.146f, r)) * 0.6f;
        return MathF.Max(MathF.Max(valley, corner), MathF.Max(MathF.Max(foot, back), bolts));
    }

    // ---- Vanilla Panther wheel. Paint goes first off the rim's faces beside the tyre, the recess's edge and the round
    // bolt heads and the hub (nuts, collar, cap, dome), then patches scuffed across the dish.
    static float PantherWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4545f) return 0f;
        float patch = Patch(p), scuff = Patch(p * 0.6f + new Vector3(3.3f));
        // The rim: its faces, the recess's edge, the round bolt heads, the cone's top bend.
        float faces = Smooth01(0.096f, 0.099f, ax) * Smooth01(0.436f, 0.442f, r);
        float recess = p.X > 0f ? Smooth01(0.090f, 0.098f, p.X) * (1f - Smooth01(0.438f, 0.444f, r)) : 0f;
        float rimBolts = Smooth01(0.078f, 0.085f, p.X) * Smooth01(0.393f, 0.397f, r) * (1f - Smooth01(0.419f, 0.423f, r));
        float lip = p.X > 0f ? Smooth01(0.385f, 0.392f, r) * (1f - Smooth01(0.396f, 0.402f, r)) * Smooth01(0.060f, 0.066f, p.X) * 0.8f : 0f;
        float rim = MathF.Max(MathF.Max(faces, recess), MathF.Max(rimBolts, lip)) * (0.65f + 0.3f * patch);
        // The dish: stones and track pins scuff the cone in broad patches, more toward the rim where it is struck; its foot
        // bend round the hub plate wears too. The back of the cone a little less.
        float onCone = r > 0.180f && r < 0.392f ? 1f : 0f;
        float dish = onCone * (p.X > 0.130f * (r - 0.390f) / 0.210f + 0.055f ? 1f : 0.7f) * (0.35f + 0.35f * Smooth01(0.220f, 0.380f, r)) * scuff;
        float coneFoot = p.X > -0.070f && p.X < -0.040f ? Smooth01(0.174f, 0.178f, r) * (1f - Smooth01(0.186f, 0.192f, r)) * 0.7f : 0f;
        // The hub: the ten nuts' heads and corners, the hub plate's rim, the collar's edge, the cap plate's edge, its bolts
        // and the dome's crown, all handled and struck.
        float nuts = Smooth01(-0.050f, -0.044f, p.X) * (1f - Smooth01(-0.030f, -0.026f, p.X)) * Smooth01(0.132f, 0.136f, r) * (1f - Smooth01(0.164f, 0.168f, r));
        float collar = Smooth01(0.112f, 0.118f, r) * (1f - Smooth01(0.121f, 0.124f, r)) * Smooth01(-0.042f, -0.036f, p.X)
                     + Smooth01(0.094f, 0.100f, r) * (1f - Smooth01(0.104f, 0.108f, r)) * Smooth01(-0.028f, -0.022f, p.X);
        float capBolts = Smooth01(-0.020f, -0.017f, p.X) * Smooth01(0.076f, 0.078f, r) * (1f - Smooth01(0.090f, 0.092f, r));
        float dome = Smooth01(-0.006f, 0.012f, p.X) * (1f - Smooth01(0.035f, 0.055f, r));
        float hubBack = p.X < -0.090f && r < 0.190f ? Smooth01(0.165f, 0.184f, r) * 0.6f + 0.25f * scuff : 0f;
        float hub = MathF.Min(MathF.Max(MathF.Max(nuts, collar), MathF.Max(capBolts, MathF.Max(dome, hubBack))), 1f) * (0.6f + 0.35f * patch);
        return MathF.Max(MathF.Max(MathF.Max(rim, hub), MathF.Max(dish, coneFoot * (0.5f + 0.4f * patch))), Scuff(p, r, 0.4545f));
    }

    /// <summary>Mud slides down the cone and packs at its foot round the hub plate and between the hub nuts; it lodges in
    /// the recess round the rim bolts; the back of the cone and the barrel; a little on the tyre's faces; the tread stays
    /// clean.</summary>
    static float PantherGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4545f)
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.080f, 0.095f, ax) * (1f - Smooth01(0.465f, 0.485f, r));
            return 0.3f * face - 0.9f * tread;
        }
        float cone = p.X > -0.070f && r > 0.175f && r < 0.395f && p.X > 0.130f * (r - 0.390f) / 0.210f + 0.060f ? 0.30f + 0.15f * Patch(p * 1.3f) : 0f;
        float foot = p.X > -0.070f && p.X < 0.0f ? Smooth01(0.118f, 0.124f, r) * (1f - Smooth01(0.215f, 0.250f, r)) * 0.85f : 0f;
        float recess = p.X > 0.060f && p.X < 0.095f ? Smooth01(0.388f, 0.394f, r) * (1f - Smooth01(0.430f, 0.435f, r)) * 0.75f : 0f;
        float back = p.X < 0.035f && n.X < 0.3f && r > 0.180f && r < 0.436f && !(p.X > -0.070f && cone > 0f) ? 0.45f : 0f;
        // The hub takes grime too: a film over the collar, cap plate and dome, packed in the groove round the dome, at the
        // collar's foot and round the cap bolts; the dome's crown stays lightest. Behind, the flat hub face.
        float hubFront = p.X > -0.062f && r < 0.130f
            ? MathF.Max(0.40f + 0.15f * Patch(p * 1.6f) - 0.20f * Smooth01(0.000f, 0.016f, p.X),
              MathF.Max(Smooth01(0.056f, 0.062f, r) * (1f - Smooth01(0.068f, 0.074f, r)) * 0.85f,
              MathF.Max(Smooth01(0.112f, 0.118f, r) * (1f - Smooth01(-0.050f, -0.040f, p.X)) * 0.85f,
                        Smooth01(0.074f, 0.078f, r) * (1f - Smooth01(0.094f, 0.098f, r)) * (1f - Smooth01(-0.016f, -0.012f, p.X)) * 0.7f)))
            : 0f;
        float hubBack = p.X < -0.090f && r < 0.190f ? 0.40f + 0.15f * Patch(p * 1.6f) + 0.3f * Smooth01(0.150f, 0.184f, r) : 0f;
        return MathF.Max(MathF.Max(MathF.Max(cone, foot), MathF.Max(recess, back)), MathF.Max(hubFront, hubBack));
    }

    // ---- Vanilla spoked wheel. Paint goes first off the rim flanges beside the tyre, the window edges of the spokes and
    // the hub flange's edge, the bolts and the cap's crown; the rest scuffs.
    static float SpokedWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.3805f && ax < 0.0945f) return 0f;
        if (r > 0.393f) return 0f;
        float patch = Patch(p);
        float flanges = Smooth01(0.096f, 0.0995f, ax) * Smooth01(0.372f, 0.384f, r);
        float tops = Smooth01(0.388f, 0.391f, r);
        float disc = r > 0.150f && r < 0.336f ? 1f : 0f;
        float df = TrackExpansion.Models.Vanilla.SpokeFront(r);
        float walls = disc * (1f - Smooth01(0.45f, 0.7f, MathF.Abs(n.X))) * (Smooth01(df - 0.010f, df - 0.002f, p.X) + (1f - Smooth01(df - 0.038f, df - 0.030f, p.X)));
        // The hub: the ten bolts' heads, the drum's front edge, the cap's crown.
        float hub = Smooth01(0.020f, 0.026f, p.X) * Smooth01(0.101f, 0.104f, r) * (1f - Smooth01(0.138f, 0.141f, r))
                  + Smooth01(0.082f, 0.088f, r) * (1f - Smooth01(0.089f, 0.092f, r)) * Smooth01(0.060f, 0.066f, p.X)
                  + Smooth01(0.088f, 0.095f, p.X) * (1f - Smooth01(0.025f, 0.045f, r));
        // The curved step's lip on the web.
        float sx = TrackExpansion.Models.Vanilla.SpokeFront(0.335f) + TrackExpansion.Models.Vanilla.StepX;
        float step = Smooth01(0.341f, 0.346f, r) * (1f - Smooth01(0.352f, 0.356f, r)) * Smooth01(sx - 0.010f, sx - 0.003f, p.X) * (1f - Smooth01(sx + 0.002f, sx + 0.006f, p.X));
        float edges = MathF.Max(MathF.Max(MathF.Max(flanges, tops), 0.8f * MathF.Min(walls, 1f)), 0.75f * step) * (0.65f + 0.3f * patch);
        return MathF.Max(MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch)), Scuff(p, r, 0.380f));
    }

    /// <summary>Mud packs where the spokes meet the web and in the corner under the band; it lies on the deep disc and
    /// round the hub drum's foot, round the hub bolts and the cap's foot; on the back of the disc; a little on the tyre's
    /// faces; the tread stays clean.</summary>
    static float SpokedGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if ((r > 0.3805f && ax < 0.0945f) || r > 0.393f)
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.090f, 0.0985f, ax) * (1f - Smooth01(0.430f, 0.475f, r));
            return 0.3f * face - 0.9f * tread;
        }
        float df = TrackExpansion.Models.Vanilla.SpokeFront(r);
        bool front = p.X > df - 0.020f;
        float disc = front && r > 0.150f && r < 0.366f ? 0.40f + 0.15f * Patch(p * 1.3f) : 0f;
        float web = front ? Smooth01(0.290f, 0.330f, r) * (1f - Smooth01(0.360f, 0.366f, r)) * 0.85f : 0f;
        float under = Smooth01(0.355f, 0.362f, r) * (1f - Smooth01(0.367f, 0.372f, r)) * 0.8f;
        float foot = front && p.X < 0.060f ? Smooth01(0.150f, 0.152f, r) * (1f - Smooth01(0.175f, 0.205f, r)) * 0.6f : 0f;
        float drum = p.X > 0.010f && r < 0.090f ? 0.35f + 0.15f * Patch(p * 1.6f) - 0.2f * Smooth01(0.088f, 0.096f, p.X) : 0f;
        float ring = front && r > 0.088f && r < 0.152f ? Smooth01(0.088f, 0.094f, r) * (1f - Smooth01(0.010f, 0.024f, p.X)) * 0.8f
                     + 0.6f * Smooth01(0.100f, 0.104f, r) * (1f - Smooth01(0.138f, 0.142f, r)) * Smooth01(0.010f, 0.012f, p.X) * (1f - Smooth01(0.026f, 0.030f, p.X)) : 0f;
        float hubBack = !front && r < 0.152f ? 0.40f + 0.15f * Patch(p * 1.6f) + 0.2f * Smooth01(0.080f, 0.092f, r) : 0f;
        float back = !front ? 0.40f + 0.1f * Patch(p * 1.3f) : 0f;
        return MathF.Max(MathF.Max(MathF.Max(disc, web), MathF.Max(under, foot)), MathF.Max(MathF.Max(drum, MathF.Min(ring, 1f)), MathF.Max(hubBack, back)));
    }

    // ---- Vanilla nine-spoke wheel (Idler00), all steel. The painted tyre's tread wears bare at once; paint goes next off
    // the tyre faces' outer corners and the front lip, the rim face's edge, the spokes' front edges, and on the hub the
    // bolt heads, the chamfer, the boss and the cap.
    static float NineSpokeWear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        float patch = Patch(p);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float face = Smooth01(0.465f, 0.471f, r) * Smooth01(0.090f, 0.097f, ax) * (1f - tread);
        float corner = Smooth01(0.486f, 0.497f, r);
        float down = (0.28f + 0.38f * Smooth01(0.472f, 0.494f, r)) * Patch(p * 1.3f + new Vector3(1.7f));
        float lip = p.X > 0f ? Smooth01(0.463f, 0.468f, r) * (1f - Smooth01(0.473f, 0.479f, r)) * Smooth01(0.080f, 0.090f, p.X) : 0f;
        float tyre = MathF.Max(face * MathF.Max(corner * (0.85f + 0.25f * patch), down), 0.7f * lip * patch);
        float rimEdge = Smooth01(0.068f, 0.075f, p.X) * Smooth01(0.430f, 0.435f, r) * (1f - Smooth01(0.440f, 0.448f, r));
        float disc = r > 0.150f && r < 0.394f ? 1f : 0f;
        float df = TrackExpansion.Models.Vanilla.NineSpokeFront(r);
        float walls = disc * (1f - Smooth01(0.45f, 0.7f, MathF.Abs(n.X))) * (Smooth01(df - 0.012f, df - 0.002f, p.X) + (1f - Smooth01(df - 0.050f, df - 0.040f, p.X)));
        float hub = Smooth01(0.044f, 0.052f, p.X) * Smooth01(0.064f, 0.068f, r) * (1f - Smooth01(0.108f, 0.112f, r))       // bolt heads
                  + Smooth01(0.030f, 0.037f, p.X) * Smooth01(0.115f, 0.120f, r) * (1f - Smooth01(0.126f, 0.132f, r))      // chamfer edge
                  + Smooth01(0.072f, 0.077f, p.X) * Smooth01(0.040f, 0.048f, r) * (1f - Smooth01(0.050f, 0.053f, r))      // boss edge
                  + Smooth01(0.093f, 0.098f, p.X) * (1f - Smooth01(0.033f, 0.036f, r));                                   // the cap
        float edges = MathF.Max(MathF.Max(tyre, 0.8f * rimEdge * (0.65f + 0.3f * patch)), 0.8f * MathF.Min(walls, 1f) * (0.65f + 0.3f * patch));
        return MathF.Max(MathF.Max(tread * (1.15f + 0.2f * patch), MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch))), Scuff(p, r, 0.468f));
    }

    /// <summary>Mud packs in the rim's channel in front of the spokes and under the band, lies on the deep spokes thickest
    /// toward the hub, round the hub's chamfer foot, the bolts and the boss, and on the back; the tread stays clean.</summary>
    static float NineSpokeGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.468f)
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.092f, 0.098f, ax) * (1f - Smooth01(0.476f, 0.492f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        float df = TrackExpansion.Models.Vanilla.NineSpokeFront(MathF.Min(r, 0.393f));
        bool front = p.X > df - 0.026f;
        float channel = front && r > 0.389f && p.X < 0.078f ? (0.55f + 0.25f * (1f - Smooth01(-0.030f, 0.070f, p.X))) * (0.85f + 0.15f * Patch(p * 1.4f)) : 0f;
        float under = Smooth01(0.422f, 0.429f, r) * (1f - Smooth01(0.434f, 0.440f, r)) * (1f - Smooth01(0.060f, 0.074f, p.X)) * 0.85f;
        float spokes = front && r > 0.150f && r <= 0.389f ? 0.40f + 0.15f * Patch(p * 1.3f) + 0.25f * (1f - Smooth01(0.152f, 0.200f, r)) : 0f;
        float hub = front && r < 0.152f ? 0.30f + 0.1f * Patch(p * 1.6f)
                    + 0.45f * Smooth01(0.112f, 0.118f, r) * (1f - Smooth01(0.040f, 0.050f, p.X))                                      // chamfer foot
                    + 0.45f * Smooth01(0.064f, 0.068f, r) * (1f - Smooth01(0.108f, 0.112f, r)) * (1f - Smooth01(0.046f, 0.052f, p.X)) // round the bolts
                    + 0.40f * Smooth01(0.050f, 0.052f, r) * (1f - Smooth01(0.056f, 0.062f, r)) * (1f - Smooth01(0.044f, 0.050f, p.X)) // boss foot
                    - 0.25f * Smooth01(0.090f, 0.097f, p.X) : 0f;
        float back = !front ? 0.40f + 0.1f * Patch(p * 1.3f) + 0.15f * (1f - Smooth01(0.140f, 0.152f, r)) : 0f;
        return MathF.Max(MathF.Max(MathF.Max(channel, under), spokes), MathF.Max(MathF.Min(hub, 1f), back));
    }

    // ---- Vanilla T-34 wheel (Roadwheel02). The rubber stays as is. Paint goes first off the rim lip's face and edge,
    // the ribs' crowns, the hole edges on the front face, the collar's edge and the cap's crown; the back boss's edge.
    static bool T34Rubber(float x, float r) => r > 0.4325f || (r > 0.4115f && x > 0.0925f);
    static float T34Wear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        if (T34Rubber(p.X, r)) return 0f;
        float patch = Patch(p);
        float df = TrackExpansion.Models.Vanilla.T34Front(MathF.Min(r, 0.392f));
        float lip = Smooth01(0.086f, 0.093f, p.X) * Smooth01(0.393f, 0.398f, r)
                  + Smooth01(0.030f, 0.036f, p.X) * (1f - Smooth01(0.044f, 0.052f, p.X)) * Smooth01(0.398f, 0.403f, r) * 0.85f;   // the step's edge
        float ribs = r > 0.128f && r < 0.386f ? Smooth01(df + 0.020f, df + 0.032f, p.X) : 0f;
        float holes = r > 0.15f && r < 0.392f ? (1f - Smooth01(0.45f, 0.7f, MathF.Abs(n.X))) * Smooth01(df - 0.006f, df - 0.001f, p.X) * (1f - Smooth01(df + 0.003f, df + 0.008f, p.X)) : 0f;
        float hub = Smooth01(-0.012f, -0.007f, p.X) * Smooth01(0.112f, 0.118f, r) * (1f - Smooth01(0.124f, 0.128f, r))  // collar edge
                  + Smooth01(0.098f, 0.104f, p.X) * (1f - Smooth01(0.030f, 0.045f, r))                                  // cap crown
                  + Smooth01(0.050f, 0.054f, p.X) * Smooth01(0.074f, 0.080f, r) * (1f - Smooth01(0.106f, 0.111f, r)) * 0.6f // drum edge
                  + (1f - Smooth01(-0.106f, -0.101f, p.X)) * Smooth01(0.100f, 0.106f, r) * 0.7f;                        // back boss edge
        float edges = MathF.Max(MathF.Max(lip, 0.8f * ribs), 0.7f * MathF.Min(holes, 1f)) * (0.65f + 0.3f * patch);
        return MathF.Max(MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch)), Scuff(p, r, 0.392f));
    }

    /// <summary>Mud packs in the corner where the disc meets the rim and along the ribs' feet, lies over the front of the
    /// disc thickest toward the collar, round the collar's foot and the drum, and over the back; the tyre's tread stays
    /// clean, its faces take a little.</summary>
    static float T34Grime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        if (T34Rubber(p.X, r))
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.088f, 0.096f, MathF.Abs(p.X)) * (1f - Smooth01(0.455f, 0.480f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        float df = TrackExpansion.Models.Vanilla.T34Front(MathF.Min(r, 0.392f));
        bool front = p.X > df - 0.010f;
        float corner = front ? Smooth01(0.360f, 0.388f, r) * (1f - Smooth01(-0.010f, 0.040f, p.X)) * 0.85f : 0f;
        float disc = front && r > 0.12f && r < 0.392f ? 0.40f + 0.12f * Patch(p * 1.3f) + 0.2f * (1f - Smooth01(0.130f, 0.220f, r)) : 0f;
        float feet = front && r > 0.12f && r < 0.392f ? 0.25f * (1f - Smooth01(df + 0.004f, df + 0.014f, p.X)) : 0f;
        float hub = front && r <= 0.12f ? 0.30f + 0.1f * Patch(p * 1.6f) + 0.35f * (1f - Smooth01(-0.070f, -0.050f, p.X))
                    + 0.30f * Smooth01(0.104f, 0.110f, r) * (1f - Smooth01(-0.006f, 0.004f, p.X)) - 0.25f * Smooth01(0.090f, 0.104f, p.X) : 0f;
        float back = !front ? 0.40f + 0.1f * Patch(p * 1.3f) + 0.15f * Smooth01(0.380f, 0.392f, r) : 0f;
        return MathF.Max(MathF.Max(corner, MathF.Min(disc + feet, 1f)), MathF.Max(MathF.Min(hub, 1f), back));
    }

    // ---- T-34 steel wheel (Stalingrad type), all steel. The tread wears bare at once; then the tyre's corners and the
    // front face's inner edge, the rib crowns, the collars' tops, the hub plate's edge and bolts, the nuts and the dome.
    static float T34SteelWear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        float patch = Patch(p);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float face = Smooth01(0.468f, 0.474f, r) * Smooth01(0.090f, 0.097f, ax) * (1f - tread);
        float corner = Smooth01(0.486f, 0.497f, r);
        float down = (0.28f + 0.38f * Smooth01(0.474f, 0.494f, r)) * Patch(p * 1.3f + new Vector3(1.7f));
        float inner = Smooth01(0.466f, 0.469f, r) * (1f - Smooth01(0.473f, 0.478f, r)) * Smooth01(0.090f, 0.097f, p.X);   // the front face's inner edge
        
        float tyre = MathF.Max(face * MathF.Max(corner * (0.85f + 0.25f * patch), down), 0.8f * inner * patch);
        bool disc = r > 0.172f && r < 0.467f;
        float crowns = disc ? Smooth01(-0.028f, -0.012f, p.X) * Smooth01(0.6f, 0.9f, n.X) : 0f;          // rib crowns and collar tops
        float hub = Smooth01(0.004f, 0.010f, p.X) * Smooth01(0.165f, 0.172f, r) * (1f - Smooth01(0.176f, 0.180f, r))   // plate edge
                  + Smooth01(0.012f, 0.018f, p.X) * Smooth01(0.144f, 0.148f, r) * (1f - Smooth01(0.166f, 0.170f, r))   // plate bolts
                  + Smooth01(0.034f, 0.040f, p.X) * Smooth01(0.082f, 0.086f, r) * (1f - Smooth01(0.106f, 0.110f, r))   // boss nuts
                  + Smooth01(0.090f, 0.100f, p.X) * (1f - Smooth01(0.040f, 0.060f, r));                                // dome crown
        float edges = MathF.Max(tyre, 0.8f * MathF.Min(crowns, 1f) * (0.6f + 0.35f * patch));
        return MathF.Max(MathF.Max(tread * (1.15f + 0.2f * patch), MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch))), Scuff(p, r, 0.475f));
    }

    /// <summary>Mud packs on the deep disc between the ribs and collars, thickest in the corner at the rim and at the hub
    /// plate's foot, inside the collars, round the plate bolts and the boss; over the back; the tread stays clean.</summary>
    static float T34SteelGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (r > 0.4665f)
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.090f, 0.097f, ax) * (1f - Smooth01(0.478f, 0.494f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        bool front = p.X > -0.050f;
        float disc = front && r > 0.17f ? 0.45f + 0.15f * Patch(p * 1.3f) + 0.35f * (1f - Smooth01(-0.036f, -0.010f, p.X)) * (Smooth01(0.436f, 0.464f, r) + (1f - Smooth01(0.178f, 0.200f, r))) : 0f;
        float lowDisc = front && r > 0.17f ? 0.2f * (1f - Smooth01(-0.038f, -0.026f, p.X)) : 0f;
        float hub = front && r <= 0.17f ? 0.30f + 0.1f * Patch(p * 1.6f)
                    + 0.35f * Smooth01(0.144f, 0.148f, r) * (1f - Smooth01(0.166f, 0.170f, r)) * (1f - Smooth01(0.012f, 0.016f, p.X))
                    + 0.35f * Smooth01(0.106f, 0.112f, r) * (1f - Smooth01(0.012f, 0.020f, p.X))
                    + 0.30f * Smooth01(0.080f, 0.084f, r) * (1f - Smooth01(0.106f, 0.110f, r)) * (1f - Smooth01(0.032f, 0.036f, p.X))
                    - 0.25f * Smooth01(0.085f, 0.100f, p.X) : 0f;
        float back = !front ? 0.40f + 0.1f * Patch(p * 1.3f) + 0.15f * Smooth01(0.446f, 0.466f, r) : 0f;
        return MathF.Max(MathF.Min(disc + lowDisc, 1f), MathF.Max(MathF.Min(hub, 1f), back));
    }

    // ---- Vanilla road wheel 2 (Roadwheel01, the Tiger II steel-tyred wheel). The contact face rolls bare at once; the tyre
    // band's faces chip from their outer corners; paint goes off the disc's rolled edge, the plates and bolt heads, the
    // roll's crest, the hub bolts, the groove's lip, the cap's shoulder, ring, bolts and grease plug.
    static float Wheel2Wear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X), patch = Patch(p);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float band = Smooth01(0.476f, 0.482f, r) * Smooth01(0.074f, 0.080f, ax) * (1f - tread);
        float bandWear = band * MathF.Max(Smooth01(0.488f, 0.498f, r) * (0.85f + 0.25f * patch), (0.25f + 0.35f * Smooth01(0.482f, 0.495f, r)) * Patch(p * 1.3f + new Vector3(1.7f)));
        bool front = p.X > 0.010f;
        float edge = front ? Smooth01(0.068f, 0.073f, p.X) * Smooth01(0.410f, 0.418f, r) * (1f - Smooth01(0.438f, 0.446f, r)) : 0f;   // the bead's crest
        float steps = front ? Smooth01(0.074f, 0.077f, p.X) * Smooth01(0.278f, 0.286f, r) * (1f - Smooth01(0.306f, 0.314f, r)) : 0f;  // the roll's crest
        float heads = front ? Smooth01(0.0655f, 0.069f, p.X) * Smooth01(0.338f, 0.343f, r) * (1f - Smooth01(0.393f, 0.398f, r))    // plates and bolts
                    + Smooth01(0.068f, 0.071f, p.X) * Smooth01(0.199f, 0.203f, r) * (1f - Smooth01(0.241f, 0.245f, r))            // hub bolts
                    + Smooth01(0.059f, 0.0615f, p.X) * Smooth01(0.170f, 0.174f, r) * (1f - Smooth01(0.178f, 0.182f, r))           // the groove's lip
                    + Smooth01(0.0725f, 0.0745f, p.X) * Smooth01(0.090f, 0.096f, r) * (1f - Smooth01(0.106f, 0.112f, r))         // the cap's shoulder
                    + Smooth01(0.067f, 0.070f, p.X) * Smooth01(0.126f, 0.129f, r) * (1f - Smooth01(0.145f, 0.148f, r))            // cap bolts
                    + Smooth01(0.0745f, 0.0755f, p.X) * Smooth01(0.057f, 0.060f, r) * (1f - Smooth01(0.072f, 0.076f, r))          // stamped ring edges
                    + Smooth01(0.0775f, 0.079f, p.X) * (1f - Smooth01(0.013f, 0.018f, r)) : 0f;                                    // grease plug
        float edges = MathF.Max(0.85f * edge, 0.7f * MathF.Min(steps, 1f)) * (0.6f + 0.35f * patch);
        return MathF.Max(MathF.Max(tread * (1.15f + 0.2f * patch), MathF.Max(bandWear, edges)), MathF.Max(0.6f * MathF.Min(heads, 1f) * (0.6f + 0.4f * patch), Scuff(p, r, 0.479f)));
    }

    /// <summary>Mud packs in the gap between the plate's bead and the tyre band, at the roll's feet, round the hub
    /// bolts, in the groove and at the cap's foot, and over the back; the contact face stays clean.</summary>
    static float Wheel2Grime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float body = 0.36f + 0.12f * Patch(p * 1.3f);
        bool front = p.X > 0.010f;
        float under = 0.30f * Smooth01(0.446f, 0.456f, r) * (1f - Smooth01(0.4785f, 0.481f, r)) + (front ? 0.25f * Smooth01(0.396f, 0.400f, r) * (1f - Smooth01(0.406f, 0.414f, r)) : 0f);
        float feet = front ? 0.20f * Smooth01(0.326f, 0.334f, r) * (1f - Smooth01(0.338f, 0.346f, r)) * (1f - Smooth01(0.066f, 0.070f, p.X)) : 0f;   // the roll's outer foot
        float band = front ? 0.18f * Smooth01(0.180f, 0.190f, r) * (1f - Smooth01(0.250f, 0.262f, r)) * (1f - Smooth01(0.066f, 0.070f, p.X))          // round the hub bolts
                           + 0.20f * Smooth01(0.250f, 0.256f, r) * (1f - Smooth01(0.262f, 0.270f, r)) * (1f - Smooth01(0.066f, 0.070f, p.X)) : 0f;  // the roll's inner foot
        float hub = front ? 0.30f * Smooth01(0.156f, 0.162f, r) * (1f - Smooth01(0.174f, 0.180f, r)) * (1f - Smooth01(0.060f, 0.0625f, p.X))      // the groove
                          + 0.22f * Smooth01(0.106f, 0.116f, r) * (1f - Smooth01(0.156f, 0.160f, r)) * (1f - Smooth01(0.065f, 0.069f, p.X))      // the cap flange, round its bolts
                          + 0.15f * Smooth01(0.062f, 0.064f, r) * (1f - Smooth01(0.068f, 0.071f, r)) : 0f;                                       // in the stamped ring
        float crown = front ? -0.25f * Smooth01(0.070f, 0.078f, p.X) : 0f;
        float back = p.X < 0f ? 0.08f : 0f;
        return Math.Clamp(body + under + feet + band + hub + crown + back - 0.9f * tread, 0f, 1f);
    }

    // ---- Vanilla road wheel 3 (ReturnRoller00, a return roller). The steel tyre is unpainted (its maps) and wears
    // brightest on the contact face; paint goes off the dish's floor edge, the hub plate's edge, the nuts, the boss's edge
    // and the axle nut.
    static float Wheel3Wear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float patch = Patch(p);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float ring = Smooth01(0.433f, 0.437f, r) * MathF.Max(Smooth01(0.076f, 0.0795f, MathF.Abs(p.X)), Smooth01(0.440f, 0.446f, r));
        bool front = p.X > -0.020f;
        float edges = front ? Smooth01(0.286f, 0.292f, r) * (1f - Smooth01(0.297f, 0.302f, r)) * Smooth01(0.000f, 0.006f, p.X)          // plate edge
                    + Smooth01(0.118f, 0.122f, r) * (1f - Smooth01(0.128f, 0.132f, r)) * Smooth01(0.042f, 0.048f, p.X) : 0f;               // boss edge
        float heads = front ? Smooth01(0.030f, 0.036f, p.X) * Smooth01(0.170f, 0.175f, r) * (1f - Smooth01(0.241f, 0.246f, r))
                    + Smooth01(0.068f, 0.074f, p.X) * (1f - Smooth01(0.050f, 0.058f, r)) : 0f;
        float paint = MathF.Max(0.7f * MathF.Min(edges, 1f), 0.6f * MathF.Min(heads, 1f)) * (0.6f + 0.4f * patch);
        return MathF.Max(MathF.Max(ring * (0.9f + 0.2f * patch), tread * 1.2f), MathF.Max(paint, Scuff(p, r, 0.435f)));
    }

    /// <summary>Mud packs into the deep dish against the tyre's inner wall, round the nuts and the plate's foot, and over
    /// the back; the contact face stays clean.</summary>
    static float Wheel3Grime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float tread = Smooth01(0.4975f, 0.4995f, r) * Smooth01(0.5f, 0.8f, nr);
        float body = 0.36f + 0.12f * Patch(p * 1.3f);
        bool front = p.X > -0.020f;
        float dish = front ? 0.35f * Smooth01(0.380f, 0.425f, r) * (1f - Smooth01(0.436f, 0.440f, r)) * (1f - Smooth01(0.010f, 0.040f, p.X)) : 0f;
        float foot = front ? 0.22f * Smooth01(0.298f, 0.302f, r) * (1f - Smooth01(0.312f, 0.325f, r)) : 0f;
        float nuts = front ? 0.18f * Smooth01(0.130f, 0.140f, r) * (1f - Smooth01(0.280f, 0.290f, r)) * (1f - Smooth01(0.010f, 0.016f, p.X)) : 0f;
        float back = p.X < -0.060f ? 0.08f : 0f;
        return Math.Clamp(body + dish + foot + nuts + back - 0.9f * tread, 0f, 1f);
    }

    // ---- Vanilla Comet sprocket (Sprocket01). The track rubs the teeth bare: tips, flanks and gap floors first, fading
    // into the plate faces; paint goes off the rivets, the plate bore edges, the hole edges, the hub bolts, the bearing
    // ring and the plug.
    static float CometWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float teeth = 0f;
        if (ax > 0.073f && r > 0.40f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.CometOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            float f = Math.Clamp(1f - d / 0.035f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float rivets = Smooth01(0.0945f, 0.097f, ax) * Smooth01(0.348f, 0.352f, r) * (1f - Smooth01(0.368f, 0.372f, r));
        float bore = Smooth01(0.086f, 0.090f, ax) * Smooth01(0.330f, 0.334f, r) * (1f - Smooth01(0.338f, 0.343f, r));
        float bolts = Smooth01(0.030f, 0.036f, ax) * Smooth01(0.150f, 0.154f, r) * (1f - Smooth01(0.186f, 0.190f, r));
        float hub = p.X > 0f ? Smooth01(0.038f, 0.040f, p.X) * Smooth01(0.126f, 0.130f, r) * (1f - Smooth01(0.136f, 0.140f, r))       // barrel edge
                             + Smooth01(0.051f, 0.054f, p.X) * Smooth01(0.086f, 0.090f, r) * (1f - Smooth01(0.104f, 0.108f, r))   // cap bolts
                             + Smooth01(0.064f, 0.067f, p.X) * Smooth01(0.062f, 0.066f, r) * (1f - Smooth01(0.076f, 0.080f, r))   // cap shoulder
                             + Smooth01(0.0665f, 0.0675f, p.X) * Smooth01(0.033f, 0.035f, r) * (1f - Smooth01(0.047f, 0.050f, r)) // stamped ring edges
                             + Smooth01(0.076f, 0.078f, p.X) * (1f - Smooth01(0.008f, 0.012f, r)) : 0f;                           // nipple
        float paint = MathF.Max(0.6f * MathF.Min(rivets + bolts + hub, 1f), 0.7f * bore) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.44f)));
    }

    /// <summary>Mud packs into the gap floors and between the plates, down the cones to the hub, round the hub bolts;
    /// the teeth's working faces stay clean.</summary>
    static float CometGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X);
        float body = 0.36f + 0.12f * Patch(p * 1.3f);
        float between = ax < 0.076f && r > 0.30f ? 0.25f : 0f;
        float cone = 0.20f * (1f - Smooth01(0.230f, 0.260f, r)) * Smooth01(0.200f, 0.214f, r);
        float bolts = 0.15f * Smooth01(0.140f, 0.146f, r) * (1f - Smooth01(0.192f, 0.200f, r)) * (1f - Smooth01(0.030f, 0.036f, ax))
                    + 0.20f * Smooth01(0.110f, 0.114f, r) * (1f - Smooth01(0.134f, 0.140f, r)) * (1f - Smooth01(0.039f, 0.041f, ax))   // the barrel's groove
                    + 0.20f * Smooth01(0.078f, 0.082f, r) * (1f - Smooth01(0.106f, 0.110f, r)) * (1f - Smooth01(0.047f, 0.050f, ax))   // round the cap bolts
                    + 0.12f * Smooth01(0.036f, 0.038f, r) * (1f - Smooth01(0.044f, 0.046f, r));                                       // in the stamped ring
        float clean = 0f;
        if (ax > 0.073f && r > 0.40f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.CometOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.020f, 0f, 1f);
        }
        float floors = ax > 0.073f && r > 0.40f && r < 0.445f ? 0.25f : 0f;
        return Math.Clamp(body + between + cone + bolts + floors - clean, 0f, 1f);
    }

    // ---- Vanilla smooth drive wheel (smoothDriveWheel), built as a T-34 drive wheel and stretched; worked out at real
    // size. The track runs on the tyres' treads: bare steel there and over their corners; the rollers polished bare
    // where the horns drive them, the tyres' inner faces rubbed by the horns. Paint goes off the roller nuts and
    // bosses, the hub bolts, the flange, the cap and the bearing boss.
    static float SmoothDriveWear(Vector3 q, Vector3 n)
    {
        var p = TrackExpansion.Models.Vanilla.T34dUnstretch(q);
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p), ax = MathF.Abs(p.X);
        float tread = Smooth01(0.318f, 0.329f, r) * (0.92f + 0.12f * patch);
        float rollers = ax < 0.053f && r > 0.20f && r < 0.32f && n.X * n.X < 0.5f ? 0.85f * (0.85f + 0.15f * patch) : 0f;
        float horns = ax < 0.057f && r > 0.29f ? Smooth01(0.29f, 0.32f, r) * 0.6f * (0.7f + 0.3f * patch) : 0f;
        float nuts = Smooth01(0.096f, 0.108f, ax) * Smooth01(0.215f, 0.222f, r) * (1f - Smooth01(0.302f, 0.309f, r))     // roller caps
                   + Smooth01(0.0865f, 0.0885f, ax) * Smooth01(0.140f, 0.15f, r) * (1f - Smooth01(0.262f, 0.272f, r));  // hole collar lips
        float hub = p.X > 0f ? Smooth01(0.114f, 0.119f, p.X) * Smooth01(0.082f, 0.086f, r) * (1f - Smooth01(0.122f, 0.126f, r))   // flange nuts
                             + Smooth01(0.099f, 0.1015f, p.X) * Smooth01(0.120f, 0.126f, r) * (1f - Smooth01(0.128f, 0.132f, r)) // flange edge
                             + Smooth01(0.140f, 0.150f, p.X)                                                                          // cap tip
                           : Smooth01(0.108f, 0.112f, -p.X) * Smooth01(0.050f, 0.060f, r) * (1f - Smooth01(0.115f, 0.12f, r));
        float paint = 0.6f * MathF.Min(nuts + hub, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(tread, MathF.Max(MathF.Max(rollers, horns), MathF.Max(paint, Scuff(p, r, 0.28f))));
    }

    /// <summary>Mud packs between the halves (the hub drum, round the rollers' ends), in the dishes and the lightening
    /// holes, round the hub; the treads and the rollers' working faces stay clean.</summary>
    static float SmoothDriveGrime(Vector3 q, Vector3 n)
    {
        var p = TrackExpansion.Models.Vanilla.T34dUnstretch(q);
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float between = ax < 0.056f ? 0.30f * (1f - Smooth01(0.22f, 0.30f, r)) : 0f;
        float dish = ax > 0.070f && ax < 0.100f && r > 0.12f && r < 0.30f ? 0.20f * Smooth01(0.24f, 0.29f, r) + 0.1f : 0f;
        float clean = 0.5f * Smooth01(0.316f, 0.328f, r) + (ax < 0.053f && r > 0.20f && n.X * n.X < 0.5f ? 0.35f : 0f);
        return Math.Clamp(body + between + dish - clean, 0f, 1f);
    }

    // ---- Vanilla BT link (btTrackHorn / btTrackBlank; game frame, 1.04 wide). Bare steel: the road wheels polish the
    // running face either side of the horn; the sprocket rollers the horn's front and back flanks; the ground the edge
    // bars' crowns and the bosses' tops; the hinges the knuckles' ends.
    static float BtWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.4f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.015f, p.Y)) * Smooth01(0.06f, 0.11f, ax) * (1f - Smooth01(0.42f, 0.50f, ax));
        float horn = Smooth01(0.02f, 0.05f, -p.Y) * (1f - Smooth01(0.05f, 0.07f, ax)) * (Smooth01(0.3f, 0.9f, MathF.Abs(n.Z)) + 0.7f * Smooth01(0.26f, 0.29f, -p.Y) + 0.4f * Smooth01(0.4f, 0.9f, MathF.Abs(n.X)));
        float crown = Smooth01(0.130f, 0.148f, p.Y) * Smooth01(0.4f, 0.9f, n.Y) + 0.7f * Smooth01(0.088f, 0.099f, p.Y) * (1f - Smooth01(0.11f, 0.12f, p.Y)) * Smooth01(0.6f, 0.95f, n.Y);
        float kd = MathF.Min(MathF.Abs(MathF.Abs(p.Z) - 0.35f), 1f);
        float hinge = (1f - Smooth01(0.06f, 0.09f, MathF.Sqrt(MathF.Pow(p.Y - 0.075f, 2) + kd * kd))) * Smooth01(0.5f, 0.95f, MathF.Abs(n.X)) * 0.5f;
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.6f * run + 0.8f * MathF.Min(horn, 1f) + 0.85f * crown + hinge);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud in the cored recesses, against the edge bars' inner
    /// faces, round the bosses, in the window and round the hinges; under the plate at the horn's roots.</summary>
    static float BtGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), az = MathF.Abs(p.Z);
        float wob = Patch(p * 0.6f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.3f + new Vector3(7.3f)) - 0.5f;
        // The ground face between the bars, deepest in the recesses and against the bars.
        float face = (1f - Smooth01(0.080f + 0.012f * wob, 0.120f + 0.012f * wob2, p.Y)) * Smooth01(0.03f, 0.06f, p.Y) * (1f - Smooth01(0.23f, 0.29f, az));
        float recess = 0f;
        foreach (float cx in new[] { 0.150f, 0.430f })
        {
            float d = MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(ax - cx) - 0.05f, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Z + 0.02f) - 0.11f, 0f), 2));
            recess = MathF.Max(recess, 1f - Smooth01(0.0f, 0.04f + 0.02f * wob, d));
        }
        float barFoot = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob2, MathF.Max(0.215f - az, 0f) + MathF.Max(az - 0.235f, 0f))) * (1f - Smooth01(0.09f, 0.13f, p.Y)) * Smooth01(0.03f, 0.06f, p.Y);
        float boss = 1f - Smooth01(0.04f, 0.08f + 0.02f * wob, MathF.Sqrt(MathF.Pow(ax - 0.30f, 2) + p.Z * p.Z));
        float window = (1f - Smooth01(0.08f, 0.13f + 0.02f * wob, ax)) * (1f - Smooth01(0.14f, 0.20f, az)) * Smooth01(-0.01f, 0.02f, p.Y);
        float hinge = 0f;
        foreach (float z in new[] { 0.35f, -0.35f })
        {
            float dy = p.Y - 0.075f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.06f + 0.02f * wob, 0.12f + 0.02f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float roots = (1f - Smooth01(0.0f, 0.06f + 0.02f * wob, MathF.Max(ax - 0.046f, 0f) + MathF.Max(-p.Y, 0f) * 0.6f)) * (1f - Smooth01(0.0f, 0.05f, p.Y)) * (1f - Smooth01(0.22f, 0.26f, az));
        float pocket = (1f - Smooth01(0.0f, 0.03f, MathF.Abs(ax - 0.040f))) * (1f - Smooth01(0.08f, 0.12f, MathF.Abs(p.Y + 0.15f))) * (1f - Smooth01(0.10f, 0.13f, az));
        float film = 0.2f * Smooth01(0.02f, 0.08f, p.Y) * (0.6f + 0.8f * Patch(p * 0.9f));
        float packed = MathF.Max(MathF.Max(0.35f * face, 0.6f * recess), MathF.Max(MathF.Max(0.5f * barFoot, 0.35f * boss), MathF.Max(MathF.Max(0.5f * window, 0.45f * hinge), MathF.Max(0.4f * roots, 0.45f * pocket))));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 1.9f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y)) * Smooth01(0.06f, 0.11f, ax);
        float crown = Smooth01(0.120f, 0.148f, p.Y) + 0.7f * Smooth01(0.09f, 0.1f, p.Y) * Smooth01(0.7f, 0.95f, n.Y) * (1f - Smooth01(0.06f, 0.08f, MathF.Sqrt(MathF.Pow(ax - 0.3f, 2) + p.Z * p.Z)));
        float flank = Smooth01(0.04f, 0.10f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.Z)) * (1f - pocket);
        float contact = MathF.Max(run, MathF.Max(MathF.Min(crown, 1f), flank)) * (0.8f + 0.2f * Patch(p * 2.5f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla big cat link = the Panther's Kgs 64/660/150 (BeltSegment02; normalised, game frame). Bare steel: the
    // road wheels polish the running face either side of the horn, the horn's flanks and tip; the sprocket the windows'
    // end walls and the lugs; the ground the bar's crown and the cleats' tops.
    static float BigCatWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.5f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.015f, p.Y)) * Smooth01(0.05f, 0.08f, ax);
        float horn = Smooth01(0.01f, 0.03f, -p.Y) * (Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) + Smooth01(0.075f, 0.09f, -p.Y)) * (1f - Smooth01(0.05f, 0.07f, ax));
        float window = Smooth01(0.36f, 0.375f, ax) * (1f - Smooth01(0.445f, 0.46f, ax)) * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z)) * (1f - Smooth01(0.025f, 0.035f, p.Y));
        float ld = MathF.Sqrt(MathF.Pow(p.Y - 0.023f, 2) + MathF.Pow(p.Z + 0.1085f, 2));
        float lug = (1f - Smooth01(0.020f, 0.030f, ld)) * Smooth01(0.0f, 0.5f, -n.Z) * 0.6f;
        float crown = Smooth01(0.080f, 0.091f, p.Y) + 0.8f * Smooth01(0.042f, 0.050f, p.Y) * (1f - Smooth01(0.06f, 0.07f, p.Y)) * Smooth01(0.4f, 0.9f, n.Y);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.6f * run + 0.8f * MathF.Min(horn, 1f) + 0.7f * window + lug + 0.85f * crown);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs between the cleats and against the bar's back
    /// face, in the windows, round the pins and lugs, and in the horn's indents and roots.</summary>
    static float BigCatGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        // Between the cleats on the plate's ground face, deepest against the bar's back face.
        float plate = (1f - Smooth01(0.030f + 0.01f * wob, 0.060f + 0.01f * wob2, p.Y)) * Smooth01(-0.01f, 0.03f, p.Y) * (1f - Smooth01(0.06f, 0.09f, p.Z));
        float barFoot = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(0.070f - p.Z, 0f), 2) + MathF.Pow(MathF.Max(p.Y - 0.032f, 0f), 2)))) * (1f - Smooth01(0.06f, 0.09f, p.Y));
        float wd = MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(ax - 0.41f) - 0.04f, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Z - 0.015f) - 0.05f, 0f), 2));
        float window = 1f - Smooth01(0.0f, 0.03f + 0.015f * wob, wd);
        float hinge = 0f;
        foreach (float z in new[] { 0.1085f, -0.1085f })
        {
            float dy = p.Y - 0.023f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.025f + 0.015f * wob, 0.070f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float hornD = MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.046f, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Z - 0.005f) - 0.05f, 0f), 2) + p.Y * p.Y);
        float roots = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, hornD)) * (1f - Smooth01(-0.03f, 0.02f, p.Y));
        float indent = (1f - Smooth01(0.0f, 0.03f, MathF.Abs(ax - 0.040f))) * Smooth01(0.02f, 0.035f, -p.Y) * (1f - Smooth01(0.07f, 0.08f, -p.Y));
        float film = 0.2f * Smooth01(-0.02f, 0.04f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.5f * plate, 0.5f * barFoot), MathF.Max(0.55f * window, MathF.Max(0.5f * hinge, MathF.Max(0.4f * roots, 0.45f * indent))));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y));
        float crown = Smooth01(0.070f, 0.091f, p.Y);
        float flank = Smooth01(0.02f, 0.06f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) * (1f - indent);
        float contact = MathF.Max(run, MathF.Max(crown, flank)) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }


    // ---- Vanilla centred link (CenteredTrack, the Valentine's; game frame, 1 m wide). Bare steel: the road wheels polish
    // the running face between the horns and the horns' inner faces; the sprocket the knuckles' crowns; the ground the
    // cross bars' crowns, the solid ends and the chamfers; the hinges the knuckles' ends.
    static float CentredWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.4f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.015f, p.Y)) * (1f - Smooth01(0.06f, 0.10f, ax))
                  + 0.5f * Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.015f, p.Y)) * Smooth01(0.32f, 0.36f, ax) * (1f - Smooth01(0.44f, 0.49f, ax));
        float horn = Smooth01(0.01f, 0.04f, -p.Y) * (1f - Smooth01(0.13f, 0.16f, ax)) * Smooth01(0.4f, 0.9f, -n.X * MathF.Sign(p.X + 1e-6f))
                   + 0.7f * Smooth01(0.16f, 0.178f, -p.Y);
        float crown = Smooth01(0.100f, 0.110f, p.Y) * Smooth01(0.5f, 0.95f, n.Y) * (0.6f + 0.4f * Smooth01(0.11f, 0.14f, MathF.Abs(p.Z)))
                    + 0.8f * Smooth01(0.36f, 0.38f, ax) * Smooth01(0.074f, 0.082f, p.Y) * Smooth01(0.5f, 0.95f, n.Y);
        float kd = MathF.Abs(MathF.Abs(p.Z) - 0.19f);
        float kr = MathF.Sqrt(MathF.Pow(p.Y - 0.06f, 2) + kd * kd);
        float hinge = (1f - Smooth01(0.03f, 0.05f, kr)) * Smooth01(0.5f, 0.95f, MathF.Abs(n.X)) * 0.5f
                    + 0.5f * Smooth01(0.034f, 0.041f, kr) * (1f - Smooth01(0.045f, 0.05f, kr)) * Smooth01(0.08f, 0.10f, p.Y);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.6f * run + 0.8f * MathF.Min(horn, 1f) + 0.85f * crown + hinge);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs in the ground face's pockets and against the cross
    /// bars, round the knuckles and pins, at the horns' outer roots and in their pockets; the contact faces fade clean.</summary>
    static float CentredGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), az = MathF.Abs(p.Z);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        float face = (1f - Smooth01(0.086f + 0.010f * wob, 0.112f + 0.008f * wob2, p.Y)) * Smooth01(0.05f, 0.08f, p.Y) * (1f - Smooth01(0.09f, 0.125f + 0.01f * wob, az)) * (1f - Smooth01(0.33f, 0.37f, ax));
        float pocketEnd = (1f - Smooth01(0.0f, 0.03f + 0.01f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(ax - 0.30f) - 0.02f, 0f), 2) + MathF.Pow(MathF.Max(az - 0.075f, 0f), 2)))) * Smooth01(0.07f, 0.09f, p.Y);
        float hinge = 0f;
        foreach (float z in new[] { 0.19f, -0.19f })
        {
            float dy = p.Y - 0.06f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.03f + 0.015f * wob, 0.075f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float rootD = MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.30f, 0f), 2) + MathF.Pow(MathF.Max(0.10f - ax, 0f), 2) + MathF.Pow(MathF.Max(az - 0.09f, 0f), 2) + MathF.Pow(MathF.Min(p.Y, 0f), 2) * 0.3f);
        float roots = (1f - Smooth01(0.0f, 0.06f + 0.02f * wob, rootD)) * (1f - Smooth01(-0.06f, 0.01f, -p.Y)) * Smooth01(0.0f, 0.03f, ax - 0.15f);
        float pocket = (1f - Smooth01(0.0f, 0.035f, MathF.Abs(ax - 0.160f))) * Smooth01(0.04f, 0.06f, -p.Y) * (1f - Smooth01(0.12f, 0.14f, -p.Y)) * Smooth01(0.06f, 0.08f, az);
        float film = 0.2f * Smooth01(-0.02f, 0.04f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.55f * face, 0.5f * pocketEnd), MathF.Max(0.5f * hinge, MathF.Max(0.4f * roots, 0.45f * pocket)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y));
        float crown = Smooth01(0.098f, 0.111f, p.Y) * Smooth01(0.4f, 0.9f, n.Y);
        float flank = Smooth01(0.02f, 0.06f, -p.Y) * (1f - Smooth01(0.13f, 0.16f, ax)) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Max(run, MathF.Max(crown, flank)) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla Mark IV link (MKIVTrackSegment; game frame, 0.999 wide). Bare steel: the hull's rollers polish the
    // links' feet and bottoms; the ground the shoe's bead, the rivet heads and the shoe's ground face; the hinges the
    // bosses' ends and the bush.
    static float MarkIVWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.4f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.012f, p.Y)) * Smooth01(0.08f, 0.10f, ax) * (1f - Smooth01(0.27f, 0.29f, ax));
        float bead = Smooth01(0.180f, 0.205f, p.Y) * Smooth01(0.2f, 0.8f, n.Y - 0.3f * n.Z) + 0.6f * Smooth01(0.30f, 0.322f, -p.Z) * Smooth01(0.155f, 0.17f, p.Y);
        float shoe = 0.45f * Smooth01(0.147f, 0.150f, p.Y) * Smooth01(0.6f, 0.95f, n.Y) * (0.6f + 0.4f * Patch(p * 1.7f + new Vector3(2.2f)));
        float rivet = Smooth01(0.156f, 0.163f, p.Y) * Smooth01(0.6f, 0.95f, n.Y);
        float edge = 0.5f * Smooth01(0.47f, 0.497f, ax) * Smooth01(0.13f, 0.15f, p.Y);
        float hinge = 0f;
        foreach (float z in new[] { 0.252f, -0.252f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.0675f, 2) + MathF.Pow(p.Z - z, 2));
            hinge = MathF.Max(hinge, (1f - Smooth01(0.045f, 0.068f, r)) * Smooth01(0.5f, 0.95f, MathF.Abs(n.X)) * 0.55f
                                   + 0.4f * Smooth01(0.058f, 0.067f, r) * (1f - Smooth01(0.068f, 0.072f, r)));
        }
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.7f * run + 0.9f * MathF.Min(bead, 1f) + shoe + 0.7f * rivet + edge + hinge);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs under the shoe between and against the links,
    /// in the bead's curl, in the links' cored panels, round the pins, bushes and nuts; a film on the shoe's ground face
    /// gathered round the rivet heads; the contact faces fade clean.</summary>
    static float MarkIVGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        // Under the shoe, deepest against the links and the shoe.
        float under = Smooth01(0.085f + 0.015f * wob, 0.125f, p.Y) * (1f - Smooth01(0.136f, 0.142f, p.Y));
        float linkD = MathF.Min(MathF.Abs(ax - 0.117f) - 0.021f, MathF.Abs(ax - 0.2345f) - 0.0315f);
        float against = (1f - Smooth01(0.0f, 0.06f + 0.025f * wob2, MathF.Max(linkD, 0f))) * Smooth01(0.03f, 0.10f, p.Y) * (1f - Smooth01(0.137f, 0.142f, p.Y));
        // In the bead's curl (its underside).
        float curl = Smooth01(0.19f, 0.24f, -p.Z) * (1f - Smooth01(0.162f, 0.18f, p.Y)) * Smooth01(0.2f, 0.9f, -n.Y);
        // The cored panels.
        float panel = (1f - Smooth01(0.0f, 0.02f + 0.01f * wob, MathF.Abs(ax - 0.096f))) * (1f - Smooth01(0.11f, 0.14f, MathF.Abs(p.Z - 0.030f)))
                    + (1f - Smooth01(0.0f, 0.02f + 0.01f * wob, MathF.Abs(ax - 0.266f))) * (1f - Smooth01(0.10f, 0.13f, MathF.Abs(p.Z + 0.020f)));
        float hinge = 0f;
        foreach (float z in new[] { 0.252f, -0.252f })
        {
            float dy = p.Y - 0.0675f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.03f + 0.015f * wob, 0.08f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        // Round the rivet heads on the shoe's ground face.
        float rivet = 0f;
        foreach (float rx in new[] { 0.100f, 0.370f })
            foreach (float rz in new[] { -0.114f, 0.073f })
                rivet = MathF.Max(rivet, (1f - Smooth01(0.02f, 0.05f + 0.015f * wob, MathF.Sqrt(MathF.Pow(ax - rx, 2) + MathF.Pow(p.Z - rz, 2)))) * Smooth01(0.145f, 0.149f, p.Y));
        float film = 0.22f * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.45f * under, 0.55f * against), MathF.Max(0.5f * curl, MathF.Max(0.45f * MathF.Min(panel, 1f), MathF.Max(0.5f * hinge, 0.4f * rivet))));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y));
        float crown = Smooth01(0.185f, 0.205f, p.Y) + 0.6f * Smooth01(0.156f, 0.164f, p.Y) * Smooth01(0.5f, 0.9f, n.Y)
                    + 0.45f * Smooth01(0.147f, 0.150f, p.Y) * Smooth01(0.6f, 0.95f, n.Y) * (0.6f + 0.8f * Patch(p * 1.4f + new Vector3(5.1f)));
        float contact = MathF.Max(run, crown) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla reinforced link (ReinforcedTrack; game frame, 1 m wide). Bare steel: the road wheels polish the running
    // face either side of the horn and the horn's flanks; the ground the cleats' crowns and the plate's ground face; the
    // sprocket the knuckles' crowns in the tooth gaps; the hinges the knuckles' ends.
    static float ReinforcedWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.4f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.012f, p.Y)) * Smooth01(0.05f, 0.08f, ax) * (1f - Smooth01(0.42f, 0.46f, ax));
        float horn = Smooth01(0.01f, 0.04f, -p.Y) * (1f - Smooth01(0.035f, 0.05f, ax)) * (Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) + 0.4f * Smooth01(0.3f, 0.9f, MathF.Abs(n.Z)) + 0.8f * Smooth01(0.12f, 0.136f, -p.Y));
        float crown = Smooth01(0.115f, 0.125f, p.Y) * Smooth01(0.5f, 0.95f, n.Y) + 0.5f * Smooth01(0.4f, 0.8f, n.Z) * Smooth01(0.09f, 0.12f, p.Y) * Smooth01(0.13f, 0.15f, p.Z);
        float face = 0.35f * Smooth01(0.086f, 0.090f, p.Y) * Smooth01(0.6f, 0.95f, n.Y) * (0.6f + 0.8f * Patch(p * 1.6f + new Vector3(4.1f)));
        float hinge = 0f;
        foreach (float z in new[] { 0.12f, -0.12f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.045f, 2) + MathF.Pow(p.Z - z, 2));
            hinge = MathF.Max(hinge, (1f - Smooth01(0.03f, 0.046f, r)) * Smooth01(0.5f, 0.95f, MathF.Abs(n.X)) * 0.5f
                                   + 0.45f * Smooth01(0.038f, 0.045f, r) * (1f - Smooth01(0.046f, 0.05f, r)) * (1f - Smooth01(0.0f, 0.03f, MathF.Abs(p.Z) - 0.12f)));
        }
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.6f * run + 0.8f * MathF.Min(horn, 1f) + 0.85f * crown + face + hinge);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs in the ground face's pockets and behind the cleats,
    /// in the tooth gaps between the knuckles, round the pins, at the horn's roots; the contact faces fade clean.</summary>
    static float ReinforcedGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        float pocket = 0f;
        foreach (var (cx, hx) in new[] { (0.150f, 0.055f), (0.360f, 0.040f) })
        {
            float d = MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(ax - cx) - hx, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Z + 0.040f) - 0.030f, 0f), 2));
            pocket = MathF.Max(pocket, 1f - Smooth01(0.0f, 0.03f + 0.015f * wob, d));
        }
        pocket *= Smooth01(0.06f, 0.08f, p.Y);
        float cleatFoot = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Max(0.046f - p.Z, 0f) + MathF.Max(p.Z - 0.05f, 0f))) * Smooth01(0.07f, 0.09f, p.Y) * (1f - Smooth01(0.105f, 0.12f, p.Y))
                        * Smooth01(0.07f, 0.09f, ax) * (1f - Smooth01(0.40f, 0.43f, ax));
        // The tooth gaps: between the front knuckles (where the next link's back ones sit) and between the back ones.
        float gx = MathF.Min(MathF.Abs(ax - 0.300f) - 0.07f, ax - 0.07f);
        float gapFront = (1f - Smooth01(0.0f, 0.04f + 0.015f * wob2, MathF.Max(gx, 0f))) * Smooth01(0.06f, 0.12f, p.Z);
        float gx2 = MathF.Min(MathF.Abs(ax - 0.150f) - 0.07f, MathF.Abs(ax - 0.4125f) - 0.035f);
        float gapBack = (1f - Smooth01(0.0f, 0.04f + 0.015f * wob2, MathF.Max(gx2, 0f))) * Smooth01(0.06f, 0.12f, -p.Z);
        float hinge = 0f;
        foreach (float z in new[] { 0.12f, -0.12f })
        {
            float dy = p.Y - 0.045f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.02f + 0.01f * wob, 0.06f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float roots = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Max(ax - 0.035f, 0f) + MathF.Max(-p.Y, 0f) * 0.5f)) * (1f - Smooth01(-0.05f, 0.01f, -p.Y)) * (1f - Smooth01(0.05f, 0.08f, MathF.Abs(p.Z)));
        float film = 0.2f * Smooth01(-0.02f, 0.04f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.55f * pocket, 0.5f * cleatFoot), MathF.Max(0.45f * MathF.Max(gapFront, gapBack), MathF.Max(0.5f * hinge, 0.4f * roots)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y));
        float crown = Smooth01(0.112f, 0.125f, p.Y) * Smooth01(0.4f, 0.9f, n.Y) + 0.4f * Smooth01(0.086f, 0.090f, p.Y) * Smooth01(0.6f, 0.95f, n.Y);
        float flank = Smooth01(0.02f, 0.06f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Max(run, MathF.Max(crown, flank)) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla Sherman link (TrackSegment01; game frame, 1 m wide). Rubber blocks, steel connectors: the road wheels
    // scrub the blocks' inner face and the horns' flanks; the ground the chevron's crown and the block's ground face; the
    // sprocket the connectors' bosses; the hinges the pins' stubs.
    static float ShermanWear(Vector3 p, Vector3 n) => ShermanWear(p, n, false);

    static float ShermanWear(Vector3 p, Vector3 n, bool smooth)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.4f);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.012f, p.Y)) * (1f - Smooth01(0.36f, 0.39f, ax));
        float horn = Smooth01(0.01f, 0.04f, -p.Y) * Smooth01(0.33f, 0.345f, ax) * (Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) + 0.4f * Smooth01(0.3f, 0.9f, MathF.Abs(n.Z)) + 0.8f * Smooth01(0.09f, 0.104f, -p.Y));
        float crown = Smooth01(0.108f, 0.119f, p.Y) * Smooth01(0.5f, 0.95f, n.Y) * (smooth ? 0.4f + 0.6f * Patch(p * 1.6f + new Vector3(4.1f)) : 1f);
        float face = 0.4f * Smooth01(0.085f, 0.089f, p.Y) * Smooth01(0.6f, 0.95f, n.Y) * (0.6f + 0.8f * Patch(p * 1.6f + new Vector3(4.1f)));
        float boss = 0f;
        foreach (float z in new[] { -0.0625f, -0.1875f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.051f, 2) + MathF.Pow(p.Z - z, 2));
            boss = MathF.Max(boss, Smooth01(0.034f, 0.041f, r) * (1f - Smooth01(0.043f, 0.047f, r)) * Smooth01(0.39f, 0.40f, ax));
        }
        float stub = Smooth01(0.48f, 0.50f, ax);
        float edges = 0.4f * Smooth01(0.47f, 0.48f, ax) * Smooth01(0.39f, 0.40f, ax);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.5f * run + 0.8f * MathF.Min(horn, 1f) + 0.8f * crown + face + 0.7f * boss + 0.6f * stub + edges);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs against the chevron's foot,
    /// between the block ends and the connectors, round the pins, the wedge and the bolt, at the horns' roots;
    /// the contact faces fade clean.</summary>
    static float ShermanGrime(Vector3 p, Vector3 n) => ShermanGrime(p, n, false);

    static float ShermanGrime(Vector3 p, Vector3 n, bool smooth)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        var line = new[] { new Vector2(-0.01f, 0.040f), new Vector2(0.135f, 0.040f), new Vector2(0.290f, -0.068f), new Vector2(0.372f, -0.068f) };
        float dl = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            Vector2 a = line[i], b = line[i + 1], ab = b - a, q = new(ax, p.Z);
            float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            dl = MathF.Min(dl, Vector2.Distance(q, a + ab * t));
        }
        float foot = smooth ? 0f : (1f - Smooth01(0.025f, 0.07f + 0.025f * wob, dl)) * Smooth01(0.06f, 0.085f, p.Y) * (1f - Smooth01(0.10f, 0.11f, p.Y)) * (1f - Smooth01(0.36f, 0.39f, ax));
        float gap = (1f - Smooth01(0.0f, 0.03f + 0.015f * wob2, MathF.Abs(ax - 0.389f))) * Smooth01(0.0f, 0.03f, p.Y);
        float hinge = 0f;
        foreach (float z in new[] { 0.0625f, -0.0625f, -0.1875f })
        {
            float dy = p.Y - 0.051f, dz = p.Z - z;
            hinge = MathF.Max(hinge, (1f - Smooth01(0.02f + 0.01f * wob, 0.05f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz))) * Smooth01(0.37f, 0.39f, ax));
        }
        float wedge = (1f - Smooth01(0.02f, 0.06f + 0.015f * wob, MathF.Sqrt(MathF.Pow(p.Z + 0.125f, 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Y - 0.051f) - 0.03f, 0f), 2)))) * Smooth01(0.39f, 0.41f, ax);
        float roots = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Sqrt(MathF.Pow(p.Z + 0.125f, 2) * 0.5f + MathF.Pow(MathF.Min(p.Y, 0f), 2)))) * Smooth01(0.33f, 0.35f, ax) * (1f - Smooth01(-0.05f, 0.01f, -p.Y));
        float film = 0.2f * Smooth01(-0.02f, 0.04f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(0.5f * foot, MathF.Max(0.45f * gap, MathF.Max(0.5f * hinge, MathF.Max(0.45f * wedge, 0.4f * roots))));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y));
        float crown = Smooth01(0.106f, 0.119f, p.Y) * Smooth01(0.4f, 0.9f, n.Y) + 0.4f * Smooth01(0.085f, 0.089f, p.Y) * Smooth01(0.6f, 0.95f, n.Y);
        float flank = Smooth01(0.02f, 0.06f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Max(run, MathF.Max(crown, flank)) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- T-72 link (game frame, 0.58 wide). Bare cast steel: the road wheels polish the running face and the horn's
    // flanks and tip; the ground the grouser loop's crown; the sprocket the pin-end bosses and the angled ends; the knuckles
    // rub round the pins.
    static float T72Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.9f);
        float run = Smooth01(0.6f, 0.95f, -n.Y) * (1f - Smooth01(0.003f, 0.010f, p.Y)) * Smooth01(0.020f, 0.032f, ax);
        float horn = Smooth01(0.008f, 0.03f, -p.Y) * (Smooth01(0.4f, 0.9f, MathF.Abs(n.X)) + 0.5f * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z)) + Smooth01(0.080f, 0.090f, -p.Y)) * (1f - Smooth01(0.02f, 0.03f, ax));
        float crown = Smooth01(0.049f, 0.055f, p.Y) * Smooth01(0.5f, 0.9f, n.Y) * (0.6f + 0.6f * Patch(p * 2.1f + new Vector3(4.2f)));
        float boss = Smooth01(0.255f, 0.272f, ax) * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z) + MathF.Max(n.X, 0f));
        float tube = 0f;
        foreach (float z in new[] { 0.0685f, -0.0685f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.025f, 2) + MathF.Pow(p.Z - z, 2));
            tube = MathF.Max(tube, Smooth01(0.020f, 0.024f, r) * (1f - Smooth01(0.0255f, 0.028f, r)) * Smooth01(0.2f, 0.8f, MathF.Abs(n.Z)));
        }
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.55f * run + 0.85f * MathF.Min(horn, 1f) + 0.8f * crown + 0.7f * boss + 0.5f * tube);
    }

    /// <summary>Soft 3D falloffs only: mud fills the pockets inside the grouser loop, deepest in the middle, packs round the
    /// knuckles and pins, in the sprocket's seat at the angled ends, and at the horn's root; contact faces fade clean.</summary>
    static float T72Grime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 1.1f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 2.3f + new Vector3(7.3f)) - 0.5f;
        float floor = 0.018f + 0.032f * MathF.Min(MathF.Abs(p.Z) / 0.0685f, 1f);
        float pocket = (1f - Smooth01(0.002f, 0.022f + 0.010f * wob2, p.Y - floor)) * Smooth01(0.008f, 0.016f, p.Y)
                     * (1f - Smooth01(0.040f, 0.058f, MathF.Abs(p.Z))) * (1f - Smooth01(0.23f, 0.26f, ax));
        float hinge = 0f;
        foreach (float z in new[] { 0.0685f, -0.0685f })
        {
            float dy = p.Y - 0.025f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.012f + 0.006f * wob, 0.034f + 0.010f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float seat = Smooth01(0.20f, 0.24f + 0.01f * wob, ax) * Smooth01(-0.005f, 0.02f, p.Y);
        float root = (1f - Smooth01(0.0f, 0.03f + 0.012f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.017f, 0f), 2) + MathF.Pow(MathF.Min(p.Y, 0f), 2))));
        root *= 1f - Smooth01(0.03f, 0.07f, -p.Y);
        float film = 0.2f * Smooth01(-0.02f, 0.03f, p.Y) * (0.6f + 0.8f * Patch(p * 1.6f));
        float packed = MathF.Max(MathF.Max(0.6f * pocket, 0.45f * hinge), MathF.Max(0.4f * seat, 0.4f * root));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 3.1f)), film);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.012f, p.Y)) * Smooth01(0.020f, 0.032f, ax);
        float top = Smooth01(0.048f, 0.055f, p.Y) * Smooth01(0.5f, 0.9f, n.Y);
        float flank = Smooth01(0.015f, 0.04f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Min(1f, MathF.Max(run, MathF.Max(top, flank))) * (0.8f + 0.2f * Patch(p * 4f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }
    // ---- Vanilla Soviet link (game frame, 1 m wide). Bare cast steel after the IS-2's open-frame link: the road wheels
    // polish the running face and the tooth's flanks and tip; the sprocket the window's walls and the tubes; the ground
    // the grouser blocks' tops, the walls' crowns and the tubes' backs; the pin head rubs at the ends.
    static float SovietWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.5f);
        float run = Smooth01(0.6f, 0.95f, -n.Y) * (1f - Smooth01(0.004f, 0.014f, MathF.Abs(p.Y - 0.006f))) * Smooth01(0.040f, 0.055f, ax);
        float horn = Smooth01(0.01f, 0.04f, -p.Y) * (Smooth01(0.4f, 0.9f, MathF.Abs(n.X)) + 0.5f * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z)) + Smooth01(0.102f, 0.114f, -p.Y)) * (1f - Smooth01(0.04f, 0.05f, ax));
        float window = Smooth01(0.222f, 0.230f, ax) * (1f - Smooth01(0.334f, 0.342f, ax)) * (1f - Smooth01(0.034f, 0.046f, MathF.Abs(p.Z)))
                     * (Smooth01(0.6f, 0.9f, MathF.Abs(n.Z)) + 0.6f * Smooth01(0.6f, 0.9f, MathF.Abs(n.X)));
        float tube = 0f;
        foreach (float z in new[] { 0.105f, -0.105f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.042f, 2) + MathF.Pow(p.Z - z, 2));
            tube = MathF.Max(tube, Smooth01(0.030f, 0.036f, r) * (1f - Smooth01(0.038f, 0.041f, r)) * (0.4f + 0.6f * Smooth01(0.2f, 0.9f, n.Y + MathF.Abs(n.Z) * 0.5f)));
        }
        float tops = Smooth01(0.056f, 0.063f, p.Y) * Smooth01(0.6f, 0.95f, n.Y) * (0.5f + 0.7f * Patch(p * 1.5f + new Vector3(2.3f)));
        float head = Smooth01(0.48f, 0.495f, ax) * Smooth01(0.3f, 0.9f, n.X);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.55f * run + 0.85f * MathF.Min(horn, 1f) + 0.7f * MathF.Min(window, 1f) + 0.55f * tube + 0.75f * MathF.Min(tops, 1f) + 0.6f * head);
    }

    /// <summary>Soft 3D falloffs only: mud settles in the scooped pockets and up their walls, cakes round the window and
    /// the grouser blocks' feet, packs between the tubes and round the pins and at the tooth's root; contact faces fade clean.</summary>
    static float SovietGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        static float Out(float v, float lo, float hi) => MathF.Max(MathF.Max(lo - v, v - hi), 0f);
        float pocket = (1f - Smooth01(0.004f, 0.040f + 0.018f * wob2, p.Y - 0.024f)) * Smooth01(0.010f, 0.022f, p.Y)
                     * (1f - Smooth01(0.050f, 0.075f, MathF.Abs(p.Z))) * (1f - Smooth01(0.33f, 0.36f, ax));
        float wd = MathF.Sqrt(MathF.Pow(Out(ax, 0.230f, 0.334f), 2) + MathF.Pow(Out(p.Z, -0.036f, 0.036f), 2));
        float window = (1f - Smooth01(0.0f, 0.03f + 0.012f * wob, wd)) * Smooth01(-0.01f, 0.03f, p.Y);
        float gd = MathF.Sqrt(MathF.Pow(Out(ax, 0.35f, 0.47f), 2) + MathF.Pow(Out(p.Z, -0.058f, 0.058f), 2));
        float grouser = (1f - Smooth01(0.0f, 0.03f + 0.015f * wob2, gd)) * Smooth01(0.012f, 0.026f, p.Y) * (1f - Smooth01(0.040f, 0.058f, p.Y));
        float hinge = 0f;
        foreach (float z in new[] { 0.105f, -0.105f })
        {
            float dy = p.Y - 0.042f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.02f + 0.01f * wob, 0.052f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float root = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.036f, 0f), 2) + MathF.Pow(MathF.Min(p.Y, 0f), 2))));
        root *= 1f - Smooth01(0.05f, 0.09f, -p.Y);
        float film = 0.2f * Smooth01(-0.02f, 0.04f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.55f * pocket, 0.5f * window), MathF.Max(0.45f * grouser, MathF.Max(0.45f * hinge, 0.4f * root)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y)) * Smooth01(0.040f, 0.055f, ax);
        float top = Smooth01(0.055f, 0.063f, p.Y) * Smooth01(0.5f, 0.9f, n.Y);
        float flank = Smooth01(0.02f, 0.05f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Min(1f, MathF.Max(run, MathF.Max(top, flank))) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }
    // ---- Vanilla T66 link (T66TrackBeltSegment; game frame, 0.587 wide). Bare cast steel: the road wheels polish the
    // plate's running face and the horn's flanks and tip; the sprocket the knuckles; the ground the cleats' tops, the
    // ribs' and plate's ground face; the pin head rubs at the ends.
    static float T66Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.8f);
        float run = Smooth01(0.6f, 0.95f, -n.Y) * (1f - Smooth01(0.003f, 0.009f, MathF.Abs(p.Y))) * Smooth01(0.05f, 0.06f, ax);
        float horn = Smooth01(0.006f, 0.025f, -p.Y) * (Smooth01(0.4f, 0.9f, MathF.Abs(n.X)) + 0.4f * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z)) + Smooth01(0.078f, 0.087f, -p.Y)) * (1f - Smooth01(0.05f, 0.058f, ax));
        float knuckle = 0f;
        foreach (float z in new[] { 0.073f, -0.073f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.026f, 2) + MathF.Pow(p.Z - z, 2));
            knuckle = MathF.Max(knuckle, Smooth01(0.019f, 0.023f, r) * (1f - Smooth01(0.026f, 0.029f, r)) * Smooth01(0.3f, 0.9f, MathF.Abs(n.Z) + MathF.Abs(n.Y) * 0.5f));
        }
        float cleats = Smooth01(0.0525f, 0.0555f, p.Y) * Smooth01(0.5f, 0.9f, n.Y);
        float face = Smooth01(0.041f, 0.0435f, p.Y) * (1f - Smooth01(0.046f, 0.048f, p.Y)) * Smooth01(0.6f, 0.95f, n.Y) * (0.5f + 0.7f * Patch(p * 2.5f + new Vector3(2.3f)));
        float head = Smooth01(0.282f, 0.291f, ax) * Smooth01(0.3f, 0.9f, n.X);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.55f * run + 0.85f * MathF.Min(horn, 1f) + 0.55f * knuckle + 0.9f * cleats + 0.5f * face + 0.6f * head);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud settles in the ladder's cells and up into their corners,
    /// packs at the grouser's and centre block's feet, between the knuckles and round the pins, in the horn's window and at its root; the
    /// contact faces fade clean.</summary>
    static float T66Grime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 1.3f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 2.8f + new Vector3(7.3f)) - 0.5f;
        float cells = (1f - Smooth01(0.004f, 0.022f + 0.008f * wob2, p.Y - 0.016f)) * Smooth01(0.008f, 0.015f, p.Y)
                    * (1f - Smooth01(0.034f, 0.046f, MathF.Abs(p.Z + 0.001f))) * Smooth01(0.045f, 0.052f, ax) * (1f - Smooth01(0.226f, 0.236f, ax));
        static float Out(float v, float lo, float hi) => MathF.Max(MathF.Max(lo - v, v - hi), 0f);
        float u = Math.Clamp((ax - 0.047f) / 0.183f, 0f, 1f), side = Smooth01(0.036f, 0.068f, ax);
        float zc = 0.034f + 0.025f * side + 0.016f * MathF.Sin(MathF.PI * u);
        float gd = MathF.Max(MathF.Abs(p.Z - zc) - 0.012f - 0.001f * side, Out(ax, 0f, 0.230f));
        float bd = MathF.Sqrt(MathF.Pow(Out(ax, 0f, 0.039f), 2) + MathF.Pow(Out(p.Z, -0.094f, -0.052f), 2));
        float feet = (1f - Smooth01(0.0f, 0.016f + 0.007f * wob, MathF.Min(MathF.Max(gd, 0f), bd))) * (1f - Smooth01(0.0f, 0.012f + 0.006f * wob, p.Y - 0.044f))
                   * Smooth01(0.036f, 0.042f, p.Y) * (1f - Smooth01(0.0525f, 0.0555f, p.Y));
        float hinge = 0f;
        foreach (float z in new[] { 0.073f, -0.073f })
        {
            float dy = p.Y - 0.026f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.012f + 0.006f * wob, 0.034f + 0.008f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float window = (1f - Smooth01(0.0f, 0.012f + 0.005f * wob, MathF.Max(ax - 0.024f, 0f))) * Smooth01(0.012f, 0.02f, -p.Y) * (1f - Smooth01(0.07f, 0.078f, -p.Y));
        float root = (1f - Smooth01(0.0f, 0.03f + 0.012f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.047f, 0f), 2) + MathF.Pow(MathF.Min(p.Y, 0f), 2))));
        root *= 1f - Smooth01(0.03f, 0.055f, -p.Y);
        float film = 0.2f * Smooth01(-0.012f, 0.025f, p.Y) * (0.6f + 0.8f * Patch(p * 1.8f));
        float packed = MathF.Max(MathF.Max(0.55f * cells, 0.45f * feet), MathF.Max(0.45f * hinge, MathF.Max(0.45f * window, 0.4f * root)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 3.7f)), film);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.012f, p.Y)) * Smooth01(0.05f, 0.06f, ax);
        float top = Smooth01(0.0525f, 0.0555f, p.Y) * Smooth01(0.4f, 0.9f, n.Y) + 0.5f * Smooth01(0.041f, 0.0435f, p.Y) * Smooth01(0.6f, 0.95f, n.Y);
        float flank = Smooth01(0.012f, 0.03f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) * Smooth01(0.035f, 0.045f, ax);
        float contact = MathF.Min(1f, MathF.Max(run, MathF.Max(top, flank))) * (0.8f + 0.2f * Patch(p * 5f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }
    // ---- Vanilla triple-pad link (triplePadTrackBeltSegment; game frame, 1.000 wide). The shoe bare cast steel, the pads
    // rubber: the ground polishes the pads' crowns and top edges and the seats' rims; the road wheels the plate's running face either side of the horn and the
    // horn's flanks and tip; the sprocket the knuckles round the pins; the pin heads rub at the ends.
    static float TriplePadWear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.6f);
        float run = Smooth01(0.6f, 0.95f, -n.Y) * (1f - Smooth01(0.004f, 0.012f, MathF.Abs(p.Y))) * Smooth01(0.06f, 0.075f, ax);
        float horn = Smooth01(0.01f, 0.04f, -p.Y) * (Smooth01(0.4f, 0.9f, MathF.Abs(n.X)) + 0.4f * Smooth01(0.4f, 0.9f, MathF.Abs(n.Z)) + Smooth01(0.125f, 0.138f, -p.Y)) * (1f - Smooth01(0.06f, 0.07f, ax));
        float knuckle = 0f;
        foreach (float z in new[] { 0.150f, -0.150f })
        {
            float r = MathF.Sqrt(MathF.Pow(p.Y - 0.050f, 2) + MathF.Pow(p.Z - z, 2));
            knuckle = MathF.Max(knuckle, Smooth01(0.040f, 0.046f, r) * (1f - Smooth01(0.050f, 0.054f, r)) * Smooth01(0.3f, 0.9f, MathF.Abs(n.Z) + MathF.Abs(n.Y) * 0.5f));
        }
        float crown = Smooth01(0.130f, 0.138f, p.Y) * (0.6f + 0.4f * Smooth01(0.4f, 0.9f, n.Y));
        float edges = Smooth01(0.110f, 0.136f, p.Y) * Smooth01(0.3f, 0.8f, MathF.Abs(n.Z)) * 0.6f;
        float rim = Smooth01(0.071f, 0.076f, p.Y) * (1f - Smooth01(0.079f, 0.083f, p.Y)) * Smooth01(0.3f, 0.9f, n.Y);
        float head = Smooth01(0.485f, 0.497f, ax) * Smooth01(0.3f, 0.9f, n.X);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.55f * run + 0.85f * MathF.Min(horn, 1f) + 0.55f * knuckle + 0.95f * crown + 0.6f * edges + 0.6f * head + 0.6f * rim);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud packs on the plate between the pads and up their feet,
    /// round the knuckles and pins, and at the horn's root; the pads' crowns, the running face and the horn's flanks fade
    /// clean.</summary>
    static float TriplePadGrime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.9f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 2.0f + new Vector3(7.3f)) - 0.5f;
        static float Out(float v, float lo, float hi) => MathF.Max(MathF.Max(lo - v, v - hi), 0f);
        float zOut = Out(p.Z, -0.090f, 0.090f);
        float dCentre = MathF.Sqrt(MathF.Pow(Out(ax, 0f, 0.200f), 2) + zOut * zOut);
        float dEnd = MathF.Sqrt(MathF.Pow(Out(ax, 0.300f, 0.480f), 2) + zOut * zOut);
        float dPad = MathF.Min(dCentre, dEnd);
        float between = (1f - Smooth01(0.0f, 0.020f + 0.010f * wob2, p.Y - 0.050f)) * Smooth01(0.035f, 0.045f, p.Y) * (1f - Smooth01(0.085f, 0.100f, MathF.Abs(p.Z)));
        float feet = (1f - Smooth01(0.0f, 0.040f + 0.015f * wob, MathF.Max(dPad, 0f) + MathF.Max(p.Y - 0.050f, 0f) * 0.8f)) * Smooth01(0.035f, 0.045f, p.Y);
        float hinge = 0f;
        foreach (float z in new[] { 0.150f, -0.150f })
        {
            float dy = p.Y - 0.050f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.026f + 0.010f * wob, 0.065f + 0.015f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        float root = (1f - Smooth01(0.0f, 0.045f + 0.015f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.050f, 0f), 2) + MathF.Pow(MathF.Min(p.Y, 0f), 2))));
        root *= 1f - Smooth01(0.04f, 0.08f, -p.Y);
        float film = 0.2f * Smooth01(-0.02f, 0.05f, p.Y) * (0.6f + 0.8f * Patch(p * 1.2f));
        float packed = MathF.Max(MathF.Max(0.55f * between, 0.5f * feet), MathF.Max(0.45f * hinge, 0.4f * root));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.6f)), film);
        float run = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.015f, p.Y)) * Smooth01(0.06f, 0.075f, ax);
        float top = Smooth01(0.125f, 0.136f, p.Y);
        float flank = Smooth01(0.02f, 0.05f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X)) * Smooth01(0.03f, 0.045f, ax);
        float contact = MathF.Min(1f, MathF.Max(run, MathF.Max(top, flank))) * (0.8f + 0.2f * Patch(p * 4f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }
    // ---- Vanilla B1 track link (B1Tracks; normalised: 1 m wide, game frame). Bare steel: the road wheels polish the
    // side bars' feet, the sprocket the centre knuckle and the eyes; the ground polishes the ridge's crown and flanks
    // and the plate's rim.
    static float B1Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.5f);
        float feet = Smooth01(0.5f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.02f, p.Y)) * Smooth01(0.165f, 0.18f, ax) * (1f - Smooth01(0.25f, 0.26f, ax));
        float kd = MathF.Sqrt(MathF.Pow(p.Y - 0.06f, 2) + MathF.Pow(p.Z + 0.24f, 2));
        float knuckle = (1f - Smooth01(0.040f, 0.050f, kd)) * (1f - Smooth01(0.15f, 0.17f, ax)) * Smooth01(0.0f, 0.6f, -n.Y - 0.3f * n.Z);
        float ed = MathF.Sqrt(MathF.Pow(p.Y - 0.06f, 2) + MathF.Pow(p.Z - 0.24f, 2));
        float eye = (1f - Smooth01(0.042f, 0.052f, ed)) * Smooth01(0.165f, 0.18f, ax) * (1f - Smooth01(0.25f, 0.26f, ax)) * 0.6f;
        float crown = Smooth01(0.185f, 0.218f, p.Y);
        float rim = 0.5f * Smooth01(0.42f, 0.49f, MathF.Sqrt(ax * ax + MathF.Pow(MathF.Max(MathF.Abs(p.Z - 0.03f) - 0.1f, 0f) * 1.6f, 2))) * Smooth01(0.11f, 0.14f, p.Y);
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.7f * feet + 0.7f * knuckle + eye + 0.85f * crown + rim);
    }

    /// <summary>Soft 3D falloffs only (user: no hard edges): mud under the plate between the bars and round the bolt
    /// heads, in the bars' pockets, round the hinges and in the ridge's foot.</summary>
    static float B1Grime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        // Under the plate: thickest against its underside, fading down the bars.
        float under = (1f - Smooth01(0.04f + 0.03f * wob, 0.11f + 0.02f * wob2, 0.12f - p.Y)) * (1f - Smooth01(0.115f, 0.135f, p.Y));
        // The bars' inner faces and the corner between them and the plate.
        float inner = (1f - Smooth01(0.0f, 0.05f + 0.02f * wob, MathF.Abs(ax - 0.175f))) * (1f - Smooth01(0.10f, 0.135f, p.Y)) * 0.8f;
        float pocket = (1f - Smooth01(0.0f, 0.03f + 0.01f * wob, MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(p.Z - 0.01f) - 0.11f, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Y - 0.068f) - 0.03f, 0f), 2)))) * Smooth01(0.195f, 0.222f, ax) * (1f - Smooth01(0.26f, 0.29f, ax));
        float hinge = 0f;
        foreach (float z in new[] { 0.24f, -0.24f })
        {
            float dy = p.Y - 0.06f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.035f + 0.02f * wob, 0.095f + 0.02f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        // The ridge's foot on the ground face.
        float zr = p.Z - 0.03f;
        float foot = (1f - Smooth01(0.06f + 0.03f * wob, 0.13f + 0.02f * wob2, MathF.Abs(zr))) * Smooth01(0.125f, 0.142f, p.Y) * (1f - Smooth01(0.16f, 0.20f, p.Y)) * (1f - Smooth01(0.40f, 0.48f, ax));
        float film = 0.2f * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.5f * under, 0.45f * inner), MathF.Max(0.55f * pocket, MathF.Max(0.5f * hinge, 0.45f * foot)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        float feet = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.03f, p.Y));
        float crown = Smooth01(0.175f, 0.218f, p.Y);
        float contact = MathF.Max(feet, crown) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla AMX-13 track link (Amx13Track; normalised: 1 m wide, game frame). Bare steel: the wheels polish the
    // running face, the horns' flanks and tips, the sprocket the windows' end walls; the ground polishes the grouser's
    // face and the bar and end blocks' tops.
    static float Amx13Wear(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X), patch = Patch(p * 0.5f);
        float run = Smooth01(0.80f, 0.95f, -n.Y) * (1f - Smooth01(0.004f, 0.012f, MathF.Abs(p.Y)));
        float horn = Smooth01(0.012f, 0.030f, -p.Y) * Smooth01(0.6f, 0.9f, MathF.Abs(n.X)) * Smooth01(0.16f, 0.17f, ax) * (1f - Smooth01(0.245f, 0.255f, ax));
        float tip = Smooth01(0.130f, 0.145f, -p.Y);
        float window = Smooth01(0.282f, 0.290f, ax) * (1f - Smooth01(0.350f, 0.358f, ax)) * Smooth01(0.6f, 0.9f, MathF.Abs(n.Z)) * (1f - Smooth01(0.068f, 0.075f, p.Y));
        float ground = Smooth01(0.172f, 0.179f, p.Y) * Smooth01(0.4f, 0.8f, n.Y) + 0.6f * Smooth01(0.143f, 0.149f, p.Y) * (1f - Smooth01(0.152f, 0.156f, p.Y)) * Smooth01(0.6f, 0.9f, n.Y);
        float edges = 0.5f * Smooth01(0.168f, 0.176f, p.Y) * (1f - Smooth01(0.4f, 0.8f, n.Y));
        return (0.75f + 0.25f * patch) * MathF.Min(1f, 0.6f * run + 0.8f * MathF.Max(horn, tip) + 0.7f * window + 0.85f * ground + edges);
    }

    /// <summary>Mud packs on the ground side round the grouser's foot, in the end pockets and under the bar, round
    /// the hinges and the horns' roots; the contact faces stay clean.</summary>
    static float Amx13Grime(Vector3 p, Vector3 n)
    {
        float ax = MathF.Abs(p.X);
        // Every term is a soft 3D distance (to a corner, a hole, a hinge), its reach wandering with noise, so grime
        // never stops on a face boundary or a height line (user: no hard edges).
        float wob = Patch(p * 0.8f + new Vector3(3.1f)) - 0.5f, wob2 = Patch(p * 1.7f + new Vector3(7.3f)) - 0.5f;
        static float Out(float v, float lo, float hi) => MathF.Max(MathF.Max(lo - v, v - hi), 0f);
        // The corner where the pad stands on the plate.
        float padH = MathF.Sqrt(MathF.Pow(MathF.Max(ax - 0.258f, 0f), 2) + MathF.Pow(Out(p.Z, -0.165f, 0.106f), 2));
        float foot = 1f - Smooth01(0.0f, 0.075f + 0.03f * wob, MathF.Sqrt(padH * padH + MathF.Pow(MathF.Max(p.Y - 0.075f, 0f), 2)));
        foot *= Smooth01(-0.03f, 0.06f, p.Y);
        // The rear bar's front wall against the plate.
        float barD = MathF.Sqrt(MathF.Pow(Out(p.Z, -0.25f, -0.165f), 2) + MathF.Pow(MathF.Max(p.Y - 0.075f, 0f), 2));
        float bar = (1f - Smooth01(0.0f, 0.06f + 0.025f * wob2, barD)) * Smooth01(-0.03f, 0.06f, p.Y);
        // The end pockets and sprocket windows.
        float pocket = 0f;
        foreach (var (cx, cz, hx, hz) in new[] { (0.385f, 0.052f, 0.028f, 0.046f), (0.377f, -0.127f, 0.020f, 0.028f), (0.320f, -0.027f, 0.032f, 0.127f) })
        {
            float d = MathF.Sqrt(MathF.Pow(MathF.Max(MathF.Abs(ax - cx) - hx, 0f), 2) + MathF.Pow(MathF.Max(MathF.Abs(p.Z - cz) - hz, 0f), 2));
            pocket = MathF.Max(pocket, 1f - Smooth01(0.0f, 0.03f + 0.015f * wob, d));
        }
        // Round the hinges.
        float hinge = 0f;
        foreach (float z in new[] { 0.21f, -0.21f })
        {
            float dy = p.Y - 0.035f, dz = p.Z - z;
            hinge = MathF.Max(hinge, 1f - Smooth01(0.030f + 0.02f * wob, 0.090f + 0.02f * wob2, MathF.Sqrt(dy * dy + dz * dz)));
        }
        // The horns' roots on the running face.
        float hornH = MathF.Sqrt(MathF.Pow(Out(ax, 0.17f, 0.24f), 2) + MathF.Pow(Out(p.Z, -0.16f, 0.11f), 2));
        float roots = (1f - Smooth01(0.0f, 0.06f + 0.025f * wob, MathF.Sqrt(hornH * hornH + p.Y * p.Y))) * (1f - Smooth01(-0.05f, 0.02f, p.Y));
        // A broad film over the ground side, fading round the edges onto the wheel side.
        float film = 0.22f * Smooth01(-0.04f, 0.06f, p.Y) * (0.6f + 0.8f * Patch(p * 1.1f));
        float packed = MathF.Max(MathF.Max(0.50f * foot, 0.45f * bar), MathF.Max(0.55f * pocket, MathF.Max(0.5f * hinge, 0.4f * roots)));
        packed = MathF.Max(packed * (0.75f + 0.5f * Patch(p * 2.3f)), film);
        // Contact faces rub clean, softly.
        float run = Smooth01(0.4f, 0.95f, -n.Y) * (1f - Smooth01(0.0f, 0.03f, MathF.Abs(p.Y)));
        float pad = Smooth01(0.140f, 0.180f, p.Y) * Smooth01(0.0f, 0.9f, n.Y);
        float flank = Smooth01(0.02f, 0.10f, -p.Y) * Smooth01(0.3f, 0.9f, MathF.Abs(n.X));
        float contact = MathF.Max(run, MathF.Max(pad, flank)) * (0.8f + 0.2f * Patch(p * 3f));
        return packed * (1f - 0.85f * contact) - 0.6f * contact;
    }

    // ---- Vanilla Strv m/42 sprocket (Strvm42Sprocket). The track rubs the teeth bare from the edge, fading into the
    // rings; paint goes off the spokes' front edges, the dome's crown, the centre boss and its bolts.
    static float StrvWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p);
        bool ring = (p.X > 0.042f && p.X < 0.066f) || (p.X > -0.1025f && p.X < -0.0785f);
        float teeth = 0f;
        if (ring && r > 0.32f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.StrvOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            float f = Math.Clamp(1f - d / 0.030f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float spokes = p.X > 0.040f && p.X < 0.053f && r > 0.26f && r < 0.31f ? 0.5f : 0f;
        float crown = Smooth01(0.090f, 0.095f, p.X) * (1f - Smooth01(0.10f, 0.11f, r)) * 0.7f
                    + Smooth01(0.0995f, 0.101f, p.X) * Smooth01(0.040f, 0.046f, r);
        float paint = 0.6f * MathF.Min(spokes + crown, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.30f)));
    }

    /// <summary>Mud packs on the dish's front behind the spokes, between the spokes, round the skirt and in the back's
    /// hub recess; the working faces stay clean.</summary>
    static float StrvGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float dish = p.X > -0.08f && p.X < 0.045f && r > 0.24f && r < 0.32f ? 0.30f : 0f;
        float hub = p.X > -0.02f && p.X < 0.006f && r < 0.10f && n.X < 0f ? 0.18f : 0f;
        bool ring = (p.X > 0.042f && p.X < 0.066f) || (p.X > -0.1025f && p.X < -0.0785f);
        float clean = 0f;
        if (ring && r > 0.34f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.StrvOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.018f, 0f, 1f);
        }
        return Math.Clamp(body + dish + hub - clean, 0f, 1f);
    }

    // ---- Vanilla Valentine sprocket (ValentineSprocket). The track rubs the teeth bare from the edge, fading into the
    // ring faces; paint goes off the plates' rounded rims, the raised band's edges, the plugs, the bolts, the centre nub.
    static float ValentineWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p);
        float teeth = 0f;
        if (p.X > -0.0205f && p.X < 0.0105f && r > 0.40f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.ValOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            float f = Math.Clamp(1f - d / 0.035f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float rims = Smooth01(0.366f, 0.378f, r) * (p.X > 0f ? 1f : Smooth01(0.380f, 0.386f, r));
        float front = p.X > 0f ? Smooth01(0.098f, 0.0995f, p.X) * (Smooth01(0.290f, 0.298f, r) * (1f - Smooth01(0.300f, 0.302f, r)) + Smooth01(0.230f, 0.232f, r) * (1f - Smooth01(0.236f, 0.240f, r)))
                               + Smooth01(0.1005f, 0.104f, p.X)                                                       // plugs
                               + Smooth01(0.090f, 0.094f, p.X) * Smooth01(0.135f, 0.140f, r) * (1f - Smooth01(0.180f, 0.185f, r))  // hub bolts
                               + Smooth01(0.097f, 0.100f, p.X) * Smooth01(0.320f, 0.324f, r) * (1f - Smooth01(0.352f, 0.356f, r))  // plate bolts
                               + Smooth01(0.096f, 0.100f, p.X) * (1f - Smooth01(0.020f, 0.024f, r)) : 0f;                         // nub
        float paint = 0.6f * MathF.Min(rims + front, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.36f)));
    }

    /// <summary>Mud packs on the drum between the plates and the ring, in the hub recess round the bolts, in the groove
    /// round the nub; the working faces stay clean.</summary>
    static float ValentineGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float drum = p.X > -0.071f && p.X < 0.061f && r < 0.39f ? 0.28f : 0f;
        float roots = p.X > -0.0205f && p.X < 0.0105f && r < 0.445f ? 0.15f : 0f;
        float clean = 0f;
        if (p.X > -0.0205f && p.X < 0.0105f && r > 0.42f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.ValOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.020f, 0f, 1f);
        }
        float recess = p.X > 0.07f && p.X < 0.093f && r < 0.19f ? 0.18f : 0f;
        return Math.Clamp(body + drum + roots + recess - clean, 0f, 1f);
    }

    // ---- Vanilla Tiger I sprocket (Sprocket00). The track rubs the teeth bare from the edge, fading into the ring faces;
    // paint goes off the ring bolts, the bolt ring's edges, the hub bolts, the axle cap, the drum's front edge, the spokes'
    // front edges, the bearing cap.
    static float TigerIWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p);
        bool ring = (p.X > 0.0655f && p.X < 0.0865f) || (p.X > -0.0945f && p.X < -0.0735f);
        float teeth = 0f;
        if (ring && r > 0.38f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.TigerOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            float f = Math.Clamp(1f - d / 0.035f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float ax = MathF.Abs(p.X);
        float bolts = Smooth01(0.0865f, 0.090f, ax) * Smooth01(0.380f, 0.384f, r) * (1f - Smooth01(0.420f, 0.424f, r));
        float hub = p.X > 0f ? Smooth01(0.0845f, 0.0862f, p.X) * (Smooth01(0.150f, 0.155f, r) * (1f - Smooth01(0.156f, 0.160f, r)) + Smooth01(0.085f, 0.089f, r) * (1f - Smooth01(0.090f, 0.094f, r)))
                             + Smooth01(0.086f, 0.090f, p.X) * Smooth01(0.095f, 0.098f, r) * (1f - Smooth01(0.142f, 0.145f, r))      // hub bolts
                             + Smooth01(0.092f, 0.096f, p.X) * (1f - Smooth01(0.030f, 0.033f, r))                                    // axle cap
                             + Smooth01(0.058f, 0.0635f, p.X) * Smooth01(0.190f, 0.196f, r) * (1f - Smooth01(0.200f, 0.203f, r))    // drum edge
                             + Smooth01(0.074f, 0.080f, p.X) * Smooth01(0.250f, 0.27f, r) * (1f - Smooth01(0.33f, 0.34f, r)) * 0.6f // spoke fronts
                           : Smooth01(0.010f, 0.0125f, -p.X) * (1f - Smooth01(0.056f, 0.060f, r));                                 // bearing cap
        float paint = 0.6f * MathF.Min(bolts + hub, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.36f)));
    }

    /// <summary>Mud packs into the cone's front face behind the spokes, round the hub drum and the spoke roots, on the ring
    /// faces' inner edges and in the hub's counterbores; the working faces stay clean.</summary>
    static float TigerIGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float cone = p.X > -0.085f && p.X < 0.060f && r > 0.18f && r < 0.36f && n.X > 0.2f ? 0.30f * (1f - Smooth01(0.30f, 0.35f, r) * 0.5f) : 0f;
        float roots = p.X > -0.005f && p.X < 0.07f && r > 0.185f && r < 0.27f ? 0.22f : 0f;
        bool ring = (p.X > 0.0655f && p.X < 0.0865f) || (p.X > -0.0945f && p.X < -0.0735f);
        float clean = 0f;
        if (ring && r > 0.40f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.TigerOutlineR(Math.Atan2(p.Z, p.Y)) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.020f, 0f, 1f);
        }
        float bores = p.X > 0.078f && p.X < 0.087f && r > 0.09f && r < 0.15f ? 0.15f : 0f;
        return Math.Clamp(body + cone + roots + bores - clean, 0f, 1f);
    }

    // ---- Tiger II sprocket (a copy of the Tiger I): the same wear and grime, on its 18-tooth outline.
    static float TigerIIWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p);
        bool ring = (p.X > 0.0655f && p.X < 0.0865f) || (p.X > -0.0945f && p.X < -0.0735f);
        float teeth = 0f;
        if (ring && r > 0.38f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.TigerOutlineR(Math.Atan2(p.Z, p.Y), true) - r;
            float f = Math.Clamp(1f - d / 0.035f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float ax = MathF.Abs(p.X);
        float bolts = Smooth01(0.0865f, 0.090f, ax) * Smooth01(0.380f, 0.384f, r) * (1f - Smooth01(0.420f, 0.424f, r));
        float hub = p.X > 0f ? Smooth01(0.0845f, 0.0862f, p.X) * (Smooth01(0.150f, 0.155f, r) * (1f - Smooth01(0.156f, 0.160f, r)) + Smooth01(0.085f, 0.089f, r) * (1f - Smooth01(0.090f, 0.094f, r)))
                             + Smooth01(0.086f, 0.090f, p.X) * Smooth01(0.095f, 0.098f, r) * (1f - Smooth01(0.142f, 0.145f, r))      // hub bolts
                             + Smooth01(0.092f, 0.096f, p.X) * (1f - Smooth01(0.030f, 0.033f, r))                                    // axle cap
                             + Smooth01(0.058f, 0.0635f, p.X) * Smooth01(0.190f, 0.196f, r) * (1f - Smooth01(0.200f, 0.203f, r))    // drum edge
                             + Smooth01(0.074f, 0.080f, p.X) * Smooth01(0.250f, 0.27f, r) * (1f - Smooth01(0.33f, 0.34f, r)) * 0.6f // spoke fronts
                           : Smooth01(0.010f, 0.0125f, -p.X) * (1f - Smooth01(0.056f, 0.060f, r));                                 // bearing cap
        float paint = 0.6f * MathF.Min(bolts + hub, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.36f)));
    }

    /// <summary>Mud packs into the cone's front face behind the spokes, round the hub drum and the spoke roots, on the ring
    /// faces' inner edges and in the hub's counterbores; the working faces stay clean.</summary>
    static float TigerIIGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float cone = p.X > -0.085f && p.X < 0.060f && r > 0.18f && r < 0.36f && n.X > 0.2f ? 0.30f * (1f - Smooth01(0.30f, 0.35f, r) * 0.5f) : 0f;
        float roots = p.X > -0.005f && p.X < 0.07f && r > 0.185f && r < 0.27f ? 0.22f : 0f;
        bool ring = (p.X > 0.0655f && p.X < 0.0865f) || (p.X > -0.0945f && p.X < -0.0735f);
        float clean = 0f;
        if (ring && r > 0.40f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.TigerOutlineR(Math.Atan2(p.Z, p.Y), true) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.020f, 0f, 1f);
        }
        float bores = p.X > 0.078f && p.X < 0.087f && r > 0.09f && r < 0.15f ? 0.15f : 0f;
        return Math.Clamp(body + cone + roots + bores - clean, 0f, 1f);
    }

    // ---- T-72 drive sprocket (Soviet stampings). User 2026-12-28: paint wears all across the teeth, off the hub, and off
    // everything that sticks out: the stadium bolt heads, the spokes' outer edges, the drum's shoulder, the holed ring's rim.
    static float T72SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float th = MathF.Atan2(p.Z, p.Y);
        var s = TrackExpansion.Models.T72.Teeth;
        float teeth = 0f;
        if (ax > 0.255f && r > 0.250f)
        {
            float d = -TrackExpansion.Models.SovietTeeth.Outline(s, r, th);            // metres in from the toothed edge
            float f = MathF.Max(Smooth01(0.268f, 0.292f, r), Math.Clamp(1f - d / 0.035f, 0f, 1f));
            teeth = f * MathF.Sqrt(f) * (0.85f + 0.25f * patch);
        }
        float bolts = Smooth01(0.279f, 0.285f, ax) * Smooth01(0.220f, 0.226f, r) * (1f - Smooth01(0.254f, 0.260f, r));
        float hub = p.X > 0f ? Smooth01(0.212f, 0.224f, p.X) * (1f - Smooth01(0.096f, 0.104f, r)) : 0f;          // flange, bolts, cap, nut
        float t5 = MathF.IEEERemainder(th, MathF.PI / 2f), lat = MathF.Abs(r * MathF.Sin(t5));
        float spokes = p.X > 0.150f && r > 0.090f && r < 0.235f && lat < 0.042f
                     ? (0.35f + 0.65f * Smooth01(0.018f, 0.034f, lat)) * Smooth01(0.2f, 0.7f, n.X) : 0f;
        float shoulder = p.X < -0.150f && p.X > -0.262f ? Smooth01(0.242f, 0.250f, r) : 0f;
        float holed = p.X > 0.028f && p.X < 0.062f ? Smooth01(0.238f, 0.249f, r) : 0f;
        float paint = 0.65f * MathF.Min(bolts + hub + 0.8f * spokes + 0.7f * shoulder + 0.8f * holed, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.26f)));
    }

    /// <summary>Mud packs on the drum, behind the spokes, round the holed ring and in the tooth roots; the worn faces stay clean.</summary>
    static float T72SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float drum = p.X > -0.230f && p.X < 0.200f ? 0.22f + 0.10f * (1f - Smooth01(0.150f, 0.240f, r)) : 0f;
        float roots = ax > 0.255f && r > 0.200f && r < 0.285f ? 0.18f * (1f - Smooth01(0.270f, 0.285f, r)) : 0f;
        float clean = ax > 0.255f ? 0.45f * Smooth01(0.278f, 0.300f, r) : 0f;
        float hubClean = p.X > 0.215f && r < 0.100f ? 0.25f : 0f;
        return Math.Clamp(body + drum + roots - clean - hubClean, 0f, 1f);
    }

    // ---- T-72 road wheel. User 2026-12-29: grime packs into the pockets quickly; the paint wears off the pockets' edges
    // and the dust cover. The tread rubber is the shared rubber; the heavy rim bead takes knocks too.
    static float T72WheelWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        if (r > 0.3205f) return 0f;                                                  // the tyre
        float patch = Patch(p), th = MathF.Atan2(p.Z, p.Y);
        float d = TrackExpansion.Models.T72.WheelPocket(r, th);                      // metres from the pocket's edge
        float lip = (1f - Smooth01(0.002f, 0.012f, MathF.Abs(d))) * Smooth01(-0.024f, -0.012f, p.X) * (p.X < 0.010f ? 1f : 0f);
        float cover = p.X > 0.012f && r < 0.072f ? 0.75f + 0.25f * Smooth01(0.030f, 0.060f, r) : 0f;   // flange, bolts, dome
        float plate = p.X > 0.006f && r < 0.090f ? 0.45f : 0f;                     // the hex plate's edges
        float bead = p.X > 0.045f && r > 0.296f ? 0.55f : 0f;
        float paint = MathF.Min(lip * (0.85f + 0.25f * patch) + MathF.Max(cover, plate) * (0.7f + 0.3f * patch) + bead * (0.6f + 0.4f * patch), 1f);
        return MathF.Max(paint, Scuff(p, r, 0.32f));
    }

    /// <summary>Mud packs into the pockets first, then the dish's bottom corner and the face; the dust cover, the bead and the
    /// tread stay cleaner.</summary>
    static float T72WheelGrime(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float th = MathF.Atan2(p.Z, p.Y), patch = Patch(p * 1.3f);
        float d = TrackExpansion.Models.T72.WheelPocket(r, th);
        float pocket = p.X < -0.006f && p.X > -0.040f && r < 0.300f ? 1f - Smooth01(-0.012f + 0.010f * patch, 0.008f, d) : 0f;   // a soft, noisy reach out of the pocket
        float floor = pocket * (0.15f * (1f - Smooth01(-0.026f, -0.012f, p.X)));
        float dish = r > 0.080f && r < 0.300f && p.X < 0.040f ? 0.38f + 0.12f * Smooth01(0.230f, 0.275f, r) * (1f - Smooth01(0.285f, 0.300f, r)) : 0f;
        float cover = p.X > 0.012f && r < 0.072f ? 0.25f : 0f;
        float tyre = r > 0.320f ? 0.22f + 0.10f * (1f - Smooth01(0.340f, 0.370f, r)) : 0f;
        float g = MathF.Max(MathF.Max(dish, 0.80f * pocket + floor), tyre) + 0.12f * (patch - 0.5f) - cover;
        return Math.Clamp(g, 0f, 1f);
    }

    // ---- T-55 drive sprocket (Soviet stampings, pointed teeth): as the T-72's. Paint goes all across the teeth, then the
    // hub, the bolt heads, the spokes' outer edges and the drum's flared rim; mud packs on the drum and in the tooth roots.
    static float T55SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float th = MathF.Atan2(p.Z, p.Y);
        var s = TrackExpansion.Models.T55.Teeth;
        float teeth = 0f;
        if (ax > 0.255f && r > 0.250f)
        {
            float d = -TrackExpansion.Models.SovietTeeth.Outline(s, r, th);
            float f = MathF.Max(Smooth01(0.268f, 0.292f, r), Math.Clamp(1f - d / 0.035f, 0f, 1f));
            teeth = f * MathF.Sqrt(f) * (0.85f + 0.25f * patch);
        }
        float bolts = Smooth01(0.279f, 0.285f, ax) * Smooth01(0.220f, 0.226f, r) * (1f - Smooth01(0.254f, 0.260f, r));
        float hub = p.X > 0f ? Smooth01(0.212f, 0.224f, p.X) * (1f - Smooth01(0.096f, 0.104f, r)) : 0f;
        float t5 = MathF.IEEERemainder(th, 2f * MathF.PI / 5f), lat = MathF.Abs(r * MathF.Sin(t5));
        float spokes = p.X > 0.150f && r > 0.090f && r < 0.235f && lat < 0.036f
                     ? (0.35f + 0.65f * Smooth01(0.016f, 0.030f, lat)) * Smooth01(0.2f, 0.7f, n.X) : 0f;
        float flare = p.X < -0.200f && p.X > -0.262f ? Smooth01(0.244f, 0.254f, r) : 0f;
        float paint = 0.65f * MathF.Min(bolts + hub + 0.8f * spokes + 0.7f * flare, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.26f)));
    }

    static float T55SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X);
        float body = 0.34f + 0.12f * Patch(p * 1.3f);
        float drum = p.X > -0.230f && p.X < 0.200f ? 0.22f + 0.10f * (1f - Smooth01(0.140f, 0.240f, r)) : 0f;
        float roots = ax > 0.255f && r > 0.200f && r < 0.285f ? 0.18f * (1f - Smooth01(0.270f, 0.285f, r)) : 0f;
        float clean = ax > 0.255f ? 0.45f * Smooth01(0.278f, 0.300f, r) : 0f;
        float hubClean = p.X > 0.215f && r < 0.100f ? 0.25f : 0f;
        return Math.Clamp(body + drum + roots - clean - hubClean, 0f, 1f);
    }

    // ---- T-55 idler: all painted steel. The tread band rolls on the track: bare first. Then the band's front lip and the
    // scallops' edges, the ribs' front edges, the cap flange, bolts and dome; mud packs on the disc between the ribs.
    static float T55IdlerWear(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float patch = Patch(p), ax = MathF.Abs(p.X);
        float tread = Smooth01(0.3270f, 0.3295f, r) * Smooth01(0.5f, 0.8f, nr);
        float lip = p.X > 0f ? Smooth01(0.300f, 0.318f, r) * Smooth01(0.020f, 0.075f, p.X) * 0.75f : 0f;
        float th = MathF.Atan2(p.Z, p.Y), tr = MathF.IEEERemainder(th, 2f * MathF.PI / 10f);
        float lat = MathF.Abs(r * MathF.Sin(tr));
        float ribs = p.X > 0.010f && r > 0.120f && r < 0.300f && lat < 0.010f ? 0.7f * Smooth01(0.1f, 0.6f, n.X) : 0f;
        float cap = p.X > 0.030f && r < 0.132f ? 0.8f : 0f;
        float paint = MathF.Min(MathF.Max(tread * (0.9f + 0.2f * patch), (lip + ribs + cap) * (0.65f + 0.35f * patch)), 1f);
        return MathF.Max(paint, Scuff(p, r, 0.32f));
    }

    static float T55IdlerGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p * 1.3f);
        float disc = r > 0.110f && r < 0.300f && p.X < 0.030f ? 0.45f + 0.15f * (1f - Smooth01(0.150f, 0.290f, r)) : 0.30f;
        float tread = 0.35f * Smooth01(0.320f, 0.328f, r);
        float cap = p.X > 0.030f && r < 0.132f ? 0.20f : 0f;
        return Math.Clamp(disc + 0.14f * (patch - 0.5f) - tread - cap, 0f, 1f);
    }

    // ---- T-64 drive sprocket (Soviet stampings, wide gaps for the double-pin track). Paint wears all across the teeth,
    // off the round bolt heads, the hub and dust cap, and the spokes' pocket walls; mud packs in the spoke pockets.
    static float T64SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float th = MathF.Atan2(p.Z, p.Y);
        var s = TrackExpansion.Models.T64.SovietRing;
        float teeth = 0f;
        if (ax > 0.120f && r > 0.215f)
        {
            float d = -TrackExpansion.Models.SovietTeeth.Outline(s, r, th);
            float f = MathF.Max(Smooth01(0.262f, 0.290f, r), Math.Clamp(1f - d / 0.030f, 0f, 1f));
            teeth = f * MathF.Sqrt(f) * (0.85f + 0.25f * patch);
        }
        float bolts = Smooth01(0.137f, 0.141f, ax) * Smooth01(0.220f, 0.224f, r) * (1f - Smooth01(0.250f, 0.256f, r));
        float hub = p.X > 0.095f && r < 0.092f ? Smooth01(0.095f, 0.125f, p.X) : 0f;
        float sp = MathF.IEEERemainder(th, 2f * MathF.PI / 3f), lat = MathF.Abs(r * MathF.Sin(sp)), along = r * MathF.Cos(sp);
        float hw = 0.036f + 0.20f * MathF.Max(along - 0.080f, 0f);
        float walls = p.X > 0.060f && along > 0.080f && along < 0.236f ? (1f - Smooth01(0.004f, 0.012f, MathF.Abs(lat - (hw - 0.005f)))) * Smooth01(0.2f, 0.7f, n.X) : 0f;
        float lip = p.X > 0.105f && r > 0.190f && r < 0.215f ? 0.6f : 0f;
        float paint = 0.65f * MathF.Min(bolts + hub + 0.8f * walls + lip, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.24f)));
    }

    static float T64SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p * 1.3f);
        float body = 0.32f + 0.12f * patch;
        float th = MathF.Atan2(p.Z, p.Y);
        float sp = MathF.IEEERemainder(th, 2f * MathF.PI / 3f), lat = MathF.Abs(r * MathF.Sin(sp)), along = r * MathF.Cos(sp);
        float hw = 0.036f + 0.20f * MathF.Max(along - 0.080f, 0f);
        float pocket = p.X > 0.040f && along > 0.092f && along < 0.218f
                     ? 0.40f * (1f - Smooth01(-0.010f + 0.008f * patch, 0.004f, lat - (hw - 0.010f))) : 0f;
        float drum = ax < 0.120f && r > 0.185f && r < 0.215f ? 0.20f : 0f;
        float roots = ax > 0.120f && r > 0.215f && r < 0.262f ? 0.16f * (1f - Smooth01(0.245f, 0.262f, r)) : 0f;
        float clean = ax > 0.120f ? 0.45f * Smooth01(0.262f, 0.285f, r) : 0f;
        float hubClean = p.X > 0.100f && r < 0.092f ? 0.25f : 0f;
        return Math.Clamp(body + pocket + drum + roots - clean - hubClean, 0f, 1f);
    }

    // ---- Type 90 drive sprocket (stamped rings, wide double-pin gaps, deep dish with six D windows). Paint wears all
    // across the teeth, off the bolts in the tooth pockets, the hub plate, cap and nuts, and the D windows' edges; mud
    // packs down in the dish and on the back cone.
    static float Type90SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float th = MathF.Atan2(p.Z, p.Y);
        var s = TrackExpansion.Models.Type90.Ring;
        float teeth = 0f;
        if (ax > 0.145f && r > 0.255f)
        {
            float d = -TrackExpansion.Models.SovietTeeth.Outline(s, r, th);
            float f = MathF.Max(Smooth01(0.300f, 0.330f, r), Math.Clamp(1f - d / 0.030f, 0f, 1f));
            teeth = f * MathF.Sqrt(f) * (0.85f + 0.25f * patch);
        }
        float bolts = Smooth01(0.163f, 0.167f, ax) * Smooth01(0.260f, 0.264f, r) * (1f - Smooth01(0.292f, 0.298f, r));
        float hub = p.X > 0.040f && r < 0.180f ? Smooth01(0.040f, 0.070f, p.X) : 0f;
        float win = p.X > 0.040f && r > 0.172f && r < 0.240f ? 1f - Smooth01(0.002f, 0.010f, TrackExpansion.Models.Type90.Window(r, th) + 0.004f) : 0f;
        float paint = 0.65f * MathF.Min(bolts + hub + 0.7f * win, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.28f)));
    }

    static float Type90SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p * 1.3f);
        float body = 0.32f + 0.12f * patch;
        float dish = p.X > 0.040f && p.X < 0.140f && r > 0.170f && r < 0.240f ? 0.30f * (1f - Smooth01(0.200f, 0.238f, r)) : 0f;
        float cone = p.X < -0.020f && ax < 0.140f ? 0.20f : 0f;
        float roots = ax > 0.145f && r > 0.255f && r < 0.300f ? 0.16f * (1f - Smooth01(0.285f, 0.300f, r)) : 0f;
        float clean = ax > 0.145f ? 0.45f * Smooth01(0.300f, 0.325f, r) : 0f;
        float hubClean = p.X > 0.050f && r < 0.180f ? 0.25f : 0f;
        return Math.Clamp(body + dish + cone + roots - clean - hubClean, 0f, 1f);
    }

    // ---- Leopard 2 sprocket (our design). Pins rub the gaps and flanks of both machined rings bare; paint goes off the
    // band bolts, the hub bolts and nut, the boss edge and the honeycomb cell walls' lips. Grime packs the deep dish and
    // the closed hub pockets, the drum behind and the bolt band, never the tips.
    static float Leopard2SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p);
        float th = MathF.Atan2(p.Z, p.Y);
        var s = TrackExpansion.Models.Leopard2.Outline;
        float teeth = 0f;
        if (ax > 0.250f && r > 0.262f)
        {
            float d = -TrackExpansion.Models.SovietTeeth.Outline(s, r, th);
            float f = MathF.Max(Smooth01(0.305f, 0.335f, r), Math.Clamp(1f - d / 0.030f, 0f, 1f));
            teeth = f * MathF.Sqrt(f) * (0.85f + 0.25f * patch);
        }
        float bolts = Smooth01(0.274f, 0.278f, ax) * Smooth01(0.230f, 0.234f, r) * (1f - Smooth01(0.262f, 0.266f, r));
        float hub = p.X > 0.170f && r < 0.136f ? Smooth01(0.172f, 0.180f, p.X) : 0f;
        float lips = p.X > 0.150f && r > 0.128f && r < 0.226f ? 1f - Smooth01(0.002f, 0.010f, MathF.Abs(TrackExpansion.Models.Leopard2.Window(r, th) - 0.005f)) : 0f;
        float paint = 0.65f * MathF.Min(bolts + hub + 0.6f * lips, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.30f)));
    }

    static float Leopard2SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), ax = MathF.Abs(p.X), patch = Patch(p * 1.3f);
        float th = MathF.Atan2(p.Z, p.Y);
        float body = 0.32f + 0.12f * patch;
        float dish = p.X > 0.120f && p.X < 0.265f && r > 0.130f && r < 0.240f ? 0.30f * (1f - Smooth01(0.200f, 0.240f, p.X)) : 0f;
        float pockets = p.X > 0.150f && r < 0.136f ? 0.25f * (1f - Smooth01(-0.004f, 0.006f, TrackExpansion.Models.Leopard2.Pocket(r, th))) * (1f - Smooth01(0.166f, 0.176f, p.X)) : 0f;
        float drum = p.X < -0.060f && ax < 0.250f ? 0.20f : 0f;
        float band = ax > 0.250f && r < 0.268f ? 0.14f * (1f - Smooth01(0.275f, 0.282f, ax)) : 0f;
        float clean = ax > 0.250f ? 0.45f * Smooth01(0.305f, 0.330f, r) : 0f;
        float hubClean = p.X > 0.174f && r < 0.060f ? 0.25f : 0f;
        return Math.Clamp(body + dish + pockets + drum + band - clean - hubClean, 0f, 1f);
    }

    // ---- Vanilla M4 sprocket (Sprocket_M4). The track's pins rub the gaps, shoulders and flanks bare first, fading into
    // the ring faces; paint goes off the ring bolts, the hub lip, the nuts, the bore lip and the axle nut, and the back
    // cap's edge.
    static float M4SprocketWear(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z), patch = Patch(p);
        bool ring = (p.X > 0.1790f && p.X < 0.2190f) || (p.X > -0.2030f && p.X < -0.1630f);
        float teeth = 0f;
        if (ring && r > 0.245f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.M4OutlineR(Math.Atan2(p.Z, p.Y)) - r;
            float f = Math.Clamp(1f - d / 0.030f, 0f, 1f);
            teeth = f * MathF.Sqrt(f) * (0.9f + 0.2f * patch);
        }
        float ax = MathF.Abs(p.X);
        float bolts = Smooth01(0.220f, 0.224f, ax) * Smooth01(0.212f, 0.215f, r) * (1f - Smooth01(0.237f, 0.240f, r))
                    + (p.X < 0f ? Smooth01(0.206f, 0.210f, ax) * Smooth01(0.212f, 0.215f, r) * (1f - Smooth01(0.237f, 0.240f, r)) : 0f);
        float hub = p.X > 0f ? Smooth01(0.222f, 0.225f, p.X) * Smooth01(0.168f, 0.172f, r) * (1f - Smooth01(0.190f, 0.194f, r))    // the lip
                             + Smooth01(0.215f, 0.220f, p.X) * Smooth01(0.090f, 0.094f, r) * (1f - Smooth01(0.124f, 0.128f, r))   // the nuts
                             + Smooth01(0.2025f, 0.2038f, p.X) * Smooth01(0.068f, 0.072f, r) * (1f - Smooth01(0.084f, 0.087f, r))  // the bore lip
                             + Smooth01(0.196f, 0.199f, p.X) * (1f - Smooth01(0.028f, 0.034f, r)) : 0f;                         // the axle nut
        float cap = p.X < -0.225f ? Smooth01(0.140f, 0.148f, r) : 0f;
        float paint = 0.6f * MathF.Min(bolts + hub + cap, 1f) * (0.6f + 0.4f * patch);
        return MathF.Max(teeth, MathF.Max(paint, Scuff(p, r, 0.26f)));
    }

    /// <summary>Mud packs on the drum and the rings' inner faces, in the gaps, in the hub's recess round the nuts and in the
    /// bore; the working faces stay clean.</summary>
    static float M4SprocketGrime(Vector3 p, Vector3 n)
    {
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float body = 0.36f + 0.12f * Patch(p * 1.3f);
        float drum = p.X > -0.1640f && p.X < 0.1800f ? 0.25f + 0.1f * (1f - Smooth01(0.150f, 0.200f, r)) : 0f;
        bool ring = (p.X > 0.1790f && p.X < 0.2190f) || (p.X > -0.2030f && p.X < -0.1630f);
        float clean = 0f, gaps = 0f;
        if (ring && r > 0.245f)
        {
            float d = (float)TrackExpansion.Models.Vanilla.M4OutlineR(Math.Atan2(p.Z, p.Y)) - r;
            clean = 0.5f * Math.Clamp(1f - d / 0.018f, 0f, 1f);
            gaps = r < 0.290f ? 0.25f : 0f;
        }
        float recess = p.X > 0.195f && r < 0.170f ? 0.22f * (1f - Smooth01(0.205f, 0.212f, p.X)) : 0f;
        return Math.Clamp(body + drum + gaps + recess - clean, 0f, 1f);
    }

    // ---- Vanilla road wheel 1 (RoadWheel00). The rubber stays as is. Paint goes first off the rim's lips and step, the
    // dish's crest where it falls from the rim face, the nuts, the barrel's lip, the cap's flange bolts and crown, the plug.
    static bool Wheel1Rubber(float r, float ax) => r > 0.4390f && ax < 0.0935f || r > 0.4400f;
    static float Wheel1Wear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (Wheel1Rubber(r, ax)) return 0f;
        float patch = Patch(p);
        float rim = Smooth01(0.096f, 0.1005f, ax) * Smooth01(0.418f, 0.425f, r) + Smooth01(0.432f, 0.438f, r);
        float crest = p.X > 0f ? Smooth01(0.335f, 0.352f, r) * (1f - Smooth01(0.372f, 0.385f, r)) : 0.6f * Smooth01(0.355f, 0.370f, r) * (1f - Smooth01(0.385f, 0.395f, r));
        float hub = p.X > 0.013f ? Smooth01(0.034f, 0.041f, p.X) * Smooth01(0.094f, 0.100f, r) * (1f - Smooth01(0.140f, 0.146f, r))   // nut tops
                  + Smooth01(0.085f, 0.095f, p.X) * Smooth01(0.076f, 0.080f, r) * (1f - Smooth01(0.091f, 0.094f, r))                 // lip, flange edge
                  + Smooth01(0.106f, 0.108f, p.X) * Smooth01(0.080f, 0.083f, r) * (1f - Smooth01(0.089f, 0.091f, r))                 // flange bolts
                  + Smooth01(0.126f, 0.133f, p.X) : 0f;                                                                            // crown, plug
        float edges = MathF.Max(0.85f * MathF.Min(rim, 1f), 0.6f * crest) * (0.65f + 0.3f * patch);
        return MathF.Max(MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch)), Scuff(p, r, 0.436f));
    }

    /// <summary>Mud packs in the dish's bottom round the hub and the nuts and against the barrel, in the step under the
    /// rim's lip, and over the back's dish and boss; the tread stays clean, the tyre's faces take a little.</summary>
    static float Wheel1Grime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (Wheel1Rubber(r, ax))
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.085f, 0.092f, ax) * (1f - Smooth01(0.455f, 0.480f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        float body = 0.38f + 0.12f * Patch(p * 1.3f);
        float dish = 0.30f * (1f - Smooth01(0.180f, 0.300f, r)) * Smooth01(0.070f, 0.090f, r) * (1f - Smooth01(0.060f, 0.075f, p.X));
        float step = 0.25f * Smooth01(0.405f, 0.414f, r) * (1f - Smooth01(0.418f, 0.424f, r));
        float crown = -0.25f * Smooth01(0.115f, 0.130f, p.X);
        float back = p.X < 0f ? 0.08f : 0f;
        return Math.Clamp(body + dish + step + crown + back, 0f, 1f);
    }

    // ---- Vanilla VVSS wheel (VvssRoadwheel). The rubber stays as is. Paint goes first off the flanges' tops and outer
    // faces, the fins' crowns, the window edges, the drum's and tube's edges and the tube's end.
    static bool VvssRubber(float r, float ax) => r > 0.2285f || r > 0.2075f && ax < 0.1110f;
    static float VvssWear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (VvssRubber(r, ax)) return 0f;
        float patch = Patch(p * 1.6f);
        float flange = Smooth01(0.224f, 0.2275f, r) + Smooth01(0.118f, 0.1212f, ax) * Smooth01(0.212f, 0.220f, r);
        float deg = MathF.Abs((float)(Math.IEEERemainder(Math.Atan2(p.Z, p.Y), 2 * Math.PI / 5) * 180.0 / Math.PI));
        float side = MathF.Abs(r * MathF.Sin(deg * MathF.PI / 180f));   // off the spoke's centre line
        float fin = Smooth01(0.040f, 0.060f, ax) * (1f - Smooth01(0.003f, 0.008f, side)) * Smooth01(0.095f, 0.110f, r) * (1f - Smooth01(0.195f, 0.202f, r));
        // Window edges: on the web, near the spoke sides or the window's ends.
        bool web = ax < 0.0045f && r > 0.090f && r < 0.200f;
        float win = web ? MathF.Max(Smooth01(0.0245f, 0.0285f, side) * (1f - Smooth01(0.034f, 0.040f, side)), 1f - Smooth01(0.004f, 0.010f, MathF.Min(MathF.Abs(r - 0.095f), MathF.Abs(r - 0.180f)))) : 0f;
        float hub = Smooth01(0.070f, 0.075f, ax) * Smooth01(0.084f, 0.089f, r) * (1f - Smooth01(0.093f, 0.096f, r))        // drum edge
                  + Smooth01(0.112f, 0.117f, ax) * Smooth01(0.040f, 0.046f, r) * (1f - Smooth01(0.070f, 0.073f, r));      // tube end
        float edges = MathF.Max(0.85f * MathF.Min(flange, 1f), 0.7f * MathF.Max(fin, win)) * (0.65f + 0.3f * patch);
        return MathF.Max(MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch)), Scuff(p, r, 0.228f));
    }

    /// <summary>Mud packs on the web in the windows' corners and round the spoke roots, in the rim base's bore against the
    /// flanges and round the drum, on both faces (the wheel runs between bogie arms); the tread stays clean, the tyre's
    /// faces take a little.</summary>
    static float VvssGrime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        float ax = MathF.Abs(p.X);
        if (VvssRubber(r, ax))
        {
            float tread = Smooth01(0.276f, 0.2795f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.100f, 0.112f, ax) * (1f - Smooth01(0.240f, 0.265f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        float body = 0.40f + 0.12f * Patch(p * 2.2f);
        float rimCorner = 0.30f * Smooth01(0.180f, 0.200f, r) * (1f - Smooth01(0.206f, 0.212f, r));
        float hubCorner = 0.30f * (1f - Smooth01(0.092f, 0.110f, r)) * Smooth01(0.060f, 0.070f, r) * (1f - Smooth01(0.070f, 0.077f, ax));
        float webFoot = 0.20f * (1f - Smooth01(0.006f, 0.030f, ax)) * Smooth01(0.090f, 0.100f, r);
        float flangeIn = 0.25f * Smooth01(0.200f, 0.204f, r) * Smooth01(0.090f, 0.108f, ax) * (1f - Smooth01(0.1115f, 0.1125f, ax));
        float tubeEnd = -0.25f * Smooth01(0.112f, 0.118f, ax) * (1f - Smooth01(0.068f, 0.072f, r));
        return Math.Clamp(body + rimCorner + hubCorner + webFoot + flangeIn + tubeEnd, 0f, 1f);
    }

    // ---- Vanilla T-55 wheel (T55Roadwheel). The rubber stays as is. Paint goes first off the rim band's faces, the arms'
    // top edges, the window and hole edges on the front, the drum's front edge, the nuts and the dome's crown.
    static bool T55Rubber(float r) => r > 0.4125f;
    static float T55Wear(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        if (T55Rubber(r)) return 0f;
        float ax = MathF.Abs(p.X), patch = Patch(p);
        var yz = new Vector2(p.Y, p.Z);
        float deg = MathF.Abs(TrackExpansion.Models.Vanilla.T55ArmDeg(yz));
        float face = TrackExpansion.Models.Vanilla.T55FrontAt(yz);
        bool plate = r > 0.157f && r < 0.392f, front = plate && p.X > face - 0.004f;
        float band = Smooth01(0.090f, 0.096f, ax) * Smooth01(0.393f, 0.398f, r);
        float crest = front ? (1f - Smooth01(3f, 7f, deg)) * Smooth01(0.165f, 0.180f, r) : 0f;   // the crown line
        float win = front && r > 0.168f && r < 0.384f
            ? MathF.Max(Smooth01(22.5f, 24.8f, deg) * Smooth01(0.170f, 0.180f, r) * (1f - Smooth01(0.372f, 0.382f, r)),
                        Smooth01(24f, 26f, deg) * MathF.Max(1f - Smooth01(0.006f, 0.012f, MathF.Abs(r - 0.175f)), 1f - Smooth01(0.006f, 0.012f, MathF.Abs(r - 0.377f))))
            : 0f;
        // The arm hole's edge: distance out from the rounded square, in the arm's frame.
        float a = TrackExpansion.Models.Vanilla.T55ArmDeg(yz) * MathF.PI / 180f;
        float hu = MathF.Abs(r * MathF.Cos(a) - 0.338f), hv = MathF.Abs(r * MathF.Sin(a));
        float hd = MathF.Sqrt(MathF.Pow(MathF.Max(hu - 0.016f, 0f), 2) + MathF.Pow(MathF.Max(hv - 0.016f, 0f), 2)) - 0.009f;
        float hole = front ? 1f - Smooth01(0.002f, 0.010f, hd) : 0f;
        float hub = Smooth01(0.070f, 0.078f, p.X) * Smooth01(0.148f, 0.154f, r) * (1f - Smooth01(0.160f, 0.164f, r))   // drum edge
                  + Smooth01(0.090f, 0.097f, p.X) * Smooth01(0.106f, 0.112f, r) * (1f - Smooth01(0.148f, 0.153f, r))   // nuts
                  + Smooth01(0.116f, 0.123f, p.X) * (1f - Smooth01(0.030f, 0.050f, r));                                // dome crown
        float edges = MathF.Max(MathF.Max(band, 0.75f * crest), 0.8f * MathF.Max(win, hole)) * (0.65f + 0.3f * patch);
        return MathF.Max(MathF.Max(edges, 0.6f * MathF.Min(hub, 1f) * (0.6f + 0.4f * patch)), Scuff(p, r, 0.391f));
    }

    /// <summary>Mud packs in the valleys at the window ends and the walls' feet, the corners at the rim band and the drum,
    /// round the nuts and over the back; the tyre's tread stays clean, its faces take a little.</summary>
    static float T55Grime(Vector3 p, Vector3 n)
    {
        float nr = Radial(p, n, out float r);
        if (T55Rubber(r))
        {
            float tread = Smooth01(0.495f, 0.4995f, r) * Smooth01(0.8f, 0.95f, nr);
            float face = Smooth01(0.090f, 0.098f, MathF.Abs(p.X)) * (1f - Smooth01(0.440f, 0.475f, r));
            return MathF.Max(0f, 0.3f * face - 0.9f * tread);
        }
        var yz = new Vector2(p.Y, p.Z);
        float deg = MathF.Abs(TrackExpansion.Models.Vanilla.T55ArmDeg(yz));
        float facex = TrackExpansion.Models.Vanilla.T55FrontAt(yz);
        bool front = p.X > facex - 0.006f || r < 0.157f && p.X > -0.02f;
        float low = Smooth01(12f, 24f, deg);                                    // down the walls into the valleys
        float disc = front && r >= 0.157f ? 0.38f + 0.12f * Patch(p * 1.3f) + 0.30f * low
                     + 0.30f * Smooth01(0.372f, 0.390f, r) + 0.25f * (1f - Smooth01(0.158f, 0.185f, r)) : 0f;
        float hub = front && r < 0.157f ? 0.30f + 0.1f * Patch(p * 1.6f)
                    + 0.30f * Smooth01(0.106f, 0.112f, r) * (1f - Smooth01(0.148f, 0.154f, r)) * (1f - Smooth01(0.088f, 0.096f, p.X))
                    + 0.25f * Smooth01(0.080f, 0.090f, r) * (1f - Smooth01(0.086f, 0.094f, p.X)) - 0.25f * Smooth01(0.112f, 0.122f, p.X) : 0f;
        float back = !front ? 0.40f + 0.1f * Patch(p * 1.3f) + 0.15f * Smooth01(0.370f, 0.390f, r) : 0f;
        return MathF.Max(MathF.Min(disc, 1f), MathF.Max(MathF.Min(hub, 1f), back));
    }

    /// <summary>Dirt settles in the dished faces, deepest toward the hub and round the hole edges; the tyre stays cleaner.</summary>
    static float SixHoleGrime(Vector3 p, Vector3 n)
    {
        Radial(p, n, out float r);
        float dish = Smooth01(0.150f, 0.170f, r) * (1f - Smooth01(0.420f, 0.440f, r));
        float deep = 1f - Smooth01(0.170f, 0.400f, r);
        float tyre = Smooth01(0.448f, 0.454f, r);
        return MathF.Max(0f, 0.5f * dish * (0.5f + 0.5f * deep) - 0.6f * tyre);
    }

    static float Hash(int x, int y, int z)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177);
        h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
        return (h & 0xFFFFFF) / 16777215f;
    }

    /// <summary>Smooth 3D value noise, 0..1.</summary>
    static float ValueNoise(Vector3 p)
    {
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
        float fx = p.X - x, fy = p.Y - y, fz = p.Z - z;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
        float L(float a, float b, float t) => a + (b - a) * t;
        return L(L(L(Hash(x, y, z), Hash(x + 1, y, z), fx), L(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx), fy),
                 L(L(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx), L(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx), fy), fz);
    }

    public static void Run(string outDir, string which)
    {
        string o = Path.Combine(outDir, "tracks", "bake");
        Directory.CreateDirectory(o);
        // LODs (vanilla: wheels 3, links 2). Wheel sectors (20) and sprocket sectors (13) fall on segment edges at
        // every LOD's segment count, so a lower LOD's band never crosses a chart cut.
        if (which is "all" or "wheel")
            Part(o, "m26-road-wheel", "M26 road wheel", new[] { M26.RoadWheel(240, false), M26.RoadWheel(120, true), M26.RoadWheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.38f, 20);
        if (which is "all" or "sprocket")
            Part(o, "m26-sprocket", "M26 drive sprocket", new[] { M26.Sprocket(156, 64, false), M26.Sprocket(78, 20, true), M26.Sprocket(78, 8, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.42f, 13, ToothWear);
        if (which is "all" or "link")
            Part(o, "m26-t80e1-link", "M26 T80E1 track link", new[] { M26.TrackLink(false), M26.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.33f, 0, null, LinkGrime(M26.LinkPinHeight, M26.LinkThickness, M26.LinkPitch, 0.0762f), everyFinish: true);
        if (which is "t64link")
            Part(o, "t64-link", "T-64 track link", new[] { TrackExpansion.Models.T64.TrackLink(false), TrackExpansion.Models.T64.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.33f, 0, null, LinkGrime(TrackExpansion.Models.T64.LinkPinHeight, TrackExpansion.Models.T64.LinkThickness, TrackExpansion.Models.T64.LinkPitch, 0.087f), everyFinish: true);
        if (which is "t72link")
            Part(o, "t72-link", "T-72 track link", new[] { TrackExpansion.Models.T72.TrackLink(false), TrackExpansion.Models.T72.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.36f, 0, T72Wear, T72Grime, everyFinish: true);
        if (which is "2s3link")
            Part(o, "2s3-link", "2S3 track link", new[] { TrackExpansion.Models.S2S3.TrackLink(false), TrackExpansion.Models.S2S3.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.33f, 0, null, LinkGrime(TrackExpansion.Models.S2S3.LinkPinHeight, TrackExpansion.Models.S2S3.LinkThickness, TrackExpansion.Models.S2S3.LinkPitch), everyFinish: true);
        if (which is "bradleywheel")
            Part(o, "bradley-road-wheel", "M2 Bradley road wheel", new[] { TrackExpansion.Models.Bradley.RoadWheel(240, false), TrackExpansion.Models.Bradley.RoadWheel(120, true), TrackExpansion.Models.Bradley.RoadWheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.38f, 20, BradleyWheelWear, BradleyWheelGrime);
        if (which is "vanilla6hole")
            Part(o, "vanilla-6hole", "6-hole road wheel", new[] { TrackExpansion.Models.Vanilla.SixHoleWheel(240, false), TrackExpansion.Models.Vanilla.SixHoleWheel(120, true), TrackExpansion.Models.Vanilla.SixHoleWheel(48, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, SixHoleWear, SixHoleGrime);
        if (which is "vanillaairtyre")
            Part(o, "vanilla-airtyre", "Air-tyre road wheel", new[] { TrackExpansion.Models.Vanilla.AirTyreWheel(240, false), TrackExpansion.Models.Vanilla.AirTyreWheel(120, true), TrackExpansion.Models.Vanilla.AirTyreWheel(48, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, AirTyreWear, AirTyreGrime, everyFinish: true);
        if (which is "vanillaceleresahariano")
            Part(o, "vanilla-celere", "Celere Sahariano road wheel", new[] { TrackExpansion.Models.Vanilla.CelereWheel(240, false), TrackExpansion.Models.Vanilla.CelereWheel(120, true), TrackExpansion.Models.Vanilla.CelereWheel(40, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, CelereWear, CelereGrime, everyFinish: true);
        if (which is "vanillachihe")
            Part(o, "vanilla-chihe", "Chi-He road wheel", new[] { TrackExpansion.Models.Vanilla.ChiHeWheel(240, false), TrackExpansion.Models.Vanilla.ChiHeWheel(120, true), TrackExpansion.Models.Vanilla.ChiHeWheel(48, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, ChiHeWear, ChiHeGrime, everyFinish: true);
        if (which is "vanillacovenanter")
            Part(o, "vanilla-covenanter", "Covenanter road wheel", new[] { TrackExpansion.Models.Vanilla.CovenanterWheel(252, false), TrackExpansion.Models.Vanilla.CovenanterWheel(144, true), TrackExpansion.Models.Vanilla.CovenanterWheel(72, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, CovenanterWear, CovenanterGrime, everyFinish: true);
        if (which is "vanillaitalianpostwar")
            Part(o, "vanilla-italianpostwar", "Italian post-war road wheel", new[] { TrackExpansion.Models.Vanilla.ItalianPostWarWheel(240, false), TrackExpansion.Models.Vanilla.ItalianPostWarWheel(112, true), TrackExpansion.Models.Vanilla.ItalianPostWarWheel(48, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, ItalianPostWarWear, ItalianPostWarGrime, everyFinish: true);
        if (which is "vanillapanther")
            Part(o, "vanilla-panther", "Panther road wheel", new[] { TrackExpansion.Models.Vanilla.PantherWheel(256, false), TrackExpansion.Models.Vanilla.PantherWheel(128, true), TrackExpansion.Models.Vanilla.PantherWheel(64, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, PantherWear, PantherGrime, everyFinish: true);
        if (which is "vanillaspoked")
            Part(o, "vanilla-spoked", "Spoked road wheel", new[] { TrackExpansion.Models.Vanilla.SpokedWheel(240, false), TrackExpansion.Models.Vanilla.SpokedWheel(120, true), TrackExpansion.Models.Vanilla.SpokedWheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, SpokedWear, SpokedGrime, everyFinish: true);
        if (which is "vanillaninespoke")
            Part(o, "vanilla-ninespoke", "Spoked wheel", new[] { TrackExpansion.Models.Vanilla.NineSpokeWheel(216, false), TrackExpansion.Models.Vanilla.NineSpokeWheel(108, true), TrackExpansion.Models.Vanilla.NineSpokeWheel(54, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, NineSpokeWear, NineSpokeGrime);
        if (which is "vanillawheel2")
            Part(o, "vanilla-wheel2", "Road wheel 2", new[] { TrackExpansion.Models.Vanilla.Wheel2(240, false), TrackExpansion.Models.Vanilla.Wheel2(128, true), TrackExpansion.Models.Vanilla.Wheel2(64, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, Wheel2Wear, Wheel2Grime);
        if (which is "vanillawheel3")
            Part(o, "vanilla-wheel3", "Road wheel 3", new[] { TrackExpansion.Models.Vanilla.Wheel3(120, false), TrackExpansion.Models.Vanilla.Wheel3(60, true), TrackExpansion.Models.Vanilla.Wheel3(36, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, Wheel3Wear, Wheel3Grime);
        if (which is "t72wheel")
            Part(o, "t72-roadwheel", "T-72 road wheel", new[] { TrackExpansion.Models.T72.RoadWheel(false), TrackExpansion.Models.T72.RoadWheel(true), TrackExpansion.Models.T72.RoadWheel(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.38f, 12, T72WheelWear, T72WheelGrime);
        if (which is "t55sprocket")
            Part(o, "t55-sprocket", "T-55 drive sprocket", new[] { TrackExpansion.Models.T55.Sprocket(false), TrackExpansion.Models.T55.Sprocket(true), TrackExpansion.Models.T55.Sprocket(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 14, T55SprocketWear, T55SprocketGrime);
        if (which is "t55idler")
            Part(o, "t55-idler", "T-55 idler", new[] { TrackExpansion.Models.T55Idler.Idler(false), TrackExpansion.Models.T55Idler.Idler(true), TrackExpansion.Models.T55Idler.Idler(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 10, T55IdlerWear, T55IdlerGrime);
        if (which is "t64sprocket")
            Part(o, "t64-sprocket", "T-64 drive sprocket", new[] { TrackExpansion.Models.T64.CastSprocket(false), TrackExpansion.Models.T64.CastSprocket(true), TrackExpansion.Models.T64.CastSprocket(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 12, T64SprocketWear, T64SprocketGrime);
        if (which is "type90sprocket")
            Part(o, "type90-sprocket", "Type 90 drive sprocket", new[] { TrackExpansion.Models.Type90.Sprocket(false), TrackExpansion.Models.Type90.Sprocket(true), TrackExpansion.Models.Type90.Sprocket(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 13, Type90SprocketWear, Type90SprocketGrime);
        if (which is "leopard2sprocket")
            Part(o, "leopard2-sprocket", "Leopard 2 drive sprocket", new[] { TrackExpansion.Models.Leopard2.Sprocket(false), TrackExpansion.Models.Leopard2.Sprocket(true), TrackExpansion.Models.Leopard2.Sprocket(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 11, Leopard2SprocketWear, Leopard2SprocketGrime);
        if (which is "t72sprocket")
            Part(o, "t72-sprocket", "T-72 drive sprocket", new[] { TrackExpansion.Models.T72.Sprocket(false), TrackExpansion.Models.T72.Sprocket(true), TrackExpansion.Models.T72.Sprocket(true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.40f, 14, T72SprocketWear, T72SprocketGrime);
        if (which is "vanillacomet")
            Part(o, "vanilla-comet", "Comet sprocket", new[] { TrackExpansion.Models.Vanilla.Comet(160, false), TrackExpansion.Models.Vanilla.Comet(80, true), TrackExpansion.Models.Vanilla.Comet(40, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 20, CometWear, CometGrime);
        if (which is "vanillam4sprocket")
            Part(o, "vanilla-m4sprocket", "M4 sprocket", new[] { TrackExpansion.Models.Vanilla.M4Sprocket(208, false), TrackExpansion.Models.Vanilla.M4Sprocket(104, true), TrackExpansion.Models.Vanilla.M4Sprocket(52, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.50f, 13, M4SprocketWear, M4SprocketGrime);
        if (which is "vanillatigeri")
            Part(o, "vanilla-tigeri", "Tiger I sprocket", new[] { TrackExpansion.Models.Vanilla.TigerI(180, false), TrackExpansion.Models.Vanilla.TigerI(120, true), TrackExpansion.Models.Vanilla.TigerI(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 20, TigerIWear, TigerIGrime);
        if (which is "tiger2sprocket")
            Part(o, "tiger2-sprocket", "Tiger II sprocket", new[] { TrackExpansion.Models.Vanilla.TigerII(180, false), TrackExpansion.Models.Vanilla.TigerII(108, true), TrackExpansion.Models.Vanilla.TigerII(54, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 18, TigerIIWear, TigerIIGrime);
        if (which is "vanillavalentine")
            Part(o, "vanilla-valentine", "Valentine sprocket", new[] { TrackExpansion.Models.Vanilla.Valentine(180, false), TrackExpansion.Models.Vanilla.Valentine(120, true), TrackExpansion.Models.Vanilla.Valentine(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 20, ValentineWear, ValentineGrime);
        if (which is "vanillasmoothdrive")
            Part(o, "vanilla-smoothdrive", "T-34 drive wheel", new[] { TrackExpansion.Models.Vanilla.SmoothDrive(180, false), TrackExpansion.Models.Vanilla.SmoothDrive(120, true), TrackExpansion.Models.Vanilla.SmoothDrive(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, SmoothDriveWear, SmoothDriveGrime);
        if (which is "vanillastrvm42")
            Part(o, "vanilla-strvm42", "Strv m/42 sprocket", new[] { TrackExpansion.Models.Vanilla.StrvM42(150, false), TrackExpansion.Models.Vanilla.StrvM42(75, true), TrackExpansion.Models.Vanilla.StrvM42(50, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 25, StrvWear, StrvGrime);
        if (which is "vanillaamx13")
            Part(o, "vanilla-amx13", "AMX-13 track link", new[] { TrackExpansion.Models.Vanilla.Amx13Link(false), TrackExpansion.Models.Vanilla.Amx13Link(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.68f, 0, Amx13Wear, Amx13Grime, everyFinish: true);
        if (which is "vanillab1")
            Part(o, "vanilla-b1", "B1 track link", new[] { TrackExpansion.Models.Vanilla.B1Link(false), TrackExpansion.Models.Vanilla.B1Link(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.68f, 0, B1Wear, B1Grime, everyFinish: true);
        if (which is "vanillabt")
            Part(o, "vanilla-bthorn", "BT track link", new[] { TrackExpansion.Models.Vanilla.BtLink(true, false), TrackExpansion.Models.Vanilla.BtLink(true, true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, BtWear, BtGrime, everyFinish: true,
                 altFile: "vanilla-btblank", altDesigns: new[] { TrackExpansion.Models.Vanilla.BtLink(false, false), TrackExpansion.Models.Vanilla.BtLink(false, true) });
        if (which is "vanillacentred")
            Part(o, "vanilla-centred", "Valentine track link", new[] { TrackExpansion.Models.Vanilla.CentredLink(false), TrackExpansion.Models.Vanilla.CentredLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, CentredWear, CentredGrime, everyFinish: true);
        if (which is "vanillamarkiv")
            Part(o, "vanilla-markiv", "Mark IV track link", new[] { TrackExpansion.Models.Vanilla.MarkIVLink(false), TrackExpansion.Models.Vanilla.MarkIVLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, MarkIVWear, MarkIVGrime, everyFinish: true);
        if (which is "vanillareinforced")
            Part(o, "vanilla-reinforced", "Reinforced track link", new[] { TrackExpansion.Models.Vanilla.ReinforcedLink(false), TrackExpansion.Models.Vanilla.ReinforcedLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, ReinforcedWear, ReinforcedGrime, everyFinish: true);
        if (which is "shermant51")
            Part(o, "sherman-t51-link", "Sherman T51 track link", new[] { TrackExpansion.Models.Vanilla.ShermanLink(false, true), TrackExpansion.Models.Vanilla.ShermanLink(true, true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, (p, n) => ShermanWear(p, n, true), (p, n) => ShermanGrime(p, n, true), everyFinish: true);
        if (which is "vanillasherman")
            Part(o, "vanilla-sherman", "Sherman track link", new[] { TrackExpansion.Models.Vanilla.ShermanLink(false), TrackExpansion.Models.Vanilla.ShermanLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, ShermanWear, ShermanGrime, everyFinish: true);
        if (which is "vanillasoviet")
            Part(o, "vanilla-soviet", "Soviet track link", new[] { TrackExpansion.Models.Vanilla.SovietLink(false), TrackExpansion.Models.Vanilla.SovietLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, SovietWear, SovietGrime, everyFinish: true,
                 altFile: "vanilla-soviet-plain", altDesigns: new[] { TrackExpansion.Models.Vanilla.SovietLink(false, false), TrackExpansion.Models.Vanilla.SovietLink(true, false) });
        if (which is "vanillat66")
            Part(o, "vanilla-t66", "T66 track link", new[] { TrackExpansion.Models.Vanilla.T66Link(false), TrackExpansion.Models.Vanilla.T66Link(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, T66Wear, T66Grime, everyFinish: true);
        if (which is "vanillatriplepad")
            Part(o, "vanilla-triplepad", "Triple-pad track link", new[] { TrackExpansion.Models.Vanilla.TriplePadLink(false), TrackExpansion.Models.Vanilla.TriplePadLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, TriplePadWear, TriplePadGrime, everyFinish: true);
        if (which is "vanillabigcat")
            Part(o, "vanilla-bigcat", "Panther track link", new[] { TrackExpansion.Models.Vanilla.BigCatLink(false), TrackExpansion.Models.Vanilla.BigCatLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, 0.9f, 1f), 0.62f, 0, BigCatWear, BigCatGrime, everyFinish: true);
        if (which is "vanillawheel1")
            Part(o, "vanilla-wheel1", "Road wheel 1", new[] { TrackExpansion.Models.Vanilla.Wheel1(240, false), TrackExpansion.Models.Vanilla.Wheel1(120, true), TrackExpansion.Models.Vanilla.Wheel1(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, Wheel1Wear, Wheel1Grime, everyFinish: true);
        if (which is "vanillavvss")
            Part(o, "vanilla-vvss", "VVSS road wheel", new[] { TrackExpansion.Models.Vanilla.VvssWheel(200, false), TrackExpansion.Models.Vanilla.VvssWheel(100, true), TrackExpansion.Models.Vanilla.VvssWheel(50, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.34f, 10, VvssWear, VvssGrime, everyFinish: true);
        if (which is "vanillat55")
            Part(o, "vanilla-t55", "T-55 road wheel", new[] { TrackExpansion.Models.Vanilla.T55Wheel(240, false), TrackExpansion.Models.Vanilla.T55Wheel(120, true), TrackExpansion.Models.Vanilla.T55Wheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, T55Wear, T55Grime, everyFinish: true);
        if (which is "t34steel")
            Part(o, "t34-steel", "T-34 steel road wheel", new[] { TrackExpansion.Models.Vanilla.T34SteelWheel(240, false), TrackExpansion.Models.Vanilla.T34SteelWheel(120, true), TrackExpansion.Models.Vanilla.T34SteelWheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, T34SteelWear, T34SteelGrime);
        if (which is "vanillat34")
            Part(o, "vanilla-t34", "T-34 road wheel", new[] { TrackExpansion.Models.Vanilla.T34Wheel(240, false), TrackExpansion.Models.Vanilla.T34Wheel(120, true), TrackExpansion.Models.Vanilla.T34Wheel(72, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.60f, 12, T34Wear, T34Grime, everyFinish: true);
        if (which is "bradleyidler")
            Part(o, "bradley-idler", "M2 Bradley idler", new[] { TrackExpansion.Models.Bradley.Idler(240, false), TrackExpansion.Models.Bradley.Idler(120, true), TrackExpansion.Models.Bradley.Idler(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.36f, 20, BradleyIdlerWear, BradleyIdlerGrime);
        if (which is "bradleysprocket")
            Part(o, "bradley-sprocket", "M2 Bradley drive sprocket", new[] { TrackExpansion.Models.Bradley.Sprocket(240, 60, false), TrackExpansion.Models.Bradley.Sprocket(120, 20, true), TrackExpansion.Models.Bradley.Sprocket(60, 8, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.48f, 12, BradleySprocketWear, BradleySprocketGrime);
        if (which is "t157link")
            Part(o, "t157i-link", "T157I track link", new[] { TrackExpansion.Models.T157.TrackLink(false), TrackExpansion.Models.T157.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.36f, 0, T157Wear, LinkGrime(TrackExpansion.Models.T157.LinkPinHeight, TrackExpansion.Models.T157.LinkThickness, TrackExpansion.Models.T157.LinkPitch), everyFinish: true);
        if (which is "t161link")
            Part(o, "t161-link", "T161 track link", new[] { TrackExpansion.Models.T161.TrackLink(false), TrackExpansion.Models.T161.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.36f, 0, T161Wear, LinkGrime(TrackExpansion.Models.T161.LinkPinHeight, TrackExpansion.Models.T161.LinkThickness, TrackExpansion.Models.T161.LinkPitch, 0.084f), everyFinish: true);
        if (which is "bmplink")
            Part(o, "bmp-link", "BMP-1 track link", new[] { TrackExpansion.Models.Bmp.TrackLink(false), TrackExpansion.Models.Bmp.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.33f, 0, null, LinkGrime(TrackExpansion.Models.Bmp.LinkPinHeight, TrackExpansion.Models.Bmp.LinkThickness, TrackExpansion.Models.Bmp.LinkPitch, 0.056f), everyFinish: true);
    }

    /// <summary>The plugin's copy of a baked part: every LOD's mesh with its atlas uv (TrackExpansion\Assets\file.temesh,
    /// "TEM2": LOD count, then per LOD vertex count, index count, positions, normals, uvs, indices) and the four maps
    /// as RGBA PNGs (top row first, as Texture2D.LoadImage reads them).</summary>
    static void Export(string file, List<(ModuleOverhaul.Models.StereoModel.Mesh Mesh, Vector2[] UV)> lods, Bake.Maps maps)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TrackExpansion", "Assets");
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);
        var counts = new List<string>();
        using (var w = new BinaryWriter(File.Create(Path.Combine(dir, file + ".temesh"))))
        {
            w.Write(0x324D4554); // "TEM2"
            w.Write(lods.Count);
            foreach (var (m, uv) in lods)
            {
                // Vertices shared where position, normal and atlas uv all match.
                var index = new Dictionary<(Vector3, Vector3, Vector2), int>();
                var P = new List<Vector3>(); var N = new List<Vector3>(); var U = new List<Vector2>(); var T = new List<int>();
                for (int i = 0; i < m.T.Count; i++)
                {
                    int v = m.T[i];
                    var key = (m.P[v], m.N[v], uv[v]);
                    if (!index.TryGetValue(key, out int k)) { k = P.Count; index[key] = k; P.Add(m.P[v]); N.Add(m.N[v]); U.Add(uv[v]); }
                    T.Add(k);
                }
                w.Write(P.Count); w.Write(T.Count);
                for (int i = 0; i < P.Count; i++) { w.Write(P[i].X); w.Write(P[i].Y); w.Write(P[i].Z); }
                for (int i = 0; i < P.Count; i++) { w.Write(N[i].X); w.Write(N[i].Y); w.Write(N[i].Z); }
                for (int i = 0; i < P.Count; i++) { w.Write(U[i].X); w.Write(U[i].Y); }
                foreach (int t in T) w.Write(t);
                counts.Add($"{T.Count / 3:N0}");
            }
        }
        foreach (var (name, rgba) in new[] { ("base", maps.Base), ("arm", maps.Arm), ("normal", maps.Normal), ("dpm", maps.Dpm) })
        {
            int s = maps.Size;
            var bgra = new byte[rgba.Length];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int src = 4 * ((s - 1 - y) * s + x), dst = 4 * (y * s + x);
                    bgra[dst] = rgba[src + 2]; bgra[dst + 1] = rgba[src + 1]; bgra[dst + 2] = rgba[src]; bgra[dst + 3] = rgba[src + 3];
                }
            Prerender.Road.RoadProps.SaveBytes(bgra, s, Path.Combine(dir, $"{file}-{name}.png"));
        }
        Console.WriteLine($"{file}: exported LOD triangles {string.Join(" / ", counts)} to {dir}");
    }

    /// <summary>The bake mesh of a design: one vertex per triangle corner, long bands cut into `sectors` angular
    /// sectors round the axle (X) so the strips pack short. Each sector's uv moves by a whole number of rubber tiles,
    /// so the texture stays seamless.</summary>
    static ModuleOverhaul.Models.StereoModel.Mesh Prep(Gear.Mesh g, int sectors)
    {
        var m = new ModuleOverhaul.Models.StereoModel.Mesh();
        for (int i = 0; i < g.T.Count; i++) { int v = g.T[i]; m.P.Add(g.P[v]); m.N.Add(g.N[v]); m.UV.Add(g.UV[v]); m.T.Add(i); }
        m.Sub.AddRange(g.Sub);
        if (sectors > 0)
            for (int t = 0; t < m.T.Count / 3; t++)
            {
                int a = m.T[3 * t], b = m.T[3 * t + 1], cc = m.T[3 * t + 2];
                var n = Vector3.Normalize(Vector3.Cross(m.P[b] - m.P[a], m.P[cc] - m.P[a]));
                if (float.IsNaN(n.X) || MathF.Abs(n.X) > 0.7f) continue;              // faces keep their round charts
                var mid = (m.P[a] + m.P[b] + m.P[cc]) / 3f;
                double ang = Math.Atan2(mid.Z, mid.Y) + Math.PI;
                int k = (int)(ang / (2 * Math.PI) * sectors) % sectors;
                var off = new Vector2(k * 50f * Rubber.TileMetres, 0f);
                foreach (int v in new[] { a, b, cc }) m.UV[v] += off;
            }
        return m;
    }

    /// <summary>
    /// Atlas uv for a lower LOD: each of its triangles finds the LOD 0 triangle it lies on (same finish, facing the
    /// same way, nearest in position and in uv metres), and its corners go through that triangle's chart. The design's
    /// uv metres do not depend on the segment count, so the texture lands where LOD 0 has it.
    /// </summary>
    static Vector2[] Transfer(ModuleOverhaul.Models.StereoModel.Mesh m0, Bake.Charts ch, ModuleOverhaul.Models.StereoModel.Mesh lod, out int clamped)
    {
        const float Cell = 0.01f;
        int n0 = m0.T.Count / 3;
        var cen = new Vector3[n0]; var nrm = new Vector3[n0]; var uvc = new Vector2[n0];
        var grid = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) C(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));
        for (int t = 0; t < n0; t++)
        {
            Vector3 a = m0.P[m0.T[3 * t]], b = m0.P[m0.T[3 * t + 1]], c = m0.P[m0.T[3 * t + 2]];
            var cr = Vector3.Cross(b - a, c - a);
            if (cr.LengthSquared() < 1e-20f) continue;
            nrm[t] = Vector3.Normalize(cr);
            cen[t] = (a + b + c) / 3f;
            uvc[t] = (m0.UV[m0.T[3 * t]] + m0.UV[m0.T[3 * t + 1]] + m0.UV[m0.T[3 * t + 2]]) / 3f;
            var k = C(cen[t]);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(t);
        }
        var uv = new Vector2[lod.P.Count];
        clamped = 0;
        for (int t = 0; t < lod.T.Count / 3; t++)
        {
            int ia = lod.T[3 * t], ib = lod.T[3 * t + 1], ic = lod.T[3 * t + 2];
            Vector3 a = lod.P[ia], b = lod.P[ib], c = lod.P[ic];
            var cr = Vector3.Cross(b - a, c - a);
            var n = cr.LengthSquared() > 1e-20f ? Vector3.Normalize(cr) : Vector3.UnitX;
            var cp = (a + b + c) / 3f;
            var cu = (lod.UV[ia] + lod.UV[ib] + lod.UV[ic]) / 3f;
            int sub = lod.Sub[t];
            int best = -1; float bestScore = float.MaxValue;
            var k0 = C(cp);
            for (int r = 1; r <= 24 && best < 0; r += r < 6 ? 2 : 4)   // big flat faces reduce to a few large triangles
                for (int x = -r; x <= r; x++)
                    for (int y = -r; y <= r; y++)
                        for (int z = -r; z <= r; z++)
                        {
                            if (!grid.TryGetValue((k0.Item1 + x, k0.Item2 + y, k0.Item3 + z), out var l)) continue;
                            foreach (int t0 in l)
                            {
                                if (m0.Sub[t0] != sub) continue;
                                float d = Vector3.Dot(n, nrm[t0]);
                                if (d < 0.3f) continue;
                                float s = Vector3.DistanceSquared(cp, cen[t0]) + Vector2.DistanceSquared(cu, uvc[t0]) + (1f - d) * 1e-4f;
                                if (s < bestScore) { bestScore = s; best = t0; }
                            }
                        }
            if (best < 0) throw new InvalidOperationException($"LOD triangle {t} at {cp} has no LOD 0 triangle under it");
            int chart = ch.Of[best];
            foreach (int v in new[] { ia, ib, ic })
            {
                uv[v] = ch.Map(chart, lod.UV[v]);
                var d = lod.UV[v] - ch.Lo[chart];
                if (ch.Turn[chart]) d = new Vector2(d.Y, d.X);
                var px = ch.At[chart] + d * ch.Scale;
                if (Vector2.Distance(px, uv[v] * ch.Size) > 1.5f) clamped++;
            }
        }
        return uv;
    }

    static void Part(string o, string file, string title, Gear.Mesh[] designs, Func<Vector3, Vector3, bool> tread, int size, Vector3 view, float fit, int sectors, Func<Vector3, Vector3, float> wear = null, Func<Vector3, Vector3, float> grime = null, bool everyFinish = false, string altFile = null, Gear.Mesh[] altDesigns = null)
    {
        var m = Prep(designs[0], sectors);
        // The wear and grime hooks reach the paint, or with `everyFinish` the rubber and steel too (links are mostly
        // steel and rubber); approved parts keep their paint-only bake.
        var finishes = everyFinish
            ? new[] { Paint.With(wear, grime), RubberFinish(tread).With(wear, grime), TrackSteel.With(wear, grime) }
            : new[] { Paint.With(wear, grime), RubberFinish(tread), TrackSteel };
        var (mesh, maps) = BakePreview.Baked(m, finishes, size, title);
        Bake.Unwrap(m, size, out _, out var charts);
        var lods = new List<(ModuleOverhaul.Models.StereoModel.Mesh, Vector2[])> { (m, maps.UV) };
        var lodMeshes = new List<LitMesh> { mesh };
        for (int i = 1; i < designs.Length; i++)
        {
            var li = Prep(designs[i], sectors);
            var uv = Transfer(m, charts, li, out int clamped);
            Console.WriteLine($"{title} LOD {i}: {li.T.Count / 3:N0} triangles, {clamped} corners kept inside their chart");
            lods.Add((li, uv));
            var lm = new LitMesh();
            for (int k = 0; k < li.T.Count; k++) { int v = li.T[k]; lm.P.Add(li.P[v]); lm.N.Add(li.N[v]); lm.UV.Add(uv[v]); }
            for (int t = 0; t < li.T.Count / 3; t++) lm.Material.Add(0);
            lodMeshes.Add(lm);
        }
        Export(file, lods, maps);
        if (altDesigns != null)
        {
            // An alternating mesh sharing this part's one material: its uv carried over from this LOD 0's charts, the same maps.
            var alt = new List<(ModuleOverhaul.Models.StereoModel.Mesh, Vector2[])>();
            foreach (var ad in altDesigns)
            {
                var ai = Prep(ad, sectors);
                alt.Add((ai, Transfer(m, charts, ai, out int ac)));
                Console.WriteLine($"{altFile}: {ai.T.Count / 3:N0} triangles, {ac} corners kept inside their chart");
            }
            Export(altFile, alt, maps);
            var (a0, a0uv) = alt[0];
            var alm = new LitMesh();
            for (int k = 0; k < a0.T.Count; k++) { int v = a0.T[k]; alm.P.Add(a0.P[v]); alm.N.Add(a0.N[v]); alm.UV.Add(a0uv[v]); }
            for (int t = 0; t < a0.T.Count / 3; t++) alm.Material.Add(0);
            Directory.CreateDirectory(Path.Combine(o, altFile));
            LitRenderer.Render(alm, new[] { BakePreview.Material(maps, 0.6f, 0.4f) }, new LitView(view), 600, 600, BgTop, BgBottom, fit).Save(Path.Combine(o, altFile, "in-service.png"));
            LitRenderer.Render(alm, new[] { BakePreview.GrimeView(maps) }, new LitView(view), 600, 600, BgTop, BgBottom, fit).Save(Path.Combine(o, altFile, "grime.png"));
            LitRenderer.Render(alm, new[] { BakePreview.Material(maps, 0.6f, 0.4f) }, new LitView(view * new Vector3(1f, -1f, 1f)), 600, 600, BgTop, BgBottom, fit).Save(Path.Combine(o, altFile, "under.png"));
        }

        string dir = Path.Combine(o, file);
        Directory.CreateDirectory(dir);
        foreach (var (name, bytes, srgb) in new[] { ("base", maps.Base, true), ("arm", maps.Arm, false), ("normal", maps.Normal, false), ("dpm", maps.Dpm, false) })
            BakePreview.Atlas(bytes, size, size).Save(Path.Combine(dir, $"{file}-{name}.png"));

        Image R(LitMaterial mat, Vector3 dir2) => LitRenderer.Render(mesh, new[] { mat }, new LitView(dir2), 600, 600, BgTop, BgBottom, fit);
        // The grime views turn the model over (180° about z) so faces pointing down still get the light from above.
        var turned = new LitMesh { UV = mesh.UV, Material = mesh.Material };
        foreach (var q in mesh.P) turned.P.Add(new Vector3(-q.X, -q.Y, q.Z));
        foreach (var q in mesh.N) turned.N.Add(new Vector3(-q.X, -q.Y, q.Z));
        Image G(Vector3 dir2) => LitRenderer.Render(turned, new[] { BakePreview.GrimeView(maps) }, new LitView(dir2), 600, 600, BgTop, BgBottom, fit);
        var cells = new List<(string, string, Image)>
        {
            ("factory new", "condition 1, no grime", R(BakePreview.Material(maps, 1f, 0f), view)),
            ("in service", "condition 0.6, grime 0.4", R(BakePreview.Material(maps, 0.6f, 0.4f), view)),
            ("hard used", "condition 0.25, grime 0.8", R(BakePreview.Material(maps, 0.25f, 0.8f), view)),
            ("unpainted", "base colour only", R(BakePreview.Material(maps, -1f, 0f), view * new Vector3(-1f, 1f, 1f))),
            ("in service, back", "condition 0.6, grime 0.4", R(BakePreview.Material(maps, 0.6f, 0.4f), view * new Vector3(-1f, 1f, 1f))),
            ("hard used, back", "condition 0.25, grime 0.8", R(BakePreview.Material(maps, 0.25f, 0.8f), view * new Vector3(-1f, 1f, 1f))),
            ("base colour", $"{size} atlas", BakePreview.Atlas(maps.Base, size, 600)),
            ("normal", "grain, cracks, chips", BakePreview.Atlas(NormalRgb(maps.Normal), size, 600)),
            ("occlusion", "ARM red", BakePreview.Atlas(maps.Arm, size, 600, 0)),
            ("wear order", "DPM green: edges first", BakePreview.Atlas(maps.Dpm, size, 600, 1)),
            ("grime", "DPM red", BakePreview.Atlas(maps.Dpm, size, 600, 0)),
            ("grimy, light wear", "condition 0.9, grime 0.5", R(BakePreview.Material(maps, 0.9f, 0.5f), view)),
            ("grime map", "turned over: brown = dirt first", G(view * new Vector3(1f, -1f, 1f))),
            ("grime map, other face", "brown = dirt first", R(BakePreview.GrimeView(maps), view * new Vector3(1f, -1f, 1f))),
        };
        string path = Path.Combine(o, file + ".png");
        LitRenderer.Sheet(path, title + " - baked maps", cells, 4);
        Console.WriteLine("written to " + path);

        // LOD sheet: every LOD in service, from the front and the back, on the same atlas.
        var service = BakePreview.Material(maps, 0.6f, 0.4f);
        var lodCells = new List<(string, string, Image)>();
        for (int i = 0; i < lodMeshes.Count; i++)
            lodCells.Add(($"LOD {i}", $"{lods[i].Item1.T.Count / 3:N0} triangles", LitRenderer.Render(lodMeshes[i], new[] { service }, new LitView(view), 600, 600, BgTop, BgBottom, fit)));
        for (int i = 0; i < lodMeshes.Count; i++)
            lodCells.Add(($"LOD {i}, back", "", LitRenderer.Render(lodMeshes[i], new[] { service }, new LitView(view * new Vector3(-1f, 1f, 1f)), 600, 600, BgTop, BgBottom, fit)));
        string lodPath = Path.Combine(o, file + "-lods.png");
        LitRenderer.Sheet(lodPath, title + " - LODs", lodCells, lodMeshes.Count);
        Console.WriteLine("written to " + lodPath);
    }
}
