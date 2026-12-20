using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace HoYoLauncherShareDrag
{
    /// <summary>
    /// Cửa sổ nhỏ chạy ở mức quyền THƯỜNG (asInvoker) chỉ để làm một việc:
    /// kéo file zip ra ứng dụng khác. Launcher chạy quyền admin nên Windows
    /// chặn OLE drag-drop ngay trong tiến trình đó — đây là cách lách hợp lệ.
    /// </summary>
    internal sealed class DragCardForm : Form
    {
        private const int CornerRadius = 12;
        private const int CardWidth = 420;
        private const int CardHeight = 104;

        private static readonly Color BgColor = Color.FromArgb(30, 31, 34);
        private static readonly Color AccentColor = Color.FromArgb(91, 141, 239);
        private static readonly Color TitleColor = Color.FromArgb(242, 243, 245);
        private static readonly Color HintColor = Color.FromArgb(158, 162, 170);
        private static readonly Color CloseColor = Color.FromArgb(120, 124, 132);

        private readonly string _filePath;
        private readonly string _fileName;
        private readonly string _hint;
        private readonly string _closeText;
        private readonly Timer _watchTimer;

        private Rectangle _closeRect;
        private bool _pressed;
        private bool _dragStarted;
        private bool _closeHover;
        private Point _pressPoint;

        public DragCardForm(string filePath, string hint, string closeText, int x, int y)
        {
            _filePath = filePath;
            _fileName = Path.GetFileName(filePath);
            _hint = string.IsNullOrWhiteSpace(hint) ? "Kéo thẻ này sang ứng dụng khác để gửi" : hint;
            _closeText = string.IsNullOrWhiteSpace(closeText) ? "Đóng" : closeText;

            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = BgColor;
            ClientSize = new Size(CardWidth, CardHeight);
            Text = _fileName;

            PlaceWindow(x, y);

            _watchTimer = new Timer { Interval = 1200 };
            _watchTimer.Tick += (s, e) =>
            {
                if (!File.Exists(_filePath)) Close();
            };
            _watchTimer.Start();
        }

        private void PlaceWindow(int x, int y)
        {
            Rectangle area;
            if (x == int.MinValue || y == int.MinValue)
            {
                var cursor = Cursor.Position;
                area = Screen.FromPoint(cursor).WorkingArea;
                Location = new Point(
                    area.Left + (area.Width - Width) / 2,
                    area.Top + (area.Height - Height) / 2);
                return;
            }

            area = Screen.FromPoint(new Point(x, y)).WorkingArea;
            var left = Math.Max(area.Left, Math.Min(x, area.Right - Width));
            var top = Math.Max(area.Top, Math.Min(y, area.Bottom - Height));
            Location = new Point(left, top);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyRoundRegion();
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRoundRegion();
        }

        private void ApplyRoundRegion()
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            var old = Region;
            using (var path = Rounded(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), CornerRadius))
                Region = new Region(path);
            old?.Dispose();
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2;
            if (d <= 0 || r.Width <= d || r.Height <= d)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var w = ClientSize.Width;
            var h = ClientSize.Height;

            using (var bg = new SolidBrush(BgColor))
            using (var path = Rounded(new Rectangle(0, 0, w, h), CornerRadius))
                g.FillPath(bg, path);

            using (var pen = new Pen(AccentColor, 2f))
            using (var path = Rounded(new Rectangle(1, 1, w - 2, h - 2), CornerRadius))
                g.DrawPath(pen, path);

            var pad = 14;
            var badge = new Rectangle(pad, (h - 48) / 2, 48, 48);
            using (var badgePath = Rounded(badge, 10))
            using (var badgeFill = new SolidBrush(Color.FromArgb(46, AccentColor)))
                g.FillPath(badgeFill, badgePath);
            using (var zipFont = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point))
                TextRenderer.DrawText(g, "ZIP", zipFont, badge, AccentColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            _closeRect = new Rectangle(w - pad - 18, pad - 2, 18, 18);
            using (var closePen = new Pen(_closeHover ? TitleColor : CloseColor, 1.8f))
            {
                g.DrawLine(closePen, _closeRect.Left + 4, _closeRect.Top + 4, _closeRect.Right - 4, _closeRect.Bottom - 4);
                g.DrawLine(closePen, _closeRect.Right - 4, _closeRect.Top + 4, _closeRect.Left + 4, _closeRect.Bottom - 4);
            }

            var textLeft = badge.Right + 12;
            var textWidth = _closeRect.Left - 8 - textLeft;
            if (textWidth < 40) textWidth = 40;

            using (var nameFont = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point))
                TextRenderer.DrawText(g, _fileName, nameFont,
                    new Rectangle(textLeft, h / 2 - 24, textWidth, 22), TitleColor,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            using (var hintFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
                TextRenderer.DrawText(g, _hint, hintFont,
                    new Rectangle(textLeft, h / 2 + 1, textWidth, 18), HintColor,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_closeRect.Contains(e.Location))
            {
                Close();
                return;
            }
            _pressed = true;
            _dragStarted = false;
            _pressPoint = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            var hover = _closeRect.Contains(e.Location);
            if (hover != _closeHover)
            {
                _closeHover = hover;
                Cursor = hover ? Cursors.Hand : Cursors.SizeAll;
                Invalidate(_closeRect);
            }
            else if (!hover)
            {
                Cursor = _pressed ? Cursors.SizeAll : Cursors.Hand;
            }

            if (!_pressed || _dragStarted || e.Button != MouseButtons.Left) return;
            var dx = Math.Abs(e.X - _pressPoint.X);
            var dy = Math.Abs(e.Y - _pressPoint.Y);
            if (dx < 4 && dy < 4) return;

            _dragStarted = true;
            _pressed = false;
            StartDrag();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
        }

        private void StartDrag()
        {
            if (!File.Exists(_filePath))
            {
                Close();
                return;
            }
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.FileDrop, new[] { _filePath });
                DoDragDrop(data, DragDropEffects.Copy);
            }
            catch
            {
                // Không kéo được thì thôi — cửa sổ tự đóng, người dùng mở lại.
            }
            BeginInvoke(new Action(Close));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _watchTimer.Stop();
            _watchTimer.Dispose();
            base.OnFormClosed(e);
        }
    }
}
