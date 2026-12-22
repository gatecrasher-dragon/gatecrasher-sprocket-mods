using System;
using System.Collections.Generic;
using System.Numerics;
using static ModuleOverhaul.Models.AutoloaderModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Whether an autoloader layout can work, from the gun's round, the carousel's size, the turret ring and where the
    /// linked gun's breech sits, plus the numbers the mechanism is built to (lift height, ram stroke) and the room it needs
    /// (turret roof, reach behind the breech). Pure geometry, shared by the part and the preview.
    /// Carousel frame: origin at the floor centre, y up, the loading station on +z, the ram line running toward -z.
    /// </summary>
    internal static class AutoloaderRules
    {
        internal enum Issue { NoRounds, TooWide, AboveRing, BreechOffCentre, BreechTooClose, BreechTooFar, BreechTooLow, BreechTooHigh }

        /// <summary>The longest gap the rammer bridges between the round's nose and the breech face.</summary>
        internal const float MaxGap = 0.7f;   // how far the rammer carries the round past its nose to the breech
        /// <summary>The farthest the ram line may pass beside the carousel's axis (the lift shifts the round across).</summary>
        internal const float MaxOffset = 0.15f;

        internal sealed class Result
        {
            public readonly List<Issue> Issues = new();
            public bool Valid => Issues.Count == 0;
            public int Rounds;
            /// <summary>Lift height to build the model with (the model's liftHeight argument).</summary>
            public float LiftHeight;
            /// <summary>Ram line height; the station's nose and the breech face along the ram line (+z outward).</summary>
            public float RamY, NoseZ, BreechZ;
            /// <summary>Highest point the cycle reaches; farthest point behind the station (both carousel frame).</summary>
            public float Roof, Rear;
            /// <summary>Bounds the breech face may lie in along the ram line, and the ram line height range.</summary>
            public float BreechZMin, BreechZMax, RamYMin, RamYMax;
            /// <summary>T64: the planned charge swing (seconds after the lift starts) for the animation.</summary>
            public float SwingStart, SwingTime;
        }

        /// <param name="radius">The part's outer radius.</param>
        /// <param name="ringY">Turret ring plane height above the carousel floor; ringRadius its radius.</param>
        /// <param name="breech">The breech face centre at the loading elevation, in the carousel frame after the
        /// mechanism has been turned to face the gun: x the ram line's offset beside the axis, y its height, z its
        /// distance out along the station's side.</param>
        internal static Result Check(Variant v, Round r, float radius, float ringY, float ringRadius, Vector3 breech, float axisOffset = 0f)
        {
            var res = new Result { Rounds = Capacity(v, r, radius), RamY = breech.Y, BreechZ = breech.Z };
            if (res.Rounds <= 0) res.Issues.Add(Issue.NoRounds);
            if (ringRadius > 0f && radius + axisOffset > ringRadius + 1e-3f) res.Issues.Add(Issue.TooWide);   // its sweep as the turret turns
            if (Height(v, r) > ringY + 1e-3f) res.Issues.Add(Issue.AboveRing);
            if (MathF.Abs(breech.X) > MaxOffset) res.Issues.Add(Issue.BreechOffCentre);

            float inner = Inner(radius), r1 = inner - 0.03f, cd = ChargeDia(r);
            if (v == Variant.T72)
            {
                // The lifted cassette holds both pieces between r1 - length and r1; the rammer stands behind it.
                float len = Math.Max(r.Proj, r.Charge);
                res.NoseZ = r1 - len;
                res.RamYMin = ringY + 0.18f;          // the lifted cassette (two tiers) clears the ring
                res.RamYMax = float.MaxValue;         // the rails grow with it
                res.LiftHeight = breech.Y + 0.17f;
                res.Roof = res.LiftHeight + 0.05f;
                res.Rear = r1 + 0.03f + 0.16f;
            }
            else
            {
                // T64: the unfolded round lies projectile base to charge front at the hinge, stub outward.
                float q = cd * 0.5f * 0.95f + 0.012f, hz = ChargeRadius(r, inner) - q;
                res.NoseZ = hz - 0.006f - r.Proj;
                res.RamYMin = ringY + cd * 0.5f + 0.02f;   // fully unfolded at the ram line, still clear of the ring
                res.RamYMax = TelescopeTop(r, inner, hz, q);
                res.LiftHeight = breech.Y;
                res.Rear = hz + 0.006f + r.Charge + 0.03f + 0.16f;
                if (breech.Y >= res.RamYMin)
                {
                    var plan = PlanSwing(r, radius, hz, q, breech.Y, ringY);
                    res.Roof = plan.Roof; res.SwingStart = plan.Start; res.SwingTime = plan.Time;
                }
                else res.Roof = breech.Y + r.Charge;
            }
            res.BreechZMax = res.NoseZ;
            res.BreechZMin = res.NoseZ - MaxGap;
            if (breech.Z > res.BreechZMax + 1e-3f) res.Issues.Add(Issue.BreechTooClose);
            if (breech.Z < res.BreechZMin - 1e-3f) res.Issues.Add(Issue.BreechTooFar);
            if (breech.Y < res.RamYMin - 1e-3f) res.Issues.Add(Issue.BreechTooLow);
            if (breech.Y > res.RamYMax + 1e-3f) res.Issues.Add(Issue.BreechTooHigh);
            return res;
        }

        /// <summary>T64: the highest ram line the three-stage arm reaches from its low mount.</summary>
        private static float TelescopeTop(Round r, float inner, float hz, float q)
        {
            float s = Slot(r), yp = FloorHeight + s + 0.1f, gy = FloorHeight + s - 0.006f;
            float d0 = MathF.Sqrt(hz * hz + (gy - yp) * (gy - yp));
            float ext = 2f * (0.77f * d0 - 0.05f), d1 = d0 + ext;
            // |G1 - P| = d1 with G1 = (0, h + q, hz)
            float dy = MathF.Sqrt(Math.Max(0f, d1 * d1 - hz * hz));
            return yp + dy - q;
        }

        private static float Ease(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
        private static float Seg(float t, float a, float b) => Math.Clamp((t - a) / (b - a), 0f, 1f);

        /// <summary>
        /// T64 charge swing: the lift runs 0..0.8 s; the charge turns about the hinge (u 0 upright .. 1 flat, stub outward)
        /// only as far as the ring allows: any part of it outside the cylinder must be above the ring. One eased swing is
        /// fitted under that limit, as early as possible (ties to the longer swing). Returns the highest point reached.
        /// </summary>
        internal static (float Roof, float Start, float Time) PlanSwing(Round r, float radius, float hz, float q, float ramY, float ringY)
        {
            // Cached in memory: everything the plan depends on, to 0.1 mm. A design that is not being changed costs a lookup.
            static int Mm(float v) => (int)MathF.Round(v * 10000f);
            var key = (Mm(r.Cal), Mm(r.Charge), Mm(ChargeDia(r)), Mm(radius), Mm(hz), Mm(q), Mm(ramY), Mm(ringY));
            lock (swingCache)
                if (swingCache.TryGetValue(key, out var known)) return known;
            var plan = SearchSwing(r, radius, hz, q, ramY, ringY);
            lock (swingCache) swingCache[key] = plan;
            return plan;
        }

        private static readonly Dictionary<(int, int, int, int, int, int, int, int), (float Roof, float Start, float Time)> swingCache = new();

        private static (float Roof, float Start, float Time) SearchSwing(Round r, float radius, float hz, float q, float ramY, float ringY)
        {
            float cd = ChargeDia(r), rc = cd * 0.5f, hy0 = FloorHeight + Slot(r) - 0.006f, top = ramY - (hy0 - q);
            // Sample points of the charge relative to the hinge with u = 0: the axis runs up from (0, 0.006, q).
            var pts = new List<Vector3>();
            for (int i = 0; i <= 12; i++)
            {
                float a = 0.006f + r.Charge * i / 12f;
                foreach (var o in new[] { new Vector3(0, 0, q - rc), new Vector3(0, 0, q + rc), new Vector3(rc, 0, q), new Vector3(-rc, 0, q) })
                    pts.Add(new Vector3(o.X, a, o.Z));
            }
            Vector3 At(Vector3 p, float u, float ly)
            {
                float th = MathF.PI * 0.5f * u, c = MathF.Cos(th), s = MathF.Sin(th);
                // Rotation about x taking +y toward +z: (y, z) -> (y c - z s, y s + z c)
                return new Vector3(p.X, hy0 + ly + p.Y * c - p.Z * s, hz + p.Y * s + p.Z * c);
            }
            bool Clear(float u, float ly)
            {
                foreach (var p in pts)
                {
                    var w = At(p, u, ly);
                    if (w.Y < ringY && w.X * w.X + w.Z * w.Z > radius * radius) return false;
                }
                return true;
            }
            var lim = new List<(float T, float A)>();
            for (float t = 0f; t <= 1.7f; t += 0.01f)
            {
                float ly = top * Ease(Seg(t, 0f, 0.8f)), al;
                if (Clear(1f, ly)) al = 1f;
                else { float lo = 0f, hi = 1f; for (int it = 0; it < 12; it++) { float mid = (lo + hi) * 0.5f; if (Clear(mid, ly)) lo = mid; else hi = mid; } al = lo; }
                lim.Add((t, al));
            }
            var fits = new List<(float T0, float D)>();
            for (float d = 0.4f; d <= 1.2f; d += 0.05f)
                for (float t0 = 0f; t0 <= 1.7f - d; t0 += 0.01f)
                {
                    bool ok = true;
                    foreach (var (t, al) in lim) if (Ease(Seg(t, t0, t0 + d)) > al + 1e-4f) { ok = false; break; }
                    if (ok) { fits.Add((t0, d)); break; }
                }
            if (fits.Count == 0) return (ramY + r.Charge, 0f, 0.4f);
            float best = float.MaxValue; foreach (var f in fits) best = Math.Min(best, f.T0 + f.D);
            float s0 = 0f, sd = -1f;
            foreach (var f in fits) if (f.T0 + f.D <= best + 0.06f && f.D > sd) { s0 = f.T0; sd = f.D; }
            float roof = ramY + rc;
            foreach (var (t, _) in lim)
            {
                float ly = top * Ease(Seg(t, 0f, 0.8f)), u = Ease(Seg(t, s0, s0 + sd));
                foreach (var p in pts) roof = Math.Max(roof, At(p, u, ly).Y);
            }
            return (roof + 0.02f, s0, sd);   // margin for the holder and clips around the charge
        }
    }
}
