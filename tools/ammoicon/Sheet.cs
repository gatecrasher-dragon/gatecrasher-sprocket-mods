using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

// "sheet <out.png> <icon.png>..." : the icons in a row on the HUD grey at 2x, then 1x underneath.
static partial class Program
{
    static bool TrySheet(string[] args)
    {
        if (args.Length < 3 || args[0] != "sheet") return false;
        var icons = new List<byte[]>();
        for (int i = 2; i < args.Length; i++) icons.Add(ReadPng(args[i]));
        int sc = 2, pad = 12, n = icons.Count;
        int pw = pad + n * (Size * sc + pad), ph = pad * 3 + Size * sc + Size;
        var img = new byte[pw * ph * 4];
        for (int k = 0; k < pw * ph; k++) { img[k * 4] = 38; img[k * 4 + 1] = 43; img[k * 4 + 2] = 49; img[k * 4 + 3] = 255; }
        for (int i = 0; i < n; i++)
        {
            int ox = pad + i * (Size * sc + pad);
            Blit(img, pw, icons[i], ox, pad, sc);
            Blit(img, pw, icons[i], ox + (Size * sc - Size) / 2, pad * 2 + Size * sc, 1);
        }
        WritePng(args[1], img, pw, ph);
        Console.WriteLine("sheet done");
        return true;
    }

    /// <summary>Reads the 100x100 RGBA PNGs this tool writes (filter 0 rows, one IDAT).</summary>
    static byte[] ReadPng(string path)
    {
        var b = File.ReadAllBytes(path);
        using var idat = new MemoryStream();
        int p = 8;
        while (p < b.Length)
        {
            int len = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
            string type = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
            if (type == "IDAT") idat.Write(b, p + 8, len);
            p += 12 + len;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream(); z.CopyTo(raw);
        var r = raw.ToArray();
        var img = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++) Array.Copy(r, y * (Size * 4 + 1) + 1, img, y * Size * 4, Size * 4);
        return img;
    }
}
