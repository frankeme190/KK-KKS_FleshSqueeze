using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed class ShellGeometryException : InvalidOperationException
    {
        public ShellGeometryException(string message) : base(message) { }
    }
    public sealed class ShellQuality
    {
        public int FlippedTriangles, RejectedSteps, BadFace = -1, LinearIterations, SystemUpdates;
        public int ProjectedTriangles, ProjectedHinges;
        public float MinimumSignedAreaRatio = 1, MinimumArea, MaximumAspect;
        public float MinimumSingular = 1, MaximumSingular = 1, MaximumShear, MaximumAngleError;
        public float MeanBendingError, MaximumBendingError, AttachmentMean, AttachmentP95, AttachmentMax, RigidError;
        public double AssemblyMilliseconds, LinearResidual, LocalMilliseconds, GlobalMilliseconds, SystemMilliseconds, SafetyMilliseconds, QualityMilliseconds, AttachmentMilliseconds, WritebackMilliseconds, TotalMilliseconds;
        public bool Stalled, Cached;
    }

    public sealed class ShellTiming
    {
        readonly double[] samples = new double[128], sorted = new double[128];
        int cursor, count;
        bool dirty;
        public void Record(double value) { samples[cursor] = value; cursor = (cursor + 1) % samples.Length; count = Math.Min(count + 1, samples.Length); dirty = true; }
        public void Writeback(double value) { if (count > 0) { samples[(cursor + samples.Length - 1) % samples.Length] += value; dirty = true; } }
        public double Percentile(double value)
        {
            if (count == 0) return 0;
            if (dirty) { Array.Copy(samples, sorted, count); Array.Sort(sorted, 0, count); dirty = false; }
            return sorted[Math.Max(0, Math.Min(count - 1, (int)Math.Ceiling(value * count) - 1))];
        }
    }

    // A quasi-static local/global optimizer on actual welded logical triangles.
    // Local projections only fill targets. Only the guarded global step publishes X.
    public sealed partial class GlobalShell
    {
        public readonly int[][] Members;
        public readonly int[] Logical, Triangles;
        public readonly V3[] Input, Output;
        public readonly float[] Follow, Rigidity, Fixed;
        public readonly FollowMetrics Metrics = new FollowMetrics();
        public readonly ShellQuality Quality = new ShellQuality();
        public readonly ShellTiming Timing = new ShellTiming();
        public int Version { get; private set; }
        public int MaxWorkers = 1;
        public string Warning;

        struct Triangle
        {
            public int A, B, C;
            public double U0, U1, U2, V0, V1, V2, Area;
            public V3 RestU, RestV;
            public double Weight;
            public float Low, High;
        }
        struct Hinge
        {
            public int A, B, C, D;
            public double Angle, Cosine, Sine, Weight, Measure;
        }
        struct Pair
        {
            public int I, A, B, C;
            public V3 Bary;
            public double Length, Weight;
        }
        struct Edge
        {
            public int A, B, C, Face, OtherC, Count, Direction;
        }
        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)] public float Value;
            [FieldOffset(0)] public uint Bits;
        }
        readonly Triangle[] faces;
        readonly Hinge[] hinges;
        readonly Pair[] pairs;
        readonly int[][] components, closedFaces, closedVertices;
        readonly int[] faceSlots, hingeSlots, pairSlots;
        readonly ShellLinearSystem system;
        readonly V3[] goals, accumulated, candidate, changes, faceTargets, hingeTargets, pairTargets;
        readonly double[] masses, positionWeights;
        readonly float[] vertexMeasures;
        int activeTriangles, activeHinges;
        float[] attachmentErrors;
        readonly List<int> contactVertices;
        readonly List<V3> contactTargets;
        readonly ShellVector[] beforeStep, trialDelta;
        readonly RigidFit fit = new RigidFit();
        readonly Action<int> triangleJob, hingeJob, guardJob, rightJob, validJob, faceQualityJob, hingeQualityJob;
        bool validatePath;
        struct FaceQuality { public float Area, Aspect, Low, High, Shear, Angle, Stretch; }
        readonly FaceQuality[] faceQualities;
        readonly float[] hingeErrors;
        readonly double[] restAngles, restLengths;
        readonly double[] pathA, pathB, pathC, pathRoots;
        readonly int[][] vertexFaces, vertexHinges, vertexPairs;
        struct GroupLink { public int Group, Member; }
        GroupLink[][] vertexGroups;
        V3[] validating;
        readonly bool[] invalidFaces;
        readonly Stopwatch watch = new Stopwatch();
        int[][] rigidGroups = new int[0][], solverGroups = new int[0][];
        V3[][] groupTargets = new V3[0][];
        double[] groupWeights = new double[0];
        ulong groupKey = ulong.MaxValue, systemKey;
        ulong completedIntent;
        ulong contactIntent;
        float completedMinimumAreaRatio = 1;
        string completedWarning;
        bool systemReady, moving, sameInput, solved, restReady;
        double limit, preserve, correction, thickness, volume, maximumDemand;
        readonly ShellSettings settings = new ShellSettings();

        public GlobalShell(Surface reference, WeldMap weld, int thicknessSamples, float thicknessRange)
        {
            var members = new List<int[]>();
            foreach (var group in weld.Members) if (group.Length > 0) members.Add(group);
            members.Sort((a, b) => a[0].CompareTo(b[0])); Members = members.ToArray();
            Logical = new int[reference.Positions.Length];
            for (int i = 0; i < Members.Length; i++) for (int j = 0; j < Members[i].Length; j++) Logical[Members[i][j]] = i;
            Triangles = new int[reference.Triangles.Length];
            for (int i = 0; i < Triangles.Length; i++) Triangles[i] = Logical[reference.Triangles[i]];
            int n = Members.Length;
            Input = new V3[n]; Output = new V3[n]; Follow = new float[n]; Rigidity = new float[n]; Fixed = new float[n];
            ReadInput(reference.Positions);
            faces = new Triangle[Triangles.Length / 3];
            var edges = new Dictionary<long, Edge>(); var parents = new int[n];
            for (int i = 0; i < n; i++) parents[i] = i;
            for (int f = 0; f < faces.Length; f++)
            {
                int k = f * 3, a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                faces[f] = new Triangle { A = a, B = b, C = c };
                Join(parents, a, b); Join(parents, b, c);
                for (int j = 0; j < 3; j++)
                {
                    int x = Triangles[k + j], y = Triangles[k + (j + 1) % 3], z = Triangles[k + (j + 2) % 3];
                    long key = EdgeKey(x, y); Edge e;
                    if (!edges.TryGetValue(key, out e)) e = new Edge { A = x, B = y, C = z, Face = f };
                    else e.OtherC = z;
                    e.Count++; e.Direction += x < y ? 1 : -1; edges[key] = e;
                }
            }
            var componentLists = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                int root = Root(parents, i); List<int> ids;
                if (!componentLists.TryGetValue(root, out ids)) componentLists.Add(root, ids = new List<int>());
                ids.Add(i);
            }
            var componentRoots = new List<int>(componentLists.Keys); componentRoots.Sort();
            components = new int[componentRoots.Count][];
            var closed = new List<int[]>(); var closedIds = new List<int[]>();
            for (int j = 0; j < componentRoots.Count; j++)
            {
                int root = componentRoots[j]; components[j] = componentLists[root].ToArray();
                bool eligible = true; int edgeCount = 0;
                foreach (var e in edges.Values)
                    if (Root(parents, e.A) == root) { edgeCount++; if (e.Count != 2 || e.Direction != 0) eligible = false; }
                if (!eligible || edgeCount == 0) continue;
                var indices = new List<int>();
                for (int f = 0; f < faces.Length; f++)
                    if (Root(parents, faces[f].A) == root) { indices.Add(faces[f].A); indices.Add(faces[f].B); indices.Add(faces[f].C); }
                var array = indices.ToArray();
                if (Math.Abs(SignedVolume(Input, array, components[j])) < 1e-20) continue;
                closed.Add(array); closedIds.Add(components[j]);
            }
            closedFaces = closed.ToArray(); closedVertices = closedIds.ToArray();
            var hingeList = new List<Hinge>(); var hingeIds = new List<int>();
            // Dictionary insertion order is irrelevant to results; sort edge identities.
            var edgeKeys = new List<long>(edges.Keys); edgeKeys.Sort();
            foreach (long key in edgeKeys)
            {
                var e = edges[key];
                if (e.Count != 2 || e.Direction != 0 || e.C == e.OtherC) continue;
                hingeList.Add(new Hinge { A = e.A, B = e.B, C = e.C, D = e.OtherC });
                hingeIds.Add(e.A); hingeIds.Add(e.B); hingeIds.Add(e.C); hingeIds.Add(e.OtherC);
            }
            hinges = hingeList.ToArray();
            var pairList = new List<Pair>(); var pairIds = new List<int>();
            if (thicknessRange > 0 && n > 0)
            {
                var surface = new Surface((V3[])Input.Clone(), Triangles); var bvh = new Bvh(surface);
                float epsilon = Math.Max(surface.Diagonal * 1e-6f, 1e-7f);
                int step = Math.Max(1, n / Math.Max(16, thicknessSamples));
                for (int i = 0; i < n; i += step)
                {
                    var normal = surface.Normals[i]; if (normal.LengthSquared < .5f) continue;
                    var hit = bvh.Ray(Input[i] - normal * epsilon, -normal, true);
                    if (!hit.Valid || hit.DistanceSquared <= epsilon * epsilon || hit.DistanceSquared > thicknessRange * thicknessRange) continue;
                    int k = hit.Face * 3, a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                    if (i == a || i == b || i == c || Root(parents, i) != Root(parents, a)) continue;
                    var other = (surface.Normals[a] * hit.Barycentric.X + surface.Normals[b] * hit.Barycentric.Y + surface.Normals[c] * hit.Barycentric.Z).Normalized;
                    if (V3.Dot(normal, other) > -.35f) continue;
                    pairList.Add(new Pair { I = i, A = a, B = b, C = c, Bary = hit.Barycentric });
                    pairIds.Add(i); pairIds.Add(a); pairIds.Add(b); pairIds.Add(c);
                }
            }
            pairs = pairList.ToArray();
            system = new ShellLinearSystem(n, Triangles, hingeIds.ToArray(), pairIds.ToArray());
            faceSlots = system.Slots(Triangles, 3); hingeSlots = system.Slots(hingeIds.ToArray(), 4); pairSlots = system.Slots(pairIds.ToArray(), 4);
            goals = new V3[n]; accumulated = new V3[n]; candidate = new V3[n]; changes = new V3[n];
            masses = new double[n]; positionWeights = new double[n]; attachmentErrors = new float[n];
            vertexMeasures = new float[n];
            contactVertices = new List<int>(n); contactTargets = new List<V3>(n);
            faceTargets = new V3[faces.Length * 2]; hingeTargets = new V3[hinges.Length * 4]; pairTargets = new V3[pairs.Length];
            beforeStep = new ShellVector[n]; trialDelta = new ShellVector[n];
            triangleJob = ProjectTriangle; hingeJob = ProjectHinge; guardJob = GuardTriangle; rightJob = GatherRight; validJob = ValidateTriangle; faceQualityJob = MeasureFace; hingeQualityJob = MeasureHinge;
            faceQualities = new FaceQuality[faces.Length]; hingeErrors = new float[hinges.Length]; restAngles = new double[faces.Length * 3]; restLengths = new double[faces.Length * 3];
            pathA = new double[faces.Length]; pathB = new double[faces.Length]; pathC = new double[faces.Length]; pathRoots = new double[faces.Length];
            vertexFaces = Incident(n, Triangles); vertexHinges = Incident(n, hingeIds.ToArray()); vertexPairs = Incident(n, pairIds.ToArray());
            invalidFaces = new bool[faces.Length];
            Metrics.ThicknessPairs = pairs.Length; Metrics.Closed = closedFaces.Length > 0;
        }
        static int[][] Incident(int count, int[] indices)
        {
            var lists = new List<int>[count]; for (int i = 0; i < count; i++) lists[i] = new List<int>();
            for (int k = 0; k < indices.Length; k++) lists[indices[k]].Add(k);
            var result = new int[count][]; for (int i = 0; i < count; i++) result[i] = lists[i].ToArray();
            return result;
        }
        static long EdgeKey(int a, int b) => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
        static int Root(int[] parents, int i) { while (parents[i] != i) { parents[i] = parents[parents[i]]; i = parents[i]; } return i; }
        static void Join(int[] parents, int a, int b) { a = Root(parents, a); b = Root(parents, b); if (a != b) parents[Math.Max(a, b)] = Math.Min(a, b); }
        static ulong Hash(ulong hash, uint value) => (hash ^ value) * 1099511628211UL;
        static ulong Hash(ulong hash, float value) => Hash(hash, new FloatBits { Value = value }.Bits);
        static V3 Center(V3[] values, int[] indices)
        {
            var sum = new ShellVector(); for (int i = 0; i < indices.Length; i++) sum += new ShellVector(values[indices[i]]);
            return (sum * (1.0 / indices.Length)).Float();
        }
        static double SignedVolume(V3[] points, int[] indices, int[] vertices)
        {
            var origin = Center(points, vertices); double sum = 0;
            for (int k = 0; k < indices.Length; k += 3) sum += ShellMath.Dot(points[indices[k]] - origin, V3.Cross(points[indices[k + 1]] - origin, points[indices[k + 2]] - origin)) / 6;
            return sum;
        }
        void ReadInput(V3[] input)
        {
            sameInput = solved;
            for (int i = 0; i < Members.Length; i++)
            {
                var sum = new ShellVector(); for (int j = 0; j < Members[i].Length; j++) sum += new ShellVector(input[Members[i][j]]);
                var next = (sum * (1.0 / Members[i].Length)).Float();
                sameInput &= next.X == Input[i].X && next.Y == Input[i].Y && next.Z == Input[i].Z; Input[i] = next;
            }
        }
        public float Average(float[] values, int logical, float fallback)
        {
            if (values == null) return fallback;
            double sum = 0; var ids = Members[logical]; for (int i = 0; i < ids.Length; i++) sum += values[ids[i]];
            return (float)(sum / ids.Length);
        }
        public void Begin(V3[] input)
        {
            Version++; ReadInput(input); moving = false; maximumDemand = 0; Warning = null;
            Array.Clear(Follow, 0, Follow.Length); Array.Clear(Rigidity, 0, Rigidity.Length); Array.Clear(Fixed, 0, Fixed.Length);
            Array.Clear(masses, 0, masses.Length); Array.Clear(accumulated, 0, accumulated.Length);
            contactVertices.Clear(); contactTargets.Clear(); contactIntent = 1469598103934665603UL;
            if (!sameInput) Array.Copy(Input, Output, Input.Length);
            Quality.BadFace = -1; Quality.RejectedSteps = Quality.FlippedTriangles = Quality.LinearIterations = 0;
            Quality.ProjectedTriangles = Quality.ProjectedHinges = 0;
            Quality.Stalled = Quality.Cached = false; Quality.MinimumSignedAreaRatio = 1;
            Quality.AssemblyMilliseconds = Quality.LocalMilliseconds = Quality.GlobalMilliseconds = Quality.SystemMilliseconds = Quality.SafetyMilliseconds = Quality.QualityMilliseconds = Quality.WritebackMilliseconds = Quality.AttachmentMilliseconds = 0;
            settings.SoftMin = .01f; settings.SoftMax = 4; settings.HardMin = .01f; settings.HardMax = 4;
            settings.Attachment = settings.Strain = settings.Bending = settings.Rigid = settings.Thickness = settings.Volume = 0;
            settings.AreaFloor = .0001f; settings.LinearIterations = 4; settings.Tolerance = .01f;
            settings.Integration = ShellIntegration.Area;
        }
        public void AddFields(float[] follow, float[] rigidity, float[] fixedValues, float strength, ShellSettings s)
        {
            for (int i = 0; i < Input.Length; i++)
            {
                Follow[i] = Math.Max(Follow[i], Average(follow, i, 1) * strength);
                Rigidity[i] = Math.Max(Rigidity[i], Average(rigidity, i, 0)); Fixed[i] = Math.Max(Fixed[i], Average(fixedValues, i, 0));
            }
            settings.SoftMin = Math.Max(settings.SoftMin, s.SoftMin); settings.SoftMax = Math.Min(settings.SoftMax, s.SoftMax);
            settings.HardMin = Math.Max(settings.HardMin, s.HardMin); settings.HardMax = Math.Min(settings.HardMax, s.HardMax);
            settings.Attachment = Math.Max(settings.Attachment, s.Attachment); settings.Strain = Math.Max(settings.Strain, s.Strain);
            settings.Bending = Math.Max(settings.Bending, s.Bending); settings.Rigid = Math.Max(settings.Rigid, s.Rigid);
            settings.Thickness = Math.Max(settings.Thickness, s.Thickness); settings.Volume = Math.Max(settings.Volume, s.Volume);
            settings.AreaFloor = Math.Max(settings.AreaFloor, s.AreaFloor); settings.LinearIterations = Math.Max(settings.LinearIterations, s.LinearIterations); settings.Tolerance = Math.Min(settings.Tolerance, s.Tolerance);
            settings.Integration = s.Integration;
        }
        public void AddContact(int index, V3 target, Rotation rotation, float weight, float stiffness = -1)
        {
            weight *= stiffness < 0 ? settings.Attachment : stiffness;
            if (weight <= 0) return;
            if (!target.IsFinite || !Numbers.Finite(weight)) throw new ShellGeometryException("Non-finite shell attachment target");
            accumulated[index] += target * weight; masses[index] += weight;
            maximumDemand = Math.Max(maximumDemand, (target - Input[index]).Length);
            contactVertices.Add(index); contactTargets.Add(target);
            contactIntent = Hash(contactIntent, (uint)index); contactIntent = Hash(contactIntent, weight);
            contactIntent = Hash(contactIntent, target.X); contactIntent = Hash(contactIntent, target.Y); contactIntent = Hash(contactIntent, target.Z);
            moving |= (target - Input[index]).LengthSquared > 1e-20f;
        }
        public void SetRigidGroups(IList<float[]> masks)
        {
            ulong key = 1469598103934665603UL;
            for (int i = 0; i < Input.Length; i++) key = Hash(key, Rigidity[i] >= .99f ? 1U : 0U);
            key = Hash(key, (uint)masks.Count);
            for (int m = 0; m < masks.Count; m++) for (int i = 0; i < Input.Length; i++) key = Hash(key, Average(masks[m], i, 0) >= .999f ? 1U : 0U);
            if (key == groupKey) return;
            var parents = new int[Input.Length]; var included = new bool[Input.Length];
            for (int i = 0; i < parents.Length; i++) { parents[i] = i; included[i] = Rigidity[i] >= .99f; }
            for (int k = 0; k < Triangles.Length; k += 3)
                for (int j = 0; j < 3; j++) { int a = Triangles[k + j], b = Triangles[k + (j + 1) % 3]; if (included[a] && included[b]) Join(parents, a, b); }
            for (int m = 0; m < masks.Count; m++)
            {
                int first = -1;
                for (int i = 0; i < Input.Length; i++) if (Average(masks[m], i, 0) >= .999f) { included[i] = true; if (first < 0) first = i; else Join(parents, first, i); }
            }
            var lists = new Dictionary<int, List<int>>();
            for (int i = 0; i < parents.Length; i++)
                if (included[i]) { int root = Root(parents, i); List<int> ids; if (!lists.TryGetValue(root, out ids)) lists.Add(root, ids = new List<int>()); ids.Add(i); }
            var keys = new List<int>(lists.Keys); keys.Sort(); var groups = new List<int[]>();
            foreach (int root in keys) if (lists[root].Count > 1) groups.Add(lists[root].ToArray());
            rigidGroups = groups.ToArray(); solverGroups = new int[rigidGroups.Length + closedVertices.Length][];
            groupTargets = new V3[solverGroups.Length][]; groupWeights = new double[solverGroups.Length];
            for (int i = 0; i < solverGroups.Length; i++)
            {
                solverGroups[i] = i < rigidGroups.Length ? rigidGroups[i] : closedVertices[i - rigidGroups.Length];
                groupTargets[i] = new V3[solverGroups[i].Length];
            }
            system.Groups = solverGroups; system.GroupWeights = groupWeights; system.GroupCentered = new bool[solverGroups.Length];
            var links = new List<GroupLink>[Input.Length]; for (int i = 0; i < links.Length; i++) links[i] = new List<GroupLink>();
            for (int g = 0; g < solverGroups.Length; g++) for (int j = 0; j < solverGroups[g].Length; j++) links[solverGroups[g][j]].Add(new GroupLink { Group = g, Member = j });
            vertexGroups = new GroupLink[Input.Length][]; for (int i = 0; i < links.Length; i++) vertexGroups[i] = links[i].ToArray();
            groupKey = key; systemReady = false;
        }
        public int[] RigidVertices(bool pinnedOnly)
        {
            var ids = new List<int>();
            foreach (var group in rigidGroups)
            {
                bool pinned = false; foreach (int v in group) pinned |= Fixed[v] >= .999999f;
                if (pinnedOnly && !pinned) continue;
                foreach (int v in group) ids.AddRange(Members[v]);
            }
            return ids.ToArray();
        }
    }
}
