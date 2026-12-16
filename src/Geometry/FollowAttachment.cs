using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public interface IFollowQuery
    {
        void Nearest(V3[] points, float range, SurfaceHit[] hits);
    }

    // A frozen body frame. Local storage transforms only the triangles actually contacted.
    public sealed class FollowSurface
    {
        public Surface Input;
        public Bvh Bvh;
        public V3[] Final, Delta;
        public IFollowQuery Query;
        public bool Local;
        public V3 X, Y, Z, Offset, NX, NY, NZ;
        public int[] SeamGroups;
        int[] componentTopology, componentSeams, faceComponents;

        public int Component(int face)
        {
            if (componentTopology != Input.Triangles || componentSeams != SeamGroups)
            {
                var parents = new int[Input.Positions.Length];
                for (int i = 0; i < parents.Length; i++)
                    parents[i] = i;
                for (int i = 0; i < Input.Triangles.Length; i += 3)
                {
                    Join(parents, Input.Triangles[i], Input.Triangles[i + 1]);
                    Join(parents, Input.Triangles[i], Input.Triangles[i + 2]);
                }
                if (SeamGroups != null && SeamGroups.Length == parents.Length)
                {
                    var first = new Dictionary<int, int>();
                    for (int i = 0; i < parents.Length; i++)
                    {
                        int other;
                        if (first.TryGetValue(SeamGroups[i], out other))
                            Join(parents, i, other);
                        else
                            first.Add(SeamGroups[i], i);
                    }
                }
                faceComponents = new int[Input.Triangles.Length / 3];
                for (int i = 0; i < faceComponents.Length; i++)
                    faceComponents[i] = Root(parents, Input.Triangles[i * 3]);
                componentTopology = Input.Triangles;
                componentSeams = SeamGroups;
            }
            return face >= 0 && face < faceComponents.Length ? faceComponents[face] : -1;
        }

        static int Root(int[] parents, int i)
        {
            while (parents[i] != i)
            {
                parents[i] = parents[parents[i]];
                i = parents[i];
            }
            return i;
        }

        static void Join(int[] parents, int a, int b)
        {
            a = Root(parents, a);
            b = Root(parents, b);
            if (a != b)
                parents[Math.Max(a, b)] = Math.Min(a, b);
        }
        public V3 Point(V3 p)
        {
            return Local ? new V3(V3.Dot(X, p), V3.Dot(Y, p), V3.Dot(Z, p)) + Offset : p;
        }

        public V3 Before(int i)
        {
            return Point(Input.Positions[i]);
        }

        public V3 After(int i)
        {
            return Point(Delta == null ? Final[i] : Input.Positions[i] + Delta[i]);
        }

        public V3 Normal(SurfaceHit hit)
        {
            int k = hit.Face * 3;
            var b = hit.Barycentric;
            return (VertexNormal(Input.Triangles[k]) * b.X + VertexNormal(Input.Triangles[k + 1]) * b.Y + VertexNormal(Input.Triangles[k + 2]) * b.Z).Normalized;
        }

        V3 VertexNormal(int i)
        {
            var n = Input.Normals[i];
            return Local ? new V3(V3.Dot(NX, n), V3.Dot(NY, n), V3.Dot(NZ, n)).Normalized : n;
        }
    }

    public sealed class FollowAttachment
    {
        int[] seeds;
        SurfaceHit[] hits;
        float[] weights;
        V3[] desired, points;
        Rotation[] rotations;
        bool[] deformed;
        int[] sampleFrames;
        bool[] covered;
        V3[] queryPoints = new V3[0];
        SurfaceHit[] queryHits = new SurfaceHit[0];
        int[] queryIndices = new int[0];
        bool sparseQueries;
        public int QueriedVertices { get; private set; }
        public int ComputedFrames { get; private set; }
        TriangleFrame[] frames = new TriangleFrame[0];
        readonly Dictionary<int, int> faceFrames = new Dictionary<int, int>();
        readonly List<int> faces = new List<int>();
        struct TriangleFrame
        {
            public V3 A, B, C, FinalA, FinalB, FinalC;
            public Rotation Rotation;
            public bool Moved;
        }

        readonly RigidFit[] fits = Enumerable.Range(0, 16).Select(i => new RigidFit()).ToArray();
        readonly FleshSqueeze.Core.WorkOptions parallel = new FleshSqueeze.Core.WorkOptions();
        int version = -1;
        readonly FollowSurface legacy = new FollowSurface();
        FollowSurface priorBody;
        object priorSource;
        float priorRange;
        bool priorStable;
        int retainedContacts, rejectedContacts;
        public int RetainedContacts => retainedContacts;
        public int RejectedContacts => rejectedContacts;
        public int MaxWorkers = 1;
        public FollowAttachment(int nodes)
        {
            Resize(nodes);
        }

        void Resize(int nodes)
        {
            seeds = new int[nodes];
            hits = new SurfaceHit[nodes];
            weights = new float[nodes];
            desired = new V3[nodes];
            rotations = new Rotation[nodes];
            deformed = new bool[nodes];
            points = new V3[nodes];
            sampleFrames = new int[nodes];
            covered = new bool[nodes];
            for (int i = 0; i < nodes; i++)
                seeds[i] = -1;
        }

        public void Project(FollowGraph graph, Surface body, Bvh bvh, V3[] finalBody, FollowSettings settings, float[] follow)
        {
            legacy.Input = body;
            legacy.Bvh = bvh;
            legacy.Final = finalBody;
            legacy.SeamGroups = body.SeamGroups;
            Project(graph, legacy, settings, follow);
        }

        public void Project(FollowGraph graph, FollowSurface body, FollowSettings settings, float[] follow)
        {
            int coarseCount = graph.Nodes.Length;
            int detailCount = coarseCount < graph.Input.Length ? graph.Input.Length : 0;
            int count = coarseCount + detailCount;
            if (hits.Length != count)
            {
                Resize(count);
                priorSource = null;
            }

            bool active = false;
            for (int i = 0; i < coarseCount; i++)
            {
                weights[i] = 0;
                foreach (int v in graph.Nodes[i])
                    weights[i] += graph.Average(follow, v, 1);
                weights[i] = weights[i] / graph.Nodes[i].Length * settings.Strength;
                active |= weights[i] > 0;
            }

            for (int i = 0; i < detailCount; i++)
            {
                weights[coarseCount + i] = graph.Average(follow, i, 1) * settings.Strength;
                active |= weights[coarseCount + i] > 0;
            }

            if (!active)
                return;
            if (Refresh(graph, graph.Version, body, settings))
            {
                Array.Copy(graph.Centers, points, coarseCount);
                if (detailCount > 0) Array.Copy(graph.Input, 0, points, coarseCount, detailCount);
                Calculate(body, settings, count);
                Complete(graph, graph.Version, body, settings);
            }

            float minimumGap = float.PositiveInfinity;
            if (settings.SetGap)
                for (int i = 0; i < hits.Length; i++)
                    if (weights[i] > 0 && hits[i].Valid)
                        minimumGap = Math.Min(minimumGap, V3.Dot(points[i] - hits[i].Position, body.Normal(hits[i])));
            for (int i = 0; i < hits.Length; i++)
            {
                if (weights[i] <= 0 || !hits[i].Valid)
                    continue;
                var goal = desired[i];
                // A shared offset keeps folds; it does not flatten vertices onto the body.
                if (deformed[i] && settings.SetGap && minimumGap != float.PositiveInfinity)
                    goal += rotations[i].Apply(body.Normal(hits[i])) * (settings.Gap - minimumGap);
                if (i < coarseCount)
                    graph.AddContact(i, goal, rotations[i], weights[i]);
                else
                    graph.AddDetailContact(i - coarseCount, goal, rotations[i], weights[i]);
            }
        }

        // Targets for the shell path: no deformation graph or output write is involved.
        public void Project(GlobalShell shell, FollowSurface body, FollowSettings settings, float[] follow)
        {
            QueriedVertices = ComputedFrames = 0;
            int count = shell.Input.Length;
            if (hits.Length != count) { Resize(count); priorSource = null; }
            bool active = false;
            for (int i = 0; i < count; i++) { weights[i] = shell.Average(follow, i, 1) * settings.Strength; active |= weights[i] > 0; }
            if (!active || settings.Shell.Attachment == 0) return;
            bool update = Refresh(shell, shell.Version, body, settings);
            if (update) Array.Clear(covered, 0, covered.Length);
            for (int i = 0; !update && i < count; i++) update |= weights[i] > 0 && !covered[i];
            if (update)
            {
                Array.Copy(shell.Input, points, count);
                Calculate(body, settings, count, true);
                Complete(shell, shell.Version, body, settings);
            }
            float minimumGap = float.PositiveInfinity;
            if (settings.SetGap)
                for (int i = 0; i < count; i++)
                    if (weights[i] > 0 && hits[i].Valid) minimumGap = Math.Min(minimumGap, V3.Dot(points[i] - hits[i].Position, body.Normal(hits[i])));
            for (int i = 0; i < count; i++)
            {
                if (weights[i] <= 0 || !hits[i].Valid) continue;
                var goal = desired[i];
                if (deformed[i] && settings.SetGap && minimumGap != float.PositiveInfinity)
                    goal += rotations[i].Apply(body.Normal(hits[i])) * (settings.Gap - minimumGap);
                shell.AddContact(i, goal, rotations[i], weights[i], settings.Shell.Attachment);
            }
        }
        bool Refresh(object source, int frame, FollowSurface body, FollowSettings settings)
        {
            bool update = version != frame || priorSource != source || priorBody != body || priorRange != settings.Range || priorStable != settings.StableContact;
            if (update)
            {
                if (priorBody != body || priorSource != source || priorStable != settings.StableContact) ResetCorrespondence();
                retainedContacts = rejectedContacts = 0;
            }
            return update;
        }
        void Complete(object source, int frame, FollowSurface body, FollowSettings settings)
        {
            version = frame; priorSource = source; priorBody = body; priorRange = settings.Range; priorStable = settings.StableContact;
        }
        void Calculate(FollowSurface body, FollowSettings settings, int count, bool sparse = false)
        {
        sparseQueries = sparse;
        int activeCount = count;
        if (sparse)
        {
            activeCount = 0;
            for (int i = 0; i < count; i++) if (weights[i] > 0) activeCount++;
        }
        QueriedVertices = activeCount;
        if (body.Query != null)
        {
            if (!sparse || activeCount == count) body.Query.Nearest(points, settings.Range, hits);
            else
            {
                if (queryPoints.Length != activeCount) { queryPoints = new V3[activeCount]; queryHits = new SurfaceHit[activeCount]; queryIndices = new int[activeCount]; }
                int j = 0;
                for (int i = 0; i < count; i++) if (weights[i] > 0) { queryPoints[j] = points[i]; queryIndices[j++] = i; }
                body.Query.Nearest(queryPoints, settings.Range, queryHits);
                for (int i = 0; i < activeCount; i++) hits[queryIndices[i]] = queryHits[i];
            }
        }
        int parts = Math.Min(Math.Min(16, Math.Max(1, MaxWorkers)), Math.Max(1, activeCount / 48));
        if (parts == 1)
            QueryHits(body, settings.Range, settings.StableContact, 0, count);
        else
        {
            parallel.MaxDegreeOfParallelism = parts;
            if (settings.StableContact)
                body.Component(0); // immutable component map is prepared before workers
            FleshSqueeze.Core.Work.For(0, parts, parallel, part => QueryHits(body, settings.Range, settings.StableContact, count * part / parts, count * (part + 1) / parts));
        }

        faceFrames.Clear();
        faces.Clear();
        for (int i = 0; i < count; i++)
        {
            sampleFrames[i] = -1;
            if (sparse && weights[i] <= 0) continue;
            covered[i] = true;
            if (!hits[i].Valid)
                continue;
            int index;
            if (!faceFrames.TryGetValue(hits[i].Face, out index))
            {
                index = faces.Count;
                faceFrames.Add(hits[i].Face, index);
                faces.Add(hits[i].Face);
            }

            sampleFrames[i] = index;
        }

        if (frames.Length < faces.Count)
            frames = new TriangleFrame[Math.Max(faces.Count, frames.Length * 2)];
        ComputedFrames = faces.Count;
        int frameParts = Math.Min(parts, Math.Max(1, faces.Count / 48));
        if (frameParts == 1)
            Frames(body, 0, faces.Count, fits[0]);
        else
        {
            parallel.MaxDegreeOfParallelism = frameParts;
            FleshSqueeze.Core.Work.For(0, frameParts, parallel, part => Frames(body, faces.Count * part / frameParts, faces.Count * (part + 1) / frameParts, fits[part]));
        }

        for (int i = 0; i < count; i++)
        {
            if (sampleFrames[i] < 0)
                continue;
            var frame = frames[sampleFrames[i]];
            var bary = hits[i].Barycentric;
            var before = frame.A * bary.X + frame.B * bary.Y + frame.C * bary.Z;
            var after = frame.FinalA * bary.X + frame.FinalB * bary.Y + frame.FinalC * bary.Z;
            rotations[i] = frame.Rotation;
            deformed[i] = frame.Moved;
            desired[i] = frame.Moved ? after + frame.Rotation.Apply(points[i] - before) : points[i];
        }
        }

        public void ResetCorrespondence()
        {
            for (int i = 0; i < seeds.Length; i++)
                seeds[i] = -1;
            Array.Clear(covered, 0, covered.Length);
            version = -1;
        }

        void QueryHits(FollowSurface body, float range, bool stable, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (sparseQueries && weights[i] <= 0) continue;
                // Seed only sets an upper bound. Current-frame exact search remains authoritative.
                var hit = body.Query == null ? body.Bvh.Nearest(points[i], range, seeds[i]) : hits[i];
                if (stable && seeds[i] >= 0 && seeds[i] * 3 + 2 < body.Input.Triangles.Length)
                {
                    int k = seeds[i] * 3;
                    var a = body.Before(body.Input.Triangles[k]);
                    var b = body.Before(body.Input.Triangles[k + 1]);
                    var c = body.Before(body.Input.Triangles[k + 2]);
                    if (V3.Cross(b - a, c - a).LengthSquared <= 1e-24f)
                    {
                        hits[i] = hit;
                        if (hit.Valid)
                            seeds[i] = hit.Face;
                        continue;
                    }
                    V3 bary;
                    var previous = TriangleMath.Closest(points[i], a, b, c, out bary);
                    float distance = (previous - points[i]).Length;
                    bool compatible = !hit.Valid || body.Component(hit.Face) == body.Component(seeds[i]);
                    float tolerance = Math.Min(range * .02f, Math.Min((a - b).Length, Math.Min((b - c).Length, (c - a).Length)) * .1f);
                    if (distance <= range && (!compatible || !hit.Valid || distance <= (float)Math.Sqrt(hit.DistanceSquared) + tolerance))
                    {
                        hit = new SurfaceHit { Face = seeds[i], Position = previous, Barycentric = bary, DistanceSquared = distance * distance };
                        System.Threading.Interlocked.Increment(ref retainedContacts);
                    }
                    else if (!compatible)
                    {
                        hit = new SurfaceHit { Face = -1 };
                        System.Threading.Interlocked.Increment(ref rejectedContacts);
                    }
                }
                hits[i] = hit;
                if (hit.Valid)
                    seeds[i] = hit.Face;
            }
        }

        // All source samples on one body triangle share the same deformation frame.
        // Build only contacted faces, then read the immutable frames for vertex transport.
        void Frames(FollowSurface body, int start, int end, RigidFit fit)
        {
            for (int i = start; i < end; i++)
            {
                int k = faces[i] * 3, a = body.Input.Triangles[k], b = body.Input.Triangles[k + 1], c = body.Input.Triangles[k + 2];
                var p = body.Before(a);
                var q = body.Before(b);
                var r = body.Before(c);
                var u0 = body.After(a);
                var u1 = body.After(b);
                var u2 = body.After(c);
                var rotation = Rotation.Identity;
                bool moved = (u0 - p).LengthSquared > 1e-24f || (u1 - q).LengthSquared > 1e-24f || (u2 - r).LengthSquared > 1e-24f;
                if (moved)
                {
                    var x = q - p;
                    var y = r - p;
                    var u = u1 - u0;
                    var v = u2 - u0;
                    var n = V3.Cross(x, y).Normalized;
                    var m = V3.Cross(u, v).Normalized;
                    if (n.LengthSquared > .5f && m.LengthSquared > .5f)
                    {
                        fit.Clear();
                        fit.Add(x, u);
                        fit.Add(y, v);
                        fit.Add(n, m, (x.LengthSquared + y.LengthSquared) * .5f);
                        rotation = fit.Solve();
                    }
                }

                frames[i] = new TriangleFrame
                {
                    A = p,
                    B = q,
                    C = r,
                    FinalA = u0,
                    FinalB = u1,
                    FinalC = u2,
                    Rotation = rotation,
                    Moved = moved
                };
            }
        }
    }
}
