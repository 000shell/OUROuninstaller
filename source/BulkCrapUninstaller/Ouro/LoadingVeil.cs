/*
    OUROuninstaller - dark loading veil. While the app list is disabled (loading), WinForms paints it light grey;
    this covers it with the dark list colour and a gold shimmer bar sweeping across the top.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal sealed class LoadingVeil : Control
    {
        private readonly Control _target;
        private readonly Timer _timer = new() { Interval = 16 };
        private readonly DateTime _start = DateTime.UtcNow;

        private LoadingVeil(Control target)
        {
            _target = target;
            Tag = OuroUi.NoAnimTag;
            BackColor = Color.FromArgb(0x1F, 0x1F, 0x1F);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            _timer.Tick += (s, e) => Invalidate();
        }

        public static void Attach(Control target)
        {
            LoadingVeil veil = null;
            void Sync()
            {
                if (!target.Enabled && target.Parent != null && veil == null)
                {
                    veil = new LoadingVeil(target) { Bounds = target.Bounds, Anchor = target.Anchor };
                    target.Parent.Controls.Add(veil);
                    veil.BringToFront();
                    veil._timer.Start();
                }
                else if (target.Enabled && veil != null)
                {
                    veil.Dispose();
                    veil = null;
                }
            }
            target.EnabledChanged += (s, e) => Sync();
            target.ParentChanged += (s, e) => Sync();
            target.Resize += (s, e) => { if (veil != null) veil.Bounds = target.Bounds; };
            Sync();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            // Gold bar sweeping left to right every 1.2 s
            var w = Width;
            if (w <= 0) return;
            var t = (DateTime.UtcNow - _start).TotalSeconds % 1.2 / 1.2;
            var barW = Math.Max(80, w / 4);
            var x = (int)(Ease.InOutCubic(t) * (w + barW)) - barW;
            var r = new Rectangle(x, 0, barW, 3);
            using (var br = new LinearGradientBrush(new Rectangle(x - 1, 0, barW + 2, 3), Color.Transparent, Color.Transparent, 0f))
            {
                br.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(0, OuroUi.Gold), OuroUi.Gold, Color.FromArgb(0, OuroUi.Gold) },
                    Positions = new[] { 0f, 0.5f, 1f }
                };
                g.FillRectangle(br, r);
            }
            TextRenderer.DrawText(g, "Loading…", Font, ClientRectangle, OuroUi.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                Parent?.Controls.Remove(this);
            }
            base.Dispose(disposing);
        }
    }
}
