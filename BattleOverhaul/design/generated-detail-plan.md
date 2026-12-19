# Generated maps: trees, roads and small detail (plan, 2026-12-17)

Builds on research-maps.md §12 (generated terrain) and map-assets.md (what vanilla assets exist and how to get them).

## 1. One idea: the generator produces layers, every placer reads them

Everything is decided from the seed. The heightmap already exists. Each further layer is a 2D grid over the map, computed after the heights and before the navmesh build:

| Layer | Made from | Used by |
|---|---|---|
| slope, height, curvature | heightmap | splat, trees, roads |
| spawn zones | spawn points | everything: kept clear, spawn plateaus |
| road mask + road distance | road network (§3) | splat, trees (kept off), props (along roads), nav cost |
| forest mask | low-frequency noise ∩ not steep ∩ not road ∩ not spawn | trees, undergrowth |
| field / meadow mask | noise, flat ground | grass detail, fences, hay splat |
| water / low mask (later) | lowest basins | mud splat, FluidDrag volumes |

These are the same grids a hand-made map would ship as PNGs (splat.png, trees.png in research-maps.md §5). So generated maps and user-made maps from the `Maps\<id>\` folder can share one placement pass.

## 2. Ground textures (splat): first, cheapest, biggest visual change

- Write `TerrainData.alphamaps` through the `Internal_SetAlphamaps_Injected` icall, the same way as the heights.
- Rules per biome: flat → grass; steep (> ~25°) → rock or dirt; roads → dirt-road layer; spawn plateaus → pressed dirt; forest floor → leaves or needles.
- This is limited to the template's own `terrainLayers`. Dunes has sand only, so a green map needs a green template (§5).

## 3. Roads: a network, not a texture

1. **Pick nodes:** the two spawn zones, plus 3–6 points on flat ground (seeded), plus map-edge exits.
2. **Connect:** a minimum spanning tree plus 1–2 extra links for loops (so a flank route exists).
3. **Route each link:** A* over the heightmap. Cost = distance × (1 + slope penalty), with a hard limit of ~12°, so roads follow valleys and contour around hills the way real tracks do. Then smooth the route into a spline.
4. **Shape the terrain:** flatten a 6–8 m strip along the spline (cut and fill to the spline's height, no cross-slope), blending over 5 m. This runs before the navmesh build.
5. **Paint:** a dirt-road splat along the strip, with a softer verge.
6. **Navmesh area "road"** (new area, cost about 0.6) so the AI prefers roads when moving, and leaves them when fighting (the tactical AI picks its own destinations; routing only chooses how to get there).
7. Later: fences along some road edges, a hedgehog line or a ramp at crossings.

Vanilla road meshes (RamSpline) can't be reused: they are batched or scene-bound. Painted dirt tracks fit the art style anyway.

## 4. Trees

- **Instances:** write `TerrainData.treeInstances` through the `SetTreeInstances_Injected` icall (blittable `TreeInstance[]`), using the template's `treePrototypes`.
- **Rendering and destruction:** vanilla renders terrain trees through BRG (`TerrainBRGRegisterer`) and breaks them with `BRGTerrainTreeRemover`. Our instances should be picked up if written before the registerer reads them (spike).
- **Placement:**
  - Poisson-disc sampling inside the forest mask (spacing per prototype: big poplars 6–8 m, saplings 2–3 m), plus lone trees and hedgerows along field edges.
  - Nothing on roads, spawn plateaus or slopes over ~30°.
  - Density and size vary with a second noise, so forests have clearings.
- **Navmesh:**
  - Big trees (layer 24, Tree) block like vanilla. Vanilla uses one NavMeshObstacle per tree, made in the editor. We add a NotWalkable capsule source per big tree to our navmesh build instead: no per-tree runtime components.
  - Saplings and bushes (layer 21, Foliage) stay walkable, because tanks flatten them.
  - Open question: should the AI path through forest it can break? Vanilla says no; keep that.
- **Counts:** vanilla maps carry 1–3 k trees. Same budget.

## 5. Biomes = template maps

The template supplies sky, lighting, ground layers, tree and grass prototypes. A "Biome" dropdown in the generated-terrain panel picks it:

| Biome | Template | Gives |
|---|---|---|
| Desert | Dunes | sand only (today) |
| Meadow | Railway | 4 poplar sizes, rocks, 5 grass types, grass/dirt/rocky/dirt-road layers; the most varied vegetation |
| Farmland | The Crossroad: needs a check, it is scenario-only | poplars, maple, willow, fences, hay field layer |
| Snow forest | Taiga | snow firs, snow/dirt layers |

**Template clean-up** is a new step for green templates. Before writing our data:
- Remove the vanilla tree instances, the "Tree Obstacle" NavMeshObstacles, RAM roads, rivers/FluidDrag, fences and rocks.
- Hide the draft and ring tiles or flatten them to our edge.

## 6. Small detail

- **Grass and flowers:** detail layers through `Internal_SetDetailLayer_Injected`, from the meadow mask. Template prototypes only. No navmesh effect.
- **Props** (hedgehogs, fences, rocks, ramps, planks):
  - Clone from the template scene. For props from other maps, use the donor-scene harvest at the main menu (map-assets.md §3, route B; needs its spike).
  - Static colliders go into our navmesh build automatically.
- **Our own assets later** (buildings, ruins, walls, wrecks), following the art-style guide.

## 7. Order of work

1. **Meadow template + clean-up + splat by slope.** Proves a green biome works with the generated heights.
2. **Trees** (instances, BRG pickup, destruction, nav blockers). The spike answers whether BRG and destruction see our instances.
3. **Roads** (network, flatten, paint, nav area cost).
4. **Biome dropdown** in the panel.
5. **Grass detail**, then **props** (template first, donor harvest after its spike).

Each step is checked with the auto-start screenshots and the probe log (all spawns on navmesh, 0 fallbacks).

## 8. Open choices for the user

- DECIDED (user): the AI prefers roads, keyed to AIOverhaul mood. Calm tanks prefer them most. Proposed road cost multipliers: Calm 0.45, Fearful 0.6 (fastest way out), Defensive 0.75, Aggressive 0.9, Sneaky 1.3 (avoids open roads). Read the mood through an optional hook; without AIOverhaul, use Calm.
- DECIDED: forests block AI paths, as vanilla.
- DECIDED: Meadow (Railway) first.
