/*
    Copyright (c) 2018 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System.Drawing;

namespace BulkCrapUninstaller.Functions.ApplicationList
{
    internal class ApplicationListColors
    {
        public static ApplicationListColors Normal = new(
            Color.FromArgb(unchecked((int)0xffccffcc)), Color.FromArgb(unchecked((int)0xffbbddff)),
            Color.FromArgb(unchecked((int)0xffE0E0E0)), Color.FromArgb(unchecked((int) 0xffffdbcd)),
            Color.FromArgb(unchecked((int) 0xffe7cfff)), Color.FromArgb(unchecked((int)0xffa3ffff)));

        public static ApplicationListColors ColorBlind = new(
            Color.FromArgb(unchecked((int) 0xfff6382d)), Color.FromArgb(unchecked((int)0xfffc8d59)),
            Color.FromArgb(unchecked((int) 0xff5189d3)), Color.FromArgb(unchecked((int)0xff91bfdb)),
            Color.FromArgb(unchecked((int)0xfffee090)), Color.FromArgb(unchecked((int) 0xffc9dade)));

        // Dark-mode variants: muted backgrounds that keep light list text readable
        public static ApplicationListColors Dark = new(
            Color.FromArgb(0x1f, 0x4d, 0x2b), Color.FromArgb(0x1d, 0x3f, 0x66),
            Color.FromArgb(0x3a, 0x3a, 0x3a), Color.FromArgb(0x5a, 0x34, 0x26),
            Color.FromArgb(0x46, 0x30, 0x5e), Color.FromArgb(0x14, 0x52, 0x52));

        public static ApplicationListColors ColorBlindDark = new(
            Color.FromArgb(0x7a, 0x1c, 0x16), Color.FromArgb(0x7d, 0x45, 0x26),
            Color.FromArgb(0x28, 0x44, 0x66), Color.FromArgb(0x3e, 0x5f, 0x74),
            Color.FromArgb(0x6b, 0x5d, 0x22), Color.FromArgb(0x4a, 0x5a, 0x5e));

        public ApplicationListColors(Color verifiedColor, Color unverifiedColor, Color invalidColor,
            Color unregisteredColor, Color windowsFeatureColor, Color windowsStoreAppColor)
        {
            VerifiedColor = verifiedColor;
            UnverifiedColor = unverifiedColor;
            InvalidColor = invalidColor;
            UnregisteredColor = unregisteredColor;
            WindowsFeatureColor = windowsFeatureColor;
            WindowsStoreAppColor = windowsStoreAppColor;
        }

        public Color VerifiedColor { get; }
        public Color UnverifiedColor { get; }
        public Color InvalidColor { get; }
        public Color UnregisteredColor { get; }
        public Color WindowsFeatureColor { get; }
        public Color WindowsStoreAppColor { get; }
    }
}