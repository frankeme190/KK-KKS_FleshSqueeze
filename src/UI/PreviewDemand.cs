using FleshSqueeze.Runtime;

namespace FleshSqueeze.UI
{
    public sealed class PreviewDemand
    {
        MeshHandle handle;

        public void Synchronize(Engine engine, bool visible, bool collapsed, bool author, bool enabled, bool modal, bool subdivision, string binding)
        {
            bool active = visible && !collapsed && !author && enabled;
            engine.InspectBinding = active && !modal && !subdivision ? binding : null;
            if (!active || modal)
                Clear();
        }

        public void Use(MeshHandle next, bool pick)
        {
            if (handle != next)
                Clear();
            handle = next;
            if (handle != null)
            {
                handle.PickNeeded = pick;
                handle.DisplayNeeded = pick || !handle.NativePreview;
            }
        }

        public void Clear()
        {
            if (handle != null)
                handle.PickNeeded = handle.DisplayNeeded = false;
            handle = null;
        }
    }
}
