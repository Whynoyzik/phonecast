// Журнал технических событий и отчёт для кнопки «Записать лог».
using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;

namespace PhoneCast
{
    static class AppInfo
    {
        public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version.ToString(3);
#if LOCAL_RECEIVER
        public static string Title { get; } = "PhoneCast " + Version + " (локальная USB)";
#elif TEST_BUILD
        public static string Title { get; } = "PhoneCast " + Version + " (тестовая сборка)";
#else
        public static string Title { get; } = "PhoneCast " + Version;
#endif
    }

    static class AppLog
    {
        const string CurrentFile = "phonecast.events.log";
        const string PreviousFile = "phonecast.events.prev.log";
        const int MaxJournalBytes = 1024 * 1024;
        const int ReportTailBytes = 200 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly object gate = new object();
        static string directory;
        static bool writeFailed;

        public static void Init(string dir)
        {
            lock (gate)
            {
                directory = dir;
                writeFailed = false;
                Write("===== запуск " + AppInfo.Title + " =====");
            }
        }

        // Сюда передаются только заранее сформированные события и технические значения.
        // Вывод процессов, тексты исключений, адреса, имена и пути остаются вне журнала.
        public static void Write(string message)
        {
            lock (gate)
            {
                if (directory == null) return;
                try
                {
                    string current = Path.Combine(directory, CurrentFile);
                    string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message.ReplaceLineEndings(" | ")}\r\n";
                    FileInfo info = new FileInfo(current);
                    if (info.Exists && info.Length + Utf8.GetByteCount(line) > MaxJournalBytes)
                        File.Move(current, Path.Combine(directory, PreviousFile), true);
                    File.AppendAllText(current, line, Utf8);
                }
                catch { writeFailed = true; }
            }
        }

        public static string ErrorCode(Exception error) => $"{error.GetType().Name} (0x{error.HResult:X8})";

        public static void SaveReport(string dir, string uxplayPath, string destination)
        {
            string target = Path.GetFullPath(destination);
            foreach (string name in new[] { CurrentFile, PreviousFile })
                if (string.Equals(target, Path.GetFullPath(Path.Combine(dir, name)), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Выберите отдельный файл для отчёта.");

            string temp = Path.Combine(Path.GetDirectoryName(target), ".PhoneCast-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, BuildReport(dir, uxplayPath), new UTF8Encoding(true));
                File.Move(temp, target, true);
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }

        public static string BuildReport(string dir, string uxplayPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Отчёт PhoneCast");
            sb.AppendLine("Версия: " + AppInfo.Title);
            sb.AppendLine($"Время: {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
            sb.AppendLine("Windows: " + WindowsName() + (Environment.Is64BitOperatingSystem ? ", 64 бита" : ", 32 бита"));
            sb.AppendLine("UxPlay: " + (File.Exists(uxplayPath) ? "найден" : "не найден"));
            sb.AppendLine("Настройки: " + Settings.Dump());
            sb.AppendLine("scrcpy: " + (Scrcpy.Version != null ? "версия " + Scrcpy.Version.ToString(3) : "не найден"));
            try
            {
                int wifi = 0, ethernet = 0, other = 0;
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    switch (adapter.NetworkInterfaceType)
                    {
                        case NetworkInterfaceType.Wireless80211: wifi++; break;
                        case NetworkInterfaceType.Ethernet:
                        case NetworkInterfaceType.GigabitEthernet:
                        case NetworkInterfaceType.FastEthernetFx:
                        case NetworkInterfaceType.FastEthernetT: ethernet++; break;
                        default: other++; break;
                    }
                }
                sb.AppendLine($"Активные подключения: Wi-Fi {wifi}, Ethernet {ethernet}, другие {other}");
            }
            catch (Exception ex) { sb.AppendLine("Не удалось проверить сеть: " + ErrorCode(ex)); }
            sb.AppendLine();

            lock (gate)
            {
                if (writeFailed) sb.AppendLine("Некоторые события не удалось записать.");
                // Журналы старого формата могли содержать личные данные и не читаются.
                AppendTail(sb, "Предыдущая часть журнала", Path.Combine(dir, PreviousFile));
                AppendTail(sb, "Текущая часть журнала", Path.Combine(dir, CurrentFile));
            }
            return sb.ToString();
        }

        static string WindowsName()
        {
            try
            {
                using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                int.TryParse(Convert.ToString(k.GetValue("CurrentBuild")), out int build);
                string name = Convert.ToString(k.GetValue("ProductName"));
                if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                return name + " " + k.GetValue("DisplayVersion") + ", сборка " + build;
            }
            catch { return Environment.OSVersion.VersionString; }
        }

        static void AppendTail(StringBuilder sb, string title, string file)
        {
            sb.AppendLine("--- " + title + " ---");
            try
            {
                using FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long length = stream.Length;
                int count = (int)Math.Min(length, ReportTailBytes);
                stream.Position = length - count;
                byte[] buffer = new byte[count];
                int read = stream.ReadAtLeast(buffer, count, false);
                int start = 0;
                if (length > count)
                {
                    sb.AppendLine("(показан конец файла)");
                    // Отступаем до целой строки, в том числе если срез попал в середину UTF-8 символа.
                    int newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
                    start = newline < 0 ? read : newline + 1;
                }
                sb.AppendLine(Utf8.GetString(buffer, start, read - start).TrimEnd());
            }
            catch (FileNotFoundException) { sb.AppendLine("(файла нет)"); }
            catch (Exception ex) { sb.AppendLine("Ошибка чтения: " + ErrorCode(ex)); }
            sb.AppendLine();
        }
    }
}
