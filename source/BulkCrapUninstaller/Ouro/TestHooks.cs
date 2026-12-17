/*
    OUROuninstaller - scripted UI steps for automated screenshots. Only active when OURO_TEST is set, e.g.
    OURO_TEST="wait:1500;menu:Tools;shot:tools;key:Escape;click:Settings;wait:800;tab:2;wait:400;shot:settings;close"
    OURO_SHOTS=<folder> (default: %TEMP%\ouro-shots)
    Steps never uninstall or delete anything: "click:" refuses items whose text mentions uninstall/remove/delete.
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class TestHooks
    {
        private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint threadId, EnumProc fn, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);

        private static readonly string[] Forbidden = { "uninstall", "remove", "delete", "clean", "take ownership", "rename", "disable" };

        public static void Run(Form main)
        {
            var script = Environment.GetEnvironmentVariable("OURO_TEST");
            if (string.IsNullOrWhiteSpace(script)) return;
            var dir = Environment.GetEnvironmentVariable("OURO_SHOTS") ?? Path.Combine(Path.GetTempPath(), "ouro-shots");
            Directory.CreateDirectory(dir);
            System.Diagnostics.Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(dir, "trace.log")));
            System.Diagnostics.Trace.AutoFlush = true;
            var steps = new Queue<string>(script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            var timer = new Timer { Interval = 50 };
            var log = new StringBuilder();
            void Log(string s) { log.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); File.WriteAllText(Path.Combine(dir, "steps.log"), log.ToString()); }
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (steps.Count == 0) { Log("done"); return; }
                var step = steps.Dequeue();
                var cmd = step.Split(':', 2);
                var arg = cmd.Length > 1 ? cmd[1] : "";
                var next = 60;
                try
                {
                    switch (cmd[0])
                    {
                        case "wait": next = int.Parse(arg); break;
                        case "waitload":
                            // Until the app list has finished loading (list enabled and filled)
                            var list = FindAll<ListView>(main).Where(l => l.Visible).OrderByDescending(l => l.Width * l.Height).FirstOrDefault();
                            if (list == null || !list.Enabled || list.Items.Count == 0) { steps = new Queue<string>(new[] { step }.Concat(steps)); next = 200; }
                            break;
                        case "menu":
                            var top = FindMenu(main).Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => Clean(i.Text) == arg);
                            top?.ShowDropDown();
                            next = 400;
                            break;
                        case "click":
                            if (Forbidden.Any(f => arg.Contains(f, StringComparison.OrdinalIgnoreCase))) { Log("refused " + arg); break; }
                            // Menus and toolbars of the window on top, then of the main window
                            var item = new[] { Current(main), main }.Distinct().SelectMany(fm => FindAll<ToolStrip>(fm))
                                .SelectMany(ts => AllItems(ts.Items)).FirstOrDefault(i => i.Name == arg || Clean(i.Text) == arg);
                            Log("click " + arg + (item == null ? " (not found)" : ""));
                            // Modal dialogs run their own loop; keep the script going inside it
                            timer.Start();
                            item?.PerformClick();
                            return;
                        case "button":
                            {
                                if (Forbidden.Any(f => arg.Contains(f, StringComparison.OrdinalIgnoreCase))) { Log("refused " + arg); break; }
                                var btn = FindAll<Button>(Current(main)).FirstOrDefault(x => x.Visible && (x.Name == arg || Clean(x.Text) == arg));
                                Log("button " + arg + (btn == null ? " (not found)" : ""));
                                timer.Start();
                                btn?.PerformClick();
                                return;
                            }
                        case "text": // text:<TextBox name>=<value>, e.g. text:textBoxFilterText=Microsoft
                            {
                                var eq = arg.IndexOf('=');
                                var name = eq < 0 ? arg : arg[..eq];
                                var tb = FindAll<TextBox>(Current(main)).Concat(FindAll<TextBox>(main)).FirstOrDefault(x => x.Visible && x.Name == name);
                                Log("text " + arg + (tb == null ? " (not found)" : ""));
                                if (tb != null) tb.Text = eq < 0 ? "" : arg[(eq + 1)..];
                                break;
                            }
                        case "select":
                            {
                                var ml = FindAll<ListView>(main).Where(l => l.Visible).OrderByDescending(l => l.Width * l.Height).First();
                                ml.Focus();
                                ml.SelectedIndices.Clear();
                                ml.SelectedIndices.Add(int.Parse(arg));
                                break;
                            }
                        case "context":
                            {
                                var ml = FindAll<ListView>(main).Where(l => l.Visible).OrderByDescending(l => l.Width * l.Height).First();
                                ml.ContextMenuStrip?.Show(ml, new System.Drawing.Point(ml.Width / 3, ml.Height / 3));
                                next = 400;
                                break;
                            }
                        case "tabshots":
                            {
                                // Every page of every tab control in the window on top, one shot each
                                var form = Current(main);
                                var k = 0;
                                foreach (var tcx in FindAll<TabControl>(form).Where(x => x.Visible).ToList())
                                    for (var i = 0; i < tcx.TabCount; i++)
                                    {
                                        tcx.SelectedIndex = i;
                                        for (var j = 0; j < 20; j++) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                                        using var bmp = Snapshot.Capture(form.Handle, true);
                                        var file = Path.Combine(dir, $"{arg}-tab{k++}.png");
                                        bmp?.Save(file, ImageFormat.Png);
                                        Log($"shot {file} [{form.Text} / {tcx.TabPages[i].Text}]");
                                    }
                                break;
                            }
                        case "key":
                            SendKeys.Send("{" + arg.ToUpperInvariant() + "}");
                            break;
                        case "tab":
                            var tc = FindAll<TabControl>(Current(main)).FirstOrDefault(t => t.Visible);
                            if (tc != null) tc.SelectedIndex = int.Parse(arg) % tc.TabCount;
                            next = 400;
                            break;
                        case "scroll":
                            var lv = FindAll<ListView>(main).Where(l => l.Visible).OrderByDescending(l => l.Width * l.Height).FirstOrDefault();
                            if (lv != null)
                            {
                                var notches = int.Parse(arg);
                                SendMessage(lv.Handle, 0x020A, (IntPtr)((-notches * 120) << 16), IntPtr.Zero);
                            }
                            break;
                        case "close":
                            var cur = Current(main);
                            if (cur != main) cur.Close();
                            break;
                        case "shot":
                            Shot(dir, arg, Log);
                            break;
                        case "exit":
                            main.Close();
                            return;
                    }
                    Log(step);
                }
                catch (Exception ex) { Log(step + " failed: " + ex.Message); }
                timer.Interval = Math.Max(1, next);
                timer.Start();
            };
            timer.Interval = 300;
            timer.Start();
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// <summary>Topmost open window of the app (dialogs open on top of the main window).</summary>
        private static Form Current(Form main) =>
            Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Visible && f != main && f is not LayeredOverlay
                && f.GetType().Name is not ("GlassPanelForm" or "ListLegendWindow" or "LoadingDialog" or "OverlaySplashScreen")) ?? main;

        private static string Clean(string s) => (s ?? "").Replace("&", "").Replace("...", "").Trim();

        private static MenuStrip FindMenu(Form f) => FindAll<MenuStrip>(f).First();

        private static IEnumerable<T> FindAll<T>(Control c) where T : Control
        {
            foreach (Control child in c.Controls)
            {
                if (child is T t) yield return t;
                foreach (var x in FindAll<T>(child)) yield return x;
            }
        }

        private static IEnumerable<ToolStripItem> AllItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem i in items)
            {
                yield return i;
                if (i is ToolStripDropDownItem d)
                    foreach (var x in AllItems(d.DropDownItems)) yield return x;
            }
        }

        private static void Shot(string dir, string name, Action<string> log)
        {
            var n = 0;
            EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
            {
                var ctl = Control.FromHandle(h);
                if (!Native.IsWindowVisible(h) || ctl is LayeredOverlay || ctl?.GetType().Name is "GlassPanelForm" or "ListLegendWindow") return true;
                var cls = new StringBuilder(128);
                GetClassName(h, cls, 128);
                var text = new StringBuilder(128);
                GetWindowText(h, text, 128);
                using var bmp = Snapshot.Capture(h, true);
                if (bmp == null || bmp.Width < 20) return true;
                var file = Path.Combine(dir, $"{name}-{n++}.png");
                bmp.Save(file, ImageFormat.Png);
                log($"shot {file} [{text}] {bmp.Width}x{bmp.Height}");
                return true;
            }, IntPtr.Zero);
        }
    }
}
