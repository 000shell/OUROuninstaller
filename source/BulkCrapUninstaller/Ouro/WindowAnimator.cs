/*
    OUROuninstaller - window open/close animations.
    Every Form shown on the UI thread is caught by a WH_CALLWNDPROC hook (WM_SHOWWINDOW), kept invisible
    while a snapshot of it "pops" in (scale 0.94 -> 1 with a light overshoot, fade in), then revealed.
    Closing windows leave a snapshot that shrinks and fades out. The real window is never moved or resized.
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class WindowAnimator
    {
        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        private struct CWPSTRUCT { public IntPtr lParam, wParam; public int message; public IntPtr hwnd; }

        private const int WH_CALLWNDPROC = 4, WM_SHOWWINDOW = 0x18;
        private static HookProc _proc; // keep the delegate alive
        private static IntPtr _hook;
        private static readonly HashSet<Form> Seen = new();

        public const double OpenMs = 210, CloseMs = 150;

        public static void Install()
        {
            if (_hook != IntPtr.Zero) return;
            _proc = HookCallback;
            _hook = SetWindowsHookEx(WH_CALLWNDPROC, _proc, IntPtr.Zero, GetCurrentThreadId());
        }

        private static IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var msg = Marshal.PtrToStructure<CWPSTRUCT>(lParam);
                // lParam == 0: shown by ShowWindow (not by a parent being restored)
                if (msg.message == WM_SHOWWINDOW && msg.wParam != IntPtr.Zero && msg.lParam == IntPtr.Zero)
                {
                    try
                    {
                        if (Control.FromHandle(msg.hwnd) is Form f) OnShowing(f);
                    }
                    catch (Exception ex) { Trace.WriteLine("[OURO] show hook: " + ex.Message); }
                }
            }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        private static bool Skip(Form f) =>
            !Motion.Enabled || f is LayeredOverlay || ReferenceEquals(f.Tag, OuroUi.NoAnimTag)
            || f.WindowState == FormWindowState.Minimized || f.IsMdiChild
            || f.GetType().Name == "OverlaySplashScreen"; // covers the main window, which animates itself

        private static void OnShowing(Form f)
        {
            OuroUi.ApplyTheme(f);
            if (!Seen.Add(f))
            {
                // Shown again after being hidden: plain fade
                if (!Skip(f)) Fade(f);
                return;
            }
            f.Disposed += (s, e) => Seen.Remove(f);
            f.FormClosing += OnClosing;
            f.FormClosed += OnClosed;
            if (Skip(f) || OuroUi.SkipNextPop(f)) return;

            f.Opacity = 0;
            var started = false;
            var t0 = Stopwatch.GetTimestamp();
            void Start()
            {
                if (started || f.IsDisposed) return;
                started = true;
                Trace.WriteLine($"[OURO] pop {f.Name} starts {(Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency:F0} ms after show");
                PopIn(f);
            }
            // Start once the queue is idle: the first frames would otherwise compete with the window's own startup work
            f.Shown += (s, e) =>
            {
                void OnIdle(object o, EventArgs a) { Application.Idle -= OnIdle; Start(); }
                Application.Idle += OnIdle;
            };
            // Safety net: never leave a window invisible
            var guard = new Timer { Interval = 700 };
            guard.Tick += (s, e) =>
            {
                guard.Dispose();
                if (!started && !f.IsDisposed) { started = true; f.Opacity = 1; }
            };
            guard.Start();
        }

        private static void Fade(Form f)
        {
            f.Opacity = 0;
            Motion.Run(f, OpenMs * 0.7, Ease.OutCubic, t => { if (!f.IsDisposed) f.Opacity = Math.Max(0.01, t); },
                () => { if (!f.IsDisposed) f.Opacity = 1; });
        }

        private static void PopIn(Form f)
        {
            f.Update();
            var shot = Snapshot.Capture(f.Handle, true);
            if (shot == null) { f.Opacity = 1; return; }
            var bounds = Snapshot.VisibleBounds(f.Handle);
            const int pad = 0;
            var overlay = new LayeredOverlay(shot, bounds, pad);
            if (bounds.Width * bounds.Height > 400_000)
            {
                // Scaling a big snapshot every frame is too slow; fade in while rising a few pixels instead
                overlay.Render(1, 0);
                Motion.Run(f, OpenMs, Ease.OutCubic,
                    p => overlay.Present(new Point(0, (int)Math.Round(14 * (1 - p))), Math.Min(1, p * 1.4)),
                    () =>
                    {
                        if (!f.IsDisposed) f.Opacity = 1;
                        if (!f.IsDisposed) f.BeginInvoke((Action)overlay.Dispose);
                        else overlay.Dispose();
                    });
                return;
            }
            overlay.Render(0.94, 0);
            Motion.Run(f, OpenMs, t => t, p =>
            {
                var scale = 0.94 + 0.06 * Ease.OutBack(p);
                overlay.Render(Math.Min(scale, 1.012), Ease.OutCubic(Math.Min(1, p * 1.6)));
            }, () =>
            {
                if (!f.IsDisposed) f.Opacity = 1;
                // Let the real window paint before the overlay goes away
                if (!f.IsDisposed) f.BeginInvoke((Action)overlay.Dispose);
                else overlay.Dispose();
            });
        }

        private static readonly Dictionary<Form, (Bitmap shot, Rectangle bounds)> Closing = new();

        private static void OnClosing(object sender, FormClosingEventArgs e)
        {
            var f = (Form)sender;
            if (e.Cancel || !Motion.Enabled || Skip(f) || f == OuroUi.MainForm || !f.Visible || f.Opacity < 0.99) return;
            // The whole app is going away: no ghost fades left on screen
            if (e.CloseReason is CloseReason.ApplicationExitCall or CloseReason.FormOwnerClosing or CloseReason.WindowsShutDown
                || EntryPoint.IsRestarting || OuroUi.MainForm is { IsDisposed: true } or { Disposing: true }) return;
            var shot = Snapshot.Capture(f.Handle, true);
            if (shot == null) return;
            if (Closing.Remove(f, out var old)) old.shot.Dispose();
            Closing[f] = (shot, Snapshot.VisibleBounds(f.Handle));
        }

        private static void OnClosed(object sender, FormClosedEventArgs e)
        {
            var f = (Form)sender;
            if (!Closing.Remove(f, out var c)) return;
            var overlay = new LayeredOverlay(c.shot, c.bounds);
            overlay.Render(1, 1);
            Motion.Run(overlay, CloseMs, Ease.InCubic, p => overlay.Render(1 - 0.05 * p, 1 - p), overlay.Dispose);
        }
    }
}
