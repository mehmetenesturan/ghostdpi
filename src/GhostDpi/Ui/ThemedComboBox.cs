using System.Drawing;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>
    /// Drop-down list that follows the theme. With visual styles a standard ComboBox
    /// ignores BackColor and stays white in the dark theme, so items are drawn here.
    /// </summary>
    internal sealed class ThemedComboBox : ComboBox
    {
        public ThemedComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
        }

        /// <summary>Background of the highlighted item in the open list.</summary>
        public Color HighlightColor { get; set; } = SystemColors.Highlight;

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var inEditBox = (e.State & DrawItemState.ComboBoxEdit) != 0;
            var highlighted = !inEditBox && (e.State & DrawItemState.Selected) != 0;
            var back = highlighted ? HighlightColor : BackColor;
            var fore = !Enabled ? Color.Gray : highlighted ? Color.White : ForeColor;
            using (var brush = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }
            if (e.Index >= 0 && e.Index < Items.Count)
            {
                var padding = (int)(Font.Height * 0.3f);
                var bounds = new Rectangle(e.Bounds.X + padding, e.Bounds.Y, e.Bounds.Width - padding, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, bounds, fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
