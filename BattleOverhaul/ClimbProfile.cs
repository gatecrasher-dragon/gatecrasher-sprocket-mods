using System;
using System.Collections.Generic;
using Sprocket.ArtificialIntelligence;
using Sprocket.ContinuousTracks;
using Sprocket.Vehicles.Powertrains.Layouts;
using UnityEngine;
using UnityEngine.AI;

namespace BattleOverhaul
{
    /// <summary>
    /// What slopes one tank can drive, from its design: sprocket force from the powertrain's lowest-gear torque,
    /// weight, track friction and rolling resistance. Computed once per driver, on its first path request.
    /// </summary>
    internal sealed class ClimbProfile
    {
        public string Name = "?";
        public float ClimbDeg;    // steepest grade it can drive up (with margin)
        public float DescendDeg;  // steepest grade it can drive down with grip
        public bool Estimated;    // false = data missing, defaults used
        public string Detail = "";
        public int Mask = -1;          // areas for the first (lenient) query
        public int StrictMask = -1;    // areas for the retry when the route climbs too steep a leg
        public readonly float[] Costs = new float[NavQuery.AreaCount];

        private static readonly Dictionary<IntPtr, ClimbProfile> byDriver = new();

        public static void Reset() => byDriver.Clear();

        public static ClimbProfile For(DriverAI d)
        {
            if (byDriver.TryGetValue(d.Pointer, out var p)) return p;
            p = Compute(d);
            byDriver[d.Pointer] = p;
            Plugin.Logger.LogInfo($"Climb profile {p.Name}: up {p.ClimbDeg:0.0} deg, down {p.DescendDeg:0.0} deg{(p.Estimated ? "" : " (defaults)")}; {p.Detail}");
            return p;
        }

        public static IEnumerable<ClimbProfile> All => byDriver.Values;

        private static ClimbProfile Compute(DriverAI d)
        {
            var p = new ClimbProfile { ClimbDeg = Plugin.ClimbDefault.Value, DescendDeg = Plugin.ClimbDefault.Value + 10f };
            try
            {
                var body = d.body;
                if (body == null) { p.Detail = "no body"; return Finish(p); }
                var root = body.transform.root.gameObject;
                p.Name = root.name;
                float mass = body.mass;
                var pt = root.GetComponentInChildren<VehiclePowertrain>();
                if (pt == null || mass <= 0f) { p.Detail = $"no powertrain (mass {mass:0})"; return Finish(p); }
                var ri = pt.RunInfoEstimation;

                // Track data: final drive, sprocket radius, friction, rolling resistance (first working track).
                float finalDrive = 0f, sprocketR = 0f, mu = 0f, rr = 0f, jobMu = 0f, rrJob = 0f;
                int tracks = 0;
                var props = pt.Propulsion;
                if (props != null)
                    foreach (var ip in props)
                    {
                        if (ip == null) continue;
                        try
                        {
                            var tb = new TrackBehaviour(ip.Pointer);
                            var job = tb.UpdateJob;
                            var info = tb.UpdateInfo;
                            tracks++;
                            if (tracks > 1) continue;
                            finalDrive = job.finalDriveRatio;
                            sprocketR = job.sprocketRadius;
                            jobMu = job.frictionCoefficient;
                            rrJob = job.rollingResistance;
                            mu = info.staticFrictionCoefficient;
                            rr = info.rrParameters.rollingResistanceConstant;
                        }
                        catch { }
                    }

                const float g = 9.81f;
                float weight = mass * g;

                // Peak torque at each powertrain module (engine -> gearbox -> track drives). The track drives' output
                // is the sprocket torque; if a drive reports no output, its input times the final drive is used.
                float propOut = 0f, propIn = 0f;
                var mods = new System.Text.StringBuilder();
                var modules = pt.powertrainModules;
                if (modules != null)
                    foreach (var m in modules)
                    {
                        if (m == null) continue;
                        var ein = new VehicleRotationalEnergy(); var eout = new VehicleRotationalEnergy();
                        try { m.GetInputPeakRotationalEnergy(ref ein); m.GetOutputPeakRotationalEnergy(ref eout); } catch { continue; }
                        var ty = m.Type;
                        mods.Append($" {ty} in {ein.Torque:0}Nm@{ein.RPM:0} out {eout.Torque:0}Nm@{eout.RPM:0};");
                        if (ty == Sprocket.PowertrainLayouts.PowertrainModuleType.Propulsion) { propOut += Math.Abs(eout.Torque); propIn += Math.Abs(ein.Torque); }
                    }
                float sprocketTorque = propOut > 0f ? propOut : propIn * Math.Max(1f, finalDrive);
                float radius = sprocketR > 0.01f ? sprocketR : ri.outputRadius;
                float force = radius > 0.01f ? sprocketTorque / radius : 0f;
                float f = force / weight;
                // Climbing grip: the lower of the track's friction values (it slips onto the dynamic one).
                float muUse = 0f;
                foreach (var v in new[] { mu, jobMu }) if (v > 0.05f) muUse = muUse > 0f ? Math.Min(muUse, v) : v;
                if (muUse <= 0f) muUse = 0.8f;
                float c = rr > 0f && rr < 0.3f ? rr : 0.05f;

                p.Detail = $"mass {mass / 1000f:0.0} t | modules:{mods} | sprocket torque {sprocketTorque:0} Nm, sprocket r {radius:0.000} m, final drive {finalDrive:0.00}, tracks {tracks} | " +
                           $"mu static {mu:0.00} job {jobMu:0.00} -> {muUse:0.00}, rr {c:0.000} | force/weight {f:0.00} (run info: torque {ri.maxOutputTorque:0}, r {ri.outputRadius:0.000}, top {ri.MaxSpeed * 3.6f:0} km/h)";
                if (force <= 0f) return Finish(p);

                // Power limit: sin(t) + c cos(t) <= f  ->  t = asin(f / sqrt(1 + c^2)) - atan(c).
                float k = f / Mathf.Sqrt(1f + c * c);
                float powerDeg = k >= 1f ? 90f : (Mathf.Asin(k) - Mathf.Atan(c)) * Mathf.Rad2Deg;
                // Grip limit: mu cos(t) >= sin(t) + c cos(t)  ->  tan(t) <= mu - c.
                float gripDeg = Mathf.Atan(Math.Max(0f, muUse - c)) * Mathf.Rad2Deg;
                p.ClimbDeg = Math.Max(5f, Math.Min(powerDeg, gripDeg) - Plugin.ClimbMargin.Value);
                p.DescendDeg = Math.Max(p.ClimbDeg, Mathf.Atan(muUse) * Mathf.Rad2Deg - Plugin.ClimbMargin.Value);
                p.Estimated = true;
                p.Detail += $" | power limit {powerDeg:0.0}, grip limit {gripDeg:0.0}";
            }
            catch (Exception e) { p.Detail = $"{e.GetType().Name}: {e.Message}"; }
            return Finish(p);
        }

        /// <summary>Masks and per-band costs: bands near this tank's limit get expensive, bands past it are cut.</summary>
        private static ClimbProfile Finish(ClimbProfile p)
        {
            p.Mask = SlopeNav.MaskUpTo(p.DescendDeg);
            p.StrictMask = SlopeNav.MaskUpTo(p.ClimbDeg);
            for (int i = 0; i < p.Costs.Length; i++) p.Costs[i] = NavMesh.GetAreaCost(i);
            for (int b = 0; b < SlopeNav.BandArea.Length; b++)
            {
                float mid = b == 0 ? SlopeNav.BandMaxDeg[0] * 0.5f : (SlopeNav.BandMaxDeg[b - 1] + SlopeNav.BandMaxDeg[b]) * 0.5f;
                float frac = mid / Math.Max(1f, p.ClimbDeg);
                float t = Mathf.Clamp01((frac - 0.4f) / 0.6f);
                float cost = 1f + 10f * t * t + (frac > 1f ? 10f * (frac - 1f) : 0f);
                p.Costs[SlopeNav.BandArea[b]] = cost;
            }
            return p;
        }
    }
}
