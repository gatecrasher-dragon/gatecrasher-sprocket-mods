using System;
using System.Collections.Generic;
using System.Globalization;

namespace Prerender
{
    /// <summary>
    /// Which models a stowed cannon round is drawn with, and how each model key is built. Shared by the mod
    /// (rack art, replay) and this tool (the rack check sheet), so both choose and build the same models.
    /// </summary>
    public static class RackKeys
    {
        public enum Rack { Vanilla, Projectile, Charge }

        private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>The case or charge length in a key: calibres to a quarter, 1 to 16.</summary>
        public static double CaseCalibres(double propellantMm, double calibreMm) =>
            Math.Clamp(Math.Round(propellantMm / Math.Max(1e-3, calibreMm) * 4) / 4, 1, 16);

        /// <summary>
        /// The projectile model: ammo is the type's flight model key ("shell-ap", "shell-heatfs"...), or "apds" /
        /// "apfsds" for the sabot rounds, which have rack models of their own. Null in a charge rack.
        /// </summary>
        public static string Projectile(string ammo, Rack rack, bool neckedSlot, bool bag, double rodDia, double rodLen)
        {
            if (rack == Rack.Charge) return null;
            switch (ammo)
            {
                case "apds": return "rack-apds";
                case "shell-heatfs" when rack == Rack.Projectile: return "rack-heatfs-twopiece"; // boom and fins in its case section
                case "apfsds":
                    // A projectile rack: the rod's tail sits in its own combustible stub (cloth with bag charges), necked gun
                    // or not; the necked case itself is in the charge rack. A complete round (vanilla rack) is the fixed one.
                    string k = rack == Rack.Projectile ? bag ? "rack-apfsds-twopiece-bag:" : "rack-apfsds-twopiece:" : "rack-apfsds:";
                    return k + F(rodDia) + ":" + F(rodLen);
                default: return ammo;
            }
        }

        /// <summary>The case or charge model: null in a projectile rack.</summary>
        public static string Casing(Rack rack, bool neckedSlot, bool bag, double caseCalibres)
        {
            if (rack == Rack.Projectile) return null;
            // A bag charge has no case: it is drawn as a bag whether the chamber is necked or straight.
            string k = rack == Rack.Charge && bag ? "bag:" : neckedSlot ? "case-necked:" : rack == Rack.Charge ? "charge:" : "case:";
            return k + F(caseCalibres);
        }

        /// <summary>True when the key is a fixed round's APFSDS (built at the rod's own size, seated at the mouth).</summary>
        public static bool IsSeatedRod(string key) => key != null && key.StartsWith("rack-apfsds:");

        /// <summary>The rod size of an APFSDS rack key ("...:diameter:length"), or false.</summary>
        public static bool RodOf(string key, out double dia, out double len)
        {
            dia = len = 0;
            var parts = key?.Split(':');
            return parts != null && parts.Length == 3
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out dia)
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out len);
        }

        private static readonly Dictionary<string, Action<Mesh>> Named = new()
        {
            ["shell-ap"] = ShellShapes.Ap,
            ["shell-aphe"] = ShellShapes.Aphe,
            ["shell-apc"] = ShellShapes.Apc,
            ["shell-apche"] = ShellShapes.ApcHe,
            ["shell-apcbc"] = ShellShapes.Apcbc,
            ["shell-apcbche"] = ShellShapes.ApcbcHe,
            ["shell-he"] = ShellShapes.He,
            ["shell-heat"] = ShellShapes.Heat,
            ["shell-heatfs"] = ShellShapes.HeatFs,
            ["shell-apcr"] = ShellShapes.Apcr,
            ["shell-apds"] = ShellShapes.ApdsFlight,
            ["shell-apfsds"] = m => ShellShapes.ApfsdsFlight(m),
            ["shell-apfsds-bent"] = m => ShellShapes.ApfsdsBent(m),
            ["shell-aphe-slug"] = ShellShapes.ApheSlug,
            ["fragment-0"] = m => ShellShapes.Fragment(m, 0),
            ["fragment-1"] = m => ShellShapes.Fragment(m, 1),
            ["fragment-2"] = m => ShellShapes.Fragment(m, 2),
            ["fragment-3"] = m => ShellShapes.Fragment(m, 3),
            ["rack-apds"] = ShellShapes.Apds,
            ["rack-apfsds"] = m => ShellShapes.Apfsds(m),
            ["rack-apfsds-twopiece"] = m => ShellShapes.ApfsdsTwoPiece(m, false),
            ["rack-apfsds-twopiece-bag"] = m => ShellShapes.ApfsdsTwoPiece(m, true),
            ["rack-heatfs-twopiece"] = ShellShapes.HeatFsTwoPiece,
        };

        /// <summary>Builds a shell, case, charge or replay piece by key; false if the key is not one of these.</summary>
        public static bool Build(string key, Mesh m)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (Named.TryGetValue(key, out var b)) { b(m); return true; }
            int colon = key.IndexOf(':');
            if (colon < 0) return false;
            string kind = key.Substring(0, colon);
            var args = key.Substring(colon + 1).Split(':');
            var n = new double[args.Length];
            for (int i = 0; i < args.Length; i++)
                if (!double.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return false;
            switch (kind)
            {
                case "rack-apfsds" when n.Length == 2: ShellShapes.Apfsds(m, n[0], n[1]); return true;
                case "rack-apfsds-twopiece" when n.Length == 2: ShellShapes.ApfsdsTwoPiece(m, false, n[0], n[1]); return true;
                case "rack-apfsds-twopiece-bag" when n.Length == 2: ShellShapes.ApfsdsTwoPiece(m, true, n[0], n[1]); return true;
                case "shell-apfsds" when n.Length == 1: ShellShapes.ApfsdsFlight(m, n[0]); return true;
                case "shell-apfsds-bent" when n.Length == 1: ShellShapes.ApfsdsBent(m, n[0]); return true;
                case "case" when n.Length == 1: ShellShapes.Case(m, n[0], necked: false); return true;
                case "case-necked" when n.Length == 1: ShellShapes.Case(m, n[0], necked: true); return true;
                case "charge" when n.Length == 1: ShellShapes.CaseCharge(m, n[0]); return true;
                case "bag" when n.Length == 1: ShellShapes.BagCharge(m, n[0]); return true;
                default: return false;
            }
        }
    }
}
