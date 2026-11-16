// PhoneCast для Windows: оболочка над UxPlay (AirPlay-приёмник).
// Запускает uxplay без консоли, показывает состояние, добавляет источник в OBS через obs-websocket.
// Собирается штатным компилятором .NET Framework (см. build.cmd в корне проекта), поэтому код в рамках C# 5.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PhoneCast
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Служебный режим для проверки генератора QR: PhoneCast.exe --qr "текст" файл.png
            if (args.Length == 3 && args[0] == "--qr")
            {
                using (System.Drawing.Bitmap b = Qr.Render(args[1], 8)) b.Save(args[2], System.Drawing.Imaging.ImageFormat.Png);
                return;
            }
            // Служебная самопроверка без окна: PhoneCast.exe --selftest файл.txt
            if (args.Length == 2 && args[0] == "--selftest")
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                try
                {
                    bool found = Scrcpy.Locate(AppDomain.CurrentDomain.BaseDirectory);
                    sb.AppendLine("scrcpy: " + (found ? Scrcpy.Dir + " v" + Scrcpy.Version : "не найден"));
                    if (found)
                    {
                        sb.AppendLine("adb devices: " + Adb.Devices().Count);
                        sb.AppendLine("adb mdns services: " + Adb.Services().Count);
                    }
                    ScrcpyRelease r = ScrcpyUpdater.Latest();
                    sb.AppendLine("latest: " + r.Version + " " + r.ZipName + " " + r.Size + " " + r.ZipUrl);
                    if (args[1].EndsWith(".install.txt")) { ScrcpyUpdater.Install(r); Scrcpy.Locate(AppDomain.CurrentDomain.BaseDirectory); sb.AppendLine("installed -> " + Scrcpy.Dir + " v" + Scrcpy.Version); }
                }
                catch (Exception ex) { sb.AppendLine("ERROR: " + ex); }
                System.IO.File.WriteAllText(args[1], sb.ToString());
                return;
            }
            // Служебный режим: показать только окно подключения телефона (для проверки вёрстки).
            if (args.Length == 1 && args[0] == "--guide")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Scrcpy.Locate(AppDomain.CurrentDomain.BaseDirectory);
                Application.Run(new ConnectForm());
                return;
            }
            // Служебный режим: собрать отчёт без окна (то же, что кнопка «Записать лог»).
            if (args.Length == 2 && args[0] == "--report")
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                Settings.Load(appDir);
                Scrcpy.Locate(appDir);
                System.IO.File.WriteAllText(args[1], AppLog.BuildReport(appDir, "(служебный режим)"), new System.Text.UTF8Encoding(true));
                return;
            }
            // Служебные режимы для проверки настроек: командные строки и окна настроек без главного окна.
            if (args.Length == 2 && args[0] == "--args")
            {
                Settings.Load(AppDomain.CurrentDomain.BaseDirectory);
                System.IO.File.WriteAllText(args[1], "uxplay " + Settings.UxplayArgs() + System.Environment.NewLine
                    + "scrcpy " + Settings.ScrcpyArgs("TEST", "PhoneCast Android") + System.Environment.NewLine
                    + Settings.IphoneSummary() + System.Environment.NewLine + Settings.AndroidSummary() + System.Environment.NewLine);
                return;
            }
            if (args.Length == 2 && args[0] == "--settings")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Settings.Load(AppDomain.CurrentDomain.BaseDirectory);
                if (args[1] == "iphone") SettingsDialogs.ShowIphone(null); else SettingsDialogs.ShowAndroid(null);
                return;
            }
            // Служебный режим: проверка чтения правил брандмауэра (ничего не меняет).
            if (args.Length == 2 && args[0] == "--fwcheck")
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                Scrcpy.Locate(appDir);
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                string ux = System.IO.File.Exists(System.IO.Path.Combine(appDir, "runtime", "bin", "uxplay.exe"))
                    ? System.IO.Path.Combine(appDir, "runtime", "bin", "uxplay.exe") : "C:/msys64/ucrt64/bin/uxplay.exe";
                string text = "uxplay " + ux + " allowed=" + Firewall.IsAllowed(ux) + System.Environment.NewLine;
                if (Scrcpy.Dir != null)
                {
                    string adb = System.IO.Path.Combine(Scrcpy.Dir, "adb.exe");
                    text += "adb " + adb + " allowed=" + Firewall.IsAllowed(adb) + System.Environment.NewLine;
                }
                text += "ms=" + sw.ElapsedMilliseconds + System.Environment.NewLine;
                System.IO.File.WriteAllText(args[1], text);
                return;
            }
#if TEST_BUILD
            if (LatencyTests.Run(args)) return;
            // Служебный режим: проверка рамки источника на работающем OBS (временная сцена, потом удаляется).
            if (args.Length == 2 && args[0] == "--obs-frame-test")
            {
                string report;
                try { report = ObsClient.FrameSelfTest(); }
                catch (ObsUnavailableException) { report = "OBS недоступен (не запущен или выключен сервер WebSocket)"; }
                catch (Exception ex) { report = "ERROR: " + ex; }
                System.IO.File.WriteAllText(args[1], report, new System.Text.UTF8Encoding(true));
                return;
            }
#endif
            bool first;
            using (Mutex m = new Mutex(true, "PhoneCast.SingleInstance", out first))
            {
                if (!first)
                {
                    // Вторая копия не нужна: просим уже запущенную показать своё окно и молча выходим.
                    try
                    {
                        using (EventWaitHandle show = EventWaitHandle.OpenExisting(MainForm.ShowEventName)) show.Set();
                    }
                    catch { }
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                AppLog.Init(AppDomain.CurrentDomain.BaseDirectory);
                Settings.Load(AppDomain.CurrentDomain.BaseDirectory);
                AppLog.Write("настройки: " + Settings.Dump());
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    AppLog.Write("НЕОБРАБОТАННАЯ ОШИБКА: " + e.Exception);
                    MessageBox.Show("Ошибка в программе:\n" + e.Exception.Message + "\n\nНажмите «Записать лог» и пришлите файл автору.", "PhoneCast");
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    AppLog.Write("АВАРИЯ: " + e.ExceptionObject);
                };
                Application.Run(new MainForm());
                AppLog.Write("программа закрыта");
            }
        }
    }

    /// <summary>Дочерний процесс в таком задании завершается вместе с PhoneCast, даже если PhoneCast упал.</summary>
    static class KillOnExitJob
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        static IntPtr job = IntPtr.Zero;

        public static void Add(Process p)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    job = CreateJobObject(IntPtr.Zero, null);
                    ExtendedLimits info = new ExtendedLimits();
                    info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int size = Marshal.SizeOf(typeof(ExtendedLimits));
                    IntPtr mem = Marshal.AllocHGlobal(size);
                    Marshal.StructureToPtr(info, mem, false);
                    SetInformationJobObject(job, 9, mem, (uint)size); // JobObjectExtendedLimitInformation
                    Marshal.FreeHGlobal(mem);
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch { /* не критично: при обычном выходе процесс всё равно завершается явно */ }
        }
    }

    partial class MainForm : Form
    {
        // UxPlay ищем сначала в папке runtime рядом с программой (переносимая сборка),
        // затем в установленном MSYS2 (сборка для разработки).
        const string DevUxplayPath = @"C:\msys64\ucrt64\bin\uxplay.exe";
        readonly string runtimeDir;
        readonly string UxplayPath;
        // Окно, которое создаёт видеовывод UxPlay (d3d11videosink): заголовок, класс, процесс.
        const string ObsWindow = "Direct3D11 renderer:GSTD3D11:uxplay.exe";
        const string ObsSourceName = "PhoneCast";

        // Android без настройки телефона: встроенный в Windows приёмник Miracast (большая задержка).
        const string MiracastAppId = @"shell:AppsFolder\Microsoft.PPIProjection_cw5n1h2txyewy!Microsoft.PPIProjection";
        const string MiracastPackageDir = @"C:\Windows\SystemApps\Microsoft.PPIProjection_cw5n1h2txyewy";
        const string ObsAndroidSourceName = "PhoneCast Android";
        // Окно scrcpy (заголовок задаём сами). Точное имя берётся из списка окон самого OBS.
        const string AndroidWindowTitle = "PhoneCast Android";
        const string ObsAndroidWindow = AndroidWindowTitle + ":SDL_app:scrcpy.exe";

        readonly string dir = AppDomain.CurrentDomain.BaseDirectory;
        readonly object logLock = new object();
        StreamWriter log;
        Process proc;
        bool stopping;
        string device = "";

        Label status, detail, iphoneSummary;
        Button btnObs, btnRestart, btnLog, btnIphoneSettings;
        NotifyIcon tray;

        public MainForm()
        {
            runtimeDir = Path.Combine(dir, "runtime");
            string bundled = Path.Combine(runtimeDir, @"bin\uxplay.exe");
            if (File.Exists(bundled)) UxplayPath = bundled;
            else { UxplayPath = DevUxplayPath; runtimeDir = null; }

            Text = AppInfo.Title;
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            // Окно из трёх блоков: «iPhone», «Android» и общая строка внизу — чтобы было видно, что к чему относится.
            const int iphoneHeight = 188;
            const int profileRow = 40;   // строка «Профиль» над блоками
#if IOS_ONLY
            int footerTop = profileRow + 8 + iphoneHeight + 10;
#else
            int footerTop = profileRow + 8 + iphoneHeight + 8 + AndroidSectionHeight + 10;
#endif
            ClientSize = new Size(460, footerTop + 30 + 12);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = SystemIcons.Application;

            GroupBox iphone = new GroupBox();
            iphone.Text = "iPhone";
            iphone.Font = new Font("Segoe UI Semibold", 10f);
            iphone.SetBounds(12, profileRow + 8, 436, iphoneHeight);
            Font normal = Font;

            status = new Label();
            status.Font = new Font("Segoe UI Semibold", 12f);
            status.SetBounds(12, 26, 412, 26);
            detail = new Label();
            detail.Font = normal;
            detail.ForeColor = SystemColors.GrayText;
            detail.SetBounds(13, 54, 412, 40);

            // слева — главное действие, справа — вывод в OBS (так же устроен блок Android)
            btnRestart = new Button();
            btnRestart.Font = normal;
            btnRestart.Text = IphoneOnText;
            btnRestart.SetBounds(12, 98, 202, 36);
            btnRestart.Click += delegate
            {
                AppLog.Write("кнопка: " + btnRestart.Text);
                if (proc != null) { StopUxplay(); SetIphoneOff(); }
                else { EnsureFirewall(); StartUxplay(); }
            };

            btnObs = new Button();
            btnObs.Font = normal;
            btnObs.Text = "Добавить iPhone в OBS";
            btnObs.SetBounds(222, 98, 202, 36);
            btnObs.Click += delegate { AddToObsClicked(btnObs, false); };

            // текущие настройки одной строкой и кнопка, которая их меняет
            iphoneSummary = new Label();
            iphoneSummary.Font = normal;
            iphoneSummary.ForeColor = SystemColors.GrayText;
            iphoneSummary.SetBounds(13, 151, 300, 22);
            iphoneSummary.Text = Settings.IphoneSummary();

            btnIphoneSettings = new Button();
            btnIphoneSettings.Font = normal;
            btnIphoneSettings.Text = "Настройки";
            btnIphoneSettings.SetBounds(314, 145, 110, 30);
            btnIphoneSettings.Click += delegate
            {
                AppLog.Write("кнопка: Настройки iPhone");
                if (!SettingsDialogs.ShowIphone(this)) return;
                AppLog.Write("настройки: " + Settings.Dump());
                iphoneSummary.Text = Settings.IphoneSummary();
                RefreshProfile();
                if (proc != null) StartUxplay();   // перезапуск нужен, только если приём сейчас включён
            };

            iphone.Controls.AddRange(new Control[] { status, detail, btnRestart, btnObs, iphoneSummary, btnIphoneSettings });
            Controls.Add(iphone);
#if !IOS_ONLY
            BuildAndroidSection(profileRow + 8 + iphoneHeight + 8);
#endif
            BuildProfileRow(10);

            // общее для обоих телефонов
            btnLog = new Button();
            btnLog.Text = "Записать лог";
            btnLog.SetBounds(12, footerTop, 150, 30);
            btnLog.Click += delegate { SaveLogClicked(); };
            Label logHint = new Label();
            logHint.ForeColor = SystemColors.GrayText;
            logHint.Text = "Журнал работы — для разбора проблем";
            logHint.SetBounds(172, footerTop + 6, 280, 22);
            Controls.AddRange(new Control[] { btnLog, logHint });
            LinkLabel help = new LinkLabel();
            help.Text = "Нет картинки?";
            help.TextAlign = ContentAlignment.MiddleRight;
            help.SetBounds(332, footerTop + 4, 116, 22);
            help.LinkClicked += delegate { ShowBlackScreenHelp(); };
            Controls.Add(help);
            logHint.SetBounds(172, footerTop + 6, 160, 22);
            logHint.Text = "для разбора проблем";
#if TEST_BUILD
            // Только в тестовой сборке: в рабочей этой кнопки и самого замера нет.
            Button btnLatency = new Button();
            btnLatency.Text = "Замер задержки";
            btnLatency.SetBounds(170, footerTop, 150, 30);
            btnLatency.Click += delegate { OpenLatencyMeter(); };
            Controls.Add(btnLatency);
            logHint.Visible = false;
#endif

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Открыть PhoneCast", null, delegate { RestoreFromTray(); });
            menu.Items.Add("Выход", null, delegate { Close(); });
            tray = new NotifyIcon();
            tray.Icon = SystemIcons.Application;
            tray.Text = "PhoneCast";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { RestoreFromTray(); };

            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    tray.Visible = true;
                    Hide();
                }
            };
            // Приём с iPhone не включается сам: пока он выключен, компьютер не объявляет себя в сети.
            Shown += delegate
            {
                ListenForSecondInstance();
                WatchNetwork();
                if (Settings.On("iphone.autostart")) { EnsureFirewall(); StartUxplay(); }
                else SetIphoneOff();
            };
            FormClosing += delegate
            {
                stopping = true;
                StopUxplay();
                StopAndroid();
                tray.Visible = false;
                try { if (showEvent != null) { showEvent.Set(); showEvent.Dispose(); } } catch { }
            };
        }

        public const string ShowEventName = "PhoneCast.ShowWindow";
        EventWaitHandle showEvent;

        /// <summary>Ждёт сигнала от повторно запущенной копии и показывает окно (в том числе из трея).</summary>
        void ListenForSecondInstance()
        {
            try { showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName); }
            catch { return; }
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try { showEvent.WaitOne(); } catch { return; }
                    if (stopping || IsDisposed) return;
                    try { BeginInvoke((MethodInvoker)delegate { AppLog.Write("повторный запуск: показываю окно"); RestoreFromTray(); }); } catch { return; }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------- смена сети ----------
        // UxPlay объявляет себя телефонам на том адресе, который был у компьютера при запуске приёма.
        // Если Wi‑Fi переподключился или адрес сменился, iPhone перестаёт видеть PhoneCast, пока приём
        // не перезапустят. Делаем это сами — но только когда трансляция не идёт.

        string lanAddresses = "";
        System.Windows.Forms.Timer networkTimer;

        static string LanAddresses()
        {
            List<string> list = new List<string>();
            try
            {
                foreach (System.Net.NetworkInformation.NetworkInterface n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) continue;
                    if (n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) list.Add(a.Address.ToString());
                }
            }
            catch { }
            list.Sort();
            return string.Join(",", list.ToArray());
        }

        void WatchNetwork()
        {
            lanAddresses = LanAddresses();
            networkTimer = new System.Windows.Forms.Timer();
            networkTimer.Interval = 4000;   // ждём, пока сеть устоится: событие приходит пачками
            networkTimer.Tick += delegate
            {
                networkTimer.Stop();
                string now = LanAddresses();
                if (now == lanAddresses) return;
                AppLog.Write("сеть: адреса изменились: [" + lanAddresses + "] -> [" + now + "]");
                lanAddresses = now;
                if (now.Length == 0) return;                                  // сети нет — перезапускать незачем
                if (proc == null || iphoneStreamStart != DateTime.MinValue) return;   // приём выключен или идёт трансляция
                AppLog.Write("iPhone: перезапускаю приём на новом адресе");
                StartUxplay();
            };
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += delegate
            {
                if (stopping || IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { networkTimer.Stop(); networkTimer.Start(); }); } catch { }
            };
        }

        // ---------- брандмауэр ----------

        /// <summary>
        /// Перед первым включением приёма или подключением телефона предлагает один раз разрешить
        /// программы в брандмауэре — вместо отдельных запросов Windows для uxplay.exe и adb.exe.
        /// </summary>
        void EnsureFirewall()
        {
            try
            {
                string adb = Scrcpy.Dir != null ? Path.Combine(Scrcpy.Dir, "adb.exe") : null;
                // Отказ помним для конкретных программ: после обновления scrcpy путь к adb другой, и спросить нужно снова,
                // иначе Windows покажет свой запрос, а «Отмена» в нём создаёт запрещающее правило.
                string declineKey = (UxplayPath + "|" + adb).ToLowerInvariant().Replace("=", "");
                if (Settings.Get("firewall.declined") == declineKey) return;
                bool uxOk = !File.Exists(UxplayPath) || Firewall.IsAllowed(UxplayPath);
                bool adbOk = adb == null || Firewall.IsAllowed(adb);
                if (uxOk && adbOk) return;
                AppLog.Write("брандмауэр: разрешения нет (uxplay " + (uxOk ? "есть" : "нет") + ", adb " + (adbOk ? "есть" : "нет") + "), спрашиваю");
                DialogResult answer = MessageBox.Show(this,
                    "Чтобы телефон и компьютер видели друг друга, PhoneCast нужно разрешение в брандмауэре Windows.\n\n"
                    + "Нажмите «Да» — Windows один раз спросит подтверждение, и больше вопросов не будет.\n"
                    + "Если нажать «Нет», Windows позже задаст свои вопросы отдельно для каждой части программы.",
                    "PhoneCast и брандмауэр Windows", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes)
                {
                    AppLog.Write("брандмауэр: пользователь отказался");
                    Settings.Set("firewall.declined", declineKey);
                    Settings.Save();
                    return;
                }
                bool done = Firewall.Allow(uxOk ? null : UxplayPath, adbOk ? null : adb);
                // Проверяем по факту: команда могла завершиться, не создав правил.
                bool ok = done && (uxOk || Firewall.IsAllowed(UxplayPath)) && (adbOk || Firewall.IsAllowed(adb));
                AppLog.Write("брандмауэр: " + (ok ? "правила созданы" : "правила не созданы"));
                if (!ok)
                {
                    // Отказ в окне Windows, нет прав администратора или брандмауэром управляет другая программа:
                    // больше не спрашиваем, дальше Windows задаст свои вопросы сама.
                    Settings.Set("firewall.declined", declineKey);
                    Settings.Save();
                }
            }
            catch (Exception ex) { AppLog.Write("брандмауэр: ошибка " + ex.Message); }
        }

        void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            tray.Visible = false;
        }

        // ---------- UxPlay ----------

        void SetStatus(string title, string text, Color color)
        {
            AppLog.Write("iPhone: " + title + (text.Length > 0 ? " — " + text : ""));
            status.Text = title;
            status.ForeColor = color;
            detail.Text = text;
            tray.Text = ("PhoneCast: " + title).Length > 63 ? "PhoneCast" : "PhoneCast: " + title;
        }

        const string IphoneOnText = "Включить приём iPhone";
        const string IphoneOffText = "Выключить приём iPhone";

        void ShowBlackScreenHelp()
        {
            AppLog.Write("ссылка: Нет картинки?");
            MessageBox.Show(this,
                "Чёрный экран в отдельных приложениях — это защита, а не поломка.\n"
                + "Netflix, Кинопоиск, Apple TV, банковские приложения и другие защищённые программы запрещают "
                + "показывать себя на чужом экране: телефон сам отдаёт чёрную картинку. Со стороны компьютера это не обойти. "
                + "Остальные приложения, игры и рабочий стол телефона показываются как обычно.\n\n"
                + "Если картинки нет нигде:\n"
                + "• iPhone: приём должен быть включён («Включить приём iPhone»), а на телефоне выбран PhoneCast в «Повторе экрана».\n"
                + "• Android: на телефоне включена «Отладка по Wi‑Fi», нажата кнопка «Вывод экрана».\n"
                + "• Телефон и компьютер в одной сети Wi‑Fi, VPN выключен на обоих.\n"
                + "• В OBS: окно с экраном телефона не свёрнуто (перекрывать его можно).\n\n"
                + "Не помогло — нажмите «Записать лог» и пришлите файл автору.",
                "Нет картинки или чёрный экран", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void SetIphoneOff()
        {
            btnRestart.Text = IphoneOnText;
            SetStatus("Приём iPhone выключен",
                "Нажмите «Включить приём iPhone», и компьютер появится на iPhone в списке «Повтор экрана».", SystemColors.ControlText);
        }

        void StopUxplay()
        {
            LogIphoneSmoothness("приём остановлен");
            iphoneStreamStart = DateTime.MinValue;
            Process p = proc;
            proc = null;
            if (p != null)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch { }
                p.Dispose();
            }
            lock (logLock)
            {
                if (log != null) { log.Dispose(); log = null; }
            }
        }

        void StartUxplay()
        {
            StopUxplay();
            device = "";
            if (!File.Exists(UxplayPath))
            {
                SetStatus("UxPlay не найден", "Нет файла " + UxplayPath, Color.Firebrick);
                return;
            }
            // Чужой экземпляр занял бы постоянные порты AirPlay.
            foreach (Process stray in Process.GetProcessesByName("uxplay"))
            {
                try { stray.Kill(); stray.WaitForExit(3000); } catch { }
                stray.Dispose();
            }
            try
            {
                string logPath = Path.Combine(dir, "uxplay.log");
                string prev = Path.Combine(dir, "uxplay.prev.log");
                if (File.Exists(logPath)) { File.Delete(prev); File.Move(logPath, prev); }
                lock (logLock)
                {
                    log = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                    log.AutoFlush = true;
                }
            }
            catch { /* без лога работать можно */ }

            string uxplayArgs = Settings.UxplayArgs();
            AppLog.Write("uxplay " + uxplayArgs);
            ProcessStartInfo psi = new ProcessStartInfo(UxplayPath, uxplayArgs);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.WorkingDirectory = dir;
            // Базовые настройки (имя, порты, vsync) лежат в uxplayrc рядом с программой.
            psi.EnvironmentVariables["UXPLAYRC"] = Path.Combine(dir, "uxplayrc");
            // Видео показывать сразу, не отбрасывая опоздавшие кадры (иначе FPS проседает при неровной сети);
            // звук при этом остаётся выровненным по меткам времени. Требует uxplay с патчем PhoneCast.
            psi.EnvironmentVariables["PHONECAST_VIDEO_NOSYNC"] = "1";
            if (runtimeDir != null)
            {
                // Переносимая сборка: GStreamer берёт плагины только из своей папки и не трогает систему.
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneCast");
                try { Directory.CreateDirectory(data); } catch { }
                psi.EnvironmentVariables["GST_PLUGIN_SYSTEM_PATH_1_0"] = Path.Combine(runtimeDir, @"lib\gstreamer-1.0");
                psi.EnvironmentVariables["GST_PLUGIN_PATH_1_0"] = "";
                psi.EnvironmentVariables["GST_PLUGIN_PATH"] = "";
                psi.EnvironmentVariables["GST_PLUGIN_SCANNER_1_0"] = Path.Combine(runtimeDir, @"libexec\gstreamer-1.0\gst-plugin-scanner.exe");
                psi.EnvironmentVariables["GST_REGISTRY_1_0"] = Path.Combine(data, "gst-registry.bin");
                psi.EnvironmentVariables["PATH"] = Path.Combine(runtimeDir, "bin") + ";" + Environment.GetEnvironmentVariable("PATH");
            }

            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(p, e.Data); };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(p, e.Data); };
            p.Exited += delegate { OnExited(p); };
            try
            {
                p.Start();
            }
            catch (Exception ex)
            {
                btnRestart.Text = IphoneOnText;
                SetStatus("Не удалось запустить UxPlay", ex.Message, Color.Firebrick);
                return;
            }
            KillOnExitJob.Add(p);
            proc = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            btnRestart.Text = IphoneOffText;
            SetStatus("Запуск…", "Первый запуск после установки может занять до минуты.", SystemColors.ControlText);
        }

        void OnExited(Process p)
        {
            if (stopping || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (proc != p) return; // это был намеренный перезапуск или выключение
                    StopUxplay();
                    btnRestart.Text = IphoneOnText;
                    SetStatus("Приём iPhone остановился", "Нажмите «Включить приём iPhone». Если повторится — «Записать лог».", Color.Firebrick);
                });
            }
            catch { }
        }

        static readonly Regex ReDevice = new Regex(@"connection request from (.+?) \((.+?)\) with deviceID");
        static readonly Regex ReVideo = new Regex(@"codec is (h26\d): geometry is \(w,h\)=\((\d+),(\d+)\)");

        void OnLine(Process p, string line)
        {
            if (line == null) return;
            lock (logLock)
            {
                if (log != null) { try { log.WriteLine(line); } catch { } }
            }
            if (stopping || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate { if (proc == p) Parse(line); });
            }
            catch { }
        }

        // Плавность iPhone: UxPlay (с патчем PhoneCast) пишет строку «timestamps jumped», когда кадры или звук
        // приходят рывком. Число таких строк за сеанс — объективная мера рывков (0–2 в минуту — норма).
        int iphoneVideoJumps, iphoneAudioJumps;
        int ntpSendErrors;   // подряд идущие ошибки отправки запросов времени (пропала сеть)
        DateTime iphoneStreamStart = DateTime.MinValue;

        void LogIphoneSmoothness(string when)
        {
            if (iphoneStreamStart == DateTime.MinValue) return;
            double minutes = (DateTime.Now - iphoneStreamStart).TotalMinutes;
            AppLog.Write(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "iPhone, плавность ({0}): за {1:F1} мин рывков видео {2}, звука {3}", when, minutes, iphoneVideoJumps, iphoneAudioJumps));
        }

        void Parse(string line)
        {
            if (line.Contains("timestamps jumped"))
            {
                if (line.Contains("audio")) iphoneAudioJumps++; else iphoneVideoJumps++;
                return;
            }
            Match m;
            if (line.Contains("Initialized server socket"))
            {
                ntpSendErrors = 0;
                SetWaiting();
            }
            else if ((m = ReDevice.Match(line)).Success)
            {
                device = m.Groups[1].Value;
                SetStatus("Подключается " + device + "…", "", SystemColors.ControlText);
            }
            else if ((m = ReVideo.Match(line)).Success)
            {
                // Эта строка повторяется при повороте экрана, поэтому отсчёт начинаем только один раз за сеанс.
                if (iphoneStreamStart == DateTime.MinValue)
                {
                    iphoneStreamStart = DateTime.Now;
                    iphoneVideoJumps = iphoneAudioJumps = 0;
                }
                string codec = m.Groups[1].Value == "h265" ? "HEVC" : "H.264";
                SetStatus("Идёт трансляция", (device.Length > 0 ? device + " · " : "") + m.Groups[2].Value + "×" + m.Groups[3].Value + " · " + codec
                    + "\nОкно с картинкой не сворачивайте — OBS перестанет его видеть.", Color.ForestGreen);
            }
            else if (line.Contains("Connection closed on socket") || line.Contains("Output window was closed"))
            {
                LogIphoneSmoothness("сеанс окончен");
                iphoneStreamStart = DateTime.MinValue;
                device = "";
                SetWaiting();
            }
            else if (line.Contains("raop_ntp error sending request"))
            {
                // Сетевой адаптер пропал (Wi‑Fi выключили, кабель вынули): UxPlay сам такого обрыва не замечает
                // и держит последний кадр вечно. После нескольких ошибок подряд перезапускаем приём.
                if (++ntpSendErrors == 6)
                {
                    AppLog.Write("iPhone: сеть пропала, перезапускаю приём");
                    StartUxplay();
                    SetStatus("Сеть пропала", "Приём iPhone перезапущен. Когда сеть вернётся, подключите телефон заново.", Color.DarkOrange);
                }
            }
            else if (line.Contains("PhoneCast: audio output failed"))
            {
                SetStatus("Идёт трансляция без звука", "Устройство вывода звука на компьютере отключилось (наушники, колонки). Картинка продолжается;\nзвук вернётся при следующем подключении телефона.", Color.DarkOrange);
            }
            else if (line.Contains("client may be offline"))
            {
                SetStatus("Телефон не отвечает", "Экран iPhone заблокирован или пропала сеть. Трансляция продолжится сама.", Color.DarkOrange);
            }
        }

        void SetWaiting()
        {
            SetStatus("Ждёт iPhone", "На iPhone: Пункт управления → «Повтор экрана» → PhoneCast.\nТелефон и ноутбук должны быть в одной сети Wi‑Fi.", SystemColors.ControlText);
        }

        /// <summary>Сохраняет в один файл журнал программы, логи UxPlay и scrcpy и сведения о сети.</summary>
        async void SaveLogClicked()
        {
            AppLog.Write("кнопка: Записать лог");
            LogIphoneSmoothness("сейчас");
            if (scrcpyProc != null) AppLog.Write("Android сейчас: " + FpsSummary());
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "Куда сохранить лог PhoneCast";
                d.Filter = "Текстовый файл (*.txt)|*.txt";
                d.FileName = "PhoneCast-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                btnLog.Enabled = false;
                string oldText = btnLog.Text;
                btnLog.Text = "Собираю…";
                try
                {
                    string target = d.FileName;
                    string uxplay = UxplayPath;
                    await Task.Run(delegate { File.WriteAllText(target, AppLog.BuildReport(dir, uxplay), new UTF8Encoding(true)); });
                    AppLog.Write("лог сохранён: " + target);
                    Process.Start("explorer.exe", "/select,\"" + target + "\"");
                }
                catch (Exception ex)
                {
                    AppLog.Write("не удалось сохранить лог: " + ex.Message);
                    MessageBox.Show(this, "Не удалось сохранить лог:\n" + ex.Message, "PhoneCast", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                btnLog.Text = oldText;
                btnLog.Enabled = true;
            }
        }

        // ---------- Android (Miracast) ----------

        /// <summary>Открывает приёмник «Беспроводной дисплей»; пока он открыт, компьютер виден телефонам.</summary>
        bool OpenMiracastReceiver()
        {
            if (!Directory.Exists(MiracastPackageDir))
            {
                MessageBox.Show(this,
                    "В Windows не установлен компонент «Беспроводной дисплей».\n\n"
                    + "Параметры → Система → Дополнительные компоненты → «Просмотр функций» →\n"
                    + "«Беспроводной дисплей» → Установить. Затем нажмите кнопку ещё раз.",
                    "PhoneCast и Android", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                Process.Start("explorer.exe", MiracastAppId);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть приёмник:\n" + ex.Message, "PhoneCast и Android");
                return false;
            }
        }

        // ---------- OBS ----------

        async void AddToObsClicked(Button button, bool android)
        {
            AppLog.Write("кнопка: " + button.Text);
            button.Enabled = false;
            string oldText = button.Text;
            button.Text = "Подключаюсь к OBS…";
            string message;
            bool ok = false;
            try
            {
                message = android
                    ? await Task.Run(() => ObsClient.AddSource(ObsAndroidSourceName, ObsAndroidWindow, true))
                    : await Task.Run(() => ObsClient.AddSource(ObsSourceName, ObsWindow, false));
                ok = true;
            }
            catch (ObsUnavailableException)
            {
                message = "Не удалось связаться с OBS.\n\n"
                    + "Чтобы PhoneCast добавил источник сам (нужно один раз):\n"
                    + "1. Запустите OBS.\n"
                    + "2. Сервис → Настройки сервера WebSocket → «Включить сервер WebSocket» → ОК.\n"
                    + "3. Нажмите кнопку ещё раз.\n\n"
                    + "Либо вручную: Источники → «+» → Захват окна → окно\n"
                    + (android
                        ? "«[scrcpy.exe]: PhoneCast Android» (оно появляется после начала трансляции)."
                        : "«[uxplay.exe]: Direct3D11 renderer» (оно появляется после подключения iPhone).");
            }
            catch (Exception ex)
            {
                message = "OBS ответил ошибкой:\n" + ex.Message;
            }
            button.Text = oldText;
            button.Enabled = true;
            AppLog.Write("OBS: " + message);
            MessageBox.Show(this, message, "PhoneCast и OBS", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
    }

    class ObsUnavailableException : Exception { }

    /// <summary>Минимальный клиент obs-websocket 5.x: вход и несколько запросов.</summary>
    static class ObsClient
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        /// <param name="android">true: окно scrcpy; его точное имя берётся из списка окон, который видит OBS.</param>
        /// <summary>Подключается к OBS на этом компьютере и проходит вход. Бросает ObsUnavailableException, если OBS не отвечает.</summary>
        static ClientWebSocket Open()
        {
            int port = 4455;
            string password = "";
            // Порт и пароль берём из настроек самого OBS на этом компьютере.
            try
            {
                string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"obs-studio\plugin_config\obs-websocket\config.json");
                Dictionary<string, object> c = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfg));
                if (c.ContainsKey("server_port")) port = Convert.ToInt32(c["server_port"]);
                if (c.ContainsKey("server_password")) password = Convert.ToString(c["server_password"]);
            }
            catch { }

            ClientWebSocket ws = new ClientWebSocket();
            try
            {
                try
                {
                    using (CancellationTokenSource cts = new CancellationTokenSource(3000))
                    {
                        ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), cts.Token).GetAwaiter().GetResult();
                    }
                }
                catch
                {
                    throw new ObsUnavailableException();
                }

                Dictionary<string, object> hello = Receive(ws);
                Dictionary<string, object> identify = new Dictionary<string, object>();
                identify["rpcVersion"] = 1;
                identify["eventSubscriptions"] = 0;
                Dictionary<string, object> helloData = (Dictionary<string, object>)hello["d"];
                if (helloData.ContainsKey("authentication"))
                {
                    Dictionary<string, object> auth = (Dictionary<string, object>)helloData["authentication"];
                    string secret = Sha256Base64(password + Convert.ToString(auth["salt"]));
                    identify["authentication"] = Sha256Base64(secret + Convert.ToString(auth["challenge"]));
                }
                Send(ws, 1, identify);
                Dictionary<string, object> identified;
                try
                {
                    identified = Receive(ws);
                }
                catch
                {
                    throw new Exception("OBS не принял пароль WebSocket.");
                }
                if (Convert.ToInt32(identified["op"]) != 2) throw new Exception("OBS не принял подключение.");
                return ws;
            }
            catch
            {
                ws.Dispose();
                throw;
            }
        }

        public static string AddSource(string name, string window, bool android)
        {
            using (ClientWebSocket ws = Open())
            {
                Dictionary<string, object> settings = new Dictionary<string, object>();
                settings["window"] = window;
                settings["priority"] = 2;        // искать окно по имени процесса
                settings["method"] = 2;          // Windows Graphics Capture: видит окно, даже если оно перекрыто
                settings["cursor"] = false;
                settings["client_area"] = true;  // без рамки и заголовка
                settings["capture_audio"] = true; // звук телефона тем же источником

                Dictionary<string, object> list = Request(ws, "GetInputList", null);
                bool exists = false;
                foreach (object o in (IEnumerable)list["inputs"])
                {
                    Dictionary<string, object> input = (Dictionary<string, object>)o;
                    if (Convert.ToString(input["inputName"]) == name) exists = true;
                }

                Dictionary<string, object> data = new Dictionary<string, object>();
                if (exists)
                {
                    data["inputName"] = name;
                    data["inputSettings"] = settings;
                    Request(ws, "SetInputSettings", data);
                    if (android) PickWindow(ws, name, ":scrcpy.exe");
                    bool framed = FrameExisting(ws, name);
                    return "Источник «" + name + "» уже есть в OBS — его настройки обновлены."
                        + (framed ? "\n\nИсточнику задана постоянная рамка на его нынешнем месте: при повороте телефона картинка вписывается в неё и больше не «прыгает»." : "");
                }
                string scene = CurrentScene(ws);
                data["sceneName"] = scene;
                data["inputName"] = name;
                data["inputKind"] = "window_capture";
                data["inputSettings"] = settings;
                Dictionary<string, object> created = Request(ws, "CreateInput", data);
                const string frameNote = "\n\nИсточник вписан в рамку во весь кадр: при повороте телефона картинка остаётся по центру и не «прыгает». Рамку можно двигать и растягивать в OBS как обычно.";
                bool fitted = false;
                try
                {
                    if (created.ContainsKey("sceneItemId")) { FitToCanvas(ws, scene, Convert.ToInt32(created["sceneItemId"])); fitted = true; }
                }
                catch (Exception ex) { AppLog.Write("OBS: рамку задать не удалось: " + ex.Message); }
                if (android)
                {
                    PickWindow(ws, name, ":scrcpy.exe");
                    return "Источник «" + name + "» добавлен в сцену «" + scene + "».\n\n"
                        + "Картинка появится, когда идёт трансляция с Android. Звук телефона идёт этим же источником."
                        + (fitted ? frameNote : "");
                }
                return "Источник «" + name + "» добавлен в сцену «" + scene + "».\n\n"
                    + "Картинка появится, когда iPhone подключён. Звук телефона идёт этим же источником."
                    + (fitted ? frameNote : "");
            }
        }

        /// <summary>Имя текущей сцены. Поле currentProgramSceneName в протоколе помечено устаревшим — берём sceneName.</summary>
        static string CurrentScene(ClientWebSocket ws)
        {
            Dictionary<string, object> r = Request(ws, "GetCurrentProgramScene", null);
            if (r.ContainsKey("sceneName") && r["sceneName"] != null) return Convert.ToString(r["sceneName"]);
            return Convert.ToString(r["currentProgramSceneName"]);
        }

        // ---------- постоянная рамка источника ----------
        // Окно с экраном телефона меняет размер при повороте, и источник в OBS «прыгал» бы вместе с ним.
        // Рамка (bounds) фиксирует место: картинка любого размера вписывается в неё с сохранением пропорций.

        static void SetBounds(ClientWebSocket ws, string scene, int itemId, double x, double y, double w, double h, int alignment)
        {
            Dictionary<string, object> t = new Dictionary<string, object>();
            t["boundsType"] = "OBS_BOUNDS_SCALE_INNER";
            t["boundsWidth"] = w;
            t["boundsHeight"] = h;
            t["boundsAlignment"] = 0;      // картинка по центру рамки
            t["positionX"] = x;
            t["positionY"] = y;
            t["alignment"] = alignment;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["sceneName"] = scene;
            d["sceneItemId"] = itemId;
            d["sceneItemTransform"] = t;
            Request(ws, "SetSceneItemTransform", d);
        }

        /// <summary>Новый источник: рамка во весь кадр OBS.</summary>
        static void FitToCanvas(ClientWebSocket ws, string scene, int itemId)
        {
            Dictionary<string, object> v = Request(ws, "GetVideoSettings", null);
            SetBounds(ws, scene, itemId, 0, 0, Convert.ToDouble(v["baseWidth"]), Convert.ToDouble(v["baseHeight"]), 5);   // 5 — левый верхний угол
        }

        /// <summary>
        /// Уже существующий источник: если рамки нет, задаём её на том месте и того размера, как источник стоит сейчас,
        /// чтобы не сломать раскладку пользователя. Если рамка уже есть — не трогаем.
        /// </summary>
        static bool FrameExisting(ClientWebSocket ws, string name)
        {
            try
            {
                string scene = CurrentScene(ws);
                return FrameExistingIn(ws, scene, name);
            }
            catch (Exception ex)
            {
                AppLog.Write("OBS: рамку существующему источнику не задали: " + ex.Message);
                return false;
            }
        }

        static bool FrameExistingIn(ClientWebSocket ws, string scene, string name)
        {
            try
            {
                Dictionary<string, object> q = new Dictionary<string, object>();
                q["sceneName"] = scene;
                q["sourceName"] = name;
                int itemId = Convert.ToInt32(Request(ws, "GetSceneItemId", q)["sceneItemId"]);
                Dictionary<string, object> g = new Dictionary<string, object>();
                g["sceneName"] = scene;
                g["sceneItemId"] = itemId;
                Dictionary<string, object> t = (Dictionary<string, object>)Request(ws, "GetSceneItemTransform", g)["sceneItemTransform"];
                if (Convert.ToString(t["boundsType"]) != "OBS_BOUNDS_NONE") return false;
                double w = Convert.ToDouble(t["width"]), h = Convert.ToDouble(t["height"]);
                if (w < 2 || h < 2)
                {
                    FitToCanvas(ws, scene, itemId);   // картинки сейчас нет — размера источника не узнать
                    return true;
                }
                SetBounds(ws, scene, itemId, Convert.ToDouble(t["positionX"]), Convert.ToDouble(t["positionY"]), w, h, Convert.ToInt32(t["alignment"]));
                return true;
            }
            catch (Exception ex)
            {
                // источник есть в OBS, но не в текущей сцене, или OBS старой версии — рамка необязательна
                AppLog.Write("OBS: рамку существующему источнику не задали: " + ex.Message);
                return false;
            }
        }

        /// <summary>Находит в списке окон, который видит сам OBS, окно нужного процесса и назначает его источнику.</summary>
        static bool PickWindow(ClientWebSocket ws, string name, string suffix)
        {
            Dictionary<string, object> q = new Dictionary<string, object>();
            q["inputName"] = name;
            q["propertyName"] = "window";
            Dictionary<string, object> r = Request(ws, "GetInputPropertiesListPropertyItems", q);
            string best = null;
            foreach (object o in (IEnumerable)r["propertyItems"])
            {
                string value = Convert.ToString(((Dictionary<string, object>)o)["itemValue"]);
                if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { best = value; break; }
            }
            if (best == null) return false;
            Dictionary<string, object> s = new Dictionary<string, object>();
            s["window"] = best;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["inputName"] = name;
            d["inputSettings"] = s;
            Request(ws, "SetInputSettings", d);
            return true;
        }

#if TEST_BUILD
        /// <summary>
        /// Проверка рамки на работающем OBS: всё делается во временной сцене с временным источником,
        /// которые в конце удаляются; сцены пользователя не затрагиваются.
        /// </summary>
        public static string FrameSelfTest()
        {
            StringBuilder sb = new StringBuilder();
            string scene = "PhoneCast-test-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string src = scene + "-src";
            using (ClientWebSocket ws = Open())
            {
                Dictionary<string, object> ver = Request(ws, "GetVersion", null);
                sb.AppendLine("OBS " + ver["obsVersion"] + ", obs-websocket " + ver["obsWebSocketVersion"]);
                Dictionary<string, object> v = Request(ws, "GetVideoSettings", null);
                sb.AppendLine("canvas " + v["baseWidth"] + "x" + v["baseHeight"]);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["sceneName"] = scene;
                Request(ws, "CreateScene", d);
                try
                {
                    // 1) новый источник: рамка во весь кадр
                    Dictionary<string, object> st = new Dictionary<string, object>();
                    st["width"] = 300;
                    st["height"] = 650;
                    Dictionary<string, object> c = new Dictionary<string, object>();
                    c["sceneName"] = scene;
                    c["inputName"] = src;
                    c["inputKind"] = "color_source_v3";
                    c["inputSettings"] = st;
                    int id = Convert.ToInt32(Request(ws, "CreateInput", c)["sceneItemId"]);
                    FitToCanvas(ws, scene, id);
                    sb.AppendLine("new source:      " + Describe(ws, scene, id));

                    // 2) источник «повернули» (стал широким): рамка та же, картинка вписана
                    st["width"] = 650;
                    st["height"] = 300;
                    Dictionary<string, object> u = new Dictionary<string, object>();
                    u["inputName"] = src;
                    u["inputSettings"] = st;
                    Request(ws, "SetInputSettings", u);
                    Thread.Sleep(400);
                    sb.AppendLine("after rotation:  " + Describe(ws, scene, id));

                    // 3) существующий источник без рамки, поставленный пользователем: рамка на его месте
                    Dictionary<string, object> t = new Dictionary<string, object>();
                    t["boundsType"] = "OBS_BOUNDS_NONE";
                    t["positionX"] = 100.0;
                    t["positionY"] = 50.0;
                    t["scaleX"] = 0.5;
                    t["scaleY"] = 0.5;
                    Dictionary<string, object> sst = new Dictionary<string, object>();
                    sst["sceneName"] = scene;
                    sst["sceneItemId"] = id;
                    sst["sceneItemTransform"] = t;
                    Request(ws, "SetSceneItemTransform", sst);
                    Thread.Sleep(300);
                    sb.AppendLine("user layout:     " + Describe(ws, scene, id));
                    sb.AppendLine("FrameExisting -> " + FrameExistingIn(ws, scene, src));
                    sb.AppendLine("framed in place: " + Describe(ws, scene, id));
                    sb.AppendLine("second call   -> " + FrameExistingIn(ws, scene, src) + " (ожидается False: рамка уже есть)");

                    // 4) проверка захвата окна: набор настроек, который мы задаём, принят OBS
                    Dictionary<string, object> ws2 = new Dictionary<string, object>();
                    ws2["window"] = "PhoneCast Android:SDL_app:scrcpy.exe";
                    ws2["priority"] = 2;
                    ws2["method"] = 2;
                    ws2["cursor"] = false;
                    ws2["client_area"] = true;
                    ws2["capture_audio"] = true;
                    Dictionary<string, object> c2 = new Dictionary<string, object>();
                    c2["sceneName"] = scene;
                    c2["inputName"] = src + "-win";
                    c2["inputKind"] = "window_capture";
                    c2["inputSettings"] = ws2;
                    Request(ws, "CreateInput", c2);
                    Dictionary<string, object> gq = new Dictionary<string, object>();
                    gq["inputName"] = src + "-win";
                    Dictionary<string, object> got = (Dictionary<string, object>)Request(ws, "GetInputSettings", gq)["inputSettings"];
                    StringBuilder keys = new StringBuilder();
                    foreach (KeyValuePair<string, object> kv in got) keys.Append(kv.Key + "=" + kv.Value + " ");
                    sb.AppendLine("window_capture settings kept: " + keys.ToString().Trim());
                    Dictionary<string, object> dq = new Dictionary<string, object>();
                    dq["inputName"] = src + "-win";
                    Request(ws, "GetInputDefaultSettings", MakeKind("window_capture"));
                    Dictionary<string, object> defs = (Dictionary<string, object>)Request(ws, "GetInputDefaultSettings", MakeKind("window_capture"))["defaultInputSettings"];
                    StringBuilder dk = new StringBuilder();
                    foreach (KeyValuePair<string, object> kv in defs) dk.Append(kv.Key + "=" + kv.Value + " ");
                    sb.AppendLine("window_capture defaults: " + dk.ToString().Trim());
                }
                finally
                {
                    foreach (string n in new[] { src, src + "-win" })
                    {
                        try { Dictionary<string, object> r = new Dictionary<string, object>(); r["inputName"] = n; Request(ws, "RemoveInput", r); } catch { }
                    }
                    try { Dictionary<string, object> r = new Dictionary<string, object>(); r["sceneName"] = scene; Request(ws, "RemoveScene", r); sb.AppendLine("cleanup: временная сцена и источники удалены"); }
                    catch (Exception ex) { sb.AppendLine("cleanup FAILED: " + ex.Message + " (сцена " + scene + ")"); }
                }
            }
            return sb.ToString();
        }

        static Dictionary<string, object> MakeKind(string kind)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["inputKind"] = kind;
            return d;
        }

        static string Describe(ClientWebSocket ws, string scene, int id)
        {
            Dictionary<string, object> g = new Dictionary<string, object>();
            g["sceneName"] = scene;
            g["sceneItemId"] = id;
            Dictionary<string, object> t = (Dictionary<string, object>)Request(ws, "GetSceneItemTransform", g)["sceneItemTransform"];
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "bounds={0} {1}x{2} pos=({3},{4}) shown={5}x{6} source={7}x{8}",
                t["boundsType"], t["boundsWidth"], t["boundsHeight"], t["positionX"], t["positionY"], t["width"], t["height"], t["sourceWidth"], t["sourceHeight"]);
        }
#endif

        static string Sha256Base64(string s)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
            }
        }

        static int nextId = 1;

        static Dictionary<string, object> Request(ClientWebSocket ws, string type, Dictionary<string, object> data)
        {
            string id = "pc" + (nextId++);
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["requestType"] = type;
            d["requestId"] = id;
            if (data != null) d["requestData"] = data;
            Send(ws, 6, d);
            while (true)
            {
                Dictionary<string, object> msg = Receive(ws);
                if (Convert.ToInt32(msg["op"]) != 7) continue;
                Dictionary<string, object> r = (Dictionary<string, object>)msg["d"];
                if (Convert.ToString(r["requestId"]) != id) continue;
                Dictionary<string, object> st = (Dictionary<string, object>)r["requestStatus"];
                if (!Convert.ToBoolean(st["result"]))
                {
                    string comment = st.ContainsKey("comment") ? Convert.ToString(st["comment"]) : "";
                    throw new Exception(type + ": код " + st["code"] + (comment.Length > 0 ? " — " + comment : ""));
                }
                return r.ContainsKey("responseData") && r["responseData"] != null
                    ? (Dictionary<string, object>)r["responseData"]
                    : new Dictionary<string, object>();
            }
        }

        static void Send(ClientWebSocket ws, int op, Dictionary<string, object> d)
        {
            Dictionary<string, object> msg = new Dictionary<string, object>();
            msg["op"] = op;
            msg["d"] = d;
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(msg));
            using (CancellationTokenSource cts = new CancellationTokenSource(5000))
            {
                ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token).GetAwaiter().GetResult();
            }
        }

        static Dictionary<string, object> Receive(ClientWebSocket ws)
        {
            byte[] buffer = new byte[16384];
            using (MemoryStream ms = new MemoryStream())
            using (CancellationTokenSource cts = new CancellationTokenSource(5000))
            {
                while (true)
                {
                    WebSocketReceiveResult r = ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token).GetAwaiter().GetResult();
                    if (r.MessageType == WebSocketMessageType.Close) throw new Exception("OBS закрыл соединение.");
                    ms.Write(buffer, 0, r.Count);
                    if (r.EndOfMessage) break;
                }
                return Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(ms.ToArray()));
            }
        }
    }
}
