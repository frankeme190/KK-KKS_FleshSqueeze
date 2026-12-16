using System.Diagnostics;

namespace KksJigglePhysics
{
    internal sealed class JigglePerformanceProfiler
    {
        private readonly Stopwatch _watch = new Stopwatch();

        public void Begin()
        {
            _watch.Reset();
            _watch.Start();
        }

        public float EndMilliseconds()
        {
            _watch.Stop();
            return (float)_watch.Elapsed.TotalMilliseconds;
        }
    }
}
