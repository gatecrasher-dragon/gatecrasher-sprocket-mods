using System;
using System.Collections.Generic;

namespace Prerender
{
    /// <summary>
    /// Cannon ammunition in calibres (bore diameter 1, nose towards +x). Projectiles start at their base
    /// (x = 0); a case starts at its rim (x = 0) with the mouth at its length. In the mod the projectile and
    /// case are stretched to the game's shell dimensions and scale with calibre. Shapes are generic types of
    /// each kind by eye from photos (not copies of any one round). Every base colour is a named palette slot
    /// (colours taken from the ammo icons); markings and wear are separate layers over them.
    /// </summary>
    public static class ShellShapes
    {
        private const int S = 40;

        /// <summary>Palette slots and their colours. Change one here (or with Palette.Set) to recolour.</summary>
        public static readonly (string Slot, string Hex)[] Slots = BuildSlots();

        /// <summary>The shared sheet's colours (AmmoAtlas), and the cloth of the bag charge, which paints its own.</summary>
        private static (string, string)[] BuildSlots()
        {
            var l = new List<(string, string)>();
            foreach (var s in AmmoAtlas.Strips) l.Add((s.Slot, s.Hex));
            l.Add(("cloth", "b9ad84")); l.Add(("igniter", "a8402a")); l.Add(("board", "b5622b")); // combustible case board: its own paint, for its stencils
            return l.ToArray();
        }

        private static readonly V Ink = V.Hex("1a1a18"), Paint = V.Hex("d6d0ba");

        static ShellShapes() { foreach (var (s, h) in Slots) if (!Palette.Colours.ContainsKey(s)) Palette.Set(s, V.Hex(h)); }

        /// <summary>A skin by palette slot. Everything but cloth takes its surface from the shared sheet.</summary>
        private static Skin K(string slot) => new Skin(slot) { Shared = AmmoAtlas.Has(slot) };

        /// <summary>Combustible case board: its own paint (for its labels), kept clean: felted board does not streak like paint.</summary>
        private static Skin Board() => new Skin("board") { Grime = 0.04, Wear = 0, Noise = 0.03, EdgeWear = false, FinRivets = false };

        // ------------------------------------------------------------------ profile helpers

        /// <summary>Tangent ogive from (x0, r) to a tip of radius rTip at x0 + len: (x, r) pairs, base ring first.</summary>
        private static List<double> Ogive(double x0, double len, double r, double rTip, int n = 12)
        {
            var pts = new List<double>();
            double R = r - rTip;
            double rho = (R * R + len * len) / (2 * R);
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                double x = len * t;
                double y = Math.Sqrt(Math.Max(0, rho * rho - x * x)) + R - rho; // full radius at the base, tangent to the body
                pts.Add(x0 + x); pts.Add(rTip + Math.Max(0, y));
            }
            return pts;
        }

        /// <summary>Points (x, r) then more points: one lathe profile.</summary>
        private static double[] P(params object[] parts)
        {
            var l = new List<double>();
            foreach (var p in parts)
                if (p is double d) l.Add(d);
                else if (p is int i) l.Add(i);
                else if (p is IEnumerable<double> e) l.AddRange(e);
            return l.ToArray();
        }

        /// <summary>Copper driving band: a raised ring with a groove, at x (width w).</summary>
        private static void Band(Mesh m, double x, double w, double r = 0.5)
        {
            // Chamfered shoulders; both ends sit on the body, so neither is closed.
            L(m, K("band").Glossy(0.3), S, true, true, x, r, x + 0.015, r + 0.02, x + w * 0.45, r + 0.02, x + w * 0.45, r + 0.008,
                x + w * 0.55, r + 0.008, x + w * 0.55, r + 0.02, x + w - 0.015, r + 0.02, x + w, r);
        }

        // ------------------------------------------------------------------ style
        // The mod's look on a shell: the nose stays a true ogive, but every joint, fuze, plug and step is an
        // angular bevel with a hard edge. A profile corner sharper than Hard degrees is left unsmoothed, and
        // a face that sits against another part is not built.

        private const double Hard = 12;

        /// <summary>A lathe with hard-edged bevels; openStart / openEnd leave out an end face that can never be seen.</summary>
        private static void L(Mesh m, Skin skin, int seg, bool openStart, bool openEnd, params double[] xr)
        {
            double old = Mesh.SmoothAngle;
            Mesh.SmoothAngle = Hard; m.OpenStart = openStart; m.OpenEnd = openEnd;
            try { m.Lathe(skin, seg, xr); }
            finally { Mesh.SmoothAngle = old; m.OpenStart = m.OpenEnd = false; }
        }

        /// <summary>The next lathe on m gets three split lines along its length (profile points from to to): a sabot in three petals.</summary>
        private static void Split(Mesh m) { m.Splits = 3; m.SplitFrom = 0; m.SplitTo = int.MaxValue; }

        /// <summary>Base fuze plug: a bevelled disc standing 0.03 proud of the base.</summary>
        private static void Plug(Mesh m, double r) => L(m, K("plug"), 24, false, true, -0.03, 0.0, -0.03, r - 0.03, 0.0, r);

        /// <summary>Tracer: a bevelled disc standing proud of the base at x.</summary>
        private static void Tracer(Mesh m, double x, double depth, double r, int seg = 24) => L(m, K("tracer"), seg, false, true, x - depth, 0.0, x - depth, r * 0.7, x, r);

        // ------------------------------------------------------------------ full-calibre AP family

        /// <summary>AP: solid shot, flat base, slight boat-tail, a blunted tangent ogive.</summary>
        public static void Ap(Mesh m)
        {
            // The ogive ends in a short truncated cone, not a rounded point.
            L(m, K("ap").Stencil(0.9, 70, 0.1, Paint, "AP-T", "4-43 117"), S, false, false, P(0.0, 0.0, 0.0, 0.44, 0.2, 0.5, 1.6, 0.5, Ogive(1.6, 1.36, 0.5, 0.12), 3.1, 0.03, 3.1, 0.0));
            Band(m, 0.45, 0.22);
        }

        /// <summary>
        /// APHE: a blunt head with an anti-ricochet undercut groove behind it, a longer body for the
        /// filler and a base fuze plug.
        /// </summary>
        public static void Aphe(Mesh m)
        {
            L(m, K("ap").Band(1.7, 1.85, "filler").Stencil(0.9, 70, 0.1, Paint, "APHE-T", "3-44 208"), S, false, false, P(0.0, 0.0, 0.0, 0.18, 0.02, 0.18, 0.02, 0.44, 0.2, 0.5, 2.4, 0.5,
                2.48, 0.47, 2.56, 0.5, 2.7, 0.5, 2.78, 0.46, 2.86, 0.5, // two undercut grooves
                Ogive(2.86, 0.89, 0.5, 0.21), 3.81, 0.15, 3.81, 0.0)); // blunt nose, bevelled edge; 3.8 calibres (BR-350B 4.0 with its fuze)
            Plug(m, 0.15); // base fuze plug
            Band(m, 0.45, 0.22);
        }

        /// <summary>
        /// A cap's joint to the shell body (at x, the cap's rear face): the body necks in under the cap, whose
        /// rear edge is bevelled and stands proud. Returns the body's last two profile points.
        /// </summary>
        private static double[] Neck(double x) => new[] { x - 0.08, 0.5, x, 0.46 };

        /// <summary>The rear of a cap at x: flat rear face, bevelled edge, up to the cap's full width.</summary>
        private static double[] CapRear(double x) => new[] { x, 0.46, x, 0.49, x + 0.025, 0.515 };

        /// <summary>APC: AP body under a rounded soft-steel cap; the cap's joint is a visible ridge.</summary>
        public static void Apc(Mesh m)
        {
            L(m, K("ap").Stencil(0.9, 70, 0.1, Paint, "APC-T", "7-43 052"), S, false, true, P(0.0, 0.0, 0.0, 0.44, 0.2, 0.5, Neck(1.7)));
            L(m, K("cap"), S, true, false, P(CapRear(1.7), 1.85, 0.515, 1.9, 0.5, Ogive(1.9, 0.87, 0.5, 0.25), 2.83, 0.19, 2.83, 0.0)); // cap
            Band(m, 0.45, 0.22);
        }

        /// <summary>APC-HE: the capped shell with a filler body (longer) and a base fuze plug.</summary>
        public static void ApcHe(Mesh m)
        {
            L(m, K("ap").Band(1.8, 1.95, "filler").Stencil(0.9, 70, 0.1, Paint, "APC-HE", "2-44 310"), S, false, true, P(0.0, 0.0, 0.0, 0.44, 0.2, 0.5, Neck(2.1)));
            L(m, K("cap"), S, true, false, P(CapRear(2.1), 2.25, 0.515, 2.3, 0.5, Ogive(2.3, 0.87, 0.5, 0.25), 3.23, 0.19, 3.23, 0.0));
            Plug(m, 0.15);
            Band(m, 0.45, 0.22);
        }

        /// <summary>APCBC: the capped shot with a long thin pointed windscreen over the cap, crimped on.</summary>
        public static void Apcbc(Mesh m)
        {
            L(m, K("ap").Stencil(0.9, 70, 0.1, Paint, "APCBC-T", "9-43 441"), S, false, true, P(0.0, 0.0, 0.0, 0.44, 0.2, 0.5, Neck(1.7)));
            L(m, K("cap"), S, true, true, P(CapRear(1.7), 1.97, 0.515, 2.05, 0.47)); // cap skirt, bevelled down to the joint
            L(m, K("ap"), S, true, false, P(2.05, 0.47, 2.12, 0.505, // the joint: a V between the skirt and the ballistic cap
                Ogive(2.12, 1.98, 0.505, 0.03), 4.1, 0.0)); // ballistic cap
            Band(m, 0.45, 0.22);
        }

        /// <summary>APCBC-HE: as APCBC, with the filler body (longer, slight secant ogive) and a base fuze plug.</summary>
        public static void ApcbcHe(Mesh m)
        {
            L(m, K("ap").Band(1.8, 1.95, "filler").Stencil(0.9, 70, 0.1, Paint, "APCBC-HE", "1-44 095"), S, false, true, P(0.0, 0.0, 0.0, 0.44, 0.2, 0.5, Neck(2.1)));
            L(m, K("cap"), S, true, true, P(CapRear(2.1), 2.37, 0.515, 2.45, 0.47));
            L(m, K("ap"), S, true, false, P(2.45, 0.47, 2.52, 0.505,
                Ogive(2.52, 1.78, 0.505, 0.04), 4.3, 0.0));
            Plug(m, 0.15);
            Band(m, 0.45, 0.22);
        }

        // ------------------------------------------------------------------ HE and HEAT

        /// <summary>HE: long thin-walled shell, boat-tail, long ogive and a point-detonating nose fuze.</summary>
        public static void He(Mesh m)
        {
            L(m, K("he").Band(2.0, 2.18, "he-stripe").Stencil(1.0, 70, 0.1, Paint, "HE", "6-43 2207"), S, false, true, P(0.0, 0.0, 0.0, 0.4, 0.35, 0.5, 2.2, 0.5, Ogive(2.2, 1.7, 0.5, 0.17, 12)));
            // Fuze: a bevelled collar, a straight cone, then a stepped striker cap with a bevelled, flat tip.
            L(m, K("fuze"), 24, true, false, 3.9, 0.17, 3.92, 0.2, 3.99, 0.2, 4.01, 0.17, 4.3, 0.11, 4.3, 0.085, 4.42, 0.085, 4.47, 0.045, 4.47, 0.0);
            Band(m, 0.5, 0.24);
            Band(m, 0.8, 0.08); // second, narrow band
        }

        /// <summary>
        /// HEAT (WW2-style, spin-stabilised): a conventional shell like APHE: driving band, cylindrical body,
        /// a thin ogive nose cap over the hollow charge (seam where it joins), a small flat-faced nose fuze
        /// and a base fuze plug.
        /// </summary>
        public static void Heat(Mesh m)
        {
            L(m, K("heat").Band(1.35, 1.5, "heat-stripe").Stencil(0.7, 70, 0.1, Paint, "HEAT-T", "8-43 163"), S, false, true, P(0.0, 0.0, 0.0, 0.45, 0.12, 0.5, 1.56, 0.5, 1.6, 0.47, 1.64, 0.5, // nose cap joint: a V groove
                Ogive(1.64, 1.225, 0.5, 0.15, 12)));
            L(m, K("fuze"), 24, true, false, 2.865, 0.15, 2.885, 0.13, 2.96, 0.13, 2.98, 0.11, 3.0, 0.11, 3.02, 0.085, 3.02, 0.0); // nose fuze: two bevelled steps
            Plug(m, 0.17); // base fuze plug
            Band(m, 0.4, 0.22);
        }

        /// <summary>
        /// HEAT-FS: fixed fins on a tail boom; a cylindrical charge body with sharp edges front and back
        /// (flat rear face, no taper), then a straight step down to a cylindrical fuze with a
        /// narrower flat-tipped nose.
        /// </summary>
        /// <summary>HEAT-FS in a fixed round: the charge body's rear sits at the case mouth (tail boom and fins inside).</summary>
        public const double HeatFsSeat = 1.7;
        /// <summary>The HEAT-FS art's length (calibres), base to nose.</summary>
        public const double HeatFsLen = 6.31;

        public static void HeatFs(Mesh m)
        {
            L(m, K("gold"), 24, false, true, 0.0, 0.0, 0.0, 0.14, 1.7, 0.14);
            for (int i = 0; i < 6; i++) m.Fin(K("gold").Plain(), i * 60.0 + 30, 0.05, 0.9, 0.7, 0.36, 0.2, 0.14, 0.03);
            Tracer(m, 0.0, 0.06, 0.1);
            L(m, K("heat").Band(4.5, 4.65, "heat-stripe").Stencil(2.4, 70, 0.1, Paint, "HEAT-FS", "5-71 0384"), S, true, true, 1.7, 0.14, 1.7, 0.46, 1.74, 0.5, 4.84, 0.5, 4.9, 0.44, 4.9, 0.2); // charge body: flat faces, bevelled edges
            L(m, K("heat"), S, true, false, 4.9, 0.2, 5.96, 0.2, 6.01, 0.15, 6.27, 0.15, 6.31, 0.11, 6.31, 0.0); // fuze pole: bevelled step, bevelled flat tip
        }

        /// <summary>
        /// HEAT-FS as the projectile half of a two-piece round, after the Soviet BK-14M (677 mm, 5.42 calibres): a
        /// short nose probe, a cone out to the full-calibre body with its two obturator bands, a short neck, and a
        /// nearly full-calibre tail housing with six fins folded along it. No combustible case: it loads bare.
        /// </summary>
        public static void HeatFsTwoPiece(Mesh m)
        {
            // Calibres from the base: folded fins 1.15 (120 mm across), boom to 1.4, body 2.37, cone 1.03, probe 0.62 (44 mm).
            const double housing = 1.15, neck = 1.4, body = 3.77, cone = 4.8, tip = 5.42;
            Tracer(m, 0.0, 0.06, 0.1);
            // Tail: a boom as thin as the nose probe (44 mm), a hinge hub at its base, and six fins folded forward along it,
            // reaching 120 mm across when stowed; the boom flares into the body.
            L(m, K("gold"), S, true, true, 0.0, 0.1, 0.0, 0.22, 0.03, 0.25, 0.12, 0.25, 0.15, 0.175, neck - 0.08, 0.175, neck, 0.4, neck, 0.46);
            for (int i = 0; i < 6; i++) m.Fin(K("gold").Plain(), i * 60.0 + 30, 0.06, housing - 0.06, housing - 0.2, 0.27, 0.0, 0.175, 0.03);
            L(m, K("heat").Band(neck + 0.12, neck + 0.24, "black").Band(body - 0.5, body - 0.38, "black").Band(body - 0.25, body - 0.1, "heat-stripe").Stencil(neck + 0.9, 70, 0.1, Paint, "HEAT-FS", "5-71 0384"), S, true, true,
                neck, 0.46, neck + 0.04, 0.5, body, 0.5); // body: rear and front obturator bands
            L(m, K("heat"), S, true, false, body, 0.5, cone, 0.175, cone + 0.02, 0.17); // cone
            L(m, K("heat"), S, true, false, cone + 0.02, 0.17, tip - 0.08, 0.15, tip - 0.03, 0.13, tip, 0.1, tip, 0.0); // nose probe
        }
        // ------------------------------------------------------------------ sub-calibre

        /// <summary>
        /// APCR (arrowhead): full-calibre rear body with the driving band, a narrow waist, a flared
        /// full-calibre collar with two grooves, and a straight sharp cone over the core.
        /// </summary>
        public static void Apcr(Mesh m)
        {
            L(m, K("blue").Band(0.9500001, 1.4, "rod").Stencil(0.62, 70, 0.07, Paint, "APCR"), S, false, true, 0.0, 0.0, 0.0, 0.45, 0.1, 0.5, 0.91, 0.5, 0.95, 0.46, 0.95, 0.36, 1.4, 0.36, 1.6, 0.5,
                1.7, 0.5, 1.72, 0.48, 1.76, 0.48, 1.78, 0.5, 1.86, 0.5, 1.88, 0.48, 1.92, 0.48, 1.94, 0.5, 1.97, 0.5, 2.0, 0.47); // collar bevelled down to the cone
            L(m, K("cap"), S, true, false, 2.0, 0.47, 3.15, 0.03, 3.18, 0.0); // ballistic cone
            Tracer(m, 0.0, 0.03, 0.1);
            Band(m, 0.4, 0.2);
        }

        public const double CoreR = 0.21;

        /// <summary>APDS core: tracer base, body, a seam, then the pointed cap (length 2.95).</summary>
        private static void ApdsCore(Mesh m, double x0, double body = 2.2)
        {
            double b = body;   // the core's body up to its capped nose
            L(m, K("rod"), 24, false, false, P(x0, 0.0, x0, CoreR - 0.02, x0 + 0.04, CoreR, x0 + b - 0.06, CoreR, x0 + b - 0.03, CoreR - 0.025,
                x0 + b, CoreR, Ogive(x0 + b, 0.75, CoreR, 0.015, 8), x0 + b + 0.75, 0.0)); // cap joint: a V groove
            Tracer(m, x0, 0.02, 0.08);
        }

        /// <summary>APDS in the gun and rack: a full-calibre petal sabot round the core; the capped nose stands out.</summary>
        public static void Apds(Mesh m)
        {
            // A plain full-calibre sheath with square edges, up to where the core's nose begins: only the nose stands out.
            const double top = 0.2 + 1.65;   // the sabot's top: with the core's nose, 2.6 calibres in all (M392)
            Split(m);
            L(m, K("blue").Band(top - 0.55, top - 0.4, "white"), S, false, true, 0.0, 0.0, 0.0, 0.5, 0.7, 0.5, 0.7, 0.485, 0.76, 0.485, 0.76, 0.5,
                top - 0.4, 0.5, top - 0.4, 0.485, top - 0.34, 0.485, top - 0.34, 0.5, // two square grooves
                top - 0.12, 0.5, top, CoreR); // the top rises a little to the core: a shallow cone, not a flat face
            Band(m, 0.3, 0.2);
            ApdsCore(m, 0.2, top - 0.2);   // the nose begins where the sabot ends
        }

        /// <summary>APDS in flight: the bare core after the sabot has fallen away.</summary>
        public static void ApdsFlight(Mesh m) => ApdsCore(m, 0.0);

        /// <summary>Radius of the flight-model rod (the replay scales it to the rod's own diameter).</summary>
        public const double RodR = 0.13;
        /// <summary>The default rod (diameter 0.22 cal, length 4.5 cal), for the review sheets.</summary>
        public const double RodDiaDefault = 0.22, RodLenDefault = 4.5;

        /// <summary>Length of the rod's nose cap (seam, ribs, cone) at this rod radius.</summary>
        private static double CapLen(double r) => 1.01 * r / RodR;

        /// <summary>
        /// APFSDS rod of radius r and length len (calibres, base at 0): six swept tail fins (tips at 0.43 cal)
        /// and a tracer, buttress ribbing where the sabot grips (ribStart to ribEnd), and a nose cap scaled to
        /// the rod: a seam, three ribs, then a long cone to a small flat point.
        /// </summary>
        private static void Rod(Mesh m, double r, double len, double ribStart, double ribEnd, bool tail = true)
        {
            double k = r / RodR, g = 0.012 * k;
            double b0 = tail ? 0.0 : 0.1; // inside a casing the rod stops short of its base
            double cap = len - CapLen(r);
            ribEnd = Math.Min(ribEnd, cap - 0.05);
            var pts = new List<double> { b0, 0.0, b0, r, Math.Max(b0, ribStart), r };
            for (double x = Math.Max(b0, ribStart); x + 0.07 <= ribEnd; x += 0.07) pts.AddRange(new[] { x + 0.05, r - g, x + 0.07, r }); // sawtooth grooves
            pts.AddRange(new[] { cap, r, cap, r - g, cap + 0.015 * k, r - g, cap + 0.015 * k, r }); // cap seam
            foreach (double o in new[] { 0.05, 0.12, 0.19 })
            {
                double x = cap + o * k;
                pts.AddRange(new[] { x, r, x, r + g, x + 0.025 * k, r + g, x + 0.025 * k, r }); // cap ribs
            }
            pts.AddRange(new[] { cap + 0.25 * k, r, len - 0.01 * k, 0.012 * k, len, 0.0 });
            m.Lathe(K("rod").Clean(), 20, pts.ToArray());
            if (!tail) return; // hidden inside a charge casing
            for (int i = 0; i < 6; i++) m.Fin(K("blue").Plain(), i * 60.0, 0.0, 0.55, 0.35, Math.Max(0.1, 0.43 - r), 0.18, r, 0.025);
            m.Lathe(K("tracer"), 20, -0.04, 0.0, -0.04, Math.Min(0.08, r * 0.6), 0.0, Math.Min(0.08, r * 0.6));
        }

        /// <summary>
        /// The front of a sabot as an open cup facing forward: the full-calibre wall runs to a square rim at
        /// front, then the inside drops straight back and rounds into a floor (depth behind the rim) that
        /// meets the rod (radius r). Profile points from the outer wall on; the last is on the rod.
        /// </summary>
        private static List<double> Cup(double front, double depth, double r)
        {
            const double rim = 0.5, wall = 0.05;
            double floor = Math.Min(rim - wall - 0.04, r + 0.05);
            var pts = new List<double> { front, rim, front, rim - wall };
            for (int i = 1; i <= 9; i++) // 10 degree steps: the bowl still shades round under the hard-edge limit
            {
                double a = i / 9.0 * Math.PI / 2;
                pts.Add(front - depth * Math.Sin(a)); pts.Add(floor + (rim - wall - floor) * Math.Cos(a));
            }
            pts.Add(front - depth); pts.Add(r);
            return pts;
        }

        /// <summary>Saddle sabot length for a rod this long (calibres).</summary>
        private static double SabotLen(double len) => Math.Clamp(0.45 * len, 1.2, 2.38);

        /// <summary>
        /// Where the sabot's rear face sits on a rod of this diameter and length (calibres from the rod's base):
        /// clear of the fins, with about a quarter of the rod free ahead of it before the nose cap. In a fixed
        /// round this point is at the case mouth.
        /// </summary>
        public static double ApfsdsSeat(double dia, double len) => Math.Max(0.65, len - ApfsdsExposed);

        /// <summary>How far an APFSDS dart stands out of the case in a fixed round (calibres): about 3.5 on real rounds
        /// (M833, M900, DM53, M829A3), the tail and fins going as deep as the dart's length needs.</summary>
        public const double ApfsdsExposed = 3.5;

        /// <summary>
        /// APFSDS in the gun and rack, at the rod's own diameter and length (calibres): the rod with a long
        /// three-petal saddle sabot (its proportions stretch with its length); fins and rod tail sit in the case.
        /// </summary>
        public static void Apfsds(Mesh m, double dia = RodDiaDefault, double len = RodLenDefault)
        {
            double r = dia / 2, s = ApfsdsSeat(dia, len), q = SabotLen(len) / 2.38;
            double waist = Math.Max(r + 0.05, 0.3), mid = Math.Max(r + 0.08, 0.34);
            Rod(m, r, len, s - 0.1, s + 2.5 * q);
            Split(m); // both ends are on the rod; every corner of the profile is a hard edge
            L(m, K("blue"), S, true, true, P(s, r, s, 0.48, s + 0.14 * q, 0.5, s + 0.42 * q, 0.5, s + 0.56 * q, mid, s + 1.4 * q, waist, s + 1.82 * q, 0.44,
                s + 2.17 * q, 0.5, Cup(s + 2.38 * q, 0.34 * q, r)));
            L(m, K("black").Plain(), S, true, true, s + 0.17 * q, 0.5, s + 0.17 * q, 0.515, s + 0.36 * q, 0.515, s + 0.36 * q, 0.5); // obturator
        }

        /// <summary>APFSDS in flight: the bare rod, ribbing exposed; radius RodR, length ld rod diameters.</summary>
        public static void ApfsdsFlight(Mesh m, double ld = 4.5 / 0.22)
        {
            double len = ld * 2 * RodR;
            Rod(m, RodR, len, len * 0.47, len * 0.76);
        }

        /// <summary>Close-up of the rod's nose cap (seam, ribs, cone).</summary>
        public static void RodCap(Mesh m)
        {
            m.Lathe(K("rod").Clean(), 20, P(5.2, 0.0, 5.2, RodR, 5.55, RodR, 5.55, RodR - 0.012, 5.565, RodR - 0.012, 5.565, RodR,
                5.6, RodR, 5.6, RodR + 0.012, 5.625, RodR + 0.012, 5.625, RodR, 5.67, RodR, 5.67, RodR + 0.012, 5.695, RodR + 0.012, 5.695, RodR,
                5.74, RodR, 5.74, RodR + 0.012, 5.765, RodR + 0.012, 5.765, RodR, 5.8, RodR, 6.55, 0.012, 6.56, 0.0));
        }

        /// <summary>
        /// Two-piece APFSDS (projectile half of a separate-loading round): the rod's rear half and fins sit
        /// in a combustible charge casing, with a cup sabot near the tip seated on the casing's top. The
        /// casing takes the look of the gun's charge (straight case or bag); a necked gun's projectile rack uses it too.
        /// </summary>
        public const double SabotRingLen = 0.6; // two-piece sabot: seat ring, waist, flared front ring

        /// <summary>The two-piece APFSDS projectile's combustible case section (calibres from its base): the rod shows about 35% of
        /// its length ahead of the sabot ring, the section takes the rest, at least 1 calibre. It holds part of the charge.</summary>
        public static double ApfsdsCaseLen(double dia, double len)
        {
            double exposed = Math.Max(1.2, 0.35 * len);
            return Math.Max(1.0, Math.Min(len - exposed - SabotRingLen, len - CapLen(dia / 2) - 0.2 - SabotRingLen));
        }

        public static void ApfsdsTwoPiece(Mesh m, bool bag, double dia = RodDiaDefault, double len = RodLenDefault)
        {
            double r = dia / 2;
            // Laid out from the nose back, after 3BM42 (1.55 calibres of rod ahead of its sabot, the case section up to
            // the sabot): the rod shows about 35% of its length ahead of a short ring sabot, and the case section takes
            // the rest, so a longer rod (3BM60) carries its extra length in the case. A short rod keeps a 1 calibre case.
            const double ls = SabotRingLen;
            double c = ApfsdsCaseLen(dia, len); // casing top
            Rod(m, r, len, c + 0.05, c + ls, tail: false);
            Sleeve(m, 0.0, c, 0.5, r); // the combustible case section, whatever the charge
            double body = Math.Max(r + 0.05, 0.3);
            Split(m);
            L(m, K("blue"), S, true, true, P(c, r, c, 0.5, c + 0.08, 0.5, c + 0.11, body, c + 0.36, body, c + 0.47, 0.5, Cup(c + ls, 0.1, r)));
            for (int i = 0; i < 3; i++) m.Fin(K("blue").Plain(), i * 120.0 + 30, c + 0.08, 0.3, 0.3, Math.Max(0.05, 0.5 - body), 0.0, body, 0.05);
        }

        // ------------------------------------------------------------------ penetration replay pieces

        /// <summary>Fragment shapes (different seeds and proportions); all about 1 calibre across.</summary>
        public const int FragmentVariants = 4;

        /// <summary>Fragment steel: dark armour grey, light grime (also the slug's torn rear).</summary>
        private static Skin FragmentSkin()
        {
            var s = K("armour").Plain();
            s.Grime = 0.3; s.Noise = 0.1;
            return s;
        }

        /// <summary>A jagged chunk of armour steel (variant 0..FragmentVariants-1).</summary>
        public static void Fragment(Mesh m, int variant)
        {
            var h = (variant % FragmentVariants) switch
            {
                0 => new V(0.5, 0.32, 0.26),
                1 => new V(0.42, 0.4, 0.22),
                2 => new V(0.55, 0.22, 0.2),
                _ => new V(0.38, 0.34, 0.3),
            };
            m.Chunk(FragmentSkin(), h, 17 + variant * 31);
        }

        /// <summary>
        /// APHE slug: the shell's head broken off behind the second groove (the nose that carries on after the
        /// filler bursts): the blunt head, the groove, and a jagged torn rear in the fragments' steel.
        /// </summary>
        public static void ApheSlug(Mesh m)
        {
            L(m, K("ap"), S, false, false, P(0.22, 0.5, 0.3, 0.46, 0.38, 0.5, Ogive(0.38, 0.89, 0.5, 0.21), 1.33, 0.15, 1.33, 0.0));
            m.TornEnd(K("ap"), FragmentSkin(), S, 0.22, 0.5, 0.26, 5);
        }

        /// <summary>
        /// APFSDS after a hard oblique plate: the bare rod with its tip and cap broken away, a slight bend
        /// along its length, and only the roots of the fins left. The bend lies in the x-y plane: both ends on
        /// the axis, the middle bowed towards -y, so the nose is turned towards +y (in the mod: local up). Roll
        /// the model so local up points where the nose should turn.
        /// </summary>
        public static void ApfsdsBent(Mesh m, double ld = 4.5 / 0.22)
        {
            double end = ld * 2 * RodR * 0.72; // the front 28% broke away
            int first = m.Tris.Count;
            var pts = new List<double> { 0.0, 0.0 };
            double rib = end * 0.66;
            for (double x = 0.0; x < rib; x += 0.2) pts.AddRange(new[] { x, RodR }); // rings to bend through
            pts.AddRange(new[] { rib, RodR });
            for (double x = rib; x + 0.07 <= end - 0.05; x += 0.07) pts.AddRange(new[] { x + 0.05, RodR - 0.012, x + 0.07, RodR });
            pts.AddRange(new[] { end, RodR });
            m.Lathe(K("rod").Clean(), 20, pts.ToArray());
            m.TornEnd(K("rod").Clean(), K("plug"), 20, end, RodR, 0.1, 11, forward: true); // broken-off front
            for (int i = 0; i < 6; i++) m.Fin(K("blue").Plain(), i * 60.0, 0.0, 0.45, 0.4, 0.06, 0.03, RodR, 0.025); // fin roots
            m.Lathe(K("tracer"), 20, -0.04, 0.0, -0.04, 0.08, 0.0, 0.08);
            m.Bend(first, 0.03); // even arc, both ends on the axis
        }

        // ------------------------------------------------------------------ cases and charges
        /// <summary>
        /// Cartridge case, the mouth at x = length. Both kinds are rimless: the base as wide as the body with a
        /// chamfered edge and an extractor groove cut into it. A straight case then runs to the mouth; a
        /// bottleneck (necked) case has the tapered body, shoulder and neck (body 1.36 cal).
        /// </summary>
        /// <summary>A necked case's full width (its body), in calibres.</summary>
        public const double NeckedBodyCalibres = 1.36;

        public static void Case(Mesh m, double length = 5.0, bool necked = true)
        {
            double body = necked ? NeckedBodyCalibres / 2 : 0.56, neck = 0.53;
            double shoulder = necked ? length - 0.9 : length;
            // Both cases are rimless: the base is as wide as the body, with a bevelled edge and an extractor
            // groove cut into it (square at the rear, bevelled out at the front).
            var pts = new List<double> { 0.0, 0.0, 0.0, body - 0.03, 0.03, body, 0.1, body, 0.1, body - 0.07, 0.17, body - 0.07, 0.23, body };
            if (necked) pts.AddRange(new[] { shoulder, body - 0.03, shoulder + 0.35, neck, length, neck, length, 0.5 });
            else pts.AddRange(new[] { length, body - 0.03, length, 0.5 });
            // The mouth is always filled by a projectile or a wad: its face is not built.
            L(m, K("brass").Glossy(0.45).Stencil(length * 0.35, 70, 0.11, Ink, "4-43 GL", "0117"), S, false, false, pts.ToArray());
            L(m, K("plug"), 24, false, true, -0.015, 0.0, -0.015, 0.115, 0.0, 0.13); // primer, bevelled
        }

        /// <summary>Separate-loading case charge: a straight case closed by a felt wad at its mouth.</summary>
        public static void CaseCharge(Mesh m, double length = 4.0)
        {
            Case(m, length, necked: false);
            m.Lathe(K("cloth"), S, length, 0.0, length, 0.5, length + 0.03, 0.5, length + 0.03, 0.0); // closing wad
        }

        /// <summary>
        /// Combustible case charge, after the T-72's 125 mm charge: a tall plain steel stub (about a third of the
        /// charge) with a red band near its base, holding the primer; the plain orange board tube rising out of it,
        /// stencilled in black; and a board lid that caps the top, a little wider than the tube, its edge rounded.
        /// </summary>
        public static void BagCharge(Mesh m, double length = 3.0)
        {
            const double r = 0.53;
            double top = Math.Max(1.2, length);
            double stub = Math.Min(1.0, top * 0.33), lid = Math.Min(0.22, top * 0.08);
            // Stub: bevelled base edge, red band, plain wall, a slight step in at its mouth where the tube enters.
            m.Lathe(K("stub").Band(0.1, 0.16, "he-stripe"), S, 0.0, 0.2, 0.0, 0.53, 0.025, 0.55, stub - 0.03, 0.55, stub, 0.54, stub, r);
            m.Lathe(K("stub"), S, 0.0, 0.2, 0.01, 0.19, 0.01, 0.15, 0.0, 0.14, 0.0, 0.13); // recessed face round the primer
            L(m, K("plug"), 24, false, true, -0.015, 0.0, -0.015, 0.115, 0.0, 0.13); // primer
            // Board tube, stencilled, up under the lid.
            m.Lathe(Board().Label(top - lid - 0.15, 70, 0.1, Ink, "4ZH40", "LOT 14-88", "9.6 KG"), S, stub, r, top - lid, r, top - lid, r + 0.015);
            // Lid: a short cap over the tube's top, rounded edge, flat face.
            m.Lathe(Board(), S, top - lid, r + 0.015, top - 0.04, r + 0.015, top - 0.012, r, top, r - 0.03, top, 0.0);
        }

        /// <summary>
        /// A combustible case section fixed to a modern projectile's tail (no stub: the charge carries the
        /// primer): a plain orange board tube from x0 to x1, stencilled, with a bevelled shoulder meeting the
        /// projectile at rTop.
        /// </summary>
        private static void Sleeve(Mesh m, double x0, double x1, double r, double rTop, params string[] lines)
        {
            if (lines.Length == 0) lines = new[] { "3BM 17", "LOT 30-88", "OK" };
            double collar = Math.Min(0.3, (x1 - x0) * 0.2); // the cream sealing collar at the top
            m.Lathe(Board().Band(x1 - collar, x1 + 0.01, "white").Label(x1 - collar - 0.12, 70, 0.1, Ink, lines), S, x0, 0.0, x0, r - 0.03, x0 + 0.03, r,
                x1 - 0.04, r, x1, r - 0.03, x1, rTop);
        }

        /// <summary>A fixed round: the case with the projectile seated in its neck (seat calibres inside the mouth).</summary>
        public static void Fixed(Mesh m, Action<Mesh> projectile, double caseLength = 5.0, double seat = 0.9)
        {
            Case(m, caseLength);
            var o = m.Origin;
            m.Origin = o + new V(caseLength - seat, 0, 0);
            try { projectile(m); } finally { m.Origin = o; }
        }
    }
}
