using System;
using System.Threading;

namespace FleshSqueeze.Geometry
{
    // Persistent bounded workers avoid a Task/closure per triangle, per iteration.
    // No Unity API is called here. Dispatch is serialized across solver instances.
    internal static class ShellJobs
    {
        sealed class Lane
        {
            public readonly AutoResetEvent Start = new AutoResetEvent(false);
            public readonly AutoResetEvent Done = new AutoResetEvent(false);
            public readonly int Index;
            public Exception Error;
            public Lane(int index)
            {
                Index = index;
                var thread = new Thread(Loop) { IsBackground = true, Name = "FleshSqueeze Shell " + index };
                thread.Start();
            }
            void Loop()
            {
                for (;;)
                {
                    Start.WaitOne(); Error = null;
                    try { for (int i = count * Index / workers; i < count * (Index + 1) / workers; i++) action(i); }
                    catch (Exception e) { Error = e; }
                    finally { Done.Set(); }
                }
            }
        }
        static readonly object gate = new object();
        static Lane[] lanes;
        static int count, workers;
        static Action<int> action;
        public static void Run(int length, int requested, Action<int> job)
        {
            int number = Math.Min(8, Math.Min(Math.Max(1, requested), Math.Max(1, length / 256)));
            if (number <= 1) { for (int i = 0; i < length; i++) job(i); return; }
            lock (gate)
            {
                if (lanes == null)
                {
                    lanes = new Lane[7];
                    for (int i = 0; i < lanes.Length; i++) lanes[i] = new Lane(i + 1);
                }
                count = length; workers = number; action = job;
                for (int i = 0; i < number - 1; i++) lanes[i].Start.Set();
                Exception error = null;
                try { for (int i = 0; i < length / number; i++) job(i); }
                catch (Exception e) { error = e; }
                // Always join every lane before propagating an error or replacing dispatch data.
                for (int i = 0; i < number - 1; i++) { lanes[i].Done.WaitOne(); if (lanes[i].Error != null) error = lanes[i].Error; }
                action = null;
                if (error != null) throw new InvalidOperationException("Shell local projection failed", error);
            }
        }
    }
}
