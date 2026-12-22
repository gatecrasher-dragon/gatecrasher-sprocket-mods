using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Carousel autoloaders (System.Numerics only: compiled into the plugin and into Prerender), built to the gun's
    /// round and the size the player gives the part, holding as many rounds as fit.
    /// T72: cassettes laid radially round the floor, each a projectile in the lower tier with its charge flat above it.
    /// T64: L-shaped cassettes: projectiles laid radially on the floor running out under their charges, which stand
    /// upright round the rim on a shelf, held in spring clips; the centre stays open.
    /// Both: the carousel floor turns on rollers inside a fixed race with a ring gear, driven by a motor and gearbox; a
    /// slip-ring hub at the centre; T72: a lift at the loading station (+z) from the carousel to the breech height, a roller carriage with a tray
    /// and a chain rammer; T64: a swing arm on a pedestal near the middle, the rammer on a mast. Origin: carousel floor centre; y up; metres.
    /// Subs: the autoloader palette (Bake.Autoloader), names below.
    /// </summary>
    internal static class AutoloaderModel
    {
        internal enum Variant { T72, T64, T64Double }   // T64Double: preview of a two-tier T64 (a possibility for later)

        // Palette slots (Bake.Autoloader).
        internal const int Paint = Body, Cable = Black, Metal = Steel, FloorPaint = Dark, Oxide = Red, ShellGreen = Green,
            Plastic = Amber, Stencil = White, Copper = Brass, CassettePaint = Olive, Band = Yellow, Case = Light, Buffer = Rubber, BlueGreen = 17;

        /// <summary>The gun's round: calibre, projectile and charge length (m).
        /// Necked: the charge case is bottlenecked (Ammo Overhaul's per-slot setting): a body BodyCal calibres wide, a
        /// shoulder and a calibre-wide neck at the projectile end; a straight case is as wide as the projectile.</summary>
        internal struct Round { public float Cal, Proj, Charge, Inset; public bool Necked; public float BodyCal, ShoulderCal, NeckCal; }

        internal static readonly Round Sample125 = new() { Cal = 0.125f, Proj = 0.68f, Charge = 0.52f };
        internal static readonly Round Sample125Necked = new() { Cal = 0.125f, Proj = 0.68f, Charge = 0.52f, Necked = true, BodyCal = 1.35f, ShoulderCal = 0.35f, NeckCal = 0.5f };

        private const float Floor = 0.02f;
        internal const float FloorHeight = Floor;
        private const int Ring = 72;

        /// <summary>Animation rig: the model is one mesh whose triangles are grouped into moving parts by marks (a part name
        /// and the first triangle it covers), plus the points the parts move about. Built only by BuildRig.</summary>
        internal sealed class RigInfo
        {
            public readonly List<(string Part, int Tri)> Marks = new();
            public int Target = -1;
            // T64 arm: pivot, rest and top grip (the cassette hinge). T72: lift column z. Both: ramming line height, breech
            // mouth z (rounds rammed toward -z), rammer housing z (chain runs from it toward -z).
            public Vector3 Pivot, Grip0, Grip1, Hinge, ChargePivot; public float HingeOffset;
            public float RamY, BreechZ, HousingZ, CarriageY, RingY;
        }
        /// <summary>BuildRig target that marks every cassette ("cas" + seat) and charge holder ("hol" + seat) apart (the game's animation).</summary>
        internal const int Split = -2;
        [ThreadStatic] private static RigInfo rig;
        private static void Mark(Mesh m, string part) { if (rig != null) rig.Marks.Add((part, m.T.Count / 3)); }

        /// <summary>The model with its parts marked for animation; target is the cassette (seat index) to be loaded.</summary>
        internal static Mesh BuildRig(Variant v, Round r, float radius, float liftHeight, int target, out RigInfo info)
        {
            rig = new RigInfo { Target = target };
            try { var m = Build(v, r, radius, liftHeight); info = rig; return m; }
            finally { rig = null; }
        }

        internal static float ChargeDia(Round r) => r.Cal * (r.Necked ? Math.Max(1f, r.BodyCal) : 1.04f);   // straight: calibre plus the stub rim
        internal static float Slot(Round r) => r.Cal * 1.2f;               // tier height
        internal static float Width(Round r) => r.Cal * 1.05f;             // tangential room per projectile (thin cassette walls)
        internal static float ChargeRoom(Round r) => ChargeDia(r) * 1.03f;
        internal static int Tiers(Variant v) => v == Variant.T64Double ? 2 : 1;
        private static bool IsT64(Variant v) => v != Variant.T72;

        /// <summary>Rounds that fit a carousel of this outer radius.</summary>
        internal static int Capacity(Variant v, Round r, float radius) => Layout(v, r, Inner(radius), out _, out _);

        /// <summary>The turning floor's radius inside a part of this radius: the fixed race is the part's outer wall, and
        /// everything, moving or not, stays inside the part's cylinder.</summary>
        internal static float Inner(float radius) => radius - 0.05f;

        /// <summary>
        /// Rounds lie radially, so they crowd toward the centre: the limit is the circumference where each round's full width
        /// starts (the projectile's body behind its nose; T72 also the charge's body in the upper tier). T64 is an L-shaped
        /// cassette: the projectile runs out under its upright charge, the charges ring the rim.
        /// </summary>
        private static int Layout(Variant v, Round r, float radius, out int lower, out int upper)
        {
            lower = upper = 0;
            float r1 = radius - 0.03f, len = Math.Max(r.Proj, v == Variant.T72 ? r.Charge : 0f), r0 = r1 - len;
            if (r0 < 0.08f) return 0;
            int n = (int)MathF.Floor(2f * MathF.PI * (r0 + Nose(r)) / Width(r));
            if (v == Variant.T72) n = Math.Min(n, (int)MathF.Floor(2f * MathF.PI * (r1 - r.Charge + NeckEnd(r)) / ChargeRoom(r)));
            int total = n * Tiers(v);
            if (IsT64(v)) total = Math.Min(total, (int)MathF.Floor(2f * MathF.PI * ChargeRadius(r, radius) / ChargeRoom(r)));
            lower = Math.Min(n, total); upper = total - lower;
            return Math.Max(0, total);
        }

        /// <summary>Length of a necked charge's neck and shoulder (narrower than its body); 0 for a straight case.</summary>
        internal static float NeckEnd(Round r) => r.Necked ? Math.Min(r.ShoulderCal * r.Cal, r.Charge * 0.25f) + Math.Min(r.NeckCal * r.Cal, r.Charge * 0.25f) : 0f;

        internal static float ChargeRadius(Round r, float radius) => radius - ChargeDia(r) * 0.5f - 0.02f;

        internal static float Nose(Round r) => Math.Min(r.Cal * 1.4f, r.Proj * 0.35f);

        /// <summary>Carousel height (m) without the lift column.</summary>
        internal static float Height(Variant v, Round r) => v == Variant.T72 ? Floor + Slot(r) * 2f + 0.03f : Floor + Slot(r) * Tiers(v) + r.Charge + 0.03f;

        internal static Mesh Build(Variant v, Round r, float radius, float liftHeight)
        {
            radius = Inner(radius);
            var m = new Mesh();
            int total = Layout(v, r, radius, out int lower, out int upper);
            float len = Math.Max(r.Proj, v == Variant.T72 ? r.Charge : 0f);
            float r1 = radius - 0.03f, r0 = r1 - len, s = Slot(r), fw = Width(r) * 0.98f;
            Base(m, v, r, radius, r0);
            int number = 1;
            for (int tier = 0; tier < 2; tier++)
            {
                int n = tier == 0 ? lower : upper;
                float y0 = Floor + tier * s;
                for (int i = 0; i < n; i++)
                {
                    float a = (i + 0.5f + tier * 0.5f) / n * MathF.PI * 2f;
                    var dir = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
                    var side = new Vector3(dir.Z, 0f, -dir.X);
                    float top = y0 + (v == Variant.T72 ? 2f : 1f) * s;
                    Mark(m, rig == null ? "carousel" : rig.Target == Split ? "cas" + (number - 1) : rig.Target == number - 1 ? "tray" : "carousel");
                    Cassette(m, dir, side, r0 + Nose(r) * 0.6f, r1 + 0.01f, fw, y0, top, v == Variant.T72, number++);
                }
            }
            if (IsT64(v)) ChargeRing(m, v, r, radius, total);
            Lift(m, v, r, radius, liftHeight);
            return m;
        }

        /// <summary>Where one round sits: the projectile from its nose to its base, the charge from its projectile end
        /// (neck) to its base, in the model's frame. Ammo Overhaul's rack meshes for the ammo type are drawn along these.</summary>
        internal struct Seat { public Vector3 Nose, Base, ChargeTip, ChargeBase; public int Index; }

        /// <summary>The seats of every round, in cassette order: index 0 is the first cassette clockwise from the lift.</summary>
        internal static List<Seat> Seats(Variant v, Round r, float radius)
        {
            radius = Inner(radius);
            var seats = new List<Seat>();
            int total = Layout(v, r, radius, out int lower, out int upper);
            float len = Math.Max(r.Proj, v == Variant.T72 ? r.Charge : 0f), r1 = radius - 0.03f, r0 = r1 - len, s = Slot(r);
            float cr = ChargeRadius(r, radius), cb = Floor + s * Tiers(v);
            int k = 0;
            for (int tier = 0; tier < 2; tier++)
            {
                int n = tier == 0 ? lower : upper;
                float y0 = Floor + tier * s;
                for (int i = 0; i < n; i++)
                {
                    float a = (i + 0.5f + tier * 0.5f) / n * MathF.PI * 2f;
                    var dir = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
                    var py = new Vector3(0, y0 + s * 0.5f, 0);
                    var seat = new Seat { Nose = dir * r0 + py, Base = dir * (r0 + r.Proj) + py, Index = k };
                    if (v == Variant.T72)
                    {
                        var cy = new Vector3(0, y0 + s * 1.5f, 0);
                        seat.ChargeTip = dir * (r1 - r.Charge) + cy; seat.ChargeBase = dir * r1 + cy;
                    }
                    else
                    {
                        // T64: the charge stands in the rim ring at the same index, its stub case up (the cassette unfolds
                        // about its hinge into projectile then charge, stub last).
                        float ca = (k + 0.5f) / total * MathF.PI * 2f;
                        var c = new Vector3(MathF.Sin(ca) * cr, 0f, MathF.Cos(ca) * cr);
                        seat.ChargeTip = c + new Vector3(0, cb, 0); seat.ChargeBase = c + new Vector3(0, cb + r.Charge, 0);
                    }
                    seats.Add(seat); k++;
                }
            }
            return seats;
        }

        // ---------------------------------------------------------------- base

        private static void Base(Mesh m, Variant v, Round r, float radius, float r0)
        {
            // Turning floor plate, its rim turned down, radial stiffeners showing between the cassettes at the rim.
            Mark(m, "carousel");
            m.Current = FloorPaint;
            B.YCylinder(m, Vector2.Zero, radius, radius, 0f, Floor, Ring);
            B.YDisc(m, Vector2.Zero, 0f, radius, Floor, Ring);
            B.YDisc(m, Vector2.Zero, 0f, radius, 0f, Ring);
            Mark(m, "static");
            // Fixed outer race: an L-section ring standing outside the floor, its ring gear teeth on the inside lip.
            float ro = radius + 0.012f, rt = radius + 0.046f, h = Floor + 0.045f;
            m.Current = BlueGreen;
            B.YCylinder(m, Vector2.Zero, rt, rt, -0.02f, h, Ring);
            B.YCylinder(m, Vector2.Zero, ro + 0.02f, ro + 0.02f, -0.02f, h, Ring);
            B.YDisc(m, Vector2.Zero, ro + 0.02f, rt, h, Ring);
            B.YDisc(m, Vector2.Zero, ro, rt, -0.02f, Ring);
            m.Current = Oxide;
            int teeth = (int)(2f * MathF.PI * ro / 0.022f);
            for (int i = 0; i < teeth; i++)
            {
                float a = i / (float)teeth * MathF.PI * 2f;
                var d = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)); var sd = new Vector3(d.Z, 0f, -d.X);
                OBox(m, d * ro + new Vector3(0, -0.02f, 0), d * (ro + 0.02f) + new Vector3(0, -0.02f, 0), sd, 0.01f, 0.022f);
            }
            // Support rollers under the floor rim, seen between the floor and the race.
            m.Current = Metal;
            for (int i = 0; i < 24; i++)
            {
                float a = (i + 0.5f) / 24f * MathF.PI * 2f;
                var d = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)); var sd = new Vector3(d.Z, 0f, -d.X);
                var c = d * (radius - 0.01f) + new Vector3(0, -0.012f, 0);
                B.Tube(m, c - sd * 0.015f, c + sd * 0.015f, 0.012f, 10);
            }
            // Drive under the floor at 120 degrees, inside the race: a gearbox hung from the race with its pinion up on the
            // ring gear, the motor lying along the race, its junction box and the cable between them.
            float da = MathF.PI * 2f / 3f;
            var dd = new Vector3(MathF.Sin(da), 0f, MathF.Cos(da)); var ds = new Vector3(dd.Z, 0f, -dd.X);
            var gb = dd * (ro - 0.03f) + new Vector3(0, -0.07f, 0);
            m.Current = Paint;
            OBox(m, gb - dd * 0.045f, gb + dd * 0.045f, ds, 0.1f, 0.05f);                                                    // gearbox
            m.Current = Metal;
            var ma = gb + new Vector3(0, 0.025f, 0);
            B.Tube(m, ma + ds * 0.05f, ma + ds * 0.21f, 0.034f, 16);                                                              // motor
            m.Current = Paint;
            for (int k = 0; k < 4; k++) B.Tube(m, ma + ds * (0.08f + k * 0.035f), ma + ds * (0.088f + k * 0.035f), 0.04f, 16);      // fins
            m.Current = FloorPaint;
            B.Tube(m, ma + ds * 0.21f, ma + ds * 0.22f, 0.036f, 16);
            var jb = gb - ds * 0.12f;
            m.Current = Paint;
            OBox(m, jb - dd * 0.03f, jb + dd * 0.03f, ds, 0.07f, 0.05f);
            m.Current = Cable;
            Sweep(m, new List<Vector3> { ma + ds * 0.17f + new Vector3(0, -0.03f, 0), gb + new Vector3(0, -0.012f, 0) + ds * 0.06f, gb - ds * 0.06f + new Vector3(0, -0.012f, 0), jb + new Vector3(0, 0.001f, 0) }, 0.006f, 8);
            m.Current = Metal;
            B.YCylinder(m, new Vector2(dd.X * (ro - 0.03f), dd.Z * (ro - 0.03f)), 0.03f, 0.03f, -0.02f, 0f, 16);                // pinion
            // Hub: a column with the slip-ring housing and a bolted cover.
            Mark(m, "carousel");
            float hub = Math.Max(0.07f, Math.Min(0.16f, r0 * (IsT64(v) ? 0.35f : 0.55f)));
            m.Current = Metal;
            B.YCylinder(m, Vector2.Zero, hub * 0.55f, hub * 0.55f, Floor, Floor + 0.16f, 20);
            m.Current = BlueGreen;
            B.YCylinder(m, Vector2.Zero, hub, hub, Floor, Floor + 0.07f, 28);
            B.YDisc(m, Vector2.Zero, hub * 0.55f, hub, Floor + 0.07f, 28);
            m.Current = Cable;
            B.YCylinder(m, Vector2.Zero, hub * 0.6f, hub * 0.6f, Floor + 0.16f, Floor + 0.2f, 20);
            B.YDisc(m, Vector2.Zero, 0f, hub * 0.6f, Floor + 0.2f, 20);
            m.Current = Metal;
            for (int i = 0; i < 8; i++)
            {
                float a = i / 8f * MathF.PI * 2f;
                var c = new Vector2(MathF.Sin(a), MathF.Cos(a)) * hub * 0.8f;
                B.YCylinder(m, c, 0.007f, 0.007f, Floor + 0.07f, Floor + 0.078f, 6);
                B.YDisc(m, c, 0f, 0.007f, Floor + 0.078f, 6);
            }
        }

        // ---------------------------------------------------------------- cassettes and rounds

        /// <summary>A cassette along dir from radius ra to rb: a tray floor per tier, side straps, open end frames, a grey
        /// plastic nose cradle, a spring latch at the outer end and a number plate.</summary>
        private static void Cassette(Mesh m, Vector3 dir, Vector3 side, float ra, float rb, float w, float y0, float y1, bool twoTier, int number)
        {
            float t = 0.005f, tierH = twoTier ? (y1 - y0) * 0.5f : y1 - y0;
            m.Current = CassettePaint;
            for (int k = 0; k < (twoTier ? 2 : 1); k++)
            {
                float yb = y0 + k * tierH;
                OBox(m, dir * ra + new Vector3(0, yb, 0), dir * rb + new Vector3(0, yb, 0), side, w * 0.7f, 0.004f);   // tray floor
                foreach (float sx in new[] { -1f, 1f })
                {
                    var o = side * sx * (w * 0.5f - t * 0.5f);
                    OBox(m, dir * ra + o + new Vector3(0, yb + tierH * 0.35f, 0), dir * rb + o + new Vector3(0, yb + tierH * 0.35f, 0), side, t, 0.02f);   // side strap
                }
            }
            foreach (float rr in new[] { ra, rb - t })
            {
                foreach (float sx in new[] { -1f, 1f })
                {
                    var o = side * sx * (w * 0.5f - 0.0125f);
                    OBox(m, dir * rr + o + new Vector3(0, y0, 0), dir * (rr + t) + o + new Vector3(0, y0, 0), side, 0.025f, y1 - y0);
                }
                OBox(m, dir * rr + new Vector3(0, y1 - 0.02f, 0), dir * (rr + t) + new Vector3(0, y1 - 0.02f, 0), side, w, 0.02f);
                if (twoTier) OBox(m, dir * rr + new Vector3(0, y0 + tierH - 0.01f, 0), dir * (rr + t) + new Vector3(0, y0 + tierH - 0.01f, 0), side, w, 0.02f);
            }
            // Nose cradle: a grey plastic V block on the tray floor near the inner end.
            m.Current = Plastic;
            OBox(m, dir * (ra + 0.02f) + new Vector3(0, y0 + 0.004f, 0), dir * (ra + 0.06f) + new Vector3(0, y0 + 0.004f, 0), side, w * 0.6f, tierH * 0.22f);
            // Spring latch over the outer end: a steel catch and its pin.
            m.Current = Metal;
            OBox(m, dir * (rb - 0.03f) + new Vector3(0, y1, 0), dir * (rb + 0.004f) + new Vector3(0, y1, 0), side, 0.03f, 0.012f);
            B.Tube(m, dir * (rb - 0.015f) + side * 0.02f + new Vector3(0, y1 + 0.006f, 0), dir * (rb - 0.015f) - side * 0.02f + new Vector3(0, y1 + 0.006f, 0), 0.004f, 8);
            // Number plate on the outer end frame: white plate, dark digits as bars.
            m.Current = Stencil;
            var pc = dir * (rb + 0.0012f) + new Vector3(0, y1 - 0.05f, 0);
            OBox(m, pc - side * 0.022f, pc + side * 0.022f, dir, 0.002f, 0.026f);
            m.Current = Cable;
            int digits = number >= 10 ? 2 : 1;
            for (int d = 0; d < digits; d++)
            {
                var dc = pc + dir * 0.0012f + side * ((d - (digits - 1) * 0.5f) * 0.014f) + new Vector3(0, 0.005f, 0);
                OBox(m, dc - side * 0.0035f, dc + side * 0.0035f, dir, 0.0012f, 0.016f);
            }
        }

        /// <summary>T64: each cassette's charge holder stands upright on the outer end of its projectile tray, joined to the
        /// tray by a hinge: when the lift arm takes the cassette the projectile noses up and, as the arm climbs, the two
        /// halves unfold about the hinge into one line for a single ram stroke. Each holder is a base cup, a spine and two
        /// spring clips; the holders rest on a ribbed shelf ring over the projectile bases.</summary>
        private static void ChargeRing(Mesh m, Variant v, Round r, float radius, int total)
        {
            float cd = ChargeDia(r), cr = ChargeRadius(r, radius), cb = Floor + Slot(r) * Tiers(v), ri = radius - cd - 0.03f;
            float body = cd * 0.5f * 0.95f;
            Mark(m, "carousel");
            m.Current = BlueGreen;
            B.YCylinder(m, Vector2.Zero, radius - 0.004f, radius - 0.004f, cb - 0.015f, cb, Ring);
            B.YCylinder(m, Vector2.Zero, ri, ri, cb - 0.015f, cb, Ring);
            B.YDisc(m, Vector2.Zero, ri, radius - 0.004f, cb, Ring);
            B.YDisc(m, Vector2.Zero, ri, radius - 0.004f, cb - 0.015f, Ring);
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * MathF.PI * 2f;
                var d = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)); var sd = new Vector3(d.Z, 0f, -d.X);
                OBox(m, d * ri + new Vector3(0, cb - 0.05f, 0), d * (radius - 0.004f) + new Vector3(0, cb - 0.05f, 0), sd, 0.008f, 0.035f);   // shelf rib
                var c = new Vector2(d.X, d.Z) * (radius - 0.014f);
                B.YCylinder(m, c, 0.01f, 0.01f, Floor, cb - 0.05f, 8);                                                                       // post
            }
            for (int i = 0; i < total; i++)
            {
                float a = (i + 0.5f) / total * MathF.PI * 2f;
                var d = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)); var sd = new Vector3(d.Z, 0f, -d.X);
                Mark(m, rig == null ? "carousel" : rig.Target == Split ? "hol" + i : rig.Target == i ? "holder" : "carousel");
                var c = new Vector2(d.X, d.Z) * cr;
                var cc = new Vector3(c.X, 0f, c.Y);
                // Hinge: two knuckles and the pin across the cassette at the holder's inner foot.
                var hp = cc - d * (body + 0.012f) + new Vector3(0, cb - 0.006f, 0);
                m.Current = Metal;
                B.Tube(m, hp - sd * cd * 0.42f, hp + sd * cd * 0.42f, 0.005f, 8);
                m.Current = CassettePaint;
                foreach (float sx in new[] { -1f, 1f })
                    B.Tube(m, hp + sd * sx * cd * 0.38f, hp + sd * sx * cd * 0.22f, 0.011f, 10);
                // Base cup.
                B.YCylinder(m, c, body + 0.006f, body + 0.006f, cb, cb + 0.03f, 18);
                B.YCylinder(m, c, body + 0.001f, body + 0.001f, cb + 0.004f, cb + 0.03f, 18);
                B.YDisc(m, c, body + 0.001f, body + 0.006f, cb + 0.03f, 18);
                B.YDisc(m, c, 0f, body + 0.006f, cb, 18);
                B.YDisc(m, c, 0f, body + 0.001f, cb + 0.004f, 18);
                // Spine on the outer side, from the cup to the upper clip.
                float top = cb + r.Charge * 0.8f;
                OBox(m, cc + d * (body + 0.001f) + new Vector3(0, cb, 0), cc + d * (body + 0.009f) + new Vector3(0, cb, 0), sd, cd * 0.32f, top + 0.018f - cb);
                // Two spring clips round the body, their tails riveted to the spine.
                m.Current = Metal;
                foreach (float y in new[] { cb + r.Charge * 0.35f, top })
                {
                    B.YCylinder(m, c, body + 0.004f, body + 0.004f, y, y + 0.016f, 18);
                    B.YCylinder(m, c, body + 0.001f, body + 0.001f, y, y + 0.016f, 18);
                    B.YDisc(m, c, body + 0.001f, body + 0.004f, y + 0.016f, 18);
                    B.YDisc(m, c, body + 0.001f, body + 0.004f, y, 18);
                    B.Tube(m, cc + d * (body + 0.009f) + new Vector3(0, y + 0.008f, 0), cc + d * (body + 0.013f) + new Vector3(0, y + 0.008f, 0), 0.004f, 6);
                }
            }
        }

        // ---------------------------------------------------------------- lift and rammer

        /// <summary>The lift at the loading station (+z). Below the turret ring everything stays inside the part's
        /// cylinder; above it (inside the turret) the round may stand out behind the breech.
        /// T72: two channel rails on the race outside the cassettes, a carriage whose forks lift the whole cassette straight
        /// up, and the chain rammer behind the cassette's outer end at the ramming line (above the ring): projectile, then
        /// (the cassette dropped one tier) the charge. T64: a telescoping arm (Arm).</summary>
        private static void Lift(Mesh m, Variant v, Round r, float radius, float liftHeight)
        {
            float ring = Height(v, r) + 0.1f;
            float h = Math.Max(liftHeight, ring + (IsT64(v) ? ChargeDia(r) + 0.1f : 0.35f));
            if (rig != null) rig.RingY = ring;
            if (IsT64(v)) { Arm(m, r, radius, h); return; }
            float s = Slot(r), w = Width(r) * 1.6f, z = radius + 0.02f, r1 = radius - 0.03f, len = Math.Max(r.Proj, r.Charge), r0 = r1 - len;
            float ry = h - 0.17f, zh = r1 + 0.03f;
            Mark(m, "static");
            m.Current = BlueGreen;
            foreach (float sx in new[] { -1f, 1f })
            {
                float x0 = sx * w * 0.5f;
                var a = new Vector3(x0, Floor + 0.045f, z); var b = new Vector3(x0, h, z);
                Beam(m, a, b, Vector3.UnitX, 0.008f, 0.03f);
                foreach (float fz in new[] { -0.013f, 0.013f })
                    Beam(m, a + new Vector3(-sx * 0.012f, 0, fz), b + new Vector3(-sx * 0.012f, 0, fz), Vector3.UnitX, 0.024f, 0.004f);
            }
            Box(m, BlueGreen, -w * 0.5f - 0.02f, h - 0.025f, z - 0.015f, w * 0.5f + 0.02f, h + 0.025f, z + 0.015f);   // head beam
            m.Current = Metal;
            B.Tube(m, new Vector3(-0.04f, h + 0.025f, z), new Vector3(-0.04f, h + 0.045f, z), 0.012f, 10);   // limit switch
            // Rammer behind the cassette's outer end at the ramming line, hung from the head beam.
            Box(m, BlueGreen, -0.012f, ry + 0.06f, z - 0.01f, 0.012f, h - 0.025f, zh + 0.08f);
            Box(m, BlueGreen, -0.09f, ry - 0.1f, zh, 0.09f, ry + 0.06f, zh + 0.16f);
            m.Current = Metal;
            B.Tube(m, new Vector3(-0.092f, ry, zh + 0.08f), new Vector3(0.092f, ry, zh + 0.08f), 0.022f, 14);
            var mo = new Vector3(0.09f, ry - 0.02f, zh + 0.1f);
            B.Tube(m, mo, mo + new Vector3(0.18f, 0, 0), 0.05f, 18);
            m.Current = Paint;
            for (int k = 0; k < 4; k++)
                B.Tube(m, mo + new Vector3(0.04f + k * 0.03f, 0, 0), mo + new Vector3(0.048f + k * 0.03f, 0, 0), 0.058f, 18);
            m.Current = FloorPaint;
            B.Tube(m, mo + new Vector3(0.18f, 0, 0), mo + new Vector3(0.192f, 0, 0), 0.052f, 18);
            // Carriage: a frame between the rails on four rollers, its forks reaching in over the cassette's top bar.
            float cy = Floor + 2f * s + 0.03f;
            Mark(m, "carriage");
            Box(m, CassettePaint, -w * 0.5f + 0.012f, cy, z - 0.015f, w * 0.5f - 0.012f, cy + 0.06f, z + 0.015f);
            Box(m, CassettePaint, -0.05f, cy - 0.01f, r1 - 0.1f, -0.03f, cy, z);
            Box(m, CassettePaint, 0.03f, cy - 0.01f, r1 - 0.1f, 0.05f, cy, z);
            m.Current = Metal;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float dy in new[] { 0.01f, 0.05f })
                    B.Tube(m, new Vector3(sx * (w * 0.5f - 0.012f), cy + dy, z - 0.012f), new Vector3(sx * (w * 0.5f - 0.012f), cy + dy, z + 0.012f), 0.011f, 12);
            Mark(m, "chain");
            Box(m, Cable, -0.014f, ry - 0.012f, zh - 1f, 0.014f, ry + 0.012f, zh);
            Mark(m, "static");
            if (rig != null) { rig.RamY = ry; rig.HousingZ = zh; rig.BreechZ = r0 - 0.03f; rig.CarriageY = cy; }
        }

        /// <summary>T64 lift: a telescoping arm on a fixed pedestal in the open centre. Its jaws take the cassette at its
        /// hinge at the loading station (+z). The projectile half folds up beside the upright charge, the folded cassette is
        /// lifted straight up inside the cylinder, and only above the turret ring does it unfold: projectile down toward the
        /// breech, charge down behind it, stub last, in one line for a single ram stroke. The rammer sits behind the stub
        /// at the ramming line, above the ring, on a post from the race and a bracket.</summary>
        private static void Arm(Mesh m, Round r, float radius, float h)
        {
            float s = Slot(r), cd = ChargeDia(r), w = cd * 0.6f, r1 = radius - 0.03f;
            float py = Floor + s * 0.5f, yp = Floor + s + 0.1f;   // low mount, just above the round layer: the arm telescopes for the reach
            var P = new Vector3(0f, yp, 0f);
            // The cassette hinge: the pin at the holder's inner foot, just under the cup. The projectile tray folds up to stand
            // beside the charge; unfolding turns the two halves about the pin into one line, projectile base to charge front.
            float body = cd * 0.5f * 0.95f, cr = ChargeRadius(r, radius), cb = Floor + s, q = body + 0.012f;
            var G = new Vector3(0f, cb - 0.006f, cr - q);
            var G1 = G + new Vector3(0f, h - (G.Y - q), 0f);
            var K = G;
            float zh = G.Z + 0.006f + r.Charge + 0.03f;
            Mark(m, "static");
            // Pedestal through the open centre on the fixed mount below the floor, the pivot yoke and its drive.
            m.Current = BlueGreen;
            B.YCylinder(m, Vector2.Zero, 0.065f, 0.065f, -0.03f, yp - 0.05f, 24);
            B.YDisc(m, Vector2.Zero, 0f, 0.065f, yp - 0.05f, 24);
            B.YCylinder(m, Vector2.Zero, 0.11f, 0.11f, -0.03f, -0.01f, 24);
            B.YDisc(m, Vector2.Zero, 0f, 0.11f, -0.01f, 24);
            foreach (float sx in new[] { -1f, 1f })
                Box(m, BlueGreen, sx * (w + 0.025f) - 0.01f, yp - 0.06f, -0.05f, sx * (w + 0.025f) + 0.01f, yp + 0.05f, 0.05f);
            Box(m, BlueGreen, -w - 0.035f, yp - 0.07f, -0.05f, w + 0.035f, yp - 0.05f, 0.05f);
            Box(m, Paint, w + 0.035f, yp - 0.05f, -0.06f, w + 0.13f, yp + 0.06f, 0.06f);   // arm drive gearbox
            m.Current = Metal;
            B.Tube(m, new Vector3(w + 0.13f, yp, 0f), new Vector3(w + 0.3f, yp, 0f), 0.045f, 18);
            B.Tube(m, P - new Vector3(w + 0.04f, 0, 0), P + new Vector3(w + 0.04f, 0, 0), 0.02f, 14);
            // Rammer post on the race beside the station, a bracket out over the ring to the housing behind the stub.
            float px = 0.16f, pz = MathF.Sqrt(Math.Max(0.01f, (radius + 0.025f) * (radius + 0.025f) - px * px));
            m.Current = BlueGreen;
            Box(m, BlueGreen, px - 0.015f, Floor + 0.045f, pz - 0.015f, px + 0.015f, h + 0.1f, pz + 0.015f);
            Box(m, BlueGreen, -0.02f, h + 0.1f, pz - 0.02f, px + 0.015f, h + 0.13f, zh + 0.16f);
            Box(m, BlueGreen, -0.09f, h - 0.1f, zh, 0.09f, h + 0.1f, zh + 0.16f);
            m.Current = Metal;
            B.Tube(m, new Vector3(-0.092f, h, zh + 0.08f), new Vector3(0.092f, h, zh + 0.08f), 0.022f, 14);
            var mo = new Vector3(0.09f, h - 0.02f, zh + 0.1f);
            B.Tube(m, mo, mo + new Vector3(0.18f, 0, 0), 0.05f, 18);
            m.Current = Paint;
            for (int k = 0; k < 4; k++)
                B.Tube(m, mo + new Vector3(0.04f + k * 0.03f, 0, 0), mo + new Vector3(0.048f + k * 0.03f, 0, 0), 0.058f, 18);
            m.Current = FloorPaint;
            B.Tube(m, mo + new Vector3(0.18f, 0, 0), mo + new Vector3(0.192f, 0, 0), 0.052f, 18);
            // Telescoping arm, three nested stages: the sleeve on the low pivot, the middle stage, and the slide carrying the
            // jaws either side of the hinge. Each moving stage runs out half the extra reach the top of the lift needs.
            var dir = Vector3.Normalize(G - P);
            float d0 = Vector3.Distance(P, G), ext = Vector3.Distance(P, G1) - d0;
            float ls = d0 * 0.85f, a0 = d0 * 0.08f;
            Mark(m, "arm");
            m.Current = BlueGreen;
            foreach (float sx in new[] { -1f, 1f })
                Beam(m, P + new Vector3(sx * w, 0, 0), P + dir * ls + new Vector3(sx * w, 0, 0), Vector3.UnitX, 0.016f, 0.08f);
            m.Current = Metal;
            B.Tube(m, P + dir * ls - new Vector3(w, 0, 0), P + dir * ls + new Vector3(w, 0, 0), 0.014f, 12);
            Mark(m, "mid");
            m.Current = BlueGreen;
            foreach (float sx in new[] { -1f, 1f })
                Beam(m, P + dir * a0 + new Vector3(sx * (w - 0.014f), 0, 0), P + dir * (ls - 0.02f) + new Vector3(sx * (w - 0.014f), 0, 0), Vector3.UnitX, 0.012f, 0.064f);
            m.Current = Metal;
            B.Tube(m, P + dir * (ls - 0.03f) - new Vector3(w - 0.014f, 0, 0), P + dir * (ls - 0.03f) + new Vector3(w - 0.014f, 0, 0), 0.011f, 12);
            Mark(m, "slide");
            m.Current = CassettePaint;
            foreach (float sx in new[] { -1f, 1f })
            {
                var o = new Vector3(sx * (w - 0.026f), 0f, 0f);
                Beam(m, P + dir * (a0 + 0.02f) + o, G + o, Vector3.UnitX, 0.01f, 0.05f);
                Beam(m, G + o + new Vector3(0, 0.06f, 0), G + o + new Vector3(0, -0.04f, 0), Vector3.UnitX, 0.012f, 0.06f);   // jaw
            }
            m.Current = Metal;
            B.Tube(m, G + new Vector3(-(w - 0.02f), 0.05f, 0), G + new Vector3(w - 0.02f, 0.05f, 0), 0.012f, 12);
            if (ext * 0.5f > ls - a0 - 0.05f) Console.WriteLine($"Autoloader arm: the stages cannot reach ({ext:0.00} m extra)");
            Mark(m, "chain");
            Box(m, Cable, -0.014f, h - 0.012f, zh - 1f, 0.014f, h + 0.012f, zh);
            Mark(m, "static");
            if (rig != null) { rig.Pivot = P; rig.Grip0 = G; rig.Grip1 = G1; rig.Hinge = G; rig.ChargePivot = K; rig.RamY = h; rig.HousingZ = zh; rig.BreechZ = G.Z - 0.006f - r.Proj - 0.03f; rig.HingeOffset = q; }
        }

        /// <summary>A rectangular beam from a to b: width along side (made square to the axis), depth across both.</summary>
        private static void Beam(Mesh m, Vector3 a, Vector3 b, Vector3 side, float width, float depth)
        {
            var ax = Vector3.Normalize(b - a);
            var s = Vector3.Normalize(side - ax * Vector3.Dot(side, ax));
            var u = Vector3.Cross(ax, s);
            Vector3 hs = s * (width * 0.5f), hu = u * (depth * 0.5f);
            Vector3[] q = { -hs - hu, hs - hu, hs + hu, -hs + hu };
            for (int k = 0; k < 4; k++)
            {
                int k1 = (k + 1) % 4;
                var n = Vector3.Normalize(q[k] + q[k1]);
                m.Flat(a + q[k], b + q[k], b + q[k1], a + q[k1], n);
            }
            m.Flat(a + q[0], a + q[1], a + q[2], a + q[3], -ax);
            m.Flat(b + q[0], b + q[3], b + q[2], b + q[1], ax);
        }

        /// <summary>An oriented box from a to b (its long axis), width along side, height up from a.y.</summary>
        private static void OBox(Mesh m, Vector3 a, Vector3 b, Vector3 side, float width, float height)
        {
            var hs = side * (width * 0.5f);
            var up = new Vector3(0, height, 0);
            var axis = Vector3.Normalize(b - a);
            Vector3 p0 = a - hs, p1 = a + hs, p2 = b + hs, p3 = b - hs;
            m.Flat(p0 + up, p1 + up, p2 + up, p3 + up, Vector3.UnitY);
            m.Flat(p0, p1, p2, p3, -Vector3.UnitY);
            m.Flat(p1, p2, p2 + up, p1 + up, side);
            m.Flat(p0, p3, p3 + up, p0 + up, -side);
            m.Flat(p0, p1, p1 + up, p0 + up, -axis);
            m.Flat(p3, p2, p2 + up, p3 + up, axis);
        }

        /// <summary>A capped tube along a path, its ring frame carried round each bend by the bend's rotation.</summary>
        private static void Sweep(Mesh m, List<Vector3> path, float r, int n)
        {
            var pts = new List<Vector3>();
            foreach (var p in path) if (pts.Count == 0 || Vector3.Distance(pts[pts.Count - 1], p) > 1e-5f) pts.Add(p);
            if (pts.Count < 2) return;
            var tan = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++) tan[i] = Vector3.Normalize(pts[Math.Min(pts.Count - 1, i + 1)] - pts[Math.Max(0, i - 1)]);
            var u = Vector3.Normalize(Vector3.Cross(tan[0], Math.Abs(tan[0].Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            Vector3[] prev = null;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0)
                {
                    var axis = Vector3.Cross(tan[i - 1], tan[i]);
                    float s = axis.Length(), c = Vector3.Dot(tan[i - 1], tan[i]);
                    if (s > 1e-6f) u = Vector3.Transform(u, Quaternion.CreateFromAxisAngle(axis / s, MathF.Atan2(s, c)));
                    u = Vector3.Normalize(u - tan[i] * Vector3.Dot(u, tan[i]));
                }
                var w = Vector3.Cross(tan[i], u);
                var ring = new Vector3[n];
                for (int k = 0; k < n; k++) { float t = 2f * MathF.PI * k / n; ring[k] = u * MathF.Cos(t) + w * MathF.Sin(t); }
                if (prev != null)
                    for (int k = 0; k < n; k++)
                    {
                        int k1 = (k + 1) % n;
                        m.Quad(pts[i - 1] + prev[k] * r, pts[i - 1] + prev[k1] * r, pts[i] + ring[k1] * r, pts[i] + ring[k] * r, prev[k], prev[k1], ring[k1], ring[k], Vector3.Normalize(prev[k] + prev[k1] + ring[k1] + ring[k]));
                    }
                if (i == 0 || i == pts.Count - 1)
                {
                    var cap = i == 0 ? -tan[0] : tan[i];
                    for (int k = 0; k < n; k++) m.Tri(pts[i], pts[i] + ring[k] * r, pts[i] + ring[(k + 1) % n] * r, cap, cap, cap, cap);
                }
                prev = ring;
            }
        }
    }
}
