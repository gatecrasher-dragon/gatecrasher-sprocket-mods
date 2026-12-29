using System;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace Prerender;

internal static partial class Program
{
    /// <summary>Debug: prints the sign of a private link field (Vanilla.&lt;name&gt;) over an x-z slice at height y:
    /// '#' solid, '.' empty. Rows run z from z1 down to z0.</summary>
    static void SdfSlice(string name, float y, float x0, float x1, float z0, float z1, float step)
    {
        var mi = typeof(TrackExpansion.Models.Vanilla).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
                 ?? throw new ArgumentException(name);
        var f = (Func<Vector3, float>)Delegate.CreateDelegate(typeof(Func<Vector3, float>), mi);
        var sb = new StringBuilder();
        for (float z = z1; z >= z0 - 1e-6f; z -= step)
        {
            sb.Append($"{z,7:0.000} ");
            for (float x = x0; x <= x1 + 1e-6f; x += step) sb.Append(f(new Vector3(x, y, z)) < 0 ? '#' : '.');
            sb.Append('\n');
        }
        Console.Write(sb.ToString());
    }
}
