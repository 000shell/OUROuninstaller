/*
    OUROuninstaller - window snapshots and the per-pixel-alpha overlay window used by the animations.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point pptDst, ref Size psize,
            IntPtr hdcSrc, ref Point pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] public static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr old);
        [DllImport("gdi32.dll")] public static extern bool GdiFlush();
        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        public const uint PW_RENDERFULLCONTENT = 2;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    }

    internal static class Snapshot
    {
        /// <summary>Visible bounds of a top-level window in screen coordinates (without the invisible resize border).</summary>
        public static Rectangle VisibleBounds(IntPtr hwnd)
        {
            if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<Native.RECT>()) != 0)
                Native.GetWindowRect(hwnd, out r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        /// <summary>
        /// Renders a window (top-level or child) into an opaque 32bpp bitmap. For top-level windows the image is
        /// cropped to <see cref="VisibleBounds"/>. Returns null if the window can't be captured.
        /// </summary>
        public static Bitmap Capture(IntPtr hwnd, bool topLevel)
        {
            try
            {
                Native.GetWindowRect(hwnd, out var wr);
                int w = wr.Right - wr.Left, h = wr.Bottom - wr.Top;
                if (w <= 0 || h <= 0 || w > 16384 || h > 16384) return null;
                var full = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(full))
                {
                    var hdc = g.GetHdc();
                    try { Native.PrintWindow(hwnd, hdc, Native.PW_RENDERFULLCONTENT); }
                    finally { g.ReleaseHdc(hdc); }
                }
                MakeOpaque(full);
                if (!topLevel) return full;

                var vis = VisibleBounds(hwnd);
                var crop = new Rectangle(vis.X - wr.Left, vis.Y - wr.Top, vis.Width, vis.Height);
                crop.Intersect(new Rectangle(0, 0, w, h));
                if (crop.Size == full.Size) return full;
                var cut = full.Clone(crop, PixelFormat.Format32bppArgb);
                full.Dispose();
                return cut;
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException)
            {
                return null;
            }
        }

        /// <summary>GDI leaves alpha at 0; the snapshot is a solid window, so force it to 255.</summary>
        internal static unsafe void MakeOpaque(Bitmap b)
        {
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < data.Height; y++)
                {
                    var row = (uint*)((byte*)data.Scan0 + y * data.Stride);
                    for (var x = 0; x < data.Width; x++) row[x] |= 0xFF000000;
                }
            }
            finally { b.UnlockBits(data); }
        }
    }

    /// <summary>
    /// Click-through, non-activating top-level window that shows a bitmap with per-pixel alpha.
    /// Used to animate window snapshots (scale + fade) without touching the real window.
    /// </summary>
    internal sealed class LayeredOverlay : Form
    {
        private readonly Bitmap _image;
        private IntPtr _memDc, _dib, _oldBmp, _bits;
        private IntPtr _srcDc, _srcBmp, _srcOld;
        private Bitmap _canvas;
        private Size _size;
        private readonly Point _origin; // UpdateLayeredWindow moves the window, so shifts are relative to this
        private double _drawnScale = -1;
        private PointF _drawnOffset;

        public LayeredOverlay(Bitmap image, Rectangle screenBounds, int pad = 0)
        {
            _image = image;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            var b = Rectangle.Inflate(screenBounds, pad, pad);
            Bounds = b;
            _size = b.Size;
            _origin = b.Location;
            Tag = OuroUi.NoAnimTag;
        }

        public Rectangle Target { get; set; }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST
                cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000 | 0x8;
                return cp;
            }
        }

        private void EnsureCanvas()
        {
            if (_canvas != null) return;
            var screenDc = Native.GetDC(IntPtr.Zero);
            _memDc = Native.CreateCompatibleDC(screenDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            var bmi = new Native.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = _size.Width,
                biHeight = -_size.Height, // top-down
                biPlanes = 1,
                biBitCount = 32
            };
            _dib = Native.CreateDIBSection(_memDc, ref bmi, 0, out _bits, IntPtr.Zero, 0);
            _oldBmp = Native.SelectObject(_memDc, _dib);
            _canvas = new Bitmap(_size.Width, _size.Height, _size.Width * 4, PixelFormat.Format32bppPArgb, _bits);
        }

        /// <summary>
        /// Draws the snapshot scaled by <paramref name="scale"/> around the overlay centre, shifted by
        /// <paramref name="offset"/>, at <paramref name="alpha"/> (0..1).
        /// </summary>
        public void Render(double scale, double alpha, PointF offset = default)
        {
            if (IsDisposed) return;
            if (!IsHandleCreated) CreateHandle();
            EnsureCanvas();
            // Frames are scaled with GDI StretchBlt (HALFTONE): GDI+ DrawImage took about 15 ms per frame for a
            // properties-sized window, which halved the frame rate of the pop. Alpha-only frames reuse the last drawing.
            if (scale != _drawnScale || offset != _drawnOffset) Draw(scale, offset);
            Present(Point.Empty, alpha);
        }

        private unsafe void Draw(double scale, PointF offset)
        {
            if (_srcDc == IntPtr.Zero)
            {
                _srcDc = Native.CreateCompatibleDC(_memDc);
                _srcBmp = _image.GetHbitmap(Color.Black);
                _srcOld = Native.SelectObject(_srcDc, _srcBmp);
            }
            int w = (int)Math.Round(_image.Width * scale), h = (int)Math.Round(_image.Height * scale);
            int x = (int)Math.Round((_size.Width - w) / 2f + offset.X), y = (int)Math.Round((_size.Height - h) / 2f + offset.Y);
            new Span<byte>((void*)_bits, _size.Width * _size.Height * 4).Clear();
            Native.SetStretchBltMode(_memDc, scale == 1.0 ? 3 /*COLORONCOLOR*/ : 4 /*HALFTONE*/);
            Native.SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
            Native.StretchBlt(_memDc, x, y, w, h, _srcDc, 0, 0, _image.Width, _image.Height, 0x00CC0020 /*SRCCOPY*/);
            Native.GdiFlush();
            // GDI leaves alpha undefined: the drawn area is the opaque window, everything else stays transparent
            var area = Rectangle.Intersect(new Rectangle(x, y, w, h), new Rectangle(Point.Empty, _size));
            for (var row = area.Top; row < area.Bottom; row++)
            {
                var p = (uint*)_bits + row * _size.Width;
                for (var col = area.Left; col < area.Right; col++) p[col] |= 0xFF000000;
            }
            _drawnScale = scale;
            _drawnOffset = offset;
        }

        /// <summary>Shows the last drawing moved by <paramref name=shift/> at <paramref name=alpha/>: no redraw, cheap for big windows.</summary>
        public void Present(Point shift, double alpha)
        {
            if (IsDisposed || _canvas == null) return;
            var dst = new Point(_origin.X + shift.X, _origin.Y + shift.Y);
            var src = Point.Empty;
            var size = _size;
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = 0,
                SourceConstantAlpha = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255),
                AlphaFormat = 1 // AC_SRC_ALPHA
            };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            if (!Visible) Show();
        }

        protected override void Dispose(bool disposing)
        {
            _canvas?.Dispose();
            if (_srcDc != IntPtr.Zero)
            {
                Native.SelectObject(_srcDc, _srcOld);
                Native.DeleteObject(_srcBmp);
                Native.DeleteDC(_srcDc);
                _srcDc = IntPtr.Zero;
            }
            if (_memDc != IntPtr.Zero)
            {
                Native.SelectObject(_memDc, _oldBmp);
                Native.DeleteObject(_dib);
                Native.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            if (disposing) _image.Dispose();
            base.Dispose(disposing);
        }
    }
}
