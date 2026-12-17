using System;

namespace Prerender
{
    /// <summary>
    /// Low-poly exterior shapes for Launcher rounds and launchers, in calibres (body diameter 1, tail at
    /// x = 0, nose towards +x), each part with its own painted skin. Proportions by eye from photos of the
    /// real types; the stencils are made-up stock numbers. In the mod the body is stretched to the round
    /// length and everything scales with calibre.
    /// </summary>
    public static class Shapes
    {
        private const int S = 40;

        private static readonly V Grey = V.Hex("8d9399"), LightGrey = V.Hex("b4b9be"), DarkGrey = V.Hex("3c4044"),
            Olive = V.Hex("5b5f3a"), OliveLight = V.Hex("8a8f6a"), White = V.Hex("e2e2dc"), Copper = V.Hex("c08a52"),
            Brown = V.Hex("8a5a2b"), Yellow = V.Hex("e2c12f"), Pink = V.Hex("c98a86"), SovietGreen = V.Hex("6b7550"),
            Khaki = V.Hex("9a8a45"), Sand = V.Hex("b8a35a"), Black = V.Hex("1c1d1f"), Glass = V.Hex("23384c"),
            Rust = V.Hex("8e4a3a"), Steel = V.Hex("6e747a"), Ochre = V.Hex("b59a3a"), Wire = V.Hex("a0703a"),
            Ink = V.Hex("16171a"), Paint = V.Hex("ecebe4");

        private static Skin K(V c) => new Skin(c);

        private static void At(Mesh m, V offset, Action body)
        {
            V o = m.Origin;
            m.Origin = o + offset;
            try { body(); } finally { m.Origin = o; }
        }

        // Shared details ---------------------------------------------------------------------------

        /// <summary>Clamp band with a launch lug hoop on top.</summary>
        private static void LugBand(Mesh m, double x, double r, V col)
        {
            m.Lathe(K(col).Rivet(x + 0.15, 10), S, x, r, x, r + 0.035, x + 0.3, r + 0.035, x + 0.3, r);
            m.Box(K(col), new V(x + 0.15, r + 0.07, 0), new V(0.13, 0.04, 0.06));
            m.Cyl(K(Steel).Plain(), new V(x + 0.06, r + 0.1, 0), new V(x + 0.06, r + 0.2, 0), 0.025, 8);
            m.Cyl(K(Steel).Plain(), new V(x + 0.24, r + 0.1, 0), new V(x + 0.24, r + 0.2, 0), 0.025, 8);
            m.Cyl(K(Steel).Plain(), new V(x + 0.06, r + 0.2, 0), new V(x + 0.24, r + 0.2, 0), 0.025, 8);
        }

        /// <summary>Nozzle: a short flared cone with a dark throat.</summary>
        private static void Nozzle(Mesh m, double x, double rOut, double rThroat, double len)
        {
            m.Lathe(K(DarkGrey).Clean(), S, x - len, rOut, x - len * 0.3, rOut * 0.9, x, rOut * 0.95);
            m.Tube(K(DarkGrey).Clean(), x - len - 0.01, x, rThroat, rOut * 0.98);
        }

        /// <summary>Wire spool at the tail: a wound bobbin (ridged) between two flanges, with the wire leaving it.</summary>
        private static void WireSpool(Mesh m, double x0, double x1, double r, double y = 0, double z = 0)
        {
            At(m, new V(0, y, z), () =>
            {
                var xr = new System.Collections.Generic.List<double>();
                int ridges = 7;
                for (int i = 0; i <= ridges * 2; i++) { xr.Add(x0 + (x1 - x0) * i / (ridges * 2)); xr.Add(i % 2 == 0 ? r * 0.92 : r); }
                m.Lathe(K(Wire).Glossy(0.35), 24, xr.ToArray());
                m.Lathe(K(DarkGrey).Clean(), 24, x0 - 0.04, r * 1.12, x0, r * 1.12);
                m.Lathe(K(DarkGrey).Clean(), 24, x1, r * 1.12, x1 + 0.04, r * 1.12);
                m.Cyl(K(Wire).Plain(), new V(x0 - 0.04, r * 0.5, 0), new V(x0 - 0.5, r * 0.5, 0.05), 0.012, 6);
            });
        }

        // Unguided rockets ---------------------------------------------------------------------------

        public static void Hvar(Mesh m)
        {
            Nozzle(m, 0, 0.38, 0.22, 0.3);
            m.Lathe(K(Grey).Seam(4.5).Rivet(0.4, 12).Rivet(8.75, 12)
                .Stencil(2.2, 70, 0.17, Paint, "5307-11-4082", "0912 448 17", "220-6631"), S, 0, 0.5, 9.0, 0.5);
            m.Lathe(K(Olive).Rivet(9.15, 12).Stencil(9.25, 70, 0.14, Paint, "0419-27-6630", "1148 02"), S,
                9.0, 0.5, 10.0, 0.5, 10.6, 0.48, 11.2, 0.43, 11.8, 0.36, 12.3, 0.28, 12.9, 0.2);
            m.Lathe(K(LightGrey).Clean(), 24, 12.9, 0.2, 13.0, 0.2, 13.0, 0.17, 13.2, 0.16, 13.2, 0.14, 13.45, 0.1, 13.6, 0.04);
            m.Lathe(K(LightGrey).Rivet(0.12, 12), S, 0.0, 0.5, 0.0, 0.53, 0.25, 0.53, 0.25, 0.5);
            LugBand(m, 3.0, 0.5, LightGrey);
            LugBand(m, 7.6, 0.5, LightGrey);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                m.Fin(K(Grey), a, 0.15, 1.7, 1.6, 1.1, 0.1, 0.5, 0.05);
                double r = a * Math.PI / 180;
                V u = new V(0, Math.Cos(r), Math.Sin(r));
                m.Cyl(K(LightGrey).Clean(), new V(0.2, 0, 0) + u * 1.6, new V(1.75, 0, 0) + u * 1.6, 0.045, 10);
                m.Cone(K(LightGrey).Clean(), new V(1.75, 0, 0) + u * 1.6, new V(1.95, 0, 0) + u * 1.6, 0.045, 0.0, 10);
            }
        }

        public static void Rp3(Mesh m)
        {
            Nozzle(m, 0, 0.3, 0.16, 0.25);
            m.Lathe(K(SovietGreen).Seam(4.8).Rivet(9.2, 10).Stencil(2.0, 70, 0.12, Paint, "1102-55-3071", "48 0091"), S, 0, 0.3, 9.4, 0.3);
            m.Lathe(K(DarkGrey).Band(10.2, 10.45, Rust).Rivet(9.95, 14).Stencil(10.6, 70, 0.11, Paint, "2214-60", "0337"), S,
                9.4, 0.3, 9.8, 0.5, 11.1, 0.5, 11.6, 0.44, 12.0, 0.3, 12.2, 0.14, 12.25, 0.0);
            LugBand(m, 2.5, 0.3, LightGrey);
            LugBand(m, 7.0, 0.3, LightGrey);
            foreach (double a in new[] { 0.0, 90, 180, 270 })
            {
                m.Fin(K(SovietGreen), a, 0.1, 1.8, 1.8, 1.0, 0, 0.3, 0.05);
                double r = (a + 45) * Math.PI / 180;
                V u = new V(0, Math.Cos(r), Math.Sin(r));
                m.Cyl(K(Steel).Plain(), new V(1.5, 0, 0) + u * 0.3, new V(1.0, 0, 0) + u * 0.95, 0.03, 6); // fin brace
            }
        }

        public static void Hydra(Mesh m, bool finsOut = true)
        {
            m.Lathe(K(Copper).Rivet(0.0, 8).Glossy(0.35), S, -0.45, 0.42, -0.2, 0.5, 0.35, 0.52);
            m.Tube(K(DarkGrey).Clean(), -0.5, -0.44, 0.24, 0.42);
            m.Lathe(K(White).Clean().Seam(9.55).Band(9.6, 10.3, Brown)
                .Stencil(3.8, 70, 0.13, Ink, "1340-01-0982", "0077 26 551", "13 02 4419"), S, 0.35, 0.5, 10.8, 0.5);
            m.Lathe(K(Olive).Band(11.4, 11.6, Yellow).Stencil(11.75, 70, 0.1, Paint, "6633-12"), S,
                10.8, 0.5, 11.3, 0.5, 12.2, 0.47, 13.0, 0.4, 14.2, 0.3);
            m.Lathe(K(OliveLight).Clean(), 24, 14.2, 0.3, 14.2, 0.27, 14.5, 0.26, 14.5, 0.24, 14.9, 0.22, 15.25, 0.12, 15.4, 0.04);
            foreach (double a in new[] { 0.0, 90, 180, 270 })
            {
                double r = (a + 20) * Math.PI / 180;
                m.Box(K(Copper).Plain(), new V(-0.15, 0, 0) + new V(0, Math.Cos(r), Math.Sin(r)) * 0.52, new V(0.12, 0.05, 0.05));
                if (finsOut) m.CurvedFin(K(Copper).Glossy(0.3), a, -0.4, 0.75, 0.95, 45, 0.52);
                else m.CurvedFin(K(Copper).Glossy(0.3), a, -0.4, 0.75, 0.012, 80, 0.53, 10, 0.02);
            }
        }

        public static void Zuni(Mesh m) => Zuni(m, false);

        /// <summary>Folded: the fins lie forward along the motor (tube stowage).</summary>
        public static void Zuni(Mesh m, bool folded)
        {
            Nozzle(m, 0, 0.42, 0.25, 0.25);
            m.Lathe(K(White).Clean().Seam(7.3, 8.1).Band(7.4, 8.0, Pink)
                .Stencil(3.0, 70, 0.14, Ink, "2207-48-0016", "5121 09 330"), S, 0, 0.5, 15.0, 0.5);
            m.Lathe(K(Olive).Band(15.4, 15.7, Yellow).Stencil(16.0, 70, 0.12, Paint, "0954-31"), S, 15.0, 0.5, 17.8, 0.5);
            m.Lathe(K(OliveLight).Clean(), S, 17.8, 0.5, 19.4, 0.38, 20.6, 0.16, 21.0, 0.04);
            m.Cyl(K(LightGrey).Clean(), new V(-2.0, 0, 0), new V(-0.2, 0, 0), 0.07, 10);
            m.Cyl(K(LightGrey).Clean(), new V(-2.15, 0, 0), new V(-2.0, 0, 0), 0.13, 10);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                double r = a * Math.PI / 180;
                V u = new V(0, Math.Cos(r), Math.Sin(r)), side = new V(0, -Math.Sin(r), Math.Cos(r));
                m.Box(K(DarkGrey).Plain(), new V(-0.05, 0, 0) + u * 0.5, new V(0.1, 0.06, 0.06));
                if (folded) m.Blade(K(White).Clean(), new V(-0.1, 0, 0) + u * 0.53, new V(2.0, 0, 0) + u * 0.53, side, 0.18, 0.03);
                else m.Blade(K(White).Clean(), new V(-0.1, 0, 0) + u * 0.5, new V(-1.6, 0, 0) + u * 2.3, side, 0.18, 0.03);
            }
        }

        public static void RocketRail(Mesh m, double length)
        {
            m.Box(K(Steel), new V(length * 0.5, -0.66, 0), new V(length * 0.5, 0.05, 0.28));
            m.Box(K(Steel), new V(length * 0.5, -0.86, 0), new V(length * 0.5, 0.17, 0.06));
            m.Box(K(DarkGrey), new V(0.15, -0.58, 0), new V(0.12, 0.05, 0.2)); // rear latch
            m.Box(K(DarkGrey), new V(length - 0.2, -0.6, 0), new V(0.2, 0.03, 0.26));
        }

        public static void RocketTube(Mesh m, double length)
        {
            m.Tube(K(Olive).Seam(length * 0.33, length * 0.66).Stencil(length * 0.42, 70, 0.12, Paint, "6215-03-7710", "0482"), -0.3, length + 0.3, 0.52, 0.6);
            m.Tube(K(OliveLight).Rivet(length + 0.05, 12), length - 0.2, length + 0.3, 0.6, 0.66);
            m.Tube(K(OliveLight).Rivet(-0.05, 12), -0.3, 0.2, 0.6, 0.66);
        }

        // MCLOS (rail only) -------------------------------------------------------------------------

        public static void Malyutka(Mesh m)
        {
            WireSpool(m, -0.55, -0.12, 0.25);
            m.Lathe(K(DarkGrey).Clean(), 24, -0.12, 0.27, 0, 0.3);
            m.Lathe(K(SovietGreen).Seam(2.6).Rivet(0.75, 12).Stencil(1.0, 75, 0.12, Paint, "9310-447", "02 118 6"), S,
                0, 0.4, 0.6, 0.5, 4.05, 0.5);
            m.Lathe(K(DarkGrey).Rivet(4.12, 14), S, 4.05, 0.5, 4.05, 0.52, 4.2, 0.52, 4.2, 0.5);
            m.Lathe(K(SovietGreen).Stencil(4.6, 75, 0.11, Paint, "3317-40"), S, 4.2, 0.5, 4.5, 0.5, 5.6, 0.32, 6.6, 0.14);
            m.Lathe(K(LightGrey).Clean(), 20, 6.6, 0.14, 6.7, 0.13, 6.7, 0.11, 6.8, 0.08, 6.86, 0.0);
            foreach (double side in new[] { -1.0, 1.0 })
                m.Cone(K(DarkGrey).Clean(), new V(3.0, 0, side * 0.45), new V(2.72, 0, side * 0.72), 0.12, 0.17, 14);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                m.Fin(K(SovietGreen), a, 0.25, 2.3, 0.9, 1.1, 1.4, 0.48, 0.05);
                double r = a * Math.PI / 180;
                V u = new V(0, Math.Cos(r), Math.Sin(r));
                m.Box(K(DarkGrey).Plain(), new V(0.4, 0, 0) + u * 1.48, new V(0.15, 0.04, 0.04)); // spoiler at the wing tip
            }
        }

        public static void MalyutkaRail(Mesh m)
        {
            m.Box(K(Steel), new V(3.0, -0.62, 0), new V(2.4, 0.07, 0.16));
            m.Box(K(SovietGreen), new V(3.0, -0.8, 0), new V(1.6, 0.12, 0.3));
            m.Box(K(DarkGrey), new V(0.7, -0.52, 0), new V(0.1, 0.05, 0.12));
        }

        public static void Type64(Mesh m)
        {
            m.Lathe(K(DarkGrey).Clean(), 24, -0.3, 0.25, 0, 0.3);
            m.Lathe(K(Olive).Seam(1.6, 4.4).Band(4.5, 4.7, Ochre).Rivet(1.75, 12)
                .Stencil(2.3, 75, 0.12, Paint, "64-0318-2", "1177 05"), S,
                0, 0.38, 1.6, 0.42, 2.0, 0.5, 6.4, 0.5, 7.4, 0.42, 7.95, 0.22, 8.1, 0.1);
            m.Cyl(K(LightGrey).Clean(), new V(8.05, 0, 0), new V(8.3, 0, 0), 0.08, 12);
            m.Box(K(DarkGrey), new V(1.2, 0.55, 0), new V(0.5, 0.2, 0.22));
            m.Cyl(K(Black).Plain(), new V(1.0, 0.78, 0.1), new V(1.0, 0.92, 0.1), 0.05, 8);
            foreach (double side in new[] { -1.0, 1.0 }) WireSpool(m, 0.2, 1.6, 0.13, -0.2, side * 0.6);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                m.Fin(K(Olive), a, 0.1, 2.4, 2.0, 2.0, 0.4, 0.42, 0.05);
                double r = a * Math.PI / 180;
                V u = new V(0, Math.Cos(r), Math.Sin(r)), side = new V(0, -Math.Sin(r), Math.Cos(r));
                m.Blade(K(DarkGrey).Plain(), new V(0.15, 0, 0) + u * 1.6, new V(0.15, 0, 0) + u * 2.3, side, 0.2, 0.06); // spoiler
            }
        }

        public static void Type64Rail(Mesh m)
        {
            m.Box(K(Steel), new V(3.5, -0.62, 0), new V(2.8, 0.06, 0.18));
            m.Box(K(DarkGrey), new V(3.5, -0.76, 0), new V(2.2, 0.08, 0.1));
        }

        // SACLOS ------------------------------------------------------------------------------------

        public static void Konkurs(Mesh m) => Konkurs(m, false);

        public static void Konkurs(Mesh m, bool folded)
        {
            WireSpool(m, -0.5, -0.08, 0.3);
            m.Lathe(K(DarkGrey).Clean(), 24, -0.08, 0.34, 0, 0.45);
            m.Lathe(K(SovietGreen).Seam(2.4, 6.0).Band(6.0, 6.15, DarkGrey).Rivet(2.5, 12)
                .Stencil(3.0, 75, 0.12, Paint, "9113-0274", "44 06 1092"), S, 0, 0.5, 7.8, 0.5);
            m.Lathe(K(SovietGreen).Clean(), S, 7.8, 0.5, 8.35, 0.36, 8.55, 0.2, 8.6, 0.0);
            foreach (double side in new[] { -1.0, 1.0 })
                m.Cone(K(DarkGrey).Clean(), new V(4.4, 0, side * 0.45), new V(4.15, 0, side * 0.68), 0.1, 0.14, 14);
            foreach (double a in new[] { 90.0, 270 })
                if (folded) m.FoldedFin(K(SovietGreen), a, 7.0, 0.45, 0.35, 0.5);
                else m.Fin(K(SovietGreen), a, 7.0, 0.5, 0.3, 0.35, 0.2, 0.5, 0.04);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                if (folded) m.CurvedFin(K(SovietGreen), a, 0.05, 1.0, 0.012, 70, 0.512, 10, 0.02);
                else m.CurvedFin(K(SovietGreen), a, 0.05, 1.0, 0.9, 30, 0.5);
                double r = a * Math.PI / 180;
                m.Box(K(DarkGrey).Plain(), new V(0.55, 0, 0) + new V(0, Math.Cos(r), Math.Sin(r)) * 0.5, new V(0.4, 0.04, 0.04)); // hinge
            }
        }

        public static void KonkursTube(Mesh m) => KonkursTube(m, true);

        public static void KonkursTube(Mesh m, bool unit)
        {
            m.Tube(K(Khaki).Seam(3.0, 6.0).Stencil(3.6, 70, 0.13, Ink, "9135-0617", "0042 19"), -0.2, 9.2, 0.52, 0.62);
            m.Tube(K(Black).Clean(), 8.8, 9.35, 0.62, 0.7);
            m.Tube(K(Black).Clean(), -0.35, 0.1, 0.62, 0.68);
            foreach (double x in new[] { 3.0, 6.0 }) m.Tube(K(Sand).Rivet(x + 0.12, 10), x, x + 0.25, 0.62, 0.66);
            m.Box(K(Sand), new V(4.5, 0.68, 0), new V(0.9, 0.06, 0.12));              // carrying handle base
            m.Cyl(K(Black).Plain(), new V(3.8, 0.82, 0), new V(5.2, 0.82, 0), 0.06, 10); // handle grip
            m.Box(K(DarkGrey), new V(1.2, -0.62, 0.3), new V(0.3, 0.1, 0.15));          // connector box
            if (unit) At(m, new V(1.8, -0.4, 1.2), () => KonkursUnit(m));
        }

        public static void Tow(Mesh m) => Tow(m, false);

        public static void Tow(Mesh m, bool folded)
        {
            WireSpool(m, -0.55, -0.12, 0.14, 0.2, 0);
            WireSpool(m, -0.55, -0.12, 0.14, -0.2, 0);
            m.Lathe(K(DarkGrey).Clean(), 24, -0.12, 0.42, 0, 0.5);
            m.Lathe(K(Olive).Seam(3.2, 5.6).Rivet(3.3, 12).Stencil(1.0, 75, 0.12, Paint, "1427-01-3360", "0215 77"), S, 0, 0.5, 6.8, 0.5, 7.4, 0.3);
            m.Lathe(K(LightGrey).Clean(), 20, 7.4, 0.3, 7.5, 0.0);
            double probe = folded ? 7.9 : 9.4; // the nose probe telescopes out after launch
            m.Cyl(K(LightGrey).Clean(), new V(7.5, 0, 0), new V(probe, 0, 0), 0.08, 12);
            m.Lathe(K(LightGrey).Clean(), 20, probe, 0.14, probe + 0.15, 0.14, probe + 0.2, 0.0);
            foreach (double side in new[] { -1.0, 1.0 }) m.Cone(K(DarkGrey).Clean(), new V(4.0, 0, side * 0.45), new V(3.7, 0, side * 0.72), 0.12, 0.15, 14);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
                if (folded) m.FoldedFin(K(LightGrey).Clean(), a, 4.4, 0.45, 0.6, 0.5);
                else m.Fin(K(LightGrey).Clean(), a, 4.4, 0.5, 0.35, 1.25, 0.15, 0.5, 0.03);
            foreach (double a in new[] { 0.0, 90, 180, 270 })
                if (folded) m.FoldedFin(K(LightGrey).Clean(), a + 20, 0.1, 0.55, 0.5, 0.5);
                else m.Fin(K(LightGrey).Clean(), a, 0.1, 0.6, 0.45, 0.65, 0.1, 0.5, 0.03);
        }

        public static void TowTube(Mesh m) => TowTube(m, true);

        public static void TowTube(Mesh m, bool unit)
        {
            m.Tube(K(Olive).Seam(4.5).Stencil(5.0, 70, 0.13, Paint, "1440-01-1172", "38 4410"), 0, 9.0, 0.52, 0.62);
            m.Lathe(K(Olive).Rivet(-0.1, 14), S, -0.9, 0.85, 0, 0.62);
            m.Tube(K(DarkGrey).Clean(), 8.7, 9.1, 0.62, 0.66);
            foreach (double x in new[] { 2.0, 7.0 }) m.Tube(K(DarkGrey).Rivet(x + 0.1, 12), x, x + 0.2, 0.62, 0.67);
            if (unit) At(m, new V(2.0, 1.25, 0), () => TowUnit(m));
        }

        public static void ItOne(Mesh m)
        {
            m.Tube(K(DarkGrey).Clean(), -0.2, 0.6, 0.32, 0.46);
            m.Lathe(K(Ochre).Seam(1.2, 3.6).Band(1.2, 1.35, DarkGrey).Rivet(1.45, 14).Rivet(3.7, 14)
                .Stencil(2.0, 75, 0.12, Paint, "3071-0291", "0614 22"), S, 0.6, 0.48, 1.0, 0.5, 5.6, 0.5, 6.5, 0.36, 6.9, 0.16);
            m.Lathe(K(DarkGrey).Clean(), 20, 6.9, 0.16, 7.0, 0.0);
            foreach (double a in new[] { 45.0, 135, 225, 315 }) m.Fin(K(Rust), a, 5.0, 0.55, 0.3, 0.4, 0.15, 0.5, 0.03);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
            {
                m.Fin(K(Ochre), a, 0.3, 1.2, 1.2, 1.9, 0.0, 0.46, 0.05);
                double r = a * Math.PI / 180;
                m.Box(K(DarkGrey).Plain(), new V(0.9, 0, 0) + new V(0, Math.Cos(r), Math.Sin(r)) * 0.5, new V(0.5, 0.05, 0.05)); // fold hinge
            }
        }

        public static void ItOneBeam(Mesh m) => ItOneBeam(m, true);

        public static void ItOneBeam(Mesh m, bool unit)
        {
            m.Box(K(DarkGrey), new V(3.2, -0.68, 0), new V(2.6, 0.1, 0.22));
            m.Box(K(Steel), new V(1.0, -0.56, 0), new V(0.15, 0.05, 0.18));
            m.Box(K(Steel), new V(5.2, -0.56, 0), new V(0.15, 0.05, 0.18));
            if (unit) At(m, new V(0.6, -1.25, 0), () => GreenUnit(m));
        }

        // Beam-riding and TV -------------------------------------------------------------------------

        public static void Kornet(Mesh m) => Kornet(m, false);

        public static void Kornet(Mesh m, bool folded)
        {
            // Tail: the receiver window looking back along the beam, in a bright bezel on the tail cap.
            m.Lathe(K(DarkGrey).Clean().Rivet(-0.1, 10), S, -0.2, 0.36, 0, 0.45);
            m.Lathe(K(LightGrey).Clean(), 24, -0.25, 0.23, -0.2, 0.23);
            m.Lathe(K(Glass).Glossy(0.9), 24, -0.26, 0.19, -0.25, 0.19);
            m.Lathe(K(SovietGreen).Seam(2.2, 4.8).Rivet(2.3, 12).Stencil(2.6, 75, 0.12, Paint, "9133-1180", "07 2265"), S,
                0, 0.5, 6.4, 0.5, 6.9, 0.3, 7.4, 0.24);
            m.Cyl(K(SovietGreen).Clean(), new V(7.4, 0, 0), new V(8.3, 0, 0), 0.18, 16);
            m.Lathe(K(DarkGrey).Clean(), 20, 8.3, 0.18, 8.5, 0.08, 8.55, 0.0);
            foreach (double side in new[] { -1.0, 1.0 }) m.Cone(K(DarkGrey).Clean(), new V(5.3, 0, side * 0.45), new V(5.05, 0, side * 0.68), 0.1, 0.14, 14);
            foreach (double a in new[] { 90.0, 270 })
                if (folded) m.FoldedFin(K(SovietGreen), a, 6.0, 0.42, 0.4, 0.5);
                else m.Fin(K(SovietGreen), a, 6.0, 0.45, 0.25, 0.4, 0.2, 0.5, 0.03);
            foreach (double a in new[] { 45.0, 135, 225, 315 })
                if (folded) m.CurvedFin(K(SovietGreen), a, 0.05, 0.9, 0.012, 70, 0.512, 10, 0.02);
                else m.CurvedFin(K(SovietGreen), a, 0.05, 0.9, 1.0, 25, 0.5);
        }

        public static void KornetTube(Mesh m) => KornetTube(m, true);

        public static void KornetTube(Mesh m, bool unit)
        {
            m.Tube(K(SovietGreen).Seam(4.5).Stencil(3.0, 70, 0.13, Paint, "9133-4471", "0158 03"), -0.2, 9.0, 0.52, 0.62);
            m.Tube(K(Black).Clean(), 8.6, 9.15, 0.62, 0.69);
            m.Tube(K(Black).Clean(), -0.35, 0.05, 0.62, 0.68);
            foreach (double x in new[] { 2.5, 6.5 }) m.Tube(K(SovietGreen).Rivet(x + 0.1, 12), x, x + 0.2, 0.62, 0.66);
            if (unit) At(m, new V(2.4, -1.25, 0), () => GreenUnit(m));
        }

        public static void Maverick(Mesh m)
        {
            Nozzle(m, 0, 0.42, 0.25, 0.2);
            m.Lathe(K(OliveLight).Clean().Seam(2.1, 5.9).Band(6.2, 6.35, Yellow).Rivet(2.2, 14)
                .Stencil(3.0, 75, 0.12, Ink, "1410-01-0870", "6612 48"), S, 0, 0.5, 7.3, 0.5);
            m.Lathe(K(LightGrey).Clean(), S, 7.3, 0.5, 7.3, 0.505, 7.34, 0.505, 7.34, 0.5);
            m.Lathe(K(Glass).Glossy(1.0), S, 7.34, 0.5, 7.55, 0.44, 7.75, 0.3, 7.85, 0.0);
            foreach (double a in new[] { 0.0, 90, 180, 270 }) m.Fin(K(OliveLight).Clean(), a, 2.2, 3.6, 0.5, 0.75, 3.0, 0.5, 0.04);
            foreach (double a in new[] { 0.0, 90, 180, 270 }) m.Fin(K(OliveLight).Clean(), a, 0.05, 0.9, 0.5, 0.6, 0.3, 0.5, 0.04);
        }

        public static void CompactTv(Mesh m)
        {
            Nozzle(m, 0, 0.4, 0.24, 0.2);
            m.Lathe(K(Grey).Clean().Seam(2.9, 5.0).Rivet(3.0, 12).Stencil(1.0, 75, 0.12, Ink, "2280-14-0335", "09 117"), S, 0, 0.5, 6.6, 0.5);
            m.Lathe(K(Glass).Glossy(1.0), S, 6.6, 0.5, 6.85, 0.42, 7.0, 0.22, 7.05, 0.0);
            foreach (double a in new[] { 45.0, 135, 225, 315 }) m.Fin(K(Grey).Clean(), a, 3.0, 1.4, 0.5, 0.8, 0.9, 0.5, 0.03);
            foreach (double a in new[] { 45.0, 135, 225, 315 }) m.Fin(K(Grey).Clean(), a, 0.05, 0.7, 0.4, 0.55, 0.2, 0.5, 0.03);
        }

        public static void GuidedRail(Mesh m, double length)
        {
            m.Box(K(LightGrey).Clean(), new V(length * 0.5, -0.75, 0), new V(length * 0.5, 0.18, 0.3));
            foreach (double x in new[] { length * 0.3, length * 0.7 }) m.Box(K(DarkGrey), new V(x, -0.6, 0), new V(0.15, 0.08, 0.1));
        }

        public static void KonkursUnit(Mesh m) => GuidanceUnit(m, Sand);
        public static void TowUnit(Mesh m) => GuidanceUnit(m, Olive, big: true);
        public static void GreenUnit(Mesh m) => GuidanceUnit(m, SovietGreen);

        /// <summary>Cosmetic guidance / sight unit: box, hood, lens pair, side knobs.</summary>
        public static void GuidanceUnit(Mesh m, V col, bool big = false)
        {
            double s = big ? 1.3 : 1.0;
            m.Box(K(col), new V(1.1 * s, 0, 0), new V(1.1 * s, 0.45 * s, 0.5 * s));
            m.Box(K(col), new V(1.9 * s, 0.6 * s, 0), new V(0.3 * s, 0.25 * s, 0.4 * s));
            m.Cyl(K(Black).Plain(), new V(2.2 * s, 0.1 * s, 0.2 * s), new V(2.42 * s, 0.1 * s, 0.2 * s), 0.2 * s, 20);
            m.Cyl(K(Glass).Glossy(1.0), new V(2.42 * s, 0.1 * s, 0.2 * s), new V(2.44 * s, 0.1 * s, 0.2 * s), 0.14 * s, 20);
            m.Cyl(K(Black).Plain(), new V(2.2 * s, -0.15 * s, -0.22 * s), new V(2.36 * s, -0.15 * s, -0.22 * s), 0.15 * s, 16);
            m.Cyl(K(Glass).Glossy(1.0), new V(2.36 * s, -0.15 * s, -0.22 * s), new V(2.38 * s, -0.15 * s, -0.22 * s), 0.1 * s, 16);
            m.Cyl(K(Black).Plain(), new V(0.6 * s, 0.1 * s, 0.5 * s), new V(0.6 * s, 0.1 * s, 0.62 * s), 0.08 * s, 10);
            m.Cyl(K(Black).Plain(), new V(1.2 * s, -0.2 * s, 0.5 * s), new V(1.2 * s, -0.2 * s, 0.6 * s), 0.06 * s, 10);
            m.Box(K(DarkGrey), new V(0.3 * s, -0.5 * s, 0), new V(0.25 * s, 0.06 * s, 0.3 * s));
        }
    }
}
