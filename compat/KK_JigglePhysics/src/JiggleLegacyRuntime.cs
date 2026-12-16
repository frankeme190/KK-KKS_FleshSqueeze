using System;
using System.Diagnostics;
using System.Threading;

namespace KksJigglePhysics
{
    internal static class JiggleStopwatchCompat
    {
        public static void Restart(this Stopwatch watch) { watch.Reset(); watch.Start(); }
    }

    // Reusable numeric-range workers for KK's CLR 2.0, without a TPL dependency.
    internal sealed class JiggleParallelOptions
    {
        public int MaxDegreeOfParallelism = 1;
        internal readonly object RunGate = new object();
        internal readonly object CompletionGate = new object();
        internal readonly JiggleRangeWorker[] Workers = new JiggleRangeWorker[7];
        internal int Pending;
        internal Exception Failure;
    }

    internal sealed class JiggleRangeWorker
    {
        private readonly JiggleParallelOptions _owner;
        internal readonly WaitCallback Callback;
        internal Action<int> Action;
        internal int Start, End;

        internal JiggleRangeWorker(JiggleParallelOptions owner)
        {
            _owner = owner;
            Callback = Run;
        }

        private void Run(object ignored)
        {
            try { for (int i = Start; i < End; i++) Action(i); }
            catch (Exception error)
            {
                lock (_owner.CompletionGate) { if (_owner.Failure == null) _owner.Failure = error; }
            }
            finally
            {
                Action = null;
                lock (_owner.CompletionGate)
                {
                    _owner.Pending--;
                    Monitor.PulseAll(_owner.CompletionGate);
                }
            }
        }
    }

    internal static class JiggleParallel
    {
        public static void For(int start, int end, JiggleParallelOptions options, Action<int> action)
        {
            if (action == null) throw new ArgumentNullException("action");
            if (end <= start) return;
            int count = end - start;
            int workerCount = Math.Min(count, Math.Max(1, Math.Min(8, options.MaxDegreeOfParallelism)));
            if (workerCount == 1) { for (int i = start; i < end; i++) action(i); return; }
            lock (options.RunGate)
            {
                lock (options.CompletionGate) { options.Failure = null; options.Pending = workerCount - 1; }
                for (int worker = 1; worker < workerCount; worker++)
                {
                    JiggleRangeWorker slot = options.Workers[worker - 1];
                    if (slot == null) options.Workers[worker - 1] = slot = new JiggleRangeWorker(options);
                    slot.Start = start + count * worker / workerCount;
                    slot.End = start + count * (worker + 1) / workerCount;
                    slot.Action = action;
                    if (!ThreadPool.QueueUserWorkItem(slot.Callback)) slot.Callback(null);
                }
                try { for (int i = start; i < start + count / workerCount; i++) action(i); }
                catch (Exception error)
                {
                    lock (options.CompletionGate) { if (options.Failure == null) options.Failure = error; }
                }
                lock (options.CompletionGate)
                {
                    while (options.Pending != 0) Monitor.Wait(options.CompletionGate);
                    if (options.Failure != null) throw new InvalidOperationException("KK Jiggle numeric worker failed.", options.Failure);
                }
            }
        }
    }
}
