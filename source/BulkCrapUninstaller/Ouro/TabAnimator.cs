/*
    OUROuninstaller - tab switch animation: the old page slides out and fades while the new one slides in.
    Direction follows the tab order. Works for any TabControl (including BCU's header-less wizard tabs).
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class TabAnimator
    {
        public const double Ms = 200;
        private const int Shift = 36;

        private sealed class State
        {
            public Bitmap OldShot;
            public int OldIndex;
            public Surface Surface;
        }

        private static readonly ConditionalWeakTable<TabControl, State> States = new();

        public static void Attach(TabControl tc)
        {
            if (States.TryGetValue(tc, out _)) return;
            var st = new State();
            States.Add(tc, st);
            // Deselecting is the last event before the native tab switch (Selecting already sees the new tab)
            tc.Deselecting += (s, e) =>
            {
                st.OldShot?.Dispose();
                st.OldShot = null;
                var old = e.TabPage;
                if (!Motion.Enabled || old == null || !tc.Visible || !old.IsHandleCreated) return;
                st.OldIndex = e.TabPageIndex;
                st.OldShot = Snapshot.Capture(old.Handle, false);
            };
            tc.Selected += (s, e) =>
            {
                var oldShot = st.OldShot;
                st.OldShot = null;
                if (oldShot == null || e.TabPage == null) { oldShot?.Dispose(); return; }
                Run(tc, st, e.TabPage, oldShot, e.TabPageIndex >= st.OldIndex ? 1 : -1);
            };
        }

        private static void Run(TabControl tc, State st, TabPage page, Bitmap oldShot, int dir)
        {
            st.Surface?.Dispose();
            var parent = tc.Parent;
            if (parent == null) { oldShot.Dispose(); return; }
            // Cover the page with the old picture right away; a page visited for the first time has no window yet,
            // so the new picture is taken on the next turn of the message loop, under the cover
            var r = parent.RectangleToClient(tc.RectangleToScreen(tc.DisplayRectangle));
            var surface = new Surface(oldShot, dir, tc.FindForm()?.BackColor ?? page.BackColor) { Bounds = r };
            st.Surface = surface;
            parent.Controls.Add(surface);
            surface.BringToFront();
            surface.Update();
            tc.BeginInvoke((Action)(() =>
            {
                if (surface.IsDisposed) return;
                page.CreateControl();
                page.Update();
                var newShot = page.IsHandleCreated ? Snapshot.Capture(page.Handle, false) : null;
                if (newShot == null) { if (st.Surface == surface) st.Surface = null; surface.Dispose(); return; }
                surface.SetNew(newShot);
                Animate(tc, st, surface);
            }));
        }

        private static void Animate(TabControl tc, State st, Surface surface)
        {
            Motion.Run(tc, Ms, Ease.OutCubic, p =>
            {
                surface.Progress = (float)p;
                surface.Invalidate();
                surface.Update();
            }, () =>
            {
                if (st.Surface == surface) st.Surface = null;
                surface.Dispose();
            });
        }

        /// <summary>Draws the two page snapshots for the current progress.</summary>
        private sealed class Surface : Control
        {
            private readonly Bitmap _old;
            private Bitmap _new;
            private readonly int _dir;
            public float Progress;

            public Surface(Bitmap oldShot, int dir, Color back)
            {
                _old = oldShot;
                _dir = dir;
                BackColor = back;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                         | ControlStyles.Opaque, true);
            }

            public void SetNew(Bitmap newShot) => _new = newShot;

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (_new == null) { g.DrawImageUnscaled(_old, 0, 0); return; }
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                var p = Progress;
                // Old page: slides away and fades out over the first ~70%
                var oldAlpha = Math.Max(0f, 1f - p / 0.7f);
                // New page: slides in from the side, fully opaque underneath, revealed as the old one fades
                using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, ClientRectangle);
                DrawAlpha(g, _new, _dir * Shift * (1 - p), Math.Min(1f, 0.25f + p));
                if (oldAlpha > 0) DrawAlpha(g, _old, -_dir * Shift * 0.6f * p, oldAlpha);
            }

            private static void DrawAlpha(Graphics g, Image img, float dx, float alpha)
            {
                if (alpha >= 0.999f)
                {
                    g.DrawImage(img, dx, 0, img.Width, img.Height);
                    return;
                }
                using var ia = new ImageAttributes();
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                g.DrawImage(img, new Rectangle((int)dx, 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Parent?.Controls.Remove(this);
                    _old.Dispose();
                    _new?.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
