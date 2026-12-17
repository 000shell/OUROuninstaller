/*
    OUROuninstaller - dark check boxes and radio buttons in the style of the dark buttons: rounded dark box with a
    thin border, gold fill with a dark tick when checked, lighter on hover, gold border when focused.
    The native control still handles clicks and keyboard; only its look is painted over.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class DarkCheck
    {
        private static readonly Color Tick = Color.FromArgb(0x1A, 0x1A, 0x1C);
        private static readonly Color BorderHot = Color.FromArgb(0x6A, 0x6A, 0x74);

        public static void Attach(ButtonBase b)
        {
            if (b is CheckBox { Appearance: Appearance.Button } || b is RadioButton { Appearance: Appearance.Button })
            {
                DarkButton.Attach(b);
                return;
            }
            var hot = false;
            b.MouseEnter += (s, e) => { hot = true; b.Invalidate(); };
            b.MouseLeave += (s, e) => { hot = false; b.Invalidate(); };
            b.GotFocus += (s, e) => b.Invalidate();
            b.LostFocus += (s, e) => b.Invalidate();
            b.EnabledChanged += (s, e) => b.Invalidate();
            if (b is CheckBox cb) cb.CheckStateChanged += (s, e) => b.Invalidate();
            if (b is RadioButton rb) rb.CheckedChanged += (s, e) => b.Invalidate();
            b.Paint += (s, e) => Draw(b, e.Graphics, hot);
            b.Invalidate();
        }

        private static void Draw(ButtonBase b, Graphics g, bool hot)
        {
            var r = b.ClientRectangle;
            if (r.Width < 4 || r.Height < 4) return;
            var back = b.BackColor.A == 255 ? b.BackColor : b.Parent?.BackColor ?? Color.Black;
            using (var bb = new SolidBrush(back)) g.FillRectangle(bb, r);

            var radio = b is RadioButton;
            var state = b is CheckBox c ? c.CheckState : ((RadioButton)b).Checked ? CheckState.Checked : CheckState.Unchecked;
            var checkAlign = b is CheckBox c2 ? c2.CheckAlign : ((RadioButton)b).CheckAlign;
            var size = Math.Max(12, (int)Math.Round(13 * b.DeviceDpi / 96.0)); // native glyph size, so text keeps its place

            // Box position follows CheckAlign (left/right, top/middle/bottom)
            var right = checkAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight;
            var y = checkAlign is ContentAlignment.TopLeft or ContentAlignment.TopRight or ContentAlignment.TopCenter
                ? r.Y + Math.Max(1, (b.Font.Height - size) / 2 + 1)
                : checkAlign is ContentAlignment.BottomLeft or ContentAlignment.BottomRight or ContentAlignment.BottomCenter
                    ? r.Bottom - size - 1
                    : r.Y + (r.Height - size) / 2;
            var box = new Rectangle(right ? r.Right - size : r.X, y, size, size);

            var enabled = b.Enabled;
            var on = state != CheckState.Unchecked;
            var fill = !enabled ? DarkButton.BodyDisabled : on ? OuroUi.Gold : hot ? DarkButton.BodyHot : DarkButton.Body;
            if (!enabled && on) fill = Color.FromArgb(0x7A, 0x63, 0x2A);
            var border = !enabled ? DarkButton.BorderDisabled : b.Focused ? OuroUi.Gold : on ? OuroUi.Gold : hot ? BorderHot : DarkButton.Border;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bf = new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1f, box.Height - 1f);
            if (radio)
            {
                using (var f = new SolidBrush(on ? DarkButton.Body : fill)) g.FillEllipse(f, bf);
                using (var p = new Pen(border)) g.DrawEllipse(p, bf);
                if (on)
                {
                    var d = size * 0.5f;
                    using var dot = new SolidBrush(enabled ? OuroUi.Gold : fill);
                    g.FillEllipse(dot, box.X + (size - d) / 2f, box.Y + (size - d) / 2f, d, d);
                }
            }
            else
            {
                using (var path = DarkButton.Rounded(bf, 3f))
                {
                    using (var f = new SolidBrush(fill)) g.FillPath(f, path);
                    using (var p = new Pen(border)) g.DrawPath(p, path);
                }
                if (state == CheckState.Checked)
                {
                    using var pen = new Pen(Tick, Math.Max(1.6f, size / 7f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(pen, new[]
                    {
                        new PointF(box.X + size * 0.24f, box.Y + size * 0.52f),
                        new PointF(box.X + size * 0.43f, box.Y + size * 0.70f),
                        new PointF(box.X + size * 0.77f, box.Y + size * 0.32f)
                    });
                }
                else if (state == CheckState.Indeterminate)
                {
                    using var bar = new SolidBrush(Tick);
                    g.FillRectangle(bar, box.X + size * 0.25f, box.Y + size * 0.45f, size * 0.5f, Math.Max(2f, size / 7f));
                }
            }
            g.SmoothingMode = SmoothingMode.None;

            var text = b.Text ?? "";
            if (text.Length == 0) return;
            var gap = (int)Math.Round(4 * b.DeviceDpi / 96.0);
            var tr = right
                ? new Rectangle(r.X, r.Y, box.X - gap - r.X, r.Height)
                : new Rectangle(box.Right + gap, r.Y, r.Right - box.Right - gap, r.Height);
            // Auto-sized controls are exactly as wide as the native layout: one line, never wrapped
            var flags = (b.AutoSize ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis)
                        | (right ? TextFormatFlags.Right : TextFormatFlags.Left);
            if (b.AutoSize) tr.Width += 8;
            flags |= b.TextAlign switch
            {
                ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight => TextFormatFlags.Top,
                ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight => TextFormatFlags.Bottom,
                _ => TextFormatFlags.VerticalCenter
            };
            if (!b.UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, text, b.Font, tr, enabled ? OuroUi.Text : OuroUi.TextDim, flags);
        }
    }
}
