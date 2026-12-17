using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// What happens when only part of a shell's face meets armour (an edge contact found by the
    /// volumetric shell check). Shared by battle (ShellVolume) and the armour overlay, so the
    /// designer preview matches what happens in battle.
    ///
    /// 35 parallel rays across the shell's face (centre + rings of 6, 12, 16, equal-area weighted)
    /// measure the contact fraction f: the share of the cross-section meeting armour within half a
    /// calibre of the first contact. Then:
    ///   f >= full-hit fraction              -> full hit;
    ///   armour on both sides (slot narrower than the shell) -> wedged: always hits one edge;
    ///   one side                            -> caught with chance f / full, otherwise glances off.
    /// Caught and wedged shells get the edge bonus (armour by an edge is weaker); a glancing shell is
    /// turned away and its next hit penetrates less (it tumbles). HE always bursts at the
    /// edge, and HEAT always bursts, with its jet on the shell's axis.
    ///
    /// A glancing shell clips the edge: its rim cuts through the armour it overlaps, a volume of
    /// (contact fraction x cross-section) x the plate's line-of-sight thickness there (MeasureClip). Cutting
    /// it costs kinetic energy in proportion: the shell's whole energy would punch a full-calibre hole as deep
    /// as its penetration, so it loses (clipped RHA-equivalent volume / that hole's volume) of its energy.
    /// Part of the clipped armour flies on as fragments along the shell's path (ClipFragments), their
    /// number proportional to the volume; materials that throw no spall (textolite, ceramics, rubber) give none.
    /// </summary>
    internal static class EdgeContact
    {
        internal static ConfigEntry<float> FullHitFraction, EdgeBonus, GlanceDeflectionDeg, TumblePenalty;
        internal static ConfigEntry<float> ClipFragmentShare, ClipFragmentGrams, ClipFragmentConeDeg;
        internal static ConfigEntry<int> ClipMaxFragments;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Shell volume";
            FullHitFraction = config.Bind(s, "Full-hit contact fraction", 0.75f,
                "Share of the shell's cross-section that must meet armour for an edge contact to count as a full hit. " +
                "Below it, a shell touching armour on one side is caught with chance (share / this), otherwise it glances off.");
            EdgeBonus = config.Bind(s, "Edge penetration bonus", 1.25f,
                "Armour by an edge is weaker (the plug is not supported on all sides). A caught or wedged shell's kinetic " +
                "penetration x up to this: the full bonus for a sliver of contact, none at the full-hit contact fraction.");
            GlanceDeflectionDeg = config.Bind(s, "Glance max deflection (deg)", 10f,
                "A shell glancing off an edge turns away from the armour by up to this (in proportion to its contact).");
            ApheConfig.RemoveOrphan(config, s, "Glance max speed loss"); // the clip's cut volume sets the speed loss
            ClipFragmentShare = config.Bind(s, "Clip fragment share", 0.5f,
                "Share of the armour a glancing shell cuts from an edge that flies on as fragments (the rest is dust and small chips).");
            ClipFragmentGrams = config.Bind(s, "Clip fragment mass (g)", 10f, "Mass of each fragment cut from an edge.");
            ClipFragmentConeDeg = config.Bind(s, "Clip fragment cone (deg)", 20f, "Clip fragments fly within this angle of the shell's path.");
            ClipMaxFragments = config.Bind(s, "Clip max fragments", 30, "Most fragments one edge clip throws.");
            TumblePenalty = config.Bind(s, "Tumble penetration penalty", 0.4f,
                "A glancing shell is yawed: its next hit's kinetic penetration is reduced by up to this share.");
        }

        internal enum Kind { None, Full, Caught, Wedged, Glance }

        internal struct Result
        {
            public Kind Outcome;
            /// <summary>Contact fraction of the cross-section (0..1).</summary>
            public float Fraction;
            public bool TwoSided;
            /// <summary>Chance of being caught (one-sided contacts; 1 otherwise).</summary>
            public float CatchChance;
            /// <summary>Lateral offset of the line the hit is processed on (Full/Caught/Wedged).</summary>
            public Vector3 Offset;
            /// <summary>Kinetic penetration multiplier for this hit (edge bonus).</summary>
            public float PenetrationMultiplier;
            /// <summary>Glance: new direction, speed factor, lateral shift clear of the edge, next-hit multiplier.</summary>
            public Vector3 GlanceDirection, GlanceShift;
            public float GlanceSpeedFactor, TumbleMultiplier, DeflectionDeg;
            /// <summary>Lateral offset of the contact's centre (the middle of the overlapped part of the face).</summary>
            public Vector3 Centroid;
            /// <summary>Glance: armour cut from the edge (cm3; 0 = not measured) and fragments thrown.</summary>
            public float ClipVolumeCm3;
            public int ClipFragments;
            /// <summary>Distance along the path of the first contact.</summary>
            public float ContactDistance;

            public string Describe()
            {
                string share = $"{Fraction * 100f:0}% of the shell on armour ({(TwoSided ? "both sides: gap narrower than the shell" : "one side")})";
                return Outcome switch
                {
                    Kind.Full => $"Edge contact: {share}: full hit.",
                    Kind.Wedged => $"Edge contact: {share}: wedged, hits the edge with x{PenetrationMultiplier:0.00} penetration.",
                    Kind.Caught => $"Edge contact: {share}: caught ({CatchChance * 100f:0}% chance), x{PenetrationMultiplier:0.00} penetration.",
                    Kind.Glance => $"Edge contact: {share}: glances off ({(1f - CatchChance) * 100f:0}% chance), turned {DeflectionDeg:0.#} deg, " +
                                   (ClipVolumeCm3 > 0f ? $"clips {ClipVolumeCm3:0.#} cm3 of the edge ({ClipFragments} fragments), " : "") +
                                   $"{(1f - GlanceSpeedFactor) * 100f:0}% slower, next hit x{TumbleMultiplier:0.00} penetration.",
                    _ => "",
                };
            }
        }

        // Sample pattern: unit-disc points and equal-area weights (sum 1).
        private static readonly Vector2[] points;
        private static readonly float[] weights;

        static EdgeContact()
        {
            var p = new List<Vector2>();
            var w = new List<float>();
            p.Add(Vector2.zero); w.Add(1f / 36f);
            // The rim ring has 16 points so it contains the rim rays of the flight check (4, 8 or 16).
            (float r, int n, float area)[] rings = { (1f / 3f, 6, 8f / 36f), (2f / 3f, 12, 16f / 36f), (1f, 16, 11f / 36f) };
            foreach (var (r, n, area) in rings)
                for (int i = 0; i < n; i++)
                {
                    float a = (i + (n == 12 ? 0.5f : 0f)) * (2f * Mathf.PI / n);
                    p.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
                    w.Add(area / n);
                }
            points = p.ToArray();
            weights = w.ToArray();
        }

        /// <summary>
        /// Evaluates an edge contact. probe(lateralOffset) returns the distance along dir at which a
        /// parallel ray offset sideways by lateralOffset first meets armour (+inf for none).
        /// rng null = deterministic (the overlay shows the more likely outcome).
        /// </summary>
        internal static Result Evaluate(Func<Vector3, float> probe, Vector3 dir, float radius, float firstContact,
            float calibre, int ammoKind, System.Random rng)
        {
            var res = new Result { Outcome = Kind.None, PenetrationMultiplier = 1f, TumbleMultiplier = 1f, GlanceSpeedFactor = 1f,
                                   CatchChance = 1f, ContactDistance = firstContact };
            dir = dir.normalized;
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(dir, u).normalized;
            float window = 0.5f * calibre;

            int n = points.Length;
            var lateral = new Vector3[n];
            var hit = new bool[n];
            float f = 0f;
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                lateral[i] = (u * points[i].x + v * points[i].y) * radius;
                float d = probe(lateral[i]);
                hit[i] = d <= firstContact + window;
                if (!hit[i]) continue;
                f += weights[i];
                centroid += lateral[i] * weights[i];
            }
            if (f <= 0f) return res; // nothing within reach after all: leave the shot alone
            centroid /= f;
            res.Fraction = f;
            res.Centroid = centroid;

            float full = Mathf.Clamp(FullHitFraction.Value, 0.05f, 1f);
            Vector3 side = centroid.sqrMagnitude > 1e-12f ? centroid.normalized : u;
            // Two-sided: armour well over on both sides of the shell's axis.
            bool pos = false, neg = false;
            for (int i = 0; i < n; i++)
            {
                if (!hit[i]) continue;
                float along = Vector3.Dot(lateral[i], side) / radius;
                if (along > 0.3f) pos = true;
                if (along < -0.3f) neg = true;
            }
            res.TwoSided = pos && neg;
            float t = Mathf.Clamp01(f / full); // 1 = full contact
            float bonus = 1f + (Math.Max(1f, EdgeBonus.Value) - 1f) * (1f - t);

            if (f >= full)
            {
                res.Outcome = Kind.Full;
                res.Offset = NearestAxis(lateral, hit, Vector3.zero);
                return res;
            }

            if (res.TwoSided)
            {
                // Pick an edge: weighted by how much of the shell overlaps each side.
                float wPos = 0f, wNeg = 0f;
                for (int i = 0; i < n; i++)
                    if (hit[i]) { if (Vector3.Dot(lateral[i], side) >= 0f) wPos += weights[i]; else wNeg += weights[i]; }
                bool pickPos = rng == null ? wPos >= wNeg : rng.NextDouble() * (wPos + wNeg) < wPos;
                res.Outcome = Kind.Wedged;
                res.Offset = NearestAxis(lateral, hit, pickPos ? side : -side);
                res.PenetrationMultiplier = bonus;
                return res;
            }

            // One side.
            res.CatchChance = t;
            bool caught = ammoKind == AmmoKinds.HE || AmmoKinds.IsHeat(ammoKind) // fuzed on contact (any ray): never glance
                          || (rng == null ? t >= 0.5f : rng.NextDouble() < t);
            if (caught)
            {
                res.Outcome = Kind.Caught;
                res.Offset = NearestAxis(lateral, hit, side);
                res.PenetrationMultiplier = bonus;
                return res;
            }

            // Glance: turned away from the armour, slowed, moved just clear of the edge.
            res.Outcome = Kind.Glance;
            res.DeflectionDeg = Math.Max(0f, GlanceDeflectionDeg.Value) * t;
            float a = res.DeflectionDeg * Mathf.Deg2Rad;
            res.GlanceDirection = (dir * Mathf.Cos(a) - side * Mathf.Sin(a)).normalized;
            res.GlanceSpeedFactor = 1f; // set by the clip (MeasureClip), which needs the plate's thickness
            res.TumbleMultiplier = 1f - Mathf.Clamp01(TumblePenalty.Value) * t;
            float edge = float.PositiveInfinity; // where the armour starts, measured along 'side'
            for (int i = 0; i < n; i++)
                if (hit[i]) edge = Math.Min(edge, Vector3.Dot(lateral[i], side));
            float shift = Math.Max(0f, radius - edge) + 0.005f;
            res.GlanceShift = -side * shift;
            return res;
        }

        /// <summary>The contact sample closest to the axis (optionally only on one side).</summary>
        private static Vector3 NearestAxis(Vector3[] lateral, bool[] hit, Vector3 side)
        {
            Vector3 best = Vector3.zero;
            float bestD = float.PositiveInfinity;
            for (int i = 0; i < lateral.Length; i++)
            {
                if (!hit[i]) continue;
                if (side != Vector3.zero && Vector3.Dot(lateral[i], side) < 0f) continue;
                float d = lateral[i].sqrMagnitude;
                if (d < bestD) { bestD = d; best = lateral[i]; }
            }
            return best;
        }

        // --- edge clip: the armour a glancing shell cuts, its slowdown and the fragments --------------

        internal struct Clip
        {
            public bool Found;
            /// <summary>Line-of-sight thickness of the plate on the contact's centre line (m), volume cut (m3), mass cut (kg).</summary>
            public float LosM, VolumeM3, RemovedKg;
            /// <summary>Share of the shell's kinetic energy spent cutting it, and the resulting speed factor.</summary>
            public float EnergyLoss, SpeedFactor;
            public ArmourDef Material;
            /// <summary>Where the clipped armour leaves the plate (on the contact's centre line, past the far face).</summary>
            public Vector3 Exit;
        }

        /// <summary>
        /// Measures the clip of a glancing shell: a probe along the contact's centre line (start + edge.Centroid)
        /// gives the plate's line-of-sight thickness and material there. penMm: the shell's kinetic
        /// penetration (RHA) at this speed. probe should run with SimRole.Probe.
        /// </summary>
        internal static Clip MeasureClip(Func<PenetratorInfo, IPenetrationSimulation> probe, Vector3 start, Vector3 dir, in Result edge,
            float radius, float penMm)
        {
            var c = new Clip { SpeedFactor = 1f };
            if (probe == null || edge.Fraction <= 0f || radius <= 0f) return c;
            dir = dir.normalized;
            var s = HeatContact.Probe(probe, start + edge.Centroid, dir);
            if (!s.Found || s.LosM <= 0f) return c;
            c.Found = true;
            c.LosM = s.LosM;
            c.Material = s.Material;
            float face = MathF.PI * radius * radius;
            c.VolumeM3 = edge.Fraction * face * s.LosM;
            c.RemovedKg = c.VolumeM3 * (s.Material?.Density ?? 7850f);
            float ke = s.Material?.Ke ?? 1f;
            float hole = face * Math.Max(1e-4f, penMm / 1000f);
            c.EnergyLoss = Math.Clamp(c.VolumeM3 * ke / hole, 0f, 0.95f);
            c.SpeedFactor = MathF.Sqrt(1f - c.EnergyLoss);
            c.Exit = s.Point + dir * (s.LosM + 0.002f);
            return c;
        }

        /// <summary>The fragments a clip throws, flying on from where it leaves the plate (dir: the shell's path before the glance).</summary>
        internal static List<PenetratorInfo> ClipFragments(in Clip clip, Vector3 dir, float speed, System.Random rng)
        {
            var list = new List<PenetratorInfo>();
            if (!clip.Found || (clip.Material != null && clip.Material.NoSpall) || speed < 1f) return list;
            float ejected = clip.RemovedKg * Math.Clamp(ClipFragmentShare?.Value ?? 0.5f, 0f, 1f);
            float each = Math.Max(0.1f, ClipFragmentGrams?.Value ?? 10f) / 1000f;
            int n = (int)Math.Floor(ejected / each);
            if (n == 0 && ejected >= 0.3f * each) { n = 1; each = ejected; }
            n = Math.Min(n, Math.Max(0, ClipMaxFragments?.Value ?? 30));
            if (n == 0) return list;
            ushort constant;
            try { constant = DamageModelRules.SpallFragmentPenetratorConstant; } catch { constant = 1000; }
            float density = clip.Material?.Density ?? 7850f;
            float diameter = HeConfig.FragmentDiameterM(each);
            float cone = Math.Clamp(ClipFragmentConeDeg?.Value ?? 20f, 0f, 90f) * Mathf.Deg2Rad;
            dir = dir.normalized;
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(dir, u).normalized;
            for (int i = 0; i < n; i++)
            {
                float a = cone * MathF.Sqrt((float)rng.NextDouble());
                float phi = (float)(rng.NextDouble() * Math.PI * 2.0);
                Vector3 d = (dir * MathF.Cos(a) + (u * MathF.Cos(phi) + v * MathF.Sin(phi)) * MathF.Sin(a)).normalized;
                float fs = speed * (0.6f + 0.4f * (float)rng.NextDouble());
                list.Add(new PenetratorInfo(each, diameter, density, 5f, constant, clip.Exit, d * fs));
            }
            return list;
        }

        /// <summary>Penetrator constant that scales the game's kinetic penetration by mult (penetration ~ constant^-1.43).</summary>
        internal static ushort ScaleConstant(ushort constant, float mult)
        {
            if (constant == 0 || mult <= 0f || Math.Abs(mult - 1f) < 1e-4f) return constant;
            double c = constant / Math.Pow(mult, 1.0 / 1.43);
            return (ushort)Math.Clamp(Math.Round(c), 1, ushort.MaxValue);
        }

        // --- battle: per-shell effects carried from the flight check to the hit -------------------

        private static readonly Dictionary<int, float> penetrationMultiplier = new Dictionary<int, float>();
        private static readonly Dictionary<int, Vector3> heatAxis = new Dictionary<int, Vector3>();

        internal static void AddPenetrationMultiplier(int id, float mult)
        {
            penetrationMultiplier[id] = penetrationMultiplier.TryGetValue(id, out float m) ? m * mult : mult;
            if (penetrationMultiplier.Count > 512) penetrationMultiplier.Clear();
        }

        internal static float TakePenetrationMultiplier(int id)
        {
            if (!penetrationMultiplier.TryGetValue(id, out float m)) return 1f;
            penetrationMultiplier.Remove(id);
            return m;
        }

        internal static void SetHeatAxis(int id, Vector3 offset)
        {
            heatAxis[id] = offset;
            if (heatAxis.Count > 512) heatAxis.Clear();
        }

        internal static bool TakeHeatAxis(int id, out Vector3 offset)
        {
            if (!heatAxis.TryGetValue(id, out offset)) return false;
            heatAxis.Remove(id);
            return true;
        }
    }
}
