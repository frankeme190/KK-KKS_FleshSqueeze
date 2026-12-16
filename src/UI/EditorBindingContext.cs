using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;

namespace FleshSqueeze.UI
{
    // Loads can replace captured UGUI records without changing their stable IDs.
    public sealed class EditorBindingContext
    {
        public string MeshKey, TargetId, BindingId;
        DocumentState document;
        TargetRecord target;
        BindingRecord binding;
        public bool Synchronize(Engine engine)
        {
            var state = engine.State;
            var nextTarget = state.Targets.Find(t => !t.SourceOnly && t.Id == TargetId);
            if (nextTarget == null || nextTarget.Mesh.Key != MeshKey)
                nextTarget = state.Targets.Find(t => !t.SourceOnly && t.Mesh.Key == MeshKey);
            if (nextTarget == null && MeshKey != null)
            {
                var entry = engine.Catalog.Resolve(MeshKey);
                if (entry != null)
                    nextTarget = state.Targets.Find(t => !t.SourceOnly && engine.Catalog.Resolve(t.Mesh)?.Renderer == entry.Renderer);
            }

            if (nextTarget == null && (MeshKey == null || document != state && engine.Catalog.Resolve(MeshKey) == null))
                nextTarget = state.Targets.FirstOrDefault(t => !t.SourceOnly);
            var nextBinding = nextTarget == null ? null : state.Bindings.Find(b => b.Id == BindingId && b.TargetId == nextTarget.Id && Current(engine, b));
            if (nextTarget != null && nextBinding == null)
            {
                if (binding != null)
                    nextBinding = state.Bindings.Find(b => b.TargetId == nextTarget.Id && Current(engine, b) && b.Source.Key == binding.Source.Key);
                nextBinding = nextBinding ?? state.Bindings.FirstOrDefault(b => b.TargetId == nextTarget.Id && Current(engine, b));
            }

            bool changed = document != state || target != nextTarget || binding != nextBinding;
            document = state;
            target = nextTarget;
            binding = nextBinding;
            TargetId = nextTarget?.Id;
            BindingId = nextBinding?.Id;
            if (nextTarget != null)
                MeshKey = nextTarget.Mesh.Key;
            return changed;
        }

        static bool Current(Engine engine, BindingRecord b)
        {
            return b.Scope != "coordinate" || b.Coordinate == engine.Catalog.Coordinate(b.Owner);
        }
    }
}
