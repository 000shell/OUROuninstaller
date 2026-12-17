/*
    OUROuninstaller - theme switch with a crossfade.
    WinForms dark mode can only be chosen at startup, so the app restarts: the old process freezes a snapshot of
    its window on screen, starts the new process (which opens at the same place without its own intro), waits
    until the new window is visible, then fades the snapshot out and exits.
*/

using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using BulkCrapUninstaller.Properties;

namespace BulkCrapUninstaller.Ouro
{
    internal static class Handoff
    {
        public const string EnvVar = "OURO_HANDOFF";

        /// <summary>True in a process started by a theme switch (skip the main window intro).</summary>
        public static bool IsIncoming { get; } = Environment.GetEnvironmentVariable(EnvVar) == "1";

        public static void SwitchTheme(Form main, Action saveSettings, int colorMode)
        {
            Settings.Default.WindowColorMode = colorMode;
            Settings.Default.Save();
            saveSettings();

            var shot = main.WindowState == FormWindowState.Minimized ? null : Snapshot.Capture(main.Handle, true);
            LayeredOverlay overlay = null;
            if (shot != null)
            {
                overlay = new LayeredOverlay(shot, Snapshot.VisibleBounds(main.Handle));
                overlay.Render(1, 1);
            }

            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in Environment.GetCommandLineArgs().Skip(1)) psi.ArgumentList.Add(a);
            psi.Environment[EnvVar] = "1";
            psi.Environment.Remove("OURO_TEST"); // a scripted test must not replay in the new process

            EntryPoint.ReleaseInstanceLock();
            Process child;
            try { child = Process.Start(psi); }
            catch (Exception ex)
            {
                overlay?.Dispose();
                EntryPoint.ReacquireInstanceLock();
                MessageBox.Show(main, "Could not restart to apply the color mode: " + ex.Message, "OUROuninstaller");
                return;
            }

            main.Opacity = 0;
            var started = Stopwatch.StartNew();
            var poll = new Timer { Interval = 30 };
            poll.Tick += (s, e) =>
            {
                child.Refresh();
                var ready = !child.HasExited && child.MainWindowHandle != IntPtr.Zero && Native.IsWindowVisible(child.MainWindowHandle);
                if (!ready && !child.HasExited && started.ElapsedMilliseconds < 12000) return;
                poll.Dispose();
                if (child.HasExited)
                {
                    // The new process died before showing a window: keep this one instead of leaving no app open
                    overlay?.Dispose();
                    main.Opacity = 1;
                    EntryPoint.ReacquireInstanceLock();
                    MessageBox.Show(main, "Could not restart to apply the color mode (exit code " + child.ExitCode +
                        "). It will be used the next time OUROuninstaller starts.", "OUROuninstaller");
                    return;
                }
                // Give the new window a moment to paint its first frame
                var settle = new Timer { Interval = ready ? 120 : 1 };
                settle.Tick += (s2, e2) =>
                {
                    settle.Dispose();
                    void Exit()
                    {
                        overlay?.Dispose();
                        EntryPoint.IsRestarting = true;
                        Application.Exit();
                    }
                    if (overlay == null) { Exit(); return; }
                    Motion.Run(overlay, 260, Ease.InOutCubic, p => overlay.Render(1, 1 - p), Exit);
                };
                settle.Start();
            };
            poll.Start();
        }
    }
}
