/*
    OUROuninstaller - animated mouse-wheel scrolling for list views.
    A report-view ListView scrolls by whole rows, so instead of jumping N rows per wheel notch the rows are stepped
    across compositor frames with an ease-out. Wheel notches during an animation extend it instead of restarting.
    This only stays fluid because each step repaints just the rows that came into view (WM_VSCROLL line steps; LVM_SCROLL
    and native grid lines both force a full repaint per step, see CellGridColor in ObjectListView).
*/

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal sealed class SmoothScroll : NativeWindow
    {
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_MOUSEWHEEL = 0x020A, WM_VSCROLL = 0x0115, SB_LINEUP = 0, SB_LINEDOWN = 1, LVM_GETITEMRECT = 0x100E, WM_DESTROY = 0x0002;

        private readonly ListView _list;
        private int _target;  // rows to scroll in the running animation (signed)
        private int _done;    // rows already scrolled in it
        private int _wheelRemainder;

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

        private int RowHeight()
        {
            if (_list.Items.Count == 0 && !_list.VirtualMode) return 0;
            var rc = new int[4];
            var h = GCHandle.Alloc(rc, GCHandleType.Pinned);
            try
            {
                rc[0] = 0; // LVIR_BOUNDS
                return SendMessage(_list.Handle, LVM_GETITEMRECT, IntPtr.Zero, h.AddrOfPinnedObject()) != IntPtr.Zero ? rc[3] - rc[1] : 0;
            }
            finally { h.Free(); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DESTROY) { Motion.Cancel(this); ReleaseHandle(); base.WndProc(ref m); return; }
            if (m.Msg == WM_MOUSEWHEEL && Motion.Enabled && Control.ModifierKeys == Keys.None)
            {
                var delta = (short)((long)m.WParam >> 16);
                var lines = SystemInformation.MouseWheelScrollLines;
                var row = lines > 0 ? RowHeight() : 0;
                if (row > 0)
                {
                    _wheelRemainder += delta;
                    var notches = _wheelRemainder / 120;
                    _wheelRemainder %= 120;
                    if (notches != 0) Add(-notches * lines, row);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        private void Add(int rows, int rowHeight)
        {
            // Rows not scrolled yet plus the new ones, eased from the current position
            var pending = _target - _done + rows;
            _target = pending;
            _done = 0;
            if (pending == 0) { Motion.Cancel(this); return; }
            var ms = Math.Clamp(110 + 10 * Math.Abs(pending), 140, 240);
            Motion.Run(this, ms, Ease.OutCubic, p =>
            {
                if (!_list.IsHandleCreated) return;
                var want = (int)Math.Round(_target * p);
                var step = want - _done;
                if (step == 0) return;
                // Line scrolls, not LVM_SCROLL: in group view LVM_SCROLL repaints the whole list (~100 ms) per call
                var dir = (IntPtr)(step > 0 ? SB_LINEDOWN : SB_LINEUP);
                for (var i = Math.Abs(step); i > 0; i--) SendMessage(_list.Handle, WM_VSCROLL, dir, IntPtr.Zero);
                _list.Update(); // paint the uncovered rows in this frame, not later
                _done = want;
            }, () => { _target = 0; _done = 0; });
        }
    }
}
