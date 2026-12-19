using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Bake = ModuleOverhaul.Models.Bake;
using ModelMesh = ModuleOverhaul.Models.StereoModel.Mesh;
using Prepared = ModuleOverhaul.BakedLook.Prepared;

namespace ModuleOverhaul
{
    /// <summary>
    /// Finished bakes kept on disk between game launches, as ready BC3 textures. A bake is filed under a hash of what went
    /// into it: the model's geometry, its finishes, the atlas size and <see cref="Version"/>. A new build of the mod therefore
    /// reuses every bake whose model did not change; a changed model bakes afresh.
    /// </summary>
    internal static class BakeCache
    {
        /// <summary>Raise when the baker itself changes (wear, grime, normals, packing): every model then bakes again.</summary>
        internal const int Version = 2;

        private const uint Magic = 0x4B42_4F4D;   // "MOBK"
        private const int StaleDays = 21;          // files not used for this long are deleted
        private static string dir;

        private static string Dir()
        {
            if (dir != null) return dir;
            string root = Path.Combine(BepInEx.Paths.CachePath, "ModuleOverhaul");
            dir = Path.Combine(root, "bakes-v" + Version);
            try
            {
                Directory.CreateDirectory(dir);
                foreach (var old in Directory.GetDirectories(root))   // earlier layouts and versions
                    if (!string.Equals(Path.GetFullPath(old), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase))
                        try { Directory.Delete(old, true); } catch { }
                foreach (var f in Directory.GetFiles(dir))
                    if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalDays > StaleDays)
                        try { File.Delete(f); } catch { }
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Bake cache unavailable: {e.Message}"); }
            return dir;
        }

        /// <summary>The name a bake is filed under: a hash of everything the bake is made from.</summary>
        internal static string Id(string key, ModelMesh m, Bake.Finish[] finishes, int size)
        {
            using var sha = SHA256.Create();
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                w.Write(Version); w.Write(size); w.Write(key ?? "");
                w.Write(m.P.Count);
                foreach (var v in m.P) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
                foreach (var v in m.N) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
                foreach (var v in m.UV) { w.Write(v.X); w.Write(v.Y); }
                w.Write(m.T.Count);
                foreach (int t in m.T) w.Write(t);
                foreach (int s in m.Sub) w.Write(s);
                if (finishes != null)
                    foreach (var f in finishes)
                    {
                        if (f == null) { w.Write(false); continue; }
                        w.Write(true); w.Write(f.Name ?? "");
                        w.Write(f.Colour.X); w.Write(f.Colour.Y); w.Write(f.Colour.Z);
                        w.Write(f.Metal); w.Write(f.Smooth); w.Write(f.TankPaint); w.Write(f.Grime); w.Write(f.PaintMask);
                        w.Write((int)f.Wear);
                        w.Write(f.Under.X); w.Write(f.Under.Y); w.Write(f.Under.Z);
                    }
            }
            var hash = sha.ComputeHash(ms.ToArray());
            var sb = new StringBuilder(40);
            for (int i = 0; i < 16; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }

        /// <summary>The bake filed under this id, or null.</summary>
        internal static Prepared Load(string id, int size)
        {
            string f = Path.Combine(Dir(), id + ".bin");
            try
            {
                if (!File.Exists(f)) return null;
                Prepared p;
                using (var fs = File.OpenRead(f))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                using (var r = new BinaryReader(gz))
                {
                    if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) return null;
                    var m = new Bake.Maps { Size = r.ReadInt32(), TexelsPerMetre = r.ReadSingle() };
                    if (m.Size != size) return null;
                    int n = r.ReadInt32();
                    m.UV = new System.Numerics.Vector2[n];
                    for (int i = 0; i < n; i++) m.UV[i] = new System.Numerics.Vector2(r.ReadSingle(), r.ReadSingle());
                    p = new Prepared { Maps = m, Base = Bytes(r), Arm = Bytes(r), Normal = Bytes(r), Dpm = Bytes(r), Mask = Bytes(r) };
                }
                try { File.SetLastWriteTimeUtc(f, DateTime.UtcNow); } catch { }   // in use: not stale
                return p;
            }
            catch (Exception e) { Plugin.Verb($"Bake cache: {id} unreadable ({e.Message}); baking."); return null; }
        }

        private static byte[] Bytes(BinaryReader r)
        {
            int n = r.ReadInt32();
            var b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException();
            return b;
        }

        internal static void Save(string id, Prepared p)
        {
            if (p?.Maps == null) return;
            string f = Path.Combine(Dir(), id + ".bin"), tmp = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = File.Create(tmp))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                using (var w = new BinaryWriter(gz))
                {
                    var m = p.Maps;
                    w.Write(Magic); w.Write(Version); w.Write(m.Size); w.Write(m.TexelsPerMetre);
                    w.Write(m.UV.Length);
                    foreach (var v in m.UV) { w.Write(v.X); w.Write(v.Y); }
                    foreach (var b in new[] { p.Base, p.Arm, p.Normal, p.Dpm, p.Mask }) { w.Write(b.Length); w.Write(b); }
                }
                File.Move(tmp, f, true);
            }
            catch (Exception e)
            {
                Plugin.Verb($"Bake cache: {id} not saved ({e.Message}).");
                try { File.Delete(tmp); } catch { }
            }
        }
    }
}
