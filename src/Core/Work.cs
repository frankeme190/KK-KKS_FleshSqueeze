using System;
using System.Collections.Generic;
using System.Threading;

namespace FleshSqueeze.Core
{
    // The same job contract runs on KK's CLR 2 and KKS's TPL. No Unity API is
    // accessed by worker threads; results publish only after completion.
    public sealed class WorkItem<T>
    {
#if KK
        readonly object gate = new object();
        bool completed;
        T value;
        Exception error;
        internal WorkItem(Func<T> action)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                T result = default(T);
                Exception failure = null;
                try { result = action(); }
                catch (Exception ex) { failure = ex; }
                lock (gate)
                {
                    value = result;
                    error = failure;
                    completed = true;
                    Monitor.PulseAll(gate);
                }
            });
        }
        internal WorkItem(T result) { value = result; completed = true; }
        public bool IsCompleted { get { lock (gate) return completed; } }
        public T GetResult()
        {
            lock (gate)
            {
                while (!completed) Monitor.Wait(gate);
                if (error != null) throw new InvalidOperationException("Background work failed", error);
                return value;
            }
        }
#else
        readonly System.Threading.Tasks.Task<T> task;
        internal WorkItem(Func<T> action)
        {
            task = System.Threading.Tasks.Task.Run(action);
            task.ContinueWith(t =>
            {
                var observed = t.Exception;
            }, System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
        }

        internal WorkItem(T result)
        {
            task = System.Threading.Tasks.Task.FromResult(result);
        }

        public bool IsCompleted
        {
            get
            {
                return task.IsCompleted;
            }
        }

        public T GetResult()
        {
            return task.GetAwaiter().GetResult();
        }
#endif
    }

    public sealed class WorkOptions
    {
#if KK
        public int MaxDegreeOfParallelism = -1;
#else
        internal readonly System.Threading.Tasks.ParallelOptions Native = new System.Threading.Tasks.ParallelOptions();
        public int MaxDegreeOfParallelism
        {
            get
            {
                return Native.MaxDegreeOfParallelism;
            }

            set
            {
                Native.MaxDegreeOfParallelism = value;
            }
        }
#endif
    }

    public static class Work
    {
        public static WorkItem<T> Start<T>(Func<T> action)
        {
            return new WorkItem<T>(action);
        }

        public static WorkItem<T> Start<T>(Func<T> action, WorkCancellation cancellation)
        {
            return Start(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                return action();
            });
        }

        public static WorkItem<T> FromResult<T>(T value)
        {
            return new WorkItem<T>(value);
        }

        public static void For(int start, int end, Action<int> action)
        {
            For(start, end, new WorkOptions(), action);
        }

        public static void For(int start, int end, WorkOptions options, Action<int> action)
        {
#if KK
            int workers = Math.Min(end - start, options.MaxDegreeOfParallelism > 0 ? options.MaxDegreeOfParallelism : Environment.ProcessorCount);
            if (workers <= 1) { for (int i = start; i < end; i++) action(i); return; }
            var gate = new object();
            int remaining = workers - 1;
            Exception failure = null;
            for (int w = 1; w < workers; w++)
            {
                int first = start + (end - start) * w / workers, last = start + (end - start) * (w + 1) / workers;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { for (int i = first; i < last; i++) action(i); }
                    catch (Exception ex) { lock (gate) { if (failure == null) failure = ex; } }
                    finally { lock (gate) { remaining--; Monitor.PulseAll(gate); } }
                });
            }
            try { for (int i = start; i < start + (end - start) / workers; i++) action(i); }
            catch (Exception ex) { lock (gate) { if (failure == null) failure = ex; } }
            lock (gate)
            {
                while (remaining != 0) Monitor.Wait(gate);
                if (failure != null) throw new InvalidOperationException("Parallel work failed", failure);
            }
#else
            System.Threading.Tasks.Parallel.For(start, end, options.Native, action);
#endif
        }
    }

    public sealed class WorkCancellationSource : IDisposable
    {
        internal volatile bool Cancelled;
        public WorkCancellation Token
        {
            get
            {
                return new WorkCancellation(this);
            }
        }

        public void Cancel()
        {
            Cancelled = true;
        }

        public void Dispose()
        {
        }
    }

    public struct WorkCancellation
    {
        readonly WorkCancellationSource source;
        internal WorkCancellation(WorkCancellationSource value)
        {
            source = value;
        }

        public void ThrowIfCancellationRequested()
        {
            if (source != null && source.Cancelled)
                throw new InvalidOperationException("Operation cancelled");
        }
    }

    public sealed class OrderedSet<T> : IEnumerable<T>
    {
        readonly SortedDictionary<T, byte> values = new SortedDictionary<T, byte>();
        public int Count
        {
            get
            {
                return values.Count;
            }
        }

        public void Add(T value)
        {
            values[value] = 0;
        }

        public bool Contains(T value)
        {
            return values.ContainsKey(value);
        }

        public IEnumerator<T> GetEnumerator()
        {
            return values.Keys.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    public sealed class ComparisonComparer<T> : IComparer<T>
    {
        readonly Comparison<T> comparison;
        public ComparisonComparer(Comparison<T> value)
        {
            comparison = value;
        }

        public int Compare(T first, T second)
        {
            return comparison(first, second);
        }
    }
}
