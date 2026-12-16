using System.Runtime.InteropServices;

namespace FleshSqueeze.Backends
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Int2
    {
        public int x, y;
        public Int2(int first, int count)
        {
            x = first;
            y = count;
        }
    }
}
