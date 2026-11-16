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
        const int LabelWidth = 150, FieldLeft = 176, FieldWidth = 290, Margin16 = 16;
        int y = 16;
        readonly List<Action> appliers = new List<Action>();
        readonly Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();

        public OptionsForm(string title)
        {
            Text = title;
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
        }

        public void AddHeader(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Segoe UI Semibold", 10f);
            l.SetBounds(Margin16, y + 4, FieldLeft + FieldWidth - Margin16, 24);
            Controls.Add(l);
            y += 32;
        }

        public void AddCombo(string label, string key, string[] names, string[] keyValues)
        {
            Label l = new Label();
            l.Text = label;
            l.SetBounds(Margin16, y + 4, LabelWidth, 22);
            ComboBox c = new ComboBox();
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
            l.ForeColor = SystemColors.GrayText;
            l.SetBounds(Margin16, y + 2, FieldLeft + FieldWidth - Margin16, height);
            Controls.Add(l);
            y += height + 6;
        }

        public void AddGap() { y += 8; }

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
            Button ok = new Button();
            ok.Text = "Сохранить";
            ok.SetBounds(FieldLeft + FieldWidth - 228, y, 110, 30);
            ok.Click += delegate
            {
                foreach (Action a in appliers) a();
                Settings.Save();
                DialogResult = DialogResult.OK;
            };
            Button cancel = new Button();
            cancel.Text = "Отмена";
            cancel.SetBounds(FieldLeft + FieldWidth - 110, y, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(ok);
            Controls.Add(cancel);
            ClientSize = new Size(FieldLeft + FieldWidth + Margin16, y + 30 + 14);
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
                f.AddNote("120 кадров — это просьба к телефону: iPhone сам решает, сколько кадров отдавать по AirPlay, и может остаться на 60. Проверить можно кнопкой «Замер задержки» в тестовой сборке — там видно число новых кадров в секунду.", 72);
                f.AddCombo("Декодер", "iphone.decoder",
                    new[] { "Автовыбор — GStreamer, Direct3D 12", "Экономный — GStreamer, Direct3D 11" },
                    new[] { "auto", "d3d11" });
                f.AddNote("Декодер превращает сжатое видео с телефона в картинку; оба варианта работают на видеокарте. "
                    + "Автовыбор: GStreamer сам берёт лучший декодер (обычно Direct3D 12) — ровная картинка, около 320 МБ памяти. "
                    + "Экономный: декодер Direct3D 11 (d3d11h265dec) — памяти втрое меньше, но на части ноутбуков рывки. "
                    + "В качестве «Совместимый (H.264)» всегда работает Direct3D 11.", 112);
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
                    new[] { "4 Мбит/с (слабая сеть)", "8 Мбит/с", "16 Мбит/с (обычно)", "24 Мбит/с", "32 Мбит/с (максимум качества)" },
                    new[] { "4", "8", "16", "24", "32" });
                f.AddCombo("Кодек", "android.codec",
                    new[] { "H.264 (работает везде)", "H.265 (лучше качество при том же битрейте)", "AV1 (только новые телефоны)" },
                    new[] { "h264", "h265", "av1" });
                f.AddNote("Выше 60 кадров и кодеки H.265/AV1 поддерживают не все телефоны: если вывод экрана не запускается, верните 60 кадров и H.264.", 54);
                f.AddCombo("Декодер", "android.hwdec",
                    new[] { "Видеокарта — FFmpeg, Direct3D 11", "Процессор — FFmpeg, программный" },
                    new[] { "1", "0" });
                f.AddNote("Декодер превращает сжатое видео с телефона в картинку. Видеокарта (D3D11VA): почти не грузит процессор; "
                    + "если она не справится, scrcpy сам перейдёт на программный. Процессор: работает везде, но нагрузка выше — "
                    + "выбирайте, если картинка чёрная или с полосами.", 76);

                f.AddHeader("Звук");
                f.AddCheck("Передавать звук телефона", "android.audio");
                f.AddCheck("Звук остаётся и на телефоне (Android 13 и новее)", "android.audiodup");
                f.AddCombo("Запас по звуку", "android.audiobuf",
                    new[] { "20 мс — минимальная задержка", "40 мс — обычно", "80 мс — если звук прерывается" },
                    new[] { "20", "40", "80" });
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
