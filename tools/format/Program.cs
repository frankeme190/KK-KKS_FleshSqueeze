using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

class Format
{
    static int Main(string[] args)
    {
        int count=0;string root=Path.GetFullPath(args[0]);
        var paths=Directory.GetFiles(Path.Combine(root,"src"),"*.cs",SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root,"tests"),"*.cs",SearchOption.TopDirectoryOnly))
            .Concat(Directory.GetFiles(Path.Combine(root,"tests/kks"),"*.cs"))
            .Concat(Directory.GetFiles(Path.Combine(root,"tools"),"*.cs",SearchOption.TopDirectoryOnly));
        foreach(string path in paths)
        {
            string source=File.ReadAllText(path);var tree=CSharpSyntaxTree.ParseText(source);
            var errors=tree.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
            if(errors.Length>0){Console.Error.WriteLine(path+": "+string.Join("; ",errors.Select(d=>d.ToString())));return 1;}
            string formatted=tree.GetRoot().NormalizeWhitespace("    ","\r\n").ToFullString().TrimEnd('\r','\n')+"\r\n";
            if(formatted!=source){File.WriteAllText(path,formatted,new UTF8Encoding(false));count++;}
        }
        Console.WriteLine("Formatted "+count+" C# files");return 0;
    }
}
