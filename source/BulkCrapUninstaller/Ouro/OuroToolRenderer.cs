/*
    OUROuninstaller - toolbar and menu highlights in the style of the dark buttons: rounded body, lighter on hover,
    darker when pressed, gold border for checked toolbar buttons. Everything else (backgrounds, separators, text)
    comes from the renderer that was in place, through its colour table.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BulkCrapUninstaller.Ouro
{
    internal sealed class OuroToolRenderer : ToolStripProfessionalRenderer
    {
        public OuroToolRenderer(ProfessionalColorTable table) : base(table) { }

        private static void Body(Graphics g, Rectangle r, Color fill, Color border)
        {
            if (r.Width < 4 || r.Height < 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = DarkButton.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), 4f))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border)) g.DrawPath(p, path);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        private static bool Paint(Graphics g, ToolStripItem item, bool isChecked)
        {
            if (!OuroUi.Dark) return false; // light theme keeps the original look
            var pressed = item.Pressed;
            var hot = item.Selected && item.Enabled;
            if (!pressed && !hot && !isChecked) return false;
            var r = new Rectangle(Point.Empty, item.Size);
            r.Inflate(-1, -1);
            var fill = pressed ? DarkButton.BodyDown : hot ? DarkButton.BodyHot : DarkButton.BodyDown;
            var border = isChecked ? OuroUi.Gold : pressed ? DarkButton.BodyDown : DarkButton.Border;
            Body(g, r, fill, border);
            return true;
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Paint(e.Graphics, e.Item, e.Item is ToolStripButton { Checked: true })) base.OnRenderButtonBackground(e);
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Paint(e.Graphics, e.Item, false)) base.OnRenderDropDownButtonBackground(e);
        }

        protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Paint(e.Graphics, e.Item, false)) { base.OnRenderSplitButtonBackground(e); return; }
            if (e.Item is ToolStripSplitButton sb)
            {
                // Divider between the button and its arrow
                var x = sb.DropDownButtonBounds.Left;
                using var p = new Pen(DarkButton.Border);
                e.Graphics.DrawLine(p, x, 4, x, sb.Height - 5);
            }
            DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, e.Item, ((ToolStripSplitButton)e.Item).DropDownButtonBounds,
                OuroUi.Text, ArrowDirection.Down));
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // Same gold box and tick as the dark check boxes
            if (!OuroUi.Dark) { base.OnRenderItemCheck(e); return; }
            var size = Math.Max(12, (int)Math.Round(14 * e.Item.Owner.DeviceDpi / 96.0));
            var ir = e.ImageRectangle;
            var box = new Rectangle(ir.X + (ir.Width - size) / 2, ir.Y + (ir.Height - size) / 2, size, size);
            var g = e.Graphics;
            var enabled = e.Item.Enabled;
            var gold = enabled ? OuroUi.Gold : Color.FromArgb(0x7A, 0x63, 0x2A);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = DarkButton.Rounded(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1f, box.Height - 1f), 3f))
            using (var fill = new SolidBrush(gold))
                g.FillPath(fill, path);
            var state = (e.Item as ToolStripMenuItem)?.CheckState ?? CheckState.Checked;
            using var pen = new Pen(Color.FromArgb(0x1A, 0x1A, 0x1C), Math.Max(1.6f, size / 7f))
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (state == CheckState.Indeterminate)
                g.DrawLine(pen, box.X + size * 0.28f, box.Y + size * 0.5f, box.X + size * 0.72f, box.Y + size * 0.5f);
            else
                g.DrawLines(pen, new[]
                {
                    new PointF(box.X + size * 0.24f, box.Y + size * 0.52f),
                    new PointF(box.X + size * 0.43f, box.Y + size * 0.70f),
                    new PointF(box.X + size * 0.77f, box.Y + size * 0.32f)
                });
            g.SmoothingMode = SmoothingMode.None;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            var active = OuroUi.Dark && item.Enabled && (item.Selected || item.Pressed);
            if (!active) { base.OnRenderMenuItemBackground(e); return; }
            var r = new Rectangle(Point.Empty, item.Size);
            // Drop-down entries: inset so the highlight floats inside the menu
            r.Inflate(item.IsOnDropDown ? -3 : -1, -1);
            if (item.IsOnDropDown) { r.X += 1; r.Width -= 1; }
            Body(e.Graphics, r, item.Pressed && !item.IsOnDropDown ? DarkButton.BodyDown : DarkButton.BodyHot,
                item.Pressed && !item.IsOnDropDown ? DarkButton.Border : DarkButton.BodyHot);
        }
    }
}
