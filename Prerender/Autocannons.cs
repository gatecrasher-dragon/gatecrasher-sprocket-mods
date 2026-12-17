using System;
using System.Collections.Generic;
using System.Numerics;

namespace Prerender.Breeches;

/// <summary>
/// The two autocannon breeches. Units are calibres; frame as the game's breech (front face at z = 0, breech
/// back along -z to -(3 + propellant), x across, y up, bore on the z axis). Two groups: Base (static) and
/// Breech (recoils along -z). Neither has a sliding block, and neither has a feed opening: magazines and feed
/// straps may mount on any side. The barrel, the magazine and any other equipment are the player's own parts
/// and are not modelled.
///   Large: a round housing with a mounting flange and gussets stays put; the rectangular box behind it is
///          fixed to the recoil cylinder inside the housing, and the two go back together. A slot down each
///          side of the housing shows the cylinder.
///   Small: a rectangular lower base with a yoke at its front; the long body slides back along the base.
/// Shapes are generic, by eye; nothing is copied from a particular gun.
/// Materials are the cannons' own (BreechArt): black paint in place of the white, worn the same way, and
/// the same machined and polished steel.
/// </summary>
static class Autocannon
{
    public const float LargeTravel = 1.2f, SmallTravel = 0.85f;
    const float Deg = MathF.PI / 180f;

    static readonly Func<Vector3, Vector3> Still = p => p;
    static Func<Vector3, Vector3> Frame(Vector3 o, Vector3 ex, Vector3 ey, Vector3 ez) => p => o + ex * p.X + ey * p.Y + ez * p.Z;

    /// <summary>Part of a ring between two angles, anticlockwise.</summary>
    static List<Vector2> Sector(float rOut, float rIn, float a0, float a1, int seg)
    {
        var o = new List<Vector2>();
        for (int i = 0; i <= seg; i++) { float a = a0 + (a1 - a0) * i / seg; o.Add(new(MathF.Cos(a) * rOut, MathF.Sin(a) * rOut)); }
        for (int i = seg; i >= 0; i--) { float a = a0 + (a1 - a0) * i / seg; o.Add(new(MathF.Cos(a) * rIn, MathF.Sin(a) * rIn)); }
        return o;
    }

    /// <summary>
    /// A box, worn on its open edges as its skin says. hide lists faces to leave out: b bottom, t top, l low x,
    /// r high x, f front (high z), k back.
    /// </summary>
    static void Box(PMesh m, float x0, float x1, float y0, float y1, float z0, float z1, Func<Vector3, Vector3> xf, Skin s, string hide = "")
    {
        var p = new List<Vector2> { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };
        Geo.Extrude(m, p, MathF.Max(z0, z1), MathF.Min(z0, z1), xf, s, !hide.Contains('f'), !hide.Contains('k'),
                    skip: (a, b) => (hide.Contains('b') && a.Y == y0 && b.Y == y0) || (hide.Contains('t') && a.Y == y1 && b.Y == y1) ||
                                    (hide.Contains('l') && a.X == x0 && b.X == x0) || (hide.Contains('r') && a.X == x1 && b.X == x1),
                    rim0: true, rim1: true, corners: true);
    }

    /// <summary>A hex bolt head standing on a surface at a point, along axis.</summary>
    static void Bolt(PMesh m, Vector3 at, Vector3 axis, float r, float h, Func<Vector3, Vector3> xf, Skin s)
    {
        axis = Vector3.Normalize(axis);
        Vector3 u = Vector3.Normalize(Vector3.Cross(MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, axis)), v = Vector3.Cross(axis, u);
        var frame = Frame(at, u, v, axis);
        Geo.Turned(m, 0f, 0f, new[] { (0f, r), (h - 0.02f, r), (h, r * 0.86f) }, 6, p => xf(frame(p)), s, false, true);
    }

    /// <summary>The default breech box (4 x 2 calibres about the bore), as thin bars, for comparing sizes.</summary>
    static void Outline(PMesh m, float depth)
    {
        var s = new Skin(Group.Context, Look.Paint);
        const float t = 0.02f;
        foreach (float x in new[] { -2f, 2f })
            foreach (float y in new[] { -1f, 1f })
                Box(m, x - t, x + t, y - t, y + t, 0f, -depth, Still, s);
        foreach (float z in new[] { 0f, -depth })
        {
            foreach (float y in new[] { -1f, 1f }) Box(m, -2f, 2f, y - t, y + t, z + t, z - t, Still, s);
            foreach (float x in new[] { -2f, 2f }) Box(m, x - t, x + t, -1f, 1f, z + t, z - t, Still, s);
        }
    }

    // ------------------------------------------------------------------ large

    public static readonly (float x0, float x1, float y0, float y1) LargeEnvelope = (-1.5f, 1.5f, -1.15f, 1.55f);

    public static PMesh BuildLarge(float propellant = 4f, float recoil = 0f, bool outline = false)
    {
        var m = new PMesh();
        // Static: black paint (plain where no edge shows, heavy at the slots), bare steel fittings.
        Skin paint = new(Group.Base, Look.Black, 2), plain = new(Group.Base, Look.Black, 0), slots = new(Group.Base, Look.Black, 3);
        Skin fitting = new(Group.Base, Look.Steel, 0);
        // Recoiling: the black box, the polished recoil cylinder and its machined collars.
        Skin box = new(Group.Breech, Look.Black, 2), plate = new(Group.Breech, Look.Black, 1);
        Skin polished = new(Group.Breech, Look.Chrome, 0), machined = new(Group.Breech, Look.Steel, 0);
        float depth = Breech.DefaultBlockDepth + propellant;
        Func<Vector3, Vector3> back = p => p + new Vector3(0f, 0f, -recoil * LargeTravel);

        // ---- The round housing in front: a collar and end plate, a slotted middle, and a plain ring at the
        // back. The slots are the gaps between an upper and a lower half shell.
        const float ro = 1.0f, ri = 0.86f, hole = 0.74f, slot0 = -0.5f, slot1 = -2.0f, housing = -2.5f, slotHalf = 22.5f * Deg;
        Geo.Turned(m, 0f, 0f, new[]
        {
            (slot0, ro), (-0.28f, ro), (-0.22f, ro + 0.06f), (0f, ro + 0.06f), (0f, hole), (-0.12f, hole), (-0.12f, ri), (slot0, ri), (slot0, ro),
        }, 24, Still, paint, false, false, rings: new[] { (3, true, true, 2), (4, true, false, 2) });
        // Each shell's long edges are the slots' edges: the most worn paint on the gun.
        Func<Vector2, Vector2, int> slotEdge = (p, q) => p.Length() < ri + 0.01f && q.Length() < ri + 0.01f ? 0 : 3;
        Geo.Extrude(m, Sector(ro, ri, slotHalf, MathF.PI - slotHalf, 9), slot0, slot1, Still, slots, false, false, corners: true, wearAt: slotEdge);
        Geo.Extrude(m, Sector(ro, ri, MathF.PI + slotHalf, MathF.Tau - slotHalf, 9), slot0, slot1, Still, slots, false, false, corners: true, wearAt: slotEdge);
        Geo.Turned(m, 0f, 0f, new[] { (housing, ro), (slot1, ro), (slot1, ri), (housing, ri) }, 24, Still, plain, false, false);

        // ---- The recoil cylinder inside, seen through the slots: it carries the barrel, the box is fixed to its
        // rear, and the two slide back together, so more of it shows between housing and box in recoil. Its
        // collars make the movement show.
        Geo.Turned(m, 0f, 0f, new[] { (0f, 0.62f), (-2.7f, 0.62f) }, 16, back, polished, true, false);
        foreach (float z in new[] { -0.35f, -0.95f, -1.55f })
            Geo.Turned(m, 0f, 0f, new[] { (z, 0.62f), (z, 0.70f), (z - 0.2f, 0.70f), (z - 0.2f, 0.62f) }, 16, back, machined, false, false);
        // A plain guide tube under it stays put, so the slots never show an empty housing when it has gone back.
        Geo.Turned(m, 0f, 0f, new[] { (-0.12f, 0.5f), (housing, 0.5f) }, 12, Still, fitting, false, false);

        // ---- The mount: a flange across the back of the housing with two gussets on each side.
        const float flange = -2.3f;
        Geo.Extrude(m, Geo.RoundRect(1.5f, 1.05f, 0.2f, 1), flange, housing, Still, paint, rim0: true, rim1: true, corners: true);
        var gusset = new List<Vector2> { new(0.80f, flange), new(1.45f, flange), new(0.80f, -1.25f) };
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in new[] { -1f, 1f })
            {
                Geo.Extrude(m, gusset, 0.05f, -0.05f, Frame(new Vector3(0f, sy * 0.55f, 0f), new Vector3(sx, 0f, 0f), Vector3.UnitZ, Vector3.UnitY), paint,
                            skip: (p, q) => !(p == gusset[1] && q == gusset[2]), rim0: true, rim1: true);
                Bolt(m, new Vector3(sx * 1.27f, sy * 0.80f, flange), Vector3.UnitZ, 0.13f, 0.10f, Still, fitting);
            }

        // ---- The box behind, on the end of the recoil cylinder: it recoils. Only this stretches with the
        // propellant. It sits just clear of the flange.
        const float boxFront = housing - 0.05f;
        float end = -depth + 0.3f, length = boxFront - end;
        Geo.Extrude(m, Geo.RoundRect(0.95f, 1.35f, 0.1f, 1, 0f, 0.2f), boxFront, end, back, box, true, false, rim0: true, corners: true);
        float cover0 = boxFront - 0.35f, cover1 = cover0 - MathF.Min(1.7f, length - 0.8f);
        if (cover1 < cover0 - 0.4f)
            foreach (float sx in new[] { -1f, 1f })
            {
                Box(m, sx > 0 ? 0.95f : -1.0f, sx > 0 ? 1.0f : -0.95f, -0.55f, 0.85f, cover0, cover1, back, plate, sx > 0 ? "l" : "r");
                foreach (float z in new[] { cover0 - 0.15f, cover1 + 0.15f })
                    foreach (float y in new[] { -0.40f, 0.70f })
                        Bolt(m, new Vector3(sx * 1.0f, y, z), new Vector3(sx, 0f, 0f), 0.09f, 0.06f, back, machined);
            }
        Geo.Extrude(m, Geo.RoundRect(1.0f, 1.4f, 0.1f, 1, 0f, 0.2f), end, end - 0.1f, back, box, rim1: true, corners: true);
        Geo.Turned(m, 0f, 0f, new[] { (end - 0.1f, 0.5f), (-depth + 0.04f, 0.5f), (-depth, 0.44f) }, 16, back, box, false, true, rings: new[] { (1, true, true, 2) });

        if (outline) Outline(m, depth);
        m.Finish();
        return m;
    }

    // ------------------------------------------------------------------ small

    public static readonly (float x0, float x1, float y0, float y1) SmallEnvelope = (-1.3f, 1.3f, -1.45f, 1.15f);

    public static PMesh BuildSmall(float propellant = 4f, float recoil = 0f, bool outline = false)
    {
        var m = new PMesh();
        // Static: black paint, heavy on the rails the body runs between; a machined way under the body; steel fittings.
        Skin paint = new(Group.Base, Look.Black, 2), rail = new(Group.Base, Look.Black, 3);
        Skin sleeve = new(Group.Base, Look.Steel, 2), fitting = new(Group.Base, Look.Steel, 0);
        // Recoiling: the black body, its polished front tube, a bare steel cocking lug.
        Skin body = new(Group.Breech, Look.Black, 2), rib = new(Group.Breech, Look.Black, 1);
        Skin polished = new(Group.Breech, Look.Chrome, 0), lug = new(Group.Breech, Look.Steel, 3);
        float depth = Breech.DefaultBlockDepth + propellant;
        Func<Vector3, Vector3> back = p => p + new Vector3(0f, 0f, -recoil * SmallTravel);

        // ---- Base: a rectangular bed with a rail along each side, and a yoke at the front that holds the
        // barrel and the sleeve the body's tube slides in. The bed's top is the way the body slides on.
        const float bx = 1.3f, by0 = -1.45f, by1 = -0.6f, c = 0.12f, yoke = -0.6f;
        float bed = -depth + 0.5f;
        Func<Vector2, Vector2, bool> top = (p, q) => p.Y == by1 && q.Y == by1;
        Geo.Extrude(m, new List<Vector2> { new(-bx + c, by0), new(bx - c, by0), new(bx, by0 + c), new(bx, by1), new(-bx, by1), new(-bx, by0 + c) }, 0f, bed, Still, paint,
                    lookAt: (p, q) => top(p, q) ? Look.Steel : null, rim0: true, rim1: true, corners: true, wearAt: (p, q) => top(p, q) ? 0 : 2);
        Box(m, 0.92f, bx, by1, -0.28f, yoke, bed, Still, rail, "bf");
        Box(m, -bx, -0.92f, by1, -0.28f, yoke, bed, Still, rail, "bf");
        var arch = new List<Vector2> { new(-bx, by1), new(bx, by1), new(bx, 0.5f), new(0.75f, 1.15f), new(-0.75f, 1.15f), new(-bx, 0.5f) };
        Geo.Extrude(m, arch, 0f, yoke, Still, paint, skip: top, rim0: true, rim1: true, corners: true);
        Geo.Turned(m, 0f, 0f, new[] { (-0.8f, 0.58f), (-0.95f, 0.58f), (-0.95f, 0.72f), (yoke, 0.72f) }, 24, Still, sleeve, false, false, rings: new[] { (2, true, true, 2) });
        foreach (float sx in new[] { -1f, 1f })
            foreach (float f in new[] { 0.2f, 0.5f, 0.8f })
                Bolt(m, new Vector3(sx * bx, -1.0f, bed * f), new Vector3(sx, 0f, 0f), 0.12f, 0.08f, Still, fitting);

        // ---- Body: slides back along the bed between the rails. A tube at its front runs inside the yoke's
        // sleeve, so more of it shows as the body goes back.
        const float front = -1.0f;
        float rear = -depth + 0.35f, length = front - rear;
        var outlineBody = new List<Vector2> { new(-0.9f, by1), new(0.9f, by1), new(0.9f, 0.85f), new(0.65f, 1.1f), new(-0.65f, 1.1f), new(-0.9f, 0.85f) };
        Geo.Extrude(m, outlineBody, front, rear, back, body, rim0: true, rim1: true, corners: true, wearAt: (p, q) => top(p, q) ? 0 : 2);
        Geo.Turned(m, 0f, 0f, new[] { (front, 0.56f), (-0.06f, 0.56f) }, 24, back, polished, false, false);
        Geo.Turned(m, 0f, 0.15f, new[] { (rear, 0.46f), (-depth + 0.05f, 0.46f), (-depth, 0.40f) }, 16, back, body, false, true, rings: new[] { (1, true, true, 2) });
        float rib0 = front - 0.4f, rib1 = rib0 - length * 0.5f;
        Box(m, 0.9f, 0.95f, -0.05f, 0.30f, rib0, rib1, back, rib, "l");
        Box(m, -0.95f, -0.9f, -0.05f, 0.30f, rib0, rib1, back, rib, "r");
        Box(m, 0.95f, 1.15f, 0.0f, 0.25f, rib1 + 0.3f, rib1 + 0.05f, back, lug, "l");     // cocking lug

        if (outline) Outline(m, depth);
        m.Finish();
        return m;
    }
}
