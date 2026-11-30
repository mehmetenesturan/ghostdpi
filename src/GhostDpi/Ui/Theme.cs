using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace GhostDpi
{
    /// <summary>Dark/light color palette.</summary>
    internal sealed class Theme
    {
        public static readonly Color Green = Color.FromArgb(35, 165, 90);
        public static readonly Color Red = Color.FromArgb(218, 55, 60);
        public static readonly Color Gray = Color.FromArgb(110, 112, 120);
        public static readonly Color Orange = Color.FromArgb(230, 140, 30);

        public static readonly Theme Dark = new Theme
        {
            IsDark = true,
            Bg = Color.FromArgb(30, 31, 34),
            Surface = Color.FromArgb(43, 45, 49),
            Text = Color.FromArgb(242, 243, 245),
            TextDim = Color.FromArgb(160, 166, 175),
            Accent = Color.FromArgb(88, 101, 242),
            SurfaceBorder = Color.FromArgb(78, 80, 88),
        };

        public static readonly Theme Light = new Theme
        {
            IsDark = false,
            Bg = Color.FromArgb(255, 255, 255),
            Surface = Color.FromArgb(242, 243, 245),
            Text = Color.FromArgb(6, 6, 7),
            TextDim = Color.FromArgb(84, 86, 94),
            Accent = Color.FromArgb(88, 101, 242),
            SurfaceBorder = Color.FromArgb(200, 202, 208),
        };

        public bool IsDark;
        public Color Bg;
        public Color Surface;
        public Color Text;
        public Color TextDim;
        public Color Accent;
        public Color SurfaceBorder;

        /// <summary>Status/indicator color; orange text is darkened on white for contrast.</summary>
        public Color ForTone(Tone tone)
        {
            switch (tone)
            {
                case Tone.Positive:
                    return Green;
                case Tone.Negative:
                    return Red;
                case Tone.Warning:
                    return IsDark ? Orange : Color.FromArgb(178, 98, 0);
                default:
                    return Gray;
            }
        }

        /// <summary>Fill color of the big button (white text on top).</summary>
        public static Color ButtonFill(Tone tone)
        {
            switch (tone)
            {
                case Tone.Positive:
                    return Green;
                case Tone.Negative:
                    return Red;
                case Tone.Warning:
                    return Orange;
                default:
                    return Gray;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>Dark title bar on Windows 10 2004+ / 11; silently ignored elsewhere.</summary>
        public static void ApplyTitleBar(IntPtr handle, bool dark)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }
            var value = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(handle, 20, ref value, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, 19, ref value, sizeof(int)); // pre-20H1 attribute id
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                // older Windows: keep the default title bar
            }
        }
    }
}
