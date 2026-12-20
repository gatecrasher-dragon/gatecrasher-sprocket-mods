using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Reads every mesh in game asset bundles and writes it as an OBJ (positions, normals), for reference while modelling.
/// Batchmode: -executeMethod MeshDump.Run -dumpIn "bundle;bundle" -dumpOut folder. Meshes that are not CPU-readable are
/// read back from their GPU vertex buffer.
/// </summary>
public static class MeshDump
{
    public static void Run()
    {
        string[] args = System.Environment.GetCommandLineArgs();
        string inList = null, outDir = null;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "-dumpIn") inList = args[i + 1];
            if (args[i] == "-dumpOut") outDir = args[i + 1];
        }
        Directory.CreateDirectory(outDir);
        foreach (var path in inList.Split(';'))
        {
            var b = AssetBundle.LoadFromFile(path);
            if (b == null) { Debug.LogError("MESHDUMP cannot load " + path); continue; }
            foreach (var m in b.LoadAllAssets<Mesh>())
            {
                try { Write(m, Path.Combine(outDir, m.name + ".obj")); }
                catch (System.Exception e) { Debug.LogError("MESHDUMP " + m.name + ": " + e); }
            }
            b.Unload(true);
        }
        EditorApplication.Exit(0);
    }

    static void Write(Mesh m, string file)
    {
        Vector3[] pos, nrm;
        if (m.isReadable) { pos = m.vertices; nrm = m.normals; }
        else ReadGpu(m, out pos, out nrm);
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine($"# {m.name} bounds {m.bounds.size.ToString("F4")} verts {m.vertexCount} sub {m.subMeshCount}");
        foreach (var p in pos) sb.AppendLine(string.Format(ci, "v {0} {1} {2}", p.x, p.y, p.z));
        if (nrm != null) foreach (var n in nrm) sb.AppendLine(string.Format(ci, "vn {0} {1} {2}", n.x, n.y, n.z));
        for (int s = 0; s < m.subMeshCount; s++)
        {
            sb.AppendLine("g sub" + s);
            var idx = m.isReadable ? m.GetTriangles(s) : ReadIndices(m, s);
            for (int i = 0; i + 2 < idx.Length; i += 3)
                sb.AppendLine($"f {idx[i] + 1}//{idx[i] + 1} {idx[i + 1] + 1}//{idx[i + 1] + 1} {idx[i + 2] + 1}//{idx[i + 2] + 1}");
        }
        File.WriteAllText(file, sb.ToString());
        Debug.Log($"MESHDUMP wrote {file} ({m.vertexCount} verts)");
    }

    static void ReadGpu(Mesh m, out Vector3[] pos, out Vector3[] nrm)
    {
        int n = m.vertexCount;
        pos = new Vector3[n]; nrm = null;
        m.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
        int sp = m.GetVertexAttributeStream(VertexAttribute.Position);
        using var buf = m.GetVertexBuffer(sp);
        int stride = m.GetVertexBufferStride(sp);
        var raw = new byte[stride * n];
        buf.GetData(raw);
        int po = m.GetVertexAttributeOffset(VertexAttribute.Position);
        var pf = m.GetVertexAttributeFormat(VertexAttribute.Position);
        bool hasN = m.HasVertexAttribute(VertexAttribute.Normal) && m.GetVertexAttributeStream(VertexAttribute.Normal) == sp;
        int no = hasN ? m.GetVertexAttributeOffset(VertexAttribute.Normal) : 0;
        var nf = hasN ? m.GetVertexAttributeFormat(VertexAttribute.Normal) : VertexAttributeFormat.Float32;
        if (hasN) nrm = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            pos[i] = Read3(raw, i * stride + po, pf);
            if (hasN) nrm[i] = Read3(raw, i * stride + no, nf);
        }
    }

    static Vector3 Read3(byte[] b, int o, VertexAttributeFormat f)
    {
        if (f == VertexAttributeFormat.Float16)
            return new Vector3(Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, o)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, o + 2)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, o + 4)));
        if (f == VertexAttributeFormat.SNorm8)
            return new Vector3((sbyte)b[o] / 127f, (sbyte)b[o + 1] / 127f, (sbyte)b[o + 2] / 127f);
        return new Vector3(System.BitConverter.ToSingle(b, o), System.BitConverter.ToSingle(b, o + 4), System.BitConverter.ToSingle(b, o + 8));
    }

    static int[] ReadIndices(Mesh m, int s)
    {
        m.indexBufferTarget |= GraphicsBuffer.Target.Raw;
        var d = m.GetSubMesh(s);
        using var buf = m.GetIndexBuffer();
        bool i16 = m.indexFormat == IndexFormat.UInt16;
        int total = buf.count;
        var o = new int[d.indexCount];
        if (i16)
        {
            var all = new ushort[(total + 1) / 2 * 2];
            var raw = new byte[buf.count * buf.stride];
            buf.GetData(raw);
            for (int i = 0; i < d.indexCount; i++) o[i] = System.BitConverter.ToUInt16(raw, (d.indexStart + i) * 2) + d.baseVertex;
        }
        else
        {
            var raw = new byte[buf.count * buf.stride];
            buf.GetData(raw);
            for (int i = 0; i < d.indexCount; i++) o[i] = System.BitConverter.ToInt32(raw, (d.indexStart + i) * 4) + d.baseVertex;
        }
        return o;
    }
}
