using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    sealed class BrandHeader : Control
    {
        // Сетка 5 × 7 для надписи PHONECAST. Единица отмечает закрашенную клетку.
        static readonly byte[][] Wordmark = {
            new byte[] { 30, 17, 17, 30, 16, 16, 16 },
            new byte[] { 17, 17, 17, 31, 17, 17, 17 },
            new byte[] { 14, 17, 17, 17, 17, 17, 14 },
            new byte[] { 17, 25, 25, 21, 19, 19, 17 },
            new byte[] { 31, 16, 16, 30, 16, 16, 31 },
            new byte[] { 15, 16, 16, 16, 16, 16, 15 },
            new byte[] { 14, 17, 17, 31, 17, 17, 17 },
            new byte[] { 15, 16, 16, 14, 1, 1, 30 },
            new byte[] { 31, 4, 4, 4, 4, 4, 4 },
        };

        public BrandHeader()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            AccessibleName = "PhoneCast";
            AccessibleRole = AccessibleRole.Graphic;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float scale = DeviceDpi / 96f;
            g.ScaleTransform(scale, scale);
            int width = (int)(ClientSize.Width / scale);
            int height = (int)(ClientSize.Height / scale);

            using (SolidBrush ink = new SolidBrush(Theme.Text))
            using (Pen rule = new Pen(Theme.Border))
            {
                const int pixelSize = 5;
                for (int glyph = 0; glyph < Wordmark.Length; glyph++)
                for (int row = 0; row < Wordmark[glyph].Length; row++)
                for (int column = 0; column < 5; column++)
                    if ((Wordmark[glyph][row] & (1 << (4 - column))) != 0)
                        g.FillRectangle(ink, (glyph * 6 + column) * pixelSize, 16 + row * pixelSize, pixelSize, pixelSize);

                g.DrawLine(rule, 0, height - 1, width, height - 1);
            }

            DrawSignal(g, width - 190, width);
        }

        static void DrawSignal(Graphics g, int left, int right)
        {
            using (Pen trail = new Pen(Theme.Border))
            using (Pen edge = new Pen(Theme.TextMuted))
            using (Pen screen = new Pen(Theme.Text))
            {
                for (int y = 8; y <= 84; y += 4)
                {
                    int row = (y - 8) / 4;
                    int start = left + 6 + (row * 29 % 40);
                    g.DrawLine(trail, start, y, right - 1, y);

                    // Два контура в виде электронного растра — телефон и его изображение на экране.
                    if (y >= 16 && y <= 72)
                    {
                        g.DrawLine(edge, left + 70, y, left + 76, y);
                        g.DrawLine(edge, left + 162, y, left + 168, y);
                        if (y <= 20 || y >= 68)
                            g.DrawLine(edge, left + 76, y, left + 162, y);
                    }
                    if (y >= 12 && y <= 80)
                    {
                        g.DrawLine(screen, left + 48, y, left + 55, y);
                        g.DrawLine(screen, left + 102, y, left + 109, y);
                        if (y <= 16 || y >= 72)
                            g.DrawLine(screen, left + 55, y, left + 102, y);
                    }
                }
            }
        }
    }
}
