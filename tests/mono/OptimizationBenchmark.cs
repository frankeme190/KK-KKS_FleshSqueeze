using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

static class OptimizationBenchmark
{
    const int Warmup = 36, Frames = 90;
    static string N(double x) => x.ToString("R",CultureInfo.InvariantCulture);
    static int Main()
    {
        try
        {
            string directory = Environment.GetEnvironmentVariable("FLESHSQUEEZE_SHELL_REPORT"); Directory.CreateDirectory(directory);
            var rows = new List<string> { "case,vertices,positive_follow,mean_ms,p95_ms,p99_ms,query_ms,local_ms,global_ms,safety_ms,quality_ms,query_vertices,triangle_projections,hinge_projections,attachment_mean,minimum_area_ratio,gc0,peak_bytes" };
            foreach (string name in new[] { "dense-original", "sparse-original", "free-original", "dense-area" }) Run(directory,name,rows);
            File.WriteAllLines(Path.Combine(directory,"benchmark.csv"),rows.ToArray());
            File.WriteAllText(Path.Combine(directory,"player.txt"),"PASS four deterministic 4225-vertex CPU shell/attachment fixtures, 36 warmup + 90 poses, no render; no game FPS claim.\n");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static double Field(object item,string name) { var f = item.GetType().GetField(name); return f == null ? -1 : Convert.ToDouble(f.GetValue(item)); }
    static void Run(string directory,string name,List<string> rows)
    {
        var source = GlobalShellTests.Grid(64,64); var weld = new WeldMap(Enumerable.Range(0,source.Positions.Length).ToArray());
        var body = new Surface((V3[])source.Positions.Clone(),source.Triangles); var goals = new V3[body.Positions.Length];
        var frame = new FollowSurface { Input=body,Bvh=new Bvh(body),Final=goals };
        var settings = new FollowSettings { Strength=1,Range=.02f,MaxMove=0,Thickness=0,Iterations=6,StableContact=false };
        var integration = typeof(ShellSettings).GetField("Integration");
        if (integration != null) integration.SetValue(settings.Shell,Enum.ToObject(integration.FieldType,name=="dense-area"?0:1));
        if (name=="free-original") settings.Shell.Strain=settings.Shell.Bending=settings.Shell.Rigid=settings.Shell.Thickness=settings.Shell.Volume=0;
        var follow = new float[goals.Length]; int positive=0;
        for (int i=0;i<follow.Length;i++) if(name!="sparse-original" || i%32==0) { follow[i]=1; positive++; }
        var shell = new GlobalShell(source,weld,256,.02f) { MaxWorkers=4 }; var contact = new FollowAttachment(goals.Length) { MaxWorkers=4 };
        var samples=new double[Frames]; double attach=0,local=0,global=0,safety=0,quality=0; int gc=0; long peak=0;
        var watch=new Stopwatch(); var part=new Stopwatch();
        for(int pose=-Warmup;pose<Frames;pose++)
        {
            for(int i=0;i<goals.Length;i++) { var p=body.Positions[i]; goals[i]=p+new V3(0,0,.012f*(float)Math.Exp(-(p.X*p.X+p.Y*p.Y)/.001)+.00005f*(float)Math.Sin((pose+Warmup)*.3)); }
            if(pose==0) { GC.Collect();gc=GC.CollectionCount(0); }
            watch.Reset(); watch.Start(); shell.Begin(source.Positions); shell.AddFields(null,null,null,1,settings.Shell); shell.SetRigidGroups(new float[0][]);
            part.Reset();part.Start();contact.Project(shell,frame,settings,follow);double query=part.Elapsed.TotalMilliseconds;
            shell.Solve(.35f,0,0,6,0,.35f);
            double total=watch.Elapsed.TotalMilliseconds;
            if(shell.Quality.FlippedTriangles!=0 || shell.Output.Any(p=>!p.IsFinite)) throw new Exception(name+" illegal output");
            if(pose>=0) { samples[pose]=total;attach+=query;local+=shell.Quality.LocalMilliseconds;global+=shell.Quality.GlobalMilliseconds;safety+=shell.Quality.SafetyMilliseconds;quality+=Math.Max(0,Field(shell.Quality,"QualityMilliseconds"));peak=Math.Max(peak,GC.GetTotalMemory(false)); }
        }
        using(var writer=new BinaryWriter(File.Create(Path.Combine(directory,name+"-positions.bin")))) foreach(var p in shell.Output) { writer.Write(p.X);writer.Write(p.Y);writer.Write(p.Z); }
        var counter=typeof(FollowAttachment).GetProperty("QueriedVertices");double queries=counter==null?-1:Convert.ToDouble(counter.GetValue(contact,null));
        double mean=samples.Average();Array.Sort(samples);
        rows.Add(string.Join(",",new[]{name,goals.Length.ToString(),positive.ToString(),N(mean),N(samples[(int)Math.Ceiling(Frames*.95)-1]),N(samples[(int)Math.Ceiling(Frames*.99)-1]),N(attach/Frames),N(local/Frames),N(global/Frames),N(safety/Frames),N(quality/Frames),N(queries),N(Field(shell.Quality,"ProjectedTriangles")),N(Field(shell.Quality,"ProjectedHinges")),N(shell.Quality.AttachmentMean),N(shell.Quality.MinimumSignedAreaRatio),(GC.CollectionCount(0)-gc).ToString(),peak.ToString()}));
    }
}
