using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Geometry;

public static class OptimizationTests
{
    sealed class Query : IFollowQuery
    {
        public readonly Bvh Bvh;
        public int Count;
        public Query(Surface mesh) { Bvh = new Bvh(mesh); }
        public void Nearest(V3[] points, float range, SurfaceHit[] hits)
        {
            Count += points.Length;
            for (int i = 0; i < points.Length; i++) hits[i] = Bvh.Nearest(points[i], range);
        }
    }
    public static void Run(Action<bool, string> check, string reportDirectory = null)
    {
        Sparse(check); Materials(check); Density(check, reportDirectory);
        var timing = new ShellTiming(); foreach (double v in new[] { 3.0, 1.0, 2.0 }) timing.Record(v);
        check(timing.Percentile(.5) == 2 && timing.Percentile(.99) == 3, "cached percentiles retain order statistics");
        timing.Writeback(10);
        check(timing.Percentile(.99) == 12, "writeback invalidates percentile cache");
    }
    static void Sparse(Action<bool, string> check)
    {
        var source = GlobalShellTests.Grid(12, 8); var body = new Surface((V3[])source.Positions.Clone(), source.Triangles);
        var query = new Query(body); var frame = new FollowSurface { Input = body, Bvh = query.Bvh, Query = query, Final = body.Positions.Select(p => p + new V3(0,0,.005f)).ToArray() };
        var settings = new FollowSettings { Strength = 1, Range = .02f }; var shell = GlobalShellTests.Shell(source);
        var a = new float[source.Positions.Length]; var b = new float[a.Length]; a[0] = a[1] = 1; b[2] = b[3] = 1;
        var attachment = new FollowAttachment(a.Length);
        shell.Begin(source.Positions); shell.AddFields(null, null, null, 1, settings.Shell); shell.SetRigidGroups(new float[0][]);
        attachment.Project(shell, frame, settings, a);
        check(query.Count == 2 && attachment.QueriedVertices == 2, "sparse GPU-style query receives only positive-follow vertices");
        attachment.Project(shell, frame, settings, b);
        check(query.Count == 4, "shared attachment cache queries newly active vertices within one shell version");
        attachment.Project(shell, frame, settings, a);
        check(query.Count == 4 && attachment.QueriedVertices == 0, "covered subset reuses exact contact and frame results");
        var result = shell.Solve(.35f, 0, 0, 12, 0, .35f).ToArray();
        var separate = GlobalShellTests.Shell(source); separate.Begin(source.Positions); separate.AddFields(null, null, null, 1, settings.Shell); separate.SetRigidGroups(new float[0][]);
        foreach (var mask in new[] { a, b, a }) new FollowAttachment(a.Length).Project(separate, frame, settings, mask);
        separate.Solve(.35f, 0, 0, 12, 0, .35f);
        check(result.SequenceEqual(separate.Output), "shared and independent sparse attachment caches give identical mesh outputs");
        settings.Shell.Attachment = 0; query.Count = 0;
        shell.Begin(source.Positions); shell.AddFields(null, null, null, 1, settings.Shell); attachment.Project(shell, frame, settings, a); shell.Solve(.35f,0,0,6,0,.35f);
        check(query.Count == 0 && shell.Output.SequenceEqual(shell.Input), "zero attachment stiffness performs no query and preserves exact input");
        settings.Shell.Attachment = 16; settings.Shell.Strain = settings.Shell.Bending = settings.Shell.Rigid = settings.Shell.Thickness = settings.Shell.Volume = 0;
        var goals = source.Positions.Select(p => p + new V3(.003f,.002f,.004f)).ToArray();
        GlobalShellTests.Solve(shell, source, goals, settings: settings.Shell);
        check(shell.Quality.FlippedTriangles == 0 && shell.Output.Select((p,i) => (p-goals[i]).Length).Max() < 2e-6f && shell.Quality.QualityMilliseconds >= 0 && shell.Quality.ProjectedTriangles == 0 && shell.Quality.ProjectedHinges == 0, "zero material projection paths remain legal and correctly attached");
    }
    static BindingRecord Binding(string id, string mesh) => new BindingRecord { Id = id, Source = new MeshLocator { Owner = "self", Path = mesh }, Name = id };
    static void Materials(Action<bool, string> check)
    {
        var state = new DocumentState(); var a = Binding("a","cloth"); a.SourceGroup = true;
        a.Variants.Add(new SourceVariant { Mesh = new MeshLocator { Owner = "self", Path = "ribbon" }, PressureId = "b-follow" });
        var b = Binding("b","cloth"); var c = Binding("c","ribbon"); var unrelated = Binding("d","other");
        state.Bindings.AddRange(new[] { c, unrelated, b, a });
        var target = new TargetRecord { Mesh = new MeshLocator { Owner = "self", Path = "body" } }; state.Targets.Add(target);
        foreach (var binding in state.Bindings) { binding.Owner = "self"; binding.TargetId = target.Id; }
        b.Follow.Strength = .2f; b.Follow.Shell.Attachment = 5; b.Follow.FollowId = "b-follow"; b.Follow.RigidityId = "b-rigid"; b.Follow.FixedId = "b-fixed";
        b.Follow.Preserve = .8f; c.Follow.Correction = .9f;
        foreach (string id in new[] { "b-follow", "b-rigid", "b-fixed" }) state.Fields.Add(new WeightField { Id = id, Signature = "cloth", Values = new[] { 1f,1f,1f }, Reference = new[] { V3.Zero,new V3(1,0,0),new V3(0,1,0) }, Triangles = new[] { 0,1,2 } });
        var materials = new FollowMaterials(state); var scope = materials.Scope(b,0);
        check(scope.Count == 4 && materials.Material(c,0) == a.Follow, "shared mesh and grouped members form one deterministic material component");
        var edits = new ParameterEdits(); edits.EditFollow(b,0,s => s.Preserve = .6f,false,scope);
        check(a.Follow.Preserve == .35f && b.Follow.Preserve == .8f, "shared material gesture keeps runtime unchanged until release");
        var changes = edits.Commit(state);
        check(changes.Count == 1 && scope.All(m => m.Settings.Preserve == .6f) && unrelated.Follow.Preserve == .35f, "one material command updates its full affected component only");
        check(b.Follow.Strength == .2f && b.Follow.Shell.Attachment == 5 && b.Follow.FollowId == "b-follow" && b.Follow.RigidityId == "b-rigid" && b.Follow.FixedId == "b-fixed", "shared material never copies contact stiffness or painted identities");
        changes[0].Apply(state,false);
        check(a.Follow.Preserve == .35f && b.Follow.Preserve == .8f && c.Follow.Correction == .9f, "atomic material undo restores each original material including old conflicts");
        changes[0].Apply(state,true);
        var portable = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(portable.Bindings.Find(v => v.Id == "b").Follow.Shell.Attachment == 5 && new FollowMaterials(portable).Scope(portable.Bindings.Find(v => v.Id == "b"),0).All(m => m.Settings.Preserve == .6f), "shared material and independent contact coefficients survive save reload");
        edits.EditFollow(b,0,s => s.Shell.Integration = ShellIntegration.OriginalVertices,true,scope); changes = edits.Commit(state);
        check(scope.All(m => m.Settings.Shell.Integration == ShellIntegration.OriginalVertices), "material A/B choice shares across old and new bindings");
        changes[0].Apply(state,false);
        check(scope.All(m => m.Settings.Shell.Integration == ShellIntegration.Area), "material A/B undo restores normalized integration");
        var effective = b.Follow.Copy(); FollowMaterials.Copy(a.Follow,effective); FollowMaterials.Contact(b.Follow,effective);
        check(FollowMaterials.Same(a.Follow,effective) && effective.Strength == .2f && effective.Shell.Attachment == 5, "effective canonical material preserves the binding's own attachment target provider");
        b.Follow.Preserve = .95f;
        materials.Unify();
        check(b.Follow.Preserve == a.Follow.Preserve && b.Follow.MaterialBeforeSharing.Preserve == .95f && b.Follow.SharedMaterial, "legacy material conflicts unify once while retaining a serializable original-material backup");
        var fresh = Binding("0-new","cloth"); fresh.Owner = "self"; fresh.TargetId = target.Id; fresh.Follow.Preserve = .01f; state.Bindings.Add(fresh);
        new FollowMaterials(state).Unify();
        check(fresh.Follow.Preserve == .6f && a.Follow.Preserve == .6f, "new binding inherits existing shared material instead of taking it over by ID order");
        state.Bindings.Remove(a);
        new FollowMaterials(state).Unify();
        check(b.Follow.Preserve == .6f && fresh.Follow.Preserve == .6f, "deleting the former canonical binding does not resurrect hidden old coefficients");
        portable = DocumentCodec.Decode(DocumentCodec.Encode(state));
        check(portable.Bindings.Find(v => v.Id == "b").Follow.MaterialBeforeSharing.Preserve == .95f && portable.Bindings.Find(v => v.Id == "b").Follow.SharedMaterial, "material migration backup survives shared schema roundtrip");
    }
    static void Density(Action<bool, string> check, string directory)
    {
        var csv = new List<string> { "level,mode,vertices,integrated_attachment,center_z,attachment_mean,bending_deg,minimum_area_ratio" };
        var input = GlobalShellTests.Grid(4,4); var centers = new double[2,4];
        int center = 12;
        for (int level = 0; level <= 3; level++)
        {
            var goals = input.Positions.Select(p => p + new V3(0,0,.012f*(float)Math.Exp(-(p.X*p.X+p.Y*p.Y)/.001))).ToArray();
            for (int mode = 0; mode < 2; mode++)
            {
                var shell = GlobalShellTests.Shell(input);
                GlobalShellTests.Solve(shell,input,goals,settings:new ShellSettings { Integration = (ShellIntegration)mode, LinearIterations = 128 },iterations:24);
                centers[mode,level] = shell.Output[center].Z;
                check(shell.Quality.FlippedTriangles == 0 && shell.Output.All(p => p.IsFinite), "density fixture remains inversion-free at level " + level + "/" + mode);
                if (mode == 0) check(Math.Abs(shell.IntegratedAttachmentWeight - 4096) < .002, "surface-integrated attachment is density independent at level " + level);
                else check(Math.Abs(shell.IntegratedAttachmentWeight - input.Positions.Length*16) < 1e-6, "A/B mode retains original per-vertex attachment convention");
                csv.Add(string.Join(",",new[] { level.ToString(),((ShellIntegration)mode).ToString(),input.Positions.Length.ToString(),shell.IntegratedAttachmentWeight.ToString("R",CultureInfo.InvariantCulture),shell.Output[center].Z.ToString("R",CultureInfo.InvariantCulture),shell.Quality.AttachmentMean.ToString("R",CultureInfo.InvariantCulture),(shell.Quality.MeanBendingError*180/Math.PI).ToString("R",CultureInfo.InvariantCulture),shell.Quality.MinimumSignedAreaRatio.ToString("R",CultureInfo.InvariantCulture) }));
            }
            if (level < 3) { var plan = Subdivision.Build(input,Enumerable.Range(0,input.Triangles.Length/3).ToArray()); input = new Surface(plan.Expand(input.Positions),plan.Triangles); }
        }
        double oldSpread = Enumerable.Range(0,4).Max(i => centers[1,i])-Enumerable.Range(0,4).Min(i => centers[1,i]);
        double newSpread = Enumerable.Range(0,4).Max(i => centers[0,i])-Enumerable.Range(0,4).Min(i => centers[0,i]);
        Console.WriteLine("DENSITY center spread old=" + oldSpread.ToString("R",CultureInfo.InvariantCulture) + " area=" + newSpread.ToString("R",CultureInfo.InvariantCulture));
        check(newSpread < oldSpread, "area weighting reduces subdivision-dependent attachment/curvature tradeoff in the bump fixture");
        if (directory != null) { Directory.CreateDirectory(directory); File.WriteAllLines(Path.Combine(directory,"density.csv"),csv.ToArray()); }
    }
}
