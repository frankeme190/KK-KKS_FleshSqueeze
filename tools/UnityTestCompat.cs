using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class UnityTestCompat
{
    public static string ReportDirectory
    {
        get
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/test-results"));
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static string AssetsDirectory
    {
        get
        {
#if KK
            string path = Path.Combine(ReportDirectory, "kk-ui-assets");
            Directory.CreateDirectory(path);
            return path;
#else
            return ReportDirectory;
#endif
        }
    }
#if KK
    public static IEnumerable<TResult> Zip<TFirst, TSecond, TResult>(this IEnumerable<TFirst> first, IEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> combine)
    {
        using (var left = first.GetEnumerator())
        using (var right = second.GetEnumerator())
            while (left.MoveNext() && right.MoveNext())
                yield return combine(left.Current, right.Current);
    }

    public static void Restart(this Stopwatch watch)
    {
        watch.Reset();
        watch.Start();
    }
#endif
}
