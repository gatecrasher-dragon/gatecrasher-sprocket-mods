using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Bustle autoloader (System.Numerics only: compiled into the plugin and into Prerender). A box the player sizes like an
    /// ammo rack, behind the breech. Complete rounds lie side by side, nose forward (-z), each in a holder linked into two
    /// chains that run an oblong loop across the box: straight top and bottom runs and round ends whose radius follows the
    /// box height. The loop turns to bring the chosen round to the loading station (bottom run, centre); a folding chain
    /// rammer behind the station pushes it out through the loading guide in the front plate, along the loading tray, into
    /// the breech. The tray and rammer tilt to the bore when the gun has to angle to bring its breech to the rammer.
    /// Origin: front plate, floor, centre; x across, y up, z toward the rear; metres. Palette: Bake.Autoloader.
    /// </summary>
    internal static class BustleModel
    {
        internal const float Wall = 0.012f, NoseGap = 0.02f, RammerDepth = 0.2f, DriveDepth = 0.13f, RearGap = 0.065f, ChainUnit = 0.1f;

        /// <summary>Everything the mechanism's motion needs, from the box size and the round.</summary>
        internal sealed class Info
        {
            public float W, H, L, Len, Pitch, R, Cx, Yc, Perimeter, Spacing, Station, ZNose, ZBase, RamY, Chain;
            public int Count;
            /// <summary>Hinge of the loading tray (the guide's front end, on the ramming line).</summary>
            public Vector3 Hinge;
            /// <summary>The loading tray's pivot (below the ramming line at the guide's front end).</summary>
            public Vector3 TrayPivot;
            public float TrayLength;
            /// <summary>Guide length (plate to hinge), how far the stowed tray stands toward the plate, tray stages and their length.</summary>
            public float Guide, StowRise, StageLen;
            /// <summary>Top of the guide and tray floors: a fixed 8 mm under the round at any calibre.</summary>
            public float FloorY;
            public int Stages = 1;
            /// <summary>How far stage k slides back toward the hinge to stow.</summary>
            public float StageShift(int k) => k == 0 ? 0f : k * (StageLen - Overlap) - 0.015f;
            /// <summary>Seconds to run the tray out (or back in).</summary>
            public float ExtendTime => Stages > 1 ? (TrayLength - StageLen) / ExtendSpeed : 0f;
            /// <summary>Holder i rests at belt position Seat(i).</summary>
            public float Seat(int i) => Station + i * Spacing;
            public readonly List<(string Part, int Tri)> Marks = new();
            /// <summary>Boxes outside the player's box (behind it): their own clearance.</summary>
            public readonly List<(Vector3 Lo, Vector3 Hi)> Protrusions = new();
        }

        /// <summary>
        /// The round's base and direction (base to nose) with the ram head u along its stroke and the tray at te (radians,
        /// positive toward the gun's muzzle-up). The base runs level to the hinge, then along the tray. Crossing the hinge,
        /// a round on a rising tray rests on both (its nose on the tray, its base on the guide); on a drooping tray it tips
        /// over the hinge edge, its axis pivoting through the hinge, so it never dips into the knuckle or the guide floor.
        /// </summary>
        internal static void RamPath(Info i, float u, float te, out Vector3 bas, out Vector3 dir)
        {
            var td = new Vector3(0f, MathF.Sin(te), -MathF.Cos(te));
            float strokeH = i.ZBase - i.Hinge.Z;
            if (u > strokeH) { bas = i.Hinge + td * (u - strokeH); dir = td; return; }
            float a = strokeH - u;   // the base's distance behind the hinge
            if (a >= i.Len) { bas = new Vector3(0f, i.RamY, i.ZBase - u); dir = -Vector3.UnitZ; return; }
            if (te >= 0f)
            {
                bas = new Vector3(0f, i.RamY, i.ZBase - u);
                float c = MathF.Cos(te), q = -a * c + MathF.Sqrt(Math.Max(0f, a * a * c * c - a * a + i.Len * i.Len));
                dir = Vector3.Normalize(i.Hinge + td * q - bas);
                return;
            }
            float phi = te * (1f - a / i.Len);
            dir = new Vector3(0f, MathF.Sin(phi), -MathF.Cos(phi));
            bas = i.Hinge - dir * a;
        }

        internal const float Overlap = 0.06f, StageMax = 0.42f, ExtendSpeed = 2.5f;

        /// <summary>Tray stages for a tray this long: one up to half a metre, then as many (up to four) as keep each near StageMax.</summary>
        /// <summary>Headroom between the round and its holder's back plate at the station: what the round may lift by while
        /// it bends onto a tilted tray (less a margin).</summary>
        internal const float CradleGap = 0.02f, LiftMargin = 0.004f, MinSprocket = 0.025f;

        /// <summary>The chain line's distance from the round's axis: the case radius, the headroom, the back plate, half a link.</summary>
        internal static float Inner(AL.Round r) => AL.ChargeDia(r) * 0.5f + CradleGap + 0.016f;

        /// <summary>
        /// How high the round lifts, at worst, inside the box (from the plate inward) while crossing the hinge with the tray
        /// at te: on a rising tray it bridges the valley (base on the guide, nose on the tray); on a drooping one it tips over
        /// the hinge edge and its base end lifts.
        /// </summary>
        internal static float Lift(Info i, float te)
        {
            float L = i.Len, x0 = i.Guide, worst = 0f, s = MathF.Abs(te);
            for (float x = x0; x <= L; x += 0.005f)
            {
                if (te > 0f)
                {
                    float c = MathF.Cos(te), sn = MathF.Sin(te);
                    for (float a = x; a <= L; a += 0.005f)
                    {
                        float q = -a * c + MathF.Sqrt(Math.Max(0f, a * a * c * c - a * a + L * L));
                        worst = Math.Max(worst, q * sn * (a - x) / (a + q * c));
                    }
                }
                else worst = Math.Max(worst, x * MathF.Sin(s * (1f - x / L)));
            }
            return worst;
        }

        /// <summary>The steepest loading angle (degrees, either way, up to 10) whose lift stays within the headroom. It depends
        /// only on the round's length and pitch (the guide follows from the pitch), so it is cached in memory by those, in mm.</summary>
        internal static float MaxTilt(Info i)
        {
            var key = ((int)MathF.Round(i.Len * 1000f), (int)MathF.Round(i.Pitch * 1000f));
            lock (tiltCache)
                if (tiltCache.TryGetValue(key, out float known)) return known;
            float best = SearchTilt(i);
            lock (tiltCache) tiltCache[key] = best;
            return best;
        }

        private static readonly Dictionary<(int, int), float> tiltCache = new();

        private static float SearchTilt(Info i)
        {
            float room = CradleGap - LiftMargin, best = 10f;
            foreach (float sign in new[] { 1f, -1f })
            {
                float lo = 0f, hi = 10f;
                if (Lift(i, sign * hi * MathF.PI / 180f) <= room) continue;
                for (int k = 0; k < 20; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Lift(i, sign * mid * MathF.PI / 180f) <= room) lo = mid; else hi = mid;
                }
                best = Math.Min(best, lo);
            }
            return best;
        }

        internal static float FloorAt(Info i) => i.RamY - (i.Pitch - 0.03f) * 0.5f - 0.008f;

        internal static void Telescope(float l, out int n, out float s)
        {
            n = l <= 0.5f ? 1 : Math.Min(4, (int)MathF.Ceiling((l - Overlap) / (StageMax - Overlap)));
            s = (l + (n - 1) * Overlap) / n;
        }

        internal static float Pitch(AL.Round r) => AL.ChargeDia(r) + 0.03f;
        internal static float Length(AL.Round r) => r.Charge + r.Proj - r.Inset;   // a fixed round: the projectile's tail in the case

        /// <summary>The loop and its seats for a box of this size; Count 0 when no loop fits.</summary>
        internal static Info Measure(AL.Round r, Vector3 size, float trayLength)
        {
            var i = new Info { W = size.X, H = size.Y, L = size.Z, Len = Length(r), Pitch = Pitch(r), TrayLength = trayLength };
            float innerH = i.H - 2f * Wall, innerW = i.W - 2f * Wall;
            i.R = innerH * 0.5f - i.Pitch * 0.5f;
            i.Cx = innerW * 0.5f - i.Pitch * 0.5f - i.R;
            i.Yc = i.H * 0.5f;
            i.RamY = i.Yc - i.R;
            i.Chain = i.R - Inner(r);
            i.ZNose = Wall + NoseGap;
            i.ZBase = i.ZNose + i.Len;
            // The stowed tray stands StowRise toward the plate from its pivot (wall tops plus stops); the guide leaves room.
            i.StowRise = i.Pitch * 0.2f + 0.024f;
            i.Guide = i.StowRise + 0.035f;
            i.Hinge = new Vector3(0f, i.RamY, -i.Guide);
            i.FloorY = FloorAt(i);
            i.TrayPivot = new Vector3(0f, i.FloorY - 0.012f, -i.Guide);
            Telescope(trayLength, out i.Stages, out i.StageLen);
            if (i.R < i.Pitch * 0.55f || i.Chain < MinSprocket || i.Cx < 0f || i.ZBase + RearGap > i.L) return i;
            // Behind the box: the rammer housing at the station, the gearbox and motor behind the right shaft, the controller
            // behind the left one. Each is its own clearance box, so armour can follow the shape.
            float g = Math.Min(i.R * 0.9f, 0.11f), my = Math.Min(i.Yc + g + 0.045f, i.H - Wall - 0.045f);
            i.Protrusions.Add((new Vector3(-0.06f, i.RamY - 0.06f, i.L), new Vector3(0.06f, i.RamY + 0.09f, i.L + RammerDepth)));
            i.Protrusions.Add((new Vector3(i.Cx - g * 1.6f - 0.045f, i.Yc - g, i.L), new Vector3(i.Cx + g, Math.Max(i.Yc + g, my + 0.04f), i.L + DriveDepth)));
            i.Protrusions.Add((new Vector3(-i.Cx - g, i.Yc - g * 0.8f, i.L), new Vector3(Math.Min(-i.Cx + g * 1.4f, -0.1f), i.Yc + g, i.L + DriveDepth)));
            i.Perimeter = 4f * i.Cx + 2f * MathF.PI * i.R;
            i.Count = (int)MathF.Floor(i.Perimeter / i.Pitch);
            i.Spacing = i.Count > 0 ? i.Perimeter / i.Count : 0f;
            i.Station = i.Cx;   // bottom run, centre
            return i;
        }

        /// <summary>Where a holder at belt position s sits: its own frame (round along z, outward -y) turned and moved onto the loop.</summary>
        internal static Matrix4x4 Place(Info i, float s)
        {
            float p = i.Perimeter, cx = i.Cx, rr = i.R, half = MathF.PI * rr;
            s %= p; if (s < 0f) s += p;
            float x, y, a;
            if (s < 2f * cx) { x = -cx + s; y = i.Yc - rr; a = 0f; }
            else if ((s -= 2f * cx) < half) { float b = s / rr; x = cx + rr * MathF.Sin(b); y = i.Yc - rr * MathF.Cos(b); a = b; }
            else if ((s -= half) < 2f * cx) { x = cx - s; y = i.Yc + rr; a = MathF.PI; }
            else { s -= 2f * cx; float b = s / rr; x = -cx - rr * MathF.Sin(b); y = i.Yc + rr * MathF.Cos(b); a = MathF.PI + b; }
            return Matrix4x4.CreateRotationZ(a) * Matrix4x4.CreateTranslation(x, y, 0f);
        }

        [ThreadStatic] private static Info rig;
        private static void Mark(Mesh m, string part) { if (rig != null) rig.Marks.Add((part, m.T.Count / 3)); }

        /// <summary>The model with its parts marked for animation ("static", "h"+i holder, "k"+j chain link, "sprL"/"sprR",
        /// "tray", "head", "chainH", "chainT").</summary>
        internal static Mesh BuildRig(AL.Round r, Vector3 size, float trayLength, out Info info)
        {
            info = Measure(r, size, trayLength);
            rig = info;
            try { return Build(r, info); }
            finally { rig = null; }
        }

        internal static Mesh Build(AL.Round r, Info i)
        {
            var m = new Mesh();
            Mark(m, "static");
            Frame(m, i);
            if (i.Count <= 0) return m;
            Drive(m, i);
            Rammer(m, i);
            Front(m, i);
            Details(m, i);
            Sprockets(m, i);
            Links(m, i);
            Holders(m, r, i);
            return m;
        }

        // ------------------------------------------------------------------ fixed frame

        private static void Frame(Mesh m, Info i)
        {
            float w = i.W * 0.5f, h = i.H, l = i.L, t = Wall;
            // Open frame (the player adds plates for protection): floor, corner posts, top rails all round, and a rear
            // crossbeam at the shafts' height that carries the drive, the shafts' rear bearings and the rammer.
            const float post = 0.03f;
            Box(m, AL.Paint, -w, 0f, 0f, w, t, l);
            foreach (float x in new[] { -w, w - post })
                foreach (float z in new[] { 0f, l - post })
                    Box(m, AL.Paint, x, t, z, x + post, h, z + post);
            Box(m, AL.Paint, -w, h - post, 0f, -w + post, h, l);
            Box(m, AL.Paint, w - post, h - post, 0f, w, h, l);
            Box(m, AL.Paint, -w + post, h - post, l - post, w - post, h, l);
            Box(m, AL.Paint, -w + post, h - t, 0f, w - post, h, 0.05f);
            Box(m, AL.Paint, -w + post, i.Yc - 0.03f, l - post, w - post, i.Yc + 0.03f, l);
            Box(m, AL.Paint, -w + post, t, l - post, w - post, t + 0.04f, l);
            // Bottom side rails.
            Box(m, AL.Paint, -w, t, post, -w + post, t + 0.03f, l - post);
            Box(m, AL.Paint, w - post, t, post, w, t + 0.03f, l - post);
            // Front plate with the loading opening at the station.
            float op = i.Pitch * 0.5f + 0.014f, y0 = Math.Min(i.RamY - op, FloorAt(i) - 0.016f), y1 = i.RamY + op;   // clears the round and the guide channel
            Box(m, AL.Paint, -w + t, t, 0f, -op, h - t, t);
            Box(m, AL.Paint, op, t, 0f, w - t, h - t, t);
            if (y0 > t) Box(m, AL.Paint, -op, t, 0f, op, y0, t);
            Box(m, AL.Paint, -op, y1, 0f, op, h - t, t);
            Box(m, AL.Stencil, w - post * 0.5f - 0.01f, h - 0.0005f, l * 0.3f, w - post * 0.5f + 0.01f, h + 0.0005f, l * 0.45f);
            Box(m, AL.Band, -w + 0.02f, h - 0.0015f, 0.004f, w - 0.02f, h + 0.0005f, 0.03f);
        }

        /// <summary>Lateral feed gearbox and motor on the right sprocket shaft at the rear; the controller at the rear left.</summary>
        private static void Drive(Mesh m, Info i)
        {
            float zr = i.L, zl = i.L + DriveDepth, cx = i.Cx, yc = i.Yc, g = Math.Min(i.R * 0.9f, 0.11f);
            Box(m, AL.BlueGreen, cx - g, yc - g, zr, cx + g, yc + g, zl);
            m.Current = AL.Metal;
            B.Tube(m, new Vector3(cx, yc, zr - 0.012f), new Vector3(cx, yc, zr), g * 0.45f, 16);
            // Motor across the top of the gearbox.
            float my = Math.Min(yc + g + 0.045f, i.H - Wall - 0.045f);
            m.Current = AL.Paint;
            B.Tube(m, new Vector3(cx - g * 1.6f, my, (zr + zl) * 0.5f), new Vector3(cx + g * 0.6f, my, (zr + zl) * 0.5f), 0.04f, 18);
            m.Current = AL.Metal;
            B.Tube(m, new Vector3(cx - g * 1.6f - 0.012f, my, (zr + zl) * 0.5f), new Vector3(cx - g * 1.6f, my, (zr + zl) * 0.5f), 0.03f, 18);
            Box(m, AL.Plastic, cx - g * 0.6f, my + 0.036f, (zr + zl) * 0.5f - 0.02f, cx - g * 0.1f, my + 0.05f, (zr + zl) * 0.5f + 0.02f);
            // Controller: a sealed box with a connector, its cable running to a junction on the gearbox.
            float bx0 = -cx - g, bx1 = Math.Min(-cx + g * 1.4f, -0.1f);
            if (bx1 - bx0 > 0.06f)
            {
                Box(m, AL.Paint, bx0, yc - g * 0.8f, zr, bx1, yc + g, zl);
                Box(m, AL.Stencil, bx0 + 0.01f, yc + g + 0.0005f, zr + 0.02f, bx1 - 0.01f, yc + g + 0.001f, zl - 0.02f);
                m.Current = AL.Cable;
                var path = new List<Vector3> { new(bx1, yc + g * 0.6f, zl - 0.03f), new(bx1 + 0.03f, yc + g * 0.6f, zl - 0.03f),
                    new(cx - g - 0.03f, yc + g * 0.6f, zl - 0.03f), new(cx - g, yc + g * 0.6f, zl - 0.03f) };
                B.Sweep(m, path, 0.008f, 8);
                Box(m, AL.Metal, cx - g - 0.012f, yc + g * 0.6f - 0.015f, zl - 0.045f, cx - g, yc + g * 0.6f + 0.015f, zl - 0.015f);
                // A tee at the centre drops a line to the rammer housing's connector.
                float top = i.RamY + 0.08f;
                if (yc + g * 0.6f - top > 0.03f && bx1 < -0.03f && cx - g > 0.03f)
                {
                    Box(m, AL.Metal, -0.018f, yc + g * 0.6f - 0.018f, zl - 0.048f, 0.018f, yc + g * 0.6f + 0.018f, zl - 0.012f);
                    m.Current = AL.Cable;
                    B.Sweep(m, new List<Vector3> { new(0f, yc + g * 0.6f - 0.018f, zl - 0.03f), new(0f, top + 0.012f, zl - 0.03f) }, 0.006f, 8);
                    Box(m, AL.Metal, -0.015f, top, zl - 0.045f, 0.015f, top + 0.012f, zl - 0.015f);
                }
            }
        }

        private static void Lamp(Mesh m, float x, float y, float zFace, int col)
        {
            m.Current = col;
            B.Tube(m, new Vector3(x, y, zFace - 0.006f), new Vector3(x, y, zFace), 0.007f, 10);
        }

        /// <summary>Rammer housing behind the station (the folded chain), the ram head and the chain's extended stretches.</summary>
        private static void Rammer(Mesh m, Info i)
        {
            float zb = i.ZBase, y = i.RamY, a = 0.05f;
            float l = i.L;
            float cr = (i.Pitch - 0.03f) * 0.5f;   // the case radius
            Box(m, AL.BlueGreen, -a, y - a, l, a, y + a + 0.03f, l + RammerDepth);
            Box(m, AL.Metal, -a - 0.01f, y - a - 0.01f, l, a + 0.01f, y + a + 0.04f, l + 0.012f);
            Box(m, AL.Metal, -a - 0.01f, y - a - 0.01f, l + RammerDepth - 0.012f, a + 0.01f, y + a + 0.04f, l + RammerDepth);
            Box(m, AL.Stencil, -a + 0.01f, y + a + 0.0305f, l + 0.05f, a - 0.01f, y + a + 0.031f, l + 0.12f);
            Box(m, AL.Metal, -0.035f, y - 0.03f, l - 0.035f, 0.035f, y + 0.03f, l);   // chain guide through the crossbeam
            Mark(m, "chainH");
            float cw = Math.Min(0.028f, cr * 0.6f), ch = Math.Min(0.02f, cr * 0.5f);   // the rammer chain passes through the cradles
            Box(m, AL.Cable, -cw, y - ch, 0f, cw, y + ch, ChainUnit);   // ChainUnit long along z: scaled by the animation
            Mark(m, "chainT");
            Box(m, AL.Cable, -cw, y - ch, 0f, cw, y + ch, ChainUnit);
            Mark(m, "head");
            m.Current = AL.Metal;
            B.Tube(m, new Vector3(0f, y, zb + 0.03f), new Vector3(0f, y, zb + 0.005f), Math.Min(0.045f, cr * 0.85f), 16);
            m.Current = AL.Buffer;
            B.Tube(m, new Vector3(0f, y, zb + 0.005f), new Vector3(0f, y, zb), Math.Min(0.04f, cr * 0.75f), 16);
            Mark(m, "static");
        }

        /// <summary>Loading guide through the opening, the empty-case sensor housing, and the loading tray on its hinge.</summary>
        private static void Front(Mesh m, Info i)
        {
            float y = i.RamY, half = i.Pitch * 0.5f, floorY = i.FloorY;
            float g = i.Guide, piv = i.TrayPivot.Y, wallTop = floorY + half * 0.4f;
            // Guide: a channel from the plate toward the hinge, stopping short of where the stowed tray stands.
            float gz = -g + i.StowRise + 0.008f;
            Box(m, AL.Metal, -half, floorY - 0.012f, gz, half, floorY, Wall);
            Box(m, AL.Metal, -half - 0.01f, floorY, gz, -half, y + half * 0.4f, 0f);
            Box(m, AL.Metal, half, floorY, gz, half + 0.01f, y + half * 0.4f, 0f);
            // Hinge brackets: outside the tray's widest stage, from a crosspiece under the guide out to the knuckle.
            float bx = half + 0.05f;
            Box(m, AL.Oxide, -bx - 0.012f, piv - 0.014f, gz, bx + 0.012f, floorY - 0.012f, gz + 0.02f);
            foreach (float s in new[] { -1f, 1f })
                Box(m, AL.Oxide, Math.Min(s * bx, s * (bx + 0.012f)), piv - 0.014f, -g - 0.014f, Math.Max(s * bx, s * (bx + 0.012f)), piv + 0.014f, gz + 0.02f);
            // Empty-case sensor housing on the plate beside the guide.
            float sx = -half - 0.07f;
            if (sx - 0.06f > -i.W * 0.5f)
            {
                Box(m, AL.Paint, sx - 0.06f, y, -0.05f, sx, Math.Min(y + 0.12f, i.H - 0.01f), 0f);
                Lamp(m, sx - 0.03f, y + 0.04f, -0.05f, AL.Plastic);
                m.Current = AL.Cable;
                B.Sweep(m, new List<Vector3> { new(sx, y + 0.02f, -0.015f), new(-half - 0.04f, y + 0.02f, -0.015f) }, 0.005f, 8);
                Box(m, AL.Metal, -half - 0.04f, y + 0.005f, -0.03f, -half - 0.012f, y + 0.035f, 0f);   // junction on the plate
            }
            // Hinge knuckle, carried by the brackets.
            m.Current = AL.Metal;
            B.Tube(m, new Vector3(-bx - 0.012f, piv, -g), new Vector3(bx + 0.012f, piv, -g), 0.01f, 10);
            // Tray: telescoping troughs from the hinge toward the breech, built extended. Stage 0 is hinged; each later stage
            // nests inside the one before (narrower and higher), so the thinnest stage reaches the breech; each slides back into stage 0 to stow.
            float l = i.TrayLength;
            if (l > 0.01f)
            {
                float s = i.StageLen;
                for (int k = 0; k < i.Stages; k++)
                {
                    Mark(m, k == 0 ? "tray" : "tray" + k);
                    float w = 0.012f * (i.Stages - 1 - k), d = w;   // the hinged stage is the widest and lowest
                    float z1 = k == 0 ? -g : -g - k * (s - Overlap), z0 = z1 - s;
                    Box(m, AL.Metal, -half - w, floorY - 0.01f - d, z0, half + w, floorY - d, z1);
                    Box(m, AL.Metal, -half - 0.008f - w, floorY - 0.01f - d, z0, -half - w, wallTop, z1);
                    Box(m, AL.Metal, half + w, floorY - 0.01f - d, z0, half + 0.008f + w, wallTop, z1);
                    if (k == 0)
                    {
                        // Ribs under the outermost (hinged) trough, and a band on its wall.
                        for (float z = z0 + 0.05f; z < z1 - 0.03f; z += 0.1f)
                            Box(m, AL.Paint, -half * 0.8f, floorY - 0.025f - d, z, half * 0.8f, floorY - 0.01f - d, z + 0.015f);
                        Box(m, AL.Band, -half - 0.009f - w, floorY - 0.005f - d, z1 - 0.05f, -half - 0.008f - w, wallTop - 0.004f, z1 - 0.02f);
                    }
                    if (k == i.Stages - 1)
                    {
                        // The breech stage: a rubber strip on its floor and stops on its walls at the breech end.
                        Box(m, AL.Buffer, -half * 0.5f, floorY, z0 + 0.02f, half * 0.5f, floorY + 0.004f, z1 - 0.02f);
                        Box(m, AL.Oxide, -half - 0.008f - w, wallTop, z0, -half - w, wallTop + 0.012f, z0 + 0.02f);
                        Box(m, AL.Oxide, half + w, wallTop, z0, half + 0.008f + w, wallTop + 0.012f, z0 + 0.02f);
                    }
                }
            }
            Mark(m, "static");
        }

        private static void Sprockets(Mesh m, Info i)
        {
            float z0 = i.ZNose, z1 = i.ZBase + 0.025f;
            foreach (var (side, name) in new[] { (-1f, "sprL"), (1f, "sprR") })
            {
                float x = side * i.Cx;
                Mark(m, name);
                m.Current = AL.Metal;
                B.Tube(m, new Vector3(x, i.Yc, Wall), new Vector3(x, i.Yc, z1), 0.018f, 12);
                foreach (float zc in ChainPlanes(i))
                {
                    m.Current = AL.Metal;
                    B.Tube(m, new Vector3(x, i.Yc, zc - 0.012f), new Vector3(x, i.Yc, zc + 0.012f), i.Chain * 0.92f, 16);
                    // Teeth: spokes that show the turning.
                    for (int k = 0; k < 6; k++)
                    {
                        float a = k * MathF.PI / 3f;
                        var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                        m.Current = AL.FloorPaint;
                        B.Tube(m, new Vector3(x, i.Yc, zc + 0.013f) + d * i.Chain * 0.2f, new Vector3(x, i.Yc, zc + 0.013f) + d * i.Chain * 0.75f, 0.008f, 6);
                    }
                }
                Mark(m, "static");
                // Bearing blocks on the front plate and behind the belt.
                Box(m, AL.BlueGreen, x - 0.035f, i.Yc - 0.035f, Wall, x + 0.035f, i.Yc + 0.035f, Wall + 0.02f);
                if (side < 0f || i.Cx < 0.05f)
                {
                    Box(m, AL.BlueGreen, x - 0.035f, i.Yc - 0.035f, z1, x + 0.035f, i.Yc + 0.035f, z1 + 0.02f);
                    Box(m, AL.Paint, x - 0.02f, i.Yc - 0.02f, z1 + 0.02f, x + 0.02f, i.Yc + 0.02f, i.L - 0.03f);   // strut to the rear crossbeam
                }
            }
        }

        /// <summary>Bolts round the front plate, a plate number, and the loop's track rails on the plate'"'"'s inner face.</summary>
        private static void Details(Mesh m, Info i)
        {
            float w = i.W * 0.5f - 0.03f, h = i.H;
            m.Current = AL.Metal;
            int nx = Math.Max(2, (int)(i.W / 0.12f));
            for (int k = 0; k <= nx; k++)
            {
                float x = -w + 2f * w * k / nx;
                if (Math.Abs(x) < i.Pitch * 0.5f + 0.02f) continue;
                foreach (float y in new[] { 0.025f, h - 0.03f })
                    B.Tube(m, new Vector3(x, y, -0.004f), new Vector3(x, y, 0f), 0.006f, 6);
            }
            Box(m, AL.Stencil, w - 0.16f, h - 0.11f, -0.0008f, w - 0.04f, h - 0.06f, 0f);
            // Track rails: the chain'"'"'s loop just inside the front plate.
            var path = new List<Vector3>();
            int n = 72;
            for (int k = 0; k <= n; k++)
            {
                var p = Vector3.Transform(new Vector3(0f, i.R - i.Chain + 0.016f, Wall + 0.008f), Place(i, i.Station + i.Perimeter * k / n));
                path.Add(p);
            }
            m.Current = AL.FloorPaint;
            B.Sweep(m, path, 0.006f, 6);
        }

        internal static float[] ChainPlanes(Info i) => new[] { i.ZNose + i.Len * 0.22f, i.ZBase - i.Len * 0.18f };

        /// <summary>Chain links, two per holder per chain, each its own part (they ride the loop with the holders).</summary>
        private static void Links(Mesh m, Info i)
        {
            int n = i.Count * 2;
            float step = i.Perimeter / n, inner = i.R - i.Chain;
            for (int j = 0; j < n; j++)
            {
                var place = Place(i, i.Station + j * step);
                var part = new Mesh();
                foreach (float zc in ChainPlanes(i))
                {
                    Box(part, AL.Cable, -step * 0.5f, inner - 0.008f, zc - 0.01f, step * 0.5f, inner + 0.008f, zc + 0.01f);
                    part.Current = AL.Metal;
                    B.Tube(part, new Vector3(step * 0.5f, inner, zc - 0.014f), new Vector3(step * 0.5f, inner, zc + 0.014f), 0.006f, 8);
                }
                Mark(m, "k" + j);
                AppendTurned(m, part, place, Vector3.Zero);
            }
            Mark(m, "static");
        }

        /// <summary>Holders: two cradles (one on the projectile, one on the case) joined by a spine to the chains; spring clips.</summary>
        private static void Holders(Mesh m, AL.Round r, Info i)
        {
            var planes = ChainPlanes(i);
            float inner = i.R - i.Chain;
            for (int k = 0; k < i.Count; k++)
            {
                var part = new Mesh();
                float[] dia = { r.Cal, AL.ChargeDia(r) };
                for (int c = 0; c < 2; c++)
                {
                    float zc = planes[c], hr = dia[1] * 0.5f + 0.004f, top = dia[1] * 0.5f + CradleGap, z0 = zc - 0.03f, z1 = zc + 0.03f;
                    // Both cradles take the case (the whole round passes through them when rammed). Back plate on the chain side,
                    // CradleGap above the case; jaws either side; a pad underneath (the outer side).
                    Box(part, AL.Paint, -hr - 0.008f, top, z0, hr + 0.008f, top + 0.008f, z1);
                    Box(part, AL.Paint, -hr - 0.008f, -hr * 0.55f, z0, -hr, top + 0.008f, z1);
                    Box(part, AL.Paint, hr, -hr * 0.55f, z0, hr + 0.008f, top + 0.008f, z1);
                    Box(part, AL.Buffer, -hr * 0.5f, -hr - 0.006f, z0 + 0.01f, hr * 0.5f, -hr, z1 - 0.01f);
                    // Latches on the jaw tips, outside the round.
                    Box(part, AL.Metal, -hr - 0.01f, -hr * 0.85f, z0 + 0.01f, -hr + 0.002f, -hr * 0.55f, z1 - 0.01f);
                    Box(part, AL.Metal, hr - 0.002f, -hr * 0.85f, z0 + 0.01f, hr + 0.01f, -hr * 0.55f, z1 - 0.01f);
                }
                float sy = inner - 0.004f;   // the spine along the back plates, under the links
                Box(part, AL.Metal, -0.01f, sy - 0.006f, planes[0], 0.01f, sy + 0.006f, planes[1]);
                if (k == 0) Box(part, AL.Band, -0.012f, sy + 0.006f, planes[0] + 0.05f, 0.012f, sy + 0.008f, planes[0] + 0.12f);
                Mark(m, "h" + k);
                AppendTurned(m, part, Place(i, i.Seat(k)), Vector3.Zero);
            }
            Mark(m, "static");
        }
    }
}
