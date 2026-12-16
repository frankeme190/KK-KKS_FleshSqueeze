using System;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class ShadingTests
{
    public static void Run(Action<bool, string> check)
    {
        var z = new V3(0, 0, 1);
        var x = new V3(1, 0, 0);
        var authored = new V3(.2f, .3f, 1).Normalized;
        var rotated = Shading.Rotate(authored, z, x);
        check((rotated - new V3(authored.Z, authored.Y, -authored.X)).Length < 2e-6f, "normal rotation preserves authored offset through 90 degrees");
        check(Math.Abs(rotated.Length - 1) < 2e-6f, "transport preserves normal length");
        check((Shading.Rotate(authored, z, z) - authored).Length == 0, "zero deformation retains authored normal exactly");
        check((Shading.Rotate(authored, V3.Zero, z) - authored).Length == 0, "degenerate geometry retains authored shading");
        check(Shading.Rotate(authored, z, -z).IsFinite && Math.Abs(Shading.Rotate(authored, z, -z).Length - 1) < 2e-6f, "opposite normals use a finite deterministic rotation");
        var p = new[]
        {
            V3.Zero,
            new V3(10, 0, 0),
            new V3(0, 10, 0),
            new V3(0, 0, 1),
            new V3(0, 1, 0)
        };
        var triangles = new[]
        {
            0,
            1,
            2,
            0,
            4,
            3
        };
        var normals = new V3[p.Length];
        new NormalBuffer(p.Length, triangles).CalculateShading(p, normals);
        check((normals[0] - new V3(1, 0, 1).Normalized).Length < 2e-6f, "corner weighting ignores 100:1 face-area imbalance");
        var refined = new[]
        {
            V3.Zero,
            new V3(10, 0, 0),
            new V3(0, 10, 0),
            new V3(0, 0, 1),
            new V3(0, 1, 0),
            new V3(5, 5, 0)
        };
        var split = new V3[refined.Length];
        new NormalBuffer(refined.Length, new[] { 0, 1, 5, 0, 5, 2, 0, 4, 3 }).CalculateShading(refined, split);
        check((split[0] - normals[0]).Length < 2e-6f, "coplanar subdivision does not change corner-weighted boundary normal");
        new NormalBuffer(3, new[] { 0, 1, 2 }).CalculateShading(new V3[3], split = new V3[3]);
        check(split.All(n => n.IsFinite && n.Length == 0), "collapsed triangles produce finite shading");
    }
}
