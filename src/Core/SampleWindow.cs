using System;

namespace FleshSqueeze.Core
{
    public sealed class SampleWindow
    {
        readonly double[] values = new double[600], sorted = new double[600];
        int next, count;
        public int Count
        {
            get
            {
                return count;
            }
        }

        public double Peak { get; private set; }

        public void Add(double milliseconds)
        {
            values[next] = milliseconds;
            next = (next + 1) % values.Length;
            count = Math.Min(count + 1, values.Length);
            Peak = Math.Max(Peak, milliseconds);
        }

        public string Report()
        {
            if (count == 0)
                return "无样本";
            Array.Copy(values, sorted, count);
            Array.Sort(sorted, 0, count);
            double sum = 0;
            for (int i = 0; i < count; i++)
                sum += sorted[i];
            return "n=" + count + " 均值 " + (sum / count).ToString("F3") + " / p95 " + sorted[(int)Math.Ceiling(count * .95) - 1].ToString("F3") + " / p99 " + sorted[(int)Math.Ceiling(count * .99) - 1].ToString("F3") + " / 峰值 " + Peak.ToString("F3") + " ms";
        }

        public void Clear()
        {
            next = count = 0;
            Peak = 0;
        }
    }
}
