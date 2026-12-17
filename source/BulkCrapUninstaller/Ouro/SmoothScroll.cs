/*
    OUROuninstaller - pixel-smooth mouse-wheel scrolling for list views.
    A full repaint of the app list costs ~60 ms, so stepping the real control row by row can never look smooth.
    Instead, per wheel notch: freeze what is on screen under a cover, scroll the real list to its final position,
    render it once off-screen, then slide the cover from the old picture to the new one at the compositor's rate.
    The real list is already in place underneath, so input and selection keep working; the cover just goes away.
*/

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal sealed class SmoothScroll : NativeWindow
    {
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_MOUSEWHEEL = 0x020A, LVM_SCROLL = 0x1014, LVM_GETITEMRECT = 0x100E, LVM_GETHEADER = 0x101F,
            WM_DESTROY = 0x0002, PW_CLIENTONLY = 1;

        public const double Ms = 190;

        private readonly ListView _list;
        private int _wheelRemainder;
        private Cover _cover;

        private SmoothScroll(ListView list)
        {
            _list = list;
            AssignHandle(list.Handle);
        }

        public static void Attach(ListView list)
        {
            if (list.IsHandleCreated) _ = new SmoothScroll(list);
            list.HandleCreated += (s, e) => _ = new SmoothScroll(list);
        }

        /// <summary>Bounds of the first item; its Y changes by exactly the scrolled pixels (works with groups).</summary>
        private int[] FirstItemRect()
        {
            if (_list.Items.Count == 0 && !_list.VirtualMode) return null;
            var rc = new int[4];
            var h = GCHandle.Alloc(rc, GCHandleType.Pinned);
            try
            {
                rc[0] = 0; // LVIR_BOUNDS
                return SendMessage(_list.Handle, LVM_GETITEMRECT, IntPtr.Zero, h.AddrOfPinnedObject()) != IntPtr.Zero ? rc : null;
            }
            finally { h.Free(); }
        }

        private int HeaderHeight()
        {
            var header = SendMessage(_list.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
            if (header == IntPtr.Zero || !Native.IsWindowVisible(header)) return 0;
            Native.GetWindowRect(header, out var r);
            return r.Bottom - r.Top;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DESTROY) { _cover?.Dispose(); _cover = null; ReleaseHandle(); base.WndProc(ref m); return; }
            if (m.Msg == WM_MOUSEWHEEL && Motion.Enabled && Control.ModifierKeys == Keys.None && _list.Parent != null)
            {
                var delta = (short)((long)m.WParam >> 16);
                var lines = SystemInformation.MouseWheelScrollLines;
                var first = lines > 0 ? FirstItemRect() : null;
                var row = first == null ? 0 : first[3] - first[1];
                if (row > 0)
                {
                    _wheelRemainder += delta;
                    var notches = _wheelRemainder / 120;
                    _wheelRemainder %= 120;
                    if (notches != 0) Scroll(-notches * lines * row, first[1]);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        private void Scroll(int px, int firstTop)
        {
            var headerH = HeaderHeight();
            var client = _list.ClientRectangle;
            var area = new Rectangle(0, headerH, client.Width, client.Height - headerH);
            if (area.Width <= 0 || area.Height <= 0)
            {
                SendMessage(_list.Handle, LVM_SCROLL, IntPtr.Zero, (IntPtr)px);
                return;
            }

            // Freeze what the user sees now (the running cover's frame, or the list) before the list moves
            var oldShot = _cover != null ? _cover.CurrentFrame() : CopyFromScreen(area);
            if (oldShot == null)
            {
                SendMessage(_list.Handle, LVM_SCROLL, IntPtr.Zero, (IntPtr)px);
                return;
            }
            if (_cover == null)
            {
                var parent = _list.Parent;
                _cover = new Cover { Bounds = parent.RectangleToClient(_list.RectangleToScreen(area)) };
                parent.Controls.Add(_cover);
                _cover.BringToFront();
            }
            var cover = _cover;
            cover.Freeze(oldShot);

            SendMessage(_list.Handle, LVM_SCROLL, IntPtr.Zero, (IntPtr)px);
            var moved = firstTop - (FirstItemRect()?[1] ?? firstTop);
            var newShot = moved == 0 ? null : RenderClient(area);
            if (newShot == null)
            {
                // Nothing moved (top or bottom reached) or no picture: drop the cover, the list is already right
                Motion.Cancel(this);
                DisposeCover(cover);
                return;
            }

            cover.Start(newShot, moved);
            Motion.Run(this, Ms, Ease.OutCubic, p =>
            {
                cover.Progress = (float)p;
                cover.Invalidate();
                cover.Update();
            }, () => DisposeCover(cover));
        }

        private void DisposeCover(Cover cover)
        {
            if (_cover == cover) _cover = null;
            cover.Dispose();
        }

        private Bitmap CopyFromScreen(Rectangle area)
        {
            try
            {
                var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
                using var g = Graphics.FromImage(bmp);
                g.CopyFromScreen(_list.PointToScreen(area.Location), Point.Empty, area.Size);
                return bmp;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Renders the list's client area off-screen (the list itself is covered).</summary>
        private Bitmap RenderClient(Rectangle area)
        {
            try
            {
                var c = _list.ClientSize;
                using var full = new Bitmap(c.Width, c.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(full))
                {
                    var hdc = g.GetHdc();
                    try { Native.PrintWindow(_list.Handle, hdc, PW_CLIENTONLY); }
                    finally { g.ReleaseHdc(hdc); }
                }
                return full.Clone(area, PixelFormat.Format32bppRgb);
            }
            catch (Exception) { return null; }
        }

        /// <summary>Shows the old and new pictures joined at the scrolled distance, sliding between them.</summary>
        private sealed class Cover : Control
        {
            private Bitmap _old, _new;
            private int _moved;
            public float Progress;

            public Cover()
            {
                Tag = OuroUi.NoAnimTag;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                         | ControlStyles.Opaque, true);
            }

            /// <summary>Shows a still picture right away.</summary>
            public void Freeze(Bitmap shot)
            {
                _old?.Dispose();
                _new?.Dispose();
                _old = shot;
                _new = null;
                Progress = 0;
                Invalidate();
                Update();
            }

            public void Start(Bitmap newShot, int moved)
            {
                _new = newShot;
                // Beyond a full page the pictures share nothing; slide one page instead
                _moved = Math.Clamp(moved, -Height, Height);
            }

            /// <summary>The frame on screen now, used as the start of a chained scroll.</summary>
            public Bitmap CurrentFrame()
            {
                var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
                using var g = Graphics.FromImage(bmp);
                Draw(g);
                return bmp;
            }

            private void Draw(Graphics g)
            {
                if (_old == null) return;
                if (_new == null) { g.DrawImageUnscaled(_old, 0, 0); return; }
                var s = (int)Math.Round(_moved * Progress);
                g.DrawImageUnscaled(_old, 0, -s);
                g.DrawImageUnscaled(_new, 0, _moved - s);
            }

            protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics);

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Parent?.Controls.Remove(this);
                    _old?.Dispose();
                    _new?.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
