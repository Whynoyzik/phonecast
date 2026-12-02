// Отдельное окно счётчика частоты кадров: поверх остальных окон, обновляется из строк scrcpy (Android)
// и UxPlay (iPhone, опция -FPSdata). Только в тестовой сборке.
#if TEST_BUILD
using System;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    class FpsWindow : Form
    {
        readonly Label source, current, average, minLabel, skippedLabel, targetLabel;

        public FpsWindow()
        {
            Text = "Частота кадров";
            Font = new Font("Consolas", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(190, 148);
            Theme.Window(this);

            source = new Label();
            source.ForeColor = Theme.TextMuted;
            source.TextAlign = ContentAlignment.MiddleCenter;
            source.SetBounds(10, 2, 170, 16);
            source.Text = "—";

            current = new Label();
            current.Font = new Font("Consolas", 24f, FontStyle.Bold);
            current.ForeColor = Theme.Accent;
            current.TextAlign = ContentAlignment.MiddleCenter;
            current.SetBounds(10, 18, 170, 40);
            current.Text = "—";

            average = new Label();
            average.ForeColor = Theme.TextMuted;
            average.SetBounds(10, 62, 170, 18);
            average.Text = "средняя: —";

            minLabel = new Label();
            minLabel.ForeColor = Theme.TextMuted;
            minLabel.SetBounds(10, 82, 170, 18);
            minLabel.Text = "мин: —";

            skippedLabel = new Label();
            skippedLabel.ForeColor = Theme.TextMuted;
            skippedLabel.SetBounds(10, 102, 170, 18);
            skippedLabel.Text = "пропущено на ПК: —";

            targetLabel = new Label();
            targetLabel.ForeColor = Theme.TextMuted;
            targetLabel.SetBounds(10, 126, 170, 18);
            targetLabel.Text = "цель: —";

            Controls.AddRange(new Control[] { source, current, average, minLabel, skippedLabel, targetLabel });
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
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
            source.Text = sourceName;
            current.Text = FormatStat(fps);
            average.Text = "средняя: " + FormatStat(avg);
            minLabel.Text = "мин: " + FormatStat(min);
            skippedLabel.Text = "пропущено на ПК: " + FormatStat(skipped);
            targetLabel.Text = target > 0 ? "цель: " + target + " к/с" : "цель: —";
        }

        static string FormatStat(int? value) => value?.ToString() ?? "—";
    }
}
#endif
