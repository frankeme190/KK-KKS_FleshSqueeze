using System;
using System.Diagnostics;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class Benchmark
{
    static Surface Grid(int width, int height, float xspan, float yspan, float offset)
    {
        var p = new V3[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float xx = ((float)x / (width - 1) - .5f) * xspan, yy = ((float)y / (height - 1) - .5f) * yspan;
                p[y * width + x] = new V3(xx, yy, (float)Math.Sin(xx * 9) * .012f + offset);
            }

        var t = new int[(width - 1) * (height - 1) * 6];
        int k = 0;
        for (int y = 0; y < height - 1; y++)
            for (int x = 0; x < width - 1; x++)
            {
                int a = y * width + x;
                t[k++] = a;
                t[k++] = a + 1;
                t[k++] = a + width + 1;
                t[k++] = a;
                t[k++] = a + width + 1;
                t[k++] = a + width;
            }

        return new Surface(p, t);
    }

    public static void Run()
    {
        RunCase(1);
        RunCase(6);
    }

    static void RunCase(int workers)
    {
        var target = Grid(201, 201, .4f, .4f, 0);
        var source = Grid(101, 41, .25f, .08f, .015f);
        var tree = new Bvh(target);
        var solver = new Solver
        {
            Profile = true,
            MaxWorkers = workers
        };
        var parameters = new Parameters();
        for (int i = 0; i < 64; i++)
            solver.Evaluate(target, tree, source, parameters, null, null);
        var watch = new Stopwatch();
        double total = 0, peak = 0;
        double[] stages = new double[4];
        const int frames = 64;
        for (int i = 0; i < frames; i++)
        {
            watch.Restart();
            tree.Refit();
            solver.Evaluate(target, tree, source, parameters, null, null);
            watch.Stop();
            double ms = watch.Elapsed.TotalMilliseconds;
            total += ms;
            peak = Math.Max(peak, ms);
            for (int s = 0; s < 4; s++)
                stages[s] += solver.StageMilliseconds[s];
        }

        Console.WriteLine("Workers " + workers + ": CORE BENCHMARK .NET 10, CPU only, 1 target / 1 source; target " + target.Positions.Length + " vertices / " + target.Triangles.Length / 3 + " triangles; source " + source.Positions.Length + " vertices; " + frames + " stationary frames; mean=" + (total / frames).ToString("F3") + " ms, peak=" + peak.ToString("F3") + " ms. Excludes Unity sampling/output/rendering; not an in-game FPS claim.");
        Console.WriteLine("Projection / coverage refit / target queries / blur, ms: " + string.Join(" / ", Array.ConvertAll(stages, v => (v / frames).ToString("F3"))));
    }
}
