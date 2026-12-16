using System;
using FleshSqueeze.Core;

static class ParameterDefaultsTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new Parameters();
        check(p.Polynomial && p.Exponent == 12 && p.Smoothing == .5f && p.Iterations == 6, "new parameters use requested polynomial and smoothing defaults");
        check(p.OuterFeather == .003f && new TargetRecord().Static, "new defaults retain outer feather 0.3 display units and static mode");
        p.Exponent = 24;
        p.Validate();
        check(p.Exponent == 24, "exponent 24 is accepted without truncation");
        p.Exponent = 25;
        p.Validate();
        check(p.Exponent == 24, "exponent above new maximum is limited to 24");
        p.Exponent = 1;
        p.Validate();
        check(p.Exponent == 1.1f, "exponent minimum is unchanged");
        foreach (float exponent in new[]
        {
            12f,
            13f,
            18f,
            24f
        }

        )
        {
            p.Exponent = exponent;
            p.OuterFeather = 0;
            check(Math.Abs(p.Curve(0) + p.Depth) < 1e-8f && p.Curve(p.DistanceRange) == 0, "polynomial endpoints retain requested depth and zero boundary");
            float peak = p.FeatherStart;
            check(peak > 0 && peak < p.DistanceRange && Math.Abs(p.Curve(peak) - p.Bulge) < 1e-8f, "polynomial maximum retains bulge height across extended range");
            bool finite = true;
            for (int i = 0; i <= 256; i++)
            {
                float value = p.Curve(p.DistanceRange * i / 256);
                finite &= Numbers.Finite(value) && value >= -p.Depth - 1e-8f && value <= p.Bulge + 1e-8f;
            }

            check(finite, "extended polynomial has finite bounded displacement over full support");
        }
    }
}
