using System;
using System.Diagnostics;
using System.Threading;

namespace AutoTOT
{
    // Not a FlightTime partial, despite the filename: it declares ModelStats, named for what it measures.
    /// <summary>
    /// Cost counters for the estimator, so a slow frame can be traced to something more specific than "the
    /// estimate was slow". Not timed per step, which would cost more than the work: steps are counted with an
    /// increment, and wall time is read twice per sim. Only written when <see cref="Enabled"/>, so normal play
    /// pays one bool test per sim.
    /// </summary>
    internal static class ModelStats
    {
        /// <summary>Which tier of <c>KinematicRaw</c> produced the answer.</summary>
        internal enum Tier { Integrator, MaxRangePrecise, Failed }

        internal static bool Enabled;

        internal static int Sims;              // integrator runs started
        internal static long Steps;            // integration steps executed across those runs
        internal static double SetupMs;        // per-sim work before the step loop
        internal static double LoopMs;         // the step loop itself
        internal static int Stalls;            // runs that bailed out (returned -1)
        private static readonly int[] _tier = new int[3];

        // Per thread, because the loop can run on a worker and concurrent sims would overwrite each other's start
        // stamps. The shared totals below merge under a lock taken twice per sim, never per step.
        [ThreadStatic] private static long _setupStart;
        [ThreadStatic] private static long _loopStart;
        private static readonly object _sync = new object();

        internal static int TierCount(Tier t) => _tier[(int)t];

        internal static void SimStarted()
        {
            if (!Enabled) return;
            Interlocked.Increment(ref Sims);
            _setupStart = Stopwatch.GetTimestamp();
        }

        /// <summary>Called once the per-sim setup is done and the step loop is about to begin.</summary>
        internal static void SetupDone()
        {
            if (!Enabled) return;
            _loopStart = Stopwatch.GetTimestamp();
            double ms = (_loopStart - _setupStart) * CoordinatorProfiler.MsPerTick;
            lock (_sync) SetupMs += ms;
        }

        /// <summary>
        /// Stamp the loop start on THIS thread. The async path runs setup and loop on different threads, so the
        /// worker stamps its own start. SetupDone cannot, because its stamp is local to the main thread.
        /// </summary>
        internal static void LoopStarting()
        {
            if (!Enabled) return;
            _loopStart = Stopwatch.GetTimestamp();
        }

        /// <summary>Called when the step loop exits, however it exits.</summary>
        internal static void LoopDone(int steps)
        {
            if (!Enabled) return;
            double ms = (Stopwatch.GetTimestamp() - _loopStart) * CoordinatorProfiler.MsPerTick;
            lock (_sync) { LoopMs += ms; Steps += steps; }
        }

        internal static void Stalled()
        {
            if (!Enabled) return;
            Interlocked.Increment(ref Stalls);
        }

        /// <summary>
        /// Which tier answered last. Always written, since the anchor-slide diagnostic needs it with profiling
        /// off. Last writer wins across threads, so it only means something right after a sync estimate on the
        /// same thread (which is how <see cref="Coordinator"/> reads it). Diagnostic only.
        /// </summary>
        internal static Tier LastTier { get; private set; } = Tier.Failed;

        internal static void TierUsed(Tier t)
        {
            LastTier = t;
            if (!Enabled) return;
            Interlocked.Increment(ref _tier[(int)t]);
        }

        /// <summary>
        /// Clear the counters between profiling runs, under the lock. A worker can be inside LoopDone during a
        /// reset; without the lock its share would be lost or a double torn.
        /// </summary>
        internal static void Reset()
        {
            lock (_sync)
            {
                Sims = 0; Steps = 0; Stalls = 0;
                SetupMs = LoopMs = 0d;
                for (int i = 0; i < _tier.Length; i++) _tier[i] = 0;
            }
        }
    }
}
