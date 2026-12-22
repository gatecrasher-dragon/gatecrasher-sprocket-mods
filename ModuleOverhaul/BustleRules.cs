using System;
using System.Collections.Generic;
using System.Numerics;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using BM = ModuleOverhaul.Models.BustleModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// What a bustle autoloader can do with a given box and gun (pure geometry, System.Numerics). Everything is in the
    /// part's frame: x right, y up from the box floor, z forward (toward the gun) from the box's centre; the box's front
    /// face is at z = L/2 and the ramming line leaves it there through the loading guide.
    /// The gun loads at the elevation where its bore runs through the tray hinge; the tray spans from the hinge to the
    /// breech and must leave the breech room to recoil when stowed upright.
    /// </summary>
    internal static class BustleRules
    {
        internal enum Issue { NoLoop, TooShort, GunBehind, NotFacingGun, BreechOffCentre, TooSteep, BreechTooClose, BreechTooFar }

        internal const float MaxTray = 1.6f, Margin = 0.05f, TrayThickness = 0.05f, MaxOffCentre = 0.15f, MaxYaw = 10f;

        // Cycle timing (the approved preview, Prerender BustleAnim): seconds.
        internal const float Start = 0.2f, StepTime = 0.45f, Settle = 0.15f, FoldTime = 0.45f,
            RamBase = 0.3f, RamSpeed = 1.66f, RetractBase = 0.2f, RetractSpeed = 2.13f;

        /// <summary>The gun's recoil stroke (m), estimated from its calibre.</summary>
        internal static float Recoil(float calibre) => Math.Max(0.25f, calibre * 2.8f);

        internal sealed class Result
        {
            public int Rounds;
            /// <summary>Loading elevation (degrees, muzzle up), tray length from the hinge to the breech, recoil allowed for.</summary>
            public float Angle, MaxAngle, Gap, Tray, Recoil, Stroke;
            /// <summary>Tray stages, the stowed tray's height above its pivot, seconds to run it out (or in).</summary>
            public int Stages = 1;
            public float Stowed, Extend;
            public readonly List<Issue> Issues = new();
            public bool Valid => Issues.Count == 0 && Rounds > 0;
        }

        /// <summary>The hinge (start of the ramming corridor) in the part's frame.</summary>
        internal static Vector3 Hinge(BM.Info i) => new(0f, i.RamY, i.L * 0.5f + i.Guide);

        internal static Result Check(AL.Round r, Vector3 size, Vector3 pivot, Vector3 breech)
        {
            var res = new Result { Recoil = Recoil(r.Cal) };
            var info = BM.Measure(r, size, 0f);
            res.Rounds = info.Count;
            if (info.Count <= 0)
            {
                res.Issues.Add(info.ZBase + BM.RearGap > info.L ? Issue.TooShort : Issue.NoLoop);
                return res;
            }
            var h = Hinge(info);
            var v = pivot - h;
            if (v.Z < 0.05f) { res.Issues.Add(Issue.GunBehind); return res; }
            var bore = pivot - breech;
            if (MathF.Atan2(MathF.Abs(bore.X), Math.Max(1e-4f, bore.Z)) * 180f / MathF.PI > MaxYaw) res.Issues.Add(Issue.NotFacingGun);
            if (MathF.Abs(pivot.X) > MaxOffCentre || MathF.Abs(breech.X) > MaxOffCentre) res.Issues.Add(Issue.BreechOffCentre);
            res.Angle = MathF.Atan2(v.Y, v.Z) * 180f / MathF.PI;
            res.MaxAngle = BM.MaxTilt(info);   // shorter for longer rounds: the round lifts as it bends onto the tray
            if (MathF.Abs(res.Angle) > res.MaxAngle) res.Issues.Add(Issue.TooSteep);
            res.Gap = v.Length() - bore.Length();
            if (res.Gap < res.Recoil + Margin + TrayThickness) res.Issues.Add(Issue.BreechTooClose);
            if (res.Gap > MaxTray) res.Issues.Add(Issue.BreechTooFar);
            res.Tray = MathF.Round(Math.Clamp(res.Gap, 0.05f, MaxTray) * 100f) / 100f;
            res.Stroke = info.ZBase + info.Guide + res.Tray;
            var tel = BM.Measure(r, size, res.Tray);
            res.Stages = tel.Stages; res.Stowed = tel.StageLen + (tel.Stages > 1 ? 0.015f : 0f); res.Extend = tel.ExtendTime;
            return res;
        }

        internal static float RamTime(float stroke) => RamBase + stroke / RamSpeed;
        internal static float RetractTime(float stroke) => RetractBase + stroke / RetractSpeed;
    }
}
