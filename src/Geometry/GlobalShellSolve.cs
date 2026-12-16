using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed partial class GlobalShell
    {
        bool UpdateRest()
        {
            if (sameInput && restReady) return false;
            bool changed = !restReady;
            var min = new V3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new V3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < Input.Length; i++)
            {
                if (!Input[i].IsFinite) throw new ShellGeometryException("来源输入含非有限顶点，原网格保留");
                min = V3.Min(min, Input[i]); max = V3.Max(max, Input[i]);
            }
            double epsilon = Math.Max(1e-24, ShellMath.Dot(max - min, max - min) * 1e-12);
            for (int i = 0; i < faces.Length; i++)
            {
                var f = faces[i]; var e = Input[f.B] - Input[f.A]; var v = Input[f.C] - Input[f.A];
                double length = Math.Sqrt(ShellMath.Dot(e, e)), doubleArea = Math.Sqrt(ShellMath.Dot(V3.Cross(e, v), V3.Cross(e, v)));
                if (f.A == f.B || f.B == f.C || f.C == f.A || !(doubleArea > epsilon) || !(length > 1e-20))
                {
                    Quality.BadFace = i;
                    throw new ShellGeometryException("来源逻辑网格存在退化面 " + i + "，跟随暂停；请检查虚拟焊接或原模型，未删面");
                }
                double u = ShellMath.Dot(e, v) / length, height = doubleArea / length;
                double u1 = 1 / length, v1 = -u / (length * height), v2 = 1 / height;
                bool metricChanged = !restReady || Different(f.U1, u1) || Different(f.V1, v1) || Different(f.V2, v2) || Different(f.Area, doubleArea * .5);
                if (metricChanged)
                {
                    f.U0 = -u1; f.U1 = u1; f.U2 = 0;
                    f.V0 = -v1 - v2; f.V1 = v1; f.V2 = v2; f.Area = doubleArea * .5; changed = true;
                }
                // Edge differences avoid cancellation for world-space objects far from origin.
                f.RestU = e * (float)f.U1;
                f.RestV = e * (float)f.V1 + v * (float)f.V2; faces[i] = f;
                int k = i * 3; restAngles[k] = Corner(e, v); restAngles[k + 1] = Corner(-e, v - e); restAngles[k + 2] = Corner(-v, e - v);
                restLengths[k] = e.Length; restLengths[k + 1] = v.Length; restLengths[k + 2] = (v - e).Length;
            }
            for (int i = 0; i < hinges.Length; i++)
            {
                var h = hinges[i]; h.Angle = ShellMath.HingeAngle(Input[h.A], Input[h.B], Input[h.C], Input[h.D]); h.Cosine = Math.Cos(h.Angle); h.Sine = Math.Sin(h.Angle); hinges[i] = h;
            }
            for (int i = 0; i < pairs.Length; i++)
            {
                var p = pairs[i]; p.Length = PairVector(Input, p).Length; pairs[i] = p;
            }
            if (changed) UpdateMeasures();
            restReady = true;
            return changed;
        }
        static bool Different(double before, double after) => Math.Abs(before - after) > 1e-6 * Math.Max(1e-12, Math.Max(Math.Abs(before), Math.Abs(after)));
        static V3 PairVector(V3[] values, Pair p) => values[p.I] - values[p.A] * p.Bary.X - values[p.B] * p.Bary.Y - values[p.C] * p.Bary.Z;

        void PrepareSystem(bool restChanged)
        {
            ulong key = 1469598103934665603UL;
            Metrics.Contacts = Metrics.DetailContacts = 0;
            activeTriangles = activeHinges = 0;
            IntegratedAttachmentWeight = 0;
            for (int i = 0; i < Input.Length; i++)
            {
                goals[i] = masses[i] > 0 ? accumulated[i] / (float)masses[i] : Input[i];
                positionWeights[i] = masses[i] * Measure(i);
                IntegratedAttachmentWeight += positionWeights[i];
                system.Pinned[i] = Fixed[i] >= .999999f;
                key = Hash(key, (float)positionWeights[i]); key = Hash(key, Fixed[i]); key = Hash(key, Rigidity[i]); key = Hash(key, (float)Measure(i));
                if (masses[i] > 0) Metrics.Contacts++;
            }
            Metrics.DetailContacts = Metrics.Contacts;
            for (int i = 0; i < faces.Length; i++)
            {
                var f = faces[i]; float hard = (Rigidity[f.A] + Rigidity[f.B] + Rigidity[f.C]) / 3;
                f.Low = settings.SoftMin + (settings.HardMin - settings.SoftMin) * hard;
                f.High = settings.SoftMax + (settings.HardMax - settings.SoftMax) * hard;
                f.Weight = settings.Strain * (preserve + 4 * hard) * f.Area;
                faces[i] = f;
                if (f.Weight > 0) activeTriangles++;
                key = Hash(key, (float)f.Weight);
            }
            for (int i = 0; i < hinges.Length; i++)
            {
                var h = hinges[i]; double hard = (Rigidity[h.A] + Rigidity[h.B] + Rigidity[h.C] + Rigidity[h.D]) * .25;
                h.Weight = settings.Bending * correction * (.25 + .75 * preserve + hard) * (Integrated ? h.Measure : 1); hinges[i] = h;
                if (h.Weight > 0) activeHinges++;
                key = Hash(key, (float)h.Weight);
            }
            for (int i = 0; i < pairs.Length; i++)
            {
                var p = pairs[i]; p.Weight = settings.Thickness * thickness * Measure(p.I); pairs[i] = p;
                key = Hash(key, (float)p.Weight);
            }
            for (int i = 0; i < solverGroups.Length; i++)
            {
                groupWeights[i] = i < rigidGroups.Length ? settings.Rigid : settings.Volume * volume;
                bool centered = true;
                if (i < rigidGroups.Length) for (int j = 0; j < solverGroups[i].Length; j++) centered &= !system.Pinned[solverGroups[i][j]];
                system.GroupCentered[i] = centered; key = Hash(key, centered ? 1u : 0u);
                key = Hash(key, (float)groupWeights[i]);
            }
            key = Hash(key, (uint)groupKey); key = Hash(key, (uint)(groupKey >> 32));
            key = Hash(key, (uint)settings.Integration);
            system.VertexMeasures = Integrated ? vertexMeasures : null;
            if (!restChanged && systemReady && systemKey == key) return;
            Array.Clear(system.Values, 0, system.Values.Length);
            for (int i = 0; i < Input.Length; i++)
            {
                // A tiny gauge/tether makes unconstrained components SPD without a visible pin.
                double fixedWeight = system.Pinned[i] ? 0 : settings.Attachment * 64 * Fixed[i] / Math.Max(.01, 1 - Fixed[i]) * Measure(i);
                system.Values[system.Diagonal[i]] += positionWeights[i] + fixedWeight + 1e-7;
            }
            for (int i = 0; i < faces.Length; i++)
            {
                var f = faces[i]; int k = i * 9;
                AddStrainRow(k, f.U0, f.U1, f.U2, f.Weight); AddStrainRow(k, f.V0, f.V1, f.V2, f.Weight);
            }
            for (int i = 0; i < hinges.Length; i++)
                for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) system.Values[hingeSlots[i * 16 + a * 4 + b]] += hinges[i].Weight * (a == b ? .75 : -.25);
            for (int i = 0; i < pairs.Length; i++)
            {
                var p = pairs[i];
                for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) system.Values[pairSlots[i * 16 + a * 4 + b]] += p.Weight * PairCoefficient(p, a) * PairCoefficient(p, b);
            }
            system.PrepareDiagonal(); systemKey = key; systemReady = true; Quality.SystemUpdates++;
        }
        void AddStrainRow(int k, double a, double b, double c, double weight)
        {
            system.Values[faceSlots[k]] += weight * a * a; system.Values[faceSlots[k + 1]] += weight * a * b; system.Values[faceSlots[k + 2]] += weight * a * c;
            system.Values[faceSlots[k + 3]] += weight * b * a; system.Values[faceSlots[k + 4]] += weight * b * b; system.Values[faceSlots[k + 5]] += weight * b * c;
            system.Values[faceSlots[k + 6]] += weight * c * a; system.Values[faceSlots[k + 7]] += weight * c * b; system.Values[faceSlots[k + 8]] += weight * c * c;
        }
        static double PairCoefficient(Pair p, int i) => i == 0 ? 1 : i == 1 ? -p.Bary.X : i == 2 ? -p.Bary.Y : -p.Bary.Z;
        static int PairIndex(Pair p, int i) => i == 0 ? p.I : i == 1 ? p.A : i == 2 ? p.B : p.C;

        void ProjectTriangle(int i)
        {
            var f = faces[i]; if (f.Weight == 0) return;
            var e = Output[f.B] - Output[f.A]; var v = Output[f.C] - Output[f.A];
            var u = e * (float)f.U1; var w = e * (float)f.V1 + v * (float)f.V2;
            V3 p0, p1; float small, large, shear;
            ShellMath.Strain(u, w, f.Low, f.High, out p0, out p1, out small, out large, out shear);
            faceTargets[i * 2] = p0 - f.RestU; faceTargets[i * 2 + 1] = p1 - f.RestV;
        }
        void ProjectHinge(int i)
        {
            var h = hinges[i]; if (h.Weight == 0) return;
            var a = Output[h.A]; var b = Output[h.B]; var c = Output[h.C]; var d = Output[h.D];
            var axis = (b - a).Normalized;
            var ac = c - a; var ad = d - a;
            var cFoot = a + axis * V3.Dot(ac, axis); var dFoot = a + axis * V3.Dot(ad, axis);
            var u = c - cFoot; var v = d - dFoot;
            double denominator = Math.Sqrt(Math.Max(1e-30, ShellMath.Dot(u, u) * ShellMath.Dot(v, v)));
            double cosine = ShellMath.Dot(u, v) / denominator, sine = ShellMath.Dot(axis, V3.Cross(u, v)) / denominator;
            double cosineError = Math.Max(-1, Math.Min(1, cosine * h.Cosine + sine * h.Sine)), sineError = sine * h.Cosine - cosine * h.Sine;
            double halfCosine = Math.Sqrt(Math.Max(0, .5 * (1 + cosineError)));
            double halfSine = halfCosine > 1e-10 ? sineError / (2 * halfCosine) : sineError < 0 ? -1 : 1;
            // Algebraic half-angle rotation, same rest-dihedral projection without
            // repeated atan2/sin/cos in every local iteration.
            c = cFoot + u * (float)halfCosine + V3.Cross(axis, u) * (float)halfSine;
            d = dFoot + v * (float)halfCosine - V3.Cross(axis, v) * (float)halfSine;
            var center = (a + b + c + d) * .25f;
            var rest = (Input[h.A] + Input[h.B] + Input[h.C] + Input[h.D]) * .25f;
            int k = i * 4;
            hingeTargets[k] = a - center - (Input[h.A] - rest); hingeTargets[k + 1] = b - center - (Input[h.B] - rest);
            hingeTargets[k + 2] = c - center - (Input[h.C] - rest); hingeTargets[k + 3] = d - center - (Input[h.D] - rest);
        }
        void ProjectMaterial()
        {
            for (int i = 0; i < pairs.Length; i++)
            {
                var p = pairs[i]; if (p.Weight == 0) continue;
                var current = PairVector(Output, p); var rest = PairVector(Input, p);
                pairTargets[i] = (current.LengthSquared > 1e-24f ? current.Normalized : rest.Normalized) * (float)p.Length - rest;
            }
            for (int g = 0; g < rigidGroups.Length; g++)
            {
                if (groupWeights[g] == 0) continue;
                var ids = rigidGroups[g]; var rotation = RigidRotation(ids, Output);
                var inputCenter = MaterialCenter(Input, ids);
                if (!system.GroupCentered[g]) for (int j = 0; j < ids.Length; j++) if (system.Pinned[ids[j]]) { inputCenter = Input[ids[j]]; break; }
                for (int j = 0; j < ids.Length; j++) groupTargets[g][j] = rotation.Apply(Input[ids[j]] - inputCenter) - (Input[ids[j]] - inputCenter);
            }
            for (int g = 0; g < closedVertices.Length; g++)
            {
                int block = rigidGroups.Length + g; var ids = closedVertices[g];
                if (groupWeights[block] == 0) continue;
                var target = groupTargets[block];
                for (int j = 0; j < ids.Length; j++) accumulated[ids[j]] = Output[ids[j]];
                double desired = SignedVolume(Input, closedFaces[g], ids);
                // Minimum-norm linearized volume projection, refined locally. These
                // targets join the same global system; no final scale/write pass.
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    var origin = Center(accumulated, ids);
                    double error = desired - SignedVolume(accumulated, closedFaces[g], ids);
                    if (Math.Abs(error) <= Math.Max(1e-24, Math.Abs(desired) * 1e-5)) break;
                    for (int j = 0; j < ids.Length; j++) changes[ids[j]] = V3.Zero;
                    var triangles = closedFaces[g];
                    for (int k = 0; k < triangles.Length; k += 3)
                    {
                        int a = triangles[k], b = triangles[k + 1], c = triangles[k + 2];
                        var u = accumulated[a] - origin; var v = accumulated[b] - origin; var w = accumulated[c] - origin;
                        changes[a] += V3.Cross(v, w) / 6; changes[b] += V3.Cross(w, u) / 6; changes[c] += V3.Cross(u, v) / 6;
                    }
                    if (Integrated) for (int j = 0; j < ids.Length; j++) changes[ids[j]] /= vertexMeasures[ids[j]];
                    var mean = MaterialCenter(changes, ids); double norm = 0;
                    for (int j = 0; j < ids.Length; j++) { changes[ids[j]] -= mean; norm += Measure(ids[j]) * ShellMath.Dot(changes[ids[j]], changes[ids[j]]); }
                    if (!(norm > 1e-30)) break;
                    double multiplier = error / norm; bool accepted = false;
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        bool finite = true;
                        for (int j = 0; j < ids.Length; j++) { int i = ids[j]; candidate[i] = accumulated[i] + changes[i] * (float)multiplier; finite &= candidate[i].IsFinite; }
                        if (finite && Math.Abs(desired - SignedVolume(candidate, triangles, ids)) < Math.Abs(error)) { accepted = true; break; }
                        multiplier *= .5;
                    }
                    if (!accepted) break;
                    for (int j = 0; j < ids.Length; j++) accumulated[ids[j]] = candidate[ids[j]];
                }
                var center = MaterialCenter(accumulated, ids); var restCenter = MaterialCenter(Input, ids);
                for (int j = 0; j < ids.Length; j++) target[j] = accumulated[ids[j]] - center - (Input[ids[j]] - restCenter);
            }
        }
        void GatherRight(int i)
        {
            if (system.Pinned[i]) { system.Right[i] = new ShellVector(); return; }
            double w = positionWeights[i], x = (goals[i].X - Input[i].X) * w, y = (goals[i].Y - Input[i].Y) * w, z = (goals[i].Z - Input[i].Z) * w;
            var links = vertexFaces[i];
            for (int j = 0; j < links.Length; j++)
            {
                int index = links[j] / 3, corner = links[j] % 3; var f = faces[index];
                if (f.Weight == 0) continue;
                double wu = f.Weight * (corner == 0 ? f.U0 : corner == 1 ? f.U1 : f.U2), wv = f.Weight * (corner == 0 ? f.V0 : corner == 1 ? f.V1 : f.V2);
                var u = faceTargets[index * 2]; var v = faceTargets[index * 2 + 1];
                x += u.X * wu + v.X * wv; y += u.Y * wu + v.Y * wv; z += u.Z * wu + v.Z * wv;
            }
            links = vertexHinges[i];
            for (int j = 0; j < links.Length; j++) { w = hinges[links[j] / 4].Weight; if (w == 0) continue; var v = hingeTargets[links[j]]; x += v.X * w; y += v.Y * w; z += v.Z * w; }
            links = vertexPairs[i];
            for (int j = 0; j < links.Length; j++) { int index = links[j] / 4; var p = pairs[index]; if (p.Weight == 0) continue; var v = pairTargets[index]; w = p.Weight * PairCoefficient(p, links[j] % 4); x += v.X * w; y += v.Y * w; z += v.Z * w; }
            if (vertexGroups != null)
                for (int j = 0; j < vertexGroups[i].Length; j++) { var link = vertexGroups[i][j]; w = groupWeights[link.Group] * Measure(i); if (w == 0) continue; var v = groupTargets[link.Group][link.Member]; x += v.X * w; y += v.Y * w; z += v.Z * w; }
            system.Right[i] = new ShellVector(x, y, z);
        }
        void BuildRight() { ShellJobs.Run(Input.Length, MaxWorkers, rightJob); }
        public V3[] Solve(float shape, float thicknessWeight, float volumeWeight, int iterations, float maxMove, float bendingWeight)
        {
            watch.Reset(); watch.Start();
            preserve = shape; correction = bendingWeight; thickness = thicknessWeight; volume = volumeWeight; limit = maxMove;
            bool restChanged = UpdateRest(); PrepareSystem(restChanged);
            if (!Valid(Output)) Array.Copy(Input, Output, Input.Length);
            ulong intent = systemKey;
            intent = Hash(intent, (uint)contactIntent); intent = Hash(intent, (uint)(contactIntent >> 32));
            intent = Hash(intent, settings.SoftMin); intent = Hash(intent, settings.SoftMax); intent = Hash(intent, settings.HardMin); intent = Hash(intent, settings.HardMax);
            intent = Hash(intent, settings.AreaFloor); intent = Hash(intent, settings.Tolerance); intent = Hash(intent, (uint)settings.LinearIterations);
            intent = Hash(intent, (uint)iterations); intent = Hash(intent, maxMove);
            for (int i = 0; i < goals.Length; i++) { intent = Hash(intent, goals[i].X); intent = Hash(intent, goals[i].Y); intent = Hash(intent, goals[i].Z); }
            Quality.SystemMilliseconds = watch.Elapsed.TotalMilliseconds;
            if (sameInput && solved && intent == completedIntent)
            {
                Quality.Cached = true; Quality.MinimumSignedAreaRatio = completedMinimumAreaRatio; Warning = completedWarning;
                Quality.TotalMilliseconds = watch.Elapsed.TotalMilliseconds + Quality.AttachmentMilliseconds; Timing.Record(Quality.TotalMilliseconds); return Output;
            }
            // Fixed iteration counts must not make A/B, reload, or GPU/CPU switches
            // depend on the previously viewed pose. Reuse exact completed intent;
            // otherwise initialize from independent input, never a prior output.
            Array.Copy(Input, Output, Input.Length);
            if (!moving)
            {
                Array.Copy(Input, Output, Input.Length); solved = true; Metrics.ConstraintIterations = 0;
                double idleReportStart = watch.Elapsed.TotalMilliseconds; Report(); Quality.QualityMilliseconds += watch.Elapsed.TotalMilliseconds - idleReportStart;
                completedIntent = intent; completedMinimumAreaRatio = Quality.MinimumSignedAreaRatio; completedWarning = Warning;
                Quality.TotalMilliseconds = watch.Elapsed.TotalMilliseconds + Quality.AttachmentMilliseconds; Timing.Record(Quality.TotalMilliseconds); return Output;
            }
            SeedRotation();
            Metrics.ConstraintIterations = 0;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                double phase = watch.Elapsed.TotalMilliseconds;
                if (activeTriangles > 0) ShellJobs.Run(faces.Length, MaxWorkers, triangleJob);
                if (activeHinges > 0) ShellJobs.Run(hinges.Length, MaxWorkers, hingeJob);
                Quality.ProjectedTriangles += activeTriangles; Quality.ProjectedHinges += activeHinges;
                ProjectMaterial();
                double assemblyStart = watch.Elapsed.TotalMilliseconds; BuildRight(); Quality.AssemblyMilliseconds += watch.Elapsed.TotalMilliseconds - assemblyStart;
                Quality.LocalMilliseconds += watch.Elapsed.TotalMilliseconds - phase; phase = watch.Elapsed.TotalMilliseconds;
                for (int i = 0; i < Input.Length; i++) system.Delta[i] = system.Pinned[i] ? new ShellVector() : new ShellVector(Output[i] - Input[i]);
                Array.Copy(system.Delta, beforeStep, system.Delta.Length);
                system.Solve(settings.LinearIterations, settings.Tolerance);
                Quality.LinearIterations += system.Iterations; Quality.LinearResidual = system.Residual;
                Quality.GlobalMilliseconds += watch.Elapsed.TotalMilliseconds - phase; phase = watch.Elapsed.TotalMilliseconds;
                for (int i = 0; i < Input.Length; i++) changes[i] = (system.Delta[i] - beforeStep[i]).Float();
                double step = SafeStep();
                if (!(step > 1e-10)) { Quality.Stalled = true; break; }
                double beforeEnergy = system.Quadratic(beforeStep), improvement = 0;
                bool accepted = false;
                for (int backtrack = 0; backtrack < 24; backtrack++)
                {
                    for (int i = 0; i < Input.Length; i++)
                    {
                        trialDelta[i] = beforeStep[i] + (system.Delta[i] - beforeStep[i]) * step;
                        candidate[i] = Input[i] + trialDelta[i].Float();
                    }
                    double afterEnergy = system.Quadratic(trialDelta);
                    if (Valid(candidate, true) && afterEnergy <= beforeEnergy + Math.Max(1e-18, Math.Abs(beforeEnergy) * 1e-9))
                    {
                        RecordPath(1); Array.Copy(candidate, Output, Output.Length); improvement = beforeEnergy - afterEnergy; accepted = true; break;
                    }
                    Quality.RejectedSteps++; step *= .5;
                }
                Quality.SafetyMilliseconds += watch.Elapsed.TotalMilliseconds - phase;
                Metrics.ConstraintIterations++;
                if (!accepted) { Quality.Stalled = true; break; }
                if (improvement < Math.Max(1e-16, Math.Abs(beforeEnergy) * settings.Tolerance * settings.Tolerance)) break;
            }
            if (!Valid(Output)) throw new ShellGeometryException("Global Shell 未产生合法解，来源原网格保留");
            solved = true; double reportStart = watch.Elapsed.TotalMilliseconds; Report();
            Quality.QualityMilliseconds += watch.Elapsed.TotalMilliseconds - reportStart;
            if (Quality.Stalled) Warning = "约束冲突：已保留合法网格；查看贴合、应变和曲率残差";
            else if (Quality.RejectedSteps > 0) Warning = "防退化/翻面保护已限制求解步长；保留合法结果，贴合可能存在残差";
            else if (Quality.LinearResidual > settings.Tolerance * 2) Warning = "全局线性求解未达精度，已保留合法结果；可提高线性迭代";
            else if (maximumDemand > 1e-7 && Quality.AttachmentMean > maximumDemand * .2) Warning = "贴合与保形/固定约束存在冲突；保留合法折衷结果，查看贴合残差";
            completedIntent = intent; completedMinimumAreaRatio = Quality.MinimumSignedAreaRatio; completedWarning = Warning;
            Quality.TotalMilliseconds = watch.Elapsed.TotalMilliseconds + Quality.AttachmentMilliseconds; Timing.Record(Quality.TotalMilliseconds);
            return Output;
        }
        public void RecordWriteback(double milliseconds)
        {
            Quality.WritebackMilliseconds += milliseconds; Quality.TotalMilliseconds += milliseconds; Timing.Writeback(milliseconds);
        }
    }
}
