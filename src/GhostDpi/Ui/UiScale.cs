using System;
using System.Collections.Generic;
using System.Drawing;

namespace GhostDpi
{
    /// <summary>
    /// Explicit DPI scaling. Layouts are written in 96-dpi pixels and scaled here, fonts are
    /// created in pixels from the same factor, so text and boxes always grow together
    /// (and a forced factor in tests renders exactly like a real high-DPI screen).
    /// </summary>
    internal sealed class UiScale : IDisposable
    {
        private readonly List<Font> _fonts = new List<Font>();

        public UiScale(float factor)
        {
            Factor = factor <= 0 ? 1f : factor;
        }

        public float Factor { get; }

        public static float SystemFactor()
        {
            try
            {
                using (var screen = Graphics.FromHwnd(IntPtr.Zero))
                {
                    return screen.DpiX / 96f;
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is System.Runtime.InteropServices.ExternalException)
            {
                return 1f;
            }
        }

        public int S(int value)
        {
            return (int)Math.Round(value * Factor);
        }

        public float S(float value)
        {
            return value * Factor;
        }

        public Size Size(int width, int height)
        {
            return new Size(S(width), S(height));
        }

        public Point Point(int x, int y)
        {
            return new Point(S(x), S(y));
        }

        public Rectangle Rect(int x, int y, int width, int height)
        {
            return new Rectangle(S(x), S(y), S(width), S(height));
        }

        /// <summary>Segoe UI at <paramref name="points"/> as on a 96-dpi screen, scaled.</summary>
        public Font Font(float points, FontStyle style = FontStyle.Regular)
        {
            var font = new Font("Segoe UI", points * 96f / 72f * Factor, style, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }

        public void Dispose()
        {
            foreach (var font in _fonts)
            {
                font.Dispose();
            }
            _fonts.Clear();
        }
    }
}
