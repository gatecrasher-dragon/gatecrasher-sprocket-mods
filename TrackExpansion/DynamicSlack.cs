using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.ContinuousTracks;
using Sprocket.Powertrains.Propulsion;

namespace TrackExpansion
{
    /// <summary>
    /// Dynamic track slack (user, 2026-12-29; design\research-dynamic-slack.md). The span the sprocket pulls on goes taut and
    /// the slack collects in the span it pays track out into, following the sprocket's torque, not the travel direction:
    /// drive, brakes, engine braking and gravity all count, the amount scales with the torque, near zero torque the belt
    /// keeps its built shape, and each track follows its own sprocket.
    ///
    /// Vanilla rotates the links pinned to the sprocket (and half as much at the idler) by a wind-up of sprocket rotation,
    /// moving track between the return run and the lower run. After vanilla's TrackBehaviour.FixedUpdate (main thread; the
    /// belt job is complete there and is scheduled after it) we replace that angle with one from the belt's reaction torque
    /// on the sprocket, and pin one link under the road wheel nearest the sprocket, so the sprocket-side lower span has a
    /// length of its own:
    /// - front sprocket pulling: return run and rear lower span taut, sprocket→first road wheel sags;
    /// - rear sprocket pulling: sprocket→last road wheel taut, return run and idler→first road wheel sag;
    /// - braking / held back: the reverse of each.
    /// No job code is patched; only data the job reads is written.
    /// </summary>
    internal static class DynamicSlack
    {
        private const float Deadband = 0.03f;     // |torque| / (μ·N·R) below this: no span is loaded, the slack stays put
        private const float Relax = 0.2f;         // with no load, rolling lets the slack settle back at this share of sprocket rotation
        private const float Cap = 1.0f;           // rad; the pinned arc's trimmed ends leave about this much free wrap before it kinks
        private const float Taut = 0.004f;        // average link stretch at which the pulled span counts as taut
        private const float WindRate = 2f;        // rad/s; the fastest the sprocket winds slack across, whatever its speed
        private const float Gain = 400f;          // rad/s per unit of stretch error
        private const float Smoothing = 0.1f;     // s; stretch readings are averaged over about this long

        /// <summary>The master strength from the config (1 = base): scales the taut target, and divides
        /// the load deadband and the settling rate.</summary>
        private static float Strength() => Math.Clamp(Plugin.SlackStrength?.Value ?? 1f, 0.1f, 4f);

        private sealed class State
        {
            internal IntPtr Belt;
            internal IntPtr Track;
            internal float Theta;
            internal int Slot = -1, Wheel = -1;
            internal sbyte OrigAnchor;
            internal byte OrigFlags;
            internal bool Pinned;
            internal float DZ, DY;          // the barrier link's built offset from its wheel centre
            internal bool ChainsReady;
            internal int PosFrom, PosPairs, NegFrom, NegPairs;
            internal bool ReturnIsPos;      // a positive angle pulls on the return run
            internal float StretchPos, StretchNeg;
            internal readonly List<(int slot, int wheel, float rz, float ry)> IdlerSlots = new();
        }

        private static readonly Dictionary<IntPtr, State> States = new();
        private static readonly Dictionary<IntPtr, State> ByBelt = new();

        // Offsets, read from the interop field infos once.
        private static bool ready, failed;
        private static int tbPowS, tbJob, tbWheels, wheelSize, wheelFlags, wheelZ;
        private static int psOmega;
        private static int psTensionTorque, jobFriction, jobNormal, jobRadius, jobMaxOffset;
        private static int beltSegCount, beltRest, beltFlags, beltAnchor, beltWheelPos, beltRadii, beltBroken, beltSim, simPinAngle, beltPos, beltSprocketIndex, simPitch;

        private static bool Init()
        {
            if (ready) return true;
            if (failed) return false;
            try
            {
                tbPowS = Offset<TrackBehaviour>("powS");
                tbJob = Offset<TrackBehaviour>("powertrainJob");
                tbWheels = Offset<TrackBehaviour>("wheels");
                wheelSize = ValueSize<Wheel>();
                wheelFlags = Offset<Wheel>("flags") - 0x10;
                wheelZ = Offset<Wheel>("localPosition") - 0x10 + 8;
                psTensionTorque = Offset<PowertrainState>("beltTensionTorque") - 0x10;
                psOmega = Offset<PowertrainState>("sprocketAngularVelocity") - 0x10;
                jobFriction = Offset<PowertrainUpdateJob>("frictionCoefficient") - 0x10;
                jobNormal = Offset<PowertrainUpdateJob>("totalNormalForce") - 0x10;
                jobRadius = Offset<PowertrainUpdateJob>("sprocketRadius") - 0x10;
                jobMaxOffset = Offset<PowertrainUpdateJob>("maxTensionOffset") - 0x10;
                beltSegCount = Offset<TrackBeltBehaviour>("segmentCount");
                beltRest = Offset<TrackBeltBehaviour>("segmentPathRestPositions");
                beltFlags = Offset<TrackBeltBehaviour>("segmentFlags");
                beltAnchor = Offset<TrackBeltBehaviour>("segmentAnchorIndices");
                beltWheelPos = Offset<TrackBeltBehaviour>("wheelPositions");
                beltRadii = Offset<TrackBeltBehaviour>("wheelRadii");
                beltBroken = Offset<TrackBeltBehaviour>("broken");
                beltSim = Offset<TrackBeltBehaviour>("simJob");
                simPinAngle = Offset<BeltSimulationJob>("sprocketPinOffsetAngle") - 0x10;
                simPitch = Offset<BeltSimulationJob>("pitch") - 0x10;
                beltPos = Offset<TrackBeltBehaviour>("segmentPathPositions");
                beltSprocketIndex = Offset<TrackBeltBehaviour>("sprocketIndex");
                ready = true;
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Dynamic slack disabled, offsets not found: {e.Message}");
                return false;
            }
        }

        [HarmonyPatch(typeof(TrackBehaviour), nameof(TrackBehaviour.FixedUpdate))]
        private static class Step
        {
            private static unsafe void Postfix(TrackBehaviour __instance, float deltaTime)
            {
                try
                {
                    if (!Init()) return;
                    var beltObj = __instance.segmentController?.TryCast<TrackBeltBehaviour>();
                    if (beltObj == null) return;
                    byte* tb = (byte*)__instance.Pointer, belt = (byte*)beltObj.Pointer;

                    if (!States.TryGetValue(__instance.Pointer, out var st) || st.Belt != beltObj.Pointer)
                        States[__instance.Pointer] = st = new State { Belt = beltObj.Pointer };
                    st.Track = __instance.Pointer;
                    ByBelt[beltObj.Pointer] = st;

                    if (*(bool*)(belt + beltBroken))
                    {
                        Unpin(st, belt);
                        ReleaseIdlers(st, belt);
                        st.ChainsReady = false;
                        st.Slot = -1;   // found again after a repair
                        st.Theta = 0f;
                        return;
                    }

                    if (st.Slot < 0 && !FindBarrier(st, tb, belt)) return;
                    PinBarrier(st, belt);

                }
                catch (Exception e)
                {
                    failed = true;
                    Plugin.Logger.LogError($"Dynamic slack stopped: {e}");
                }
            }
        }

        /// <summary>The bottom link of the road wheel nearest the sprocket.</summary>
        private static unsafe bool FindBarrier(State st, byte* tb, byte* belt)
        {
            byte* wheels = *(byte**)(tb + tbWheels);
            int wheelCount = *(int*)(tb + tbWheels + 8);
            if (wheels == null || wheelCount == 0) return false;
            float sprocketZ = float.NaN;
            for (int i = 0; i < wheelCount; i++)
                if ((*(wheels + i * wheelSize + wheelFlags) & 1) != 0) { sprocketZ = *(float*)(wheels + i * wheelSize + wheelZ); break; }
            if (float.IsNaN(sprocketZ)) return false;
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < wheelCount; i++)
            {
                if ((*(wheels + i * wheelSize + wheelFlags) & 0x10) == 0) continue;
                float d = MathF.Abs(*(float*)(wheels + i * wheelSize + wheelZ) - sprocketZ);
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best < 0) return false;

            int count = *(int*)(belt + beltSegCount);
            sbyte* anchors = *(sbyte**)(belt + beltAnchor);
            float* rest = *(float**)(belt + beltRest);
            if (anchors == null || rest == null) return false;
            int slot = -1; float lowest = float.MaxValue;
            for (int i = 0; i < count; i++)
                if (anchors[i] == best && rest[i * 2 + 1] < lowest) { lowest = rest[i * 2 + 1]; slot = i; }
            if (slot < 0) return false;

            st.Wheel = best;
            st.Slot = slot;
            st.OrigAnchor = anchors[slot];
            st.OrigFlags = (*(byte**)(belt + beltFlags))[slot];
            float* wheelPos = *(float**)(belt + beltWheelPos);
            if (wheelPos == null) return false;
            st.DZ = rest[slot * 2] - wheelPos[best * 2];
            st.DY = rest[slot * 2 + 1] - wheelPos[best * 2 + 1];
            return true;
        }

        private static unsafe void PinBarrier(State st, byte* belt)
        {
            float* wheelPos = *(float**)(belt + beltWheelPos);
            float* rest = *(float**)(belt + beltRest);
            if (wheelPos == null || rest == null) return;
            rest[st.Slot * 2] = wheelPos[st.Wheel * 2] + st.DZ;
            rest[st.Slot * 2 + 1] = wheelPos[st.Wheel * 2 + 1] + st.DY;
            (*(sbyte**)(belt + beltAnchor))[st.Slot] = -1;
            (*(byte**)(belt + beltFlags))[st.Slot] |= 2;
            st.Pinned = true;
        }

        private static unsafe void Unpin(State st, byte* belt)
        {
            if (!st.Pinned || st.Slot < 0) return;
            (*(sbyte**)(belt + beltAnchor))[st.Slot] = st.OrigAnchor;
            (*(byte**)(belt + beltFlags))[st.Slot] = st.OrigFlags;
            st.Pinned = false;
        }

        // The game hands its wind-up to the belt here; hand it ours instead, whatever order the steps run in.
        [HarmonyPatch(typeof(TrackBeltBehaviour), nameof(TrackBeltBehaviour.FixedUpdate))]
        private static class Hand
        {
            /// <summary>
            /// The slack moves only while the sprocket turns: under load the sprocket winds track out of the span it pulls
            /// on, at the rate it turns, until that span is taut, and the belt does not advance while it winds. Which span is
            /// pulled comes from the torque's sign. With no load the slack settles slowly as the track rolls. The idler's
            /// pinned links are held still while the return run is pulled, so none of the wind-up is fed back into it.
            /// </summary>
            private static unsafe void Prefix(TrackBeltBehaviour __instance, float deltaTime, ref float sprocketDeltaAngle, ref float tensionOffsetAngle)
            {
                try
                {
                    if (failed || !ready || !ByBelt.TryGetValue(__instance.Pointer, out var st) || st.Belt != __instance.Pointer || st.Track == IntPtr.Zero) return;
                    byte* tb = (byte*)st.Track, belt = (byte*)__instance.Pointer;
                    if (*(bool*)(belt + beltBroken)) return;
                    if (st.Slot < 0) return;
                    if (!st.ChainsReady && !Setup(st, belt)) return;

                    float torque = -*(float*)(tb + tbPowS + psTensionTorque);
                    float reference = *(float*)(tb + tbJob + jobFriction) * *(float*)(tb + tbJob + jobNormal) * *(float*)(tb + tbJob + jobRadius);
                    float x = reference > 1e-3f ? Math.Clamp(torque / reference, -1f, 1f) : 0f;
                    float turn = *(float*)(tb + tbPowS + psOmega) * MathF.Max(deltaTime, 0f);
                    float dphi = MathF.Abs(turn);

                    float dt = MathF.Max(deltaTime, 1e-4f);
                    float blend = 1f - MathF.Exp(-dt / Smoothing);
                    st.StretchPos += (Stretch(belt, st.PosFrom, st.PosPairs) - st.StretchPos) * blend;
                    st.StretchNeg += (Stretch(belt, st.NegFrom, st.NegPairs) - st.StretchNeg) * blend;
                    float stretchPos = st.StretchPos, stretchNeg = st.StretchNeg;
                    float rate = MathF.Min(dphi, WindRate * dt);   // never faster than the sprocket turns, nor than WindRate
                    float before = st.Theta;
                    if (MathF.Abs(x) > Deadband / Strength())
                    {
                        // The angle winds against the torque: positive drive torque needs a negative angle to pull on the span
                        // feeding the sprocket (log, 2026-12-29: winding with the torque slackened the driven span).
                        float s = -MathF.Sign(x);
                        float pulled = s > 0 ? stretchPos : stretchNeg;
                        float k = Strength();
                        // Wind toward the taut point in proportion to how far off it the pulled span is; straight through
                        // zero when the load has just reversed.
                        float step = MathF.Sign(st.Theta) != s ? rate : Math.Clamp(Gain * (Taut * k - pulled) * dt, -rate, rate);
                        st.Theta = Math.Clamp(st.Theta + s * step, -Cap, Cap);
                    }
                    else
                    {
                        float step = Relax / Strength() * rate;
                        st.Theta -= Math.Clamp(st.Theta, -step, step);
                    }

                    // The links on the sprocket move with its teeth: the belt advances by the turn less the winding, taken
                    // in the turn's own sense (theta is counter-clockwise positive, the turn clockwise positive). Winding
                    // with the turn (driving) slows the belt; winding against it (braking) speeds it up by the same amount.
                    sprocketDeltaAngle = turn + (st.Theta - before);
                    tensionOffsetAngle = st.Theta;
                    // The idler never feeds slack back into a return run that is being pulled; when the sprocket pays
                    // slack into the return run, the idler turns as in vanilla and passes about half of it on below.
                    bool returnPulled = st.ReturnIsPos ? st.Theta > 0f : st.Theta < 0f;
                    if (returnPulled) HoldIdlers(st, belt); else ReleaseIdlers(st, belt);
                }
                catch (Exception e)
                {
                    failed = true;
                    Plugin.Logger.LogError($"Dynamic slack stopped: {e}");
                }
            }
        }

        /// <summary>The free chains either side of the sprocket's pinned arc, which way a positive angle pulls, and the idler's pinned links.</summary>
        private static unsafe bool Setup(State st, byte* belt)
        {
            int n = *(int*)(belt + beltSegCount);
            byte* flags = *(byte**)(belt + beltFlags);
            sbyte* anchors = *(sbyte**)(belt + beltAnchor);
            float* pos = *(float**)(belt + beltPos);
            float* rest = *(float**)(belt + beltRest);
            float* wheelPos = *(float**)(belt + beltWheelPos);
            int sprocket = *(int*)(belt + beltSprocketIndex);
            if (n < 8 || flags == null || anchors == null || pos == null || rest == null || wheelPos == null) return false;

            int s = -1;
            for (int i = 0; i < n; i++) if ((flags[i] & 2) != 0 && anchors[i] == sprocket) { s = i; break; }
            if (s < 0) return false;
            int lo = s, hi = s;
            while ((flags[(hi + 1) % n] & 2) != 0 && anchors[(hi + 1) % n] == sprocket && (hi + 1) % n != s) hi = (hi + 1) % n;
            while ((flags[(lo - 1 + n) % n] & 2) != 0 && anchors[(lo - 1 + n) % n] == sprocket && (lo - 1 + n) % n != s) lo = (lo - 1 + n) % n;

            int up = 1; while (up < n && (flags[(hi + up) % n] & 2) == 0) up++;
            int down = 1; while (down < n && (flags[(lo - down + n) % n] & 2) == 0) down++;
            if (up >= n || down >= n) return false;

            // A positive angle turns the arc counter-clockwise in (z, y): it pulls on the chain the arc turns away from
            // (log, 2026-12-29: a positive angle paid track into the span below a rear sprocket and pulled the return run).
            int a = lo, b = (lo + 1) % n;
            if (a == hi) { a = (lo - 1 + n) % n; b = lo; }
            float rz = pos[a * 2] - wheelPos[sprocket * 2], ry = pos[a * 2 + 1] - wheelPos[sprocket * 2 + 1];
            float dz = pos[b * 2] - pos[a * 2], dy = pos[b * 2 + 1] - pos[a * 2 + 1];
            bool ccwTowardHigher = (-ry * dz + rz * dy) > 0f;
            int upFrom = hi, upPairs = up, downFrom = (lo - down + n) % n, downPairs = down;
            if (ccwTowardHigher) { st.PosFrom = downFrom; st.PosPairs = downPairs; st.NegFrom = upFrom; st.NegPairs = upPairs; }
            else { st.PosFrom = upFrom; st.PosPairs = upPairs; st.NegFrom = downFrom; st.NegPairs = downPairs; }

            if (st.IdlerSlots.Count == 0)
                for (int i = 0; i < n; i++)
                {
                    int w = anchors[i];
                    if ((flags[i] & 2) == 0 || w < 0 || w == sprocket) continue;
                    st.IdlerSlots.Add((i, w, rest[i * 2] - wheelPos[w * 2], rest[i * 2 + 1] - wheelPos[w * 2 + 1]));
                }
            st.ReturnIsPos = MeanHeight(pos, n, st.PosFrom, st.PosPairs) > MeanHeight(pos, n, st.NegFrom, st.NegPairs);
            st.ChainsReady = true;
            return true;
        }

        private static unsafe float MeanHeight(float* pos, int n, int from, int pairs)
        {
            float sum = 0f;
            for (int k = 1; k < pairs; k++) sum += pos[((from + k) % n) * 2 + 1];
            return pairs > 1 ? sum / (pairs - 1) : 0f;
        }

        /// <summary>Average stretch of a free chain against the simulation's link length.</summary>
        private static unsafe float Stretch(byte* belt, int from, int pairs)
        {
            int n = *(int*)(belt + beltSegCount);
            float* pos = *(float**)(belt + beltPos);
            float pitch = *(float*)(belt + beltSim + simPitch);
            if (pos == null || pairs <= 0 || pitch <= 0f) return 0f;
            float sum = 0f;
            for (int k = 0; k < pairs; k++)
            {
                int i = (from + k) % n, j = (i + 1) % n;
                float dz = pos[j * 2] - pos[i * 2], dy = pos[j * 2 + 1] - pos[i * 2 + 1];
                sum += MathF.Sqrt(dz * dz + dy * dy);
            }
            return sum / (pairs * pitch) - 1f;
        }

        /// <summary>The job turns every non-sprocket pinned link by half the angle; turn their rest back so they stay put.</summary>
        private static unsafe void HoldIdlers(State st, byte* belt)
        {
            float* rest = *(float**)(belt + beltRest);
            float* wheelPos = *(float**)(belt + beltWheelPos);
            if (rest == null || wheelPos == null) return;
            float c = MathF.Cos(-st.Theta * 0.5f), sn = MathF.Sin(-st.Theta * 0.5f);
            foreach (var (slot, w, rz, ry) in st.IdlerSlots)
            {
                rest[slot * 2] = wheelPos[w * 2] + rz * c - ry * sn;
                rest[slot * 2 + 1] = wheelPos[w * 2 + 1] + rz * sn + ry * c;
            }
        }

        private static unsafe void ReleaseIdlers(State st, byte* belt)
        {
            float* rest = *(float**)(belt + beltRest);
            float* wheelPos = *(float**)(belt + beltWheelPos);
            if (rest == null || wheelPos == null) return;
            foreach (var (slot, w, rz, ry) in st.IdlerSlots) { rest[slot * 2] = wheelPos[w * 2] + rz; rest[slot * 2 + 1] = wheelPos[w * 2 + 1] + ry; }
        }

        [HarmonyPatch(typeof(TrackBehaviour), nameof(TrackBehaviour.Release))]
        private static class Forget
        {
            private static void Prefix(TrackBehaviour __instance) => Drop(__instance.Pointer);
        }

        private static void Drop(IntPtr track)
        {
            if (States.TryGetValue(track, out var st)) ByBelt.Remove(st.Belt);
            States.Remove(track);
        }

        private static int Offset<T>(string field)
        {
            var info = typeof(T).GetField("NativeFieldInfoPtr_" + field, BindingFlags.NonPublic | BindingFlags.Static)
                       ?? throw new MissingFieldException(typeof(T).Name, field);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)info.GetValue(null));
        }

        private static int ValueSize<T>()
        {
            uint align = 0;
            return IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<T>.NativeClassPtr, ref align);
        }
    }
}
