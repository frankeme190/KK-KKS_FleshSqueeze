using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

public static class ShellComparison
{
    static readonly float[][] Masks = new float[0][];
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static void Run(string directory, int samples = 80, float strain = -1, float bendingWeight = -1)
    {
        Directory.CreateDirectory(directory);
        var lines = new List<string> { "host,case,algorithm,vertices,mean_ms,p95_ms,p99_ms,attachment_mean,attachment_p95,max_edge_error,mean_bending_deg,min_singular,max_singular,max_shear,min_area_ratio,planar_flip_count,local_ms,global_ms,attachment_ms,managed_peak_bytes,gc0,assembly_ms,system_ms,safety_ms" };
        foreach (var shape in new[] { "bump", "fold-compression", "rigid-ornament", "belt", "strong-rotation", "near-flip" })
            Compare(lines, shape, 20, 10, Math.Min(samples, 40), strain, bendingWeight);
        foreach (var n in new[] { 12, 30, 64 }) Compare(lines, "dense-" + n, n, n, samples, strain, bendingWeight);
        File.WriteAllLines(Path.Combine(directory, "shell-comparison.csv"), lines.ToArray());
    }
    static void Compare(List<string> lines, string name, int x, int y, int samples, float strain, float bendingWeight)
    {
        bool folded = name == "fold-compression" || name == "belt";
        var source = GlobalShellTests.Grid(x, y, folded);
        // For the forced crossing fixture pin an edge while the body target crosses its plane.
        var fixedValues = name == "near-flip" ? source.Positions.Select(p => p.Y <= -.0599f || p.X >= .0999f && p.Y >= .0599f ? 1f : 0f).ToArray() : null;
        var rigidity = name == "rigid-ornament" ? Enumerable.Repeat(1f, source.Positions.Length).ToArray() : null;
        var body = new Surface((V3[])source.Positions.Clone(), source.Triangles);
        var final = new V3[body.Positions.Length]; var frame = new FollowSurface { Input = body, Bvh = new Bvh(body), Final = final };
        var config = new FollowSettings { Range = .02f, Nodes = 256, Iterations = 6, MaxMove = 0, Thickness = 0, StableContact = true, BalancedConstraints = true };
        if (strain >= 0) config.Shell.Strain = strain; if (bendingWeight >= 0) config.Shell.Bending = bendingWeight;
        var weld = new WeldMap(Enumerable.Range(0, source.Positions.Length).ToArray());
        foreach (bool shellMode in new[] { false, true })
        {
            var shell = shellMode ? new GlobalShell(source, weld, config.Nodes, config.ThicknessRange) : null;
            var graph = shellMode ? null : new FollowGraph(source, weld, config.Nodes, config.ThicknessRange);
            var query = new FollowAttachment(shellMode ? shell.Input.Length : graph.Nodes.Length);
            query.MaxWorkers = 4;
            if (shell != null) shell.MaxWorkers = 4; else graph.MaxWorkers = 4;
            var assemblyTimes = new double[samples]; var systemTimes = new double[samples]; var safetyTimes = new double[samples];
            var elapsed = new double[samples]; var attachTimes = new double[samples]; var localTimes = new double[samples]; var globalTimes = new double[samples];
            V3[] output = null; var watch = new Stopwatch(); int gc = 0; long peak = 0;
            for (int sample = -12; sample < samples; sample++)
            {
                for (int i = 0; i < final.Length; i++)
                {
                    var p = body.Positions[i]; float phase = .00005f * (float)Math.Sin((sample + 12) * .3);
                    if (name == "fold-compression") final[i] = new V3(p.X * .55f, p.Y, p.Z + phase);
                    else if (name == "rigid-ornament") final[i] = new V3(p.X * .75f, p.Y * 1.12f, p.Z + .008f + phase);
                    else if (name == "belt") final[i] = new V3((float)Math.Sin(p.X * 8) / 8, p.Y, p.Z + .1f * (1 - (float)Math.Cos(p.X * 8)) + phase);
                    else if (name == "strong-rotation") final[i] = new V3(-p.X, -p.Y, p.Z + .003f + phase);
                    else if (name == "near-flip") final[i] = new V3(p.X, -.06f - (p.Y + .06f) * .75f, p.Z + phase);
                    else final[i] = p + new V3(0, 0, .012f * (float)Math.Exp(-(p.X * p.X + p.Y * p.Y) / .001) + phase);
                }
                if (sample == 0) { GC.Collect(); gc = GC.CollectionCount(0); }
                watch.Reset(); watch.Start();
                if (shellMode)
                {
                    shell.Begin(source.Positions); shell.AddFields(null, rigidity, fixedValues, 1, config.Shell); shell.SetRigidGroups(Masks);
                    query.Project(shell, frame, config, null); double attach = watch.Elapsed.TotalMilliseconds;
                    output = shell.Solve(config.Preserve, 0, 0, config.Iterations, 0, config.Correction);
                    if (sample >= 0) { assemblyTimes[sample] = shell.Quality.AssemblyMilliseconds; systemTimes[sample] = shell.Quality.SystemMilliseconds; safetyTimes[sample] = shell.Quality.SafetyMilliseconds; attachTimes[sample] = attach; localTimes[sample] = shell.Quality.LocalMilliseconds; globalTimes[sample] = shell.Quality.GlobalMilliseconds; }
                }
                else
                {
                    graph.Begin(source.Positions); graph.AddFields(null, rigidity, fixedValues, 1); graph.SetRigidGroups(Masks);
                    query.Project(graph, frame, config, null); double attach = watch.Elapsed.TotalMilliseconds;
                    output = graph.Solve(config.Preserve, 0, 0, config.Iterations, 0, config.Correction, true);
                    if (sample >= 0) { attachTimes[sample] = attach; localTimes[sample] = graph.SolveMilliseconds[0]; globalTimes[sample] = graph.SolveMilliseconds[1] + graph.SolveMilliseconds[2]; }
                }
                if (sample >= 0) { elapsed[sample] = watch.Elapsed.TotalMilliseconds; peak = Math.Max(peak, GC.GetTotalMemory(false)); }
                if (output.Any(p => !p.IsFinite)) throw new Exception("Non-finite comparison output " + name);
            }
            // Source==body rest makes the surface targets analytically final, no unknown graph blend.
            var errors = output.Select((p, i) => (p - final[i]).Length).OrderBy(e => e).ToArray();
            double edge = 0, bending = 0, minSingular = double.PositiveInfinity, maxSingular = 0, shearMax = 0, minArea = double.PositiveInfinity; int flips = 0;
            var edgeFaces = new Dictionary<long, int[]>(); int hingeCount = 0;
            for (int k = 0; k < source.Triangles.Length; k += 3)
            {
                int a = source.Triangles[k], b = source.Triangles[k + 1], c = source.Triangles[k + 2];
                var e = source.Positions[b] - source.Positions[a]; var v = source.Positions[c] - source.Positions[a]; var de = output[b] - output[a]; var dv = output[c] - output[a];
                double length = e.Length, u = ShellMath.Dot(e, v) / length, height = V3.Cross(e, v).Length / length;
                V3 p0, p1; float low, high, shear;
                ShellMath.Strain(de / (float)length, (dv - de * (float)(u / length)) / (float)height, .9f, 1.1f, out p0, out p1, out low, out high, out shear);
                minSingular = Math.Min(minSingular, low); maxSingular = Math.Max(maxSingular, high); shearMax = Math.Max(shearMax, shear);
                minArea = Math.Min(minArea, V3.Cross(de, dv).Length / V3.Cross(e, v).Length);
                if (!folded && name != "strong-rotation" && ShellMath.Dot(V3.Cross(e, v), V3.Cross(de, dv)) <= 0) flips++;
                for (int j = 0; j < 3; j++)
                {
                    int ia = source.Triangles[k + j], ib = source.Triangles[k + (j + 1) % 3], ic = source.Triangles[k + (j + 2) % 3];
                    edge = Math.Max(edge, Math.Abs((output[ia] - output[ib]).Length / (source.Positions[ia] - source.Positions[ib]).Length - 1));
                    long key = ((long)Math.Min(ia, ib) << 32) | (uint)Math.Max(ia, ib); int[] prior;
                    if (!edgeFaces.TryGetValue(key, out prior)) edgeFaces[key] = new[] { ia, ib, ic };
                    else { bending += Math.Abs(ShellMath.Wrap(ShellMath.HingeAngle(output[prior[0]], output[prior[1]], output[prior[2]], output[ic]) - ShellMath.HingeAngle(source.Positions[prior[0]], source.Positions[prior[1]], source.Positions[prior[2]], source.Positions[ic]))); hingeCount++; }
                }
            }
            var sorted = (double[])elapsed.Clone(); Array.Sort(sorted);
            var values = new object[] { System.Runtime.InteropServices.RuntimeEnvironment.GetSystemVersion(), name, shellMode ? "GlobalShell" : "Legacy", source.Positions.Length, elapsed.Average(), sorted[(int)Math.Ceiling(samples * .95) - 1], sorted[(int)Math.Ceiling(samples * .99) - 1], errors.Average(), errors[(int)Math.Ceiling(errors.Length * .95) - 1], edge, bending / Math.Max(1, hingeCount) * 180 / Math.PI, minSingular, maxSingular, shearMax, minArea, flips, localTimes.Average(), globalTimes.Average(), attachTimes.Average(), peak, GC.CollectionCount(0) - gc, assemblyTimes.Average(), systemTimes.Average(), safetyTimes.Average() };
            string row = string.Join(",", values.Select(o => Convert.ToString(o, Invariant)).ToArray()); lines.Add(row);
            Console.WriteLine(row);
        }
    }
}
