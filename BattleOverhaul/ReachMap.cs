using System;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

namespace BattleOverhaul
{
    /// <summary>
    /// Debug: once per battle, on the first unreachable destination, which parts of the battle area the tank's navmesh
    /// reaches from where it stands. A 50×50 grid of path queries, spread over frames, written to
    /// BepInEx\BattleOverhaul-reach.txt: # reached, x navmesh but cut off, . no navmesh within 4 m, R road, F dense forest,
    /// H structure, S start, D destination.
    /// </summary>
    internal static class ReachMap
    {
        private static bool requested, done;
        private static Vector3 start, dest; private static int agent, mask; private static float[] costs;
        private static char[] cells; private static int next, n = 50, lastFrame = -1;
        private static float gx0, gz0, step;
        private static NavMeshPath path;

        public static void Reset() { requested = done = false; cells = null; }
        public static void Abort() { done = true; }

        public static void Request(Vector3 s, Vector3 d, int agentType, int areaMask, float[] c)
        {
            if (requested || done || !Plugin.ReachMapOn.Value) return;
            var a = Minimap.Area; if (a.size <= 0f) return;
            requested = true; start = s; dest = d; agent = agentType; mask = areaMask; costs = c;
            gx0 = a.x0; gz0 = a.z0; step = a.size / n; cells = new char[n * n]; next = 0; path = new NavMeshPath();
            Plugin.Logger.LogInfo($"Reach map: started from ({s.x:0},{s.z:0}) toward ({d.x:0},{d.z:0}), {n}x{n} cells of {step:0} m");
        }

        public static void Pump()
        {
            if (!requested || done || Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            for (int k = 0; k < 60 && next < n * n; k++, next++)
            {
                int i = next % n, j = next / n;
                float x = gx0 + (i + 0.5f) * step, z = gz0 + (j + 0.5f) * step;
                char ch;
                var q = new Vector3(x, start.y, z);
                if (Terrain.activeTerrain != null) foreach (var t in Terrain.activeTerrains) { var p = t.transform.position; var sz = t.terrainData.size; if (x >= p.x && x <= p.x + sz.x && z >= p.z && z <= p.z + sz.z) { q.y = t.SampleHeight(q) + p.y; break; } }
                if (!NavMesh.SamplePosition(q, out NavMeshHit h, 4f, mask)) ch = '.';
                else ch = NavQuery.CalculatePath(start, h.position, agent, mask, costs, path) && path.status == NavMeshPathStatus.PathComplete ? '#' : 'x';
                if (ch != '#' && Roads.Current != null && Roads.Current.Query(x, z, Roads.HalfWidth, out _, out _)) ch = 'R';
                if (Structures.Blocks(x, z, 0f)) ch = 'H';
                foreach (var (c, size) in SlopeNav.ForestBlocks) if (Math.Abs(x - c.x) <= size.x * 0.5f && Math.Abs(z - c.z) <= size.z * 0.5f) { if (ch != '#') ch = 'F'; break; }
                cells[next] = ch;
            }
            if (next < n * n) return;
            done = true;
            void Mark(Vector3 p, char c) { int i = (int)((p.x - gx0) / step), j = (int)((p.z - gz0) / step); if (i >= 0 && i < n && j >= 0 && j < n) cells[j * n + i] = c; }
            Mark(start, 'S'); Mark(dest, 'D');
            var sb = new StringBuilder();
            sb.AppendLine($"Reach map from ({start.x:0},{start.z:0}) toward ({dest.x:0},{dest.z:0}); area mask 0x{mask:X}; x0 {gx0:0} z0 {gz0:0}, {step:0} m cells; north at the top, west on the left.");
            for (int j = n - 1; j >= 0; j--) { sb.Append($"{gz0 + (j + 0.5f) * step,6:0} "); for (int i = 0; i < n; i++) sb.Append(cells[j * n + i]); sb.AppendLine(); }
            string file = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-reach.txt");
            System.IO.File.WriteAllText(file, sb.ToString());
            Plugin.Logger.LogInfo("Reach map written: " + file);
        }
    }
}
