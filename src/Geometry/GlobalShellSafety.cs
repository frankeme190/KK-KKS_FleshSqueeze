using System;
using FleshSqueeze.Core;

namespace FleshSqueeze.Geometry
{
    public sealed partial class GlobalShell
    {
        void GuardTriangle(int i)
        {
            var f = faces[i]; double a, b, c;
            ShellMath.AreaPolynomial(Output[f.A], Output[f.B], Output[f.C], changes[f.A], changes[f.B], changes[f.C], out a, out b, out c);
            pathA[i] = a; pathB[i] = b; pathC[i] = c;
            double constant = c - f.Area * 2 * settings.AreaFloor;
            pathRoots[i] = !(c > 0) ? 0 : ShellMath.PathMinimum(a, b, constant, 1) > 0 ? double.PositiveInfinity : ShellMath.FirstRoot(a, b, constant);
        }
        double SafeStep()
        {
            ShellJobs.Run(faces.Length, MaxWorkers, guardJob); double alpha = 1;
            for (int i = 0; i < faces.Length; i++)
                if (pathRoots[i] <= alpha) { alpha = Math.Max(0, pathRoots[i] * .98); Quality.RejectedSteps++; }
            if (limit > 0)
                for (int i = 0; i < Input.Length; i++)
                {
                    var d = Output[i] - Input[i]; var step = changes[i];
                    double a = ShellMath.Dot(step, step);
                    if (a < 1e-30) continue;
                    double b = 2 * ShellMath.Dot(d, step), c = Math.Min(0, ShellMath.Dot(d, d) - limit * limit);
                    double root = (-b + Math.Sqrt(Math.Max(0, b * b - 4 * a * c))) / (2 * a);
                    if (root <= alpha) alpha = Math.Max(0, root * .995);
                }
            return alpha;
        }
        bool Valid(V3[] values, bool checkPath = false)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (!values[i].IsFinite) return false;
                double move = ShellMath.Dot(values[i] - Input[i], values[i] - Input[i]);
                if (system.Pinned[i] && move > 1e-20) return false;
                if (limit > 0 && move > limit * limit * (1 + 1e-6)) return false;
            }
            validating = values; validatePath = checkPath; ShellJobs.Run(faces.Length, MaxWorkers, validJob);
            for (int i = 0; i < faces.Length; i++) if (invalidFaces[i]) return false;
            return true;
        }
        void ValidateTriangle(int i)
        {
            var f = faces[i]; var a = validating[f.A]; var b = validating[f.B]; var c = validating[f.C];
            double ex = (double)b.X - a.X, ey = (double)b.Y - a.Y, ez = (double)b.Z - a.Z, vx = (double)c.X - a.X, vy = (double)c.Y - a.Y, vz = (double)c.Z - a.Z;
            double nx = ey * vz - ez * vy, ny = ez * vx - ex * vz, nz = ex * vy - ey * vx;
            double required = 2 * f.Area * settings.AreaFloor * (1 - 1e-6);
            invalidFaces[i] = !(nx * nx + ny * ny + nz * nz >= required * required);
            if (validatePath)
            {
                double q2, q1, q0;
                ShellMath.AreaEndpoints(Output[f.A], Output[f.B], Output[f.C], a, b, c, out q2, out q1, out q0);
                pathA[i] = q2; pathB[i] = q1; pathC[i] = q0;
                invalidFaces[i] |= !(ShellMath.PathMinimum(q2, q1, q0 - 2 * f.Area * settings.AreaFloor, 1) > 0);
            }
        }
        void RecordPath(double alpha)
        {
            for (int i = 0; i < faces.Length; i++)
            {
                var f = faces[i]; double minimum = ShellMath.PathMinimum(pathA[i], pathB[i], pathC[i], alpha);
                Quality.MinimumSignedAreaRatio = Math.Min(Quality.MinimumSignedAreaRatio, (float)(minimum / (2 * f.Area)));
                if (minimum <= 0) Quality.FlippedTriangles++;
            }
        }
        double PositionEnergy(V3[] values)
        {
            double sum = 0;
            for (int i = 0; i < values.Length; i++)
            {
                sum += positionWeights[i] * ShellMath.Dot(values[i] - goals[i], values[i] - goals[i]);
                double pin = settings.Attachment * 64 * Fixed[i] / Math.Max(.01, 1 - Fixed[i]) * Measure(i);
                sum += pin * ShellMath.Dot(values[i] - Input[i], values[i] - Input[i]);
            }
            return sum;
        }
        Rotation RigidRotation(int[] ids, V3[] values)
        {
            int first = -1, second = -1; bool third = false;
            for (int j = 0; j < ids.Length; j++)
            {
                int i = ids[j]; if (!system.Pinned[i]) continue;
                if (first < 0) first = i;
                else if (second < 0 && (Input[i] - Input[first]).LengthSquared > 1e-20f) second = i;
                else if (second >= 0 && V3.Cross(Input[i] - Input[first], Input[second] - Input[first]).LengthSquared > 1e-18f) third = true;
            }
            if (third) return Rotation.Identity;
            if (first < 0) return fit.Fit(Input, values, ids, Integrated ? vertexMeasures : null).R;
            var pivot = Input[first];
            if (second < 0)
            {
                fit.Clear(); for (int j = 0; j < ids.Length; j++) fit.Add(Input[ids[j]] - pivot, values[ids[j]] - pivot, (float)Measure(ids[j]));
                return fit.Solve();
            }
            var axis = (Input[second] - pivot).Normalized; double cosine = 0, sine = 0;
            for (int j = 0; j < ids.Length; j++)
            {
                var u = Input[ids[j]] - pivot; u -= axis * V3.Dot(u, axis);
                var v = values[ids[j]] - pivot; v -= axis * V3.Dot(v, axis);
                cosine += ShellMath.Dot(u, v) * Measure(ids[j]); sine += ShellMath.Dot(axis, V3.Cross(u, v)) * Measure(ids[j]);
            }
            double angle = Math.Atan2(sine, cosine) * .5;
            return new Rotation((float)Math.Cos(angle), axis.X * (float)Math.Sin(angle), axis.Y * (float)Math.Sin(angle), axis.Z * (float)Math.Sin(angle));
        }
        void SeedRotation()
        {
            // Feasible initial guess for large proper motions. A 180-degree rotation
            // must not be reached by one straight segment through collapsed triangles.
            double mass = 0; var from = new ShellVector(); var to = new ShellVector();
            int firstPin = -1, secondPin = -1; bool noncollinearPins = false;
            for (int i = 0; i < Input.Length; i++)
            {
                if (positionWeights[i] <= 0) return;
                if (system.Pinned[i])
                {
                    if (firstPin < 0) firstPin = i;
                    else if (secondPin < 0 && (Input[i] - Input[firstPin]).LengthSquared > 1e-20f) secondPin = i;
                    else if (secondPin >= 0 && V3.Cross(Input[i] - Input[firstPin], Input[secondPin] - Input[firstPin]).LengthSquared > 1e-18f) noncollinearPins = true;
                }
                mass += positionWeights[i]; from += new ShellVector(Input[i]) * positionWeights[i]; to += new ShellVector(goals[i]) * positionWeights[i];
            }
            if (mass <= 0) return;
            var center = (from * (1 / mass)).Float(); var destination = (to * (1 / mass)).Float();
            if (noncollinearPins) return;
            if (firstPin >= 0) center = destination = Input[firstPin];
            fit.Clear();
            for (int i = 0; i < Input.Length; i++) fit.Add(Input[i] - center, goals[i] - destination, (float)positionWeights[i]);
            var rotation = fit.Solve();
            if (secondPin >= 0)
            {
                var axis = (Input[secondPin] - Input[firstPin]).Normalized; double cosine = 0, sine = 0;
                for (int i = 0; i < Input.Length; i++)
                {
                    var a = Input[i] - center; a -= axis * V3.Dot(a, axis);
                    var b = goals[i] - center; b -= axis * V3.Dot(b, axis);
                    cosine += positionWeights[i] * ShellMath.Dot(a, b); sine += positionWeights[i] * ShellMath.Dot(axis, V3.Cross(a, b));
                }
                double angle = Math.Atan2(sine, cosine) * .5;
                rotation = new Rotation((float)Math.Cos(angle), axis.X * (float)Math.Sin(angle), axis.Y * (float)Math.Sin(angle), axis.Z * (float)Math.Sin(angle));
            }
            if (Math.Abs(rotation.W) > (rigidGroups.Length > 0 ? .99999999 : .8660254)) return;
            double before = PositionEnergy(Input); double fraction = 1;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                var r = ShellMath.Fraction(rotation, fraction);
                for (int i = 0; i < Input.Length; i++) candidate[i] = system.Pinned[i] ? Input[i] : center + r.Apply(Input[i] - center) + (destination - center) * (float)fraction;
                if (Valid(candidate) && PositionEnergy(candidate) < before) break;
                fraction *= .5;
            }
            if (fraction < 1e-4) return;
            // Validate every piece of the rotation path before publishing the seed.
            Array.Copy(Input, candidate, Input.Length);
            double minimumRatio = 1;
            for (int part = 1; part <= 12; part++)
            {
                double t = fraction * part / 12; var r = ShellMath.Fraction(rotation, t);
                for (int i = 0; i < Input.Length; i++)
                {
                    accumulated[i] = system.Pinned[i] ? Input[i] : center + r.Apply(Input[i] - center) + (destination - center) * (float)t;
                    changes[i] = accumulated[i] - candidate[i];
                }
                if (!Valid(accumulated)) return;
                for (int i = 0; i < faces.Length; i++)
                {
                    var f = faces[i];
                    double q2, q1, q0;
                    ShellMath.AreaEndpoints(candidate[f.A], candidate[f.B], candidate[f.C], accumulated[f.A], accumulated[f.B], accumulated[f.C], out q2, out q1, out q0);
                    double minimum = ShellMath.PathMinimum(q2, q1, q0, 1);
                    if (!(minimum > f.Area * 2 * settings.AreaFloor)) return;
                    minimumRatio = Math.Min(minimumRatio, minimum / (f.Area * 2));
                }
                Array.Copy(accumulated, candidate, Input.Length);
            }
            if (PositionEnergy(candidate) < before) { Array.Copy(candidate, Output, Output.Length); Quality.MinimumSignedAreaRatio = (float)minimumRatio; }
        }
        static float Corner(V3 a, V3 b) => (float)Math.Acos(Math.Max(-1, Math.Min(1, ShellMath.Dot(a, b) / Math.Max(1e-30, Math.Sqrt(ShellMath.Dot(a, a) * ShellMath.Dot(b, b))))));
        void MeasureFace(int i)
        {
            var f = faces[i]; var e = Output[f.B] - Output[f.A]; var v = Output[f.C] - Output[f.A]; var w = v - e; var n = V3.Cross(e, v);
            double area = Math.Sqrt(ShellMath.Dot(n, n)), e2 = ShellMath.Dot(e, e), v2 = ShellMath.Dot(v, v), w2 = ShellMath.Dot(w, w);
            var q = new FaceQuality { Area = (float)(area * .5), Aspect = (float)(Math.Max(e2, Math.Max(v2, w2)) / Math.Max(area, 1e-30)) };
            ShellMath.Spectrum(e * (float)f.U1, e * (float)f.V1 + v * (float)f.V2, out q.Low, out q.High, out q.Shear);
            int k = i * 3;
            q.Angle = (float)Math.Max(Math.Abs(Corner(e, v) - restAngles[k]), Math.Max(Math.Abs(Corner(-e, w) - restAngles[k + 1]), Math.Abs(Corner(-v, -w) - restAngles[k + 2])));
            q.Stretch = (float)Math.Max(Math.Abs(Math.Sqrt(e2) / Math.Max(1e-20, restLengths[k]) - 1), Math.Max(Math.Abs(Math.Sqrt(v2) / Math.Max(1e-20, restLengths[k + 1]) - 1), Math.Abs(Math.Sqrt(w2) / Math.Max(1e-20, restLengths[k + 2]) - 1)));
            faceQualities[i] = q;
        }
        void MeasureHinge(int i)
        {
            var h = hinges[i]; hingeErrors[i] = (float)Math.Abs(ShellMath.Wrap(ShellMath.HingeAngle(Output[h.A], Output[h.B], Output[h.C], Output[h.D]) - h.Angle));
        }
        void Report()
        {
            Quality.MinimumArea = float.PositiveInfinity; Quality.MaximumAspect = 0;
            Quality.MinimumSingular = float.PositiveInfinity; Quality.MaximumSingular = Quality.MaximumShear = Quality.MaximumAngleError = 0;
            Quality.RigidError = 0; Metrics.MaxStretch = Metrics.ThicknessError = Metrics.VolumeError = 0;
            ShellJobs.Run(faces.Length, MaxWorkers, faceQualityJob); ShellJobs.Run(hinges.Length, MaxWorkers, hingeQualityJob);
            for (int i = 0; i < faceQualities.Length; i++)
            {
                var f = faceQualities[i]; Quality.MinimumArea = Math.Min(Quality.MinimumArea, f.Area); Quality.MaximumAspect = Math.Max(Quality.MaximumAspect, f.Aspect);
                Quality.MinimumSingular = Math.Min(Quality.MinimumSingular, f.Low); Quality.MaximumSingular = Math.Max(Quality.MaximumSingular, f.High);
                Quality.MaximumShear = Math.Max(Quality.MaximumShear, f.Shear); Quality.MaximumAngleError = Math.Max(Quality.MaximumAngleError, f.Angle); Metrics.MaxStretch = Math.Max(Metrics.MaxStretch, f.Stretch);
            }
            if (faces.Length == 0) { Quality.MinimumArea = 0; Quality.MinimumSingular = 1; }
            Quality.MeanBendingError = Quality.MaximumBendingError = 0;
            for (int i = 0; i < hingeErrors.Length; i++) { Quality.MeanBendingError += hingeErrors[i]; Quality.MaximumBendingError = Math.Max(Quality.MaximumBendingError, hingeErrors[i]); }
            Quality.MeanBendingError /= Math.Max(1, hinges.Length);
            int contacts = contactVertices.Count; double total = 0; float maximumError = 0;
            if (attachmentErrors.Length < contacts) attachmentErrors = new float[Math.Max(contacts, attachmentErrors.Length * 2)];
            for (int i = 0; i < contacts; i++)
            {
                float error = (Output[contactVertices[i]] - contactTargets[i]).Length; total += error; maximumError = Math.Max(maximumError, error); attachmentErrors[i] = error;
            }
            Quality.AttachmentMean = (float)(total / Math.Max(1, contacts));
            Quality.AttachmentP95 = contacts > 0 ? ShellMath.Select(attachmentErrors, contacts, Math.Max(0, (int)Math.Ceiling(contacts * .95) - 1)) : 0;
            Quality.AttachmentMax = maximumError; Metrics.ContactError = Quality.AttachmentMean;
            for (int i = 0; i < pairs.Length; i++) { var p = pairs[i]; Metrics.ThicknessError += (float)Math.Abs(PairVector(Output, p).Length - p.Length); }
            Metrics.ThicknessError /= Math.Max(1, pairs.Length);
            for (int g = 0; g < closedFaces.Length; g++)
            {
                double rest = SignedVolume(Input, closedFaces[g], closedVertices[g]);
                if (Math.Abs(rest) > 1e-24) Metrics.VolumeError += (float)Math.Abs(SignedVolume(Output, closedFaces[g], closedVertices[g]) / rest - 1);
            }
            Metrics.VolumeError /= Math.Max(1, closedFaces.Length); Metrics.RigidGroups = rigidGroups.Length; Metrics.PinnedRigidGroups = 0;
            for (int g = 0; g < rigidGroups.Length; g++)
            {
                var ids = rigidGroups[g]; var rigid = fit.Fit(Input, Output, ids); bool pinned = false;
                for (int i = 0; i < ids.Length; i++) { int v = ids[i]; Quality.RigidError = Math.Max(Quality.RigidError, (rigid.Apply(Input[v]) - Output[v]).Length); pinned |= system.Pinned[v]; }
                if (pinned) Metrics.PinnedRigidGroups++;
            }
        }
    }
}
