using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using UnityEngine;

namespace FleshSqueeze.Editing
{
    public sealed partial class PaintSession
    {
        readonly List<PaintSession> groupMembers = new List<PaintSession>();
        History groupHistory;
        bool groupDispatch, groupAnchor;
        Vector3 groupHit, groupNormal;
        Func<Camera, V3, bool> groupVisibility;
        Dictionary<string, SelectionSessions.Entry> groupGestureBefore;
        int groupSpatialStamp;
        History SelectionHistory => groupHistory ?? history;
        public int MeshCount => Handle == null ? 0 : groupMembers.Count + 1;

        public IEnumerable<PaintSession> Members
        {
            get
            {
                if (Handle != null)
                    yield return this;
                foreach (var member in groupMembers)
                    yield return member;
            }
        }

        public void BeginSelection(IEnumerable<MeshLocator> meshes, bool live)
        {
            var locators = meshes.ToArray();
            if (locators.Length == 0)
                throw new InvalidOperationException("当前细分模式没有可编辑网格");
            var owners = new HashSet<string>();
            var renderers = new HashSet<int>();
            try
            {
                BeginMesh(locators[0], live, engine.State.Targets.Find(t => t.Mesh.Key == locators[0].Key));
                Gesture = 1;
                owners.Add(locators[0].Owner);
                renderers.Add(Handle.Renderer.GetInstanceID());
                if (locators.Length == 1)
                    return;
                groupHistory = new History
                {
                    MaxBytes = history.MaxBytes
                };
                for (int i = 1; i < locators.Length; i++)
                {
                    var entry = engine.Catalog.Resolve(locators[i]);
                    if (entry == null || !renderers.Add(entry.Renderer.GetInstanceID()))
                        throw new InvalidOperationException("编辑组网格未解析或重复，整组编辑未开始");
                    var member = new PaintSession(engine, groupHistory, Sessions);
                    groupMembers.Add(member);
                    // One pause lease per character; multiple nested leases would restore stale animation state.
                    member.BeginMesh(locators[i], live || !owners.Add(locators[i].Owner), engine.State.Targets.Find(t => t.Mesh.Key == locators[i].Key));
                    member.Gesture = 1;
                    member.groupVisibility = GroupVisible;
                }

                groupVisibility = GroupVisible;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        Dictionary<string, SelectionSessions.Entry> GroupSnapshot()
        {
            var result = new Dictionary<string, SelectionSessions.Entry>();
            foreach (var member in Members)
                result.Add(member.SelectionKey, member.State.Copy());
            return result;
        }

        bool GroupCommand(Action<PaintSession> command, string label)
        {
            if (groupMembers.Count == 0 || groupDispatch)
                return false;
            ReleasePointer();
            var before = GroupSnapshot();
            groupDispatch = true;
            try
            {
                foreach (var member in Members)
                    command(member);
                Sessions.ChangeMany(before, GroupSnapshot(), history, label);
            }
            catch
            {
                Sessions.RestorePartial(before);
                throw;
            }
            finally
            {
                groupHistory.Clear();
                groupDispatch = false;
            }

            return true;
        }

        void CopyGroupTools(PaintSession member)
        {
            member.Gesture = Gesture;
            member.SelectionOperation = SelectionOperation;
            member.Mirror = Mirror;
            member.BackFaces = BackFaces;
            member.ConnectedOnly = ConnectedOnly;
            member.Sphere = Sphere;
            member.Radius = Radius;
            member.HalfDepth = HalfDepth;
            member.FollowRadius = FollowRadius;
            member.Falloff = Falloff;
        }

        void ProcessGroup(Camera camera, AuthorInput input)
        {
            if (camera == null)
                return;
            foreach (var member in groupMembers)
                CopyGroupTools(member);
            if (Members.Any(p => !p.SynchronizeField() || p.SelectionStale))
            {
                ReleasePointer();
                Issue = "编辑组中有网格或选区已失配，请清空选区或重新进入编辑";
                return;
            }

            Freeze();
            int stamp = 17;
            foreach (var member in Members)
            {
                member.EnsureSpatial();
                stamp = unchecked(stamp * 31 + member.spatialRevision);
            }

            if (stamp != groupSpatialStamp)
            {
                foreach (var member in Members)
                    member.visibilitySpatial = -1;
                groupSpatialStamp = stamp;
            }

            float nearest = float.PositiveInfinity;
            Vector3 anchor = Vector3.zero, normal = Vector3.forward;
            var ray = camera.ScreenPointToRay(input.Position);
            foreach (var member in Members)
            {
                Geometry.SurfaceHit hit;
                if (!member.Pick(camera, input.Position, out hit))
                    continue;
                float distance = Vector3.Dot(member.HitWorld - ray.origin, ray.direction);
                if (distance < nearest)
                {
                    nearest = distance;
                    anchor = member.HitWorld;
                    normal = member.HitNormal;
                }
            }

            foreach (var member in Members)
            {
                member.groupAnchor = nearest < float.PositiveInfinity;
                member.groupHit = anchor;
                member.groupNormal = normal;
            }

            if (input.Down && !input.Control && !input.Blocked)
                groupGestureBefore = GroupSnapshot();
            try
            {
                foreach (var member in Members)
                    member.ProcessInput(camera, input);
                if (input.Control || input.Blocked)
                    groupGestureBefore = null;
                else if (groupGestureBefore != null && (input.Up || Gesture == 0 && input.Down))
                {
                    Sessions.ChangeMany(groupGestureBefore, GroupSnapshot(), history, "整组视口选区");
                    groupGestureBefore = null;
                }
            }
            catch
            {
                if (groupGestureBefore != null)
                    Sessions.RestorePartial(groupGestureBefore);
                ReleasePointer();
                throw;
            }
            finally
            {
                groupHistory.Clear();
            }
        }

        bool GroupVisible(Camera camera, V3 point)
        {
            var screen = camera.WorldToScreenPoint(Runtime.MeshData.V(point));
            var ray = camera.ScreenPointToRay(screen);
            float depth = Vector3.Dot(Runtime.MeshData.V(point) - ray.origin, ray.direction);
            float tolerance = Math.Max(1e-5f, Radius * .002f);
            foreach (var member in Members)
            {
                var inverse = member.Handle.Renderer.transform.worldToLocalMatrix;
                var hit = member.Handle.PickBvh.Ray(Runtime.MeshData.V(inverse.MultiplyPoint3x4(ray.origin)), Runtime.MeshData.V(inverse.MultiplyVector(ray.direction).normalized), true);
                if (hit.Valid)
                {
                    var worldHit = member.Handle.Renderer.transform.TransformPoint(Runtime.MeshData.V(hit.Position));
                    if (Vector3.Dot(worldHit - ray.origin, ray.direction) < depth - tolerance)
                        return false;
                }
            }

            return true;
        }

        void EndGroup()
        {
            foreach (var member in groupMembers)
                member.Dispose();
            groupMembers.Clear();
            groupHistory?.Clear();
            groupHistory = null;
            groupVisibility = null;
            groupGestureBefore = null;
            groupAnchor = groupDispatch = false;
        }
    }
}
