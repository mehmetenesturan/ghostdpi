using System.Drawing;

namespace GhostDpi
{
    /// <summary>Dark/light color palette.</summary>
    internal sealed class Theme
    {
        public static readonly Color Green = Color.FromArgb(35, 165, 90);
        public static readonly Color Red = Color.FromArgb(218, 55, 60);
        public static readonly Color Gray = Color.FromArgb(110, 112, 120);

        public Color Bg;
        public Color Text;
        public Color TextDim;
        public Color Accent;
        public Color SurfaceBorder;

        public static readonly Theme Dark = new Theme
        {
            Bg = Color.FromArgb(30, 31, 34),
            Text = Color.FromArgb(242, 243, 245),
            TextDim = Color.FromArgb(148, 155, 164),
            Accent = Color.FromArgb(88, 101, 242),
            SurfaceBorder = Color.FromArgb(78, 80, 88),
        };

        public static readonly Theme Light = new Theme
        {
            Bg = Color.FromArgb(255, 255, 255),
            Text = Color.FromArgb(6, 6, 7),
            TextDim = Color.FromArgb(92, 94, 102),
            Accent = Color.FromArgb(88, 101, 242),
            SurfaceBorder = Color.FromArgb(200, 202, 208),
        };
    }
}
