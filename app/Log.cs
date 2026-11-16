// Журнал работы приложения и сборка отчёта для кнопки «Записать лог».
using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace PhoneCast
{
    static class AppInfo
    {
        public const string Version = "0.5.3";
#if TEST_BUILD
        public const string Title = "PhoneCast " + Version + " (тестовая сборка)";
#else
        public const string Title = "PhoneCast " + Version;
#endif
    }

    /// <summary>Журнал событий приложения: что нажато, что показано, что ответили adb и OBS.</summary>
    static class AppLog
    {
        static readonly object gate = new object();
        static string path;

        public static void Init(string dir)
        {
            path = Path.Combine(dir, "phonecast.log");
            try
            {
                // Историю прошлых запусков сохраняем, но не даём файлу расти бесконечно.
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Delete(path);
            }
            catch { }
            Write("===== запуск " + AppInfo.Title + ", " + DateTime.Now.ToString("dd.MM.yyyy") + " =====");
        }

        public static void Write(string line)
        {
            if (path == null) return;
            lock (gate)
            {
                try
                {
                    File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + (line ?? "").Replace("\r", "").Replace("\n", " | ") + "\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }

        /// <summary>Один текстовый файл со всем, что нужно для разбора проблемы.</summary>
        public static string BuildReport(string dir, string uxplayPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Отчёт PhoneCast");
            sb.AppendLine("Версия: " + AppInfo.Title);
            sb.AppendLine("Время: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"));
            sb.AppendLine("Windows: " + WindowsName() + (Environment.Is64BitOperatingSystem ? ", 64 бита" : ", 32 бита"));
            sb.AppendLine("Папка программы: " + dir);
            sb.AppendLine("UxPlay: " + uxplayPath + (File.Exists(uxplayPath) ? "" : " (НЕТ ФАЙЛА)"));
            sb.AppendLine("Настройки: " + Settings.Dump());
            sb.AppendLine("scrcpy: " + (Scrcpy.Dir != null ? Scrcpy.Dir + ", версия " + Scrcpy.Version.ToString(3) : "не найден"));
            sb.AppendLine();

            sb.AppendLine("--- Сетевые подключения ---");
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    StringBuilder ips = new StringBuilder();
                    foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork) ips.Append(a.Address + " ");
                    sb.AppendLine(n.Name + " [" + n.NetworkInterfaceType + ", " + n.Description + "]: " + ips.ToString().Trim());
                }
            }
            catch (Exception ex) { sb.AppendLine("ошибка: " + ex.Message); }
            sb.AppendLine();

            // adb опрашиваем, только если он уже работает: его первый запуск открывает сетевой поиск телефонов,
            // и Windows показала бы свой запрос брандмауэра посреди сохранения лога.
            bool adbRunning = false;
            try { adbRunning = System.Diagnostics.Process.GetProcessesByName("adb").Length > 0; } catch { }
            if (Scrcpy.Dir != null && !adbRunning)
            {
                sb.AppendLine("--- Android: adb не запущен (телефон в этом сеансе не подключали) ---");
                sb.AppendLine();
            }
            if (Scrcpy.Dir != null && adbRunning)
            {
                sb.AppendLine("--- Android: adb devices ---");
                try { sb.AppendLine(Adb.Run("devices -l", 6000).Trim()); } catch (Exception ex) { sb.AppendLine("ошибка: " + ex.Message); }
                sb.AppendLine("--- Android: adb mdns services ---");
                try { sb.AppendLine(Adb.Run("mdns services", 6000).Trim()); } catch (Exception ex) { sb.AppendLine("ошибка: " + ex.Message); }
                sb.AppendLine();
            }

            AppendFile(sb, "Журнал приложения (phonecast.log)", Path.Combine(dir, "phonecast.log"));
            AppendFile(sb, "iPhone: UxPlay, текущий запуск (uxplay.log)", Path.Combine(dir, "uxplay.log"));
            AppendFile(sb, "iPhone: UxPlay, прошлый запуск (uxplay.prev.log)", Path.Combine(dir, "uxplay.prev.log"));
            AppendFile(sb, "Android: scrcpy, последний вывод экрана (scrcpy.log)", Path.Combine(dir, "scrcpy.log"));
            AppendFile(sb, "Android: scrcpy, предыдущий вывод экрана (scrcpy.prev.log)", Path.Combine(dir, "scrcpy.prev.log"));
            return sb.ToString();
        }

        /// <summary>Название и сборка Windows из реестра (Environment.OSVersion без манифеста врёт).</summary>
        static string WindowsName()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    int.TryParse(Convert.ToString(k.GetValue("CurrentBuild")), out build);
                    string name = Convert.ToString(k.GetValue("ProductName"));
                    // В реестре Windows 11 по историческим причинам записана как «Windows 10».
                    if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    return name + " " + k.GetValue("DisplayVersion") + ", сборка " + build;
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }

        static void AppendFile(StringBuilder sb, string title, string file)
        {
            sb.AppendLine("--- " + title + " ---");
            try
            {
                if (!File.Exists(file)) { sb.AppendLine("(файла нет)"); sb.AppendLine(); return; }
                const int limit = 200 * 1024;
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length > limit)
                    {
                        fs.Seek(-limit, SeekOrigin.End);
                        sb.AppendLine("(показан только конец файла)");
                    }
                    using (StreamReader r = new StreamReader(fs, Encoding.UTF8)) sb.AppendLine(r.ReadToEnd().TrimEnd());
                }
            }
            catch (Exception ex) { sb.AppendLine("ошибка чтения: " + ex.Message); }
            sb.AppendLine();
        }
    }
}
