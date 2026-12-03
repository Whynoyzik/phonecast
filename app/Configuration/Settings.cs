// Настройки программы: хранение в PhoneCast.ini и перевод в параметры UxPlay и scrcpy.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PhoneCast
{
    static class Settings
    {
        static readonly Dictionary<string, string> values = new Dictionary<string, string>();
        static string path;

        static readonly string[,] Defaults = {
            // iPhone
            { "iphone.mode", "0" },        // 0 — HEVC, родное разрешение; 1 — H.264, высота 1080
            { "iphone.fps", "60" },
            { "iphone.audio", "1" },
            { "iphone.fullscreen", "0" },
            { "iphone.autostart", "0" },
            { "iphone.hevc.decoder", "auto" },  // выбор декодера HEVC в тестовой сборке
            // Android
            { "android.size", "0" },       // наибольшая сторона в пикселях, 0 — родное разрешение
            { "android.fps", "60" },
            { "android.bitrate", "16" },   // Мбит/с
            { "android.codec", "h264" },
            { "android.bitrate.custom", "0" },   // собственный битрейт в kbps, 0 = использовать список
            { "android.audio", "1" },
            { "android.audiodup", "0" },   // звук остаётся и на телефоне
            { "android.audiobuf", "40" },  // мс
            { "android.control", "1" },
            { "android.screenoff", "0" },
            { "android.touches", "0" },
            { "android.borderless", "0" },
            { "android.ontop", "0" },
            { "android.hwdec", "1" },      // 1 — авто, 0 — процессор, d3d11va — ручной выбор в тестовой сборке
            // общее
            { "firewall.declined", "0" },  // отказ от разрешения в брандмауэре: "0" или пути программ, для которых отказались
            { "android.lastdevice", "" },  // телефон, с которого последний раз шёл вывод экрана (для подсказки)
        };

        public static void Load(string dir)
        {
            path = Path.Combine(dir, "PhoneCast.ini");
            values.Clear();
            for (int i = 0; i < Defaults.GetLength(0); i++) values[Defaults[i, 0]] = Defaults[i, 1];
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                    if (key == "mode") key = "iphone.mode";   // файл от версий до 0.4
                    if (values.ContainsKey(key)) values[key] = value;
                }
            }
            catch { }
        }

        public static void Save()
        {
            string temp = path + ".tmp";
            try
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < Defaults.GetLength(0); i++) sb.Append(Defaults[i, 0]).Append('=').Append(values[Defaults[i, 0]]).Append("\r\n");
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch { }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        public static string Get(string key)
        {
            string v;
            if (values.TryGetValue(key, out v)) return v;
            return "";
        }

        public static string Default(string key)
        {
            for (int i = 0; i < Defaults.GetLength(0); i++) if (Defaults[i, 0] == key) return Defaults[i, 1];
            return "";
        }

        /// <summary>Значение из файла, если оно входит в разрешённый набор, иначе значение по умолчанию.</summary>
        static string Allowed(string key, params string[] allowed)
        {
            string v = values[key];
            if (Array.IndexOf(allowed, v) >= 0) return v;
            for (int i = 0; i < Defaults.GetLength(0); i++) if (Defaults[i, 0] == key) return Defaults[i, 1];
            return allowed[0];
        }
        public static void Set(string key, string value) { values[key] = value; }
        public static bool On(string key) { return values[key] == "1"; }

        public static int Int(string key)
        {
            int v;
            if (int.TryParse(values[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            for (int i = 0; i < Defaults.GetLength(0); i++) if (Defaults[i, 0] == key) return int.Parse(Defaults[i, 1]);
            return 0;
        }

        /// <summary>Только технические настройки с проверенными значениями, без путей и данных устройства.</summary>
        public static string Dump()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Defaults.GetLength(0); i++)
            {
                string key = Defaults[i, 0];
                if (key == "firewall.declined" || key == "android.lastdevice") continue;
                string value = key switch
                {
                    "android.codec" => Allowed(key, "h264", "h265", "av1"),
                    "android.hwdec" => AndroidDecoderMode(),
                    "iphone.hevc.decoder" => IphoneHevcDecoder(),
                    _ => Int(key).ToString(CultureInfo.InvariantCulture)
                };
                sb.Append(key).Append('=').Append(value).Append(' ');
            }
            return sb.ToString().Trim();
        }

        // ---------- iPhone (UxPlay) ----------

        public static string IphoneHevcDecoder() => Allowed("iphone.hevc.decoder", "auto", "d3d12", "d3d11", "software");

        public static string UxplayArgs()
        {
            string fps = Allowed("iphone.fps", "60", "30", "120");
            StringBuilder a = new StringBuilder();
            if (Int("iphone.mode") == 1)
            {
                // compliance=flexible: декодер H.264 отдаёт кадр сразу, не придерживая его в буфере
                // переупорядочивания (иначе картинка отстаёт до секунды).
                a.Append("-s 1920x1080@" + fps + " -vd \"d3d11h264dec compliance=flexible\"");
            }
            else
            {
                // В обычной сборке декодер HEVC выбирает GStreamer.
                a.Append("-h265 -s 2532x2532@" + fps);
            }
            a.Append(" -fps " + fps);
            if (!On("iphone.audio")) a.Append(" -as 0");
            if (On("iphone.fullscreen")) a.Append(" -fs");
#if TEST_BUILD
            // Данные о производительности от клиента раз в секунду — для окна счётчика FPS.
            a.Append(" -FPSdata");
#endif
            return a.ToString();
        }

        /// <summary>Частота кадров Android, которая реально уйдёт в scrcpy (после проверки значения из файла).</summary>
        public static int AndroidFps() { return int.Parse(Allowed("android.fps", "30", "60", "90", "120")); }

        public static string IphoneSummary()
        {
            return (Int("iphone.mode") == 1 ? "H.264, высота 1080" : "HEVC, родное разрешение")
                + " · " + Allowed("iphone.fps", "60", "30", "120") + " к/с · звук " + (On("iphone.audio") ? "вкл" : "выкл");
        }

        // ---------- Android (scrcpy) ----------

        public static readonly string[] AndroidBitratePresets = { "4", "8", "16", "24", "32" };
        public const int AndroidMinBitrateKbps = 1000;
        public const int AndroidMaxBitrateKbps = 50000;

        public static string AndroidPresetBitrate() => Allowed("android.bitrate", AndroidBitratePresets);

        public static int AndroidManualBitrate()
        {
            int value = Int("android.bitrate.custom");
            return value >= AndroidMinBitrateKbps && value <= AndroidMaxBitrateKbps ? value : 0;
        }

        public static string AndroidDecoderMode()
        {
#if TEST_BUILD
            return Allowed("android.hwdec", "1", "0", "d3d11va");
#else
            return Allowed("android.hwdec", "1", "0");
#endif
        }

        public static string ScrcpyArgs(string serial, string windowTitle)
        {
            StringBuilder a = new StringBuilder();
            a.Append("--serial=" + serial + " --window-title=\"" + windowTitle + "\"");
            // Все значения берутся из разрешённых наборов: файл настроек не должен добавлять свои параметры.
            a.Append(" --max-fps=" + Allowed("android.fps", "30", "60", "90", "120"));
            int customBitrate = AndroidManualBitrate();
            if (customBitrate > 0)
                a.Append(" --video-bit-rate=" + customBitrate + "K");
            else
                a.Append(" --video-bit-rate=" + AndroidPresetBitrate() + "M");
            a.Append(" --video-codec=" + Allowed("android.codec", "h264", "h265", "av1"));
            string size = Allowed("android.size", "0", "1920", "1280");
            if (size != "0") a.Append(" --max-size=" + size);
            // --print-fps: scrcpy раз в секунду сообщает частоту кадров; PhoneCast пишет в журнал провалы и итог.
            a.Append(" --disable-screensaver --print-fps");
            if (On("android.audio"))
            {
                a.Append(" --audio-buffer=" + Allowed("android.audiobuf", "40", "80"));
                if (On("android.audiodup")) a.Append(" --audio-source=playback --audio-dup");
            }
            else a.Append(" --no-audio");
            if (On("android.control"))
            {
                // Эти три возможности scrcpy разрешает только вместе с управлением телефоном.
                // --keep-active держит экран включённым, --turn-screen-off его гасит — одновременно не нужны.
                if (!On("android.screenoff")) a.Append(" --keep-active");
                if (On("android.screenoff")) a.Append(" --turn-screen-off");
                if (On("android.touches")) a.Append(" --show-touches");
            }
            else a.Append(" --no-control");
            switch (AndroidDecoderMode())
            {
                case "0": a.Append(" --hwdec=disabled"); break;
                case "d3d11va": a.Append(" --hwdec=d3d11va"); break;
            }
            if (On("android.borderless")) a.Append(" --window-borderless");
            if (On("android.ontop")) a.Append(" --always-on-top");
            return a.ToString();
        }

        public static string AndroidSummary()
        {
            int size = int.Parse(Allowed("android.size", "0", "1920", "1280"));
            int customBitrate = AndroidManualBitrate();
            string bitrateText = customBitrate > 0
                ? customBitrate + " kbps (вручную)"
                : (int.Parse(AndroidPresetBitrate()) * 1000) + " kbps";
            string decoder = AndroidDecoderMode() switch
            {
                "0" => "процессор",
                "d3d11va" => "Direct3D 11",
                _ => "авто"
            };
            return (size == 0 ? "родное разрешение" : "до " + size + " пикс.")
                + " · " + AndroidFps() + " к/с · " + bitrateText + " · "
                + Allowed("android.codec", "h264", "h265", "av1").ToUpperInvariant().Replace("H26", "H.26")
                + " · режим " + decoder
                + " · звук " + (On("android.audio") ? "вкл" : "выкл");
        }
    }
}
