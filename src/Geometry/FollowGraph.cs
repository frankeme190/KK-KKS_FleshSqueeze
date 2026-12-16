using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed class FollowMetrics
    {
        public int Nodes, Contacts, DetailContacts, RigidGroups, PinnedRigidGroups, ThicknessPairs;
        public bool Closed;
        public float ContactError, MaxStretch, ThicknessError, VolumeError;
        public int ConstraintIterations;
        public float ConstraintScore;
    }

    // Reduced, topology-connected deformation graph. Input is the current frame's independent
    // source geometry; neither graph iteration nor the next frame consumes last frame's output.
    public sealed class FollowGraph
    {
        public readonly int[][] Members, Nodes, Neighbors;
        public readonly int[] Logical, Triangles;
        public readonly V3[] Input, Output, Centers;
        public readonly float[] Follow, Rigidity, Fixed;
        public readonly FollowMetrics Metrics = new FollowMetrics();
        // Node solve, full-detail expansion, material constraints, validation/metrics.
        public readonly double[] SolveMilliseconds = new double[4];
        readonly int[][] nodeNeighbors, blendNodes;
        readonly float[][] blendWeights;
        readonly int[] nodeOf, parents, priorGroups, nextGroups;
        readonly bool[] marked;
        readonly V3[] goals, positions, next, accumulated, gradient;
        readonly Rotation[] desiredRotations, rotations, duals;
        readonly Rotation[] detailRotations;
        readonly V3[] detailGoals, detailNext;
        readonly V3[] detailAccumulated;
        readonly Rotation[] detailContactRotations;
        readonly float[] detailMasses;
        V3[] balancedBest;
        float[] energySoft, energyEdges, energyEdgeWeights, energyThickness;
        double[] energyVolume;
        double energyScale;
        readonly double[] energyContactParts = new double[16], energyAmplitudeParts = new double[16], energyEdgeParts = new double[16], energyThicknessParts = new double[16];
        readonly float[] masses, nodeRigidity, nodeFixed;
        readonly RigidFit fit = new RigidFit();
        readonly List<int[]> rigid = new List<int[]>();
        readonly List<ThicknessLink> thickness = new List<ThicknessLink>();
        readonly List<Edge> edges = new List<Edge>();
        readonly List<int[]> volumeFaces = new List<int[]>(), volumeVertices = new List<int[]>();
        bool moving;
        public int Version { get; private set; }

        public int[] RigidVertices(bool pinnedOnly)
        {
            var included = new bool[Input.Length];
            foreach (var group in rigid)
                if (!pinnedOnly || group.Any(i => Fixed[i] > .999f || Follow[i] <= 0))
                    foreach (int i in group)
                        included[i] = true;
            return Enumerable.Range(0, Logical.Length).Where(i => included[Logical[i]]).ToArray();
        }

        public int MaxWorkers = 1;
        readonly RigidFit[] workerFits = Enumerable.Range(0, 16).Select(i => new RigidFit()).ToArray();
        readonly FleshSqueeze.Core.WorkOptions parallel = new FleshSqueeze.Core.WorkOptions();
        readonly float[] stretch = new float[16];
        void Rows(int count, int grain, Action<int, int, int> block)
        {
            int parts = Math.Min(Math.Min(16, Math.Max(1, MaxWorkers)), Math.Max(1, count / grain));
            if (parts == 1)
            {
                block(0, count, 0);
                return;
            }

            parallel.MaxDegreeOfParallelism = parts;
            FleshSqueeze.Core.Work.For(0, parts, parallel, part => block(count * part / parts, count * (part + 1) / parts, part));
        }

        struct Edge
        {
            public int A, B;
        }

        struct ThicknessLink
        {
            public int I, A, B, C;
            public V3 Bary;
        }

        public FollowGraph(Surface reference, WeldMap weld, int nodeBudget, float thicknessRange)
        {
            Members = weld.Members.Where(a => a.Length > 0).OrderBy(a => a[0]).ToArray();
            Logical = new int[reference.Positions.Length];
            for (int i = 0; i < Members.Length; i++)
                foreach (int v in Members[i])
                    Logical[v] = i;
            Triangles = reference.Triangles.Select(i => Logical[i]).ToArray();
            Input = new V3[Members.Length];
            Output = new V3[Input.Length];
            Follow = new float[Input.Length];
            Rigidity = new float[Input.Length];
            Fixed = new float[Input.Length];
            gradient = new V3[Input.Length];
            detailRotations = new Rotation[Input.Length];
            detailGoals = new V3[Input.Length];
            detailNext = new V3[Input.Length];
            parents = new int[Input.Length];
            priorGroups = Enumerable.Repeat(-1, Input.Length).ToArray();
            nextGroups = new int[Input.Length];
            marked = new bool[Input.Length];
            ReadInput(reference.Positions);
            var logicalSurface = new Surface(Input, Triangles);
            Neighbors = logicalSurface.Neighbors;
            for (int i = 0; i < Input.Length; i++)
                foreach (int j in Neighbors[i])
                    if (j > i)
                        edges.Add(new Edge { A = i, B = j });
            var visited = new bool[Input.Length];
            var nodes = new List<int[]>();
            int size = Math.Max(1, (Input.Length + nodeBudget - 1) / nodeBudget);
            var queue = new Queue<int>();
            for (int i = 0; i < Input.Length; i++)
            {
                if (visited[i])
                    continue;
                var members = new List<int>();
                queue.Enqueue(i);
                visited[i] = true;
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    members.Add(v);
                    foreach (int neighbor in Neighbors[v])
                        if (!visited[neighbor] && members.Count + queue.Count < size)
                        {
                            visited[neighbor] = true;
                            queue.Enqueue(neighbor);
                        }
                }

                nodes.Add(members.ToArray());
            }

            Nodes = nodes.ToArray();
            int detailCount = Nodes.Length < Input.Length ? Input.Length : 0;
            detailAccumulated = new V3[detailCount];
            detailContactRotations = new Rotation[detailCount];
            detailMasses = new float[detailCount];
            Centers = new V3[Nodes.Length];
            nodeOf = new int[Input.Length];
            for (int i = 0; i < Nodes.Length; i++)
            {
                foreach (int v in Nodes[i])
                {
                    nodeOf[v] = i;
                    Centers[i] += Input[v];
                }

                Centers[i] /= Nodes[i].Length;
            }

            var links = Enumerable.Range(0, Nodes.Length).Select(i => new HashSet<int>()).ToArray();
            foreach (var edge in edges)
                if (nodeOf[edge.A] != nodeOf[edge.B])
                {
                    links[nodeOf[edge.A]].Add(nodeOf[edge.B]);
                    links[nodeOf[edge.B]].Add(nodeOf[edge.A]);
                }

            nodeNeighbors = links.Select(a => a.OrderBy(i => i).ToArray()).ToArray();
            blendNodes = new int[Input.Length][];
            blendWeights = new float[Input.Length][];
            for (int i = 0; i < Input.Length; i++)
            {
                int own = nodeOf[i];
                var candidates = new[]
                {
                    own
                }.Concat(nodeNeighbors[own]).OrderBy(j => (Input[i] - Centers[j]).LengthSquared).Take(4).ToArray();
                blendNodes[i] = candidates;
                var weights = candidates.Select(j => 1 / Math.Max((Input[i] - Centers[j]).LengthSquared, 1e-10f)).ToArray();
                float sum = weights.Sum();
                for (int k = 0; k < weights.Length; k++)
                    weights[k] /= sum;
                blendWeights[i] = weights;
            }

            positions = new V3[Nodes.Length];
            next = new V3[Nodes.Length];
            goals = new V3[Nodes.Length];
            accumulated = new V3[Nodes.Length];
            masses = new float[Nodes.Length];
            nodeRigidity = new float[Nodes.Length];
            nodeFixed = new float[Nodes.Length];
            rotations = new Rotation[Nodes.Length];
            desiredRotations = new Rotation[Nodes.Length];
            duals = new Rotation[Nodes.Length];
            Metrics.Nodes = Nodes.Length;
            BuildThickness(logicalSurface, thicknessRange);
            BuildVolumes();
            Metrics.Closed = volumeFaces.Count > 0;
            Metrics.ThicknessPairs = thickness.Count;
        }

        void BuildVolumes()
        {
            // A separate constraint for each closed component; open cloth and other shells cannot
            // compensate for the volume of a deformed solid elsewhere in the same renderer.
            for (int i = 0; i < parents.Length; i++)
                parents[i] = i;
            foreach (var edge in edges)
                Join(edge.A, edge.B);
            var components = new Dictionary<int, List<int>>();
            for (int k = 0; k < Triangles.Length; k += 3)
            {
                int a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                if (a == b || b == c || c == a)
                    continue;
                int root = Root(a);
                List<int> faces;
                if (!components.TryGetValue(root, out faces))
                    components[root] = faces = new List<int>();
                faces.Add(a);
                faces.Add(b);
                faces.Add(c);
            }

            foreach (var component in components.Values)
            {
                var counts = new Dictionary<long, int>();
                var orientations = new Dictionary<long, int>();
                for (int k = 0; k < component.Count; k += 3)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int x = component[k + j], y = component[k + (j + 1) % 3];
                        long key = ((long)Math.Min(x, y) << 32) | (uint)Math.Max(x, y);
                        int n;
                        counts.TryGetValue(key, out n);
                        counts[key] = n + 1;
                        orientations.TryGetValue(key, out n);
                        orientations[key] = n + (x < y ? 1 : -1);
                    }
                }

                if (counts.Count > 0 && counts.All(p => p.Value == 2 && orientations[p.Key] == 0))
                {
                    volumeFaces.Add(component.ToArray());
                    volumeVertices.Add(component.Distinct().ToArray());
                }
            }
        }

        int Root(int i)
        {
            while (parents[i] != i)
            {
                parents[i] = parents[parents[i]];
                i = parents[i];
            }

            return i;
        }

        void Join(int a, int b)
        {
            a = Root(a);
            b = Root(b);
            if (a != b)
                parents[Math.Max(a, b)] = Math.Min(a, b);
        }

        void BuildThickness(Surface surface, float range)
        {
            for (int i = 0; i < parents.Length; i++)
                parents[i] = i;
            foreach (var edge in edges)
                Join(edge.A, edge.B);
            var bvh = new Bvh(surface);
            float epsilon = Math.Max(surface.Diagonal * 1e-6f, 1e-7f);
            // A bounded set of material-side samples, never a link between disconnected shells.
            foreach (var node in Nodes)
            {
                int i = node[0];
                var n = surface.Normals[i];
                if (n.LengthSquared < .5f)
                    continue;
                var hit = bvh.Ray(Input[i] - n * epsilon, -n, true);
                if (hit.Face < 0 || hit.DistanceSquared < epsilon * epsilon || hit.DistanceSquared > range * range)
                    continue;
                int k = hit.Face * 3, a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                if (i == a || i == b || i == c || Root(i) != Root(a))
                    continue;
                var otherNormal = (surface.Normals[a] * hit.Barycentric.X + surface.Normals[b] * hit.Barycentric.Y + surface.Normals[c] * hit.Barycentric.Z).Normalized;
                if (V3.Dot(n, otherNormal) > -.35f)
                    continue;
                thickness.Add(new ThicknessLink { I = i, A = a, B = b, C = c, Bary = hit.Barycentric });
            }
        }

        public void ReadInput(V3[] input)
        {
            for (int i = 0; i < Members.Length; i++)
            {
                var sum = V3.Zero;
                foreach (int v in Members[i])
                    sum += input[v];
                Input[i] = sum / Members[i].Length;
            }
        }

        public void Begin(V3[] input)
        {
            Version++;
            ReadInput(input);
            moving = false;
            Array.Clear(Follow, 0, Follow.Length);
            Array.Clear(Rigidity, 0, Rigidity.Length);
            Array.Clear(Fixed, 0, Fixed.Length);
            Array.Clear(masses, 0, masses.Length);
            Array.Clear(accumulated, 0, accumulated.Length);
            Array.Clear(desiredRotations, 0, desiredRotations.Length);
            Array.Clear(detailAccumulated, 0, detailAccumulated.Length);
            Array.Clear(detailContactRotations, 0, detailContactRotations.Length);
            Array.Clear(detailMasses, 0, detailMasses.Length);
            Metrics.Contacts = Metrics.DetailContacts = Metrics.PinnedRigidGroups = 0;
            Metrics.ContactError = Metrics.MaxStretch = Metrics.ThicknessError = Metrics.VolumeError = 0;
            for (int i = 0; i < Nodes.Length; i++)
            {
                var p = V3.Zero;
                foreach (int v in Nodes[i])
                    p += Input[v];
                Centers[i] = p / Nodes[i].Length;
            }
        }

        public float Average(float[] values, int logical, float fallback)
        {
            if (values == null)
                return fallback;
            float sum = 0;
            foreach (int v in Members[logical])
                sum += values[v];
            return sum / Members[logical].Length;
        }

        public void AddFields(float[] follow, float[] rigidity, float[] fixedValues, float strength)
        {
            for (int i = 0; i < Input.Length; i++)
            {
                Follow[i] = Math.Max(Follow[i], Average(follow, i, 1) * strength);
                Rigidity[i] = Math.Max(Rigidity[i], Average(rigidity, i, 0));
                Fixed[i] = Math.Max(Fixed[i], Average(fixedValues, i, 0));
            }
        }

        public void AddContact(int node, V3 desired, Rotation rotation, float weight)
        {
            if (weight <= 0)
                return;
            moving |= (desired - Centers[node]).LengthSquared > 1e-20f || Math.Abs(rotation.W) < .999999f;
            accumulated[node] += desired * weight;
            if (masses[node] > 0 && Rotation.Dot(desiredRotations[node], rotation) < 0)
                rotation = rotation * -1;
            desiredRotations[node] += rotation * weight;
            masses[node] += weight;
            Metrics.Contacts++;
        }

        public void AddDetailContact(int logical, V3 desired, Rotation rotation, float weight)
        {
            if (weight <= 0 || detailMasses.Length == 0)
                return;
            moving |= (desired - Input[logical]).LengthSquared > 1e-20f || Math.Abs(rotation.W) < .999999f;
            detailAccumulated[logical] += desired * weight;
            if (detailMasses[logical] > 0 && Rotation.Dot(detailContactRotations[logical], rotation) < 0)
                rotation = rotation * -1;
            detailContactRotations[logical] += rotation * weight;
            detailMasses[logical] += weight;
            Metrics.DetailContacts++;
        }

        public void SetRigidGroups(IEnumerable<float[]> masks)
        {
            for (int i = 0; i < parents.Length; i++)
                parents[i] = i;
            foreach (var edge in edges)
                if (Rigidity[edge.A] >= .99f && Rigidity[edge.B] >= .99f)
                    Join(edge.A, edge.B);
            for (int i = 0; i < marked.Length; i++)
                marked[i] = Rigidity[i] >= .99f;
            foreach (var mask in masks)
            {
                int first = -1;
                for (int i = 0; i < Input.Length; i++)
                    if (Average(mask, i, 0) >= .999f)
                    {
                        marked[i] = true;
                        if (first < 0)
                            first = i;
                        else
                            Join(first, i);
                    }
            }

            bool changed = false;
            for (int i = 0; i < parents.Length; i++)
            {
                nextGroups[i] = marked[i] ? Root(i) : -1;
                if (nextGroups[i] != priorGroups[i])
                    changed = true;
            }

            if (changed)
            {
                rigid.Clear();
                foreach (var group in Enumerable.Range(0, Input.Length).Where(i => nextGroups[i] >= 0).GroupBy(i => nextGroups[i]))
                    rigid.Add(group.ToArray());
                Array.Copy(nextGroups, priorGroups, nextGroups.Length);
            }

            Metrics.RigidGroups = rigid.Count;
        }

        public V3[] Solve(float preserve, float preserveThickness, float preserveVolume, int iterations, float maxMove, float correction = 0, bool balanced = false)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Array.Clear(SolveMilliseconds, 0, SolveMilliseconds.Length);
            Array.Copy(Input, Output, Input.Length);
            if (!moving || Metrics.Contacts == 0 && Metrics.DetailContacts == 0)
                return Output;
            for (int i = 0; i < Nodes.Length; i++)
            {
                goals[i] = masses[i] > 0 ? accumulated[i] / masses[i] : Centers[i];
                positions[i] = goals[i];
                rotations[i] = desiredRotations[i] = masses[i] > 0 ? desiredRotations[i].Normalized : Rotation.Identity;
                nodeRigidity[i] = nodeFixed[i] = 0;
                foreach (int v in Nodes[i])
                {
                    nodeRigidity[i] += Rigidity[v];
                    nodeFixed[i] += Fixed[v];
                }

                nodeRigidity[i] /= Nodes[i].Length;
                nodeFixed[i] /= Nodes[i].Length;
            }

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                Rows(Nodes.Length, 48, (start, end, worker) =>
                {
                    var fit = workerFits[worker];
                    for (int i = start; i < end; i++)
                    {
                        fit.Clear();
                        float span = 0;
                        foreach (int j in nodeNeighbors[i])
                        {
                            var edge = Centers[j] - Centers[i];
                            span += edge.LengthSquared;
                            fit.Add(edge, positions[j] - positions[i]);
                            fit.Add(edge, desiredRotations[i].Apply(edge), .2f);
                        }

                        // Collinear graph neighborhoods leave twist unconstrained. A full-rank, local
                        // contact-frame prior makes the fit continuous under float/replay perturbations.
                        float orientation = span * .05f / Math.Max(1, nodeNeighbors[i].Length);
                        fit.Add(new V3(1, 0, 0), desiredRotations[i].Apply(new V3(1, 0, 0)), orientation);
                        fit.Add(new V3(0, 1, 0), desiredRotations[i].Apply(new V3(0, 1, 0)), orientation);
                        fit.Add(new V3(0, 0, 1), desiredRotations[i].Apply(new V3(0, 0, 1)), orientation);
                        if (nodeNeighbors[i].Length > 0)
                            rotations[i] = fit.Solve();
                    }
                });
                Rows(Nodes.Length, 48, (start, end, worker) =>
                {
                    for (int i = start; i < end; i++)
                    {
                        float contact = masses[i] > 0 ? 16 : .5f, pin = nodeFixed[i] * 128;
                        var value = goals[i] * contact + Centers[i] * pin;
                        float weight = contact + pin;
                        float edgeWeight = (preserve + nodeRigidity[i] * 6) * 2 / Math.Max(1, nodeNeighbors[i].Length);
                        foreach (int j in nodeNeighbors[i])
                        {
                            var edge = Centers[i] - Centers[j];
                            value += (positions[j] + (rotations[i].Apply(edge) + rotations[j].Apply(edge)) * .5f) * edgeWeight;
                            weight += edgeWeight;
                        }

                        next[i] = value / weight;
                    }
                });
                Array.Copy(next, positions, next.Length);
            }

            SolveMilliseconds[0] = watch.Elapsed.TotalMilliseconds;
            for (int i = 0; i < Nodes.Length; i++)
            {
                var t = positions[i] - rotations[i].Apply(Centers[i]);
                duals[i] = (new Rotation(0, t.X, t.Y, t.Z) * rotations[i]) * .5f;
            }

            double phase = watch.Elapsed.TotalMilliseconds;
            Rows(Input.Length, 512, (start, end, worker) =>
            {
                for (int i = start; i < end; i++)
                {
                    Rotation rotation;
                    var delta = RigidTransform.Blend(Input[i], rotations, duals, blendNodes[i], blendWeights[i], out rotation) - Input[i];
                    if (detailMasses.Length > 0 && detailMasses[i] > 0)
                    {
                        // Coarse controls retain global shape; soft vertices additionally contact
                        // the body at their actual positions, including subdivision midpoints.
                        float share = (1 - Rigidity[i]) * 16 / (16 + preserve * 2);
                        var contact = detailAccumulated[i] / detailMasses[i] - Input[i];
                        delta += (contact - delta) * share;
                        var contactRotation = detailContactRotations[i].Normalized;
                        if (Rotation.Dot(rotation, contactRotation) < 0)
                            contactRotation = contactRotation * -1;
                        rotation = (rotation * (1 - share) + contactRotation * share).Normalized;
                    }

                    float mobility = Follow[i] * (1 - Fixed[i]);
                    detailRotations[i] = (Rotation.Identity * (1 - mobility) + rotation * mobility).Normalized;
                    Output[i] += Numbers.Limit(delta * mobility, maxMove);
                }
            });
            SolveMilliseconds[1] = watch.Elapsed.TotalMilliseconds - phase;
            phase = watch.Elapsed.TotalMilliseconds;
            Metrics.ConstraintIterations = 0;
            Metrics.ConstraintScore = 0;
            balanced &= correction > 0 || preserveThickness > 0 || preserveVolume > 0;
            if (correction > 0 || balanced)
            {
                Array.Copy(Output, detailGoals, Output.Length);
                for (int pass = 0; correction > 0 && pass < 2; pass++)
                    CorrectDetails(correction);
            }

            // Material thickness/closed volume operate on soft vertices. Rigid groups are fitted once
            // at the end, so every member receives exactly the same proper rigid transform.
            double bestScore = double.PositiveInfinity;
            bool materialConstraints = preserveThickness > 0 && thickness.Count > 0 || preserveVolume > 0 && volumeFaces.Count > 0;
            if (balanced)
                PrepareConstraintEnergy();
            for (int iteration = 0; iteration < 4; iteration++)
            {
                if (balanced && iteration == 1)
                    for (int i = 0; i < Input.Length; i++)
                        Output[i] += (detailGoals[i] - Output[i]) * (.25f * (1 - Rigidity[i]) * Mobility(i));
                if (preserveThickness > 0)
                    ProjectThickness(preserveThickness);
                if (preserveVolume > 0 && Metrics.Closed)
                    ProjectVolume(preserveVolume);
                Metrics.ConstraintIterations++;
                if (balanced && (materialConstraints || iteration < 2))
                {
                    bool materialAcceptable;
                    double score = ConstraintEnergy(preserve + correction, preserveThickness, preserveVolume, out materialAcceptable);
                    if (materialAcceptable && score < bestScore)
                    {
                        bestScore = score;
                        Array.Copy(Output, balancedBest, Input.Length);
                    }
                }
            }
            if (balanced && bestScore < double.PositiveInfinity)
            {
                Array.Copy(balancedBest, Output, Input.Length);
                Metrics.ConstraintScore = (float)bestScore;
            }

            for (int i = 0; i < Input.Length; i++)
                if (priorGroups[i] < 0)
                    Output[i] = Input[i] + Numbers.Limit(Output[i] - Input[i], maxMove);
            foreach (var group in rigid)
            {
                bool pinned = group.Any(i => Fixed[i] > .999f || Follow[i] <= 0);
                if (pinned)
                    Metrics.PinnedRigidGroups++;
                var tr = pinned ? new RigidTransform
                {
                    R = Rotation.Identity
                }

                : fit.Fit(Input, Output, group, Follow);
                float distance = 0;
                foreach (int i in group)
                    distance = Math.Max(distance, (tr.Apply(Input[i]) - Input[i]).Length);
                if (maxMove > 0 && distance > maxMove)
                {
                    // Reduce one shared rigid transform, never clamp vertices independently.
                    V3 a = V3.Zero, b = V3.Zero;
                    foreach (int i in group)
                    {
                        a += Input[i];
                        b += Output[i];
                    }

                    a /= group.Length;
                    b /= group.Length;
                    var rotation = tr.R.W < 0 ? tr.R * -1 : tr.R;
                    float lo = 0, hi = 1;
                    for (int attempt = 0; attempt < 16; attempt++)
                    {
                        float factor = (lo + hi) * .5f;
                        var r = (Rotation.Identity * (1 - factor) + rotation * factor).Normalized;
                        var t = a + (b - a) * factor - r.Apply(a);
                        float error = 0;
                        foreach (int i in group)
                            error = Math.Max(error, (r.Apply(Input[i]) + t - Input[i]).Length);
                        if (error > maxMove)
                            hi = factor;
                        else
                            lo = factor;
                    }

                    tr.R = (Rotation.Identity * (1 - lo) + rotation * lo).Normalized;
                    tr.T = a + (b - a) * lo - tr.R.Apply(a);
                }

                foreach (int i in group)
                    Output[i] = tr.Apply(Input[i]);
            }

            SolveMilliseconds[2] = watch.Elapsed.TotalMilliseconds - phase;
            phase = watch.Elapsed.TotalMilliseconds;
            Report();
            SolveMilliseconds[3] = watch.Elapsed.TotalMilliseconds - phase;
            return Output;
        }

        // Correct transported local edge vectors, rather than smoothing the mesh positions.
        // Original folds survive rigid motion; fixed vertices and rigid groups are excluded.
        void CorrectDetails(float strength)
        {
            Rows(Input.Length, 512, (start, end, worker) =>
            {
                for (int i = start; i < end; i++)
                {
                    float weight = Numbers.Unit(strength) * Mobility(i) * (.4f + .6f * Rigidity[i]);
                    if (weight <= 0 || Neighbors[i].Length == 0)
                    {
                        detailNext[i] = Output[i];
                        continue;
                    }

                    var desired = V3.Zero;
                    foreach (int j in Neighbors[i])
                    {
                        var edge = Input[i] - Input[j];
                        desired += Output[j] + (detailRotations[i].Apply(edge) + detailRotations[j].Apply(edge)) * .5f;
                    }

                    desired /= Neighbors[i].Length;
                    detailNext[i] = detailGoals[i] + (desired - detailGoals[i]) * weight;
                }
            });
            Array.Copy(detailNext, Output, Output.Length);
        }

        float Mobility(int i)
        {
            return priorGroups[i] >= 0 ? 0 : Follow[i] * (1 - Fixed[i]);
        }

        void PrepareConstraintEnergy()
        {
            if (balancedBest == null)
            {
                balancedBest = new V3[Input.Length];
                energySoft = new float[Input.Length];
                energyEdges = new float[edges.Count];
                energyEdgeWeights = new float[edges.Count];
                energyThickness = new float[thickness.Count];
                energyVolume = new double[volumeFaces.Count];
            }
            Array.Clear(energyAmplitudeParts, 0, energyAmplitudeParts.Length);
            Rows(Input.Length, 512, (start, end, worker) =>
            {
                double amplitude = 0;
                for (int i = start; i < end; i++)
                {
                    energySoft[i] = (1 - Rigidity[i]) * Mobility(i);
                    amplitude += (detailGoals[i] - Input[i]).LengthSquared;
                }
                energyAmplitudeParts[worker] = amplitude;
            });
            energyScale = Math.Max(1e-14, energyAmplitudeParts.Sum() / Math.Max(1, Input.Length));
            Rows(edges.Count, 1024, (start, end, worker) =>
            {
                for (int i = start; i < end; i++)
                {
                    var edge = edges[i];
                    energyEdges[i] = (Input[edge.A] - Input[edge.B]).Length;
                    energyEdgeWeights[i] = Math.Max(Mobility(edge.A), Mobility(edge.B));
                }
            });
            Rows(thickness.Count, 512, (start, end, worker) =>
            {
                for (int i = start; i < end; i++)
                    energyThickness[i] = (Input[thickness[i].I] - Interpolate(Input, thickness[i])).Length;
            });
            for (int i = 0; i < volumeFaces.Count; i++)
                energyVolume[i] = Volume(Input, volumeFaces[i]);
        }

        double ConstraintEnergy(float shape, float thicknessWeight, float volumeWeight, out bool materialAcceptable)
        {
            materialAcceptable = true;
            double volumeError = 0;
            Array.Clear(energyContactParts, 0, energyContactParts.Length);
            Array.Clear(energyEdgeParts, 0, energyEdgeParts.Length);
            Array.Clear(energyThicknessParts, 0, energyThicknessParts.Length);
            Rows(Input.Length, 512, (start, end, worker) =>
            {
                double contact = 0;
                for (int i = start; i < end; i++)
                    contact += (Output[i] - detailGoals[i]).LengthSquared * energySoft[i];
                energyContactParts[worker] = contact;
            });
            if (shape > 0)
                Rows(edges.Count, 1024, (start, end, worker) =>
                {
                    double error = 0;
                    for (int i = start; i < end; i++)
                    {
                        var edge = edges[i];
                        float difference = (Output[edge.A] - Output[edge.B]).Length - energyEdges[i];
                        error += difference * difference * energyEdgeWeights[i];
                    }
                    energyEdgeParts[worker] = error;
                });
            if (thicknessWeight > 0)
                Rows(thickness.Count, 512, (start, end, worker) =>
                {
                    double error = 0;
                    for (int i = start; i < end; i++)
                    {
                        var link = thickness[i];
                        float reference = energyThickness[i];
                        float difference = (Output[link.I] - Interpolate(Output, link)).Length - reference;
                        error += difference * difference / Math.Max(1e-14, reference * reference);
                    }
                    energyThicknessParts[worker] = error;
                });
            for (int i = 0; volumeWeight > 0 && i < volumeFaces.Count; i++)
            {
                var faces = volumeFaces[i];
                double reference = energyVolume[i];
                if (Math.Abs(reference) > 1e-14)
                {
                    double difference = Volume(Output, faces) / reference - 1;
                    volumeError += difference * difference;
                    if (volumeWeight >= .999f && Math.Abs(difference) > .001)
                        materialAcceptable = false;
                }
            }
            return energyContactParts.Sum() / (Math.Max(1, Input.Length) * energyScale) + shape * energyEdgeParts.Sum() / (Math.Max(1, edges.Count) * energyScale) + 64 * thicknessWeight * energyThicknessParts.Sum() / Math.Max(1, thickness.Count) + 64 * volumeWeight * volumeError / Math.Max(1, volumeFaces.Count);
        }

        void ProjectThickness(float strength)
        {
            foreach (var link in thickness)
            {
                var before = Input[link.I] - Interpolate(Input, link);
                var after = Output[link.I] - Interpolate(Output, link);
                float length = after.Length;
                if (length < 1e-12f)
                    continue;
                float wi = Mobility(link.I), wa = Mobility(link.A), wb = Mobility(link.B), wc = Mobility(link.C);
                var b = link.Bary;
                float denominator = wi + wa * b.X * b.X + wb * b.Y * b.Y + wc * b.Z * b.Z;
                if (denominator < 1e-8f)
                    continue;
                var correction = after / length * ((length - before.Length) * strength / denominator);
                Output[link.I] -= correction * wi;
                Output[link.A] += correction * (wa * b.X);
                Output[link.B] += correction * (wb * b.Y);
                Output[link.C] += correction * (wc * b.Z);
            }
        }

        static V3 Interpolate(V3[] points, ThicknessLink link)
        {
            return points[link.A] * link.Bary.X + points[link.B] * link.Bary.Y + points[link.C] * link.Bary.Z;
        }

        double Volume(V3[] points, int[] faces)
        {
            double volume = 0;
            var origin = points[faces[0]];
            for (int k = 0; k < faces.Length; k += 3)
                volume += V3.Dot(points[faces[k]] - origin, V3.Cross(points[faces[k + 1]] - origin, points[faces[k + 2]] - origin)) / 6.0;
            return volume;
        }

        void ProjectVolume(float strength)
        {
            for (int component = 0; component < volumeFaces.Count; component++)
            {
                var faces = volumeFaces[component];
                var vertices = volumeVertices[component];
                double reference = Volume(Input, faces);
                if (Math.Abs(reference) < 1e-14)
                    continue;
                foreach (int i in vertices)
                    gradient[i] = V3.Zero;
                var origin = Output[vertices[0]];
                for (int k = 0; k < faces.Length; k += 3)
                {
                    int a = faces[k], b = faces[k + 1], c = faces[k + 2];
                    gradient[a] += V3.Cross(Output[b] - origin, Output[c] - origin) / 6;
                    gradient[b] += V3.Cross(Output[c] - origin, Output[a] - origin) / 6;
                    gradient[c] += V3.Cross(Output[a] - origin, Output[b] - origin) / 6;
                }

                double sum = 0;
                foreach (int i in vertices)
                    sum += gradient[i].LengthSquared * Mobility(i);
                if (sum < 1e-20)
                    continue;
                float scale = (float)((Volume(Output, faces) - reference) / sum * strength);
                foreach (int i in vertices)
                    Output[i] -= gradient[i] * (scale * Mobility(i));
            }
        }

        void Report()
        {
            for (int i = 0; i < Nodes.Length; i++)
                if (masses[i] > 0)
                {
                    var p = V3.Zero;
                    foreach (int v in Nodes[i])
                        p += Output[v];
                    Metrics.ContactError = Math.Max(Metrics.ContactError, (p / Nodes[i].Length - goals[i]).Length);
                }

            for (int i = 0; i < detailMasses.Length; i++)
                if (detailMasses[i] > 0 && Rigidity[i] < .99f && Fixed[i] < .999f)
                    Metrics.ContactError = Math.Max(Metrics.ContactError, (Output[i] - detailAccumulated[i] / detailMasses[i]).Length);
            Array.Clear(stretch, 0, stretch.Length);
            Rows(edges.Count, 1024, (start, end, worker) =>
            {
                float maximum = 0;
                for (int i = start; i < end; i++)
                {
                    var edge = edges[i];
                    float length = (Input[edge.A] - Input[edge.B]).Length;
                    if (length > 1e-8f)
                        maximum = Math.Max(maximum, Math.Abs((Output[edge.A] - Output[edge.B]).Length / length - 1));
                }

                stretch[worker] = maximum;
            });
            foreach (float value in stretch)
                Metrics.MaxStretch = Math.Max(Metrics.MaxStretch, value);
            foreach (var link in thickness)
                Metrics.ThicknessError = Math.Max(Metrics.ThicknessError, Math.Abs((Input[link.I] - Interpolate(Input, link)).Length - (Output[link.I] - Interpolate(Output, link)).Length));
            foreach (var faces in volumeFaces)
            {
                double volume = Volume(Input, faces);
                if (Math.Abs(volume) > 1e-14)
                    Metrics.VolumeError = Math.Max(Metrics.VolumeError, (float)Math.Abs(Volume(Output, faces) / volume - 1));
            }

            Rows(Triangles.Length / 3, 1024, (start, end, worker) =>
            {
                for (int face = start; face < end; face++)
                {
                    int k = face * 3;
                    int a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                    float area = V3.Cross(Input[b] - Input[a], Input[c] - Input[a]).LengthSquared;
                    if (area > 1e-16f && V3.Cross(Output[b] - Output[a], Output[c] - Output[a]).LengthSquared < area * 1e-10f)
                        throw new InvalidOperationException("来源跟随产生退化面，请降低贴合强度或提高保形");
                }
            });
            foreach (var p in Output)
                if (!p.IsFinite)
                    throw new InvalidOperationException("Invalid follow output");
        }
    }
}
