using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GhostDpi
{
    /// <summary>
    /// Hand-drawn icons for the corner buttons (gear, sun, moon).
    /// Drawn with GDI+ because font glyphs can render clipped or misaligned
    /// depending on the machine.
    /// </summary>
    internal static class CornerIcons
    {
        private const int ToothCount = 8;

        public static void DrawGear(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            using (var toothPen = new Pen(color, 3f))
            using (var ringPen = new Pen(color, 2.4f))
            {
                for (var i = 0; i < ToothCount; i++)
                {
                    var angle = (float)(i * (2 * Math.PI / ToothCount));
                    var inX = cx + 6.5f * (float)Math.Cos(angle);
                    var inY = cy + 6.5f * (float)Math.Sin(angle);
                    var outX = cx + 9.5f * (float)Math.Cos(angle);
                    var outY = cy + 9.5f * (float)Math.Sin(angle);
                    g.DrawLine(toothPen, inX, inY, outX, outY);
                }
                g.DrawEllipse(ringPen, cx - 6.5f, cy - 6.5f, 13f, 13f);
                g.DrawEllipse(ringPen, cx - 2.4f, cy - 2.4f, 4.8f, 4.8f);
            }
        }

        public static void DrawSun(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            using (var brush = new SolidBrush(color))
            using (var rayPen = new Pen(color, 2f))
            {
                g.FillEllipse(brush, cx - 4.5f, cy - 4.5f, 9f, 9f);
                for (var i = 0; i < ToothCount; i++)
                {
                    var angle = (float)(i * (2 * Math.PI / ToothCount));
                    var inX = cx + 7f * (float)Math.Cos(angle);
                    var inY = cy + 7f * (float)Math.Sin(angle);
                    var outX = cx + 10f * (float)Math.Cos(angle);
                    var outY = cy + 10f * (float)Math.Sin(angle);
                    g.DrawLine(rayPen, inX, inY, outX, outY);
                }
            }
        }

        public static void DrawMoon(Graphics g, Size area, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var cx = area.Width / 2f;
            var cy = area.Height / 2f;

            // crescent: subtract an offset circle from a full circle
            using (var moon = new GraphicsPath())
            using (var bite = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                moon.AddEllipse(cx - 8f, cy - 8f, 16f, 16f);
                bite.AddEllipse(cx - 4.5f, cy - 10f, 16f, 16f);
                using (var region = new Region(moon))
                {
                    region.Exclude(bite);
                    g.FillRegion(brush, region);
                }
            }
        }
    }
}
