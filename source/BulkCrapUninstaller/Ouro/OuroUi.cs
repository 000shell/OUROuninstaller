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

        /// <summary>Applies theme fixes and animations to a window and its children. Safe to call repeatedly.</summary>
        public static void ApplyTheme(Form f)
        {
            Walk(f);
            if (f.ContextMenuStrip != null) ThemeToolStrip(f.ContextMenuStrip);
            if (Once(f)) f.ControlAdded += (s, e) => Walk(e.Control);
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
                    if (Once(lv)) SmoothScroll.Attach(lv);
                    break;
                case TabControl tc:
                    TabAnimator.Attach(tc);
                    break;
                case TextBoxBase tb when Dark:
                    // Disabled and read-only text boxes stay light grey unless a colour is set explicitly
                    tb.BackColor = InputBack;
                    break;
                case Button btn when Dark && Once(btn):
                    // Disabled standard buttons paint light grey in dark mode; flat ones use the dark colours
                    var origBack = btn.BackColor;
                    var origFore = btn.ForeColor;
                    void SyncButton()
                    {
                        if (btn.Enabled)
                        {
                            btn.FlatStyle = FlatStyle.Standard;
                            btn.BackColor = origBack;
                            btn.ForeColor = origFore;
                            return;
                        }
                        // Explicit colours: the default back colour of a flat button is light even in dark mode
                        btn.FlatStyle = FlatStyle.Flat;
                        btn.FlatAppearance.BorderColor = HeaderLine;
                        btn.BackColor = InputBack;
                        btn.ForeColor = TextDim;
                    }
                    btn.EnabledChanged += (s, e) => SyncButton();
                    SyncButton();
                    if (btn.Image != null) btn.Image = LightIcon(btn.Image);
                    break;
                case ButtonBase b when Dark && b.Image != null:
                    b.Image = LightIcon(b.Image);
                    break;
            }
            if (c.ContextMenuStrip != null) ThemeToolStrip(c.ContextMenuStrip);
            foreach (Control child in c.Controls) Walk(child);
            if (Once(c)) c.ControlAdded += (s, e) => Walk(e.Control);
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

        private static void AnimateDropDown(ToolStripDropDown dd)
        {
            dd.Opening += (s, e) =>
            {
                if (Motion.Enabled && !e.Cancel) dd.Opacity = 0.01;
            };
            dd.Opened += (s, e) =>
            {
                if (!Motion.Enabled) { dd.Opacity = 1; return; }
                Motion.Run(dd, 120, Ease.OutCubic, p => { if (!dd.IsDisposed) dd.Opacity = Math.Max(0.01, p); },
                    () => { if (!dd.IsDisposed) dd.Opacity = 1; });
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
