using System;
using System.IO;
using System.Reflection;
using Sprocket.Vehicles;

namespace AmmoOverhaul
{
    internal enum RackKind
    {
        Vanilla,
        Projectile,
        Charge,
        /// <summary>An autocannon magazine: complete rounds, fed straight to the gun (Magazines.cs).</summary>
        Magazine,
    }

    /// <summary>
    /// Both custom racks reuse the game's own "ammoRack" + "ammoRackModel" component types, so the
    /// designer, blueprint saving, shell-slot (cannon link) picker and damage model all work as
    /// they do for the vanilla rack. A rack's role is decided by the part it belongs to.
    /// </summary>
    internal static class RackKinds
    {
        public const string ProjectileRackGuid = "be6d9ef0-9e3f-4a13-9825-040f7bfc5746";
        public const string ChargeRackGuid = "04ed4b86-5232-402c-a6af-9b28a60ed8e5";
        public const string ProjectileRackName = "projectileRack";
        public const string ChargeRackName = "chargeRack";
        public const string MagazineGuid = "3f0b8a52-6c1e-4d7a-9b2f-5e8c41d7a903";
        public const string MagazineName = "magazine";

        public static RackKind FromGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return RackKind.Vanilla;
            if (string.Equals(guid, ProjectileRackGuid, StringComparison.OrdinalIgnoreCase)) return RackKind.Projectile;
            if (string.Equals(guid, ChargeRackGuid, StringComparison.OrdinalIgnoreCase)) return RackKind.Charge;
            if (string.Equals(guid, MagazineGuid, StringComparison.OrdinalIgnoreCase)) return RackKind.Magazine;
            return RackKind.Vanilla;
        }

        public static RackKind Of(VehicleComponent component)
        {
            if (component == null) return RackKind.Vanilla;
            try
            {
                var obj = component.VehicleObject;
                if (obj == null) obj = component.GetComponentInParent<VehicleObject>();
                return obj == null ? RackKind.Vanilla : FromGuid(obj.GUID);
            }
            catch
            {
                return RackKind.Vanilla;
            }
        }

        public static string ReadResource(string fileName)
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("AmmoOverhaul.Resources." + fileName)
                ?? throw new FileNotFoundException("Embedded resource missing: " + fileName);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
