using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.ArtificialIntelligence;
using UnityEngine;
using UnityEngine.AI;

namespace BattleOverhaul
{
    /// <summary>
    /// Generated battles: every AI tank is ordered to one rally point, picked at random within half the battle area of
    /// the map's centre (2 km on a 4 km map) and snapped to the navmesh. Each commander gets the order once, a few
    /// seconds into the battle; the player's tank never does.
    /// </summary>
    internal static class MoveOrders
    {
        private static (float cx, float cz, float r)? area;
        private static int seed;
        private static Vector3? rally;
        private static readonly HashSet<IntPtr> ordered = new();
        private static float firstTick = -1f;
        public static string Report = "";

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(CommanderAI), nameof(CommanderAI.SlowTick)), postfix: new HarmonyMethod(typeof(MoveOrders), nameof(AfterSlowTick)));
        }

        public static void Setup((float x0, float z0, float x1, float z1)? battle, int mapSeed)
        {
            ordered.Clear(); rally = null; firstTick = -1f; seed = mapSeed; Report = "";
            area = battle.HasValue ? ((battle.Value.x0 + battle.Value.x1) * 0.5f, (battle.Value.z0 + battle.Value.z1) * 0.5f, Math.Min(battle.Value.x1 - battle.Value.x0, battle.Value.z1 - battle.Value.z0) * 0.5f) : null;
        }

        public static void Clear() { area = null; ordered.Clear(); rally = null; ByDriver.Clear(); }

        private static void AfterSlowTick(CommanderAI __instance)
        {
            try
            {
                try { var dv = __instance.driver; if (dv != null) ByDriver[dv.Pointer] = __instance; } catch { }
                if (!Plugin.RallyOrder.Value || area == null || !GeneratedMap.Active || __instance == null) return;
                if (firstTick < 0f) firstTick = Time.time;
                if (Time.time - firstTick < 5f) return;
                if (!ordered.Add(__instance.Pointer)) return;
                if (IsPlayer(__instance)) return;
                if (rally == null && !PickRally()) { ordered.Remove(__instance.Pointer); return; }
                var target = new Sprocket.Orders.PositionTarget(rally.Value, 25f, 0f);
                __instance.Order(new Sprocket.Orders.MoveToPositionOrder(ref target, Sprocket.Orders.Order.NeutralPriority, Sprocket.Orders.OrderCancellationType.CancelOnNextOrder));
                Ordered++;
            }
            catch (Exception e) { if (!warned) { warned = true; Plugin.Logger.LogWarning("Rally order: " + e.Message); } }
        }
        public static int Ordered;
        internal static readonly Dictionary<IntPtr, CommanderAI> ByDriver = new();
        private static bool warned;

        private static bool PickRally()
        {
            var (cx, cz, r) = area.Value;
            var rng = new System.Random(seed * 31 + 7);
            for (int tries = 0; tries < 40; tries++)
            {
                double a = rng.NextDouble() * Math.PI * 2, d = Math.Sqrt(rng.NextDouble()) * r * 0.85;
                var p = new Vector3(cx + (float)(Math.Cos(a) * d), 0f, cz + (float)(Math.Sin(a) * d));
                var t = Terrain.activeTerrain;
                p.y = t != null ? t.SampleHeight(p) + t.transform.position.y : 0f;
                foreach (var tt in Terrain.activeTerrains) { var tp = tt.transform.position; var s = tt.terrainData.size; if (p.x >= tp.x && p.x <= tp.x + s.x && p.z >= tp.z && p.z <= tp.z + s.z) { p.y = tt.SampleHeight(p) + tp.y; break; } }
                if (NavMesh.SamplePosition(p, out var hit, 15f, NavMesh.AllAreas))
                {
                    rally = hit.position;
                    Report = $"rally point ({hit.position.x:0}, {hit.position.z:0}), {Vector2.Distance(new Vector2(cx, cz), new Vector2(hit.position.x, hit.position.z)):0} m from the centre (radius {r:0} m)";
                    Plugin.Logger.LogInfo("Generated map " + Report);
                    return true;
                }
            }
            return false;
        }

        private static Sprocket.Gameplay.VehicleControl.VehicleController controller;
        private static bool IsPlayer(CommanderAI c)
        {
            try
            {
                if (controller == null || controller.WasCollected) controller = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.VehicleControl.VehicleController>();
                var pgo = controller == null ? null : new Sprocket.Vehicles.IVehicleController(controller.Pointer).ControlledVehicleGameObject;
                var go = c.controlTarget?.gameObject;
                return pgo != null && go != null && pgo.transform.root.Pointer == go.transform.root.Pointer;
            }
            catch { return true; } // unsure: leave it alone
        }
    }
}
