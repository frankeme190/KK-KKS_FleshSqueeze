using System;
using System.IO;

static class ShellHost
{
    static int Main()
    {
        try
        {
            int checks = 0;
            GlobalShellTests.Run((ok, message) => { if (!ok) throw new Exception(message); checks++; });
            string report = Environment.GetEnvironmentVariable("FLESHSQUEEZE_SHELL_REPORT");
            ShellComparison.Run(report, 40);
            File.WriteAllText(Path.Combine(report, "player.txt"), "PASS " + checks + " Global Shell numerical assertions in actual player Mono; benchmark includes CPU BVH attachment and managed solve, excludes rendering/game scene FPS.\n");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
