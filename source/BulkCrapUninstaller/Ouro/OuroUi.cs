/*
    OUROuninstaller - UI entry point: dark theme fixes and wiring of the animations into every window.
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using BrightIdeasSoftware;

namespace BulkCrapUninstaller.Ouro
{
    internal static class OuroUi
    {
        public static readonly object NoAnimTag = new();

        public static Form MainForm { get; set; }

        public static bool Dark => Application.IsDarkModeEnabled;

        // Dark palette (text, header, accents)
        public static readonly Color Text = Color.FromArgb(0xE8, 0xE8, 0xE8);
        public static readonly Color TextDim = Color.FromArgb(0xB4, 0xB4, 0xB4);
        public static readonly Color HeaderBack = Color.FromArgb(0x2B, 0x2B, 0x2F);
        public static readonly Color HeaderHot = Color.FromArgb(0x38, 0x38, 0x3E);
        public static readonly Color HeaderPressed = Color.FromArgb(0x44, 0x44, 0x4B);
        public static readonly Color HeaderLine = Color.FromArgb(0x3C, 0x3C, 0x44);
        public static readonly Color InputBack = Color.FromArgb(0x2B, 0x2B, 0x2B);
        public static readonly Color GridLine = Color.FromArgb(0x36, 0x36, 0x3B);
        public static readonly Color Gold = Color.FromArgb(0xE8, 0xB3, 0x3A);

        private static readonly HashSet<Form> NoPop = new();
        private static readonly ConditionalWeakTable<object, object> Done = new();
        private static readonly ConditionalWeakTable<object, object> Watched = new();

        /// <summary>Called once from EntryPoint before the first window.</summary>
        public static void Init()
        {
            Motion.Init();
            WindowAnimator.Install();
            if (Dark) UninstallTools.Controls.UninstallerIconGetter.Decorator = DecorateAppIcon;
        }

        /// <summary>Runs <paramref name="action"/> once the window intro animation has had time to finish.</summary>
        public static void AfterIntro(Form f, Action action)
        {
            if (!Motion.Enabled || Handoff.IsIncoming) { action(); return; }
            // Poll until the window is fully shown and its pop-in has ended (max ~1.5 s)
            var t = new Timer { Interval = 30 };
            var ticks = 0;
            t.Tick += (s, e) =>
            {
                if (f.IsDisposed) { t.Dispose(); return; }
                if (++ticks < 50 && (f.Opacity < 1 || Motion.IsRunning(f))) return;
                t.Dispose();
                action();
            };
            t.Start();
        }

        /// <summary>The next show of this form skips the pop-in (used by the theme crossfade).</summary>
        public static void SuppressPop(Form f) => NoPop.Add(f);
        internal static bool SkipNextPop(Form f) => NoPop.Remove(f);

        private static bool Once(object o)
        {
            if (Done.TryGetValue(o, out _)) return false;
            Done.Add(o, null);
            return true;
        }

        /// <summary>Walks controls added later to <paramref name="c"/>; separate from Once so themed containers still get it.</summary>
        private static void WatchChildren(Control c)
        {
            if (Watched.TryGetValue(c, out _)) return;
            Watched.Add(c, null);
            c.ControlAdded += (s, e) => Walk(e.Control);
        }

        /// <summary>Applies theme fixes and animations to a window and its children. Safe to call repeatedly.</summary>
        public static void ApplyTheme(Form f)
        {
            Walk(f);
            if (f.ContextMenuStrip != null) ThemeToolStrip(f.ContextMenuStrip);
            WatchChildren(f);
        }

        private static void Walk(Control c)
        {
            switch (c)
            {
                case ToolStrip ts:
                    ThemeToolStrip(ts);
                    break;
                case ObjectListView olv:
                    ThemeList(olv);
                    break;
                case ListView lv:
                    if (!Once(lv)) break;
                    SmoothScroll.Attach(lv);
                    if (Dark)
                    {
                        DarkHeader(lv);
                        lv.GridLines = false; // native grid lines stay white
                        ThinBorder(lv, () => lv.BorderStyle, v => lv.BorderStyle = v);
                    }
                    break;
                case TabControl tc:
                    TabAnimator.Attach(tc);
                    break;
                case DataGridView dgv when Dark && Once(dgv):
                    ThemeGrid(dgv);
                    break;
                case ListBox lb when Dark && Once(lb):
                    ThinBorder(lb, () => lb.BorderStyle, v => lb.BorderStyle = v);
                    break;
                case UpDownBase ud when Dark && Once(ud):
                    ThinBorder(ud, () => ud.BorderStyle, v => ud.BorderStyle = v);
                    break;
                case TreeView tv when Dark && Once(tv):
                    ThinBorder(tv, () => tv.BorderStyle, v => tv.BorderStyle = v);
                    break;
                case LinkLabel ll when Dark:
                    // Default link blue is hard to read on dark grey
                    ll.LinkColor = Color.FromArgb(0x6C, 0xB4, 0xFF);
                    ll.ActiveLinkColor = Gold;
                    ll.VisitedLinkColor = Color.FromArgb(0xB4, 0x9C, 0xFF);
                    ll.DisabledLinkColor = TextDim;
                    break;
                case TextBoxBase tb when Dark && Once(tb):
                    // Disabled and read-only text boxes stay light grey unless a colour is set explicitly
                    tb.BackColor = InputBack;
                    ThinBorder(tb);
                    break;
                case SplitContainer sc when Dark && sc.BorderStyle == BorderStyle.Fixed3D && Once(sc):
                    // 3D borders come out thick and white in dark mode: thin line instead
                    sc.BorderStyle = BorderStyle.None;
                    LineBorder(sc.Panel1);
                    LineBorder(sc.Panel2);
                    break;
                case Panel p when Dark && p is not SplitterPanel && p.BorderStyle == BorderStyle.Fixed3D && Once(p):
                    p.BorderStyle = BorderStyle.None;
                    LineBorder(p);
                    break;
                case GroupBox gb when Dark && Once(gb):
                    // Disabled group boxes draw a white frame in dark mode; draw the frame and title over it
                    gb.Paint += (s, e) => DrawGroupBox(gb, e.Graphics);
                    gb.EnabledChanged += (s, e) => gb.Invalidate();
                    gb.Invalidate();
                    goto default;
                case Button btn when Dark && Once(btn):
                    if (btn.Image != null) btn.Image = LightIcon(btn.Image);
                    DarkButton.Attach(btn);
                    break;
                case CheckBox or RadioButton when Dark && Once(c):
                    if (((ButtonBase)c).Image != null) ((ButtonBase)c).Image = LightIcon(((ButtonBase)c).Image);
                    DarkCheck.Attach((ButtonBase)c);
                    break;
                case ButtonBase b when Dark && b.Image != null && Once(b):
                    b.Image = LightIcon(b.Image);
                    break;
                default:
                    break;
            }
            if (c.ContextMenuStrip != null) ThemeToolStrip(c.ContextMenuStrip);
            foreach (Control child in c.Controls) Walk(child);
            WatchChildren(c);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// <summary>
        /// The native 3D border of a text box is thick and white in dark mode (disabled ones most of all): drop it and
        /// draw a 1 px line around the box on its parent instead, keeping the same size.
        /// </summary>
        private static void ThinBorder(TextBoxBase tb)
        {
            if (tb.BorderStyle == BorderStyle.None || tb.Parent == null) return;
            if (tb is TextBox t) t.AutoSize = false;
            ThinBorder(tb, () => tb.BorderStyle, v => tb.BorderStyle = v);
            void Margins() => SendMessage(tb.Handle, 0xD3 /*EM_SETMARGINS*/, (IntPtr)3, (IntPtr)((3 << 16) | 3));
            if (tb.IsHandleCreated) Margins();
            tb.HandleCreated += (s, e) => Margins();
        }

        /// <summary>
        /// Native 3D / single borders are thick or white in dark mode: remove the border and draw a 1 px line around
        /// the control on its parent (docked controls keep their place and simply have no line).
        /// </summary>
        private static void ThinBorder(Control tb, Func<BorderStyle> get, Action<BorderStyle> set)
        {
            if (get() == BorderStyle.None || tb.Parent == null) return;
            var bounds = tb.Bounds;
            set(BorderStyle.None);
            if (tb.Dock == DockStyle.None) tb.Bounds = Rectangle.Inflate(bounds, -1, -1);
            var parent = tb.Parent;
            parent.Paint += (s, e) =>
            {
                if (!tb.Visible) return;
                var r = Rectangle.Inflate(tb.Bounds, 1, 1);
                using var pen = new Pen(tb.Focused ? Gold : HeaderLine);
                e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            };
            void Redraw(object s, EventArgs e) => parent.Invalidate(Rectangle.Inflate(tb.Bounds, 2, 2));
            tb.GotFocus += Redraw;
            tb.LostFocus += Redraw;
            tb.LocationChanged += Redraw;
            tb.SizeChanged += Redraw;
            tb.VisibleChanged += Redraw;
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Plain list views keep a white native header in dark mode; the dark items-view theme fixes it.</summary>
        private static void DarkHeader(ListView lv)
        {
            void Apply()
            {
                var header = SendMessage(lv.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                if (header != IntPtr.Zero) SetWindowTheme(header, "DarkMode_ItemsView", null);
                SetWindowTheme(lv.Handle, "DarkMode_ItemsView", null);
                lv.BackColor = Color.FromArgb(0x1F, 0x1F, 0x1F);
                lv.ForeColor = Text;
            }
            if (lv.IsHandleCreated) Apply();
            lv.HandleCreated += (s, e) => Apply();
        }

        /// <summary>DataGridView ignores dark mode for headers (white) and uses light cell colours.</summary>
        private static void ThemeGrid(DataGridView g)
        {
            var cell = Color.FromArgb(0x1F, 0x1F, 0x1F);
            var alt = Color.FromArgb(0x26, 0x26, 0x28);
            var select = Color.FromArgb(0x3A, 0x3A, 0x40);
            g.EnableHeadersVisualStyles = false;
            g.BackgroundColor = cell;
            g.GridColor = HeaderLine;
            g.BorderStyle = BorderStyle.None;
            foreach (var hs in new[] { g.ColumnHeadersDefaultCellStyle, g.RowHeadersDefaultCellStyle })
            {
                hs.BackColor = HeaderBack;
                hs.ForeColor = Text;
                hs.SelectionBackColor = HeaderHot;
                hs.SelectionForeColor = Text;
            }
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.DefaultCellStyle.BackColor = cell;
            g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.SelectionBackColor = select;
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.AlternatingRowsDefaultCellStyle.BackColor = alt;
            g.AlternatingRowsDefaultCellStyle.ForeColor = Text;
            g.AlternatingRowsDefaultCellStyle.SelectionBackColor = select;
            g.AlternatingRowsDefaultCellStyle.SelectionForeColor = Color.White;
        }

        private static void LineBorder(Control c)
        {
            c.Paint += (s, e) =>
            {
                using var pen = new Pen(HeaderLine);
                e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
            };
            c.Resize += (s, e) => c.Invalidate();
            c.Invalidate();
        }

        private static void DrawGroupBox(GroupBox gb, Graphics g)
        {
            using (var back = new SolidBrush(gb.BackColor)) g.FillRectangle(back, gb.ClientRectangle);
            var text = (gb.Text ?? "").Replace("&&", "&");
            var ts = string.IsNullOrEmpty(text) ? Size.Empty
                : TextRenderer.MeasureText(g, text, gb.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var top = gb.Font.Height / 2;
            using (var pen = new Pen(HeaderLine))
            {
                var r = new Rectangle(0, top, gb.Width - 1, gb.Height - top - 1);
                if (ts.Width == 0) g.DrawRectangle(pen, r);
                else
                {
                    // Frame with a gap for the title
                    g.DrawLine(pen, r.Left, r.Top, r.Left + 6, r.Top);
                    g.DrawLine(pen, r.Left + 10 + ts.Width, r.Top, r.Right, r.Top);
                    g.DrawLine(pen, r.Right, r.Top, r.Right, r.Bottom);
                    g.DrawLine(pen, r.Right, r.Bottom, r.Left, r.Bottom);
                    g.DrawLine(pen, r.Left, r.Bottom, r.Left, r.Top);
                }
            }
            if (ts.Width > 0)
                TextRenderer.DrawText(g, text, gb.Font, new Point(8, 0), gb.Enabled ? Text : TextDim,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        private static void ThemeList(ObjectListView olv)
        {
            if (!Once(olv)) return;
            SmoothScroll.Attach(olv);
            if (olv.GridLines && olv.OwnerDraw)
            {
                // Native grid lines repaint the whole list on every scroll step; draw them per cell instead
                olv.GridLines = false;
                olv.CellGridColor = Dark ? GridLine : Color.FromArgb(0xF0, 0xF0, 0xF0);
            }
            if (!Dark) return;
            // Native grid lines stay white in dark mode
            if (olv.GridLines) olv.GridLines = false;
            // Native dark headers draw grey-on-grey; let OLV owner-draw them with readable colours
            var style = new HeaderFormatStyle();
            style.SetBackColor(HeaderBack);
            style.SetForeColor(Text);
            style.Hot.BackColor = HeaderHot;
            style.Pressed.BackColor = HeaderPressed;
            foreach (var s in new[] { style.Normal, style.Hot, style.Pressed })
            {
                s.FrameColor = HeaderLine;
                s.FrameWidth = 1;
            }
            olv.HeaderUsesThemes = false;
            olv.HeaderFormatStyle = style;
            olv.Invalidate();
            LoadingVeil.Attach(olv);
        }

        private static void ThemeToolStrip(ToolStrip ts)
        {
            ThemeItems(ts.Items);
            if (!Once(ts)) return;
            if (Dark && ts.Renderer is ToolStripProfessionalRenderer pro and not OuroToolRenderer)
                ts.Renderer = new OuroToolRenderer(pro.ColorTable) { RoundedEdges = pro.RoundedEdges };
            else if (Dark) System.Diagnostics.Trace.WriteLine($"[OURO] toolstrip {ts.Name} keeps {ts.Renderer.GetType().Name}");
            ts.ItemAdded += (s, e) => ThemeItem(e.Item);
            if (ts is ToolStripDropDown dd) AnimateDropDown(dd);
        }

        private static void ThemeItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items) ThemeItem(item);
        }

        private static void ThemeItem(ToolStripItem item)
        {
            if (Dark && item.Image != null) item.Image = LightIcon(item.Image);
            if (item is ToolStripDropDownItem ddi && Once(ddi))
            {
                // Sub-items are often created or changed lazily, so theme them right before they open
                ddi.DropDownOpening += (s, e) => ThemeToolStrip(ddi.DropDown);
                if (ddi.HasDropDownItems) ThemeToolStrip(ddi.DropDown);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static void AnimateDropDown(ToolStripDropDown dd)
        {
            dd.Opening += (s, e) =>
            {
                if (Motion.Enabled && !e.Cancel) dd.Opacity = 0.01;
            };
            dd.Opened += (s, e) =>
            {
                if (!Motion.Enabled) { dd.Opacity = 1; return; }
                // animista fade-in-top: slides 10 px toward its final place while it fades in. Submenus slide from the
                // side of their parent; menus that open upward rise instead. Moved with SetWindowPos (no layout pass).
                var end = dd.Bounds;
                var dx = 0;
                var dy = -10;
                if (dd.OwnerItem?.Owner is ToolStripDropDown parent && !parent.IsDisposed)
                {
                    dy = 0;
                    dx = end.Left >= parent.Bounds.Right - 4 ? -10 : 10;
                }
                else if (dd.OwnerItem?.Owner is { } bar && !bar.IsDisposed)
                    dy = end.Top < bar.PointToScreen(System.Drawing.Point.Empty).Y ? 10 : -10;
                else if (end.Bottom <= Cursor.Position.Y + 2) dy = 10;
                void Place(double k)
                {
                    if (dd.IsDisposed || !dd.IsHandleCreated) return;
                    SetWindowPos(dd.Handle, IntPtr.Zero, end.X + (int)Math.Round(dx * k), end.Y + (int)Math.Round(dy * k), 0, 0, 0x1 | 0x4 | 0x10 | 0x200);
                }
                Place(1);
                Motion.Run(dd, 200, Ease.OutCubic, p =>
                {
                    if (dd.IsDisposed) return;
                    dd.Opacity = Math.Max(0.01, Math.Min(1, p * 1.3));
                    Place(1 - p);
                }, () => { if (!dd.IsDisposed) { dd.Opacity = 1; Place(0); } });
            };
            dd.Closed += (s, e) => Motion.Cancel(dd);
        }

        // ---- Icons -------------------------------------------------------------------------------------

        private static readonly ConditionalWeakTable<Image, Image> LightCache = new();
        private static readonly ConditionalWeakTable<Image, object> Produced = new();

        /// <summary>
        /// Monochrome dark glyphs (BCU's Metro icons are pure black) become light grey; coloured images are kept.
        /// </summary>
        public static Image LightIcon(Image img)
        {
            if (img == null || Produced.TryGetValue(img, out _)) return img;
            if (LightCache.TryGetValue(img, out var cached)) return cached;
            var result = img;
            try
            {
                using var src = new Bitmap(img);
                if (IsDarkGlyph(src))
                {
                    var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                    for (var y = 0; y < src.Height; y++)
                    for (var x = 0; x < src.Width; x++)
                    {
                        var c = src.GetPixel(x, y);
                        bmp.SetPixel(x, y, Color.FromArgb(c.A, Text));
                    }
                    result = bmp;
                    Produced.Add(bmp, null);
                }
            }
            catch (ArgumentException) { }
            LightCache.AddOrUpdate(img, result);
            return result;
        }

        private static bool IsDarkGlyph(Bitmap b)
        {
            int opaque = 0, dark = 0;
            for (var y = 0; y < b.Height; y++)
            for (var x = 0; x < b.Width; x++)
            {
                var c = b.GetPixel(x, y);
                if (c.A < 40) continue;
                opaque++;
                var max = Math.Max(c.R, Math.Max(c.G, c.B));
                var min = Math.Min(c.R, Math.Min(c.G, c.B));
                if (max < 90 && max - min < 30) dark++;
            }
            return opaque > 0 && dark >= opaque * 0.9;
        }

        /// <summary>
        /// App icons that are mostly dark (black logos) get a soft light outline so they stay visible on dark rows.
        /// </summary>
        public static Image DecorateAppIcon(Image icon)
        {
            if (icon == null) return null;
            try
            {
                var src = new Bitmap(icon);
                double sum = 0;
                var n = 0;
                for (var y = 0; y < src.Height; y++)
                for (var x = 0; x < src.Width; x++)
                {
                    var c = src.GetPixel(x, y);
                    if (c.A < 100) continue;
                    sum += 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                    n++;
                }
                if (n == 0 || sum / n > 70) return src;

                var outBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(outBmp))
                {
                    // Halo: the icon's alpha mask, light coloured, drawn shifted around the original
                    using var ia = new ImageAttributes();
                    ia.SetColorMatrix(new ColorMatrix(new[]
                    {
                        new float[] { 0, 0, 0, 0, 0 },
                        new float[] { 0, 0, 0, 0, 0 },
                        new float[] { 0, 0, 0, 0, 0 },
                        new float[] { 0, 0, 0, 0.55f, 0 },
                        new[] { 0.9f, 0.9f, 0.9f, 0, 1 }
                    }));
                    var r = new Rectangle(0, 0, src.Width, src.Height);
                    foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1) })
                        g.DrawImage(src, new Rectangle(dx, dy, r.Width, r.Height), 0, 0, r.Width, r.Height, GraphicsUnit.Pixel, ia);
                    g.DrawImage(src, r);
                }
                src.Dispose();
                return outBmp;
            }
            catch (ArgumentException)
            {
                return icon;
            }
        }
    }
}
