using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Texture baking for the mod's models (System.Numerics only: compiled into the plugin and into Prerender).
    /// A model is unwrapped into one atlas (its own uv, 0-1) and baked into the four maps a vanilla part has, so it
    /// is drawn with a copy of the vehicle's own material (VehicleLit) and takes the paint job, camo and condition
    /// exactly as a vanilla part does:
    ///   base colour  sRGB: the bare surface (what shows where tank paint wears through; the finish itself elsewhere);
    ///   ARM          linear: R ambient occlusion (baked here), G roughness, B metallic;
    ///   normal       linear: scratches, chips and grain (x in alpha, y in green, as HDRP unpacks it);
    ///   DPM          linear: R grime (0 unless the finish has Grime: ERA), G how soon tank paint wears through
    ///                (edges and scratches first, read against the vehicle's condition by the game's shader),
    ///                B paint mask (1 where the vehicle's paint and camo go on).
    /// Finishes that are not tank paint carry their own fixed wear in the base colour, roughness and metallic.
    /// Charts: triangles that share an edge with the same position and the same (metre) uv on both ends, so each
    /// chart is flat-mapped without stretch; charts are shelf-packed at one texel density, the largest that fits.
    /// </summary>
    internal static class Bake
    {
        internal enum Wear { None, PaintChip, Plastic, Metal, Glass }

        internal sealed class Finish
        {
            internal string Name = "";
            internal Vector3 Colour;          // sRGB
            internal float Metal, Smooth;
            internal bool TankPaint;          // the vehicle's paint and camo go on (DPM blue), worn by its condition
            internal bool Grime;              // grime map (DPM red): dirt in cavities and broad patches, read against the vehicle's grime amount
            internal float PaintMask = 1f;    // how much of the vehicle's paint shows over this colour (soot: 0.5 = black at 50% over the paint)
            internal Wear Wear;
            internal Vector3 Under = new(0.30f, 0.30f, 0.31f);   // the steel under paint, sRGB
            /// <summary>Optional surface of its own (Track Expansion rubber): (chart uv metres, position, normal) to
            /// (sRGB colour, smoothness, height in bake units); replaces the colour, smoothness and height, metallic 0.</summary>
            internal Func<Vector2, Vector3, Vector3, (Vector3 Colour, float Smooth, float Height)> Surface;
            /// <summary>Optional extra wear (position, normal) added to the wear order: parts that rub wear through first.</summary>
            internal Func<Vector3, Vector3, float> WearBoost;
            /// <summary>Optional extra grime (position, normal) added to the grime map: places dirt collects first.</summary>
            internal Func<Vector3, Vector3, float> GrimeBoost;
            /// <summary>A copy with the wear and grime hooks set (null keeps this finish's own).</summary>
            internal Finish With(Func<Vector3, Vector3, float> wear, Func<Vector3, Vector3, float> grime)
            {
                var c = (Finish)MemberwiseClone();
                c.WearBoost = wear ?? WearBoost; c.GrimeBoost = grime ?? GrimeBoost;
                return c;
            }
            /// <summary>Optional shading on top of the finish, by chart uv (metres): colour multiplier, smoothness added,
            /// height added. Metallic is kept (weld beads).</summary>
            internal Func<Vector2, (float Mul, float Smooth, float Height)> Pattern;
            /// <summary>Optional base layer by chart uv (metres): (sRGB colour, smoothness, metallic) in place of Colour,
            /// Smooth and Metal, before the wear is applied (Track Expansion: the game's RHA steel under the track links).</summary>
            internal Func<Vector2, (Vector3 Colour, float Smooth, float Metal)> BaseLayer;
        }

        // The finishes the models use (colours as the approved preview sheets).
        internal static readonly Finish TankPaint = new() { Name = "tank paint", Colour = new(0.36f, 0.38f, 0.27f), Smooth = 0.45f, TankPaint = true, Wear = Wear.PaintChip };
        internal static readonly Finish Charcoal = new() { Name = "charcoal paint", Colour = new(0.110f, 0.110f, 0.118f), Smooth = 0.74f, Wear = Wear.PaintChip };
        internal static readonly Finish Glass = new() { Name = "optic glass", Colour = new(0.05f, 0.07f, 0.10f), Smooth = 0.97f, Wear = Wear.Glass };
        internal static readonly Finish Aluminium = new() { Name = "aluminium", Colour = new(0.78f, 0.79f, 0.80f), Metal = 1f, Smooth = 0.55f, Wear = Wear.Metal };
        internal static readonly Finish GreyPlastic = new() { Name = "grey plastic", Colour = new(0.36f, 0.37f, 0.38f), Smooth = 0.42f, Wear = Wear.Plastic };
        internal static readonly Finish Steel = new() { Name = "steel", Colour = new(0.56f, 0.56f, 0.57f), Metal = 0.65f, Smooth = 0.6f, Wear = Wear.Metal };
        internal static readonly Finish BlackPaint = new() { Name = "black paint", Colour = new(0.035f, 0.035f, 0.038f), Smooth = 0.6f, Wear = Wear.PaintChip, Under = new(0.42f, 0.42f, 0.43f) };
        internal static readonly Finish RedPlastic = new() { Name = "red plastic", Colour = new(0.55f, 0.06f, 0.05f), Smooth = 0.45f, Wear = Wear.Plastic };
        internal static readonly Finish LampGreen = new() { Name = "lamp green", Colour = new(0.10f, 0.75f, 0.20f), Smooth = 0.9f, Wear = Wear.Glass };
        internal static readonly Finish LampAmber = new() { Name = "lamp amber", Colour = new(0.95f, 0.55f, 0.08f), Smooth = 0.9f, Wear = Wear.Glass };
        internal static readonly Finish LampRed = new() { Name = "lamp red", Colour = new(0.85f, 0.08f, 0.06f), Smooth = 0.9f, Wear = Wear.Glass };
        internal static readonly Finish WhitePaint = new() { Name = "white paint", Colour = new(0.85f, 0.85f, 0.82f), Smooth = 0.3f, Wear = Wear.PaintChip };
        internal static readonly Finish Brass = new() { Name = "brass", Colour = new(0.72f, 0.56f, 0.26f), Metal = 1f, Smooth = 0.55f, Wear = Wear.Metal };
        internal static readonly Finish Bakelite = new() { Name = "black bakelite", Colour = new(0.035f, 0.035f, 0.038f), Smooth = 0.62f, Wear = Wear.Plastic };
        internal static readonly Finish GreyPaint = new() { Name = "grey paint", Colour = new(0.36f, 0.37f, 0.38f), Smooth = 0.5f, Wear = Wear.PaintChip };
        internal static readonly Finish Ivory = new() { Name = "ivory paint", Colour = new(0.80f, 0.79f, 0.74f), Smooth = 0.45f, Wear = Wear.PaintChip };
        internal static readonly Finish DarkGrey = new() { Name = "dark grey paint", Colour = new(0.15f, 0.155f, 0.16f), Smooth = 0.5f, Wear = Wear.PaintChip };
        internal static readonly Finish LightGrey = new() { Name = "light grey paint", Colour = new(0.62f, 0.63f, 0.63f), Smooth = 0.45f, Wear = Wear.PaintChip };
        internal static readonly Finish ScreenGlass = new() { Name = "screen", Colour = new(0.05f, 0.11f, 0.38f), Smooth = 0.95f, Wear = Wear.Glass };
        internal static readonly Finish ScreenSymbol = new() { Name = "screen symbols", Colour = new(0.62f, 0.85f, 1.0f), Smooth = 0.95f, Wear = Wear.Glass };
        internal static readonly Finish OlivePaint = new() { Name = "olive paint", Colour = new(0.24f, 0.27f, 0.17f), Smooth = 0.4f, Wear = Wear.PaintChip };
        internal static readonly Finish YellowPaint = new() { Name = "yellow paint", Colour = new(0.92f, 0.76f, 0.12f), Smooth = 0.4f, Wear = Wear.PaintChip };
        internal static readonly Finish Rubber = new() { Name = "rubber", Colour = new(0.03f, 0.03f, 0.032f), Smooth = 0.28f, Wear = Wear.Plastic };
        internal static readonly Finish RedPaint = new() { Name = "red paint", Colour = new(0.62f, 0.07f, 0.05f), Smooth = 0.5f, Wear = Wear.PaintChip };
        internal static readonly Finish PanelGrey = new() { Name = "panel grey paint", Colour = new(0.40f, 0.43f, 0.45f), Smooth = 0.45f, Wear = Wear.PaintChip };
        internal static readonly Finish EraPaint = new() { Name = "ERA paint", Colour = new(0.36f, 0.38f, 0.27f), Smooth = 0.45f, TankPaint = true, Grime = true, Wear = Wear.PaintChip };
        internal static readonly Finish EraSeam = new() { Name = "ERA seam", Colour = new(0.06f, 0.06f, 0.06f), Smooth = 0.3f, Grime = true, Wear = Wear.Metal };
        internal static readonly Finish Soot = new() { Name = "soot", Colour = new(0f, 0f, 0f), Under = new(0f, 0f, 0f), Smooth = 0.2f, TankPaint = true, PaintMask = 0.5f, Grime = true, Wear = Wear.PaintChip };
        internal static readonly Finish EraBare = new() { Name = "torn steel", Colour = new(0.42f, 0.41f, 0.40f), Metal = 0.8f, Smooth = 0.4f, Grime = true, Wear = Wear.Metal };
        // Scorch in three steps, nested, for a soft falloff: paint showing 92 / 84 / 74 %.
        internal static readonly Finish Scorch1 = new() { Name = "scorch 1", Colour = new(0.05f, 0.045f, 0.04f), Under = new(0f, 0f, 0f), Smooth = 0.3f, TankPaint = true, PaintMask = 0.92f, Grime = true, Wear = Wear.PaintChip };
        internal static readonly Finish Scorch2 = new() { Name = "scorch 2", Colour = new(0.05f, 0.045f, 0.04f), Under = new(0f, 0f, 0f), Smooth = 0.27f, TankPaint = true, PaintMask = 0.84f, Grime = true, Wear = Wear.PaintChip };
        internal static readonly Finish Scorch3 = new() { Name = "scorch 3", Colour = new(0.05f, 0.045f, 0.04f), Under = new(0f, 0f, 0f), Smooth = 0.24f, TankPaint = true, PaintMask = 0.74f, Grime = true, Wear = Wear.PaintChip };

        // Each model's finishes, by its triangles' Sub.
        internal static readonly Finish[] Rangefinder = { TankPaint, Charcoal, Glass };
        internal static readonly Finish Polished = new() { Name = "polished steel", Colour = new(0.72f, 0.72f, 0.74f), Metal = 1f, Smooth = 0.8f, Wear = Wear.Metal };
        /// <summary>The stabilisers: the PanelKit layout on grey paint, plus 17 polished steel.</summary>
        internal static readonly Finish[] Stabiliser = { GreyPaint, Bakelite, Steel, DarkGrey, LampRed, LampGreen, LampAmber, WhitePaint, Brass, ScreenGlass, ScreenSymbol, OlivePaint, YellowPaint, Glass, Rubber, LightGrey, RedPaint, Polished };
        internal static readonly Finish RadiatorAlu = new() { Name = "bright aluminium", Colour = new(0.82f, 0.83f, 0.84f), Metal = 1f, Smooth = 0.86f, Wear = Wear.Metal };
        internal static readonly Finish RadiatorCore = new() { Name = "radiator core", Colour = new(0.62f, 0.63f, 0.64f), Metal = 1f, Smooth = 0.5f, Wear = Wear.Metal };
        internal static readonly Finish WeldBead = new() { Name = "weld bead", Colour = new(0.76f, 0.76f, 0.75f), Metal = 1f, Smooth = 0.7f, Wear = Wear.Metal, Pattern = WeldPattern };

        /// <summary>
        /// A TIG bead on aluminium, drawn on a weld strip (u along it, v across, 0 to RadiatorModel.WeldW): a raised crown,
        /// curved ripples like a stack of coins, darker in their grooves, and a frosted, etched band along each toe.
        /// </summary>
        internal static (float Mul, float Smooth, float Height) WeldPattern(Vector2 uv)
        {
            const float k = Models.RadiatorModel.WeldScale;     // weld strips carry k times the texels: uv is k times metres
            float s = Math.Clamp(uv.Y / (Models.RadiatorModel.WeldW * k), 0f, 1f), c = 2f * s - 1f;
            float crown = 1f - c * c;
            float phase = uv.X / (0.0034f * k) + 1.2f * c * c;
            float f = phase - MathF.Floor(phase);
            float rip = (1f - f) * (1f - f);                      // sharp edge, slow fall: each ripple overlaps the next
            float toe = Math.Clamp((MathF.Abs(c) - 0.72f) / 0.2f, 0f, 1f);
            float heat = MathF.Exp(-MathF.Pow((MathF.Abs(c) - 0.86f) / 0.05f, 2f));
            float mul = (1f - 0.18f * rip * crown) * (1f + 0.1f * toe) * (1f - 0.22f * heat);
            float smooth = -0.12f * rip * crown - 0.4f * toe;
            float height = (6f * crown + 1.6f * rip * crown) * k;
            return (mul, smooth, height);
        }
        internal static readonly Finish Stainless = new() { Name = "stainless steel", Colour = new(0.60f, 0.59f, 0.57f), Metal = 1f, Smooth = 0.62f, Wear = Wear.Metal, Grime = true };
        /// <summary>The radiator: bright aluminium, core, weld, brass, rubber, polished, holes.</summary>
        internal static readonly Finish EngineGrey = new() { Name = "engine grey paint", Colour = new(0.33f, 0.34f, 0.33f), Smooth = 0.62f, Wear = Wear.PaintChip, Under = new(0.5f, 0.5f, 0.5f) };
        internal static readonly Finish DuctDark = new() { Name = "duct interior", Colour = new(0.025f, 0.025f, 0.027f), Smooth = 0.2f, Wear = Wear.Metal };
        internal static readonly Finish HeatTint = new() { Name = "heat-tinted steel", Colour = new(0.47f, 0.455f, 0.45f), Metal = 1f, Smooth = 0.45f, Wear = Wear.Metal };
        // ---- The structure materials (Ammunition Overhaul's MaterialLook), as bake finishes, so modules are made of the
        // same metals as the hull: the game's RHA steel (its RHAMetal maps average sRGB 0.31, roughness 0.67, metallic 0.95),
        // cast steel (RHA with the cast skin), aluminium armour (RHA x 1.25 + 0.22, roughness x 0.7, metallic 1), and cast
        // aluminium: the aluminium's colour with the cast skin.
        private const int CastN = 1024;
        private const float CastTile = 0.594f;      // the tile the game's plates give the relief map
        private static readonly Lazy<float[]> castHeight = new(() => AmmoOverhaul.SurfaceRelief.Height(AmmoOverhaul.SurfaceRelief.Kind.Cast, CastN, CastTile));
        /// <summary>The structures' cast skin (SurfaceRelief.Kind.Cast) at its true depth: mottling, orange peel, mould
        /// grain and a few pits; the hollows a little darker and duller.</summary>
        internal static (float Mul, float Smooth, float Height) CastPattern(Vector2 uv)
        {
            var h = castHeight.Value;
            float fx = uv.X / CastTile, fy = uv.Y / CastTile;
            fx = (fx - MathF.Floor(fx)) * CastN - 0.5f; fy = (fy - MathF.Floor(fy)) * CastN - 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            float P(int x, int y) => h[((y % CastN + CastN) % CastN) * CastN + (x % CastN + CastN) % CastN];
            float m = (P(x0, y0) * (1 - tx) + P(x0 + 1, y0) * tx) * (1 - ty) + (P(x0, y0 + 1) * (1 - tx) + P(x0 + 1, y0 + 1) * tx) * ty;
            float low = Math.Clamp(-m / 0.0006f, -1f, 1f);
            return (1f - 0.06f * low, -0.05f * low, m / 0.00012f);   // a bake height unit is 0.12 mm
        }
        internal static readonly Finish RhaSteel = new() { Name = "RHA steel", Colour = new(0.316f, 0.309f, 0.313f), Metal = 0.95f, Smooth = 0.33f, Wear = Wear.Metal };
        internal static readonly Finish CastSteel = new() { Name = "cast steel", Colour = new(0.316f, 0.309f, 0.313f), Metal = 0.95f, Smooth = 0.33f, Wear = Wear.Metal, Pattern = CastPattern };
        internal static readonly Finish CastSteelHot = new() { Name = "cast steel, heat tinted", Colour = new(0.37f, 0.335f, 0.32f), Metal = 0.95f, Smooth = 0.3f, Wear = Wear.Metal, Pattern = CastPattern };
        internal static readonly Finish StructAlu = new() { Name = "aluminium, machined", Colour = new(0.61f, 0.61f, 0.625f), Metal = 1f, Smooth = 0.53f, Wear = Wear.Metal };
        internal static readonly Finish CastAlu = new() { Name = "cast aluminium", Colour = new(0.61f, 0.61f, 0.625f), Metal = 1f, Smooth = 0.53f, Wear = Wear.Metal, Pattern = CastPattern };
        /// <summary>Engines are bare structure metal: cast steel, RHA steel tubing, dark, fasteners, exhaust, brass, rubber,
        /// cast aluminium, polished, black.</summary>
        internal static readonly Finish YellowHose = new() { Name = "hose, orange-brown", Colour = new(0.52f, 0.2f, 0.06f), Smooth = 0.38f, Wear = Wear.Plastic };
        /// <summary>A woven wire screen: bright wires 16 mm apart (the atlas cannot hold a finer weave), dark between.</summary>
        internal static (float Mul, float Smooth, float Height) ScreenPattern(Vector2 uv)
        {
            const float pitch = 0.016f;
            float fu = uv.X / pitch, fv = uv.Y / pitch;
            float du = MathF.Abs(fu - MathF.Round(fu)), dv = MathF.Abs(fv - MathF.Round(fv));
            float wire = Math.Clamp(1f - (MathF.Min(du, dv) - 0.12f) / 0.1f, 0f, 1f);
            return (0.1f + 0.9f * wire, -0.25f * (1f - wire), 4f * wire - 3f);
        }
        internal static readonly Finish WireScreen = new() { Name = "wire screen", Colour = new(0.5f, 0.5f, 0.5f), Metal = 1f, Smooth = 0.5f, Wear = Wear.Metal, Pattern = ScreenPattern };
        internal static readonly Finish[] Turbine = { CastSteel, RhaSteel, DuctDark, Steel, HeatTint, Brass, Rubber, CastAlu, Polished, Bakelite, YellowHose, Stainless, WireScreen };
        /// <summary>Gasoline piston engines, V and inline (user, 2026-12-28): cast steel block, machined steel piping, dark,
        /// fasteners, cast steel exhaust manifold, brass, rubber, machined aluminium (valve cover, timing cover, small
        /// parts: the basic aluminium), polished, black, cast aluminium (head, intake), cast steel.</summary>
        /// <summary>Transmissions: every casting cast aluminium; steel shafts and levers, polished flanges.</summary>
        internal static readonly Finish[] Transmission = { CastAlu, RhaSteel, DuctDark, Steel, CastAlu, Brass, Rubber, CastAlu, Polished, Bakelite };
        /// <summary>Driveshafts: machined aluminium tube and flanges, cast aluminium joint housing.</summary>
        internal static readonly Finish[] Driveshaft = { StructAlu, RhaSteel, DuctDark, Steel, StructAlu, Brass, Rubber, CastAlu, Polished, Bakelite };
        internal static readonly Finish[] Piston = { CastSteel, RhaSteel, DuctDark, Steel, CastSteel, Brass, Rubber, StructAlu, Polished, Bakelite, CastAlu, CastSteel };
        /// <summary>The radial: as the others, but the block (sub 0) is cast aluminium; its intake pipes are cast steel.</summary>
        internal static readonly Finish[] PistonRadial = { CastAlu, RhaSteel, DuctDark, Steel, CastSteel, Brass, Rubber, StructAlu, Polished, Bakelite, CastAlu, CastSteel };
        internal static readonly Finish CastIron = new() { Name = "cast iron", Colour = new(0.40f, 0.385f, 0.37f), Metal = 0.7f, Smooth = 0.32f, Wear = Wear.Metal, Pattern = CastPattern };
        internal static readonly Finish[] Turbo = { CastIron, CastAlu, Steel, DuctDark, Polished, HeatTint, BlackPaint };
        internal static readonly Finish FilterMedia = new() { Name = "filter paper", Colour = new(0.80f, 0.76f, 0.62f), Smooth = 0.12f, Wear = Wear.Plastic };
        internal static readonly Finish[] AirFilter = { TankPaint, Steel, DuctDark, TankPaint, Polished, RadiatorAlu, FilterMedia };
        internal static readonly Finish IntercoolerCore = new() { Name = "intercooler core", Colour = new(0.06f, 0.06f, 0.065f), Metal = 0.3f, Smooth = 0.45f, Wear = Wear.PaintChip, Under = new(0.62f, 0.63f, 0.64f) };
        internal static readonly Finish[] Intercooler = { RadiatorAlu, IntercoolerCore, WeldBead, Brass, Rubber, Polished, Charcoal };
        internal static readonly Finish[] Radiator ={ RadiatorAlu, RadiatorCore, WeldBead, Brass, Rubber, Polished, Charcoal };
        internal static readonly Finish[] Battery = { GreyPlastic, BlackPaint, Steel, Aluminium, RedPlastic };
        internal static readonly Finish[] FcsMechanical = { GreyPlastic, Bakelite, Steel, Aluminium, LampRed, LampGreen, LampAmber, WhitePaint, Brass };
        internal static readonly Finish[] FcsElectronic = { GreyPaint, Bakelite, Steel, Aluminium, LampRed, LampGreen, LampAmber, WhitePaint, Brass };
        internal static readonly Finish[] Era = { EraPaint, EraSeam, Soot, EraBare, Scorch1, Scorch2, Scorch3, EraWeldSeam() };
        private static Finish EraWeldSeam() { var w = EraPaint.With(null, null); w.Name = "ERA weld seam"; w.Pattern = WeldPattern; return w; }
        internal static readonly Finish[] FcsDigital = Panel(Ivory);
        internal static readonly Finish[] DriverConsole = Panel(OlivePaint);
        internal static readonly Finish[] DriverPanel = Panel(PanelGrey);
        internal static readonly Finish[] Radio = Panel(OlivePaint);
        /// <summary>Outside the hull: the body takes the vehicle's paint, camo and grime (ModelLook paints it).</summary>
        internal static readonly Finish[] Smoke = Panel(EraPaint);
        internal static readonly Finish[] Extinguisher = Panel(OlivePaint);
        internal static readonly Finish[] LaserWarning = Panel(TankPaint);
        /// <summary>The APS rounds: a glossy red sampled from a photo of loaded Drozd launchers.</summary>
        internal static readonly Finish ApsRoundRed = new() { Name = "APS round red", Colour = new(0.69f, 0.18f, 0.22f), Smooth = 0.88f, Wear = Wear.PaintChip };
        internal static readonly Finish[] ApsOuter = ApsPanel();
        private static Finish[] ApsPanel() { var f = ApsControlFinishes(); f[Models.PanelKit.RedPaint] = ApsRoundRed; return f; }
        /// <summary>The APS control unit: the panel layout on tank paint; sub 12 is a painted weld seam (weld strip uv).</summary>
        internal static readonly Finish[] ApsControl = ApsControlFinishes();
        private static Finish[] ApsControlFinishes() { var f = Panel(TankPaint); var w = TankPaint.With(null, null); w.Name = "painted weld"; w.Pattern = WeldPattern; f[Models.PanelKit.Yellow] = w; return f; }
        internal static readonly Finish[] FuelTank = { Aluminium, Polished, Bakelite, WeldBead };
        // Autoloader: interior green-grey paint, red-oxide gear, dark shell green, grey plastic, copper bands, cream charge cases.
        internal static readonly Finish AutoloaderPaint = new() { Name = "interior green-grey", Colour = new(0.42f, 0.47f, 0.42f), Smooth = 0.45f, Wear = Wear.PaintChip };
        internal static readonly Finish RedOxide = new() { Name = "red oxide primer", Colour = new(0.38f, 0.12f, 0.07f), Smooth = 0.35f, Wear = Wear.PaintChip };
        internal static readonly Finish ShellGreen = new() { Name = "shell green", Colour = new(0.16f, 0.19f, 0.13f), Smooth = 0.5f, Wear = Wear.PaintChip };
        internal static readonly Finish Copper = new() { Name = "copper", Colour = new(0.72f, 0.40f, 0.24f), Metal = 1f, Smooth = 0.6f, Wear = Wear.Metal };
        internal static readonly Finish ChargeCase = new() { Name = "combustible case", Colour = new(0.70f, 0.66f, 0.52f), Smooth = 0.25f, Wear = Wear.Plastic };
        internal static readonly Finish SovietBlueGreen = new() { Name = "Soviet interior blue-green", Colour = new(0.43f, 0.64f, 0.61f), Smooth = 0.5f, Wear = Wear.PaintChip };
        internal static readonly Finish[] Autoloader = { AutoloaderPaint, Bakelite, Steel, DarkGrey, RedOxide, ShellGreen, GreyPlastic, WhitePaint, Copper, ScreenGlass, ScreenSymbol, OlivePaint, YellowPaint, Glass, Rubber, ChargeCase, RedPaint, SovietBlueGreen };

        /// <summary>The PanelKit layout (sub 0 the body).</summary>
        private static Finish[] Panel(Finish body) => new[] { body, Bakelite, Steel, DarkGrey, LampRed, LampGreen, LampAmber, WhitePaint, Brass, ScreenGlass, ScreenSymbol, OlivePaint, YellowPaint, Glass, Rubber, LightGrey, RedPaint };

        /// <summary>The baked maps of one model. Rows run bottom-up (texture v = (row + 0.5) / Size), RGBA bytes.</summary>
        internal sealed class Maps
        {
            internal int Size;
            internal float TexelsPerMetre;
            internal Vector2[] UV;                       // atlas uv per mesh vertex
            internal byte[] Base, Arm, Normal, Dpm;
        }

        internal const float WearRadius = 0.006f;     // metres from a sharp edge over which wear fades in
        private const float SharpCos = 0.82f;          // faces meeting at more than ~35 degrees make a sharp edge
        private const float AoDistance = 0.06f;
        private const int Pad = 2;

        // ------------------------------------------------------------------ unwrap

        /// <summary>The charts Unwrap packed: per triangle its chart; per chart its uv origin (metres), whether it was
        /// turned, its packed corner and extent (texels). Lets a lower LOD of the same surface reuse the atlas.</summary>
        internal sealed class Charts
        {
            internal int[] Of;
            internal Vector2[] Lo, At, Ext;
            internal bool[] Turn;
            internal float Scale;
            internal int Size;

            /// <summary>Atlas uv of a uv (metres) on chart c, kept inside the chart's packed rectangle.</summary>
            internal Vector2 Map(int c, Vector2 uvMetres)
            {
                var d = uvMetres - Lo[c];
                if (Turn[c]) d = new Vector2(d.Y, d.X);
                var px = Vector2.Clamp(At[c] + d * Scale, At[c], At[c] + Ext[c] * Scale);
                return px / Size;
            }
        }

        /// <summary>Atlas uv for every vertex of m (charts packed into size x size texels).</summary>
        internal static Vector2[] Unwrap(Mesh m, int size, out float texelsPerMetre) => Unwrap(m, size, out texelsPerMetre, out _);

        internal static Vector2[] Unwrap(Mesh m, int size, out float texelsPerMetre, out Charts charts)
        {
            int tris = m.T.Count / 3;
            var parent = new int[tris];
            for (int i = 0; i < tris; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }

            // Vertices with the same position and uv are one; an edge seen twice joins its two triangles.
            var ids = new Dictionary<(int, int, int, int, int), int>();
            int Id(int v)
            {
                var p = m.P[v] * 20000f; var u = m.UV[v] * 20000f;
                var k = ((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z), (int)MathF.Round(u.X), (int)MathF.Round(u.Y));
                if (!ids.TryGetValue(k, out int id)) ids[k] = id = ids.Count;
                return id;
            }
            var vid = new int[m.P.Count];
            for (int v = 0; v < vid.Length; v++) vid[v] = Id(v);
            var fn = new Vector3[tris];
            for (int t = 0; t < tris; t++) { var c = Vector3.Cross(m.P[m.T[3 * t + 1]] - m.P[m.T[3 * t]], m.P[m.T[3 * t + 2]] - m.P[m.T[3 * t]]); fn[t] = c.LengthSquared() > 1e-24f ? Vector3.Normalize(c) : Vector3.Zero; }
            var seen = new Dictionary<(int, int), int>();
            for (int t = 0; t < tris; t++)
                for (int e = 0; e < 3; e++)
                {
                    int a = vid[m.T[3 * t + e]], b = vid[m.T[3 * t + (e + 1) % 3]];
                    var key = a < b ? (a, b) : (b, a);
                    if (seen.TryGetValue(key, out int o)) { if (Vector3.Dot(fn[o], fn[t]) > 0f) { int ra = Find(o), rb = Find(t); if (ra != rb) parent[ra] = rb; } }   // faces turned against each other would overlap
                    else seen[key] = t;
                }

            // Charts and their uv bounds (metres); a tall chart is turned to lie flat.
            var chartOf = new int[tris];
            var index = new Dictionary<int, int>();
            var lo = new List<Vector2>(); var hi = new List<Vector2>();
            for (int t = 0; t < tris; t++)
            {
                int r = Find(t);
                if (!index.TryGetValue(r, out int c)) { index[r] = c = lo.Count; lo.Add(new Vector2(float.MaxValue)); hi.Add(new Vector2(float.MinValue)); }
                chartOf[t] = c;
                for (int k = 0; k < 3; k++) { var u = m.UV[m.T[3 * t + k]]; lo[c] = Vector2.Min(lo[c], u); hi[c] = Vector2.Max(hi[c], u); }
            }
            int n = lo.Count;
            var turn = new bool[n];
            var ext = new Vector2[n];
            for (int c = 0; c < n; c++) { var d = hi[c] - lo[c]; turn[c] = d.Y > d.X; ext[c] = turn[c] ? new Vector2(d.Y, d.X) : d; }
            var order = new int[n];
            for (int c = 0; c < n; c++) order[c] = c;
            Array.Sort(order, (a, b) => ext[b].Y.CompareTo(ext[a].Y));

            // The largest density that packs.
            var at = new Vector2[n];
            bool Pack(float s, bool keep)
            {
                int x = 0, y = 0, shelf = 0;
                foreach (int c in order)
                {
                    int w = (int)MathF.Ceiling(ext[c].X * s) + 2 * Pad + 1, h = (int)MathF.Ceiling(ext[c].Y * s) + 2 * Pad + 1;
                    if (w > size) return false;
                    if (x + w > size) { x = 0; y += shelf; shelf = 0; }
                    if (y + h > size) return false;
                    if (keep) at[c] = new Vector2(x + Pad + 0.5f, y + Pad + 0.5f);
                    x += w; shelf = Math.Max(shelf, h);
                }
                return true;
            }
            float slo = 1f, shi = 200000f;
            for (int it = 0; it < 40; it++) { float mid = (slo + shi) * 0.5f; if (Pack(mid, false)) slo = mid; else shi = mid; }
            Pack(slo, true);
            texelsPerMetre = slo;

            var uv = new Vector2[m.P.Count];
            for (int t = 0; t < tris; t++)
            {
                int c = chartOf[t];
                for (int k = 0; k < 3; k++)
                {
                    int v = m.T[3 * t + k];
                    var d = m.UV[v] - lo[c];
                    if (turn[c]) d = new Vector2(d.Y, d.X);
                    uv[v] = (at[c] + d * slo) / size;
                }
            }
            charts = new Charts { Of = chartOf, Lo = lo.ToArray(), At = at, Ext = ext, Turn = turn, Scale = slo, Size = size };
            return uv;
        }

        // ------------------------------------------------------------------ bake

        /// <summary>Unwraps and bakes m; finishes are by m.Sub. rays: ambient occlusion samples per texel.</summary>
        internal static Maps Run(Mesh m, Finish[] finishes, int size, int rays = 32, int seed = 1)
        {
            var uv = Unwrap(m, size, out float tpm);
            return Run(m, uv, tpm, finishes, size, rays, seed);
        }

        /// <summary>Bakes m onto a given atlas (uv per vertex, texelsPerMetre as Unwrap gave it).</summary>
        internal static Maps Run(Mesh m, Vector2[] uv, float tpm, Finish[] finishes, int size, int rays = 32, int seed = 1)
        {
            int tris = m.T.Count / 3, texels = size * size;
            var tri = new int[texels];
            var bary = new Vector2[texels];
            Array.Fill(tri, -1);

            // Which triangle covers each texel (texel centres, triangles grown by half a texel so edges are covered).
            // Two passes: every triangle claims the texels it covers (a hair of tolerance, so a texel centre on an
            // edge shared inside a chart is not left to a neighbouring chart), then the leftovers go to the nearest.
            for (int pass = 0; pass < 2; pass++)
            for (int t = 0; t < tris; t++)
            {
                Vector2 a = uv[m.T[3 * t]] * size, b = uv[m.T[3 * t + 1]] * size, c = uv[m.T[3 * t + 2]] * size;
                float area = Cross(b - a, c - a);
                if (MathF.Abs(area) < 1e-9f) continue;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 1)), x1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X)) + 1));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 1)), y1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + 1));
                float grow = 0.7f / MathF.Sqrt(MathF.Abs(area));   // about half a texel in barycentric terms
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        // w1: weight of b, w2: weight of c
                        float w1 = Cross(c - a, p - a) / Cross(c - a, b - a), w2 = Cross(b - a, p - a) / area;
                        float w0 = 1f - w1 - w2;
                        float eps = 0.02f * grow;
                        bool inside = w0 >= -eps && w1 >= -eps && w2 >= -eps;
                        int i = y * size + x;
                        if (pass == 0) { if (inside && tri[i] < 0) { tri[i] = t; bary[i] = new Vector2(Math.Clamp(w1, 0f, 1f), Math.Clamp(w2, 0f, 1f)); } }
                        else if (tri[i] < 0 && w0 >= -grow && w1 >= -grow && w2 >= -grow)
                        { tri[i] = t; bary[i] = new Vector2(Math.Clamp(w1, 0f, 1f), Math.Clamp(w2, 0f, 1f)); }
                    }
            }

            var face = new Vector3[tris];
            for (int t = 0; t < tris; t++)
            {
                Vector3 a = m.P[m.T[3 * t]], b = m.P[m.T[3 * t + 1]], c = m.P[m.T[3 * t + 2]];
                var nn = Vector3.Cross(b - a, c - a);
                face[t] = nn.LengthSquared() > 1e-20f ? Vector3.Normalize(nn) : Vector3.UnitY;
            }
            var bvh = new Bvh(m);
            // A kit of stacked pieces holds one copy of the repeated piece. Whatever varies along it has to come round
            // to where it began, or every copy shows a line where it meets the next: the repeated piece is lit among
            // copies of itself, and its noise and cast skin are cross-faded to repeat once per piece.
            Bvh bvhMid = null; float j0 = 0f, j1 = 0f, jl = 0f;
            if (m.JointZ != null && m.JointZ.Length == 2)
            {
                j0 = m.JointZ[0]; j1 = m.JointZ[1]; jl = j1 - j0;
                var tile = new Mesh();
                for (int t = 0; t < tris; t++)
                {
                    Vector3 a = m.P[m.T[3 * t]], b = m.P[m.T[3 * t + 1]], c = m.P[m.T[3 * t + 2]];
                    float cz = (a.Z + b.Z + c.Z) / 3f;
                    if (cz <= j0 || cz >= j1) continue;
                    for (int k = -1; k <= 1; k++)
                    {
                        var o = new Vector3(0f, 0f, k * jl);
                        tile.T.Add(tile.P.Count); tile.P.Add(a + o); tile.T.Add(tile.P.Count); tile.P.Add(b + o); tile.T.Add(tile.P.Count); tile.P.Add(c + o);
                    }
                }
                if (tile.T.Count > 0) bvhMid = new Bvh(tile); else jl = 0f;
            }
            var edges = new EdgeGrid(m, face);

            var baseC = new Vector3[texels]; var rough = new float[texels]; var metal = new float[texels];
            var ao = new float[texels]; var height = new float[texels]; var wearG = new float[texels]; var paint = new float[texels]; var grime = new float[texels];
            var have = new bool[texels];

            Parallel.For(0, size, y =>
            {
                var rng = new Random(seed * 7919 + y);
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x, t = tri[i];
                    if (t < 0) continue;
                    float w1 = MathF.Max(0f, bary[i].X), w2 = MathF.Max(0f, bary[i].Y), w0 = MathF.Max(0f, 1f - bary[i].X - bary[i].Y);
                    { float ws = w0 + w1 + w2; w0 /= ws; w1 /= ws; w2 /= ws; }   // a texel centre just outside its triangle samples the triangle's edge, not the air beside it
                    int ia = m.T[3 * t], ib = m.T[3 * t + 1], ic = m.T[3 * t + 2];
                    var p = m.P[ia] * w0 + m.P[ib] * w1 + m.P[ic] * w2;
                    var nrm = m.N[ia] * w0 + m.N[ib] * w1 + m.N[ic] * w2;
                    nrm = nrm.LengthSquared() > 1e-12f ? Vector3.Normalize(nrm) : face[t];
                    var muv = m.UV[ia] * w0 + m.UV[ib] * w1 + m.UV[ic] * w2;   // metres, chart-local
                    var f = finishes[Math.Clamp(m.Sub[t], 0, finishes.Length - 1)];

                    var from = p;
                    if (m.JointZ != null)
                    {
                        // Right at a joint plane the neighbouring kit piece is the wrong company: a buried face would read
                        // open along its last row of texels, a pale line round every stacked piece. Sample 4 mm inside.
                        const float inside = 0.004f;
                        float cz = (m.P[ia].Z + m.P[ib].Z + m.P[ic].Z) / 3f;
                        foreach (float jz in m.JointZ)
                            if (MathF.Abs(p.Z - jz) < inside) from.Z = jz + (cz >= jz ? inside : -inside);
                    }
                    float tz = (m.P[ia].Z + m.P[ib].Z + m.P[ic].Z) / 3f;
                    bool mid = jl > 0f && tz > j0 && tz < j1, after = jl > 0f && tz >= j1;
                    float lap = mid ? Math.Clamp((p.Z - j0) / jl, 0f, 1f) : 0f;
                    var back = new Vector3(0f, 0f, jl);
                    float occ = Occlusion(mid ? bvhMid : bvh, from + face[t] * 0.0004f, nrm, rays, rng, face[t]);
                    float edge = edges.Proximity(p, face[t]);
                    float scratch = Scratches(muv, seed + m.Sub[t] * 31);
                    float broad = after ? Fbm((p - back) * 40f, seed) : mid ? Fbm(p * 40f, seed) * (1f - lap) + Fbm((p - back) * 40f, seed) * lap : Fbm(p * 40f, seed);
                    float fine = Fbm(p * 400f, seed + 5);
                    float s = Math.Clamp(MathF.Pow(edge, 1.4f) * 1.05f + (broad - 0.5f) * 0.35f + scratch * 0.55f, 0f, 1f);
                    float rubbed = f.WearBoost != null ? f.WearBoost(p, nrm) : 0f;    // rubbed parts: worn through first, polished bright
                    if (rubbed > 0f) s = Math.Clamp(s + rubbed * (0.75f + 0.5f * broad), 0f, 1f);

                    Vector3 col = Linear(f.Colour); float sm = f.Smooth, me = f.Metal, h = 0f;
                    if (f.BaseLayer != null) { var bl = f.BaseLayer(muv); col = Linear(bl.Colour); sm = bl.Smooth; me = bl.Metal; }
                    Vector3 under = Linear(f.Under) * (0.92f + 0.16f * fine);
                    switch (f.Wear)
                    {
                        case Wear.PaintChip when f.TankPaint:
                            col = Vector3.Lerp(under, Linear(new Vector3(0.60f, 0.60f, 0.62f)) * (0.92f + 0.16f * fine), rubbed * 0.85f);
                            sm = 0.55f - 0.1f * fine + 0.22f * rubbed; me = 0.6f + 0.3f * rubbed;   // what the paint wears through to
                            h = -0.3f * scratch;
                            break;
                        case Wear.PaintChip:
                        {
                            float chip = Smooth(0.70f, 0.78f, s);                          // a fixed, used look
                            col = Vector3.Lerp(col * (0.97f + 0.06f * broad) + new Vector3(0.02f) * scratch, under, chip);
                            sm = Lerp(sm - 0.25f * scratch, 0.55f, chip); me = Lerp(0f, 0.6f, chip);
                            h = -chip * 0.6f - 0.3f * scratch;
                            break;
                        }
                        case Wear.Plastic:
                        {
                            float scuff = Smooth(0.45f, 0.95f, s);
                            col = col * (0.96f + 0.08f * broad) + new Vector3(0.05f) * scuff + new Vector3(0.03f) * scratch;
                            sm = sm - 0.15f * scuff - 0.2f * scratch + 0.04f * (fine - 0.5f);
                            h = -0.4f * scratch + 0.05f * (fine - 0.5f);
                            break;
                        }
                        case Wear.Metal:
                        {
                            float rub = Smooth(0.5f, 1f, s), cavity = 1f - occ;
                            col = col * (0.94f + 0.1f * broad) * (1f - 0.35f * cavity) * (1f + 0.12f * rub + 0.06f * scratch);
                            sm = sm + 0.15f * rub - 0.15f * scratch - 0.1f * cavity + 0.04f * (fine - 0.5f);
                            h = -0.4f * scratch + 0.08f * (fine - 0.5f);
                            break;
                        }
                        case Wear.Glass:
                            sm = sm - 0.3f * scratch * 0.4f;
                            break;
                    }

                    if (f.Pattern != null)
                    {
                        var pt = f.Pattern(muv);
                        if (mid || after)
                        {
                            // Planar uv carries z in u on faces that look along x, in v on faces that look along y.
                            var fa = Vector3.Abs(face[t]);
                            var shift = fa.X >= fa.Y && fa.X >= fa.Z ? new Vector2(jl, 0f) : fa.Y >= fa.Z ? new Vector2(0f, jl) : Vector2.Zero;
                            var pb = f.Pattern(muv - shift);
                            float k = after ? 1f : lap;
                            pt = (pt.Mul + (pb.Mul - pt.Mul) * k, pt.Smooth + (pb.Smooth - pt.Smooth) * k, pt.Height + (pb.Height - pt.Height) * k);
                        }
                        col *= pt.Mul; sm += pt.Smooth; h += pt.Height;
                    }
                    if (f.Surface != null) { var su = f.Surface(muv, p, nrm); col = Linear(su.Colour) * (0.9f + 0.1f * occ); sm = su.Smooth; me = 0f; h = su.Height; }
                    baseC[i] = col; rough[i] = 1f - Math.Clamp(sm, 0.02f, 0.98f); metal[i] = Math.Clamp(me, 0f, 1f);
                    ao[i] = occ; height[i] = h; wearG[i] = f.TankPaint ? s : 0f; paint[i] = f.TankPaint ? f.PaintMask : 0f;
                    float settled = f.GrimeBoost != null ? f.GrimeBoost(p, nrm) * (0.8f + 0.4f * broad) : 0f;   // where dirt settles first
                    grime[i] = f.Grime ? Math.Clamp(1.2f * (1f - occ) + 0.25f * (broad - 0.5f) + 0.1f * (fine - 0.5f) - 0.02f + settled, 0f, 1f) : 0f;
                    have[i] = true;
                }
            });

            // Normals from the height field, within a chart (neighbours of the same chart only).
            var nx = new float[texels]; var ny = new float[texels];
            float depth = 0.00012f * tpm;     // full height step: 0.12 mm, in texels
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (!have[i]) continue;
                    float H(int xx, int yy) { int j = yy * size + xx; return xx >= 0 && yy >= 0 && xx < size && yy < size && have[j] ? height[j] : height[i]; }
                    float dx = (H(x + 1, y) - H(x - 1, y)) * 0.5f * depth, dy = (H(x, y + 1) - H(x, y - 1)) * 0.5f * depth;
                    var v = Vector3.Normalize(new Vector3(-dx, -dy, 1f));
                    nx[i] = v.X; ny[i] = v.Y;
                }

            // Grow every chart outward so filtering and mips do not pick up the empty atlas.
            for (int pass = 0; pass < Pad + 3; pass++)
            {
                var grown = (bool[])have.Clone();
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int i = y * size + x;
                        if (have[i]) continue;
                        int cnt = 0; Vector3 c = default; float r = 0, me = 0, a = 0, g = 0, pm = 0, gr = 0, ux = 0, uy = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int xx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), yy = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                            if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
                            int j = yy * size + xx;
                            if (!have[j]) continue;
                            cnt++; c += baseC[j]; r += rough[j]; me += metal[j]; a += ao[j]; g += wearG[j]; pm += paint[j]; gr += grime[j]; ux += nx[j]; uy += ny[j];
                        }
                        if (cnt == 0) continue;
                        baseC[i] = c / cnt; rough[i] = r / cnt; metal[i] = me / cnt; ao[i] = a / cnt; wearG[i] = g / cnt; paint[i] = pm / cnt; grime[i] = gr / cnt; nx[i] = ux / cnt; ny[i] = uy / cnt;
                        grown[i] = true;
                    }
                have = grown;
            }

            // Then carry the nearest chart's values over the rest of the atlas (along rows, then columns), so no mip or
            // filter ever blends a chart's edge with an empty, lighter background: that showed as a pale outline round
            // every dark part (user, 2026-12-28).
            {
                void Copy(int i, int j) { baseC[i] = baseC[j]; rough[i] = rough[j]; metal[i] = metal[j]; ao[i] = ao[j]; wearG[i] = wearG[j]; paint[i] = paint[j]; grime[i] = grime[j]; nx[i] = 0f; ny[i] = 0f; }
                var filled = (bool[])have.Clone();
                for (int y = 0; y < size; y++)
                {
                    int last = -1;
                    for (int x = 0; x < size; x++) { int i = y * size + x; if (have[i]) last = i; else if (last >= 0) { Copy(i, last); filled[i] = true; } }
                    last = -1;
                    for (int x = size - 1; x >= 0; x--) { int i = y * size + x; if (have[i]) last = i; else if (last >= 0 && !filled[i]) { Copy(i, last); filled[i] = true; } }
                }
                for (int x = 0; x < size; x++)
                {
                    int last = -1;
                    for (int y = 0; y < size; y++) { int i = y * size + x; if (filled[i]) last = i; else if (last >= 0) { Copy(i, last); } }
                    last = -1;
                    for (int y = size - 1; y >= 0; y--) { int i = y * size + x; if (filled[i]) last = i; else if (last >= 0) { Copy(i, last); filled[i] = true; } }
                }
                for (int i = 0; i < texels; i++) have[i] = true;
            }

            if (Environment.GetEnvironmentVariable("BAKE_DEBUG") == "1")
            {
                var sum = new Dictionary<int, (double Ao, int N, int Dark)>();
                for (int i = 0; i < texels; i++) { if (tri[i] < 0) continue; int sb = m.Sub[tri[i]]; sum.TryGetValue(sb, out var v); sum[sb] = (v.Ao + ao[i], v.N + 1, v.Dark + (ao[i] < 0.15f ? 1 : 0)); }
                foreach (var kv in sum) Console.WriteLine($"  sub {kv.Key} ({finishes[Math.Clamp(kv.Key, 0, finishes.Length - 1)].Name}): {kv.Value.N} texels, ao {kv.Value.Ao / kv.Value.N:0.00}, dark {100 * kv.Value.Dark / kv.Value.N}%");
            }
            var maps = new Maps { Size = size, TexelsPerMetre = tpm, UV = uv, Base = new byte[texels * 4], Arm = new byte[texels * 4], Normal = new byte[texels * 4], Dpm = new byte[texels * 4] };
            for (int i = 0; i < texels; i++)
            {
                if (!have[i]) { nx[i] = 0; ny[i] = 0; ao[i] = 1; rough[i] = 0.5f; baseC[i] = new Vector3(0.1f); }
                var sc = new Vector3(Srgb(baseC[i].X), Srgb(baseC[i].Y), Srgb(baseC[i].Z));
                Put(maps.Base, i, sc.X, sc.Y, sc.Z, 1f);
                Put(maps.Arm, i, ao[i], rough[i], metal[i], 1f);
                float nz = MathF.Sqrt(Math.Max(0f, 1f - nx[i] * nx[i] - ny[i] * ny[i]));
                Put(maps.Normal, i, 1f, ny[i] * 0.5f + 0.5f, nz * 0.5f + 0.5f, nx[i] * 0.5f + 0.5f);
                Put(maps.Dpm, i, grime[i], wearG[i], paint[i], 1f);
            }
            return maps;
        }

        // ------------------------------------------------------------------ pieces

        private static float Occlusion(Bvh bvh, Vector3 o, Vector3 n, int rays, Random rng, Vector3 faceN = default)
        {
            if (rays <= 0) return 1f;
            var t1 = MathF.Abs(n.X) < 0.9f ? Vector3.Normalize(Vector3.Cross(n, Vector3.UnitX)) : Vector3.Normalize(Vector3.Cross(n, Vector3.UnitY));
            var t2 = Vector3.Cross(n, t1);
            float rot = (float)rng.NextDouble();
            float hit = 0f;
            for (int k = 0; k < rays; k++)
            {
                // Cosine-weighted, stratified on a spiral, turned per texel.
                float u = (k + (float)rng.NextDouble()) / rays, a = 2f * MathF.PI * (k * 0.618034f + rot);
                float r = MathF.Sqrt(u);
                var d = t1 * (r * MathF.Cos(a)) + t2 * (r * MathF.Sin(a)) + n * MathF.Sqrt(Math.Max(0f, 1f - u));
                // A ray that dips under the texel's own flat face (the smooth normal leans off it on a faceted round) would
                // hit the facet next door at once: a false shadow everywhere but at open ends, which showed as pale rings.
                if (faceN != default && Vector3.Dot(d, faceN) < 0.05f) continue;
                float t = bvh.Cast(o, d, AoDistance);
                if (t < AoDistance) hit += 1f - 0.6f * (t / AoDistance);
            }
            return Math.Clamp(1f - hit / rays, 0f, 1f);
        }

        /// <summary>Light random scratches in chart uv (metres): 0 none, 1 deep.</summary>
        private static float Scratches(Vector2 uv, int seed)
        {
            const float cell = 0.02f;
            int cx = (int)MathF.Floor(uv.X / cell), cy = (int)MathF.Floor(uv.Y / cell);
            float best = 0f;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    uint h = Hash((uint)(cx + dx), (uint)(cy + dy), (uint)seed);
                    int count = (int)(h % 3u);
                    for (int s = 0; s < count; s++)
                    {
                        h = Hash(h, (uint)s, 17u);
                        var c = new Vector2((cx + dx + (h & 0xFF) / 255f) * cell, (cy + dy + ((h >> 8) & 0xFF) / 255f) * cell);
                        float ang = ((h >> 16) & 0xFF) / 255f * MathF.PI, len = 0.004f + ((h >> 24) & 0xFF) / 255f * 0.018f;
                        var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                        var rel = uv - c;
                        float along = Math.Clamp(Vector2.Dot(rel, dir), -len, len);
                        float dist = (rel - dir * along).Length();
                        float w = 0.00018f + 0.0001f * ((h >> 4) & 3);
                        float v = Math.Clamp(1f - dist / w, 0f, 1f) * (1f - MathF.Abs(along) / len * 0.6f) * (0.4f + 0.6f * ((h >> 12) & 0xF) / 15f);
                        best = MathF.Max(best, v);
                    }
                }
            return best;
        }

        private static uint Hash(uint a, uint b, uint c)
        {
            uint h = a * 0x8DA6B343u ^ b * 0xD8163841u ^ c * 0xCB1AB31Fu;
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return h;
        }

        private static float Noise(Vector3 p, int seed)
        {
            int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
            float fx = p.X - x, fy = p.Y - y, fz = p.Z - z;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float V(int i, int j, int k) => (Hash((uint)(x + i), (uint)(y + j), (uint)(z + k) ^ (uint)seed * 2654435761u) & 0xFFFF) / 65535f;
            float a = Lerp(Lerp(V(0, 0, 0), V(1, 0, 0), fx), Lerp(V(0, 1, 0), V(1, 1, 0), fx), fy);
            float b = Lerp(Lerp(V(0, 0, 1), V(1, 0, 1), fx), Lerp(V(0, 1, 1), V(1, 1, 1), fx), fy);
            return Lerp(a, b, fz);
        }

        private static float Fbm(Vector3 p, int seed) => Noise(p, seed) * 0.5f + Noise(p * 2.03f, seed + 1) * 0.3f + Noise(p * 4.1f, seed + 2) * 0.2f;

        /// <summary>Sharp edges of the mesh in a grid: how close a point is to one bounding its own face.</summary>
        private sealed class EdgeGrid
        {
            private const float Cell = 0.01f;
            private readonly Dictionary<(int, int, int), List<int>> cells = new();
            private readonly List<(Vector3 A, Vector3 B, Vector3 N1, Vector3 N2)> segs = new();

            internal EdgeGrid(Mesh m, Vector3[] face)
            {
                var ids = new Dictionary<(int, int, int), int>();
                int Id(Vector3 p) { var k = ((int)MathF.Round(p.X * 20000f), (int)MathF.Round(p.Y * 20000f), (int)MathF.Round(p.Z * 20000f)); if (!ids.TryGetValue(k, out int id)) ids[k] = id = ids.Count; return id; }
                var byEdge = new Dictionary<(int, int), List<int>>();
                int tris = m.T.Count / 3;
                for (int t = 0; t < tris; t++)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = Id(m.P[m.T[3 * t + e]]), b = Id(m.P[m.T[3 * t + (e + 1) % 3]]);
                        if (a == b) continue;
                        var key = a < b ? (a, b) : (b, a);
                        if (!byEdge.TryGetValue(key, out var l)) byEdge[key] = l = new List<int>(2);
                        l.Add(3 * t + e);
                    }
                foreach (var l in byEdge.Values)
                {
                    int t0 = l[0] / 3;
                    Vector3 n1 = face[t0], n2;
                    if (l.Count == 1) continue;   // an open edge: a marking laid on a face, or a thin sheet
                    {
                        // The sharpest pair along this edge.
                        n2 = face[l[1] / 3];
                        for (int k = 2; k < l.Count; k++) if (Vector3.Dot(n1, face[l[k] / 3]) < Vector3.Dot(n1, n2)) n2 = face[l[k] / 3];
                        if (Vector3.Dot(n1, n2) > SharpCos) continue;
                    }
                    int c = l[0];
                    if (m.JointZ != null)
                    {
                        // An edge lying in a plane where stacked pieces butt is inside the finished part, not a corner that wears.
                        Vector3 ja = m.P[m.T[c]], jb = m.P[m.T[(c / 3) * 3 + (c % 3 + 1) % 3]];
                        bool onJoint = false;
                        foreach (float jz in m.JointZ) if (MathF.Abs(ja.Z - jz) < 0.001f && MathF.Abs(jb.Z - jz) < 0.001f) onJoint = true;
                        if (onJoint) continue;
                    }
                    Vector3 a = m.P[m.T[c]], b = m.P[m.T[(c / 3) * 3 + (c % 3 + 1) % 3]];
                    int s = segs.Count;
                    segs.Add((a, b, n1, n2));
                    float len = Vector3.Distance(a, b);
                    int steps = Math.Max(1, (int)MathF.Ceiling(len / (Cell * 0.5f)));
                    var done = new HashSet<(int, int, int)>();
                    for (int k = 0; k <= steps; k++)
                    {
                        var p = Vector3.Lerp(a, b, k / (float)steps);
                        var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));
                        if (!done.Add(key)) continue;
                        if (!cells.TryGetValue(key, out var cl)) cells[key] = cl = new List<int>();
                        cl.Add(s);
                    }
                }
            }

            /// <summary>1 on a sharp edge of the face (normal n) the point lies on, fading to 0 at WearRadius.</summary>
            internal float Proximity(Vector3 p, Vector3 n)
            {
                int cx = (int)MathF.Floor(p.X / Cell), cy = (int)MathF.Floor(p.Y / Cell), cz = (int)MathF.Floor(p.Z / Cell);
                float best = WearRadius;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (!cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var l)) continue;
                            foreach (int s in l)
                            {
                                var e = segs[s];
                                if (Vector3.Dot(n, e.N1) < 0.9f && Vector3.Dot(n, e.N2) < 0.9f) continue;   // not an edge of this face
                                var ab = e.B - e.A;
                                float t = Math.Clamp(Vector3.Dot(p - e.A, ab) / Math.Max(1e-12f, ab.LengthSquared()), 0f, 1f);
                                float d = Vector3.Distance(p, e.A + ab * t);
                                if (d < best) best = d;
                            }
                        }
                return 1f - best / WearRadius;
            }
        }

        /// <summary>A bounding volume hierarchy over the mesh's triangles, for occlusion rays.</summary>
        private sealed class Bvh
        {
            private readonly Vector3[] a, e1, e2;
            private readonly int[] order;
            private readonly List<(Vector3 Lo, Vector3 Hi, int Left, int Right, int Start, int Count)> nodes = new();

            internal Bvh(Mesh m)
            {
                int n = m.T.Count / 3;
                a = new Vector3[n]; e1 = new Vector3[n]; e2 = new Vector3[n];
                var cen = new Vector3[n]; var lo = new Vector3[n]; var hi = new Vector3[n];
                order = new int[n];
                for (int t = 0; t < n; t++)
                {
                    Vector3 p0 = m.P[m.T[3 * t]], p1 = m.P[m.T[3 * t + 1]], p2 = m.P[m.T[3 * t + 2]];
                    a[t] = p0; e1[t] = p1 - p0; e2[t] = p2 - p0;
                    lo[t] = Vector3.Min(p0, Vector3.Min(p1, p2)); hi[t] = Vector3.Max(p0, Vector3.Max(p1, p2));
                    cen[t] = (lo[t] + hi[t]) * 0.5f; order[t] = t;
                }
                Build(0, n, cen, lo, hi);
            }

            private int Build(int start, int count, Vector3[] cen, Vector3[] lo, Vector3[] hi)
            {
                Vector3 l = new(float.MaxValue), h = new(float.MinValue), cl = new(float.MaxValue), ch = new(float.MinValue);
                for (int i = start; i < start + count; i++) { int t = order[i]; l = Vector3.Min(l, lo[t]); h = Vector3.Max(h, hi[t]); cl = Vector3.Min(cl, cen[t]); ch = Vector3.Max(ch, cen[t]); }
                int me = nodes.Count;
                nodes.Add((l, h, -1, -1, start, count));
                if (count <= 4) return me;
                var d = ch - cl;
                int axis = d.X > d.Y && d.X > d.Z ? 0 : d.Y > d.Z ? 1 : 2;
                float Key(int t) => axis == 0 ? cen[t].X : axis == 1 ? cen[t].Y : cen[t].Z;
                Array.Sort(order, start, count, Comparer<int>.Create((x, y) => Key(x).CompareTo(Key(y))));
                int half = count / 2;
                int left = Build(start, half, cen, lo, hi);
                int right = Build(start + half, count - half, cen, lo, hi);
                nodes[me] = (l, h, left, right, start, count);
                return me;
            }

            /// <summary>Distance to the first hit along d (unit), or max.</summary>
            internal float Cast(Vector3 o, Vector3 d, float max)
            {
                var inv = new Vector3(1f / (MathF.Abs(d.X) > 1e-9f ? d.X : 1e-9f), 1f / (MathF.Abs(d.Y) > 1e-9f ? d.Y : 1e-9f), 1f / (MathF.Abs(d.Z) > 1e-9f ? d.Z : 1e-9f));
                Span<int> stack = stackalloc int[64];
                int sp = 0; stack[sp++] = 0;
                float best = max;
                while (sp > 0)
                {
                    var nd = nodes[stack[--sp]];
                    var t0 = (nd.Lo - o) * inv; var t1 = (nd.Hi - o) * inv;
                    var tmin = Vector3.Min(t0, t1); var tmax = Vector3.Max(t0, t1);
                    float enter = MathF.Max(MathF.Max(tmin.X, tmin.Y), MathF.Max(tmin.Z, 0f)), exit = MathF.Min(MathF.Min(tmax.X, tmax.Y), MathF.Min(tmax.Z, best));
                    if (enter > exit) continue;
                    if (nd.Left < 0)
                    {
                        for (int i = nd.Start; i < nd.Start + nd.Count; i++)
                        {
                            int t = order[i];
                            var p = Vector3.Cross(d, e2[t]);
                            float det = Vector3.Dot(e1[t], p);
                            if (MathF.Abs(det) < 1e-12f) continue;
                            float f = 1f / det;
                            var s = o - a[t];
                            float u = Vector3.Dot(s, p) * f;
                            if (u < 0f || u > 1f) continue;
                            var q = Vector3.Cross(s, e1[t]);
                            float v = Vector3.Dot(d, q) * f;
                            if (v < 0f || u + v > 1f) continue;
                            float dist = Vector3.Dot(e2[t], q) * f;
                            if (dist > 1e-5f && dist < best) best = dist;
                        }
                    }
                    else if (sp < 62)
                    {
                        stack[sp++] = nd.Left;
                        stack[sp++] = nd.Right;
                    }
                }
                return best;
            }
        }

        // ------------------------------------------------------------------ helpers

        private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }
        internal static float Linear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
        internal static float Srgb(float l) { l = Math.Clamp(l, 0f, 1f); return l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f; }
        private static Vector3 Linear(Vector3 s) => new(Linear(s.X), Linear(s.Y), Linear(s.Z));
        private static void Put(byte[] b, int i, float r, float g, float bl, float a)
        {
            b[4 * i] = (byte)Math.Clamp((int)MathF.Round(r * 255f), 0, 255);
            b[4 * i + 1] = (byte)Math.Clamp((int)MathF.Round(g * 255f), 0, 255);
            b[4 * i + 2] = (byte)Math.Clamp((int)MathF.Round(bl * 255f), 0, 255);
            b[4 * i + 3] = (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
        }
    }
}
