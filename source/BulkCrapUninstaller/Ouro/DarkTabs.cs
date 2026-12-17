/*
    OUROuninstaller - dark tab strip. WinForms dark mode leaves the native TabControl white (tab headers, page frame
    and the strip background), so in dark mode the control's own painting is replaced. The pages are child windows
    and paint themselves; only the parts around them are drawn here. Clicks and keyboard stay native.
*/

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal sealed class DarkTabs : NativeWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public int left, top, right, bottom;
            public bool fRestore, fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }

        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, ref PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

        private const int WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014, WM_PRINTCLIENT = 0x0318, WM_DESTROY = 0x0002;

        private static readonly Color Strip = Color.FromArgb(0x1E, 0x1E, 0x1E);
        private static readonly Color TabBack = Color.FromArgb(0x2A, 0x2A, 0x2E);
        private static readonly Color TabSelected = Color.FromArgb(0x38, 0x38, 0x3E);
        private static readonly Color Frame = Color.FromArgb(0x44, 0x44, 0x4B);

        private readonly TabControl _tc;

        private DarkTabs(TabControl tc)
        {
            _tc = tc;
            AssignHandle(tc.Handle);
            tc.Invalidate();
        }

        public static void Attach(TabControl tc)
        {
            if (tc.IsHandleCreated) _ = new DarkTabs(tc);
            tc.HandleCreated += (s, e) => _ = new DarkTabs(tc);
            // The selected tab is drawn bigger: repaint the strip when it changes
            tc.SelectedIndexChanged += (s, e) => tc.Invalidate(false);
            // Themed page backgrounds draw a light frame; use the plain dark colour instead
            foreach (TabPage p in tc.TabPages)
            {
                p.UseVisualStyleBackColor = false;
                p.BackColor = tc.Parent?.BackColor ?? Strip;
            }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_DESTROY:
                    ReleaseHandle();
                    break;
                case WM_ERASEBKGND:
                    m.Result = (IntPtr)1;
                    return;
                case WM_PAINT:
                {
                    var ps = new PAINTSTRUCT();
                    var hdc = BeginPaint(m.HWnd, ref ps);
                    try { PaintTo(hdc); }
                    finally { EndPaint(m.HWnd, ref ps); }
                    m.Result = IntPtr.Zero;
                    return;
                }
                case WM_PRINTCLIENT:
                    PaintTo(m.WParam);
                    m.Result = IntPtr.Zero;
                    return;
            }
            base.WndProc(ref m);
        }

        private void PaintTo(IntPtr hdc)
        {
            using var target = Graphics.FromHdc(hdc);
            var client = _tc.ClientRectangle;
            if (client.Width <= 0 || client.Height <= 0) return;
            using var buffer = BufferedGraphicsManager.Current.Allocate(target, client);
            Paint(buffer.Graphics, client);
            buffer.Render();
        }

        private void Paint(Graphics g, Rectangle client)
        {
            var back = _tc.Parent?.BackColor ?? Strip;
            using (var b = new SolidBrush(back)) g.FillRectangle(b, client);

            // Frame around the page area
            var page = _tc.DisplayRectangle;
            page.Inflate(1, 1);
            using (var pen = new Pen(Frame)) g.DrawRectangle(pen, page.X, page.Y, page.Width - 1, page.Height - 1);

            for (var i = 0; i < _tc.TabCount; i++)
            {
                var r = _tc.GetTabRect(i);
                if (r.Height < 4 || r.Width < 4) continue; // header-less wizard tabs
                var selected = i == _tc.SelectedIndex;
                if (selected) r.Inflate(0, 1);
                using (var b = new SolidBrush(selected ? TabSelected : TabBack)) g.FillRectangle(b, r);
                using (var pen = new Pen(Frame)) g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                if (selected)
                    using (var gold = new SolidBrush(OuroUi.Gold)) g.FillRectangle(gold, r.X + 1, r.Y + 1, r.Width - 2, 2);
                TextRenderer.DrawText(g, _tc.TabPages[i].Text, _tc.Font, r, selected ? OuroUi.Text : OuroUi.TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
            }
        }
    }
}
