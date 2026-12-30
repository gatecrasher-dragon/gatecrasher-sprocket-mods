using System;
using System.Collections.Generic;
using System.Numerics;

namespace AmmoOverhaul.Belts
{
    /// <summary>
    /// The ammunition belt from an ammo box to an autocannon's feed (user, 2026-12-29): a chain of rounds lying side by
    /// side across the belt, one pitch apart. The belt leaves the box mouth, ends at the gun with its last round along
    /// the bore, and may turn 90 or 180 degrees on the way, as long as no joint between two rounds is asked for more
    /// than a link belt gives:
    ///  - wrap (the belt rolls round the rounds' own axis, as over a sprocket): a fixed angle per link, so the turn's
    ///    radius grows with the round's diameter;
    ///  - fan (the belt bends sideways, the noses closing on each other): until neighbouring rounds touch, so the
    ///    radius grows with the round's length;
    ///  - twist (the belt turns about its own line): until the links run out of play at the rounds' ends, so a long
    ///    round needs a long run to turn over.
    /// The path is a smooth curve between the two ends; a set of them is tried and the shortest that keeps every joint
    /// inside its limits is used. None fits: the least strained one is returned with what stops it.
    /// No Unity types: the preview tool builds this file too.
    /// </summary>
    internal static class BeltPath
    {
        /// <summary>One end of the belt: where its round sits, which way that round's nose points, and which way the
        /// belt runs there (from the box toward the gun). Axis is square to Dir.</summary>
        internal struct End { public Vector3 Pos, Axis, Dir; }

        internal struct Round { public Vector3 Pos, Axis, Dir; }

        internal enum Issue { None, TurnTooTight, FanTooTight, TwistTooTight, TooClose, Blocked }

        internal sealed class Result
        {
            public bool Valid;
            public Issue Issue;
            public readonly List<Round> Rounds = new();   // from the box to the gun; the last is the round at the feed
            public float Length, Pitch;
            /// <summary>The worst joint over its limit (1 = at the limit), and where the belt meets the gun (SolveAround).</summary>
            public float Strain, Angle;
            /// <summary>The worst joint of each kind and its limit, in degrees per link.</summary>
            public float Wrap, Fan, Twist, WrapLimit, FanLimit, TwistLimit;

            public string Why => Issue switch
            {
                Issue.TurnTooTight => "belt turn too tight",
                Issue.FanTooTight => "belt bends sideways too sharply",
                Issue.TwistTooTight => "belt twists too sharply",
                Issue.TooClose => "ammo box too close to the gun",
                Issue.Blocked => "belt blocked",
                _ => "",
            };
        }

        /// <summary>
        /// Where the two link plates sit on a round (distances from its rear) and how wide they are along it. On a
        /// necked case both stay on the body, behind the shoulder; bodyLen is the body's length (the whole round's
        /// for a straight case).
        /// </summary>
        internal static (float A, float B, float Width) LinkPlaces(float len, float bodyLen)
        {
            if (bodyLen <= 0f || bodyLen > len) bodyLen = len;
            float width = 0.09f * len;
            float b = MathF.Min(0.46f * len, bodyLen - width * 0.5f - 0.01f * len);
            float a = MathF.Max(MathF.Min(0.16f * len, b - width - 0.02f * len), MathF.Min(width * 0.5f, b * 0.3f));
            width = MathF.Min(width, MathF.Max(0.02f * len, (b - a) * 0.7f));
            return (a, b, width);
        }

        /// <summary>
        /// What a belt must stay clear of (user, 2026-12-29: a belt cannot clip armour, other parts, another belt or
        /// itself). Blocked answers for the vehicle: is anything in the way of a round lying from rear to nose with
        /// this radius. The round in the box mouth and the round at the feed are not asked about (they touch the box
        /// and the gun). Belts: the belts already drawn on this vehicle, as when two boxes feed one gun from two sides.
        /// </summary>
        internal sealed class Space
        {
            public Func<Vector3, Vector3, float, bool> Blocked;
            public readonly List<(Result Belt, float Dia, float Len)> Belts = new();

            internal bool Clips(Result r, float dia, float len)
            {
                int n = r.Rounds.Count;
                float rad = dia * 0.5f;
                for (int i = 0; i < n; i++)
                {
                    var a = r.Rounds[i].Pos - r.Rounds[i].Axis * (len * 0.5f); var b = r.Rounds[i].Pos + r.Rounds[i].Axis * (len * 0.5f);
                    if (Blocked != null && i > 0 && i < n - 1 && Blocked(a, b, rad)) return true;
                    // Itself: any round but its neighbours.
                    for (int j = i + 3; j < n; j++)
                    {
                        var c = r.Rounds[j].Pos - r.Rounds[j].Axis * (len * 0.5f); var d = r.Rounds[j].Pos + r.Rounds[j].Axis * (len * 0.5f);
                        if (Apart(a, b, c, d) < dia * 0.98f) return true;
                    }
                    foreach (var (belt, od, ol) in Belts)
                        foreach (var q in belt.Rounds)
                        {
                            var c = q.Pos - q.Axis * (ol * 0.5f); var d = q.Pos + q.Axis * (ol * 0.5f);
                            if (Apart(a, b, c, d) < rad + od * 0.5f) return true;
                        }
                }
                return false;
            }
        }

        /// <summary>Shortest distance between two line pieces (a to b, c to d).</summary>
        internal static float Apart(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 u = b - a, v = d - c, w = a - c;
            float uu = Vector3.Dot(u, u), uv = Vector3.Dot(u, v), vv = Vector3.Dot(v, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float den = uu * vv - uv * uv, s, t;
            if (den < 1e-10f) { s = 0f; t = vv > 1e-10f ? Math.Clamp(vw / vv, 0f, 1f) : 0f; }
            else
            {
                s = Math.Clamp((uv * vw - vv * uw) / den, 0f, 1f);
                t = vv > 1e-10f ? Math.Clamp((uv * s + vw) / vv, 0f, 1f) : 0f;
                s = uu > 1e-10f ? Math.Clamp((uv * t - uw) / uu, 0f, 1f) : 0f;
            }
            return ((a + u * s) - (c + v * t)).Length();
        }
        /// <summary>Round spacing along the belt: the widest diameter plus the link between two rounds.</summary>
        internal static float Pitch(float dia) => dia * 1.12f;

        internal const float WrapLimitDeg = 30f;
        /// <summary>Sideways bend per link (radians): the noses may close by this share of a diameter.</summary>
        internal static float FanLimit(float dia, float len) => 0.25f * dia / MathF.Max(0.5f * len, dia);
        /// <summary>Twist per link (radians): the round ends may step apart by this share of a diameter.</summary>
        internal static float TwistLimit(float dia, float len) => 0.6f * dia / MathF.Max(0.5f * len, dia);

        /// <summary>
        /// The belt to a gun it may reach from any side (user, 2026-12-29: cannons cannot be rolled in the game, so the
        /// feed is wherever the belt arrives; only the last round must lie along the bore). feed: the point on the bore
        /// line the belt feeds at; up: any direction square to the bore; halfX, halfY: the breech's half width and half
        /// height there. Every direction round the bore is tried and the best belt kept; Angle is where it arrives
        /// (degrees from the gun's right, toward up).
        /// </summary>
        internal static Result SolveAround(End box, Vector3 feed, Vector3 bore, Vector3 up, float halfX, float halfY, float dia, float len, Space space = null)
        {
            bore = Vector3.Normalize(bore);
            up = Square(up, bore);
            var right = Vector3.Cross(up, bore);
            Result best = null;
            const int Steps = 36;
            for (int i = 0; i < Steps; i++)
            {
                float a = i * MathF.Tau / Steps, c = MathF.Cos(a), s = MathF.Sin(a);
                var outward = right * c + up * s;
                // To the breech's face in that direction, then half a round out.
                float reach = MathF.Min(MathF.Abs(c) > 1e-4f ? halfX / MathF.Abs(c) : float.MaxValue, MathF.Abs(s) > 1e-4f ? halfY / MathF.Abs(s) : float.MaxValue) + dia * 0.5f;
                var r = Solve(box, GunEnd(feed, bore, up, halfX, halfY, dia, a * 180f / MathF.PI), dia, len, space);
                if (r == null) continue;
                r.Angle = a * 180f / MathF.PI;
                if (best == null || (r.Valid && !best.Valid) || (r.Valid == best.Valid && (r.Valid ? r.Length < best.Length - 1e-4f : r.Strain < best.Strain))) best = r;
            }
            return best;
        }

        /// <summary>The gun's end of a belt that arrives at this angle round the bore (degrees from the gun's right, toward up).</summary>
        internal static End GunEnd(Vector3 feed, Vector3 bore, Vector3 up, float halfX, float halfY, float dia, float angleDeg)
        {
            bore = Vector3.Normalize(bore); up = Square(up, bore);
            var right = Vector3.Cross(up, bore);
            float a = angleDeg * MathF.PI / 180f, c = MathF.Cos(a), s = MathF.Sin(a);
            var outward = right * c + up * s;
            float reach = MathF.Min(MathF.Abs(c) > 1e-4f ? halfX / MathF.Abs(c) : float.MaxValue, MathF.Abs(s) > 1e-4f ? halfY / MathF.Abs(s) : float.MaxValue) + dia * 0.5f;
            return new End { Pos = feed + outward * reach, Axis = bore, Dir = -outward };
        }

        internal static Result Solve(End box, End gun, float dia, float len, Space space = null)
        {
            float pitch = Pitch(dia);
            float wrapLim = WrapLimitDeg * MathF.PI / 180f, fanLim = FanLimit(dia, len), twistLim = TwistLimit(dia, len);
            box.Dir = Vector3.Normalize(box.Dir); gun.Dir = Vector3.Normalize(gun.Dir);
            box.Axis = Square(box.Axis, box.Dir); gun.Axis = Square(gun.Axis, gun.Dir);
            float gap = (gun.Pos - box.Pos).Length();

            Result best = null; float bestScore = float.MaxValue;
            if (gap < 2f * pitch)
            {
                best = new Result { Issue = Issue.TooClose, Pitch = pitch, Strain = float.MaxValue };
                Limits(best, wrapLim, fanLim, twistLim);
                return best;
            }
            // Handle lengths: how far the belt runs straight out of the box and straight into the gun before it turns.
            var steps = new[] { 0.2f, 0.33f, 0.5f, 0.7f, 0.9f, 1.15f, 1.5f, 2.0f };
            foreach (float fa in steps)
                foreach (float fb in steps)
                {
                    float a = MathF.Max(1.5f * pitch, fa * gap), b = MathF.Max(1.5f * pitch, fb * gap);
                    var r = Try(box, gun, a, b, pitch, wrapLim, fanLim, twistLim, out float score);
                    if (r == null) continue;
                    bool better = best == null
                        || (r.Valid && !best.Valid)
                        || (r.Valid == best.Valid && (r.Valid ? r.Length < best.Length - 1e-4f : score < bestScore));
                    // Clearance is the costly test: only for a belt that would otherwise be taken.
                    if (better && r.Valid && space != null && space.Clips(r, dia, len))
                    {
                        r.Valid = false; r.Issue = Issue.Blocked; score += 100f; r.Strain = score;
                        better = best == null || (!best.Valid && score < bestScore);
                    }
                    if (better) { best = r; bestScore = score; }
                }
            return best ?? new Result { Issue = Issue.TooClose, Pitch = pitch, Strain = float.MaxValue };
        }

        private static void Limits(Result r, float wrapLim, float fanLim, float twistLim)
        {
            const float deg = 180f / MathF.PI;
            r.WrapLimit = wrapLim * deg; r.FanLimit = fanLim * deg; r.TwistLimit = twistLim * deg;
        }

        private static Vector3 Square(Vector3 axis, Vector3 dir)
        {
            var a = axis - Vector3.Dot(axis, dir) * dir;
            return a.LengthSquared() > 1e-10f ? Vector3.Normalize(a) : Perp(dir);
        }

        private static Vector3 Perp(Vector3 d)
        {
            var c = Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            return Vector3.Normalize(c);
        }

        private static Result Try(End box, End gun, float a, float b, float pitch, float wrapLim, float fanLim, float twistLim, out float score)
        {
            score = float.MaxValue;
            Vector3 p0 = box.Pos, p1 = box.Pos + box.Dir * a, p2 = gun.Pos - gun.Dir * b, p3 = gun.Pos;
            // The curve, finely sampled, with its length so far.
            const int N = 400;
            var pts = new Vector3[N + 1]; var acc = new float[N + 1];
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N, u = 1f - t;
                pts[i] = u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
                acc[i] = i == 0 ? 0f : acc[i - 1] + (pts[i] - pts[i - 1]).Length();
            }
            float total = acc[N];
            int links = (int)MathF.Floor(total / pitch);
            if (links < 2 || links > 400) return null;

            // Rounds one pitch apart, counted back from the gun, so the last sits exactly at the feed.
            var pos = new Vector3[links + 1]; var dir = new Vector3[links + 1];
            int seg = 0;
            for (int k = 0; k <= links; k++)
            {
                float s = total - (links - k) * pitch;
                while (seg < N - 1 && acc[seg + 1] < s) seg++;
                float span = acc[seg + 1] - acc[seg], f = span > 1e-9f ? (s - acc[seg]) / span : 0f;
                pos[k] = Vector3.Lerp(pts[seg], pts[seg + 1], f);
                // Tangent from the curve's own derivative at that point.
                float t = (seg + f) / N, u = 1f - t;
                var d = 3f * u * u * (p1 - p0) + 6f * u * t * (p2 - p1) + 3f * t * t * (p3 - p2);
                dir[k] = d.LengthSquared() > 1e-12f ? Vector3.Normalize(d) : (k > 0 ? dir[k - 1] : box.Dir);
            }
            dir[links] = gun.Dir;

            // The round axis carried along without twist, then the twist the gun's end still asks for, spread evenly.
            var axis = new Vector3[links + 1];
            axis[0] = Square(box.Axis, dir[0]);
            for (int k = 1; k <= links; k++) axis[k] = Carry(axis[k - 1], dir[k - 1], dir[k]);
            float rest = SignedAngle(axis[links], gun.Axis, dir[links]);
            // The belt turns over where it runs straight, not inside a turn (a twisted belt cannot wrap): each joint
            // takes a share of the twist by how little it bends.
            var share = new float[links + 1]; float shares = 0f;
            for (int k = 1; k <= links; k++)
            {
                float bend = MathF.Acos(Math.Clamp(Vector3.Dot(dir[k - 1], dir[k]), -1f, 1f));
                share[k] = MathF.Max(0f, 1f - bend / wrapLim);   // a joint at its wrap limit has no twist left to give
                shares += share[k];
            }
            if (shares < 1e-4f) { for (int k = 1; k <= links; k++) share[k] = 1f; shares = links; }
            float turned = 0f, twist = 0f;
            for (int k = 1; k <= links; k++)
            {
                float step = rest * share[k] / shares;
                twist = MathF.Max(twist, MathF.Abs(step));
                turned += step;
                axis[k] = Turn(axis[k], dir[k], turned);
            }
            axis[links] = gun.Axis;

            float wrap = 0f, fan = 0f;
            for (int k = 1; k <= links; k++)
            {
                var c = Vector3.Cross(dir[k - 1], dir[k]);
                float sin = c.Length(), ang = MathF.Atan2(sin, Vector3.Dot(dir[k - 1], dir[k]));
                if (sin < 1e-7f) continue;
                var n = c / sin;                                     // the joint turns about this line
                var mid = Vector3.Normalize(axis[k - 1] + axis[k]);
                float along = MathF.Abs(Vector3.Dot(n, mid));        // about the round's axis: wrap
                wrap = MathF.Max(wrap, ang * along);
                fan = MathF.Max(fan, ang * MathF.Sqrt(MathF.Max(0f, 1f - along * along)));
            }

            var r = new Result { Length = total, Pitch = pitch };
            const float deg = 180f / MathF.PI;
            r.Wrap = wrap * deg; r.Fan = fan * deg; r.Twist = twist * deg;
            Limits(r, wrapLim, fanLim, twistLim);
            float sw = wrap / wrapLim, sf = fan / fanLim, st = MathF.Max(twist / twistLim, MathF.Abs(rest) / MathF.Max(1e-6f, shares * twistLim));
            score = MathF.Max(sw, MathF.Max(sf, st));
            r.Valid = score <= 1f; r.Strain = score;
            if (!r.Valid) r.Issue = score == sw ? Issue.TurnTooTight : score == sf ? Issue.FanTooTight : Issue.TwistTooTight;
            for (int k = 0; k <= links; k++) r.Rounds.Add(new Round { Pos = pos[k], Axis = axis[k], Dir = dir[k] });
            return r;
        }

        /// <summary>v, square to the line "from", turned with that line onto "to" by the shortest turn (no twist).</summary>
        private static Vector3 Carry(Vector3 v, Vector3 from, Vector3 to)
        {
            var c = Vector3.Cross(from, to);
            float sin = c.Length(), cos = Vector3.Dot(from, to);
            if (sin < 1e-7f) return Square(v, to);
            var n = c / sin;
            float ang = MathF.Atan2(sin, cos);
            return Square(Turn(v, n, ang), to);
        }

        private static Vector3 Turn(Vector3 v, Vector3 about, float angle)
        {
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            return v * c + Vector3.Cross(about, v) * s + about * Vector3.Dot(about, v) * (1f - c);
        }

        private static float SignedAngle(Vector3 from, Vector3 to, Vector3 about) =>
            MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), about), Vector3.Dot(from, to));
    }
}
