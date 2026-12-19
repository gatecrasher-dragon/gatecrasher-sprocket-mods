using System;
using HarmonyLib;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Formations on roads: vanilla followers keep their line slots (beside the lead) and so drive in the ditch. While a
    /// follower's lead is on a road, its slot moves onto the centreline, a gap behind the lead along the road: the chain
    /// of leads becomes a column. Off the road, vanilla slots.
    /// </summary>
    internal static class RoadColumn
    {
        public static int Moved, Calls, NoLead, OffRoad, RoadEnds;
        public static string Stats() => $"column: {Calls} slot calls, {NoLead} without a lead, {OffRoad} lead off road, {RoadEnds} road ended, {Moved} moved";

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.Formations.LineFormation), nameof(Sprocket.Formations.LineFormation.GetFormationTransform)),
                postfix: new HarmonyMethod(typeof(RoadColumn), nameof(After)));
        }

        private static void After(Sprocket.Formations.FormationEntity entity, ref Sprocket.Formations.FormationTransform transform)
        {
            try
            {
                Calls++;
                var roads = Roads.Current;
                if (!Plugin.AiRoadFollow.Value || roads == null || entity == null) return;
                var lead = entity.Lead;
                if (lead == null || lead.transform == null) { NoLead++; return; }
                Vector3 lp = lead.transform.position;
                if (!roads.Query(lp.x, lp.z, Roads.HalfWidth + 2f, out _, out float level)) { OffRoad++; return; }
                var line = roads.Lines[roads.LastLine];
                int seg = roads.LastSeg; float t = roads.LastT;
                // Which way along the road is "behind" the lead.
                Vector2 dir = line[seg + 1] - line[seg];
                Vector3 fwd = lead.transform.forward;
                int back = Vector2.Dot(dir, new Vector2(fwd.x, fwd.z)) >= 0f ? -1 : 1;
                float gap = Math.Max(10f, Plugin.AiColumnGap.Value);
                // Walk 'gap' metres back along the polyline.
                Vector2 pos = Vector2.Lerp(line[seg], line[seg + 1], t);
                int i = back < 0 ? seg : seg + 1;
                float left = gap;
                while (left > 0f)
                {
                    if (i < 0 || i >= line.Length) break;
                    float d = Vector2.Distance(pos, line[i]);
                    if (d >= left) { pos = Vector2.MoveTowards(pos, line[i], left); left = 0f; break; }
                    left -= d; pos = line[i]; i += back;
                }
                if (left > 0f) { RoadEnds++; return; } // road ends behind the lead: keep the vanilla slot
                if (!roads.Query(pos.x, pos.y, 1f, out _, out float y)) y = level;
                transform.Position = new Vector3(pos.x, Math.Max(y, transform.Position.y), pos.y);
                Moved++;
            }
            catch { }
        }
    }
}
