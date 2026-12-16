using System;

internal static class JigglePlayerMonoChecks
{
    public static int Main()
    {
        try
        {
            string math = Environment.GetEnvironmentVariable("JIGGLE_MONO_MATH");
            if (!string.IsNullOrEmpty(math))
            {
                int code = JiggleMathTests.Main(new[] { math });
                if (code != 0) return code;
            }
            string directory = Environment.GetEnvironmentVariable("JIGGLE_DATA_OUT");
            if (!string.IsNullOrEmpty(directory))
                Console.WriteLine("PASS actual KK player Mono portable data " + JigglePortableDataChecks.Run(directory,
                    Environment.GetEnvironmentVariable("JIGGLE_DATA_IN")) + " assertions");
            Console.WriteLine("PASS KK player Mono runtime " + Environment.Version);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
