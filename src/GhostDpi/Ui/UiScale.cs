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

        /// <summary>Never shrink below this, even on tiny screens (text would become unreadable).</summary>
        public const float MinimumFactor = 0.75f;

        /// <summary>
        /// The desired factor, reduced if the window would not fit the screen it opens on
        /// (e.g. a 1366x768 laptop at 125%); Windows would otherwise clip the bottom of the window.
        /// </summary>
        public static float FitToScreen(float desired, int logicalWidth, int logicalHeight)
        {
            Rectangle area;
            try
            {
                area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                return desired;
            }
            var frame = System.Windows.Forms.SystemInformation.FrameBorderSize;
            var chrome = new Size(frame.Width * 2 + 16,
                System.Windows.Forms.SystemInformation.CaptionHeight + frame.Height * 2 + 16);
            return Fit(desired, new Size(logicalWidth, logicalHeight), area.Size, chrome);
        }

        internal static float Fit(float desired, Size logical, Size available, Size chrome)
        {
            if (available.Width <= 0 || available.Height <= 0)
            {
                return desired;
            }
            var byWidth = (available.Width - chrome.Width) / (float)logical.Width;
            var byHeight = (available.Height - chrome.Height) / (float)logical.Height;
            return Math.Max(MinimumFactor, Math.Min(desired <= 0 ? 1f : desired, Math.Min(byWidth, byHeight)));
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
