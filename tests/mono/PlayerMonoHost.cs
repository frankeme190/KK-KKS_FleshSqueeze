using System;
using System.Runtime.InteropServices;

// Runs the managed probe in the player's Mono DLL, not the Editor Mono executable.
static class PlayerMonoHost
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetDllDirectory(string directory);
    [DllImport("mono.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern void mono_set_dirs(string assemblyDirectory, string configurationDirectory);
    [DllImport("mono.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern void mono_set_assemblies_path(string path);
    [DllImport("mono.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr mono_jit_init_version(string name, string version);
    [DllImport("mono.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr mono_domain_assembly_open(IntPtr domain, string file);
    [DllImport("mono.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int mono_jit_exec(IntPtr domain, IntPtr assembly, int argc, IntPtr argv);

    static int Main(string[] args)
    {
        if (args.Length != 3)
            throw new ArgumentException("PlayerMonoHost <player-data> <managed-probe> <library-directory>");
        var managed = System.IO.Path.Combine(args[0], "Managed");
        var runtime = System.IO.Path.Combine(args[0], "Mono");
        Environment.SetEnvironmentVariable("MONO_PATH", managed + ";" + args[2]);
        SetDllDirectory(runtime);
        mono_set_dirs(managed, System.IO.Path.Combine(runtime, "etc"));
        mono_set_assemblies_path(managed + ";" + args[2]);
        var domain = mono_jit_init_version("FleshSqueeze KK player probe", "v2.0.50727");
        var assembly = mono_domain_assembly_open(domain, args[1]);
        if (assembly == IntPtr.Zero)
            throw new InvalidOperationException("Player Mono could not load managed probe");
        var name = Marshal.StringToHGlobalAnsi(args[1]);
        var arguments = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(arguments, name);
            return mono_jit_exec(domain, assembly, 1, arguments);
        }
        finally
        {
            Marshal.FreeHGlobal(arguments);
            Marshal.FreeHGlobal(name);
        }
    }
}
