# Draws the OUROuninstaller gold coin and writes a multi-size .ico (PNG entries) plus a 256px preview PNG.
# Usage: powershell -File make-icon.ps1 <out.ico> <preview.png>
param([string]$OutIco, [string]$OutPng, [string]$OutLogo, [string]$OutBanner)
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Text; using System.IO;
public static class Coin {
    static Color C(string h) { return ColorTranslator.FromHtml(h); }
    public static Bitmap Draw(int s) {
        var b = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b)) {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float pad = Math.Max(0.5f, s * 0.03f), d = s - 2 * pad;
            var outer = new RectangleF(pad, pad, d, d);
            // Rim: dark-to-light gold, lit from top-left
            using (var rim = new LinearGradientBrush(outer, C("#FFE58A"), C("#8A5A08"), 45f)) g.FillEllipse(rim, outer);
            float rimW = Math.Max(1f, d * 0.09f);
            var face = RectangleF.Inflate(outer, -rimW, -rimW);
            using (var path = new GraphicsPath()) {
                path.AddEllipse(face);
                using (var pg = new PathGradientBrush(path)) {
                    pg.CenterPoint = new PointF(face.X + face.Width * 0.38f, face.Y + face.Height * 0.32f);
                    pg.CenterColor = C("#FFE9A0");
                    pg.SurroundColors = new[] { C("#C88A12") };
                    g.FillEllipse(pg, face);
                }
            }
            // Inner engraved ring (only where it stays readable)
            if (s >= 32) {
                var ring = RectangleF.Inflate(face, -d * 0.06f, -d * 0.06f);
                using (var p = new Pen(Color.FromArgb(150, C("#8A5A08")), Math.Max(1f, d * 0.022f))) g.DrawEllipse(p, ring);
                using (var p = new Pen(Color.FromArgb(120, C("#FFF4C8")), Math.Max(1f, d * 0.012f))) g.DrawArc(p, RectangleF.Inflate(ring, d * 0.012f, d * 0.012f), 200, 100);
            }
            // Embossed O: dark shadow offset, then light fill
            float ringR = d * (s >= 32 ? 0.20f : 0.24f), stroke = d * (s >= 32 ? 0.085f : 0.11f);
            float cx = s / 2f, cy = s / 2f;
            var o = new RectangleF(cx - ringR, cy - ringR, ringR * 2, ringR * 2);
            float off = Math.Max(0.6f, d * 0.018f);
            using (var p = new Pen(Color.FromArgb(170, C("#6E4505")), stroke)) g.DrawEllipse(p, o.X + off, o.Y + off, o.Width, o.Height);
            using (var lb = new LinearGradientBrush(o, C("#FFF6D0"), C("#E0A630"), 60f))
            using (var p = new Pen(lb, stroke)) g.DrawEllipse(p, o);
            // Shine on the upper-left of the rim
            if (s >= 24) {
                using (var p = new Pen(Color.FromArgb(160, Color.White), Math.Max(1f, d * 0.025f)))
                    g.DrawArc(p, RectangleF.Inflate(outer, -rimW * 0.45f, -rimW * 0.45f), 200, 55);
            }
            // Thin dark outline so the coin reads on light and dark backgrounds
            using (var p = new Pen(Color.FromArgb(200, C("#5C3A04")), Math.Max(0.8f, d * 0.012f))) g.DrawEllipse(p, outer);
        }
        return b;
    }
    public static void WriteIco(string path, int[] sizes) {
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++) using (var bmp = Draw(sizes[i])) using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); pngs[i] = ms.ToArray(); }
        using (var f = new BinaryWriter(File.Create(path))) {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++) {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0); f.Write((short)1); f.Write((short)32);
                f.Write(pngs[i].Length); f.Write(offset); offset += pngs[i].Length;
            }
            foreach (var p in pngs) f.Write(p);
        }
    }
}
"@
[Coin]::WriteIco($OutIco, @(16, 20, 24, 32, 40, 48, 64, 128, 256))
$prev = New-Object System.Drawing.Bitmap 560, 300
$g = [System.Drawing.Graphics]::FromImage($prev); $g.Clear([System.Drawing.Color]::FromArgb(32, 32, 32))
$x = 10; foreach ($s in 256, 128, 64, 48, 32, 16) { $c = [Coin]::Draw($s); $g.DrawImage($c, $x, 10); $x += $s + 8; $c.Dispose() }
$g.FillRectangle([System.Drawing.Brushes]::White, 10, 272, 540, 28); $x = 12; foreach ($s in 16, 24, 32) { $c = [Coin]::Draw($s); $g.DrawImage($c, $x, 274); $x += $s + 6; $c.Dispose() }
$prev.Save($OutPng); "ok"

# 256px logo (splash screen, first-start wizard)
if ($OutLogo) { $l = [Coin]::Draw(256); $l.Save($OutLogo, [System.Drawing.Imaging.ImageFormat]::Png); $l.Dispose() }

# About box side banner (164x314): dark gradient, coin, name
if ($OutBanner) {
    $b = New-Object System.Drawing.Bitmap 164, 314
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $rect = New-Object System.Drawing.Rectangle 0, 0, 164, 314
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(0x2A, 0x24, 0x18)), ([System.Drawing.Color]::FromArgb(0x14, 0x14, 0x16)), 90
    $g.FillRectangle($bg, $rect)
    $c = [Coin]::Draw(120); $g.DrawImage($c, 22, 60); $c.Dispose()
    $f1 = New-Object System.Drawing.Font "Segoe UI Semibold", 15
    $f2 = New-Object System.Drawing.Font "Segoe UI", 9
    $gold = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0xE8, 0xB3, 0x3A))
    $dim = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0xB4, 0xB4, 0xB4))
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'
    $g.DrawString("OURO", $f1, $gold, (New-Object System.Drawing.RectangleF 0, 200, 164, 30), $fmt)
    $g.DrawString("uninstaller", $f2, $dim, (New-Object System.Drawing.RectangleF 0, 230, 164, 20), $fmt)
    $g.DrawString("based on BCU", $f2, $dim, (New-Object System.Drawing.RectangleF 0, 282, 164, 20), $fmt)
    $b.Save($OutBanner, [System.Drawing.Imaging.ImageFormat]::Bmp); $b.Dispose()
}
