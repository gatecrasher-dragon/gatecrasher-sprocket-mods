using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace AIOverhaul
{
    internal enum CoverKind
    {
        HullDown, // the hull hidden from the threat, the gun able to see it
        Full,     // hidden completely, with a firing point (peek) at most 15 m away
    }

    /// <summary>One cover search: candidates around a point, tested a few rays at a time (§1a, §6b).</summary>
    internal sealed class CoverRequest
    {
        public Brain Owner;
        public CoverKind Kind;
        public Vector3 From;          // the tank's position when asked
        public Vector3 Center;        // search centre (the tank, or a point ahead for Bound Forward)
        public readonly Vector3[] Eyes = new Vector3[3]; // threat gun positions, [0] = the main threat
        public int EyeCount;
        public float Hull, Gun, Top;  // heights above the ground: hull roof, gun, turret roof + margin
        public float Speed;           // for ranking: how long the trip and the exposure take
        public Vector3 Avoid = new(float.NaN, 0f, 0f);
        public readonly List<Vector3> Candidates = new();
        public int Next, Rays;
        public bool Done, Found;
        public Vector3 Point, Peek;
        public float Score = float.MaxValue;
        public float Asked;
    }

    /// <summary>
    /// The shared cover finder: one queue for every AI vehicle, at most a few searches stepped per frame,
    /// a fixed number of rays each, results cached on a coarse grid for every vehicle to reuse.
    /// </summary>
    internal static class Cover
    {
        internal const int SearchesPerFrame = 2, RaysPerStep = 16;
        private const float CellSize = 10f, ThreatCellSize = 50f, CacheSeconds = 20f, PeekStep = 2f;

        private static readonly List<CoverRequest> queue = new();
        private static readonly Dictionary<(int, int, int, int, int), (bool ok, float until)> cache = new();
        private static int lastFrame = -1;
        private static int mask;
        private static bool maskRead;

        internal static int Mask
        {
            get
            {
                if (maskRead) return mask;
                maskRead = true;
                try { mask = Sprocket.SprocketSettings.Instance.AIObstructionLayer.value; } catch { mask = 0; }
                if (mask == 0) mask = Physics.DefaultRaycastLayers;
                if (AiLog.On) AiLog.Info($"Cover finder: obstruction mask 0x{mask:X8}.");
                return mask;
            }
        }

        internal static void Cancel(CoverRequest r)
        {
            if (r != null) queue.Remove(r);
        }

        internal static void Ask(CoverRequest r)
        {
            r.Asked = Time.time;
            BuildCandidates(r);
            queue.Remove(r);
            queue.Add(r);
            if (queue.Count > 64) { queue[0].Done = true; queue.RemoveAt(0); } // never let it grow under load
        }

        /// <summary>Called from every AI fast tick; does work only once per frame.</summary>
        internal static void Pump()
        {
            int f = Time.frameCount;
            if (f == lastFrame || queue.Count == 0) return;
            lastFrame = f;
            for (int n = 0; n < SearchesPerFrame && queue.Count > 0; n++)
            {
                var r = queue[0];
                queue.RemoveAt(0);
                try { Step(r); } catch (Exception e) { r.Done = true; AiLog.Write($"Cover search failed: {e.Message}"); }
                if (!r.Done) queue.Add(r); // round robin
            }
            if (cache.Count > 4096) cache.Clear();
        }

        private static void BuildCandidates(CoverRequest r)
        {
            r.Candidates.Clear();
            r.Next = 0; r.Rays = 0; r.Done = false; r.Found = false; r.Score = float.MaxValue;
            Vector3 toThreat = r.EyeCount > 0 ? r.Eyes[0] - r.Center : Vector3.forward;
            toThreat.y = 0f;
            toThreat = toThreat.sqrMagnitude > 1f ? toThreat.normalized : Vector3.forward;
            if (r.Kind == CoverKind.HullDown)
            {
                // Toward the threat and beside: crests are usually ahead. The current spot first.
                r.Candidates.Add(r.Center);
                foreach (float dist in new[] { 20f, 40f, 60f })
                    foreach (float ang in new[] { 0f, -35f, 35f, -70f, 70f })
                        r.Candidates.Add(r.Center + Quaternion.AngleAxis(ang, Vector3.up) * toThreat * dist);
            }
            else
            {
                // Behind and beside, away from the threat.
                foreach (float dist in new[] { 15f, 30f, 50f })
                    foreach (float ang in new[] { 180f, 145f, 215f, 110f, 250f })
                        r.Candidates.Add(r.Center + Quaternion.AngleAxis(ang, Vector3.up) * toThreat * dist);
                r.Candidates.Add(r.Center + Quaternion.AngleAxis(90f, Vector3.up) * toThreat * 20f);
                r.Candidates.Add(r.Center + Quaternion.AngleAxis(-90f, Vector3.up) * toThreat * 20f);
            }
        }

        private static void Step(CoverRequest r)
        {
            int budget = RaysPerStep;
            while (budget > 0 && r.Next < r.Candidates.Count)
            {
                Vector3 c = r.Candidates[r.Next++];
                budget--;
                if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 6f, NavMesh.AllAreas) || float.IsInfinity(hit.position.x)) continue;
                Vector3 p = hit.position;
                if (!float.IsNaN(r.Avoid.x) && Flat(p - r.Avoid) < 12f) continue;
                if (r.Kind == CoverKind.HullDown) TestHullDown(r, p, ref budget);
                else TestFull(r, p, ref budget);
            }
            if (r.Next >= r.Candidates.Count) r.Done = true;
        }

        private static void TestHullDown(CoverRequest r, Vector3 p, ref int budget)
        {
            // The main threat must not see the hull but must be visible to the gun; the others must not see the hull.
            if (!Hidden(r, 0, p, r.Hull, ref budget)) return;
            if (!Clear(r.Eyes[0], p + Vector3.up * r.Gun)) { budget--; return; }
            budget--;
            for (int i = 1; i < r.EyeCount; i++) if (!Hidden(r, i, p, r.Hull, ref budget)) return;
            float score = Flat(p - r.From) + 0.5f * Flat(p - r.Center);
            if (score < r.Score) { r.Score = score; r.Point = p; r.Found = true; }
        }

        private static void TestFull(CoverRequest r, Vector3 p, ref int budget)
        {
            for (int i = 0; i < r.EyeCount; i++) if (!Hidden(r, i, p, r.Top, ref budget)) return;
            // Firing point: from the cover toward the threat, the first spot (2 m steps, at most 15 m) where the gun sees it.
            Vector3 dir = r.Eyes[0] - p; dir.y = 0f;
            if (dir.sqrMagnitude < 1f) return;
            dir.Normalize();
            float maxPeek = Math.Max(PeekStep, Settings.PeekMaxDistance.Value);
            for (float d = PeekStep; d <= maxPeek + 0.01f; d += PeekStep)
            {
                budget--;
                if (!NavMesh.SamplePosition(p + dir * d, out NavMeshHit h, 3f, NavMesh.AllAreas) || float.IsInfinity(h.position.x)) continue;
                if (!Clear(r.Eyes[0], h.position + Vector3.up * r.Gun)) continue;
                // Rank: exposure (the dash) first, then the trip to the cover.
                float speed = Math.Max(2f, r.Speed);
                float score = d / speed * 4f + Flat(p - r.From) / speed;
                if (score < r.Score) { r.Score = score; r.Point = p; r.Peek = h.position; r.Found = true; }
                return;
            }
        }

        /// <summary>Is a point at this height above p hidden from threat i? Cached per 10 m cell and 50 m threat cell.</summary>
        private static bool Hidden(CoverRequest r, int i, Vector3 p, float height, ref int budget)
        {
            var key = Key(p, r.Eyes[i], height);
            float now = Time.time;
            if (cache.TryGetValue(key, out var c) && c.until > now) return c.ok;
            budget--;
            bool ok = !Clear(r.Eyes[i], p + Vector3.up * height);
            cache[key] = (ok, now + CacheSeconds);
            return ok;
        }

        /// <summary>Line of sight through the game's obstruction layers; vehicles on the way are looked past.</summary>
        internal static bool Clear(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1f) return true;
            d /= len;
            Vector3 a = from + d * 3f; // past the threat's own hull
            for (int tries = 0; tries < 3; tries++)
            {
                if (!Physics.Linecast(a, to, out RaycastHit hit, Mask)) return true;
                if (hit.rigidbody == null) return false; // terrain, a building, a rock
                a = hit.point + d * 0.5f;                // a vehicle: look past it
            }
            return true;
        }

        private static (int, int, int, int, int) Key(Vector3 p, Vector3 eye, float height) =>
            ((int)Math.Floor(p.x / CellSize), (int)Math.Floor(p.z / CellSize),
             (int)Math.Floor(eye.x / ThreatCellSize), (int)Math.Floor(eye.z / ThreatCellSize), (int)(height * 4f));

        internal static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);
    }
}
