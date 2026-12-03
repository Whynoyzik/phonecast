// Окна настроек iPhone и Android.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        readonly Panel content = new Panel { Dock = DockStyle.Fill, AutoScroll = true };

        public OptionsForm(string title)
        {
            Ui.Dialog(this, title);
            Controls.Add(content);
        }

        public void AddHeader(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Consolas", 11f, FontStyle.Bold);
            l.ForeColor = Theme.Text;
            l.SetBounds(Margin16, y + 4, FieldLeft + FieldWidth - Margin16, 24);
            content.Controls.Add(l);
            y += 32;
        }

        public ComboBox AddCombo(string label, string key, string[] names, string[] keyValues)
        {
            ComboBox combo = AddDropdown(label, names);
            int index = Array.IndexOf(keyValues, Settings.Get(key));
            if (index < 0) index = Array.IndexOf(keyValues, Settings.Default(key));
            combo.SelectedIndex = index >= 0 ? index : 0;
            appliers.Add(delegate { Settings.Set(key, keyValues[combo.SelectedIndex]); });
            return combo;
        }

        ComboBox AddDropdown(string label, string[] names)
        {
            Label caption = new Label { Text = label };
            caption.SetBounds(Margin16, y + 4, LabelWidth, 22);
            ComboBox combo = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            combo.Items.AddRange(names);
            combo.SetBounds(FieldLeft, y, FieldWidth, 26);
            content.Controls.Add(caption);
            content.Controls.Add(combo);
            y += 34;
            return combo;
        }

        public void AddAndroidBitrate()
        {
            string[] presets = Settings.AndroidBitratePresets;
            int manualIndex = presets.Length;
            string[] choices = new string[manualIndex + 1];
            for (int i = 0; i < presets.Length; i++)
                choices[i] = (int.Parse(presets[i], CultureInfo.InvariantCulture) * 1000) + " kbps";
            choices[manualIndex] = "Вручную";
            ComboBox combo = AddDropdown("Битрейт видео", choices);
            string preset = Settings.AndroidPresetBitrate();
            int manual = Settings.AndroidManualBitrate();
            combo.SelectedIndex = manual > 0 ? manualIndex : Array.IndexOf(presets, preset);

            Label label = new Label { Text = "Ручной битрейт" };
            label.SetBounds(Margin16, y + 4, LabelWidth, 22);
            NumericUpDown number = new NumericUpDown
            {
                AccessibleName = label.Text,
                Minimum = Settings.AndroidMinBitrateKbps,
                Maximum = Settings.AndroidMaxBitrateKbps,
                Increment = 1000,
                Value = manual > 0 ? manual : int.Parse(preset, CultureInfo.InvariantCulture) * 1000
            };
            number.SetBounds(FieldLeft, y, 120, 26);
            Label range = new Label
            {
                Text = $"от {Settings.AndroidMinBitrateKbps} до {Settings.AndroidMaxBitrateKbps} kbps",
                ForeColor = Theme.TextMuted
            };
            range.SetBounds(FieldLeft + 128, y + 4, FieldWidth - 128, 22);
            content.Controls.AddRange(new Control[] { label, number, range });

            void UpdateManualField()
            {
                bool enabled = combo.SelectedIndex == manualIndex;
                number.Enabled = label.Enabled = range.Enabled = enabled;
            }
            combo.SelectedIndexChanged += delegate { UpdateManualField(); };
            UpdateManualField();
            appliers.Add(delegate
            {
                if (combo.SelectedIndex == manualIndex)
                    Settings.Set("android.bitrate.custom", ((int)number.Value).ToString(CultureInfo.InvariantCulture));
                else
                {
                    Settings.Set("android.bitrate", presets[combo.SelectedIndex]);
                    Settings.Set("android.bitrate.custom", "0");
                }
            });
            y += 34;
        }

        public CheckBox AddCheck(string text, string key)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Checked = Settings.On(key);
            c.SetBounds(Margin16 + 2, y, FieldLeft + FieldWidth - Margin16, 24);
            content.Controls.Add(c);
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
            content.Controls.Add(l);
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
            Panel footer = new Panel { Dock = DockStyle.Bottom, Height = 50 };
            Button ok = new ThemedButton();
            ok.Text = "Сохранить";
            ok.SetBounds(FieldLeft + FieldWidth - 228, 6, 110, 30);
            Theme.Primary(ok);
            ok.Click += delegate
            {
                foreach (Action a in appliers) a();
                Settings.Save();
                DialogResult = DialogResult.OK;
            };
            Button cancel = new ThemedButton();
            cancel.Text = "Отмена";
            cancel.SetBounds(FieldLeft + FieldWidth - 110, 6, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            footer.Controls.Add(ok);
            footer.Controls.Add(cancel);
            Controls.Add(footer);
            ClientSize = new Size(FieldLeft + FieldWidth + Margin16, y + footer.Height);
            // Все строки созданы: раскрашиваем окно целиком, включая списки и флажки.
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96F, 96F);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Rectangle work = Screen.FromControl(Owner ?? this).WorkingArea;
            int height = work.Height - 24 * DeviceDpi / 96;
            if (Height <= height) return;
            Size = new Size(Math.Min(work.Width, Width + SystemInformation.VerticalScrollBarWidth), height);
            CenterToParent();
        }

    }

    static class SettingsDialogs
    {
        public static bool ShowIphone(IWin32Window owner)
        {
            using (OptionsForm f = new OptionsForm("Настройки iPhone"))
            {
                f.AddHeader("Картинка");
                ComboBox quality = f.AddCombo("Качество видео", "iphone.mode",
                    new[] { "Максимум — HEVC, родное разрешение", "Совместимый — H.264, до 1080p" },
                    new[] { "0", "1" });
#if TEST_BUILD
                ComboBox decoder = f.AddCombo("Декодер HEVC", "iphone.hevc.decoder",
                    new[] { "Авто (рекомендуется)", "Direct3D 12", "Direct3D 11", "Процессор" },
                    new[] { "auto", "d3d12", "d3d11", "software" });
                quality.SelectedIndexChanged += delegate { decoder.Enabled = quality.SelectedIndex == 0; };
                decoder.Enabled = quality.SelectedIndex == 0;
#endif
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
                f.AddAndroidBitrate();
                f.AddCombo("Кодек", "android.codec",
                    new[] { "H.264 (работает везде)", "H.265 (лучше качество при том же битрейте)", "AV1 (только новые телефоны)" },
                    new[] { "h264", "h265", "av1" });
                f.AddNote("Выше 60 кадров и кодеки H.265/AV1 поддерживают не все телефоны: если вывод экрана не запускается, верните 60 кадров и H.264.", 54);
#if TEST_BUILD
                f.AddCombo("Декодирование на ПК", "android.hwdec",
                    new[] { "Авто (рекомендуется)", "Direct3D 11 (D3D11VA)", "Процессор" },
                    new[] { "1", "d3d11va", "0" });
                f.AddNote("Direct3D 11 принудительно включает видеокарту. Если вывод не запускается, "
                    + "выберите «Авто» или «Процессор». Активный декодер виден в главном окне.", 55);
#else
                f.AddCombo("Декодирование на ПК", "android.hwdec",
                    new[] { "Авто (рекомендуется)", "Процессор" },
                    new[] { "1", "0" });
                f.AddNote("Авто использует видеокарту, когда это возможно. Если появляются полосы, серый экран или вылеты, "
                    + "попробуйте «Процессор». Активный декодер виден в главном окне.", 55);
#endif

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
