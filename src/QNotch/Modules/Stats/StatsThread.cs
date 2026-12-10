namespace QNotch.Modules.Stats;

/// <summary>
/// The Stats module's own background thread: runs the sampler and the clock at their due times, one at a time. A thread-pool timer would
/// wake the pool's timer, worker and gate threads for each of the twelve samples a minute; this thread just waits for the next due time.
/// </summary>
internal sealed class StatsThread
{
    sealed class Job(Action run)
    {
        public readonly Action Run = run;
        public long Due = long.MaxValue;
    }

    readonly List<Job> _jobs = [];
    readonly AutoResetEvent _signal = new(false);

    public StatsThread() => new Thread(Loop, 256 * 1024) { IsBackground = true, Name = "QNotch stats" }.Start();

    public int Add(Action run)
    {
        lock (_jobs) { _jobs.Add(new Job(run)); return _jobs.Count - 1; }
    }

    /// <summary>Runs the job <paramref name="ms"/> from now, replacing the time it was due. Any thread.</summary>
    public void Change(int job, int ms)
    {
        lock (_jobs) _jobs[job].Due = Environment.TickCount64 + ms;
        _signal.Set();
    }

    /// <summary>From inside the job: run it again <paramref name="ms"/> from now, unless it was asked to run sooner meanwhile.</summary>
    public void Next(int job, int ms)
    {
        lock (_jobs) if (_jobs[job].Due == long.MaxValue) _jobs[job].Due = Environment.TickCount64 + ms;
    }

    void Loop()
    {
        while (true)
        {
            Job? ready = null;
            var wait = long.MaxValue;
            lock (_jobs)
            {
                var now = Environment.TickCount64;
                foreach (var j in _jobs)
                {
                    if (j.Due <= now) { ready = j; j.Due = long.MaxValue; break; }
                    if (j.Due != long.MaxValue) wait = Math.Min(wait, j.Due - now);
                }
            }
            if (ready is null)
            {
                _signal.WaitOne(wait == long.MaxValue ? Timeout.Infinite : (int)Math.Min(wait, int.MaxValue));
                continue;
            }
            try { ready.Run(); }
            catch (Exception ex) { Core.Log.Warn("Stats job failed", ex); }
        }
    }
}
