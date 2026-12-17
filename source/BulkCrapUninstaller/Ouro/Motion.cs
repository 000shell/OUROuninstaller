/*
    OUROuninstaller - animation core.
    Frames are paced by the desktop compositor (DwmFlush), so animations follow the monitor refresh rate
    without changing the system timer resolution.
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class Ease
    {
        public static double OutCubic(double t) => 1 - Math.Pow(1 - t, 3);
        public static double OutQuint(double t) => 1 - Math.Pow(1 - t, 5);
        public static double InCubic(double t) => t * t * t;
        public static double InOutCubic(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

        /// <summary>Slight overshoot, like Discord's modal pop.</summary>
        public static double OutBack(double t)
        {
            const double c1 = 1.2, c3 = c1 + 1;
            return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
        }
    }

    /// <summary>
    /// Runs animation steps on the UI thread once per compositor frame.
    /// </summary>
    internal static class Motion
    {
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();

        private sealed class Tween
        {
            public long Start;
            public double Duration;
            public Func<double, double> Ease;
            public Action<double> Step;
            public Action Done;
            public object Owner;
            public int Frames;
            public long Last;
            public double MaxGap;
            public double MaxStep;
        }

        private static readonly List<Tween> Active = new();
        private static readonly AutoResetEvent Wake = new(false);
        private static Control _ui;
        private static int _queued;

        private static readonly bool Trace = Environment.GetEnvironmentVariable("OURO_TRACE") != null;

        /// <summary>Global switch (settings / reduced motion).</summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>Multiplier for all durations (1 = normal).</summary>
        public static double Speed { get; set; } = 1.0;

        public static void Init()
        {
            if (_ui != null) return;
            _ui = new Control();
            _ui.CreateControl();
            _ = _ui.Handle;
            // Own setting instead of SystemInformation.UIEffectsEnabled: tuned PCs often turn Windows effects off
            Enabled = Environment.GetEnvironmentVariable("OURO_NO_ANIM") == null;
            new Thread(Loop) { IsBackground = true, Name = "OURO frame clock", Priority = ThreadPriority.AboveNormal }.Start();
        }

        private static void Loop()
        {
            while (true)
            {
                bool any;
                lock (Active) any = Active.Count > 0;
                if (!any)
                {
                    Wake.WaitOne();
                    continue;
                }
                // Blocks until the next composition pass; fall back to ~120 Hz sleeps if DWM is unavailable
                var f0 = Stopwatch.GetTimestamp();
                if (DwmFlush() != 0) Thread.Sleep(8);
                var fl = (Stopwatch.GetTimestamp() - f0) * 1000.0 / Stopwatch.Frequency;
                if (Trace && fl > 25) System.Diagnostics.Trace.WriteLine($"[CLOCK] t={Stopwatch.GetTimestamp()/10000 % 100000} flush {fl:F1} ms");
                if (Interlocked.Exchange(ref _queued, 1) == 0)
                {
                    _posted = Stopwatch.GetTimestamp();
                    try { _ui.BeginInvoke((Action)Tick); }
                    catch (InvalidOperationException) { _queued = 0; }
                }
            }
        }

        private static long _posted;

        private static void Tick()
        {
            var lat = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _posted)) * 1000.0 / Stopwatch.Frequency;
            if (Trace && lat > 25) System.Diagnostics.Trace.WriteLine($"[CLOCK] t={Stopwatch.GetTimestamp()/10000 % 100000} ui latency {lat:F1} ms");
            _queued = 0;
            Tween[] snapshot;
            lock (Active) snapshot = Active.ToArray();
            var now = Stopwatch.GetTimestamp();
            foreach (var t in snapshot)
            {
                var p = Math.Min(1.0, (now - t.Start) / (double)Stopwatch.Frequency * 1000.0 / t.Duration);
                if (Trace) { if (t.Last != 0) t.MaxGap = Math.Max(t.MaxGap, (now - t.Last) * 1000.0 / Stopwatch.Frequency); t.Last = now; t.Frames++; }
                var s0 = Stopwatch.GetTimestamp();
                try { t.Step(t.Ease(p)); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("[OURO] animation step failed: " + ex.Message); p = 1; }
                if (Trace) t.MaxStep = Math.Max(t.MaxStep, (Stopwatch.GetTimestamp() - s0) * 1000.0 / Stopwatch.Frequency);
                if (p >= 1)
                {
                    lock (Active) Active.Remove(t);
                    if (Trace) System.Diagnostics.Trace.WriteLine($"[OURO] anim {(t.Owner as Control)?.Name ?? t.Owner?.GetType().Name} {t.Duration:F0} ms: {t.Frames} frames, worst gap {t.MaxGap:F1} ms, worst step {t.MaxStep:F1} ms");
                    try { t.Done?.Invoke(); }
                    catch (Exception ex) { System.Diagnostics.Trace.WriteLine("[OURO] animation end failed: " + ex.Message); }
                }
            }
        }

        /// <summary>
        /// Animates from 0 to 1 over <paramref name="ms"/>. A new animation with the same owner replaces the old one
        /// (the old one's Done is not called). When animations are disabled the last frame runs immediately.
        /// </summary>
        public static void Run(object owner, double ms, Func<double, double> ease, Action<double> step, Action done = null)
        {
            if (owner != null) Cancel(owner);
            if (!Enabled || _ui == null || ms <= 0)
            {
                step(1);
                done?.Invoke();
                return;
            }
            var t = new Tween { Start = Stopwatch.GetTimestamp(), Duration = ms * Speed, Ease = ease, Step = step, Done = done, Owner = owner };
            step(ease(0));
            lock (Active) Active.Add(t);
            Wake.Set();
        }

        public static void Cancel(object owner)
        {
            lock (Active) Active.RemoveAll(x => ReferenceEquals(x.Owner, owner));
        }

        public static bool IsRunning(object owner)
        {
            lock (Active) return Active.Exists(x => ReferenceEquals(x.Owner, owner));
        }
    }
}
