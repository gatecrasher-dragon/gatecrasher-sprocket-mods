using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Radios;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using Bat = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul
{
    /// <summary>
    /// The look of the fixed-size mod parts that have a model: the batteries (one battery, a pair, a stack), the driver controls, the
    /// Mechanical, Electronic and Digital FCS, the Gyro Stabilizer. The part sits on the vanilla radio component; its placeholder renderers are hidden once the
    /// model's maps are baked (BakedLook), and a child object carries the model with one baked, unpainted material.
    /// </summary>
    internal static class ModelLook
    {
        private sealed class Entry
        {
            public Radio Radio;
            public Parts.Def Def;
            public string Key;
            public Func<Models.StereoModel.Mesh> Build;
            public Bake.Finish[] Finishes;
            public GameObject Look;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public bool Built;
            public Material Painted;      // painted parts: the copy of the vehicle material
            public float NextPaint;
            public Models.BatteryModel.Variant Bat;   // Battery: the model its current size shows
            public float Yaw;             // APS turret launcher: the head yaw the mesh shows
            public int Loaded = 3;        // APS fixed launcher: the tubes the mesh shows loaded
        }

        private const int Size = 1024;
        private static readonly Dictionary<IntPtr, Entry> entries = new();

        /// <summary>Whether a part has a model here.</summary>
        /// <summary>The drawn model of a part, if it has one (battle: the smoke launcher muzzle).</summary>
        internal static Transform LookOf(Radio radio) => radio != null && entries.TryGetValue(radio.Pointer, out var e) && e.Look != null ? e.Look.transform : null;

        internal static bool Has(Parts.Def def) => def != null && (def.Kind == ModuleKind.Battery || def.Kind == ModuleKind.DriverControls || def.Kind == ModuleKind.Radio || def.Kind == ModuleKind.SmokeLauncher || def.Kind == ModuleKind.Extinguisher || def.Fcs == FcsType.Mechanical || def.Fcs == FcsType.Electronic || def.Fcs == FcsType.Digital || def.Kind == ModuleKind.Stabiliser || def.Kind == ModuleKind.Radiator || def.Kind == ModuleKind.Recuperator || def.Kind == ModuleKind.Turbo || def.Kind == ModuleKind.Intercooler || def.Kind == ModuleKind.AirFilter || def.Kind == ModuleKind.LaserWarning || def.Kind is ModuleKind.ApsRadar or ModuleKind.ApsControl or ModuleKind.ApsLauncher);

        internal static void Track(Radio radio, Parts.Def def)
        {
            if (radio == null || !Has(def)) return;
            if (entries.TryGetValue(radio.Pointer, out var old)) { if (old.Look != null) UnityEngine.Object.Destroy(old.Look); if (old.Painted != null) UnityEngine.Object.Destroy(old.Painted); }
            var e = new Entry { Radio = radio };
            Configure(e, def);
            entries[radio.Pointer] = e;
        }

        /// <summary>The model, bake key and finishes for a part (again when its Model dropdown switches it).</summary>
        private static void Configure(Entry e, Parts.Def def)
        {
            e.Def = def;
            e.Built = false;
            (e.Key, e.Build, e.Finishes) = Recipe(def);
            e.Bat = def.Bat;
        }

        private static (string, Func<Models.StereoModel.Mesh>, Bake.Finish[]) Recipe(Parts.Def def)
        {
            if (def.Kind == ModuleKind.Battery) { var v = def.Bat; return ("battery " + v, () => Bat.Build(v), Bake.Battery); }
            if (def.Kind == ModuleKind.DriverControls)
            {
                var v = def.Drv;
                return ("driver controls " + v, () => Models.DriverModel.Build(v), v == Models.DriverModel.Variant.A ? Bake.DriverConsole : Bake.DriverPanel);
            }
            if (def.Kind == ModuleKind.Stabiliser) { var v = Parts.StabVariant(def.Stab); return ("stabiliser " + v, () => Models.StabModel.Build(v), Bake.Stabiliser); }
            if (def.Kind == ModuleKind.Extinguisher) return ("fire extinguisher", Models.ExtinguisherModel.Build, Bake.Extinguisher);
            if (def.Kind == ModuleKind.SmokeLauncher) return ("smoke launcher", Models.SmokeModel.Build, Bake.Smoke);
            if (def.Kind == ModuleKind.Radio) { var v = def.Rdo; return ("radio " + v, () => Models.RadioModel.Build(v), Bake.Radio); }
            if (def.Kind == ModuleKind.Radiator) { var v = def.Rad; return ("radiator " + v, () => Models.RadiatorModel.Build(v), Bake.Radiator); }
            if (def.Kind == ModuleKind.Recuperator) return ("recuperator", Models.RecuperatorModel.Build, Bake.Recuperator);
            if (def.Kind == ModuleKind.Turbo) return ("turbocharger", Models.TurboModel.Build, Bake.Turbo);
            if (def.Kind == ModuleKind.Intercooler) return ("intercooler", Models.IntercoolerModel.Build, Bake.Intercooler);
            if (def.Kind == ModuleKind.ApsRadar)
                return def.ViewDeg >= 360f ? ("aps radar mast", Models.ApsModel.BuildMast, Bake.ApsOuter) : ("aps radar panel", Models.ApsModel.BuildPanel, Bake.ApsOuter);
            if (def.Kind == ModuleKind.ApsControl) return ("aps control", Models.ApsModel.BuildControl, Bake.ApsControl);
            if (def.Kind == ModuleKind.ApsLauncher)
            {
                if (def.Turreted) return ("aps launcher turret", Models.ApsModel.BuildTurret, Bake.ApsOuter);
                bool painted = def.PaintedRounds;
                return ("aps launcher fixed" + (painted ? " painted" : ""), () => Models.ApsModel.BuildFixed(3, painted), Bake.ApsOuter);
            }
            if (def.Kind == ModuleKind.LaserWarning)
                return def.Variant == "Box" ? ("laser warning box", Models.LwsModel.BuildBox, Bake.LaserWarning) : ("laser warning sensor", Models.LwsModel.Build, Bake.LaserWarning);
            if (def.Kind == ModuleKind.AirFilter)
                return def.Variant == "Panel" ? ("air filter panel", Models.AirFilterModel.BuildPanel, Bake.AirFilter) : ("air filter", Models.AirFilterModel.Build, Bake.AirFilter);
            if (def.Fcs == FcsType.Digital) { var v = def.Dig; return ("digital FCS " + v, () => Models.DigitalModel.Build(v), Bake.FcsDigital); }
            if (def.Fcs == FcsType.Electronic) return ("electronic FCS", Models.FcsModel.Build, Bake.FcsElectronic);
            return ("mechanical FCS", Models.FcsModel.BuildMechanical, Bake.FcsMechanical);
        }

        /// <summary>Game load: starts every model's bake, so a part shows its model as soon as it is placed.</summary>
        internal static void Prewarm()
        {
            TurbineModel.Prewarm();
            PistonModel.Prewarm();
            FuelTankLook.Prewarm();
            foreach (var d in Parts.All)
            {
                if (!Has(d)) continue;
                var (key, build, finishes) = Recipe(d);
                BakedLook.Get(key, build, finishes, Size);
            }
        }

        /// <summary>Battle: keep these parts' renderers out of the static merge, so they can stay hidden.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var radios = vehicle.GetComponentsInChildren<Radio>(true);
            if (radios == null) return;
            foreach (var r in radios)
                if (Has(Parts.Of(r)) || EraTileLook.Has(Parts.Of(r)) || AutoloaderLook.Has(Parts.Of(r)) || BustleLook.Has(Parts.Of(r)))   // ERA and autoloaders too: kept out of the battle's baked vehicle mesh
                    try { r.model?.TryCast<VehicleObjectModel>()?.MarkDynamic(); } catch { }
        }

        internal static void Tick()
        {
            if (entries.Count == 0) return;
            List<IntPtr> drop = null;
            foreach (var kv in entries)
            {
                var e = kv.Value;
                if (e.Radio == null || !e.Radio)
                {
                    (drop ??= new()).Add(kv.Key);
                    if (e.Look != null) UnityEngine.Object.Destroy(e.Look);
                    if (e.Painted != null) UnityEngine.Object.Destroy(e.Painted);
                    continue;
                }
                try { Update(e); }
                catch (Exception ex)
                {
                    (drop ??= new()).Add(kv.Key);
                    Plugin.Logger.LogError($"Model look ({e.Key}) failed: {ex}");
                }
            }
            if (drop != null) foreach (var k in drop) entries.Remove(k);
        }

        private static void Update(Entry e)
        {
            var now = Parts.Of(e.Radio);   // the Model dropdown swaps the part
            if (now != null && now != e.Def && Has(now))
            {
                Configure(e, now);
                Plugin.Verb($"{now.Title}: model {now.Variant}.");
            }
            if (e.Def.Kind == ModuleKind.Battery)
            {
                var v = Parts.BatteryFor(e.Def, Era.WorldSize(e.Radio));   // resized: the model follows
                if (v != e.Bat)
                {
                    e.Bat = v;
                    e.Key = "battery " + v;
                    e.Build = () => Bat.Build(v);
                    e.Built = false;
                    Plugin.Verb($"Battery: model {v}.");
                }
            }
            var baked = BakedLook.Get(e.Key, e.Build, e.Finishes, Size);
            if (baked == null) { if (!BakedLook.Failed(e.Key)) Hide(e); return; }   // still baking: hidden (the radio placeholder is not shown)
            var tr = e.Radio.transform;
            var ls = tr.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-5f || Mathf.Abs(ls.y) < 1e-5f || Mathf.Abs(ls.z) < 1e-5f) return;
            if (e.Look == null) Create(e);
            BakedLook.PlaceLook(e.Look.transform, e.Radio); // world scale 1 (the model is in metres), turned and mirrored as the game's own model
            if (e.Def.Kind is ModuleKind.Radiator or ModuleKind.Recuperator or ModuleKind.Turbo or ModuleKind.Intercooler || e.Def.Kind == ModuleKind.Battery && e.Def.MaxSize != Vector3.zero) Stretch(e.Look.transform, e.Radio, e.Def, e.Bat);   // resizable: the model follows the part
            BakedLook.SyncHighlight(e.Renderer, e.Radio);
            if (!e.Built)
            {
                BakedLook.Fill(e.Mesh, e.Build(), baked.Maps.UV);
                var mat = BakedLook.Unpainted(e.Key, baked);
                if (mat != null) e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { mat });
                e.Built = true;
                e.NextPaint = 0f;
                Plugin.Verb($"{e.Key}: model built, {e.Mesh.vertexCount} vertices.");
                e.Yaw = 0f;
                e.Loaded = 3;
            }
            if (e.Def.Kind == ModuleKind.ApsLauncher && !e.Def.Turreted)
            {
                // A spent tube loses its round: the left one first.
                int left = Math.Max(0, e.Def.Shots - Aps.Used(e.Radio.Pointer));
                int mask = left >= 2 ? 3 : left == 1 ? 2 : 0;
                if (mask != e.Loaded)
                {
                    e.Loaded = mask;
                    BakedLook.Fill(e.Mesh, Models.ApsModel.BuildFixed(mask, e.Def.PaintedRounds), baked.Maps.UV);
                }
            }
            if (e.Def.Kind == ModuleKind.ApsLauncher && e.Def.Turreted)
            {
                // The head turns to the last threat and stays there. Same vertices at every yaw: the baked maps are reused.
                float want = Aps.TurretYaw(e.Radio.Pointer);
                if (Mathf.Abs(Mathf.DeltaAngle(e.Yaw, want)) > 0.05f)
                {
                    e.Yaw = Mathf.MoveTowardsAngle(e.Yaw, want, Aps.TurretRate.Value * Time.deltaTime);
                    BakedLook.Fill(e.Mesh, Models.ApsModel.BuildTurret(e.Yaw), baked.Maps.UV);
                }
            }
            if (e.Def.Kind is ModuleKind.SmokeLauncher or ModuleKind.AirFilter or ModuleKind.LaserWarning or ModuleKind.ApsRadar or ModuleKind.ApsLauncher or ModuleKind.ApsControl && Time.unscaledTime >= e.NextPaint)
            {
                e.NextPaint = Time.unscaledTime + 1f;   // copied again this often: paint changes in the designer
                var m = PaintedMaterial(e, baked);
                if (m != null)
                {
                    if (e.Painted != null) UnityEngine.Object.Destroy(e.Painted);
                    e.Painted = m;
                    e.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { m });
                }
            }
            Hide(e);
        }

        /// <summary>A copy of the material of the structure the part sits on (else the part's own), with the baked maps and
        /// its paint matrix moved to the model, so paint and camo carry on from the structure.</summary>
        private static Material PaintedMaterial(Entry e, BakedLook.Baked baked)
        {
            Material src = null;
            Transform space = null;
            try
            {
                var comps = e.Radio.VehicleTransform?.Parent?.VehicleObject?.behaviours;
                if (comps != null)
                    foreach (var c in comps)
                    {
                        var p = c?.TryCast<Sprocket.Vehicles.PlateStructures.PlateStructure>();
                        if (p == null) continue;
                        src = p.exteriorMaterial?.Material;
                        space = p.highDetailRenderer?.renderer?.transform;
                        break;
                    }
            }
            catch { src = null; }
            if (src == null || space == null)
            {
                Renderer own = null;
                var grp = Group(e.Radio);
                if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { own = lod.renderer; break; }
                src = own != null ? own.sharedMaterial : null;
                space = own != null ? own.transform : null;
            }
            if (src == null) return null;
            var m = BakedLook.Painted(src, baked, "MO " + e.Key);
            if (m != null && space != null && src.HasProperty("_PaintCoordMatrix"))
                m.SetMatrix("_PaintCoordMatrix", src.GetMatrix("_PaintCoordMatrix") * space.worldToLocalMatrix * e.Look.transform.localToWorldMatrix);
            return m;
        }

        /// <summary>A resizable part's model (built at its default size) stretched to the part's current size.</summary>
        private static void Stretch(Transform look, Radio radio, Parts.Def def, Models.BatteryModel.Variant bat)
        {
            var w = Era.WorldSize(radio);
            var s = def.Kind == ModuleKind.Recuperator ? Models.RecuperatorModel.ModelSize() : def.Kind == ModuleKind.Battery ? Bat.Size(bat)
                  : def.Kind == ModuleKind.Turbo ? Models.TurboModel.ModelSize() : def.Kind == ModuleKind.Intercooler ? Models.IntercoolerModel.ModelSize() : Models.RadiatorModel.ModelSize(def.Rad);
            if (s.X <= 0f || s.Y <= 0f || s.Z <= 0f) return;
            if (def.Kind == ModuleKind.Turbo)
            {
                // Round: scaled evenly to fit the part, never stretched.
                float k = Mathf.Min(w.x / (s.X + 0.002f), Mathf.Min(w.y / (s.Y + 0.002f), w.z / (s.Z + 0.002f)));
                look.localScale = look.localScale * k;
                return;
            }
            look.localScale = Vector3.Scale(look.localScale, new Vector3(w.x / (s.X + 0.002f), w.y / (s.Y + 0.002f), w.z / (s.Z + 0.002f)));
        }

        internal static VehicleRendererGroup Group(Radio r) =>
            r.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();

        private static void Create(Entry e)
        {
            Renderer src = null;
            var grp = Group(e.Radio);
            if (grp?.lods != null) foreach (var lod in grp.lods) if (lod?.renderer != null) { src = lod.renderer; break; }
            var go = new GameObject(e.Key);
            go.layer = src != null ? src.gameObject.layer : e.Radio.gameObject.layer;
            go.transform.SetParent(e.Radio.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var filter = go.AddComponent<MeshFilter>();
            e.Renderer = go.AddComponent<MeshRenderer>();
            e.Renderer.shadowCastingMode = ShadowCastingMode.On;
            if (src != null) e.Renderer.renderingLayerMask = src.renderingLayerMask;
            e.Mesh = new Mesh { name = e.Key, indexFormat = IndexFormat.UInt32 };
            filter.sharedMesh = e.Mesh;
            e.Look = go;
        }

        private static void Hide(Entry e) => HidePlaceholder(e.Radio);

        /// <summary>Hides the radio placeholder model of a part (its LODs and shadow).</summary>
        internal static void HidePlaceholder(Radio radio)
        {
            var grp = Group(radio);
            if (grp == null) return;
            if (grp.lods != null) foreach (var lod in grp.lods) lod?.SetVisibleRequest(false);
            grp.shadow?.SetVisibleRequest(false);
        }
    }
}
