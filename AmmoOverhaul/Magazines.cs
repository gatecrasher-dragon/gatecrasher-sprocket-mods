using System;
using System.Collections.Generic;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    internal enum MagazineStyle
    {
        Box = 0,
        Tray = 1,
        Drum = 2,
        /// <summary>Ammo box: rounds lie across the box (x), folded in layers; a belt leaves its front (+z) to the gun (AmmoBelts).</summary>
        Belt = 3,
    }

    /// <summary>
    /// The autocannon Magazine part: a copy of the vanilla ammo rack (own GUID, RackKind.Magazine), so the
    /// designer's cannon link, ammo type, saving, damage model and battle storage all work as for a rack.
    /// What changes:
    ///  - its size is locked to the round (box and tray: the round-length axis; drum: that axis, and the
    ///    other two kept equal) and snapped to whole rounds, during AmmoRack.SyncWithShellSlotBlueprint,
    ///    before vanilla reads the size;
    ///  - capacity, mass and the drawn model come from the approved clay models (box: 1-2 staggered columns
    ///    set by thickness, rows by height; shell tray: one row; drum: rings of rounds), bent along the
    ///    round's taper for necked cases (box and tray);
    ///  - vanilla's grid of shell visuals is regenerated as one row of N and each round moved to its slot.
    ///    Rounds fire highest index first, and the game hides visuals from the highest index down, so the
    ///    round at the feed is given the highest index.
    ///
    /// Model frame (the rack model's transform): x across, y up from the bottom of the box, z along the
    /// round, centred. Magazine frame (as in the clay tool): x across, s down the stack from the feed, z along
    /// the round with the rim at 0 and the nose forward.
    /// </summary>
    internal static class Magazines
    {
        public static readonly string[] StyleLabels = { "Box", "Shell tray", "Drum", "Ammo box" };

        // Clay model reference round: 42 mm wide, 290 mm long. Detail sizes scale with the round.
        private const float ClayDia = 0.042f, ClayLen = 0.29f;
        private const float BottomAngleDeg = 12f;
        private const float BendSegmentDeg = 2f;
        /// <summary>Shoulder diameter over base diameter of a necked case body (the taper that bends the stack).</summary>
        private const float ShoulderOverBase = 0.90f;

        internal static MagazineStyle StyleOf(ShellSlotBlueprint slot) => (MagazineStyle)Math.Clamp(RodData.Magazine(slot), 0, 3);

        internal static bool IsMagazine(AmmoRack rack) => RackKinds.Of(rack) == RackKind.Magazine;

        /// <summary>Everything about one magazine's shape. Lengths in metres.</summary>
        internal sealed class Layout
        {
            public MagazineStyle Style;
            public bool Curved;
            public int Columns = 1, Rows, Capacity;
            public float RoundDia, RoundLen, Pitch, R0, SA, SB, K, KL;
            /// <summary>Outer size of the module (x, y, z) the rack box is snapped to.</summary>
            public Vector3 Size;
            /// <summary>Per round, in firing order (first fired first): stack position s and across offset x, or drum ring position.</summary>
            public readonly List<(float x, float s)> Slots = new();
            public float BodyMassKg;
            /// <summary>Length of the case body from the rear: a necked case narrows past it. The whole round for a straight case.</summary>
            public float BodyLen;

            public string Key => $"{Style}:{(Curved ? 1 : 0)}:{Columns}:{Rows}:{Capacity}:{RoundDia:0.0000}:{RoundLen:0.0000}:{Size.x:0.0000}:{Size.y:0.0000}:{Size.z:0.0000}";

            public override string ToString() =>
                $"{StyleLabels[(int)Style]}{(Curved ? " (curved)" : "")}: {Capacity} rounds" +
                (Style == MagazineStyle.Box ? $" ({Columns} column(s) x {Rows})" : "") +
                $", round {RoundDia * 1000f:0.#} x {RoundLen * 1000f:0} mm, module {Size.x * 1000f:0} x {Size.y * 1000f:0} x {Size.z * 1000f:0} mm, body {BodyMassKg:0.##} kg";
        }

        private const float SheetSteelDensity = 7850f;
        /// <summary>No magazine holds fewer rounds than this.</summary>
        internal const int MinRounds = 2;
        /// <summary>The module size is stored in whole millimetres: a size snapped to n rounds can read back just under n.</summary>
        private const float SnapSlack = 0.0007f;

        // ------------------------------------------------------------------ layout

        /// <summary>
        /// The magazine for a round of this width and length, sized from the wanted module size (metres).
        /// Thickness picks the columns, height the rows (box, tray) or the drum diameter.
        /// </summary>
        internal static Layout Compute(MagazineStyle style, bool necked, float roundDia, float roundLen, float caseMm, float calibreMm, Vector3 wanted)
        {
            var l = new Layout { Style = style, RoundDia = Math.Max(0.005f, roundDia), RoundLen = Math.Max(0.01f, roundLen) };
            float rd = l.RoundDia, k = rd / ClayDia, kl = l.RoundLen / ClayLen;
            l.K = k; l.KL = kl;
            float T = 0.003f * Math.Clamp(k, 0.5f, 1.5f);
            l.Curved = false; // curved magazines are dropped: a necked round stacks straight like any other
            l.BodyLen = necked ? Math.Min(l.RoundLen, NeckedCase.Lengths(calibreMm, caseMm).body / 1000f) : l.RoundLen;
            float wedge = 0f;
            if (l.Curved)
            {
                float body = NeckedCase.Lengths(calibreMm, caseMm).body / 1000f;
                wedge = rd * (1f - ShoulderOverBase) / Math.Max(0.005f, body);
            }

            switch (style)
            {
                case MagazineStyle.Box:
                {
                    float clear = 0.002f * k;
                    float twoColWidth = 2f * (rd / 2f + rd * MathF.Sqrt(3f) / 4f + clear + T);
                    float oneColWidth = 2f * (rd / 2f + clear + T);
                    l.Columns = wanted.x >= 0.5f * (oneColWidth + twoColWidth) ? 2 : 1;
                    float zLen = l.RoundLen + 2f * (0.004f * k + T);
                    float fixedH = TopAbove(k, T) + 0.004f * k + (l.Columns - 1) * rd / 2f + BottomDepthFront(k, zLen) + 0.008f * k;
                    l.Rows = Math.Max(l.Columns == 2 ? 1 : MinRounds, (int)MathF.Round((wanted.y - fixedH) / rd)); // the nearest whole round to the size asked for
                    l.Capacity = l.Rows * l.Columns;
                    l.Pitch = rd;
                    l.SA = rd + 0.006f * k;
                    l.SB = l.Rows * rd + (l.Columns - 1) * rd / 2f + 0.004f * k;
                    l.Size = new Vector3(l.Columns == 2 ? twoColWidth : oneColWidth, fixedH + l.Rows * rd, zLen);
                    float colOff = l.Columns == 2 ? rd * MathF.Sqrt(3f) / 4f : 0f;
                    var order = new List<(float x, float s)>();
                    for (int c = 0; c < l.Columns; c++)
                        for (int r = 0; r < l.Rows; r++)
                            order.Add((l.Columns == 2 ? (c == 0 ? colOff : -colOff) : 0f, rd / 2f + r * rd + c * rd / 2f));
                    order.Sort((a, b) => a.s.CompareTo(b.s)); // from the feed lips down; columns alternate
                    l.Slots.AddRange(order);
                    // Sheet: two sides, front and back walls over the height, plus lips and floor plate.
                    float area = 2f * l.Size.y * zLen + 2f * l.Size.y * l.Size.x + 2f * l.Size.x * zLen;
                    l.BodyMassKg = area * T * SheetSteelDensity * BodyMassFactor;
                    break;
                }
                case MagazineStyle.Tray:
                {
                    float pitch = rd + 0.002f * k;
                    float ends = 2f * (0.006f + 0.003f) * k;
                    l.Rows = Math.Max(MinRounds, (int)MathF.Round((wanted.y - ends - rd) / pitch) + 1);
                    l.Capacity = l.Rows;
                    l.Pitch = pitch;
                    l.SA = 0f;
                    l.SB = (l.Rows - 1) * pitch + rd;
                    float bx = rd / 2f + 0.006f * k;
                    l.Size = new Vector3(2f * bx, l.SB + ends, l.RoundLen + 0.008f * k);
                    for (int i = 0; i < l.Rows; i++) l.Slots.Add((0f, rd / 2f + i * pitch));
                    l.BodyMassKg = 0f; // a tray is massless: only its rounds weigh
                    break;
                }
                case MagazineStyle.Belt:
                {
                    // Rounds across the box (x), side by side along z at the belt's pitch, in layers up the height.
                    float pitch = AmmoOverhaul.Belts.BeltPath.Pitch(rd), wall = T + 0.003f * k;
                    l.Columns = Math.Max(1, (int)MathF.Round((wanted.z - 2f * wall) / pitch));
                    float fixedH = TopAbove(k, T) + T + 0.002f * k;
                    l.Rows = Math.Max(1, (int)MathF.Round((wanted.y - fixedH) / rd));
                    if (l.Rows * l.Columns < MinRounds) l.Columns = MinRounds;
                    l.Capacity = l.Rows * l.Columns;
                    l.Pitch = pitch;
                    l.Size = new Vector3(l.RoundLen + 2f * (0.004f * k + T), fixedH + l.Rows * rd, l.Columns * pitch + 2f * wall);
                    // From the top layer down; each layer runs back the other way, as a folded belt lies. Slot x: place along z.
                    for (int r = 0; r < l.Rows; r++)
                        for (int c = 0; c < l.Columns; c++)
                        {
                            int col = r % 2 == 0 ? l.Columns - 1 - c : c; // the top layer ends at the front, where the belt leaves
                            l.Slots.Add(((col - (l.Columns - 1) / 2f) * pitch, rd / 2f + r * rd));
                        }
                    float area = 2f * l.Size.y * l.Size.z + 2f * l.Size.y * l.Size.x + 2f * l.Size.x * l.Size.z;
                    l.BodyMassKg = area * T * SheetSteelDensity * 1.3f;
                    break;
                }
                default:
                {
                    float t = 0.006f * Math.Clamp(k, 0.5f, 1.5f);
                    float zLen = l.RoundLen + 2f * (0.008f * k + t);
                    float d = Math.Max(wanted.x, wanted.y);
                    float minD = 2f * (1.19f * rd + rd + 0.004f * k + 0.010f * k + 0.001f);
                    d = Math.Max(d, minD);
                    float R = d / 2f - 0.010f * k;
                    float hub = 1.19f * rd;
                    var rings = new List<(float r, int n)>();
                    for (float r = hub + rd / 2f; r + rd / 2f <= R - 0.004f * k; r += rd * 0.95f)
                        rings.Add((r, Math.Max(1, (int)MathF.Floor(MathF.Tau * r / rd))));
                    rings.Reverse(); // outer ring first
                    foreach (var (r, n) in rings)
                        for (int i = 0; i < n; i++)
                        {
                            float a = MathF.PI / 2f - i * MathF.Tau / n; // from the top, round the ring
                            l.Slots.Add((r * MathF.Cos(a), r * MathF.Sin(a)));
                        }
                    l.Capacity = l.Slots.Count;
                    l.Rows = rings.Count;
                    l.Size = new Vector3(d, d, zLen);
                    l.R0 = R;
                    float area = 2f * MathF.PI * (R + 0.01f * k) * (R + 0.01f * k) + MathF.Tau * R * zLen;
                    l.BodyMassKg = area * t * SheetSteelDensity * BodyMassFactor;
                    break;
                }
            }
            if (l.Curved && wedge > 1e-5f) l.R0 = l.Pitch / wedge;
            else if (style != MagazineStyle.Drum) l.Curved = false;
            return l;
        }

        private static float TopAbove(float k, float T) => T + 0.002f * k;
        private static float BottomDepthFront(float k, float zLen) => 0.020f * k + MathF.Tan(BottomAngleDeg * MathF.PI / 180f) * zLen;

        // ------------------------------------------------------------------ size lock (SyncWithShellSlotBlueprint postfix)

        private static readonly Dictionary<IntPtr, Layout> layouts = new();
        private static readonly Dictionary<IntPtr, (ushort w, ushort h)> lastDrum = new();
        /// <summary>Box and tray: the snapped module size last set per blueprint, and the part of a resize not yet used (mm).</summary>
        private static readonly Dictionary<IntPtr, (ushort w, ushort h, float rx, float ry)> lastSize = new();

        internal static Layout LayoutOf(AmmoRack rack)
        {
            try { return rack != null && layouts.TryGetValue(rack.Pointer, out var l) ? l : null; } catch { return null; }
        }

        /// <summary>
        /// Called with the rack blueprint's round size already set (complete round, case body width for a
        /// necked case). Snaps the blueprint's module size to the magazine before vanilla sizes the rack.
        /// </summary>
        internal static void LockSize(AmmoRack rack, AmmoRackBlueprint bp, ShellSlotBlueprint slot)
        {
            try
            {
                var style = StyleOf(slot);
                bool necked = NeckedCase.IsNecked(slot);
                float rd = bp.ShellDiameter / 1000f, rl = bp.ShellLength / 1000f;
                var wanted = new Vector3(bp.Width / 1000f, bp.Height / 1000f, bp.Length / 1000f);
                if (style == MagazineStyle.Drum)
                {
                    // The two round axes move together: follow whichever the player changed.
                    ushort w = bp.Width, h = bp.Height;
                    float d = Math.Max(w, h);
                    if (lastDrum.TryGetValue(bp.Pointer, out var last))
                        d = w != last.w && h == last.h ? w : h != last.h && w == last.w ? h : Math.Max(w, h);
                    wanted.x = wanted.y = d / 1000f;
                }
                // A drag changes the size a little at a time, from the snapped size: what it has added so far is kept
                // until it makes a whole round (or column), or the magazine would snap back before it could grow.
                (ushort w, ushort h, float rx, float ry) was = default;
                bool tracked = style != MagazineStyle.Drum && lastSize.TryGetValue(bp.Pointer, out was);
                if (tracked)
                {
                    if (bp.Width != was.w || bp.Height != was.h) Plugin.Logger.LogInfo($"Magazine resize: game set {bp.Width} x {bp.Height} mm (was snapped to {was.w} x {was.h}).");
                }
                var l = Compute(style, necked, rd, rl, slot.PropellantLength, slot.Diameter, wanted);
                ushort Mm(float m) => (ushort)Math.Clamp((int)MathF.Round(m * 1000f), 1, ushort.MaxValue);
                bp.Width = Mm(l.Size.x);
                bp.Height = Mm(l.Size.y);
                bp.Length = Mm(l.Size.z);
                if (style == MagazineStyle.Drum) lastDrum[bp.Pointer] = (bp.Width, bp.Height);
                else
                {
                    if (!tracked || bp.Width != was.w || bp.Height != was.h) Plugin.Logger.LogInfo($"Magazine resize: snapped to {bp.Width} x {bp.Height} mm, {l.Capacity} rounds.");
                    lastSize[bp.Pointer] = (bp.Width, bp.Height, 0f, 0f);
                }
                layouts[rack.Pointer] = l;
            }
            catch (Exception e) { Plugin.Verb($"Magazine size lock failed: {e.Message}"); }
        }

        // ------------------------------------------------------------------ capacity, mass, model (AmmoRack.Build postfix)

        /// <summary>Last magazine shape per vehicle and shell size: spare racks are rebuilt when it changes.</summary>
        private static readonly Dictionary<(IntPtr root, int size), string> lastShape = new();

        /// <summary>
        /// A box or drum magazine's body weighs this many times its bare sheet steel (follower, spring, lips,
        /// fittings): a heavier magazine takes the loader longer to change.
        /// </summary>
        internal const float BodyMassFactor = 3f;

        internal static void AfterBuild(AmmoRack rack, ShellSlotBlueprint slot, float perRoundKg)
        {
            var l = LayoutOf(rack);
            if (l == null) return;
            try
            {
                rack.capacity = l.Capacity;
                rack.SetMass(l.Capacity * perRoundKg + l.BodyMassKg, Sprocket.Vehicles.MassType.Ammunition);
            }
            catch (Exception e) { Plugin.Verb($"Magazine capacity update failed: {e.Message}"); }
            try { ApplyModel(rack, l, new List<Vector3> { Vector3.zero }); }
            catch (Exception e) { Plugin.Logger.LogError($"Magazine model failed: {e}"); }
            Plugin.Verb($"Magazine: {l}, {l.Capacity} x {perRoundKg:0.###} kg rounds.");

            // Spare racks of this shell size carry copies of this magazine: rebuild them when its shape changes.
            try
            {
                var root = rack.VehicleRoot;
                if (root == null || RackLod.InBattle(rack)) return;
                // Every time, not only when the shape is new: a rack built before its magazine existed (the order a
                // saved vehicle loads in) holds loose rounds until it is rebuilt.
                int n = 0;
                foreach (var other in root.GetComponentsInChildren<AmmoRack>(true))
                {
                    if (other == null || other.Pointer == rack.Pointer || other.ShellSizeBlueprintID != rack.ShellSizeBlueprintID) continue;
                    if (RackKinds.Of(other) != RackKind.Vanilla) continue;
                    if (MagazineSpares.UsedKey(other) == l.Key) continue;
                    other.RequestRebuild();
                    n++;
                }
                if (n > 0) Plugin.Verb($"Magazine shape changed: {n} spare rack(s) rebuilt.");
            }
            catch (Exception e) { Plugin.Verb($"Spare rack refresh failed: {e.Message}"); }
        }

        /// <summary>
        /// The layout of a magazine rack: the one its last build made, or computed again from its saved
        /// (already snapped) size when it has not been built yet.
        /// </summary>
        internal static Layout LayoutFor(AmmoRack magazine, ShellSlotBlueprint slot)
        {
            var l = LayoutOf(magazine);
            if (l != null || magazine == null || slot == null) return l;
            try
            {
                var bp = magazine.Blueprint;
                if (bp == null) return null;
                int ammo = AmmoCapacity.AmmoTypeOf(bp, slot);
                float projectile = RackArt.ProjectileLengthM(ammo, slot, RackKind.Magazine);
                float rl = projectile + slot.PropellantLength / 1000f;
                float rd = (NeckedCase.IsNecked(slot) ? NeckedCase.RackWidthMm(slot) : slot.Diameter) / 1000f;
                return Compute(StyleOf(slot), NeckedCase.IsNecked(slot), rd, rl, slot.PropellantLength, slot.Diameter,
                    new Vector3(bp.Width / 1000f, bp.Height / 1000f, bp.Length / 1000f));
            }
            catch { return null; }
        }

        private static readonly HashSet<string> frameLogged = new();
        /// <summary>Rest rotation and z of each shell array's elements as the game generates them, by the array's pointer.</summary>
        private static readonly Dictionary<IntPtr, (Quaternion rot, float z)> restPoses = new();
        internal const string BodyName = "AmmoOverhaul magazine";
        /// <summary>Which way each shell array's rounds point along the magazine's z (+1 or -1), by the array's pointer.</summary>
        private static readonly Dictionary<IntPtr, int> noseOf = new();

        /// <summary>
        /// An array's rest pose, taken from element 0 once, when its elements are fresh. ApplyModel moves and turns
        /// element 0 itself, so reading it again later would take the result of the last call as the rest pose.
        /// </summary>
        private static (Quaternion rot, float z) Rest(Il2CppSystem.Object array, Transform first, bool fresh)
        {
            IntPtr id = array.Pointer;
            if (fresh || !restPoses.TryGetValue(id, out var rest))
                restPoses[id] = rest = (first.localRotation, first.localPosition.z);
            return rest;
        }

        /// <summary>
        /// Draws one magazine per offset (model frame): the rack's shell visuals regenerated as copies x capacity
        /// rounds, each moved to its slot, and one body object per copy. Copy c holds rounds c x capacity onward,
        /// so the game hides the last copy's rounds first.
        /// </summary>
        internal static void ApplyModel(AmmoRack rack, Layout l, List<Vector3> offsets)
        {
            var model = rack.GetComponent<AmmoRackModel>() ?? rack.GetComponentInChildren<AmmoRackModel>(true);
            var array = model?.shellVisualizations;
            var root = array?.Root;
            if (model == null || array == null || root == null) return;
            var parent = root.parent;
            int copies = offsets.Count, total = copies * l.Capacity;

            bool generated = false;
            if (array.ElementCount != new Vector3Int(total, 1, 1) || array.GeneratedElementCount != total)
            {
                array.elementCount = new Vector3Int(Math.Max(1, total), 1, 1);
                array.Generate();
                generated = true;
                try { model.ApplyRenderers(model.targetLOD, model.propellantLength, model.projectileLength); } catch { }
            }
            var layout = array.layout;
            int n = layout != null ? Math.Min(layout.Length, total) : 0;

            // Which way the rounds point: the projectile sits at the nose end.
            int nose = 1;
            float pivotZ = 0f;
            try
            {
                var models = model.models;
                if (models != null && models.Count > 0 && models[0] != null)
                {
                    // Measured the way the round models are fitted (RackArt), in the magazine's own frame, and kept
                    // per array: a measurement that cannot be made (pieces not built yet) must not flip the magazine.
                    Vector3 w = RackArt.NoseWorld(models[0]);
                    float z = w == Vector3.zero || parent == null ? 0f : parent.InverseTransformDirection(w).z;
                    bool known = noseOf.TryGetValue(array.Pointer, out int kept);
                    if (Math.Abs(z) > 0.3f)
                    {
                        nose = z > 0f ? 1 : -1;
                        if (known && !generated) nose = kept; // tilted or moved since: the first clear reading of fresh rounds stands.LogInfo($"Magazine rounds: nose {nose} (was {(known ? kept.ToString() : "unknown")}), z {z:0.00}, rack '{rack.name}'.");
                        noseOf[array.Pointer] = nose;
                    }
                    else if (known) nose = kept;
                }
                if (n > 0 && layout[0] != null) pivotZ = Rest(array, layout[0], generated).z + root.localPosition.z;
            }
            catch { }

            string fk = $"{rack.name}:{l.Key}:{copies}";
            if (frameLogged.Add(fk))
                Plugin.Verb($"Magazine frame: root local {root.localPosition} scale {root.localScale}, parent lossy {parent?.lossyScale}, " +
                            $"element 0 {(n > 0 ? layout[0].localPosition.ToString() : "-")} scale {(n > 0 ? layout[0].localScale.ToString() : "-")}, nose {nose}, pivot z {pivotZ:0.###}, copies {copies}.");

            // Rounds. A round's element pivot is its -z end: the rim when the nose points +z, else the nose.
            Vector3 rootPos = root.localPosition;
            // The rounds' rest rotation is read once per array, from freshly generated elements. Reading it on every
            // call took the tilt this method had given round 0 (a curved stack tilts every round) as the rest
            // rotation and tilted it again, so a curved magazine's rounds turned further on each redraw.
            var baseRot = Quaternion.identity;
            if (n > 0 && layout[0] != null)
            {

                baseRot = Rest(array, layout[0], generated).rot;

            }
            var frame = FrameFor(l);
            for (int i = 0; i < n; i++)
            {
                var e = layout[i];
                if (e == null) continue;
                int c = i / l.Capacity, j = i % l.Capacity;
                var (x, s) = l.Slots[l.Capacity - 1 - j]; // highest index fires first
                Vector3 p;
                float phi;
                // Every round sits with its rear on the magazine's rear plane, where an AP round's rear is, however
                // long the round: with the nose at the pivot, the pivot goes the round's own length ahead of it.
                float len = Math.Abs(e.localScale.z);
                if (len < 0.2f * l.RoundLen || len > 3f * l.RoundLen) len = l.RoundLen;
                if (l.Style == MagazineStyle.Belt)
                {
                    float yTop = l.Size.y - TopAbove(l.K, 0.003f * Math.Clamp(l.K, 0.5f, 1.5f));
                    // Nose toward +x; the element's pivot is its -z end (the rim when its nose is its +z end).
                    p = new Vector3(-l.RoundLen / 2f + (nose > 0 ? 0f : len), yTop - s, x);
                    phi = 0f;
                }
                else if (l.Style == MagazineStyle.Drum)
                {
                    p = new Vector3(x, l.Size.y / 2f + s, nose > 0 ? -l.RoundLen / 2f : l.RoundLen / 2f - len);
                    phi = 0f;
                }
                else
                {
                    float zPivot = nose > 0 ? 0f : len; // rim at z = 0, nose forward
                    Vector3 m = frame.Place(new Vector3(x, 0f, zPivot), s, out phi);
                    p = ToModel(l, m, nose);
                }
                e.localPosition = p + offsets[c] - rootPos;
                e.localRotation = l.Style == MagazineStyle.Belt ? Quaternion.AngleAxis(90f * nose, Vector3.up) * baseRot : Quaternion.AngleAxis(-phi * Mathf.Rad2Deg * nose, Vector3.right) * baseRot;
            }
            try { array.SetVisualizationCount(Math.Min(total, Math.Max(0, (int)model.DisplayCap == 0 ? total : model.DisplayCap))); } catch { }
            RackLod.ApplyClosed(rack, model);
            try { if (l.Style == MagazineStyle.Belt && copies == 1 && RackKinds.Of(rack) == RackKind.Magazine) AmmoBelts.Register(rack, l, nose, baseRot, parent != null ? parent : model.transform, model); else AmmoBelts.Remove(rack); } catch (Exception ex) { Plugin.Verb($"Belt setup failed: {ex.Message}"); }

            // Bodies: one object per copy, sharing the mesh, in the vehicle's structure material.
            var materials = MagazineArt.MaterialsFor(l.Style);
            var mesh = BodyMesh(l, nose);
            var host = parent != null ? parent : model.transform;
            for (int c = 0; ; c++)
            {
                Transform body = host.Find(c == 0 ? BodyName : $"{BodyName} {c}");
                if (c >= copies)
                {
                    if (body == null) break;
                    UnityEngine.Object.Destroy(body.gameObject);
                    continue;
                }
                if (body == null)
                {
                    var go = new GameObject(c == 0 ? BodyName : $"{BodyName} {c}") { hideFlags = HideFlags.DontSave };
                    go.transform.SetParent(host, false);
                    go.layer = model.gameObject.layer;
                    go.AddComponent<MeshFilter>();
                    var r = go.AddComponent<MeshRenderer>();
                    try { if (RackAssets.Ready) r.renderingLayerMask = RackAssets.RenderingLayerMask; } catch { }
                    body = go.transform;
                }
                body.localPosition = offsets[c];
                body.localRotation = Quaternion.identity;
                body.localScale = Vector3.one;
                var filter = body.GetComponent<MeshFilter>();
                if (filter != null) filter.sharedMesh = mesh;
                var renderer = body.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    if (materials != null)
                    {
                        Material current = null;
                        try { current = renderer.sharedMaterial; } catch { }
                        if (current == null || current.Pointer != materials[0].Pointer)
                            renderer.sharedMaterials = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(materials);
                    }
                    renderer.enabled = mesh != null;
                }
                if (!body.gameObject.activeSelf) body.gameObject.SetActive(true);
            }
        }

        /// <summary>Removes magazine bodies from a rack that no longer carries magazines.</summary>
        internal static void RemoveBodies(AmmoRack rack)
        {
            try
            {
                var model = rack.GetComponent<AmmoRackModel>() ?? rack.GetComponentInChildren<AmmoRackModel>(true);
                var root = model?.shellVisualizations?.Root;
                var host = root?.parent ?? model?.transform;
                if (host == null) return;
                for (int c = 0; c < 4096; c++)
                {
                    var body = host.Find(c == 0 ? BodyName : $"{BodyName} {c}");
                    if (body == null) break;
                    UnityEngine.Object.Destroy(body.gameObject);
                }
            }
            catch { }
        }

        /// <summary>Shows the first <paramref name="count"/> magazine bodies of a rack, hides the rest.</summary>
        internal static void ShowBodies(AmmoRack rack, AmmoRackModel model, int count)
        {
            var root = model?.shellVisualizations?.Root;
            var host = root?.parent ?? model?.transform;
            if (host == null) return;
            for (int c = 0; c < 4096; c++)
            {
                var body = host.Find(c == 0 ? BodyName : $"{BodyName} {c}");
                if (body == null) break;
                bool on = c < count;
                if (body.gameObject.activeSelf != on) body.gameObject.SetActive(on);
            }
        }
        /// <summary>Magazine frame (x, -y, z with rim at z = 0) to the model frame (y up from the bottom, z centred).</summary>
        private static Vector3 ToModel(Layout l, Vector3 m, int nose)
        {
            float yTop = l.Style == MagazineStyle.Tray ? l.Size.y - 0.009f * l.K : l.Size.y - TopAbove(l.K, 0.003f * Math.Clamp(l.K, 0.5f, 1.5f));
            float z = m.z - l.RoundLen / 2f; // rounds centred along the module
            return new Vector3(m.x, yTop + m.y, nose * z);
        }

        // ------------------------------------------------------------------ the bend (as in the clay tool)

        internal sealed class Frame
        {
            public readonly bool Curved; public readonly float R0, SA, SB;
            public Frame(bool curved, float r0, float sA, float sB) { Curved = curved && r0 > 0f; R0 = r0; SA = sA; SB = sB; }

            private void At(float s, out Vector3 o, out float c, out float sn, out float phi)
            {
                if (!Curved || s <= SA) { o = new Vector3(0, -s, 0); c = 1f; sn = 0f; phi = 0f; return; }
                phi = (MathF.Min(s, SB) - SA) / R0; c = MathF.Cos(phi); sn = MathF.Sin(phi);
                o = new Vector3(0, -SA - R0 * sn, R0 * (1f - c));
                if (s > SB) o += new Vector3(0, -(s - SB) * c, (s - SB) * sn);
            }

            private static Vector3 Rot(Vector3 v, float c, float sn) => new(v.x, v.y * c + v.z * sn, -v.y * sn + v.z * c);

            public Vector3 Map(float x, float s, float z) { At(s, out var o, out var c, out var sn, out _); return o + Rot(new Vector3(x, 0, z), c, sn); }

            public Vector3 Place(Vector3 p, float s, out float phi) { At(s, out var o, out var c, out var sn, out phi); return o + Rot(p, c, sn); }
        }

        private static Frame FrameFor(Layout l) => new(l.Curved, l.R0, l.SA, l.SB);

        // ------------------------------------------------------------------ body mesh

        private static readonly Dictionary<string, Mesh> meshes = new();

        private static Mesh BodyMesh(Layout l, int nose)
        {
            string key = l.Key + ":" + nose;
            if (meshes.TryGetValue(key, out var cached) && cached != null) return cached;
            var g = new Gen(l);
            switch (l.Style)
            {
                case MagazineStyle.Box: g.Box(); break;
                case MagazineStyle.Tray: g.Tray(); break;
                case MagazineStyle.Belt: g.AmmoBox(); break;
                default: g.Drum(); break;
            }
            // Magazine frame to model frame; the drum is already built in model axes around its centre.
            var verts = new List<Vector3>(g.V.Count);
            foreach (var v in g.V)
            {
                if (l.Style == MagazineStyle.Belt) verts.Add(v);
                else if (l.Style == MagazineStyle.Drum)
                    verts.Add(new Vector3(v.x, v.y + l.Size.y / 2f, nose * (v.z - (l.RoundLen / 2f))));
                else
                    verts.Add(ToModel(l, v, nose));
            }
            var mesh = BuildMesh(verts, g.T, Math.Clamp(l.K, 0.5f, 1.6f), out int strips, l.Style == MagazineStyle.Drum ? DrumSmoothDeg : l.Style == MagazineStyle.Belt ? 30f : 0f);
            mesh.name = "AmmoOverhaul magazine " + key;
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (meshes.Count > 64) meshes.Clear();
            meshes[key] = mesh;
            Plugin.Verb($"Magazine mesh {key}: {g.T.Count / 3} faces, {strips} corner wear strips.");
            return mesh;
        }

        /// <summary>
        /// Flat-shaded, both faces of every triangle (so winding and back faces never hide a wall), with
        /// box-projected UVs for the tiling surface maps. Submesh 1 is the corner wear: a narrow strip on each
        /// face along every sharp edge and open sheet edge, lying just above the face, with u from the edge
        /// inward and v along the edge (MagazineArt's edge maps: worn at u = 0, clean paint at u = 1).
        /// </summary>
        /// <summary>Drum magazine: faces meeting at less than this angle shade as one curved surface.</summary>
        private const float DrumSmoothDeg = 60f;

        private static Mesh BuildMesh(List<Vector3> v, List<int> tris, float k, out int stripCount, float smoothDeg = 0f)
        {
            var pos = new List<Vector3>(tris.Count * 2);
            var nrm = new List<Vector3>(tris.Count * 2);
            var uv = new List<Vector2>(tris.Count * 2);
            var idx = new List<int>(tris.Count * 2);
            var edgeIdx = new List<int>();
            float uvPerMetre = 1f / MagazineArt.SurfaceTile;
            Vector2 Uv(Vector3 p, Vector3 n)
            {
                float ax = Math.Abs(n.x), ay = Math.Abs(n.y), az = Math.Abs(n.z);
                Vector2 q = ax >= ay && ax >= az ? new Vector2(p.z, p.y) : ay >= az ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                return q * uvPerMetre;
            }
            // A triangle (a, b, c) faces the side its cross product (b - a) x (c - a) points to.
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 want, List<int> into)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, want) < 0f) { (b, c) = (c, b); (ub, uc) = (uc, ub); }
                int i = pos.Count;
                pos.Add(a); pos.Add(b); pos.Add(c);
                nrm.Add(want); nrm.Add(want); nrm.Add(want);
                uv.Add(ua); uv.Add(ub); uv.Add(uc);
                into.Add(i); into.Add(i + 1); into.Add(i + 2);
            }

            // Faces, and the edges they share (corners matched by position: quads do not share vertices).
            var ids = new Dictionary<(int, int, int), int>();
            int Id(Vector3 p)
            {
                var q = ((int)MathF.Round(p.x * 20000f), (int)MathF.Round(p.y * 20000f), (int)MathF.Round(p.z * 20000f));
                if (!ids.TryGetValue(q, out int id)) ids[q] = id = ids.Count;
                return id;
            }
            var faces = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 lo, Vector3 hi)>(tris.Count / 3);
            var edges = new Dictionary<(int, int), List<(Vector3 p, Vector3 q, Vector3 o, int face)>>();
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                Vector3 a = v[tris[i]], b = v[tris[i + 1]], c = v[tris[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-16f) continue;
                n.Normalize();
                Face(a, b, c, Uv(a, n), Uv(b, n), Uv(c, n), n, idx);
                Face(a, b, c, Uv(a, n), Uv(b, n), Uv(c, n), -n, idx);
                int f = faces.Count;
                faces.Add((a, b, c, n, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c))));
                int ia = Id(a), ib = Id(b), ic = Id(c);
                void Edge(int i0, int i1, Vector3 p, Vector3 q, Vector3 o)
                {
                    if (i0 == i1) return;
                    var key = i0 < i1 ? (i0, i1) : (i1, i0);
                    if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<(Vector3, Vector3, Vector3, int)>(2);
                    list.Add(i0 < i1 ? (p, q, o, f) : (q, p, o, f));
                }
                Edge(ia, ib, a, b, c); Edge(ib, ic, b, c, a); Edge(ic, ia, c, a, b);
            }

            // Smooth shading: each corner takes the average of the faces round its point that lie within the angle.
            if (smoothDeg > 0f)
            {
                float cos = MathF.Cos(smoothDeg * MathF.PI / 180f);
                var at = new Dictionary<int, List<Vector3>>();
                foreach (var fc in faces)
                    foreach (var p in new[] { fc.a, fc.b, fc.c })
                    {
                        int id = Id(p);
                        if (!at.TryGetValue(id, out var ns)) at[id] = ns = new List<Vector3>(6);
                        ns.Add(fc.n);
                    }
                for (int j = 0; j < pos.Count && j / 6 < faces.Count; j++)
                {
                    Vector3 n = faces[j / 6].n, sum = Vector3.zero;
                    foreach (var m in at[Id(pos[j])]) if (Vector3.Dot(m, n) >= cos) sum += m;
                    if (sum.sqrMagnitude > 1e-10f) nrm[j] = sum.normalized * (j % 6 < 3 ? 1f : -1f);
                }
            }

            // Corner wear strips.
            stripCount = 0;
            float width = MagazineArt.EdgeWidth * k, lift = 0.00015f * k, vPerMetre = 1f / MagazineArt.EdgeTile;
            const float SharpCos = -0.82f; // faces meeting at less than about 145 degrees
            foreach (var kv in edges)
            {
                var list = kv.Value;
                Vector3 p0 = list[0].p, p1 = list[0].q;
                float len = Vector3.Distance(p0, p1);
                if (len < 0.0005f) continue;
                Vector3 e = (p1 - p0) / len;
                // Each face's direction away from the edge, in its own plane.
                var into = new List<(Vector3 d, float h, int face)>(list.Count);
                foreach (var (p, q, o, face) in list)
                {
                    Vector3 w = o - p0;
                    Vector3 d = w - e * Vector3.Dot(w, e);
                    float h = d.magnitude;
                    if (h < 1e-5f) continue;
                    into.Add((d / h, h, face));
                }
                if (into.Count == 0) continue;
                bool sharp = false;
                if (into.Count == 1)
                {
                    // An open edge, unless the same flat surface carries on in another face (differently cut walls).
                    Vector3 probe = (p0 + p1) * 0.5f - into[0].d * 0.0003f;
                    Vector3 fn = faces[into[0].face].n;
                    sharp = true;
                    for (int f = 0; f < faces.Count && sharp; f++)
                    {
                        if (f == into[0].face) continue;
                        var t = faces[f];
                        if (probe.x < t.lo.x - 1e-4f || probe.x > t.hi.x + 1e-4f || probe.y < t.lo.y - 1e-4f || probe.y > t.hi.y + 1e-4f ||
                            probe.z < t.lo.z - 1e-4f || probe.z > t.hi.z + 1e-4f) continue;
                        if (Math.Abs(Vector3.Dot(t.n, fn)) < 0.99f || Math.Abs(Vector3.Dot(probe - t.a, t.n)) > 0.00005f) continue;
                        if (Inside(probe, t.a, t.b, t.c, t.n)) sharp = false;
                    }
                }
                else
                {
                    for (int i = 0; i < into.Count && !sharp; i++)
                        for (int j = i + 1; j < into.Count && !sharp; j++)
                        {
                            float dot = Vector3.Dot(into[i].d, into[j].d);
                            if (dot > SharpCos && dot < 0.999f) sharp = true;
                        }
                }
                if (!sharp) continue;

                float v0 = Hash01(kv.Key.Item1, kv.Key.Item2) * 8f, v1 = v0 + len * vPerMetre;
                foreach (var (d, h, face) in into)
                {
                    float w = Math.Min(width, 0.45f * h);
                    if (w < 0.0003f) continue;
                    float u0 = 0.02f, u1 = 0.02f + 0.96f * (w / width);
                    Vector3 n = Vector3.Cross(e, d).normalized;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 want = n * side, off = want * lift;
                        Vector3 a = p0 + off, b = p1 + off, c = p1 + d * w + off, dd = p0 + d * w + off;
                        Face(a, b, c, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), want, edgeIdx);
                        Face(a, c, dd, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u1, v0), want, edgeIdx);
                    }
                    stripCount++;
                }
            }

            var mesh = new Mesh();
            if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos.ToArray());
            mesh.SetNormals(nrm.ToArray());
            mesh.SetUVs(0, uv.ToArray());
            mesh.subMeshCount = 2;
            mesh.SetTriangles(idx.ToArray(), 0);
            mesh.SetTriangles(edgeIdx.ToArray(), 1);
            mesh.RecalculateBounds();
            try { mesh.RecalculateTangents(); } catch { }
            return mesh;
        }

        private static bool Inside(Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
        {
            return Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0f && Vector3.Dot(Vector3.Cross(c - b, p - b), n) >= 0f &&
                   Vector3.Dot(Vector3.Cross(a - c, p - c), n) >= 0f;
        }

        private static float Hash01(int a, int b)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }
        /// <summary>The clay tool's generator, sized to the round (details x K across, x KL along the round).</summary>
        private sealed class Gen
        {
            public readonly List<Vector3> V = new();
            public readonly List<int> T = new();
            private readonly Layout l;
            private readonly Frame straight = new(false, 0f, 0f, 0f);
            private float bendStep, bendFrom, bendTo;

            public Gen(Layout layout) { l = layout; }

            private int Add(Vector3 v) { V.Add(v); return V.Count - 1; }
            private void Tri(int a, int b, int c) { T.Add(a); T.Add(b); T.Add(c); }
            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int i = Add(a), j = Add(b), k = Add(c), m = Add(d); Tri(i, j, k); Tri(i, k, m); }

            private List<float> Cuts(float s0, float s1, float step)
            {
                var cuts = new List<float> { s0 };
                if (step > 0)
                {
                    float a = MathF.Max(s0, bendFrom), b = MathF.Min(s1, bendTo);
                    if (b > a)
                    {
                        if (a > s0) cuts.Add(a);
                        int n = Math.Clamp((int)MathF.Ceiling((b - a) / step), 1, 400);
                        for (int i = 1; i <= n; i++) cuts.Add(a + (b - a) * i / n);
                    }
                }
                if (cuts[^1] < s1 - 1e-6f) cuts.Add(s1);
                return cuts;
            }

            private void Slab(float x0, float x1, float s0, float s1, float z0, float z1)
            {
                var cuts = Cuts(s0, s1, bendStep);
                Vector3 P(float x, float s, float z) => new(x, -s, z);
                for (int i = 0; i + 1 < cuts.Count; i++)
                {
                    float a = cuts[i], b = cuts[i + 1];
                    foreach (float x in new[] { x0, x1 }) Quad(P(x, a, z0), P(x, a, z1), P(x, b, z1), P(x, b, z0));
                    foreach (float z in new[] { z0, z1 }) Quad(P(x0, a, z), P(x1, a, z), P(x1, b, z), P(x0, b, z));
                }
                foreach (float s in new[] { s0, s1 }) Quad(P(x0, s, z0), P(x1, s, z0), P(x1, s, z1), P(x0, s, z1));
            }

            private void Prism(Func<int, Vector3> corner)
            {
                Vector3 C(int i) { var c = corner(i); return new Vector3(c.x, -c.y, c.z); }
                int[][] faces = { new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 } };
                foreach (var fc in faces) Quad(C(fc[0]), C(fc[1]), C(fc[2]), C(fc[3]));
            }

            private static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }

            private void Bead(float side, float xFace, float zc, float halfW, float height, float s0, float s1, float ramp)
            {
                if (s1 - s0 < 2f * ramp + 1e-4f) return;
                const int across = 6, rampSteps = 4;
                var ss = new List<float>();
                for (int i = 0; i < rampSteps; i++) ss.Add(s0 + ramp * i / rampSteps);
                foreach (float c in Cuts(s0 + ramp, s1 - ramp, bendStep)) ss.Add(c);
                for (int i = 1; i <= rampSteps; i++) ss.Add(s1 - ramp + ramp * i / rampSteps);
                int[] prev = null;
                foreach (float s in ss)
                {
                    float e = MathF.Min(Smooth((s - s0) / ramp), Smooth((s1 - s) / ramp));
                    var ring = new int[across + 1];
                    for (int j = 0; j <= across; j++)
                    {
                        float a = MathF.PI * j / across;
                        float z = zc - halfW * MathF.Cos(a), x = side * (xFace + height * e * MathF.Sin(a));
                        ring[j] = Add(new Vector3(x, -s, z));
                    }
                    if (prev != null)
                        for (int j = 0; j < across; j++) { Tri(prev[j], prev[j + 1], ring[j + 1]); Tri(prev[j], ring[j + 1], ring[j]); }
                    prev = ring;
                }
            }

            private void Lathe((float z, float r)[] prof, int sides, Func<Vector3, Vector3> xf)
            {
                var rings = new int[prof.Length][];
                for (int i = 0; i < prof.Length; i++)
                {
                    rings[i] = new int[sides];
                    for (int k = 0; k < sides; k++)
                    {
                        float th = k * MathF.Tau / sides;
                        rings[i][k] = Add(xf(new Vector3(MathF.Cos(th) * prof[i].r, MathF.Sin(th) * prof[i].r, prof[i].z)));
                    }
                }
                for (int i = 0; i + 1 < prof.Length; i++)
                    for (int k = 0; k < sides; k++)
                    {
                        int n = (k + 1) % sides;
                        Tri(rings[i][k], rings[i][n], rings[i + 1][n]);
                        Tri(rings[i][k], rings[i + 1][n], rings[i + 1][k]);
                    }
            }

            /// <summary>
            /// Ammo box, in the model frame (rounds along x, y up from the bottom, centred in x and z): the drum's parts
            /// on a rectangular body. Lidded, with a rim and hinges; a folding handle in a pocket on each long face; diagonal pressed lines in all four side panels;
            /// the belt leaves forward (+z) through a mouth under the lid's hood. Prerender\AmmoBoxPreview.cs draws a copy.
            /// </summary>
            public void AmmoBox()
            {
                float k = l.K, t = 0.003f * Math.Clamp(k, 0.5f, 1.5f), hx = l.Size.x / 2f, hz = l.Size.z / 2f, h = l.Size.y, rd = l.RoundDia;
                Func<Vector3, Vector3> id = v => v;
                Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;

                // Shell: the floor here; the four walls come below, two of them with a handle pocket.
                float mouth = MathF.Max(2f * t, h - 1.6f * rd), chute = 0.35f * rd;
                Box(new Vector3(-hx, 0f, -hz), new Vector3(hx, t, hz), id);
        
                // Lid with a rim down the back and the ends (the drum's end rims), carried forward as a hood over the mouth.
                float lip = 0.003f * k, skirt = MathF.Min(0.012f * k, 0.25f * h);
                Box(new Vector3(-hx - lip, h - t, -hz - lip), new Vector3(hx + lip, h, hz + chute), id);
                Box(new Vector3(-hx - lip, h - skirt, -hz - lip), new Vector3(hx + lip, h - t, -hz), id);
                foreach (float sx in new[] { -1f, 1f })
                    Box(new Vector3(sx > 0 ? hx : -hx - lip, h - skirt, -hz), new Vector3(sx > 0 ? hx + lip : -hx, h - t, hz + chute), id);
        
                // Feed mouth (the drum's throat): a lip under the belt and a cheek at each end of the rounds.
                Box(new Vector3(-hx, mouth - t, hz), new Vector3(hx, mouth, hz + chute), id);
                foreach (float sx in new[] { -1f, 1f })
                    Box(new Vector3(sx > 0 ? hx - t : -hx, mouth, hz), new Vector3(sx > 0 ? hx : -hx + t, h - t, hz + chute), id);
        
                // Stampings: one diagonal pressed line in each half of all four side panels, leaning one way on one half of a panel and the
                // other way on the other half (mirrored across the handle, or across the middle of a panel without one).
                float margin = 0.009f * k;
                void Line(Vector3 a, Vector3 b, Vector3 n)
                {
                    float hw = 0.007f * k, hgt = 0.003f * k, ramp = 0.014f * k, len = Vector3.Distance(a, b);
                    if (len < 2f * ramp + 0.004f * k) return;
                    Vector3 axis = (b - a) / len, side = Vector3.Cross(n, axis);
                    float[] ss = { 0f, ramp / 3f, 2f * ramp / 3f, ramp, len - ramp, len - 2f * ramp / 3f, len - ramp / 3f, len };
                    const int across = 6;
                    Vector3[] prev = null;
                    foreach (float s in ss)
                    {
                        float x = Math.Clamp(MathF.Min(s, len - s) / ramp, 0f, 1f), e = x * x * (3f - 2f * x);
                        var ring = new Vector3[across + 1];
                        for (int j = 0; j <= across; j++)
                        {
                            float ang = MathF.PI * j / across;
                            ring[j] = a + axis * s - side * (hw * MathF.Cos(ang)) + n * (hgt * e * MathF.Sin(ang));
                        }
                        if (prev != null)
                            for (int j = 0; j < across; j++) Quad(prev[j], prev[j + 1], ring[j + 1], ring[j]);
                        prev = ring;
                    }
                }
                // One line corner to corner across a stretch of a panel (u0 to u1 along u, on the surface through at); lean: +1 rises toward +u.
                void Fields(Vector3 at, Vector3 u, Vector3 n, float u0, float u1, float y0, float y1, float lean)
                {
                    float lo = y0 + margin, hi = y1 - margin, hw = 0.007f * k;
                    if (hi - lo < 0.02f * k || u1 - u0 < 0.02f * k) return;
                    Vector3 a = at + Y * lo + u * (lean > 0 ? u0 : u1), b = at + Y * hi + u * (lean > 0 ? u1 : u0);
                    Vector3 dir = (b - a) / Vector3.Distance(a, b);
                    Line(a + dir * hw, b - dir * hw, n);
                }
        
                // A wall (outward normal n, u along it, outer surface at half from the centre) from y0 to y1, with fields up
                // to yField. With a handle: a rectangular pocket let into the wall, and in it a handle that hangs from two
                // pivot lugs and lies flat, below the wall's surface.
                const float PocketW = 0.10f, PocketMin = 0.028f;
                bool Fits(float halfW, float y0, float yField) => yField - y0 - 2f * margin >= PocketMin * k && 2f * halfW >= (PocketW + 0.03f) * k;
                void Wall(Vector3 n, Vector3 u, float half, float halfW, float y0, float y1, float yField, bool handle)
                {
                    Vector3 P(float a, float y, float d) => n * (half - d) + u * a + Y * y;
                    if (!handle)
                    {
                        foreach (float d in new[] { 0f, t }) Quad(P(-halfW, y0, d), P(halfW, y0, d), P(halfW, y1, d), P(-halfW, y1, d));
                        Quad(P(-halfW, y1, 0f), P(halfW, y1, 0f), P(halfW, y1, t), P(-halfW, y1, t));
                        Fields(n * half, u, n, -halfW + margin, -margin / 2f, y0, yField, 1f);
                Fields(n * half, u, n, margin / 2f, halfW - margin, y0, yField, -1f);
                        return;
                    }
                    float pw = PocketW * k, ph = MathF.Min(0.04f * k, yField - y0 - 2f * margin), pd = 0.010f * k;
                    float a0 = -pw / 2f, a1 = pw / 2f, b0 = (y0 + yField) / 2f - ph / 2f, b1 = b0 + ph;
                    float[] us = { -halfW, a0, a1, halfW }, ys = { y0, b0, b1, y1 };
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            if (i == 1 && j == 1) continue;
                            foreach (float d in new[] { 0f, t }) Quad(P(us[i], ys[j], d), P(us[i + 1], ys[j], d), P(us[i + 1], ys[j + 1], d), P(us[i], ys[j + 1], d));
                        }
                    Quad(P(-halfW, y1, 0f), P(halfW, y1, 0f), P(halfW, y1, t), P(-halfW, y1, t));
                    Quad(P(a0, b0, pd), P(a1, b0, pd), P(a1, b1, pd), P(a0, b1, pd));
                    Quad(P(a0, b0, 0f), P(a1, b0, 0f), P(a1, b0, pd), P(a0, b0, pd));
                    Quad(P(a0, b1, 0f), P(a1, b1, 0f), P(a1, b1, pd), P(a0, b1, pd));
                    Quad(P(a0, b0, 0f), P(a0, b1, 0f), P(a0, b1, pd), P(a0, b0, pd));
                    Quad(P(a1, b0, 0f), P(a1, b1, 0f), P(a1, b1, pd), P(a1, b0, pd));
        
                    float r = 0.0035f * k, w = pw / 2f - 0.012f * k, yt = b1 - 0.008f * k, yb = b0 + 0.007f * k, rc = MathF.Min(0.008f * k, (yt - yb) * 0.6f), dc = pd - r - 0.0005f * k;
                    var path = new List<Vector3> { P(-w, yt, dc) };
                    for (int i = 0; i <= 6; i++) { float a = i / 6f * MathF.PI / 2f; path.Add(P(-w + rc * (1f - MathF.Cos(a)), yb + rc * (1f - MathF.Sin(a)), dc)); }
                    for (int i = 0; i <= 6; i++) { float a = i / 6f * MathF.PI / 2f; path.Add(P(w - rc * (1f - MathF.Sin(a)), yb + rc * (1f - MathF.Cos(a)), dc)); }
                    path.Add(P(w, yt, dc));
                    const int sides = 16;
                    Vector3[] prev = null;
                    for (int i = 0; i < path.Count; i++)
                    {
                        var tan = (path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]).normalized;
                        var side = (Vector3.Cross(tan, n)).normalized;
                        var ring = new Vector3[sides];
                        for (int s = 0; s < sides; s++) { float a = s * MathF.Tau / sides; ring[s] = path[i] + (n * MathF.Cos(a) + side * MathF.Sin(a)) * r; }
                        if (prev != null)
                            for (int s = 0; s < sides; s++) { int s1 = (s + 1) % sides; Quad(prev[s], prev[s1], ring[s1], ring[s]); }
                        prev = ring;
                    }
                    foreach (float sg in new[] { -1f, 1f })
                    {
                        float l0 = sg * w - 0.006f * k, l1 = sg * w + 0.006f * k, m0 = yt - 0.004f * k, m1 = yt + 0.005f * k, d0 = pd - 2f * r - 0.002f * k;
                        Quad(P(l0, m0, d0), P(l1, m0, d0), P(l1, m1, d0), P(l0, m1, d0));
                        Quad(P(l0, m0, d0), P(l1, m0, d0), P(l1, m0, pd), P(l0, m0, pd));
                        Quad(P(l0, m1, d0), P(l1, m1, d0), P(l1, m1, pd), P(l0, m1, pd));
                        Quad(P(l0, m0, d0), P(l0, m1, d0), P(l0, m1, pd), P(l0, m0, pd));
                        Quad(P(l1, m0, d0), P(l1, m1, d0), P(l1, m1, pd), P(l1, m0, pd));
                    }
                    Fields(n * half, u, n, -halfW + margin, a0 - margin, y0, yField, 1f);
                    Fields(n * half, u, n, a1 + margin, halfW - margin, y0, yField, -1f);
                }
                // The handles go on the two long faces; on the other pair where the long ones have no room for the pocket.
                float fieldTop = h - skirt, backTop = fieldTop - 0.008f * k;
                bool fitEnds = Fits(hz, t, fieldTop), fitLong = Fits(hx - t, t, mouth - t) && Fits(hx - t, t, backTop);
                bool onFrontBack = fitLong && (hx > hz || !fitEnds), onEnds = !onFrontBack && fitEnds;
                Wall(-X, Z, hx, hz, t, h - t, fieldTop, onEnds);
                Wall(X, Z, hx, hz, t, h - t, fieldTop, onEnds);
                Wall(-Z, X, hz, hx - t, t, h - t, backTop, onFrontBack);
                Wall(Z, X, hz, hx - t, t, mouth, mouth - t, onFrontBack);
        
                // Lid hinges on the far side from the mouth: a leaf on the body, a leaf on the lid's rim, knuckles between.
                void Hinge(float xc)
                {
                    float r = 0.004f * k, len = 0.05f * k, y = h - skirt, z = -hz - lip - r * 0.6f;
                    for (int i = 0; i < 3; i++)
                    {
                        float x0 = xc - len / 2f + i * len / 3f + 0.0006f * k, x1 = xc - len / 2f + (i + 1) * len / 3f - 0.0006f * k;
                        Lathe(new[] { (x0, 0f), (x0, r), (x1, r), (x1, 0f) }, 16, p => new Vector3(p.z, y + p.y, z + p.x));
                    }
                    Lathe(new[] { (xc - len / 2f - 0.002f * k, 0f), (xc - len / 2f - 0.002f * k, 0.0018f * k), (xc + len / 2f + 0.002f * k, 0.0018f * k), (xc + len / 2f + 0.002f * k, 0f) }, 10, p => new Vector3(p.z, y + p.y, z + p.x));
                    Box(new Vector3(xc - len / 2f, y - 0.012f * k, -hz - 0.0015f * k), new Vector3(xc + len / 2f, y, -hz), id);
                    Box(new Vector3(xc - len / 2f, y, -hz - lip - 0.0015f * k), new Vector3(xc + len / 2f, h - t, -hz - lip), id);
                }
                if (hx > 0.09f * k) { Hinge(-0.55f * hx); Hinge(0.55f * hx); } else Hinge(0f);
            }

            private static Vector3 Rz(Vector3 p, float a) => new(p.x * MathF.Cos(a) - p.y * MathF.Sin(a), p.x * MathF.Sin(a) + p.y * MathF.Cos(a), p.z);

            private void Box(Vector3 mn, Vector3 mx, Func<Vector3, Vector3> xf)
            {
                Vector3 C(int i) => xf(new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z));
                int[][] faces = { new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 } };
                foreach (var fc in faces) Quad(C(fc[0]), C(fc[1]), C(fc[2]), C(fc[3]));
            }

            private void Tube(List<Vector3> path, float r, int sides)
            {
                var rings = new List<int[]>();
                for (int i = 0; i < path.Count; i++)
                {
                    var t = (path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]).normalized;
                    var u = Vector3.Cross(t, MathF.Abs(t.z) < 0.9f ? Vector3.forward : Vector3.right).normalized;
                    var v = Vector3.Cross(t, u);
                    var ring = new int[sides];
                    for (int k = 0; k < sides; k++) { float a = k * MathF.Tau / sides; ring[k] = Add(path[i] + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r); }
                    rings.Add(ring);
                }
                for (int i = 0; i + 1 < rings.Count; i++)
                    for (int k = 0; k < sides; k++)
                    {
                        int n = (k + 1) % sides;
                        Tri(rings[i][k], rings[i][n], rings[i + 1][n]); Tri(rings[i][k], rings[i + 1][n], rings[i + 1][k]);
                    }
            }

            /// <summary>Bends every vertex built so far (magazine frame: y = -s) along the stack.</summary>
            private void Bend()
            {
                if (!l.Curved) return;
                var f = FrameFor(l);
                for (int i = 0; i < V.Count; i++) { var v = V[i]; V[i] = f.Map(v.x, -v.y, v.z); }
            }

            private void SetBend()
            {
                bendStep = l.Curved ? l.R0 * BendSegmentDeg * MathF.PI / 180f : 0f;
                bendFrom = l.SA; bendTo = l.SB;
            }

            public void Box()
            {
                float k = l.K, kl = l.KL, rd = l.RoundDia;
                float T = 0.003f * Math.Clamp(k, 0.5f, 1.5f), clear = 0.002f * k;
                int columns = l.Columns;
                float colOff = columns == 2 ? rd * MathF.Sqrt(3f) / 4f : 0f;
                float hw = rd / 2f + colOff + clear;
                float z0 = -0.004f * k, z1 = l.RoundLen + 0.004f * k, zr = z0 - T, zf = z1 + T;
                float top = -0.002f * k;
                float sA = l.SA, sB = l.SB;
                float tan = MathF.Tan(BottomAngleDeg * MathF.PI / 180f);
                float Hb(float z) => 0.020f * k + tan * (z - zr);
                SetBend();
                float bodyEnd = 0.130f * kl;

                foreach (float sg in new[] { -1f, 1f })
                {
                    float xi = sg * hw, xo = sg * (hw + T);
                    Slab(MathF.Min(xi, xo), MathF.Max(xi, xo), top, sA, zr, zf);
                    float li = columns == 2 ? sg * rd * 0.33f : sg * (hw - rd * 0.22f);
                    Slab(MathF.Min(li, xi), MathF.Max(li, xi), top - T, top, z0 + 0.02f * kl, bodyEnd + 0.01f * kl);
                }
                Slab(-hw - T, hw + T, top, sA, zr, z0);
                Slab(-hw - T, hw + T, rd * 0.55f, sA, z1, zf);
                Slab(-0.010f * k, 0.010f * k, 0.004f * k, 0.022f * k, zr - 0.008f * k, zr);
                Slab(-0.008f * k, 0.008f * k, rd * 0.6f, rd * 0.6f + 0.014f * k, zf, zf + 0.008f * k);

                foreach (float sg in new[] { -1f, 1f })
                {
                    float xi = sg * hw, xo = sg * (hw + T);
                    Slab(MathF.Min(xi, xo), MathF.Max(xi, xo), sA, sB, zr, zf);
                    foreach (float zc in new[] { 0.075f * kl, 0.135f * kl, 0.195f * kl })
                        Bead(sg, hw + T, zc, 0.008f * k, 0.003f * k, sA + 0.012f * k, sB - 0.012f * k, 0.03f * k);
                }
                Slab(-hw - T, hw + T, sA, sB, zr, z0);
                Slab(-hw - T, hw + T, sA, sB, z1, zf);

                foreach (float sg in new[] { -1f, 1f })
                {
                    float xi = sg * hw, xo = sg * (hw + T);
                    Prism(i => new Vector3((i & 1) == 0 ? xi : xo, (i & 2) == 0 ? sB : sB + Hb((i & 4) == 0 ? zr : zf), (i & 4) == 0 ? zr : zf));
                }
                Prism(i => { float z = (i & 4) == 0 ? zr : z0; return new Vector3((i & 1) == 0 ? -hw - T : hw + T, (i & 2) == 0 ? sB : sB + Hb(z), z); });
                Prism(i => { float z = (i & 4) == 0 ? z1 : zf; return new Vector3((i & 1) == 0 ? -hw - T : hw + T, (i & 2) == 0 ? sB : sB + Hb(z), z); });
                float pw = hw + T + 0.004f * k, pr = zr - 0.007f * k, pf = zf + 0.007f * k;
                Prism(i => { float z = (i & 4) == 0 ? pr : pf; float s = sB + Hb(z); return new Vector3((i & 1) == 0 ? -pw : pw, (i & 2) == 0 ? s : s + 0.008f * k, z); });
                Bend();
            }

            public void Tray()
            {
                float k = l.K, rd = l.RoundDia, pitch = l.Pitch, rr = rd / 2f, gr = rr - 0.0025f * k;
                float sA = 0f, sB = l.SB, s0 = -0.006f * k, s1 = sB + 0.006f * k;
                SetBend();
                float bx = rr + 0.006f * k;
                void Channel(float a, float c)
                {
                    Slab(-bx, bx, a, c, -0.008f * k, -0.002f * k);
                    foreach (float sg in new[] { -1f, 1f })
                    {
                        float i0 = sg * (rr + 0.001f * k), o0 = sg * bx;
                        Slab(MathF.Min(i0, o0), MathF.Max(i0, o0), a, c, -0.002f * k, 0.012f * k);
                    }
                }
                Channel(s0, sA);
                Slab(-bx, bx, s0 - 0.003f * k, s0, -0.008f * k, 0.012f * k);
                Channel(sA, sB);
                for (int i = 0; i < l.Rows; i++)
                    foreach (float sg in new[] { -1f, 1f })
                    {
                        float sc = rd / 2f + i * pitch, ti = sg * (gr + 0.0005f * k), o0 = sg * bx;
                        Slab(MathF.Min(ti, o0), MathF.Max(ti, o0), sc - 0.007f * k, sc + 0.007f * k, 0.0065f * k, 0.0095f * k);
                    }
                Channel(sB, s1);
                Slab(-bx, bx, s1, s1 + 0.003f * k, -0.008f * k, 0.012f * k);
                Bend();
            }

            /// <summary>Drum in model axes around its centre: z along the rounds with the rims at z = 0.</summary>
            public void Drum()
            {
                bendStep = 0f;
                float k = l.K, rd = l.RoundDia, R = l.R0, Rf = R + 0.010f * k, t = 0.006f * Math.Clamp(k, 0.5f, 1.5f);
                float z0 = -0.008f * k, z1 = l.RoundLen + 0.008f * k, zf = z1 + t;
                Func<Vector3, Vector3> id = p => p;
                Lathe(new[] { (z0 - t, 0f), (z0 - t, Rf), (z0, Rf), (z0, R), (z1, R), (z1, Rf), (zf, Rf), (zf, 0f) }, 48, id);
                Lathe(new[] { (zf, 0.60f * R), (zf + 0.005f * k, 0.60f * R), (zf + 0.005f * k, 0.65f * R), (zf, 0.65f * R) }, 48, id);
                Lathe(new[] { (zf, 0.16f * R), (zf + 0.012f * k, 0.16f * R), (zf + 0.012f * k, 0.13f * R), (zf + 0.03f * k, 0.13f * R), (zf + 0.03f * k, 0f) }, 24, id);
                Lathe(new[] { (zf + 0.03f * k, 0.07f * R), (zf + 0.075f * k, 0.07f * R), (zf + 0.075f * k, 0f) }, 12, id);
                for (int i = 0; i < 8; i++)
                {
                    float a = MathF.PI / 8f + i * MathF.Tau / 8f;
                    if (MathF.Sin(a) < -0.8f) continue;
                    Box(new Vector3(R - 0.001f * k, -0.006f * k, z0), new Vector3(R + 0.008f * k, 0.006f * k, z1), p => Rz(p, a));
                }
                for (int i = 0; i < 14; i++)
                {
                    var c = Rz(new Vector3(R - 0.008f * k, 0, 0), i * MathF.Tau / 14f);
                    Lathe(new[] { (0f, 0.006f * k), (0.006f * k, 0.006f * k), (0.006f * k, 0f) }, 6, p => p + c + new Vector3(0, 0, zf));
                }
                for (int i = 0; i < 8; i++)
                {
                    var c = Rz(new Vector3(0.40f * R, 0, 0), i * MathF.Tau / 8f);
                    Lathe(new[] { (0f, 0.005f * k), (0.005f * k, 0.005f * k), (0.005f * k, 0f) }, 6, p => p + c + new Vector3(0, 0, zf));
                }
                var path = new List<Vector3>();
                for (int i = 0; i <= 20; i++)
                {
                    float u = i / 20f, a = (115f - 85f * u) * MathF.PI / 180f;
                    float h = 0.05f * k * MathF.Min(1f, 5f * u * (1f - u) * 1.3f);
                    path.Add(Rz(new Vector3(0.84f * R, 0, 0), a) + new Vector3(0, 0, zf + 0.004f * k + h));
                }
                Tube(path, 0.008f * k, 8);
                float yc = -R - 0.35f * rd, inner = rd / 2f + 0.002f * k, outer = inner + 0.014f * k;
                foreach (float sg in new[] { -1f, 1f })
                {
                    SideBox(sg, inner, outer, yc - 0.45f * rd, -0.80f * R, z0 - t, z1 + t + 0.03f * k);
                    SideBox(sg, 0.30f * rd, outer, yc - 0.45f * rd - 0.004f * k, yc - 0.45f * rd, z0 - t, z1 + t + 0.03f * k);
                }
                Box(new Vector3(-outer, yc - 0.45f * rd - 0.004f * k, z1 + t + 0.03f * k), new Vector3(outer, -0.80f * R, z1 + t + 0.036f * k), id);

                void SideBox(float sg, float a, float c, float y0, float y1, float zA, float zB)
                {
                    float xa = sg * a, xc = sg * c;
                    Box(new Vector3(MathF.Min(xa, xc), y0, zA), new Vector3(MathF.Max(xa, xc), y1, zB), id);
                }
            }
        }
    }
}
