using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GhostDpi
{
    /// <summary>
    /// Hand-drawn icons for the corner buttons (gear, sun, moon).
    /// Drawn with GDI+ because font glyphs can render clipped or misaligned
    /// depending on the machine. Sizes follow the button size, so they scale with DPI.
    /// </summary>
    internal static class CornerIcons
    {
        private const int ToothCount = 8;
        private const float DesignSize = 44f;

        public static void DrawGear(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var k = Math.Min(area.Width, area.Height) / DesignSize;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            using (var toothPen = new Pen(color, 3f * k))
            using (var ringPen = new Pen(color, 2.4f * k))
            {
                for (var i = 0; i < ToothCount; i++)
                {
                    var angle = i * (2 * Math.PI / ToothCount);
                    g.DrawLine(toothPen,
                        cx + 6.5f * k * (float)Math.Cos(angle), cy + 6.5f * k * (float)Math.Sin(angle),
                        cx + 9.5f * k * (float)Math.Cos(angle), cy + 9.5f * k * (float)Math.Sin(angle));
                }
                g.DrawEllipse(ringPen, cx - 6.5f * k, cy - 6.5f * k, 13f * k, 13f * k);
                g.DrawEllipse(ringPen, cx - 2.4f * k, cy - 2.4f * k, 4.8f * k, 4.8f * k);
            }
        }

        public static void DrawSun(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var k = Math.Min(area.Width, area.Height) / DesignSize;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            using (var brush = new SolidBrush(color))
            using (var rayPen = new Pen(color, 2f * k))
            {
                g.FillEllipse(brush, cx - 4.5f * k, cy - 4.5f * k, 9f * k, 9f * k);
                for (var i = 0; i < ToothCount; i++)
                {
                    var angle = i * (2 * Math.PI / ToothCount);
                    g.DrawLine(rayPen,
                        cx + 7f * k * (float)Math.Cos(angle), cy + 7f * k * (float)Math.Sin(angle),
                        cx + 10f * k * (float)Math.Cos(angle), cy + 10f * k * (float)Math.Sin(angle));
                }
            }
        }

        public static void DrawMoon(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var k = Math.Min(area.Width, area.Height) / DesignSize;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            // crescent: subtract an offset circle from a full circle
            using (var moon = new GraphicsPath())
            using (var bite = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                moon.AddEllipse(cx - 8f * k, cy - 8f * k, 16f * k, 16f * k);
                bite.AddEllipse(cx - 4.5f * k, cy - 10f * k, 16f * k, 16f * k);
                using (var region = new Region(moon))
                {
                    region.Exclude(bite);
                    g.FillRegion(brush, region);
                }
            }
        }
    }
}
