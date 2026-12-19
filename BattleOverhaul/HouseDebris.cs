using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Loose wall chunks from a collapsing house section (children debris&lt;n&gt;_&lt;k&gt; of the house, hidden until then).
    /// Each becomes a physics body of masonry weight: a big blast throws them (kick, m/s, away from the blast); otherwise
    /// they drop from where they stood, so a tank ploughing through gets them on its deck. After a while they settle and
    /// freeze; the oldest freeze first past a cap, so a battle never keeps many bodies awake.
    /// </summary>
    internal static class HouseDebris
    {
        private const int MaxAwake = 120;
        private const float Life = 25f, Density = 1800f;
        private static readonly List<(Rigidbody rb, float t)> awake = new();
        internal static int Thrown;

        public static void Reset() { awake.Clear(); Thrown = 0; }

        public static void Throw(Transform house, string prefix, Vector3 from, Vector3 outward, float kick)
        {
            if (house == null) return;
            for (int i = 0; i < house.childCount; i++)
            {
                var c = house.GetChild(i);
                if (!c.name.StartsWith(prefix + "_", StringComparison.Ordinal) || c.gameObject.activeSelf) continue;
                var go = c.gameObject;
                go.SetActive(true);
                var mf = go.GetComponent<MeshFilter>();
                if (go.GetComponent<Collider>() == null && mf != null) { var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; mc.convex = true; }
                var rb = go.GetComponent<Rigidbody>() ?? go.AddComponent<Rigidbody>();
                var size = mf != null ? Vector3.Scale(mf.sharedMesh.bounds.size, c.lossyScale) : Vector3.one * 0.5f;
                rb.mass = Mathf.Clamp(size.x * size.y * size.z * Density * 0.6f, 20f, 1500f);
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.maxDepenetrationVelocity = 2f; // chunks start touching each other (and maybe a tank): ease apart, never fly
                // Away from the blast and out from the house, plus a jump; a little spin.
                var away = c.position - from; away.y = 0f;
                var dir = (away.sqrMagnitude > 0.01f ? away.normalized : outward) * 0.7f + outward * 0.3f;
                float speed = kick * UnityEngine.Random.Range(0.6f, 1.2f);
                rb.velocity = dir * speed + Vector3.up * (kick * UnityEngine.Random.Range(0.3f, 0.7f) + UnityEngine.Random.Range(0f, 1f));
                rb.angularVelocity = UnityEngine.Random.insideUnitSphere * (1f + kick * 0.4f);
                c.SetParent(null, true);
                awake.Add((rb, Time.time));
                Thrown++;
            }
            while (awake.Count > MaxAwake) { Freeze(awake[0].rb); awake.RemoveAt(0); }
        }

        /// <summary>Called each frame from HouseDamage: settled or old chunks freeze where they lie.</summary>
        public static void Tick()
        {
            for (int i = awake.Count - 1; i >= 0; i--)
            {
                var (rb, t) = awake[i];
                if (rb == null) { awake.RemoveAt(i); continue; }
                if (Time.time - t > Life || (Time.time - t > 4f && rb.IsSleeping())) { Freeze(rb); awake.RemoveAt(i); }
            }
        }

        private static void Freeze(Rigidbody rb)
        {
            if (rb == null) return;
            rb.isKinematic = true;
        }
    }
}
