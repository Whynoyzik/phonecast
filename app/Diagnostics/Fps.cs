#if TEST_BUILD
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PhoneCast
{
    class FpsWindow : Form
    {
        static readonly Color Background = Color.FromArgb(6, 6, 6);
        static readonly Color Card = Color.FromArgb(22, 22, 22);
        static readonly Color Muted = Color.FromArgb(206, 206, 206);
        static readonly Color Accent = Color.FromArgb(255, 255, 255);
        string source = "Нет источника", thirdLabel = "Пропущено";
        string first = "—", second = "—", third = "—", footer = "Цель: —";
        int? current;
        int[] history = Array.Empty<int>();

        public FpsWindow()
        {
            Text = "Частота кадров"; WindowChrome.Apply(this);
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(360, 284);
            BackColor = Background;
            DoubleBuffered = true;
        }

        public void Open(Form owner)
        {
            PlaceNear(owner);
            Show(owner);
            PlaceNear(owner);
        }

        void PlaceNear(Form owner)
        {
            Rectangle work = Screen.FromControl(owner).WorkingArea;
            int gap = Math.Max(1, DeviceDpi / 12);
            int left = owner.Right + gap + Width <= work.Right ? owner.Right + gap : owner.Left - Width - gap;
            Location = new Point(
                Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - Width)),
                Math.Clamp(owner.Top, work.Top, Math.Max(work.Top, work.Bottom - Height)));
        }

        public void UpdateStats(string sourceName, int target, int? fps = null, int? avg = null,
            int? min = null, int? skipped = null)
        {
            string next = sourceName == "-" || sourceName=="—" ? "Нет источника" : sourceName;
            if (source != next || !fps.HasValue) history = Array.Empty<int>();
            source = next;
            current = fps;
            first = FormatStat(avg);
            second = FormatStat(min);
            thirdLabel = "Пропущено"; third = FormatStat(skipped);
            footer = target > 0 ? "Цель: " + target + " к/с" : "Цель: —";
            if (fps.HasValue && fps.Value >= 0)
            {
                int keep = Math.Min(59, history.Length);
                int[] samples = new int[keep + 1];
                Array.Copy(history, history.Length - keep, samples, 0, keep);
                samples[keep] = fps.Value;
                history = samples;
            }
            Invalidate();
        }

        internal void UpdateUsbStats(int? fps, int? avg, int? min, int? pcMs, int? overruns, int[] samples)
        {
            source = "iPhone · USB";
            current = fps;
            first = FormatStat(avg);
            second = FormatStat(min);
            thirdLabel = "ПК, мс"; third = FormatStat(pcMs);
            footer = "Переполнения: " + FormatStat(overruns);
            history = samples;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.ScaleTransform(ClientSize.Width / 360f, ClientSize.Height / 284f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using Font small = new Font("Segoe UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
            using Font caption = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
            using Font value = new Font("Segoe UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel);
            using Font large = new Font("Segoe UI", 44f, FontStyle.Bold, GraphicsUnit.Pixel);
            using SolidBrush card = new SolidBrush(Card);
            using SolidBrush white = new SolidBrush(Color.White);
            using SolidBrush muted = new SolidBrush(Muted);
            using SolidBrush accent = new SolidBrush(Accent);
            using StringFormat center = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(source, caption, accent, 12, 8);
            DrawCard(g, card, 12, 40, 336, 84);
            string number = FormatStat(current);
            g.DrawString(number, large, white, 21, 39);
            g.DrawString("FPS", caption, accent, 21 + g.MeasureString(number, large).Width, 67);
            g.DrawString(footer, small, muted, 25, 94);
            DrawMetric(12, "Средний", first);
            DrawMetric(126, "Минимум", second);
            DrawMetric(240, thirdLabel, third);
            if (history.Length > 0)
            {
                DrawCard(g, card, 12, 208, 336, 64);
                DrawGraph(g);
            }
            else
                g.DrawString("Ожидание данных",
                    small, muted, new RectangleF(12, 208, 336, 64), center);

            void DrawMetric(int x, string label, string stat)
            {
                DrawCard(g, card, x, 132, 108, 68);
                g.DrawString(label, small, muted, new RectangleF(x, 137, 108, 24), center);
                g.DrawString(stat, stat.Length > 6 ? small : value, white, new RectangleF(x, 159, 108, 36), center);
            }
        }

        static void DrawCard(Graphics g, Brush card, int x, int y, int width, int height)
        {
            const int d = 26;
            using GraphicsPath path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + width - d, y, d, d, 270, 90);
            path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
            path.AddArc(x, y + height - d, d, d, 90, 90);
            path.CloseFigure();
            using Pen border = new Pen(Color.FromArgb(63, 63, 63));
            g.FillPath(card, path);
            g.DrawPath(border, path);
        }

        void DrawGraph(Graphics g)
        {
            using Pen grid = new Pen(Color.FromArgb(72, 72, 72));
            using Pen line = new Pen(Accent, 2f) { LineJoin = LineJoin.Round };
            g.DrawLine(grid, 26, 260, 334, 260);
            int max = 60;
            foreach (int sample in history) max = Math.Max(max, sample);
            PointF[] points = new PointF[history.Length];
            for (int i = 0; i < history.Length; i++)
                points[i] = new PointF(history.Length == 1 ? 334 : 26 + 308f * i / (history.Length - 1),
                    260 - 40f * history[i] / max);
            if (points.Length > 1)
            {
                using var area = new GraphicsPath();
                area.AddLines(points);
                area.AddLine(334, 260, 26, 260);
                area.CloseFigure();
                using var shade = new LinearGradientBrush(new Rectangle(26, 220, 308, 40),
                    Color.FromArgb(56, Color.White), Color.FromArgb(1, Color.White), 90f);
                g.FillPath(shade, area);
                g.DrawLines(line, points);
            }
            using SolidBrush dot = new SolidBrush(Accent);
            g.FillEllipse(dot, 331, points[points.Length - 1].Y - 3, 6, 6);
        }

        static string FormatStat(int? value) => value >= 0 ? value.Value.ToString() : "—";
    }
}
#endif
