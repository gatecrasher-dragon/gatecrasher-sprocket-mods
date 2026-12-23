using System;
using System.Collections.Generic;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Stowed rounds drawn with the mod's own models. Each vanilla shell model is kept (the game shows and
    /// hides it as rounds are used) but not drawn; a child carries the model, fitted to the slot.
    ///  - Racks feeding a Launcher: the Launcher's round model, neighbours nose to tail (checkerboard across
    ///    the rack face) so fins and noses interleave.
    ///  - Racks feeding a cannon: the projectile model of the rack's ammo type in place of the vanilla
    ///    projectile, and a case (straight or necked) or a case charge in place of the vanilla propellant,
    ///    each stretched to the vanilla piece. Projectile racks keep the projectile's own proportions
    ///    (the vanilla piece there spans the whole slot); two-piece APFSDS sits in its charge casing.
    /// </summary>
    internal static class RackArt
    {
        private sealed class Round
        {
            public AmmoRackModel.ShellModel Shell;
            public GameObject Art;
            /// <summary>The vanilla piece this replaces (shown while it would be); null = either piece.</summary>
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            /// <summary>The round's type in a mixed rack (-1: the rack's one type).</summary>
            public int Type = -1;
        }

        private sealed class Entry
        {
            public AmmoRackModel Model;
            public bool Applied;
            public float NotedAt;
            public readonly List<Round> Rounds = new();
            public string Signature;
            public bool Mixed;
            public AmmoRackBehaviour Behaviour;
        }

        private static readonly Dictionary<IntPtr, Entry> racks = new();
        private static float next;
        private const string ArtName = "AmmoOverhaul_RackRound";
        /// <summary>Seconds after a (re)build before a rack is taken as a cannon's: a Launcher registers its slot meanwhile.</summary>
        private const float LauncherGrace = 1f;

        /// <summary>After the rack model is (re)built.</summary>
        internal static void Note(AmmoRackModel model)
        {
            if (model == null) return;
            if (!racks.TryGetValue(model.Pointer, out var e)) racks[model.Pointer] = e = new Entry { Model = model };
            e.Applied = false; // rebuilt: refit on the next tick
            e.NotedAt = Time.unscaledTime;
            next = 0f;
        }

        internal static void Tick()
        {
            if (racks.Count == 0 || Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.2f;
            List<IntPtr> gone = null;
            foreach (var kv in racks)
            {
                var e = kv.Value;
                if (e.Model == null || e.Model.WasCollected) { (gone ??= new()).Add(kv.Key); continue; }
                try
                {
                    if (e.Applied && Signature(e) is string sig && sig != e.Signature) { e.Applied = false; LauncherLog.Verb("Rack art: ammo changed; refitting."); }
                    if (!e.Applied) Apply(e);
                    Sync(e);
                }
                catch (Exception ex) { LauncherLog.Error($"Rack art failed: {ex.Message}"); e.Applied = true; }
            }
            if (gone != null) foreach (var k in gone) racks.Remove(k);
        }

        private static AmmoRack RackOf(Entry e) => e.Model.GetComponent<AmmoRack>() ?? e.Model.GetComponentInParent<AmmoRack>();

        /// <summary>
        /// The rack's ammo type: in battle the stored projectile type, else the rack's ammo type resolved the
        /// way the capacity rows do (the type guid may name the generated projectile, not the kind).
        /// </summary>
        private static int KindOf(AmmoRack rack, ShellSlotBlueprint slot)
        {
            try
            {
                var b = rack.behaviour;
                if (b != null && !RackMix.IsMixed(b)) { int t = AmmoKinds.OfTypeId(b.StoredTypeID.Value); if (t != AmmoKinds.AP) return t; }
            }
            catch { }
            return AmmoCapacity.AmmoTypeOf(rack, slot);
        }

        /// <summary>What the fitted models depend on beyond the rebuild: Launcher or cannon, and the ammo type.</summary>
        private static string Signature(Entry e)
        {
            if (e.Rounds.Count == 0) return null;
            var rack = RackOf(e);
            var slot = rack?.shellSlotBlueprintSlot?.Blueprint;
            if (slot == null) return null;
            int kind = KindOf(rack, slot);
            return Launchers.CannonOfSlot(slot.Pointer) != null ? $"L{(kind == AmmoKinds.HEAT ? 1 : 0)}" : $"S{kind}" + RackMix.ArtSignature(rack);
        }

        private static void Apply(Entry e)
        {
            var rack = RackOf(e);
            var slot = rack?.shellSlotBlueprintSlot?.Blueprint;
            if (slot == null) return;
            var cannon = Launchers.CannonOfSlot(slot.Pointer);
            if (cannon != null) { ApplyLauncher(e, rack, slot, cannon); return; }
            if (Time.unscaledTime - e.NotedAt < LauncherGrace) return; // a Launcher's slot may not be registered yet
            ApplyShells(e, rack, slot);
        }

        // ------------------------------------------------------------------ Launcher racks

        private static void ApplyLauncher(Entry e, AmmoRack rack, ShellSlotBlueprint slot, Sprocket.Vehicles.Cannons.Cannon cannon)
        {
            var kind = RackKinds.Of(rack);
            if (kind == RackKind.Charge) { Clear(e); e.Applied = true; return; }
            var s = LauncherRuntime.SettingsOf(cannon);
            float cal = slot.Diameter / 1000f;
            bool heat = KindOf(rack, slot) == AmmoKinds.HEAT;
            var pick = MissileArt.For(s, cal, heat);
            var art = MissileArt.Get(pick.Missile);
            if (art == null) { e.Applied = true; return; }

            Clear(e);
            e.Signature = $"L{(heat ? 1 : 0)}";
            var models = e.Model.models;
            if (models == null) { e.Applied = true; return; }
            for (int i = 0; i < models.Count; i++)
            {
                var shell = models[i];
                if (shell == null) continue;
                if (!Fit(shell, out Vector3 centre, out int axis, out float length, out float dia, out int noseSign)) continue;
                var go = MissileArt.Spawn(art, shell.transform, ArtName, shell.gameObject.layer);
                // Checkerboard across the two short axes of the rack: alternate rounds point the other way.
                Vector3 inRack = e.Model.transform.InverseTransformPoint(shell.transform.TransformPoint(centre));
                Vector3 rackAxis = e.Model.transform.InverseTransformDirection(shell.transform.TransformDirection(AxisVec(axis))).normalized;
                int sum = 0;
                for (int k = 0; k < 3; k++)
                {
                    if (Math.Abs(rackAxis[k]) > 0.7f) continue; // the rounds' own axis
                    sum += (int)Math.Floor(inRack[k] / Math.Max(1e-4f, dia * 0.98f) + 0.5f);
                }
                int sign = ((sum % 2) + 2) % 2 == 1 ? -noseSign : noseSign;
                Vector3 fwd = AxisVec(axis) * sign;
                Vector3 up = axis == 1 ? Vector3.forward : Vector3.up;
                go.transform.localRotation = Quaternion.LookRotation(fwd, up);
                float axial = length / Math.Max(0.1f, art.MaxZ - art.MinZ);
                go.transform.localScale = new Vector3(dia, dia, axial);
                // Centre the model's extent on the slot.
                float mid = (art.MinZ + art.MaxZ) * 0.5f * axial;
                go.transform.localPosition = centre - fwd * mid;
                e.Rounds.Add(new Round { Shell = shell, Art = go });
                Hide(shell.ProjectileMeshFilter);
                Hide(shell.PropellantMeshFilter);
            }
            e.Applied = true;
            LauncherLog.Verb($"Rack art: {e.Rounds.Count} x '{pick.Missile}' in rack '{rack.name}', alternating nose to tail.");
        }

        // ------------------------------------------------------------------ cannon racks

        /// <summary>Projectile model of an ammo type in a rack (sub-calibre rounds with their sabots).</summary>
        private static Prerender.RackKeys.Rack RackOfKind(RackKind k) =>
            k == RackKind.Projectile ? Prerender.RackKeys.Rack.Projectile : k == RackKind.Charge ? Prerender.RackKeys.Rack.Charge : Prerender.RackKeys.Rack.Vanilla;

        /// <summary>Projectile model of an ammo type in a rack (sub-calibre rounds with their sabots); null in a charge rack.</summary>
        internal static string ProjectileKey(int ammo, RackKind rackKind, ShellSlotBlueprint slot)
        {
            var spec = RodData.Spec(slot, AmmoKinds.APFSDS);
            float cal = Math.Max(1e-4f, spec.CalibreM);
            // Rod to 0.01 calibre across, 0.05 along: one model per step.
            double d = Math.Round(spec.DiameterM / cal * 100f) / 100.0, l = Math.Round(spec.LengthM / cal * 20f) / 20.0;
            string name = ammo == AmmoKinds.APDS ? "apds" : ammo == AmmoKinds.APFSDS ? "apfsds" : ReplayPieces.ShellKey(ammo) ?? "shell-ap";
            return Prerender.RackKeys.Projectile(name, RackOfKind(rackKind), NeckedCase.IsNecked(slot), RodData.Bag(slot), d, l);
        }

        /// <summary>
        /// The length (m) of projectile a rack slot holds, matching its model: its set length (ShellLength); APDS its round; APFSDS
        /// in a projectile rack the whole dart, in a fixed round only the part ahead of the case mouth (the rod's
        /// tail and fins sit in the case).
        /// </summary>
        internal static float ProjectileLengthM(int ammo, ShellSlotBlueprint slot, RackKind kind)
        {
            float cal = Math.Max(1e-4f, slot.Diameter / 1000f);
            if (ammo == AmmoKinds.APFSDS)
            {
                var spec = RodData.Spec(slot, ammo);
                // As the model key rounds them: diameter to 0.01 calibre, length to 0.05.
                double d = Math.Round(spec.DiameterM / cal * 100f) / 100.0, l = Math.Round(spec.LengthM / cal * 20f) / 20.0;
                if (kind == RackKind.Projectile) return (float)(l * cal);
                return (float)((l - Prerender.ShellShapes.ApfsdsSeat(d, l)) * cal);
            }
            float full = AmmoKinds.IsRod(ammo) ? RodData.Spec(slot, ammo).ProjectileLengthM : ShellLength.Cal(slot, ammo) * cal;
            return kind == RackKind.Projectile ? full : full - InsetCal(ammo, slot) * cal;
        }

        /// <summary>
        /// How deep the projectile sits in its case in a fixed round (calibres), from real rounds (case + projectile -
        /// overall length): full-calibre shells and APDS about half a calibre (M62A1, M392); HEAT-FS stands about 3.7
        /// calibres out (M456A2), its boom and fins inside; APFSDS (ShellShapes.ApfsdsSeat) about 3.5 out.
        /// </summary>
        internal static float InsetCal(int ammo, ShellSlotBlueprint slot)
        {
            float cal = Math.Max(1e-4f, slot.Diameter / 1000f);
            if (ammo == AmmoKinds.APFSDS)
            {
                var spec = RodData.Spec(slot, ammo);
                double d = Math.Round(spec.DiameterM / cal * 100f) / 100.0, l = Math.Round(spec.LengthM / cal * 20f) / 20.0;
                return (float)Prerender.ShellShapes.ApfsdsSeat(d, l);
            }
            float full = (AmmoKinds.IsRod(ammo) ? RodData.Spec(slot, ammo).ProjectileLengthM : ShellLength.Cal(slot, ammo) * cal) / cal;
            if (ammo == AmmoKinds.HEATFS)
            {
                // The seat (boom and fins in the case) is fixed at the usual length's: a longer shell stands further
                // out of the case, not deeper into it. Shorter than usual it sits as deep as the usual rule gives.
                float share = (float)(Prerender.ShellShapes.HeatFsSeat / Prerender.ShellShapes.HeatFsLen), usual = ShellLength.BaseCal(ammo);
                float seat0 = Math.Max(share * usual, usual - 3.7f);
                return Math.Min(seat0, Math.Max(share * full, full - 3.7f));
            }
            return Math.Min(0.5f, full * 0.25f);
        }

        /// <summary>Across-width (in the art's calibres) of a model's widest part.</summary>
        private static float ArtWidth(MissileArt.Art art)
        {
            var s = art.Mesh.bounds.size;
            return Math.Max(0.01f, Math.Max(s.x, s.y));
        }

        /// <summary>
        /// The closest spacing between neighbouring rounds across their axis (metres), so nothing drawn
        /// is wider than the room it has; +inf with one round.
        /// </summary>
        private static float Pitch(Il2CppSystem.Collections.Generic.List<AmmoRackModel.ShellModel> models, Vector3 axisWorld)
        {
            var pts = new List<Vector3>();
            for (int i = 0; i < models.Count; i++)
            {
                var t = models[i]?.transform;
                if (t == null) continue;
                pts.Add(t.position);
            }
            float best = float.PositiveInfinity;
            var ax = axisWorld.normalized;
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++)
                {
                    Vector3 d = pts[j] - pts[i];
                    float along = Math.Abs(Vector3.Dot(d, ax));
                    float across = (d - ax * Vector3.Dot(d, ax)).magnitude;
                    if (across < 1e-5f || along > across) continue; // end to end, not side by side
                    if (along > 1e-3f) continue; // staggered rows: only rounds level with each other
                    best = Math.Min(best, across);
                }
            return best; // metres
        }

        private struct PieceBounds
        {
            public bool Ok;
            public Vector3 Min, Max;
            public Vector3 Centre => (Min + Max) * 0.5f;
            public Vector3 Size => Max - Min;
        }

        private static void ApplyShells(Entry e, AmmoRack rack, ShellSlotBlueprint slot)
        {
            Clear(e);
            var rackKind = RackKinds.Of(rack);
            bool necked = rackKind != RackKind.Projectile && NeckedCase.IsNecked(slot);
            int ammo0 = KindOf(rack, slot);
            e.Signature = $"S{ammo0}" + RackMix.ArtSignature(rack);
            var types = RackMix.Layout(rack, slot, e.Model.models);
            e.Mixed = types != null;
            e.Behaviour = null;
            int ammo = ammo0;
            float cal = Math.Max(0.005f, slot.Diameter / 1000f);
            string projKey = null; MissileArt.Art projArt = null; float projM = 0f, seat = 0f;
            void ArtFor(int a) { projKey = ProjectileKey(a, rackKind, slot); projArt = projKey == null ? null : MissileArt.Get(projKey); projM = ProjectileLengthM(a, slot, rackKind); seat = SeatOf(a, projKey, slot); }
            ArtFor(ammo);
            float propM = Math.Max(0.01f, slot.PropellantLength / 1000f);
            string caseKey = Prerender.RackKeys.Casing(RackOfKind(rackKind), NeckedCase.IsNecked(slot), RodData.Bag(slot),
                Prerender.RackKeys.CaseCalibres(slot.PropellantLength, slot.Diameter));
            var caseArt = caseKey == null ? null : MissileArt.Get(caseKey);
            var models = e.Model.models;
            if (models == null) { e.Applied = true; return; }
            float pitch = float.PositiveInfinity;
            bool pitchDone = false;
            bool inMagazine = rackKind == RackKind.Magazine || MagazineSpares.Of(rack) != null;
            for (int i = 0; i < models.Count; i++)
            {
                var shell = models[i];
                if (shell == null) continue;
                if (types != null && i < types.Length && types[i] != ammo) { ammo = types[i]; ArtFor(ammo); }
                var pf = shell.ProjectileMeshFilter;
                var cf = shell.PropellantMeshFilter;
                var pb = Drawn(shell.ProjectileRenderer) ? Bounds(shell, pf) : default;
                var cb = Drawn(shell.PropellantRenderer) ? Bounds(shell, cf) : default;
                if (!pb.Ok && !cb.Ok) continue;
                Vector3 min = pb.Ok && cb.Ok ? Vector3.Min(pb.Min, cb.Min) : pb.Ok ? pb.Min : cb.Min;
                Vector3 max = pb.Ok && cb.Ok ? Vector3.Max(pb.Max, cb.Max) : pb.Ok ? pb.Max : cb.Max;
                int axis = LongAxis(max - min);
                Vector3 ax = AxisVec(axis);
                // Nose direction: away from the case; a lone projectile by its narrow end; a lone charge as it lies.
                int sign = 1;
                if (pb.Ok && cb.Ok) sign = pb.Centre[axis] >= cb.Centre[axis] ? 1 : -1;
                else if (pb.Ok) sign = NoseSign(shell, pf, axis);
                Vector3 fwd = ax * sign;
                Vector3 up = axis == 1 ? Vector3.forward : Vector3.up;
                // Each round is rolled about its own axis to an angle of its own (the same one every time, by its
                // place in the rack), so the shading on a row of identical rounds does not line up. The case
                // and the projectile roll apart.
                var straight = Quaternion.LookRotation(fwd, up);
                var rot = straight * Quaternion.AngleAxis(Roll(i, 1), Vector3.forward);
                var caseRot = straight * Quaternion.AngleAxis(Roll(i, 2), Vector3.forward);
                // The game scales each round's transform to its slot (its pieces always span the same local size):
                // real lengths (metres) become local units through these.
                float kAx = Math.Max(1e-5f, shell.transform.TransformVector(ax).magnitude);
                float kCr = Math.Max(1e-5f, shell.transform.TransformVector(AxisVec((axis + 1) % 3)).magnitude);
                Vector3 S(float crossM, float axialM) => new Vector3(crossM / kCr, crossM / kCr, axialM / kAx);
                if (!pitchDone) { pitchDone = true; pitch = Pitch(models, shell.transform.TransformDirection(ax)); }
                // Nothing drawn wider than the room beside it (a little clear of the neighbour).
                float room = pitch * 0.98f;
                Vector3 centre = (min + max) * 0.5f;
                bool whole = pb.Ok && cb.Ok && rackKind != RackKind.Projectile;
                // A complete round, its real lengths: case base, case mouth, nose. In a rack it is centred on the
                // slot. In a magazine every round sits with its rear on the slot's rear end, where an AP round's
                // rear is, however long the round (Magazines.ApplyModel puts that end on the magazine's rear plane).
                Vector3 baseAt = inMagazine
                    ? centre - fwd * ((max - min)[axis] * 0.5f)
                    : centre - fwd * ((propM + projM) * 0.5f / kAx);
                Vector3 mouth = baseAt + fwd * (propM / kAx);

                if (pb.Ok && projArt != null)
                {
                    float cross = Math.Min(cal, room / ArtWidth(projArt));
                    float artLen = Math.Max(0.1f, projArt.MaxZ - projArt.MinZ);
                    if (whole && seat > 0f)
                    {
                        // Seated at the case mouth: the part behind the seat (rod tail and fins, tail boom) sits in the case.
                        // APFSDS is built at the rod's own size: drawn at true scale, its base 'seat' art units into the case.
                        if (Prerender.RackKeys.IsSeatedRod(projKey))
                        {
                            var go = MissileArt.Spawn(projArt, shell.transform, ArtName, shell.gameObject.layer);
                            go.transform.localRotation = rot;
                            go.transform.localScale = S(cross, cal);
                            go.transform.localPosition = mouth - fwd * (seat * cal / kAx);
                            last = go;
                        }
                        else
                        {
                            // The rest at their full length, 'seat' calibres of it inside the case.
                            float fullM = projM + seat * cal;
                            Place(shell, projArt, rot, S(cross, fullM / artLen), mouth + fwd * ((fullM * 0.5f - seat * cal) / kAx));
                        }
                    }
                    else if (whole)
                        Place(shell, projArt, rot, S(cross, projM / artLen), mouth + fwd * (projM * 0.5f / kAx)); // base at the mouth
                    else
                        Place(shell, projArt, rot, S(cross, Math.Min(cal * ShellLength.Cal(slot, ammo), pb.Size[axis] * kAx / artLen)), pb.Centre); // own proportions in its slot, stretched to its set length
                    e.Rounds.Add(new Round { Shell = shell, Art = last, Filter = pf, Type = types != null ? ammo : -1 });
                    Hide(pf);
                }
                if (cb.Ok && caseArt != null)
                {
                    // The case is the gun's propellant length whatever the round. Across: a straight case's body at the
                    // calibre (the rim stands proud); a necked case's full width at the case body width.
                    float artLen = Math.Max(0.1f, caseArt.MaxZ - caseArt.MinZ);
                    float cross = necked ? NeckedCase.RackWidthMm(slot) / 1000f / (float)Prerender.ShellShapes.NeckedBodyCalibres : cal;
                    cross = Math.Min(cross, room / ArtWidth(caseArt));
                    Vector3 at = whole ? baseAt + fwd * (propM * 0.5f / kAx) : cb.Centre;
                    Place(shell, caseArt, caseRot, S(cross, propM / artLen), at);
                    e.Rounds.Add(new Round { Shell = shell, Art = last, Filter = cf, Type = types != null ? ammo : -1 });
                    Hide(cf);
                }
                if (i == 0)
                    LauncherLog.Verb($"Rack art fit: {rackKind} rack{(inMagazine ? " (magazine: rear on the slot's rear end)" : "")}, round {(propM + projM) * 1000f:0} mm (case {propM * 1000f:0}, projectile {projM * 1000f:0}); " +
                                     $"vanilla pieces {(max - min)[axis] * kAx * 1000f:0} x {CrossDia(max - min, axis) * kCr * 1000f:0} mm (slot scale {kAx:0.###} x {kCr:0.###}); neighbour pitch {(float.IsInfinity(pitch) ? "none" : (pitch * 1000f).ToString("0"))} mm" +
                                     (caseArt != null ? $"; case {Math.Min(necked ? NeckedCase.RackWidthMm(slot) / 1000f / (float)Prerender.ShellShapes.NeckedBodyCalibres : cal, room / ArtWidth(caseArt)) * ArtWidth(caseArt) * 1000f:0} mm wide" : "") + ".");
            }
            e.Applied = true;
            LauncherLog.Verb($"Rack art: {e.Rounds.Count} pieces in {rackKind} rack '{rack.name}' ({AmmoKinds.Label(ammo)}: " +
                             $"{(projArt != null ? projKey : "no projectile")}{(caseArt != null ? ", " + caseKey : "")}).");
        }

        /// <summary>A fixed angle (degrees) for the round at this place in a rack: scattered, never changing.</summary>
        private static float Roll(int index, int salt)
        {
            unchecked
            {
                uint h = (uint)(index * 374761393 + salt * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65536f * 360f;
            }
        }

        private static GameObject last;
        /// <summary>Calibres from the projectile art's base to where it meets the case mouth in a fixed round (0 = at its base).</summary>
        private static float SeatOf(int ammo, string key, ShellSlotBlueprint slot) =>
            Prerender.RackKeys.IsSeatedRod(key) && Prerender.RackKeys.RodOf(key, out double d, out double l) ? (float)Prerender.ShellShapes.ApfsdsSeat(d, l)
            : InsetCal(ammo, slot);

        /// <summary>The game highlighted (or cleared) a rack: its models follow at once.</summary>
        internal static void Highlighted(AmmoRackModel model)
        {
            if (model == null || !racks.TryGetValue(model.Pointer, out var e)) return;
            try { Sync(e); } catch { }
        }

        /// <summary>A model under the shell, its bounds centre on the piece's centre.</summary>
        private static void Place(AmmoRackModel.ShellModel shell, MissileArt.Art art, Quaternion rot, Vector3 scale, Vector3 centre)
        {
            var go = MissileArt.Spawn(art, shell.transform, ArtName, shell.gameObject.layer);
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.transform.localPosition = centre - rot * Vector3.Scale(art.Mesh.bounds.center, scale);
            last = go;
        }

        private static bool Drawn(Renderer r)
        {
            try { return r != null && r.enabled; } catch { return false; }
        }

        private static float CrossDia(Vector3 size, int axis) => Math.Max(size[(axis + 1) % 3], size[(axis + 2) % 3]);

        private static int LongAxis(Vector3 s) => s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;

        /// <summary>A vanilla piece's extent in the shell's own space.</summary>
        private static PieceBounds Bounds(AmmoRackModel.ShellModel shell, MeshFilter f)
        {
            var o = new PieceBounds();
            if (f == null || f.sharedMesh == null) return o;
            var b = f.sharedMesh.bounds;
            if (b.size.sqrMagnitude < 1e-12f) return o;
            o.Min = Vector3.one * float.MaxValue; o.Max = Vector3.one * float.MinValue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                Vector3 p = shell.transform.InverseTransformPoint(f.transform.TransformPoint(corner));
                o.Min = Vector3.Min(o.Min, p); o.Max = Vector3.Max(o.Max, p);
            }
            var size = o.Size;
            o.Ok = size[LongAxis(size)] > 1e-4f && CrossDia(size, LongAxis(size)) > 1e-5f;
            return o;
        }

        private static readonly Dictionary<IntPtr, Vector3> noseDir = new();

        /// <summary>Which way a lone vanilla projectile points along the shell's axis: its narrower end is the nose.</summary>
        private static int NoseSign(AmmoRackModel.ShellModel shell, MeshFilter f, int axis)
        {
            var mesh = f.sharedMesh;
            if (!noseDir.TryGetValue(mesh.Pointer, out var dir))
            {
                dir = Vector3.zero;
                try
                {
                    if (mesh.isReadable)
                    {
                        var b = mesh.bounds;
                        int ax = LongAxis(b.size);
                        var verts = mesh.vertices;
                        float lo = b.min[ax], hi = b.max[ax], band = (hi - lo) * 0.15f, rLo = 0f, rHi = 0f;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            Vector3 v = verts[i] - b.center;
                            float along = verts[i][ax];
                            v[ax] = 0f;
                            if (along <= lo + band) rLo = Math.Max(rLo, v.magnitude);
                            if (along >= hi - band) rHi = Math.Max(rHi, v.magnitude);
                        }
                        dir = AxisVec(ax) * (rHi < rLo ? 1f : -1f);
                    }
                }
                catch { }
                noseDir[mesh.Pointer] = dir;
            }
            if (dir == Vector3.zero) return 1;
            Vector3 inShell = shell.transform.InverseTransformDirection(f.transform.TransformDirection(dir));
            return inShell[axis] >= 0f ? 1 : -1;
        }

        // ------------------------------------------------------------------ shared

        private static Vector3 AxisVec(int axis) => axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;

        /// <summary>The round's extent in the shell's own space, from the vanilla projectile and propellant meshes.</summary>
        private static bool Fit(AmmoRackModel.ShellModel shell, out Vector3 centre, out int axis, out float length, out float dia, out int noseSign)
        {
            centre = default; axis = 2; length = 0; dia = 0; noseSign = 1;
            var pb = Bounds(shell, shell.ProjectileMeshFilter);
            var cb = Bounds(shell, shell.PropellantMeshFilter);
            if (!pb.Ok && !cb.Ok) return false;
            Vector3 min = pb.Ok && cb.Ok ? Vector3.Min(pb.Min, cb.Min) : pb.Ok ? pb.Min : cb.Min;
            Vector3 max = pb.Ok && cb.Ok ? Vector3.Max(pb.Max, cb.Max) : pb.Ok ? pb.Max : cb.Max;
            Vector3 size = max - min;
            axis = LongAxis(size);
            length = size[axis];
            dia = Math.Min(size[(axis + 1) % 3], size[(axis + 2) % 3]);
            centre = (min + max) * 0.5f;
            if (pb.Ok) noseSign = pb.Centre[axis] >= centre[axis] ? 1 : -1;
            return length > 1e-4f && dia > 1e-5f;
        }

        /// <summary>
        /// The way a round's nose points, in world space, from the same measurement the models are fitted by (the
        /// vanilla pieces' meshes: projectile ahead of the case). Zero when it cannot be told.
        /// </summary>
        internal static Vector3 NoseWorld(AmmoRackModel.ShellModel shell)
        {
            try
            {
                if (shell == null) return Vector3.zero;
                var pb = Bounds(shell, shell.ProjectileMeshFilter);
                var cb = Bounds(shell, shell.PropellantMeshFilter);
                if (!pb.Ok || !cb.Ok) return Vector3.zero;
                int axis = LongAxis(Vector3.Max(pb.Max, cb.Max) - Vector3.Min(pb.Min, cb.Min));
                float d = pb.Centre[axis] - cb.Centre[axis];
                if (Math.Abs(d) < 1e-4f) return Vector3.zero;
                return shell.transform.TransformDirection(AxisVec(axis) * (d >= 0f ? 1f : -1f));
            }
            catch { return Vector3.zero; }
        }

        private static void Hide(MeshFilter f)
        {
            if (f == null) return;
            var r = f.GetComponent<Renderer>();
            if (r != null) r.forceRenderingOff = true;
        }

        /// <summary>Follow the game: a model shows while the vanilla piece it replaces would.</summary>
        private static void Sync(Entry e)
        {
            // A mixed rack in battle: each type shows as many of its rounds as it still holds, in rack order.
            Dictionary<IntPtr, bool> mixShown = null;
            if (e.Mixed)
            {
                try { e.Behaviour ??= RackOf(e)?.behaviour; } catch { }
                var live = RackMix.Of(e.Behaviour);
                if (live != null)
                {
                    mixShown = new();
                    var used = new int[live.Counts.Length];
                    foreach (var r in e.Rounds)
                    {
                        if (r.Type < 0 || r.Shell == null || mixShown.ContainsKey(r.Shell.Pointer)) continue;
                        bool on = r.Type < used.Length && used[r.Type] < live.Counts[r.Type];
                        if (on) used[r.Type]++;
                        mixShown[r.Shell.Pointer] = on;
                    }
                }
            }
            foreach (var round in e.Rounds)
            {
                var art = round.Art;
                var shell = round.Shell;
                if (art == null || art.WasCollected || shell == null || shell.WasCollected) continue;
                bool shown = false;
                Renderer source = null;
                foreach (var f in round.Filter != null ? new[] { round.Filter } : new[] { shell.ProjectileMeshFilter, shell.PropellantMeshFilter })
                {
                    if (f == null) continue;
                    var r = f.GetComponent<Renderer>();
                    if (r == null) continue;
                    source ??= r;
                    if (r.enabled && r.gameObject.activeInHierarchy) { shown = true; r.forceRenderingOff = true; source = r; }
                }
                if (mixShown != null && mixShown.TryGetValue(shell.Pointer, out bool on)) shown = on;
                if (art.activeSelf != shown) art.SetActive(shown);
                // Hover and selection put the vanilla pieces on the highlight layer and back: the model follows them
                // (taking the layer only when built left a model built during a highlight highlighted for good).
                if (source != null)
                {
                    int layer = source.gameObject.layer;
                    if (art.layer != layer) art.layer = layer;
                    var ar = round.Renderer ??= art.GetComponent<MeshRenderer>();
                    if (ar != null)
                    {
                        uint mask = source.renderingLayerMask;
                        if (ar.renderingLayerMask != mask) ar.renderingLayerMask = mask;
                    }
                }
            }
        }

        private static void Clear(Entry e)
        {
            foreach (var round in e.Rounds)
            {
                try { if (round.Art != null && !round.Art.WasCollected) UnityEngine.Object.Destroy(round.Art); } catch { }
                // The vanilla piece draws again until a new model takes its place.
                foreach (var f in round.Filter != null ? new[] { round.Filter } : new[] { round.Shell?.ProjectileMeshFilter, round.Shell?.PropellantMeshFilter })
                    try { var r = f?.GetComponent<Renderer>(); if (r != null) r.forceRenderingOff = false; } catch { }
            }
            e.Rounds.Clear();
            // Stray children from an earlier fit.
            var models = e.Model.models;
            if (models == null) return;
            for (int i = 0; i < models.Count; i++)
            {
                var t = models[i]?.transform;
                if (t == null) continue;
                for (int c = t.childCount - 1; c >= 0; c--)
                {
                    var ch = t.GetChild(c);
                    if (ch != null && ch.name == ArtName) UnityEngine.Object.Destroy(ch.gameObject);
                }
            }
        }
    }
    /// <summary>Hover and selection highlight on a rack: its models take the highlight (and lose it) with the vanilla pieces.</summary>
    [HarmonyLib.HarmonyPatch(typeof(AmmoRackModel), nameof(AmmoRackModel.SetHighlight))]
    internal static class RackHighlightPatch
    {
        private static void Postfix(AmmoRackModel __instance) => RackArt.Highlighted(__instance);
    }
}