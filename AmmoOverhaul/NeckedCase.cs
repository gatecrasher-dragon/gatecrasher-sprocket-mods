using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.ProjectilePhysicsSystems;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Necked (bottlenecked) cartridge cases, [Necked cases] in the config. Vanilla cases are straight
    /// tubes as wide as the projectile. A necked case is wider (body), steps down at a shoulder and holds
    /// the projectile in a neck of calibre width, so the same case length holds more propellant.
    ///
    /// Real cases (rim diameter / calibre, 37-128 mm tank, anti-tank and AA guns): about 1.45 on average
    /// (KwK 40 1.48, KwK 42 1.63, KwK 43 1.66, 17-pdr 1.77, 85 mm 1.32, 90 mm M3 1.44, 100 mm 1.47,
    /// 115 mm 1.49); low-velocity guns and howitzers about 1.2. The body is about 0.92 of the rim
    /// (105 mm L7: body 137, rim 147), so the default body width is 1.35 calibres.
    ///
    /// Effects, all from the case geometry:
    ///  - propellant volume x VolumeRatio (body, shoulder frustum and neck against a straight tube);
    ///  - propellant mass x VolumeRatio;
    ///  - muzzle velocity: the game's own interior ballistics (ShellProperties.CalculateFireInfo) with
    ///    the case length scaled by VolumeRatio (the game's case volume is calibre area x case length);
    ///  - charge racks and vanilla racks store rounds as wide as the case body; projectile racks unchanged.
    /// </summary>
    internal static class NeckedCase
    {
        internal static ConfigEntry<float> BodyCalibres, ShoulderCalibres, NeckCalibres;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Necked cases";
            BodyCalibres = config.Bind(s, "Case body width (calibres)", 1.35f, "Width of a necked case's body.");
            ShoulderCalibres = config.Bind(s, "Shoulder length (calibres)", 0.35f, "Length of the taper from the body to the neck.");
            NeckCalibres = config.Bind(s, "Neck length (calibres)", 0.5f, "Length of the neck that holds the projectile.");
        }

        internal static float Width => Math.Clamp(BodyCalibres?.Value ?? 1.35f, 1f, 2.5f);

        /// <summary>Least propellant: 0.8 of the straight case's.</summary>
        internal const float MinCharge = 0.8f;

        /// <summary>Most propellant: what the necked case of this calibre and length holds, over the straight case.</summary>
        internal static float MaxCharge(ShellSlotBlueprint slot)
        {
            try { return slot != null ? VolumeRatio(slot.Diameter, slot.PropellantLength) : 1f; } catch { return 1f; }
        }

        /// <summary>
        /// Propellant of this shell as a ratio of the straight case's, MinCharge to MaxCharge. Above 1 the case
        /// is necked (the straight case is full at 1); below 1 it is a straight case loaded light.
        /// </summary>
        internal static float Charge(ShellSlotBlueprint slot)
        {
            float raw = RodData.Propellant(slot);
            if (raw == 0f || float.IsNaN(raw)) return 1f;
            return Math.Clamp(raw, MinCharge, Math.Max(1f, MaxCharge(slot)));
        }

        internal static bool IsNecked(ShellSlotBlueprint slot) => Charge(slot) > 1.0001f;

        /// <summary>
        /// APFSDS on a gun set to Two-piece (3BM style): the projectile's own case section (Prerender ApfsdsCaseLen, round the
        /// rod) holds charge too, so it adds to the charge's propellant length (mm of the same bore, less the rod).
        /// </summary>
        internal static float ApfsdsChargeMm(ShellSlotBlueprint slot)
        {
            try
            {
                if (slot == null || !RodData.TwoPiece(slot)) return 0f;
                var spec = RodData.Spec(slot, AmmoKinds.APFSDS);
                float cal = spec.CalibreM;
                if (cal <= 0f) return 0f;
                double d = spec.DiameterM / cal, l = spec.LengthM / cal;
                return (float)(Prerender.ShellShapes.ApfsdsCaseLen(d, l) * slot.Diameter * Math.Max(0.0, 1.0 - d * d));
            }
            catch { return 0f; }
        }

        /// <summary>The APFSDS charge over the gun's alone (1 when the case section does not count).</summary>
        internal static float ApfsdsChargeRatio(ShellSlotBlueprint slot)
        {
            float extra = ApfsdsChargeMm(slot);
            float p = slot == null ? 0f : slot.PropellantLength * VolumeRatio(slot);
            return extra > 0f && p > 0f ? (p + extra) / p : 1f;
        }

        /// <summary>The straight case with its usual charge (nothing of this file applies).</summary>
        internal static bool IsStandard(ShellSlotBlueprint slot) => Math.Abs(Charge(slot) - 1f) < 1e-4f;

        /// <summary>Body, shoulder and neck lengths (mm) of a case this long.</summary>
        internal static (float body, float shoulder, float neck) Lengths(float calibreMm, float caseMm)
        {
            float s = Math.Max(0f, ShoulderCalibres?.Value ?? 0.35f) * calibreMm;
            float n = Math.Max(0f, NeckCalibres?.Value ?? 0.5f) * calibreMm;
            // Short cases: shoulder and neck take at most half the case.
            float k = s + n > 0.5f * caseMm && s + n > 0f ? 0.5f * caseMm / (s + n) : 1f;
            s *= k; n *= k;
            return (Math.Max(0f, caseMm - s - n), s, n);
        }

        /// <summary>Propellant volume of the necked case over a straight case of the same length and calibre.</summary>
        internal static float VolumeRatio(float calibreMm, float caseMm)
        {
            if (calibreMm <= 0f || caseMm <= 0f) return 1f;
            float w = Width;
            var (b, s, n) = Lengths(calibreMm, caseMm);
            float v = b * w * w + s * (w * w + w + 1f) / 3f + n;
            return Math.Max(1f, v / caseMm);
        }

        internal static float VolumeRatio(ShellSlotBlueprint slot)
        {
            return Charge(slot);
        }

        /// <summary>Propellant (charge) mass factor: more powder in the bigger case.</summary>
        internal static float MassFactor(ShellSlotBlueprint slot) => VolumeRatio(slot);

        /// <summary>Case body width (mm) for the racks.</summary>
        internal static int RackWidthMm(ShellSlotBlueprint slot) =>
            (int)Math.Round(slot.Diameter * (IsNecked(slot) ? Width : 1f));

        /// <summary>
        /// Muzzle velocity of this cannon with the necked case over the straight one: the game's
        /// CalculateFireInfo, called as CannonBlueprint.RecalculatePhysicalValues calls it, with the case
        /// length scaled by the volume ratio.
        /// </summary>
        internal static float VelocityFactor(ShellSlotBlueprint slot, CannonBlueprint cannon) => VelocityFactor(slot, cannon, 0f);

        /// <summary>As above for this round type: APFSDS adds its case section's charge (Combustible case).</summary>
        internal static float VelocityFactorFor(ShellSlotBlueprint slot, CannonBlueprint cannon, int kind) =>
            VelocityFactor(slot, cannon, kind == AmmoKinds.APFSDS ? ApfsdsChargeMm(slot) : 0f);

        /// <summary>As above, with extraMm of charge on top (a two-piece APFSDS projectile's case section).</summary>
        internal static float VelocityFactor(ShellSlotBlueprint slot, CannonBlueprint cannon, float extraMm)
        {
            float r = VolumeRatio(slot);
            if ((Math.Abs(r - 1f) < 1e-4f && extraMm <= 0f) || cannon == null) return 1f;
            try
            {
                float cal = cannon.Caliber, prop = cannon.PropellantLength;
                float total = 3f * cal + cannon.BarrelLength + prop;
                uint p = cannon.OperatingPressure;
                float straight = ShellProperties.CalculateFireInfo(total, cal, 3f * cal, prop, p).MuzzleVelocity;
                float necked = ShellProperties.CalculateFireInfo(total, cal, 3f * cal, prop * r + Math.Max(0f, extraMm), p).MuzzleVelocity;
                return straight > 1f && necked > 0f ? Math.Clamp(necked / straight, 0.5f, 3f) : 1f;
            }
            catch (Exception e)
            {
                Plugin.Verb($"Necked case velocity failed: {e.Message}");
                return 1f;
            }
        }

        /// <summary>
        /// Kinetic penetration with the necked case over the straight one: the game's penetration formula
        /// at the faster muzzle velocity (the shell's mass and the gun's constant cancel out of the ratio
        /// apart from the formula's own curve).
        /// </summary>
        internal static float PenetrationFactor(ShellSlotBlueprint slot, CannonBlueprint cannon, float velocityMultiplier = 1f)
        {
            float f = VelocityFactor(slot, cannon);
            if (Math.Abs(f - 1f) < 1e-4f) return 1f;
            try
            {
                float v = cannon.MuzzleVelocity * Math.Max(0.01f, velocityMultiplier);
                float m = Math.Max(0.01f, slot.ProjectileMass);
                ushort c = cannon.PenetratorConstant;
                float a = PenetrationUtils.ComputePenetration(cannon.Caliber, m, v, c);
                float b = PenetrationUtils.ComputePenetration(cannon.Caliber, m, v * f, c);
                return a > 0.01f && b > 0f ? b / a : 1f;
            }
            catch { return 1f; }
        }

        /// <summary>
        /// Rack engineering (assembly) cost: vanilla charges (calibre / 37)^2 x 1.62 per round, from the rack's
        /// round width. A necked rack is built at the case body width; put the cost back to the straight case's.
        /// </summary>
        internal static void FixRackCost(AmmoRack rack, ShellSlotBlueprint slot)
        {
            try
            {
                int d = slot.Diameter, w = RackWidthMm(slot);
                if (d <= 0 || w <= d) return;
                const Sprocket.Vehicles.MassType ammo = (Sprocket.Vehicles.MassType)4;
                const Sprocket.Vehicles.CostType assembly = (Sprocket.Vehicles.CostType)2;
                float wide = rack.GetCost(ammo, assembly);
                float k = (float)d / w;
                rack.SetCost(wide * k * k, ammo, assembly);
                Plugin.Verb($"Necked rack: engineering cost {wide:0.##} -> {wide * k * k:0.##} (straight-case cost).");
            }
            catch (Exception e) { Plugin.Verb($"Necked rack cost fix failed: {e.Message}"); }
        }

        // ---- projectile type -> shell slot -----------------------------------------------------------

        private static readonly Dictionary<string, ShellSlotBlueprint> slotByGuid = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, ShellSlotBlueprint> slotByType = new();

        /// <summary>Remembers which shell slot each of its entries belongs to (called from EnsureAphe).</summary>
        internal static void Note(ShellSlotBlueprint slot)
        {
            try
            {
                var list = slot?.generatedProjectileBlueprint;
                if (list == null) return;
                foreach (var e in list)
                    if (e != null) slotByGuid[e.ProjectileTypeGuid.ToString()] = slot;
            }
            catch { }
        }

        /// <summary>Called when a projectile type is registered.</summary>
        internal static void NoteType(int typeId, Il2CppSystem.Guid guid)
        {
            try { if (slotByGuid.TryGetValue(guid.ToString(), out var slot)) slotByType[typeId] = slot; } catch { }
        }

        internal static ShellSlotBlueprint SlotOfType(int typeId) => slotByType.TryGetValue(typeId, out var s) ? s : null;

        internal static ShellSlotBlueprint SlotOfGuid(Il2CppSystem.Guid guid)
        {
            try { return slotByGuid.TryGetValue(guid.ToString(), out var s) ? s : null; } catch { return null; }
        }

        internal static float MassFactorOfType(int typeId) => MassFactor(SlotOfType(typeId));

        // ---- launch ----------------------------------------------------------------------------------

        /// <summary>
        /// The game sets launch speed in DetonationPropellantProjectileFunction.AggregateLaunchInfo:
        /// CalculateFireInfo(barrel, def calibre, def length, the function's propellant length, pressure).
        /// Necked: the propellant length is scaled by the volume ratio for this call. Rods: the def's
        /// diameter and length are the rod's, so for this call they are set back to the gun's calibre and
        /// a 3-calibre AP shot (the cannon's own velocity); the rod's launch-mass factor is applied after.
        /// </summary>
        [HarmonyPatch(typeof(DetonationPropellantProjectileFunction), nameof(DetonationPropellantProjectileFunction.AggregateLaunchInfo))]
        internal static class LaunchPatch
        {
            internal struct State
            {
                public bool Prop, Def;
                public float Propellant, Diameter, Length;
                public ProjectileDefinition D;
            }

            private static int logged;

            private static void Prefix(DetonationPropellantProjectileFunction __instance, ref ProjectileInstance projectile, out State __state)
            {
                __state = default;
                try
                {
                    var def = projectile.def;
                    if (def == null) return;
                    int id = def.ID.Value;
                    var slot = SlotOfType(id);
                    if (slot == null) return;
                    float r = VolumeRatio(slot);
                    if (AmmoKinds.OfTypeId(id) == AmmoKinds.APFSDS) r *= ApfsdsChargeRatio(slot); // its case section's charge
                    if (Math.Abs(r - 1f) > 1e-4f)
                    {
                        __state.Prop = true;
                        __state.Propellant = __instance.PropellantLength;
                        __instance.PropellantLength = __state.Propellant * r;
                    }
                    if (AmmoKinds.IsRod(AmmoKinds.OfTypeId(id)) && slot.Diameter > 0)
                    {
                        __state.Def = true;
                        __state.D = def;
                        __state.Diameter = def.Diameter;
                        __state.Length = def.Length;
                        def.Diameter = slot.Diameter / 1000f;
                        def.Length = 3f * slot.Diameter / 1000f;
                    }
                    if ((__state.Prop || __state.Def) && logged < 10 && Plugin.Verbose.Value)
                    {
                        logged++;
                        Plugin.Logger.LogInfo($"Launch ({AmmoKinds.Label(AmmoKinds.OfTypeId(id))}, {slot.Diameter} mm): " +
                                              (__state.Prop ? $"{(r > 1f ? "necked case" : "light charge")}, propellant x{r:0.###}" : "straight case") +
                                              (__state.Def ? $"; rod type fired at the gun's own calibre ({__state.Diameter * 1000f:0.#} mm rod)" : "") + ".");
                    }
                }
                catch (Exception e) { Plugin.Verb($"Necked case launch setup failed: {e.Message}"); }
            }

            private static void Postfix(DetonationPropellantProjectileFunction __instance, State __state)
            {
                try
                {
                    if (__state.Prop) __instance.PropellantLength = __state.Propellant;
                    if (__state.Def && __state.D != null)
                    {
                        __state.D.Diameter = __state.Diameter;
                        __state.D.Length = __state.Length;
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Necked case launch restore failed: {e.Message}"); }
            }
        }

        // ---- rack meshes -----------------------------------------------------------------------------

        private const int Segments = 16;
        private static readonly Dictionary<(IntPtr, int, int), Mesh> cases = new();
        private static readonly Dictionary<(IntPtr, int), Mesh> slim = new();
        private static readonly HashSet<IntPtr> generated = new();

        /// <summary>
        /// Low-poly temporary necked case fitted to the bounds of the given propellant mesh (as wide as
        /// the case body). front = +1 or -1: which end of the long axis holds the neck.
        /// </summary>
        internal static Mesh CaseMesh(Mesh source, float neckShare, float shoulderShare, int front)
        {
            if (source == null) return null;
            if (generated.Contains(source.Pointer)) return source;
            var key = (source.Pointer, front, (int)Math.Round(neckShare * 1000f) * 1000 + (int)Math.Round(shoulderShare * 1000f));
            if (cases.TryGetValue(key, out var cached) && cached != null) return cached;

            var bounds = source.bounds;
            int axis = LongAxis(bounds.size);
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            float radius = Mathf.Max(1e-4f, 0.5f * Mathf.Min(bounds.size[u], bounds.size[v]));
            float half = Mathf.Max(1e-4f, 0.5f * bounds.size[axis]);
            float neckR = radius / Width;
            float length = 2f * half;
            float neckL = Mathf.Clamp01(neckShare) * length, shoulderL = Mathf.Clamp01(shoulderShare) * length;
            // Profile from the base (h = -half) to the mouth (h = +half), in (height, radius).
            var profile = new List<(float h, float r)>
            {
                (-half, 0f), (-half, radius),
                (half - neckL - shoulderL, radius),
                (half - neckL, neckR),
                (half, neckR), (half, 0f),
            };
            var mesh = Lathe(profile, bounds.center, axis, front >= 0 ? 1f : -1f);
            mesh.name = "AmmoOverhaul_NeckedCase";
            generated.Add(mesh.Pointer);
            cases[key] = mesh;
            return mesh;
        }

        /// <summary>The projectile mesh narrowed by 1 / Width across its axis (the rack model scales it to the case body).</summary>
        internal static Mesh SlimProjectile(Mesh source)
        {
            if (source == null) return null;
            if (generated.Contains(source.Pointer)) return source;
            var key = (source.Pointer, (int)Math.Round(Width * 1000f));
            if (slim.TryGetValue(key, out var cached) && cached != null) return cached;
            var bounds = source.bounds;
            int axis = LongAxis(bounds.size);
            float k = 1f / Width;
            var verts = source.vertices;
            var c = bounds.center;
            for (int i = 0; i < verts.Length; i++)
            {
                var p = verts[i];
                for (int a = 0; a < 3; a++)
                    if (a != axis) p[a] = c[a] + (p[a] - c[a]) * k;
                verts[i] = p;
            }
            var mesh = new Mesh { name = "AmmoOverhaul_SlimProjectile" };
            mesh.vertices = verts;
            mesh.normals = source.normals;
            mesh.uv = source.uv;
            mesh.triangles = source.triangles;
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            generated.Add(mesh.Pointer);
            slim[key] = mesh;
            return mesh;
        }

        private static int LongAxis(Vector3 size)
        {
            if (size.x > size.z * 1.25f && size.x >= size.y) return 0;
            if (size.y > size.z * 1.25f && size.y > size.x) return 1;
            return 2;
        }

        private static Mesh Lathe(List<(float h, float r)> profile, Vector3 centre, int axis, float sign)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            // One ring pair per profile segment (flat shading per segment).
            for (int s = 0; s + 1 < profile.Count; s++)
            {
                var (h0, r0) = profile[s];
                var (h1, r1) = profile[s + 1];
                float dh = h1 - h0, dr = r1 - r0;
                float len = Mathf.Sqrt(dh * dh + dr * dr);
                if (len < 1e-7f) continue;
                // Outward normal of the segment in (h, r): (-dr, dh) / len.
                float nh = -dr / len, nr = dh / len;
                int start = verts.Count;
                for (int i = 0; i <= Segments; i++)
                {
                    float ang = i * Mathf.PI * 2f / Segments;
                    float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                    for (int e = 0; e < 2; e++)
                    {
                        float h = e == 0 ? h0 : h1, r = e == 0 ? r0 : r1;
                        var p = centre;
                        p[u] += ca * r; p[v] += sa * r; p[axis] += h * sign;
                        var n = Vector3.zero;
                        n[u] = ca * nr; n[v] = sa * nr; n[axis] = nh * sign;
                        verts.Add(p); normals.Add(n.normalized); uvs.Add(new Vector2((float)i / Segments, e));
                    }
                }
                for (int i = 0; i < Segments; i++)
                {
                    int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                    if (sign > 0f) { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
                    else { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(b); tris.Add(d); tris.Add(c); }
                }
            }
            var mesh = new Mesh();
            mesh.vertices = verts.ToArray();
            mesh.normals = normals.ToArray();
            mesh.uv = uvs.ToArray();
            mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return mesh;
        }
    }
}
