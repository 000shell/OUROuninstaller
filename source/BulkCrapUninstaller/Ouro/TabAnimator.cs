/*
    OUROuninstaller - tab switch animation.
    Right before the switch the old page is copied from the screen into a click-through layered window that sits
    exactly over it. The real new page is switched in underneath and paints normally, while the copy fades out and
    drifts a few pixels away (direction follows the tab order). Nothing is drawn from off-screen renders, so the
    new page always looks exactly like itself, whatever controls it has.
    In dark mode the tab strip and page frame are painted dark too (the native ones stay white).
*/

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class TabAnimator
    {
        public const double Ms = 180;
        private const int Drift = 10;

        private sealed class State
        {
            public LayeredOverlay Overlay;
        }

        private static readonly ConditionalWeakTable<TabControl, State> States = new();

        public static void Attach(TabControl tc)
        {
            if (States.TryGetValue(tc, out _)) return;
            var st = new State();
            States.Add(tc, st);
            if (OuroUi.Dark) DarkTabs.Attach(tc);

            // Deselecting is the last event before the native switch (Selecting already sees the new tab)
            tc.Deselecting += (s, e) =>
            {
                var old = e.TabPage;
                if (!Motion.Enabled || old == null || !tc.Visible || !old.IsHandleCreated || !old.Visible) return;
                var form = tc.FindForm();
                if (form == null || Form.ActiveForm != form) return; // copying from screen needs it on top

                var rect = old.RectangleToScreen(old.ClientRectangle);
                if (rect.Width <= 0 || rect.Height <= 0) return;
                Bitmap shot;
                try
                {
                    shot = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(rect.Location, Point.Empty, rect.Size);
                    Snapshot.MakeOpaque(shot);
                }
                catch (Exception) { return; }

                Finish(tc, st);
                var overlay = new LayeredOverlay(shot, rect);
                overlay.Render(1, 1);
                st.Overlay = overlay;
                var oldIndex = e.TabPageIndex;

                // Runs after the switch (or after a cancelled one): fade the copy away over the real page
                tc.BeginInvoke((Action)(() =>
                {
                    if (st.Overlay != overlay) return;
                    var dir = tc.SelectedIndex >= oldIndex ? -1 : 1;
                    Motion.Run(tc, Ms, Ease.OutCubic,
                        p => overlay.Present(new Point((int)Math.Round(dir * Drift * p), 0), 1 - p),
                        () => Finish(tc, st));
                }));
            };
            tc.Disposed += (s, e) => Finish(tc, st);
        }

        private static void Finish(TabControl tc, State st)
        {
            Motion.Cancel(tc);
            st.Overlay?.Dispose();
            st.Overlay = null;
        }
    }
}
