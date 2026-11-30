using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>
    /// Round START/STOP button: anti-aliased edge (a Region clip would be jagged),
    /// hover/pressed shades, keyboard focus ring, Enter/Space, accessible as a push button.
    /// Clicks only count inside the circle.
    /// </summary>
    internal sealed class CircleButton : Control
    {
        private Color _fill = Theme.Gray;
        private Color _ring = Color.White;
        private bool _hover;
        private bool _pressed;

        public CircleButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            ForeColor = Color.White;
        }

        public Color Fill
        {
            get => _fill;
            set
            {
                _fill = value;
                Invalidate();
            }
        }

        public Color FocusRing
        {
            get => _ring;
            set
            {
                _ring = value;
                Invalidate();
            }
        }

        public void PerformClick()
        {
            if (Enabled)
            {
                OnClick(EventArgs.Empty);
            }
        }

        internal bool IsInside(Point point)
        {
            var rx = Width / 2.0;
            var ry = Height / 2.0;
            if (rx <= 0 || ry <= 0)
            {
                return false;
            }
            var dx = (point.X - rx) / rx;
            var dy = (point.Y - ry) / ry;
            return dx * dx + dy * dy <= 1.0;
        }

        internal static Color Shade(Color color, int delta)
        {
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, color.R + delta)),
                Math.Max(0, Math.Min(255, color.G + delta)),
                Math.Max(0, Math.Min(255, color.B + delta)));
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var inside = Enabled && IsInside(e.Location);
            Cursor = inside ? Cursors.Hand : Cursors.Default;
            if (inside != _hover)
            {
                _hover = inside;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled && IsInside(e.Location))
            {
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var click = _pressed && e.Button == MouseButtons.Left && IsInside(e.Location);
            _pressed = false;
            Invalidate();
            if (click)
            {
                PerformClick();
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                e.Handled = true;
                PerformClick();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var color = !Enabled ? Shade(_fill, -10)
                : _pressed ? Shade(_fill, -18)
                : _hover ? Shade(_fill, 22)
                : _fill;
            var inset = Math.Max(1, Width / 100f);
            var bounds = new RectangleF(inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
            using (var brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, bounds);
            }
            if (Focused && ShowFocusCues)
            {
                var width = Math.Max(2f, Width / 70f);
                using (var pen = new Pen(Color.FromArgb(200, _ring), width))
                {
                    var ring = bounds;
                    ring.Inflate(-width * 2, -width * 2);
                    g.DrawEllipse(pen, ring);
                }
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding);
        }
    }
}
