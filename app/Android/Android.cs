// Раздел Android: трансляция экрана через scrcpy по USB или Wi‑Fi.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
    enum AndroidTransport { Wifi, Usb }

    /// <summary>Поиск установленного scrcpy: скачанное обновление, папка рядом с программой, папка разработки.</summary>
    static class Scrcpy
    {
        public static string Dir;       // папка с scrcpy.exe и adb.exe
        public static Version Version;  // её версия
        static bool locateCached;       // повторно сканируем папки только после установки обновления

        public static string DataRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PhoneCast\scrcpy");
            }
        }

        public static bool Locate(string appDir)
        {
            // RefreshAndroidIdle вызывается часто: возвращаем сохранённый результат, включая «не найдено».
            if (locateCached) return Dir != null;
            Dir = null;
            Version = null;
            List<string> candidates = new List<string>();
            AddWithChildren(candidates, DataRoot);
            AddWithChildren(candidates, Path.Combine(appDir, "scrcpy"));
            AddWithChildren(candidates, Path.GetFullPath(Path.Combine(appDir, @"..\third_party\scrcpy")));
            foreach (string c in candidates)
            {
                if (!File.Exists(Path.Combine(c, "scrcpy.exe")) || !File.Exists(Path.Combine(c, "adb.exe"))) continue;
                Version v = ReadVersion(c);
                if (Dir == null || v > Version) { Dir = c; Version = v; }
            }
            locateCached = true;
            return Dir != null;
        }

        /// <summary>После установки обновления разрешает Locate один раз найти новую папку.</summary>
        public static void InvalidateCache()
        {
            // Dir и Version оставляем до следующего Locate: во время вывода продолжает работать прежний scrcpy.
            locateCached = false;
        }

        static void AddWithChildren(List<string> list, string root)
        {
            if (!Directory.Exists(root)) return;
            list.Add(root);
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(dir.TrimEnd('\\', '/'));
                    // Недокачанные и ещё распаковываемые комплекты нельзя считать установленными.
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".download", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(dir);
                }
            }
            catch { }
        }

        static Version ReadVersion(string dir)
        {
            try
            {
                string marker = Path.Combine(dir, "version.txt");
                string text = File.Exists(marker) ? File.ReadAllText(marker) : Path.GetFileName(dir.TrimEnd('\\'));
                Version v = ParseVersion(text);
                if (v != null) return v;
                // Не запускаем scrcpy ради версии: Locate работает на потоке окна и не должен его блокировать.
            }
            catch { }
            return new Version(0, 0, 0);
        }

        public static Version ParseVersion(string text)
        {
            Match m = Regex.Match(text ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }
    }

    class MdnsService
    {
        public string Name, Type, Address;
        public bool IsPairing { get { return Type.IndexOf("pairing", StringComparison.Ordinal) >= 0; } }
        public string Host { get { int i = Address.LastIndexOf(':'); return i > 0 ? Address.Substring(0, i) : Address; } }
    }

    /// <summary>Обёртка над adb.exe из комплекта scrcpy.</summary>
    static class Adb
    {
        public static string RunProcess(string exe, string args, int timeoutMs)
        {
            ProcessStartInfo psi = Proc.Captured(exe, args);
            StringBuilder sb = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                System.Threading.ManualResetEvent eofOut = new System.Threading.ManualResetEvent(false);
                System.Threading.ManualResetEvent eofErr = new System.Threading.ManualResetEvent(false);
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data == null) eofOut.Set(); else lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data == null) eofErr.Set(); else lock (sb) sb.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    lock (sb) sb.AppendLine("(превышено время ожидания)");
                }
                else
                {
                    // Дочитываем вывод, но не дольше двух секунд: WaitForExit() без срока ждал бы конца потоков,
                    // а их может удерживать открытыми фоновый процесс adb, запущенный этой же командой.
                    eofOut.WaitOne(2000);
                    eofErr.WaitOne(2000);
                }
            }
            lock (sb) return sb.ToString();
        }

        /// <summary>Программа закрывается: новые команды adb не запускаем, чтобы не оживить его фоновый процесс.</summary>
        public static volatile bool ShuttingDown;
        public static volatile bool adbUsed;  // в этом сеансе PhoneCast действительно запускал adb

        public static string Run(string args, int timeoutMs)
        {
            if (ShuttingDown && args != "kill-server") return "";
            adbUsed = true;
            return RunProcess(Path.Combine(Scrcpy.Dir, "adb.exe"), args, timeoutMs);
        }

        static readonly Regex ReService = new Regex(@"^(\S+)\s+(_adb-tls-(?:pairing|connect)\._tcp)\.?\s+(\S+:\d+)(?:\s.*)?$", RegexOptions.Multiline);

        /// <summary>Уникальный идентификатор устройства: имя mDNS-службы без суффикса «(2)» и без типа службы.</summary>
        static string GuidOf(string serial)
        {
            int tls = serial.IndexOf("._adb-tls-", StringComparison.Ordinal);
            if (tls >= 0) serial = serial.Substring(0, tls);
            int space = serial.IndexOf(" (", StringComparison.Ordinal);
            if (space >= 0) serial = serial.Substring(0, space);
            return serial;
        }

        /// <summary>Телефоны, которые объявляют себя в сети: ждут сопряжения или готовы к подключению.</summary>
        public static List<MdnsService> Services()
        {
            List<MdnsService> list = new List<MdnsService>();
            HashSet<string> seen = new HashSet<string>();
            foreach (Match m in ReService.Matches(Run("mdns services", 8000).Replace("\r", "")))
            {
                // Один телефон часто объявляет одну и ту же службу дважды (имя и имя «(2)») — берём первое.
                if (!seen.Add(GuidOf(m.Groups[1].Value))) continue;
                MdnsService s = new MdnsService();
                s.Name = m.Groups[1].Value;
                s.Type = m.Groups[2].Value;
                s.Address = m.Groups[3].Value;
                list.Add(s);
            }
            return list;
        }

        public static bool Pair(string address, string code, out string output)
        {
            output = Run("pair " + address + " " + code, 20000).Trim();
            bool paired = output.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0;
            AppLog.Write(paired ? "adb pair: успешно" : "adb pair: не удалось");
            return paired;
        }

        // Не повторяем adb connect к одному адресу чаще раза в несколько секунд: когда телефон ещё не поднял
        // порт, повторные попытки только засоряют журнал и грузят демон (пользователь ждёт до полминуты).
        static readonly Dictionary<string, DateTime> connectTried = new Dictionary<string, DateTime>();

        public static bool Connect(string address, out string output)
        {
            DateTime now = DateTime.UtcNow;
            lock (connectTried)
            {
                DateTime last;
                if (connectTried.TryGetValue(address, out last) && (now - last).TotalSeconds < 5)
                {
                    output = "(пропущено: недавняя попытка к этому адресу)";
                    return false;
                }
                connectTried[address] = now;
            }
            output = Run("connect " + address, 15000).Trim();
            bool connected = output.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0
                && output.IndexOf("failed", StringComparison.OrdinalIgnoreCase) < 0;
            AppLog.Write(connected ? "adb connect: успешно" : "adb connect: не удалось");
            return connected;
        }

        // Та же классификация, которую scrcpy использует для --select-usb.
        static AndroidTransport? DeviceTransport(string serial)
        {
            if (serial.StartsWith("emulator-", StringComparison.Ordinal)) return null;
            return serial.Contains(':') || serial.Contains("adb-tls-connect", StringComparison.Ordinal)
                ? AndroidTransport.Wifi : AndroidTransport.Usb;
        }

        public static List<string> Devices() => ReadDevices(null, out _);

        public static List<string> ReadDevices(AndroidTransport? transport, out bool unauthorized)
        {
            return ParseDevices(Run("devices", 8000), transport, out unauthorized);
        }

        /// <summary>Готовые устройства выбранного типа. Дубликаты mDNS сводятся к одной записи.</summary>
        internal static List<string> ParseDevices(string output, AndroidTransport? transport, out bool unauthorized)
        {
            unauthorized = false;
            Dictionary<string, string> best = new Dictionary<string, string>();
            foreach (string line in output.Replace("\r", "").Split('\n'))
            {
                string[] parts = line.Split('\t');
                if (parts.Length != 2) continue;
                string serial = parts[0].Trim();
                if (serial.Length == 0 || (transport.HasValue && DeviceTransport(serial) != transport)) continue;
                string state = parts[1].Trim();
                if (state == "unauthorized") unauthorized = true;
                if (state != "device") continue;
                string guid = DeviceTransport(serial) == AndroidTransport.Wifi ? GuidOf(serial) : serial;
                string existing;
                if (!best.TryGetValue(guid, out existing)) best[guid] = serial;
                // Предпочитаем запись без суффикса «(2)»: она и есть основное имя службы.
                else if (existing.IndexOf(" (", StringComparison.Ordinal) >= 0 && serial.IndexOf(" (", StringComparison.Ordinal) < 0)
                    best[guid] = serial;
            }
            return new List<string>(best.Values);
        }

        /// <summary>
        /// Серийный номер готового устройства с данным IP-адресом (только что сопряжённый телефон), иначе null.
        /// Устройство по Wi‑Fi значится либо как «IP:порт», либо под именем своей службы в сети.
        /// </summary>
        public static string FindByHost(string host)
        {
            List<MdnsService> services = Services();
            foreach (MdnsService s in services)
            {
                if (s.IsPairing || s.Host != host) continue;
                string ignored;
                Connect(s.Address, out ignored);
            }
            foreach (string d in ReadDevices(AndroidTransport.Wifi, out _))
            {
                if (d.StartsWith(host + ":", StringComparison.Ordinal)) return d;
                foreach (MdnsService s in services)
                    if (!s.IsPairing && s.Host == host && d.StartsWith(s.Name, StringComparison.Ordinal)) return d;
            }
            return null;
        }

        /// <summary>В режиме Wi‑Fi при необходимости ищет в сети уже сопряжённые устройства.</summary>
        public static List<string> ConnectKnown(AndroidTransport transport, out bool unauthorized)
        {
            List<string> devices = ReadDevices(transport, out unauthorized);
            if (transport == AndroidTransport.Usb || devices.Count > 0) return devices;
            foreach (MdnsService s in Services())
            {
                if (s.IsPairing) continue;
                string ignored;
                Connect(s.Address, out ignored);
            }
            return ReadDevices(transport, out unauthorized);
        }

        public static string MatchDevice(List<string> devices, string preferred)
        {
            if (preferred == null) return null;
            if (devices.Contains(preferred)) return preferred;
            if (DeviceTransport(preferred) != AndroidTransport.Wifi) return null;
            return devices.Find(serial => GuidOf(serial) == GuidOf(preferred));
        }

        internal static string QuoteSerial(string serial)
        {
            // scrcpy разбирает командную строку Windows: сохраняем пробелы в mDNS-суффиксе «(2)».
            string escaped = Regex.Replace(serial, @"(\\*)""", "$1$1\\\"");
            return "\"" + Regex.Replace(escaped, @"\\+$", "$&$&") + "\"";
        }
    }

    partial class MainForm
    {
        const int AndroidSectionHeight = 252;

        Label androidStatus;
        Button btnAndroidConnect, btnAndroidStart, btnAndroidSettings;
        Label androidSummary;
        LinkLabel btnScrcpyUpdate;
        Process scrcpyProc;
        int scrcpyExited;       // защита от двойного вызова OnScrcpyExited
#if TEST_BUILD
        FpsWindow fpsWindow;    // отдельное окно счётчика частоты кадров во время вывода
        int androidFpsCurrent;
#endif
        string androidDevice = "";
        string lastScrcpyError = "";
        bool deviceLost;          // scrcpy сообщил, что телефон пропал (а не окно закрыли)
        int androidSession;       // растёт при каждом запуске и остановке: отложенные продолжения сверяются с ним
        string preferredSerial;   // телефон, выбранный при сопряжении или использованный в прошлый раз
        bool androidWanted;       // пользователь включил вывод экрана и не выключал его
        int reconnectAttempt;
        const int ReconnectAttempts = 3;

        static AndroidTransport SelectedAndroidTransport => Settings.On("android.transport") ? AndroidTransport.Usb : AndroidTransport.Wifi;
        static string TransportName(AndroidTransport transport) => transport == AndroidTransport.Usb ? "USB" : "Wi‑Fi";

        void BuildAndroidSection(int top)
        {
            Panel connection = Card(androidPage, 0, top, 566, 212);
            Caption(connection, "Подключение Android", 22, 14, 522, 35, 15, true);
            androidStatus = Caption(connection, "", 22, 51, 522, 62, 10.5f);
            androidDecoderStatus = Caption(connection, "", 22, 113, 522, 24, 10);
            btnAndroidConnect = ActionButton(connection, "Новое подключение", 22, 148, 252, 44, ConnectAndroid);
            btnAndroidStart = ActionButton(connection, "Запустить трансляцию", 292, 148, 252, 44, ToggleAndroid, true);

            Panel details = Card(androidPage, 0, top + 228, 566, 182);
            Caption(details, "Видео и звук", 22, 11, 522, 30, 14, true);
            androidSummary = Caption(details, Settings.AndroidSummary(), 22, 43, 522, 42, 10.5f);
            btnAndroidSettings = ActionButton(details, "Настройки Android", 22, 91, 522, 40, () =>
            {
                if (!SettingsDialogs.ShowAndroid(this)) return;
                androidSummary.Text = Settings.AndroidSummary();
                RefreshProfile();
                if (scrcpyProc != null && NoticeDialog.Show(this,
                    "Настройки сохранены. Перезапустить трансляцию сейчас? Если отложить, изменения вступят в силу при следующем запуске.",
                    "Настройки Android", MessageBoxButtons.YesNo) == DialogResult.Yes) RestartAndroid();
            });

            LinkLabel Link(int left, string text, Action click)
            {
                var link = new GlassLink { Text = text, Font = Font, BackColor = Surface, LinkColor = Theme.Accent,
                    ActiveLinkColor = Theme.Text, VisitedLinkColor = Theme.Accent, TextAlign = ContentAlignment.MiddleCenter };
                link.SetBounds(left, 138, 252, 30);
                link.LinkClicked += delegate { click(); };
                details.Controls.Add(link);
                return link;
            }
            btnScrcpyUpdate = Link(22, "Проверить обновления", () => UpdateScrcpyClicked());
            Link(292, "Открыть Miracast", () => OpenMiracastReceiver());

            // A cancelled close (minimize to tray) must preserve the located scrcpy path.
            RefreshAndroidIdle();
        }

        void SetAndroidStatus(string text, Color color)
        {
            SetAndroidStatus(text, color, true);
        }

        void SetAndroidStatus(string text, Color color, bool log)
        {
            if (log) AppLog.Write("Android: " + text);
            if (androidStatus == null) return;
            btnAndroidConnect.Enabled = Scrcpy.Dir != null && !androidWanted && scrcpyProc == null;
            androidStatus.Text = text;
            androidStatus.ForeColor = color; MarkSessions();
        }

        /// <summary>Состояние, когда трансляция не идёт.</summary>
        void RefreshAndroidIdle()
        {
            if (androidStatus == null) return;
            if (!Scrcpy.Locate(dir))
            {
                SetAndroidStatus("Компонент scrcpy не найден. Нажмите «Скачать scrcpy».", Theme.Error);
                btnScrcpyUpdate.Text = UpdateButtonText();
                btnAndroidConnect.Enabled = false;
                btnAndroidStart.Enabled = false;
                return;
            }
            btnAndroidConnect.Enabled = true;
            btnAndroidStart.Enabled = true;
            btnAndroidStart.Text = "Запустить трансляцию";
            string known = Settings.Get("android.lastdevice");
            if (SelectedAndroidTransport == AndroidTransport.Usb)
                SetAndroidStatus("Подключите телефон кабелем. Для первой настройки нажмите «Новое подключение».", Theme.TextMuted, false);
            else if (known.Length > 0)
                SetAndroidStatus("Последнее подключение: " + known + ".\nНажмите «Запустить трансляцию» — QR-код сканировать не нужно.", Theme.Success, false);
            else
                SetAndroidStatus("Для настройки по QR-коду нажмите «Новое подключение». Если телефон уже связан, запустите трансляцию.", Theme.TextMuted, false);
            btnScrcpyUpdate.Text = UpdateButtonText();
        }

        void ConnectAndroid()
        {
            AppLog.Write("кнопка: Новое подключение");
            if (Scrcpy.Dir == null) return;
            AndroidTransport transport = SelectedAndroidTransport;
            string serial;
            if (transport == AndroidTransport.Usb)
            {
                using UsbConnectForm f = new UsbConnectForm();
                if (f.ShowDialog(this) != DialogResult.OK) return;
                serial = f.Serial;
            }
            else
            {
                EnsureFirewall();
                using ConnectForm f = new ConnectForm();
                if (f.ShowDialog(this) != DialogResult.OK) return;
                serial = f.Serial;
            }
            // Если вывод уже идёт или идёт переподключение — начинаем заново с выбранным телефоном.
            if (scrcpyProc != null || androidWanted) { androidWanted = false; StopAndroid(); }
            Settings.Set("android.transport", transport == AndroidTransport.Usb ? "1" : "0");
            Settings.Save();
            preferredSerial = serial;
            StartAndroid(serial);
        }

        void ToggleAndroid()
        {
            AppLog.Write("кнопка: " + btnAndroidStart.Text);
            if (scrcpyProc != null || androidWanted) { androidWanted = false; StopAndroid(); }
            else
            {
                if (SelectedAndroidTransport == AndroidTransport.Wifi) EnsureFirewall();
                StartAndroid();
            }
        }

        void RestartAndroid()
        {
            if (scrcpyProc == null) return;
            string serial = preferredSerial;
            StopAndroid();
            StartAndroid(serial);
        }

        async void StartAndroid(string requiredSerial = null)
        {
            if (Scrcpy.Dir == null || scrcpyProc != null) return;
            int session = ++androidSession;
            AndroidTransport transport = SelectedAndroidTransport;
            androidWanted = true;
            reconnectAttempt = 0;
            btnAndroidStart.Enabled = false;
            SetAndroidStatus("Ищу телефон по " + TransportName(transport) + "…", Theme.Text);
            List<string> devices;
            bool unauthorized = false;
            try { devices = await Task.Run(() => Adb.ConnectKnown(transport, out unauthorized)); }
            catch (Exception ex) { devices = new List<string>(); lastScrcpyError = ex.Message; AppLog.Write("поиск телефона: ошибка " + AppLog.ErrorCode(ex)); }
            AppLog.Write("найдено устройств Android: " + devices.Count);
            if (IsDisposed || session != androidSession) return;   // за время поиска вывод остановили или запустили заново
            btnAndroidStart.Enabled = true;
            if (devices.Count == 0)
            {
                androidWanted = false;
                string message = transport == AndroidTransport.Usb
                    ? (unauthorized ? UsbConnectForm.AuthorizationHint : UsbConnectForm.CableHint)
                    : "Телефон не найден. Проверьте, что на нём включена «Отладка по Wi‑Fi»\nи он в той же сети, или нажмите «Новое подключение».";
                SetAndroidStatus(message, Theme.Warning);
                return;
            }
            string selected;
            if (requiredSerial != null)
            {
                selected = Adb.MatchDevice(devices, requiredSerial);
                if (selected == null)
                {
                    androidWanted = false;
                    SetAndroidStatus("Выбранный телефон больше не доступен по " + TransportName(transport) + ". Проверьте подключение.", Theme.Warning);
                    return;
                }
            }
            else if (devices.Count == 1) selected = devices[0];
            else
            {
                selected = AndroidPicker.SelectPhone(this, devices, transport);
                if (IsDisposed || session != androidSession) return;
                if (selected == null)
                {
                    androidWanted = false;
                    RefreshAndroidIdle();
                    return;
                }
            }
            RunScrcpy(selected);
        }

        void RunScrcpy(string serial)
        {
            if (scrcpyProc != null) return;   // вывод уже идёт — второй экземпляр не нужен
            scrcpyExited = 0;
            preferredSerial = serial;
            SwitchProfileContext(SelectedAndroidTransport == AndroidTransport.Usb ? "androidusb" : "androidwifi", serial);
            androidSummary.Text = Settings.AndroidSummary();
            androidDevice = "";
            lastScrcpyError = "";
            ResetAndroidDecoder();
            androidSoftwareRequested = Settings.AndroidDecoderMode() == "0";
            deviceLost = false;
            ResetFps();
            string args = Settings.ScrcpyArgs(Adb.QuoteSerial(serial), AndroidWindowTitle);
            AppLog.Write("scrcpy: запуск по " + TransportName(SelectedAndroidTransport) + ", " + Settings.AndroidSummary());
            ProcessStartInfo psi = Proc.Captured(Path.Combine(Scrcpy.Dir, "scrcpy.exe"), args);
            psi.WorkingDirectory = Scrcpy.Dir;
            psi.EnvironmentVariables["ADB"] = Path.Combine(Scrcpy.Dir, "adb.exe");

            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            // Событие Exited может прийти раньше последних строк вывода (в том числе «Device disconnected»),
            // поэтому перед разбором завершения ждём конца обоих потоков, но не дольше пары секунд.
            System.Threading.ManualResetEvent eofOut = new System.Threading.ManualResetEvent(false);
            System.Threading.ManualResetEvent eofErr = new System.Threading.ManualResetEvent(false);
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data == null) eofOut.Set(); else OnScrcpyLine(p, e.Data); };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data == null) eofErr.Set(); else OnScrcpyLine(p, e.Data); };
            p.Exited += delegate
            {
                // При остановке по кнопке это событие приходит прямо в потоке окна, и процесс уже не текущий:
                // ждать нечего, иначе окно замирало бы на несколько секунд.
                if (stopping || !ReferenceEquals(scrcpyProc, p)) return;
                eofOut.WaitOne(1500);
                eofErr.WaitOne(1500);
                OnScrcpyExited(p);
            };
            scrcpyProc = p;
            try { p.Start(); }
            catch (Exception ex)
            {
                scrcpyProc = null;
                ResetAndroidDecoder();
                androidWanted = false;
                RefreshAndroidIdle();
                AppLog.Write("Android: не удалось запустить scrcpy: " + AppLog.ErrorCode(ex));
                SetAndroidStatus("Не удалось запустить scrcpy: " + ex.Message, Theme.Error, false);
                return;
            }
            KillOnExitJob.Add(p);
            SetDecoderStatus(androidDecoderStatus, "определяется…");
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (p.HasExited) OnScrcpyExited(p);
#if TEST_BUILD
            RefreshFpsWindow();
#endif
            btnAndroidStart.Text = "Остановить";
            SetAndroidStatus("Запускаю трансляцию по " + TransportName(SelectedAndroidTransport) + "…", Theme.Text, false);
        }

        // Часть телефонов (замечено на Xiaomi с Android 13) не даёт захватить звук так, чтобы он остался и на телефоне:
        // scrcpy пишет «Could not capture audio playback» и продолжает без звука вовсе. Тогда выключаем эту настройку
        // и перезапускаем вывод — звук пойдёт только на компьютер.
        static readonly Regex ReAudioDupFailed = new Regex(@"Could not capture audio playback");

        static readonly Regex ReScrcpyDevice = new Regex(@"INFO: Device: (.+)$");
        static readonly Regex ReScrcpyTexture = new Regex(@"INFO: (?:Initial texture|Texture(?: \([^)]+\))?): (\d+)x(\d+)");

        // ---------- учёт частоты кадров (scrcpy --print-fps печатает её раз в секунду) ----------

        static readonly Regex ReScrcpyFps = new Regex(@"INFO: (\d+) fps(?: \(\+(\d+) frames skipped\))?");
        readonly object fpsGate = new object();
        int fpsSeconds, fpsSum, fpsMin, fpsDips, fpsSkipped, fpsTarget;

        void ResetFps()
        {
            lock (fpsGate)
            {
                fpsSeconds = fpsSum = fpsDips = fpsSkipped = 0;
                fpsMin = int.MaxValue;
                fpsTarget = Settings.AndroidFps();
            }
        }

#if TEST_BUILD
        /// <summary>Кнопка «FPS» в общем меню: показывает или прячет окно счётчика кадров.</summary>
        void ToggleFpsWindow()
        {
            AppLog.Write("кнопка: FPS");
            if (fpsWindow != null && !fpsWindow.IsDisposed)
            {
                CloseFpsWindow();
                return;
            }
            CloseFpsWindow();
            fpsWindow = new FpsWindow();
            RefreshFpsWindow();
            fpsWindow.Open(this);
        }

        void RefreshFpsWindow()
        {
            if (fpsWindow == null || fpsWindow.IsDisposed) return;
#if IOS_USB_DEV
            if (usbSession != null && usbSession.Streaming && !isAndroid && isUsb)
            {
                usbFps.Render(fpsWindow);
                return;
            }
#endif
            if (scrcpyProc != null)
            {
                lock (fpsGate)
                {
                    if (fpsSeconds > 0)
                        fpsWindow.UpdateStats("Android", fpsTarget, androidFpsCurrent, fpsSum / fpsSeconds, fpsMin, fpsSkipped);
                    else
                        fpsWindow.UpdateStats("Android", fpsTarget);
                }
            }
            else if (proc != null)
            {
                int target = Settings.Int("iphone.fps");
                if (iphoneFpsSamples > 0)
                    fpsWindow.UpdateStats("iPhone", target, (int)Math.Round(iphoneFpsCurrent),
                        (int)Math.Round(iphoneFpsSum / iphoneFpsSamples), (int)Math.Round(iphoneFpsMin));
                else
                    fpsWindow.UpdateStats("iPhone", target);
            }
            else if(usbSession!=null && usbSession.Streaming)usbFps.Render(fpsWindow);else fpsWindow.UpdateStats("-", 0);
        }

        void CloseFpsWindow()
        {
            if (fpsWindow != null)
            {
                try { if (!fpsWindow.IsDisposed) fpsWindow.Close(); } catch { }
                try { fpsWindow.Dispose(); } catch { }
                fpsWindow = null;
            }
        }
#endif

        /// <summary>
        /// Строку с частотой кадров учитывает в статистике и возвращает true (в общий журнал каждую секунду
        /// не пишем). В журнал попадают только провалы: меньше 85% от заданной частоты или пропущенные кадры.
        /// На неподвижной картинке телефон кадры не шлёт, поэтому совсем низкие значения провалом не считаем.
        /// </summary>
        bool TrackFps(Process p, string line)
        {
            Match m = ReScrcpyFps.Match(line);
            if (!m.Success) return false;
            lastScrcpyError = "";
            int fps = int.Parse(m.Groups[1].Value);
            int skipped = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            bool dip;
            lock (fpsGate)
            {
                if (scrcpyProc != p) return true;
                fpsSeconds++;
                fpsSum += fps;
                if (fps < fpsMin) fpsMin = fps;
                fpsSkipped += skipped;
#if TEST_BUILD
                androidFpsCurrent = fps;
#endif
                // Провал — заметно меньше заданной частоты (но не почти ноль: на неподвижной картинке телефон
                // кадры не шлёт) или пачка кадров, пришедших разом (компьютер пропустил больше 5% кадров).
                dip = skipped * 20 > fpsTarget || (fps < fpsTarget * 85 / 100 && fps > fpsTarget * 30 / 100);
                if (dip) fpsDips++;
            }
            if (dip) AppLog.Write("scrcpy: провал частоты кадров: " + fps + " из " + fpsTarget + (skipped > 0 ? ", пропущено кадров на компьютере: " + skipped : ""));
            // Страховка: если по какой-то причине не сработал парсер Texture, первые кадры всё равно говорят,
            // что трансляция пошла — сбрасываем счётчик попыток переподключения и запоминаем телефон.
            if (reconnectAttempt > 0)
            {
                reconnectAttempt = 0;
                BeginInvoke((MethodInvoker)delegate { RememberDevice(); });
            }
#if TEST_BUILD
            // Обновляем отдельное окно счётчика FPS (маршалим на поток окна).
            if (fpsWindow != null)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (scrcpyProc == p) RefreshFpsWindow();
                });
            }
#endif
            return true;
        }

        string FpsSummary()
        {
            lock (fpsGate)
            {
                if (fpsSeconds == 0) return "частота кадров: нет данных";
                return "частота кадров за " + fpsSeconds + " с: средняя " + (fpsSum / fpsSeconds) + ", минимум " + fpsMin
                    + ", секунд с провалом " + fpsDips + ", пропущено кадров на компьютере " + fpsSkipped + " (цель " + fpsTarget + ")";
            }
        }

        void OnScrcpyLine(Process p, string line)
        {
            if (line == null || scrcpyProc != p || stopping || IsDisposed) return;
            if (TrackFps(p, line)) return;
            if (line.StartsWith("ERROR:", StringComparison.Ordinal))
                AppLog.Write("scrcpy: ошибка процесса");
            else if (line.StartsWith("WARN:", StringComparison.Ordinal))
                AppLog.Write("scrcpy: предупреждение процесса");
            if (stopping || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (scrcpyProc != p) return;
                    ParseAndroidDecoder(line);
                    Match m;
                    if (ReAudioDupFailed.IsMatch(line) && Settings.On("android.audiodup"))
                    {
                        Settings.Set("android.audiodup", "0");
                        Settings.Save();
                        AppLog.Write("Android: дублирование звука недоступно, настройка отключена");
                        if (androidSummary != null) androidSummary.Text = Settings.AndroidSummary();
                        if (NoticeDialog.Show(this,
                            "Телефон не поддерживает одновременный звук на телефоне и ПК. Перезапустить показ со звуком только на ПК?",
                            "Звук Android", MessageBoxButtons.YesNo) == DialogResult.Yes && scrcpyProc == p)
                            RestartAndroid();
                        return;
                    }
                    if ((m = ReScrcpyDevice.Match(line)).Success) androidDevice = m.Groups[1].Value.Trim();
                    else if ((m = ReScrcpyTexture.Match(line)).Success)
                    {
                        lastScrcpyError = "";
                        reconnectAttempt = 0;
                        if (SelectedAndroidTransport == AndroidTransport.Wifi) RememberDevice();
                        string size = m.Groups[1].Value + "×" + m.Groups[2].Value;
                        AppLog.Write("Android: идёт трансляция · " + size);
                        SetAndroidStatus("Идёт трансляция" + (androidDevice.Length > 0 ? " · " + androidDevice : ""), Theme.Success, false);
                    }
                    else if (line.StartsWith("ERROR:")) lastScrcpyError = line.Substring(6).Trim();
                    else if (line.IndexOf("Device disconnected", StringComparison.Ordinal) >= 0) deviceLost = true;
                });
            }
            catch { }
        }

        void OnScrcpyExited(Process p)
        {
            if (stopping || IsDisposed) return;
            // Защита от двойного вызова: событие Exited + явная проверка HasExited после Start.
            if (System.Threading.Interlocked.Exchange(ref scrcpyExited, 1) != 0) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (scrcpyProc != p) return;
                    AppLog.Write("scrcpy завершился" + (deviceLost ? " (телефон пропал)" : "") + "; " + FpsSummary());
                    scrcpyProc = null;
                    ResetAndroidDecoder();
                    // reconnectAttempt > 0 значит «мы ещё внутри переподключения»: счётчик обнуляется только
                    // когда пошла картинка. Без этого повторный запуск, упавший с обычной ошибкой (adb ещё
                    // числит пропавший телефон подключённым), обрывал бы попытки после первой же.
                    if (androidWanted && (deviceLost || reconnectAttempt > 0) && reconnectAttempt < ReconnectAttempts)
                    {
#if TEST_BUILD
                        RefreshFpsWindow();
#endif
                        Reconnect();
                        return;
                    }
                    androidWanted = false;
#if TEST_BUILD
                    RefreshFpsWindow();
#endif
                    RefreshAndroidIdle();
                    if (deviceLost || reconnectAttempt > 0)
                        SetAndroidStatus(AndroidReconnectHint(), Theme.Error);
                    else if (lastScrcpyError.Length > 0)
                        SetAndroidStatus("Вывод экрана прервался: " + lastScrcpyError, Theme.Error, false);
                });
            }
            catch { }
        }

        /// <summary>Телефон пропал посреди вывода: несколько раз пробуем найти его снова.</summary>
        async void Reconnect()
        {
            int session = androidSession;
            AndroidTransport transport = SelectedAndroidTransport;
            string originalSerial = preferredSerial;
            while (androidWanted && session == androidSession && scrcpyProc == null && reconnectAttempt < ReconnectAttempts && !IsDisposed)
            {
                reconnectAttempt++;
                btnAndroidStart.Text = "Остановить";
                SetAndroidStatus("Связь с телефоном потеряна. Переподключаюсь, попытка " + reconnectAttempt + " из " + ReconnectAttempts + "…", Theme.Warning);
                await Task.Delay(3000);
                if (!androidWanted || session != androidSession || IsDisposed || scrcpyProc != null) return;
                List<string> devices;
                try { devices = await Task.Run(() => Adb.ConnectKnown(transport, out _)); }
                catch (Exception ex) { devices = new List<string>(); AppLog.Write("переподключение: ошибка " + AppLog.ErrorCode(ex)); }
                if (!androidWanted || session != androidSession || IsDisposed || scrcpyProc != null) return;
                AppLog.Write("переподключение: найдено устройств " + devices.Count);
                string selected = Adb.MatchDevice(devices, originalSerial);
                if (selected != null) { RunScrcpy(selected); return; }
            }
            if (IsDisposed || session != androidSession || scrcpyProc != null || !androidWanted) return;
            androidWanted = false;
            RefreshAndroidIdle();
            SetAndroidStatus(AndroidReconnectHint(), Theme.Error);
        }

        static string AndroidReconnectHint() => SelectedAndroidTransport == AndroidTransport.Usb
            ? "Связь по USB потеряна. Проверьте кабель и USB-отладку, затем нажмите «Запустить трансляцию»."
            : "Связь по Wi‑Fi потеряна. Проверьте сеть и «Отладку по Wi‑Fi», затем нажмите «Запустить трансляцию».";

        /// <summary>Запоминает телефон, с которого пошла картинка, — для подсказки «Телефон уже связан».</summary>
        void RememberDevice()
        {
            // Убираем повторяющийся префикс производителя в квадратных скобках.
            string name = androidDevice;
            if (name.StartsWith("[") && name.IndexOf("] ") > 0) name = name.Substring(name.IndexOf("] ") + 2);
            name = name.Replace("\r", "").Replace("\n", "").Replace("=", "").Trim();
            if (name.Length == 0 || name == Settings.Get("android.lastdevice")) return;
            Settings.Set("android.lastdevice", name);
            Settings.Save();
        }

        void StopAndroid()
        {
            androidSession++;   // отменяет отложенные поиск телефона и переподключение
#if TEST_BUILD
            if(usbSession?.Streaming!=true && proc==null)CloseFpsWindow();
#endif
            Process p = scrcpyProc;
            scrcpyProc = null;
            ResetAndroidDecoder();
            if (p != null)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch { }
                p.Dispose();
            }
            if (stopping)
            {
                Adb.ShuttingDown = true;
                // Останавливаем сервер только после своих команд adb: общий сервер Android Studio не трогаем.
                if (Scrcpy.Dir != null && Adb.adbUsed)
                {
                    try { Adb.Run("kill-server", 3000); } catch { }
                }
                return;
            }
            RefreshAndroidIdle();
        }

        // ---------- обновление scrcpy ----------

        async void UpdateScrcpyClicked()
        {
            AppLog.Write("кнопка: " + btnScrcpyUpdate.Text);
            btnScrcpyUpdate.Enabled = false;
            btnScrcpyUpdate.Text = "Проверяю…";
            try
            {
                ScrcpyRelease latest = await Task.Run(() => ScrcpyUpdater.Latest());
                Version current = Scrcpy.Dir != null ? Scrcpy.Version : new Version(0, 0, 0);
                AppLog.Write("обновление scrcpy: установлена " + current + ", последняя " + latest.Version);
                if (latest.Version <= current)
                {
                    NoticeDialog.Show(this, "Установлена последняя версия scrcpy: " + current.ToString(3) + ".", "PhoneCast");
                }
                else
                {
                    string question = (Scrcpy.Dir != null ? "Сейчас установлена версия " + current.ToString(3) + ".\n" : "")
                        + "Доступна версия " + latest.Version.ToString(3) + ".\n\n"
                        + "Скачать её с официальной страницы scrcpy на GitHub (" + (latest.Size / 1048576 + 1) + " МБ)?";
                    if (NoticeDialog.Show(this, question, "Обновление scrcpy", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        btnScrcpyUpdate.Text = "Скачиваю…";
                        await Task.Run(() => ScrcpyUpdater.Install(latest));
                        // Новая папка появилась только сейчас: разрешаем Locate пересканировать комплекты.
                        Scrcpy.InvalidateCache();
                        AppLog.Write("обновление scrcpy: установлена версия " + latest.Version);
                        if (scrcpyProc == null) RefreshAndroidIdle();
                        NoticeDialog.Show(this, "scrcpy " + latest.Version.ToString(3) + " установлен."
                            + (scrcpyProc != null ? "\nНовая версия начнёт работать со следующей трансляции." : ""), "PhoneCast");
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("обновление scrcpy: ошибка " + AppLog.ErrorCode(ex));
                NoticeDialog.Show(this, "Не удалось проверить или установить обновление:\n" + ex.Message, "PhoneCast",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            btnScrcpyUpdate.Text = UpdateButtonText();
            btnScrcpyUpdate.Enabled = true;
        }

        static string UpdateButtonText()
        {
            return Scrcpy.Dir != null ? "Обновление (scrcpy " + Scrcpy.Version.ToString(3) + ")" : "Скачать scrcpy";
        }
    }
}
