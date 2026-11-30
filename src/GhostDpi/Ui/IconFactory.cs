using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GhostDpi
{
    /// <summary>Tray icons: filled status-colored circle with a ghost silhouette.</summary>
    internal static class IconFactory
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr handle);

        /// <param name="size">Pixel size; use SystemInformation.SmallIconSize so the icon is sharp at any DPI.</param>
        public static Icon CreateTrayIcon(Color background, int size = 16)
        {
            size = Math.Max(16, Math.Min(256, size));
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var brush = new SolidBrush(background))
                    {
                        g.FillEllipse(brush, 0, 0, size - 1, size - 1);
                    }
                    DrawGhost(g, size);
                }
                var handle = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(handle))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        private static void DrawGhost(Graphics g, int size)
        {
            float s = size;
            using (var path = new GraphicsPath())
            {
                path.AddArc(0.25f * s, 0.20f * s, 0.5f * s, 0.5f * s, 180, 180);
                path.AddLine(0.75f * s, 0.45f * s, 0.75f * s, 0.76f * s);
                path.AddLines(new[]
                {
                    new PointF(0.75f * s, 0.76f * s),
                    new PointF(0.625f * s, 0.68f * s),
                    new PointF(0.5f * s, 0.76f * s),
                    new PointF(0.375f * s, 0.68f * s),
                    new PointF(0.25f * s, 0.76f * s),
                });
                path.CloseFigure();
                g.FillPath(Brushes.White, path);
            }
        }
    }
}
