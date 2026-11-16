// Профили — готовые наборы настроек картинки одной кнопкой.
// Профиль меняет только то, что влияет на задержку, качество и нагрузку; звук, управление и окно не трогает.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    static class Profiles
    {
        public static readonly string[] Names = {
            "Обычный (рекомендуется)",
            "Минимальная задержка",
            "Максимум качества",
            "Слабый компьютер"
        };

        public const string CustomName = "Свои настройки";

        static readonly string[] Keys = {
            "iphone.mode", "iphone.fps", "iphone.decoder",
            "android.size", "android.fps", "android.bitrate", "android.codec", "android.audiobuf"
        };

        // Значения в порядке Keys. Кодек Android везде H.264: H.265 и AV1 есть не на всех телефонах.
        // Декодер iPhone везде автовыбор: явный Direct3D 11 давал рывки (замер 15.11.2026).
        static readonly string[][] Values = {
            // Обычный — значения по умолчанию
            new[] { "0", "60", "auto",   "0",    "60", "16", "h264", "40" },
            // Минимальная задержка — меньше данных в пути: H.264 для iPhone, Full HD и 8 Мбит/с для Android.
            // Запас звука оставлен 40 мс: 20 мс ниже значения scrcpy по умолчанию и даёт щелчки.
            new[] { "1", "60", "auto",   "1920", "60", "8",  "h264", "40" },
            // Максимум качества — родное разрешение и высокий битрейт
            new[] { "0", "60", "auto",   "0",    "60", "32", "h264", "40" },
            // Слабый компьютер — меньше кадров и пикселей, больше запас звука
            new[] { "1", "30", "auto",   "1280", "30", "8",  "h264", "80" },
        };

        public static readonly string[] Hints = {
            "iPhone: HEVC в родном разрешении, 60 к/с. Android: родное разрешение, 60 к/с, 16 Мбит/с.",
            "iPhone: H.264, 60 к/с. Android: до 1920 пикселей, 60 к/с, 8 Мбит/с.",
            "iPhone: HEVC в родном разрешении, 60 к/с. Android: родное разрешение, 60 к/с, 32 Мбит/с.",
            "iPhone: H.264, 30 к/с. Android: до 1280 пикселей, 30 к/с, 8 Мбит/с.",
        };

        public static void Apply(int index)
        {
            for (int i = 0; i < Keys.Length; i++) Settings.Set(Keys[i], Values[index][i]);
            Settings.Save();
        }

        /// <summary>Номер профиля, совпадающего с текущими настройками, или -1 («свои настройки»).</summary>
        public static int Current()
        {
            for (int p = 0; p < Values.Length; p++)
            {
                bool same = true;
                for (int i = 0; i < Keys.Length && same; i++) same = Settings.Get(Keys[i]) == Values[p][i];
                if (same) return p;
            }
            return -1;
        }
    }

    partial class MainForm
    {
        ComboBox profileBox;
        ToolTip profileTip;
        bool profileUpdating;

        /// <summary>Строка «Профиль» над блоками телефонов.</summary>
        void BuildProfileRow(int top)
        {
            Label l = new Label();
            l.Text = "Профиль";
            l.SetBounds(14, top + 4, 70, 22);

            profileBox = new ComboBox();
            profileBox.DropDownStyle = ComboBoxStyle.DropDownList;
            profileBox.Items.AddRange(Profiles.Names);
            profileBox.Items.Add(Profiles.CustomName);
            profileBox.SetBounds(88, top, 360, 26);
            profileTip = new ToolTip();
            profileBox.SelectedIndexChanged += delegate { ProfileChosen(); };

            Controls.Add(l);
            Controls.Add(profileBox);
            RefreshProfile();
        }

        /// <summary>Показывает профиль, совпадающий с текущими настройками (после окна настроек или при запуске).</summary>
        void RefreshProfile()
        {
            if (profileBox == null) return;
            int p = Profiles.Current();
            profileUpdating = true;
            profileBox.SelectedIndex = p >= 0 ? p : Profiles.Names.Length;
            profileUpdating = false;
            profileTip.SetToolTip(profileBox, p >= 0 ? Profiles.Hints[p] : "Настройки изменены вручную в окнах «Настройки».");
        }

        void ProfileChosen()
        {
            if (profileUpdating) return;
            int p = profileBox.SelectedIndex;
            if (p < 0 || p >= Profiles.Names.Length) { RefreshProfile(); return; }   // «Свои настройки» выбрать нельзя
            if (p == Profiles.Current()) return;
            Profiles.Apply(p);
            AppLog.Write("профиль: " + Profiles.Names[p] + "; настройки: " + Settings.Dump());
            RefreshProfile();
            iphoneSummary.Text = Settings.IphoneSummary();
            if (androidSummary != null) androidSummary.Text = Settings.AndroidSummary();
            // Новые настройки действуют с запуска: если что-то уже работает, перезапускаем.
            if (proc != null) StartUxplay();
            if (scrcpyProc != null) { StopAndroid(); EnsureFirewall(); StartAndroid(); }
        }
    }
}
