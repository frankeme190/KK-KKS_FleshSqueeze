using System;
using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleTreeBuilder
    {
        private readonly Transform _root;
        private readonly Dictionary<string, JiggleBoneSettings> _settings;
        private readonly JiggleAnimatedPoseSnapshot _snapshot;
        private readonly Dictionary<Transform, JiggleBoneMode> _modes = new Dictionary<Transform, JiggleBoneMode>();
        private readonly Dictionary<Transform, JiggleBoneGeometry> _geometry = new Dictionary<Transform, JiggleBoneGeometry>();

        public JiggleTreeBuilder(
            Transform root,
            Dictionary<string, JiggleBoneSettings> settings,
            JiggleAnimatedPoseSnapshot snapshot)
        {
            _root = root;
            _settings = settings;
            _snapshot = snapshot;
        }

        public void Build(
            List<JiggleParticle> particles,
            Dictionary<Transform, JiggleParticle> particlesByBone,
            Dictionary<Transform, JiggleBoneGeometry> geometryByBone)
        {
            particles.Clear();
            particlesByBone.Clear();
            geometryByBone.Clear();
            _modes.Clear();
            _geometry.Clear();
            if (_root == null)
                return;

            Initialize(_root);
            ClassifyTree();
            ConfigureTailDescriptors();
            CopyGeometry(geometryByBone);
            List<Transform> roots = new List<Transform>();
            CollectSimulationRoots(_root, roots);
            for (int i = 0; i < roots.Count; i++)
                BuildParticles(roots[i], null, particles, particlesByBone);
        }

        private void Initialize(Transform bone)
        {
            _modes[bone] = JiggleBoneMode.None;
            JiggleBoneSettings settings = GetSourceSettings(bone);
            _geometry[bone] = new JiggleBoneGeometry(_root, bone, settings, _snapshot);
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i);
                if (!IsProxy(child))
                    Initialize(child);
            }
        }

        private void ClassifyTree()
        {
            List<Transform> transforms = new List<Transform>();
            List<JiggleTopologyNode> nodes = new List<JiggleTopologyNode>();
            List<int> roots = new List<int>();
            CollectTopology(_root, transforms, nodes, roots, true);
            JiggleBoneMode[] modes = JiggleTopology.Classify(nodes, roots);
            for (int i = 0; i < transforms.Count; i++)
                SetMode(transforms[i], modes[i]);
        }

        private void CollectTopology(
            Transform bone,
            List<Transform> transforms,
            List<JiggleTopologyNode> nodes,
            List<int> roots,
            bool isRoot)
        {
            int index = transforms.Count;
            transforms.Add(bone);
            if (isRoot)
                roots.Add(index);
            List<Transform> children = CollectChildren(bone);
            JiggleTopologyNode node = new JiggleTopologyNode
            {
                Enabled = IsEnabled(bone),
                Head = _snapshot.RootWorldToLocalMatrix.MultiplyPoint3x4(_snapshot.GetPosition(bone)),
                Children = new int[children.Count]
            };
            nodes.Add(node);
            for (int i = 0; i < children.Count; i++)
            {
                node.Children[i] = transforms.Count;
                CollectTopology(children[i], transforms, nodes, roots, false);
            }
        }

        private void BuildParticles(
            Transform bone,
            JiggleParticle lastParticle,
            List<JiggleParticle> particles,
            Dictionary<Transform, JiggleParticle> particlesByBone)
        {
            JiggleBoneMode mode = _modes[bone];
            bool isStatic = !IsEnabled(bone);
            JiggleBoneSettings source = GetSourceSettings(bone);
            JiggleBoneSettings effective = isStatic ? CreateStaticSettings(bone) : source;
            JiggleBoneGeometry geometry = _geometry[bone];

            if (mode == JiggleBoneMode.Normal)
            {
                JiggleParticle particle = Create(bone, geometry, source, effective, JiggleParticleType.Normal, mode, isStatic, lastParticle);
                particles.Add(particle);
                particlesByBone[bone] = particle;
                lastParticle = particle;
            }
            else if (mode == JiggleBoneMode.Root)
            {
                JiggleParticle back = Create(bone, geometry, source, StaticSettings(1f), JiggleParticleType.BackProject, mode, true, null);
                particles.Add(back);
                JiggleParticle particle = Create(bone, geometry, source, effective, JiggleParticleType.Normal, mode, isStatic, back);
                particles.Add(particle);
                particlesByBone[bone] = particle;
                lastParticle = particle;
            }
            else if (mode == JiggleBoneMode.Tip)
            {
                JiggleParticle particle = Create(bone, geometry, source, effective, JiggleParticleType.Normal, mode, isStatic, lastParticle);
                particles.Add(particle);
                particlesByBone[bone] = particle;
                JiggleParticle tip = Create(bone, geometry, source, effective, JiggleParticleType.ForwardProject, mode, isStatic, particle);
                particles.Add(tip);
                return;
            }
            else if (mode == JiggleBoneMode.Solo)
            {
                JiggleParticle back = Create(bone, geometry, source, StaticSettings(1f), JiggleParticleType.BackProject, mode, true, null);
                particles.Add(back);
                JiggleParticle particle = Create(bone, geometry, source, effective, JiggleParticleType.Normal, mode, isStatic, back);
                particles.Add(particle);
                particlesByBone[bone] = particle;
                JiggleParticle tip = Create(bone, geometry, source, effective, JiggleParticleType.ForwardProject, mode, isStatic, particle);
                particles.Add(tip);
                return;
            }

            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i);
                if (!IsProxy(child) && _modes[child] != JiggleBoneMode.None)
                    BuildParticles(child, lastParticle, particles, particlesByBone);
            }
        }

        private JiggleParticle Create(
            Transform bone,
            JiggleBoneGeometry geometry,
            JiggleBoneSettings source,
            JiggleBoneSettings effective,
            JiggleParticleType type,
            JiggleBoneMode mode,
            bool isStatic,
            JiggleParticle parent)
        {
            JiggleParticle particle = new JiggleParticle(
                _root, bone, geometry, source, effective, type, mode, isStatic, _snapshot);
            particle.SetParent(parent);
            particle.ReadAnimated(true);
            return particle;
        }

        private void CollectSimulationRoots(Transform bone, List<Transform> roots)
        {
            JiggleBoneMode mode = _modes[bone];
            if (mode == JiggleBoneMode.Root || mode == JiggleBoneMode.Solo)
                roots.Add(bone);
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i);
                if (!IsProxy(child))
                    CollectSimulationRoots(child, roots);
            }
        }

        private void ConfigureTailDescriptors()
        {
            foreach (KeyValuePair<Transform, JiggleBoneGeometry> pair in _geometry)
            {
                Transform bone = pair.Key;
                List<Transform> simulationChildren = new List<Transform>();
                CollectTailSimulationChildren(bone, simulationChildren);
                pair.Value.ConfigureTailDescriptor(simulationChildren);
            }
        }

        private void CollectTailSimulationChildren(Transform bone, List<Transform> children)
        {
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i);
                JiggleBoneMode mode;
                if (IsProxy(child) || !_modes.TryGetValue(child, out mode) || mode == JiggleBoneMode.None)
                    continue;
                if (mode == JiggleBoneMode.Merge)
                    CollectTailSimulationChildren(child, children);
                else
                    children.Add(child);
            }
        }

        private void CopyGeometry(Dictionary<Transform, JiggleBoneGeometry> destination)
        {
            foreach (KeyValuePair<Transform, JiggleBoneGeometry> pair in _geometry)
                destination[pair.Key] = pair.Value;
        }

        private JiggleBoneSettings CreateStaticSettings(Transform bone)
        {
            Transform current = bone;
            while (current != null)
            {
                JiggleBoneSettings settings;
                if (_settings.TryGetValue(Path(current), out settings) && settings != null && settings.Enabled)
                    return StaticSettings(settings.Blend);
                current = current.parent;
            }
            return StaticSettings(1f);
        }

        private static JiggleBoneSettings StaticSettings(float blend)
        {
            return new JiggleBoneSettings
            {
                Enabled = false,
                RootElasticity = 1f,
                AngleElasticity = 1f,
                LengthElasticity = 1f,
                ElasticitySoften = 0f,
                Gravity = 0f,
                Blend = blend,
                AirDrag = 0f,
                Friction = 1f,
                CollisionRadius = 0.1f
            };
        }

        private JiggleBoneSettings GetSourceSettings(Transform bone)
        {
            JiggleBoneSettings settings;
            if (_settings.TryGetValue(Path(bone), out settings) && settings != null)
                return settings;
            return new JiggleBoneSettings();
        }

        private bool IsEnabled(Transform bone)
        {
            JiggleBoneSettings settings;
            return _settings.TryGetValue(Path(bone), out settings) && settings != null && settings.Enabled;
        }

        private void SetMode(Transform bone, JiggleBoneMode mode)
        {
            _modes[bone] = mode;
            JiggleBoneSettings settings;
            if (_settings.TryGetValue(Path(bone), out settings) && settings != null)
                settings.Mode = mode;
        }

        private string Path(Transform bone)
        {
            return JiggleStudioAdapter.CanonicalPath(_root, bone);
        }

        private static bool IsProxy(Transform transform)
        {
            return transform != null && transform.GetComponent<JiggleProxyMarker>() != null;
        }

        private static List<Transform> CollectChildren(Transform bone)
        {
            List<Transform> result = new List<Transform>();
            for (int i = 0; i < bone.childCount; i++)
            {
                Transform child = bone.GetChild(i);
                if (!IsProxy(child))
                    result.Add(child);
            }
            return result;
        }
    }
}
