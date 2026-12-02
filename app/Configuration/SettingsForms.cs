// Окна настроек iPhone и Android.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    /// <summary>Простое окно из строк «подпись + список» и флажков; по «ОК» записывает значения в Settings.</summary>
    class OptionsForm : Form
    {
        const int LabelWidth = 150, FieldLeft = 176, FieldWidth = 350, Margin16 = 16;
        int y = 16;
        readonly List<Action> appliers = new List<Action>();
        readonly Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();

        public OptionsForm(string title)
        {
            Ui.Dialog(this, title);
        }

        public void AddHeader(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Consolas", 11f, FontStyle.Bold);
            l.ForeColor = Theme.Text;
            l.SetBounds(Margin16, y + 4, FieldLeft + FieldWidth - Margin16, 24);
            Controls.Add(l);
            y += 32;
        }

        public void AddCombo(string label, string key, string[] names, string[] keyValues)
        {
            Label l = new Label();
            l.Text = label;
            l.SetBounds(Margin16, y + 4, LabelWidth, 22);
            ComboBox c = new ThemedComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(names);
            c.SetBounds(FieldLeft, y, FieldWidth, 26);
            int index = Array.IndexOf(keyValues, Settings.Get(key));
            if (index < 0) index = Array.IndexOf(keyValues, Settings.Default(key));
            c.SelectedIndex = index >= 0 ? index : 0;
            Controls.Add(l);
            Controls.Add(c);
            appliers.Add(delegate { Settings.Set(key, keyValues[c.SelectedIndex]); });
            y += 34;
        }

        /// <summary>
        /// Приводит введённое число к допустимым значениям. Ноль остаётся нулём (он означает «как в списке»),
        /// значения меньше одного шага — это почти наверняка опечатка (1–999 при шаге 1000 — это 1000),
        /// остальное округляется до шага поля.
        /// </summary>
        static decimal Snap(decimal value, decimal min, decimal max, decimal step)
        {
            if (value <= 0) return min;
            if (step > 0 && value < step) value = step;
            if (step > 0) value = Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
            if (value < min) value = min;
            if (value > max) value = max;
            return value;
        }

        public void AddNumber(string label, string key, int min, int max, int step, string units)
        {
            Label l = new Label();
            l.Text = label;
            l.SetBounds(Margin16, y + 4, LabelWidth, 22);
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Increment = step;
            n.SetBounds(FieldLeft, y, 120, 26);
            Label u = new Label();
            u.Text = units;
            u.SetBounds(FieldLeft + 128, y + 4, FieldWidth - 128, 22);
            int v;
            if (int.TryParse(Settings.Get(key), out v) && v >= min && v <= max) n.Value = Snap(v, min, max, step);
            else n.Value = min;
            // Поле принимает любой ручной ввод: при уходе из поля приводим число к шагу и границам.
            n.Validated += delegate { n.Value = Snap(n.Value, n.Minimum, n.Maximum, n.Increment); };
            Controls.Add(l);
            Controls.Add(n);
            Controls.Add(u);
            appliers.Add(delegate
            {
                // Даже если поле не потеряло фокус (Enter сохраняет окно), значение приводим к шагу.
                n.Value = Snap(n.Value, n.Minimum, n.Maximum, n.Increment);
                Settings.Set(key, ((int)n.Value).ToString());
            });
            y += 34;
        }

        public CheckBox AddCheck(string text, string key)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Checked = Settings.On(key);
            c.SetBounds(Margin16 + 2, y, FieldLeft + FieldWidth - Margin16, 24);
            Controls.Add(c);
            checks[key] = c;
            appliers.Add(delegate { Settings.Set(key, c.Checked ? "1" : "0"); });
            y += 28;
            return c;
        }

        public void AddNote(string text, int height)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = Theme.TextMuted;
            l.SetBounds(Margin16, y + 2, FieldLeft + FieldWidth - Margin16, height);
            Controls.Add(l);
            y += height + 6;
        }

        /// <summary>Флажки dependents доступны, только когда включён master.</summary>
        public void Depend(string master, params string[] dependents)
        {
            CheckBox m = checks[master];
            EventHandler update = delegate
            {
                foreach (string d in dependents) checks[d].Enabled = m.Checked;
            };
            m.CheckedChanged += update;
            update(null, EventArgs.Empty);
        }

        public void Finish()
        {
            y += 6;
            Button ok = new ThemedButton();
            ok.Text = "Сохранить";
            ok.SetBounds(FieldLeft + FieldWidth - 228, y, 110, 30);
            Theme.Primary(ok);
            ok.Click += delegate
            {
                foreach (Action a in appliers) a();
                Settings.Save();
                DialogResult = DialogResult.OK;
            };
            Button cancel = new ThemedButton();
            cancel.Text = "Отмена";
            cancel.SetBounds(FieldLeft + FieldWidth - 110, y, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(ok);
            Controls.Add(cancel);
            ClientSize = new Size(FieldLeft + FieldWidth + Margin16, y + 30 + 14);
            // Все строки созданы: раскрашиваем окно целиком, включая списки и флажки.
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96F, 96F);
        }

    }

    static class SettingsDialogs
    {
        public static bool ShowIphone(IWin32Window owner)
        {
            using (OptionsForm f = new OptionsForm("Настройки iPhone"))
            {
                f.AddHeader("Картинка");
                f.AddCombo("Качество", "iphone.mode",
                    new[] { "Максимум (HEVC, родное разрешение)", "Совместимый (H.264, высота 1080)" },
                    new[] { "0", "1" });
                f.AddCombo("Частота кадров", "iphone.fps",
                    new[] { "60 кадров в секунду", "30 кадров в секунду (меньше нагрузка)", "120 кадров в секунду (iPhone с экраном 120 Гц)" },
                    new[] { "60", "30", "120" });
#if TEST_BUILD
                f.AddNote("120 кадров — это просьба к телефону: iPhone сам решает, сколько кадров отдавать по AirPlay, и может остаться на 60. Проверить можно кнопкой «Замер задержки» в тестовой сборке — там видно число новых кадров в секунду.", 72);
#endif
                f.AddNote("Битрейт для iPhone задаёт сам телефон — управлять им со стороны компьютера нельзя.", 38);
                f.AddHeader("Звук");
                f.AddCheck("Передавать звук телефона", "iphone.audio");
                f.AddNote("Громкость регулируется кнопками на самом iPhone.", 20);
                f.AddHeader("Поведение");
                f.AddCheck("Открывать картинку сразу на весь экран", "iphone.fullscreen");
                f.AddCheck("Включать приём iPhone при запуске программы", "iphone.autostart");
                f.Finish();
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }

        public static bool ShowAndroid(IWin32Window owner)
        {
            using (OptionsForm f = new OptionsForm("Настройки Android"))
            {
                f.AddHeader("Картинка");
                f.AddCombo("Разрешение", "android.size",
                    new[] { "Родное разрешение телефона", "До 1920 пикселей (Full HD)", "До 1280 пикселей (HD, меньше нагрузка)" },
                    new[] { "0", "1920", "1280" });
                f.AddCombo("Частота кадров", "android.fps",
                    new[] { "30 кадров в секунду", "60 кадров в секунду", "90 кадров в секунду", "120 кадров в секунду" },
                    new[] { "30", "60", "90", "120" });
                f.AddCombo("Битрейт видео", "android.bitrate",
                    new[] { "4000 kbps (слабая сеть)", "8000 kbps", "16000 kbps (обычно)", "24000 kbps", "32000 kbps (максимум качества)" },
                    new[] { "4", "8", "16", "24", "32" });
                f.AddNumber("Свой битрейт", "android.bitrate.custom", 0, 50000, 1000, "kbps");
                f.AddNote("0 — брать битрейт из списка выше; иначе 1000–50000 kbps с шагом 1000 (значения меньше 1000 округляются до 1000).", 46);
                f.AddCombo("Кодек", "android.codec",
                    new[] { "H.264 (работает везде)", "H.265 (лучше качество при том же битрейте)", "AV1 (только новые телефоны)" },
                    new[] { "h264", "h265", "av1" });
                f.AddNote("Выше 60 кадров и кодеки H.265/AV1 поддерживают не все телефоны: если вывод экрана не запускается, верните 60 кадров и H.264.", 54);
                f.AddCombo("Декодер", "android.hwdec",
                    new[] { "Видеокарта — автоматический выбор", "Процессор — FFmpeg, программный" },
                    new[] { "1", "0" });
                f.AddNote("Декодер превращает сжатое видео с телефона в картинку. Видеокарта: scrcpy сам выбирает аппаратный режим "
                    + "(обычно D3D11VA), почти не грузит процессор; если он не сработает, переходит на программный. Процессор: "
                    + "работает везде, но нагрузка выше — выбирайте, если картинка чёрная или с полосами.", 92);

                f.AddHeader("Звук");
                f.AddCheck("Передавать звук телефона", "android.audio");
                f.AddCheck("Звук остаётся и на телефоне (Android 13 и новее)", "android.audiodup");
                f.AddCombo("Запас по звуку", "android.audiobuf",
                    new[] { "40 мс — обычно", "80 мс — если звук прерывается" },
                    new[] { "40", "80" });
                f.Depend("android.audio", "android.audiodup");

                f.AddHeader("Телефон");
                f.AddCheck("Управлять телефоном мышью и клавиатурой", "android.control");
                f.AddCheck("Гасить экран телефона во время вывода", "android.screenoff");
                f.AddCheck("Показывать касания пальцев", "android.touches");
                f.Depend("android.control", "android.screenoff", "android.touches");

                f.AddHeader("Окно");
                f.AddCheck("Окно без рамки", "android.borderless");
                f.AddCheck("Окно поверх остальных", "android.ontop");
                f.Finish();
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }
    }
}
