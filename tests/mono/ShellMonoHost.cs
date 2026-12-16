using System;
using System.IO;
using System.Runtime.InteropServices;

static class ShellMonoHost
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetDllDirectory(string directory);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll")] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetDirs(string managed, string config);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetPath(string path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Init(string name, string version);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Open(IntPtr domain, string file);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Exec(IntPtr domain, IntPtr assembly, int argc, IntPtr argv);
    static T Function<T>(IntPtr library, string name) where T : class
    {
        var symbol = GetProcAddress(library, name);
        if (symbol == IntPtr.Zero) throw new InvalidOperationException("Missing Mono entry point " + name);
        return Marshal.GetDelegateForFunctionPointer(symbol, typeof(T)) as T;
    }
    static int Main(string[] args)
    {
        if (args.Length != 6) throw new ArgumentException("ShellMonoHost <mono-dll> <managed> <config> <probe> <libraries> <runtime-version>");
        Environment.SetEnvironmentVariable("MONO_PATH", args[1] + ";" + args[4]);
        SetDllDirectory(Path.GetDirectoryName(args[0])); var library = LoadLibrary(args[0]);
        if (library == IntPtr.Zero) throw new InvalidOperationException("Player Mono could not load");
        Function<SetDirs>(library, "mono_set_dirs")(args[1], args[2]);
        Function<SetPath>(library, "mono_set_assemblies_path")(args[1] + ";" + args[4]);
        var domain = Function<Init>(library, "mono_jit_init_version")("FleshSqueeze isolated shell probe", args[5]);
        var assembly = Function<Open>(library, "mono_domain_assembly_open")(domain, args[3]);
        if (assembly == IntPtr.Zero) throw new InvalidOperationException("Player Mono could not load probe");
        var name = Marshal.StringToHGlobalAnsi(args[3]); var argv = Marshal.AllocHGlobal(IntPtr.Size);
        try { Marshal.WriteIntPtr(argv, name); return Function<Exec>(library, "mono_jit_exec")(domain, assembly, 1, argv); }
        finally { Marshal.FreeHGlobal(argv); Marshal.FreeHGlobal(name); }
    }
}
