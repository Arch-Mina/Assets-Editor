using System;
using System.Threading;

namespace Assets_Editor.Editor.Import
{
    internal sealed class CompareProgress
    {
        private readonly IProgress<int> _progress;
        private long _total;
        private long _done;
        private int _lastPercent = -1;

        public CompareProgress(long total, IProgress<int> progress)
        {
            _total = Math.Max(1, total);
            _progress = progress;
        }

        public void AddWork(long extra)
        {
            if (extra > 0)
                Interlocked.Add(ref _total, extra);
        }

        public void Tick()
        {
            long current = Interlocked.Increment(ref _done);
            long total = Math.Max(1, Interlocked.Read(ref _total));
            int percent = (int)Math.Min(99, current * 100 / total);
            int previous = Volatile.Read(ref _lastPercent);
            if (percent <= previous)
                return;
            if (Interlocked.CompareExchange(ref _lastPercent, percent, previous) != previous)
                return;
            _progress?.Report(percent);
        }
    }
}
