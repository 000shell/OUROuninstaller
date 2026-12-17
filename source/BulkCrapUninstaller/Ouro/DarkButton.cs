/*
    OUROuninstaller - dark push buttons. WinForms dark mode draws buttons with a thick white frame (and disabled ones
    light grey), so in dark mode each button's look is painted over: rounded dark body, thin border, hover and
    pressed shades, gold border when focused. Behaviour (clicks, keyboard, AcceptButton) stays the native one.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal static class DarkButton
    {
        internal static readonly Color Body = Color.FromArgb(0x2D, 0x2D, 0x31);
        internal static readonly Color BodyHot = Color.FromArgb(0x3A, 0x3A, 0x40);
        internal static readonly Color BodyDown = Color.FromArgb(0x47, 0x47, 0x4E);
        internal static readonly Color BodyDisabled = Color.FromArgb(0x26, 0x26, 0x28);
        internal static readonly Color Border = Color.FromArgb(0x4A, 0x4A, 0x52);
        internal static readonly Color BorderDisabled = Color.FromArgb(0x35, 0x35, 0x3A);

        public static void Attach(ButtonBase b)
        {
            bool hot = false, down = false;
            b.MouseEnter += (s, e) => { hot = true; b.Invalidate(); };
            b.MouseLeave += (s, e) => { hot = false; down = false; b.Invalidate(); };
            b.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { down = true; b.Invalidate(); } };
            b.MouseUp += (s, e) => { down = false; b.Invalidate(); };
            b.GotFocus += (s, e) => b.Invalidate();
            b.LostFocus += (s, e) => b.Invalidate();
            b.EnabledChanged += (s, e) => b.Invalidate();
            if (b is CheckBox cb) cb.CheckedChanged += (s, e) => b.Invalidate();
            if (b is RadioButton rb) rb.CheckedChanged += (s, e) => b.Invalidate();
            // Runs after the native drawing and covers all of it
            b.Paint += (s, e) => Draw(b, e.Graphics, hot, down);
            b.Invalidate();
        }

        private static void Draw(ButtonBase b, Graphics g, bool hot, bool down)
        {
            var r = b.ClientRectangle;
            if (r.Width < 4 || r.Height < 4) return;
            using (var back = new SolidBrush(b.Parent?.BackColor ?? Color.Black)) g.FillRectangle(back, r);

            // Toggle buttons (check boxes / radio buttons with Appearance = Button) look pressed while on
            var on = b is CheckBox { Checked: true } || b is RadioButton { Checked: true };
            var body = !b.Enabled ? BodyDisabled : down || on ? BodyDown : hot ? BodyHot : Body;
            var border = !b.Enabled ? BorderDisabled : b.Focused || on ? OuroUi.Gold : Border;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rr = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 2f, r.Height - 2f);
            using (var path = Rounded(rr, 4f))
            {
                using (var fill = new SolidBrush(body)) g.FillPath(fill, path);
                using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);
            }
            g.SmoothingMode = SmoothingMode.None;

            var content = Rectangle.Inflate(r, -6, -2);
            var text = b.Text ?? "";
            var img = b.Image;
            if (img != null)
            {
                if (string.IsNullOrEmpty(text))
                {
                    DrawImage(g, b, img, new Point(r.X + (r.Width - img.Width) / 2, r.Y + (r.Height - img.Height) / 2));
                    return;
                }
                // Image, then the text, centred together
                var ts = TextRenderer.MeasureText(g, text, b.Font, content.Size, TextFormatFlags.SingleLine);
                var total = Math.Min(content.Width, img.Width + 4 + ts.Width);
                var x = content.X + (content.Width - total) / 2;
                DrawImage(g, b, img, new Point(x, r.Y + (r.Height - img.Height) / 2));
                content = new Rectangle(x + img.Width + 4, content.Y, content.Right - (x + img.Width + 4), content.Height);
                TextRenderer.DrawText(g, text, b.Font, content, b.Enabled ? OuroUi.Text : OuroUi.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }
            // Wrap only when the button is tall enough for two lines; otherwise one line with the native padding
            var twoLines = content.Height >= b.Font.Height * 2;
            if (!twoLines) content = Rectangle.Inflate(r, -3, 0);
            TextRenderer.DrawText(g, text, b.Font, content, b.Enabled ? OuroUi.Text : OuroUi.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | (twoLines ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
        }

        private static void DrawImage(Graphics g, ButtonBase b, Image img, Point at)
        {
            if (b.Enabled) g.DrawImage(img, at.X, at.Y, img.Width, img.Height);
            else ControlPaint.DrawImageDisabled(g, img, at.X, at.Y, b.Parent?.BackColor ?? Color.Black);
        }

        internal static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
