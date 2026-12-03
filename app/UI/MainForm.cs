using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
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
        Process proc;
        int uxplayExited;       // защита от двойного вызова OnExited
        bool stopping;
        string device = "";

        Label status, detail, iphoneSummary;
        Button btnObs, btnRestart, btnLog, btnIphoneSettings;
        NotifyIcon tray;

        const int WindowWidth = 568;
        const int Gutter = 20;
        const int CardWidth = WindowWidth - 2 * Gutter;
        const int CardInset = 16;
        const int CardContent = CardWidth - 2 * CardInset;
        const int CardButtonWidth = (CardContent - 12) / 2;
        const int CardRight = CardWidth - CardInset - CardButtonWidth;

        internal static string ResolveUxplayPath(string appDirectory)
        {
            string bundled = Path.Combine(appDirectory, "runtime", "bin", "uxplay.exe");
            if (File.Exists(bundled)) return bundled;
            string local = Path.GetFullPath(Path.Combine(appDirectory, "..", "third_party", "uxplay", "build-phonecast", "uxplay.exe"));
            return File.Exists(local) ? local : DevUxplayPath;
        }

        public MainForm()
        {
            UxplayPath = ResolveUxplayPath(dir);
            string bundled = Path.Combine(dir, "runtime");
            runtimeDir = UxplayPath == Path.Combine(bundled, "bin", "uxplay.exe") ? bundled : null;

            Text = AppInfo.Title;
            Font = new Font("Segoe UI", 9.5f);
            Theme.Window(this);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            const int headerHeight = 88;
            const int profileTop = 106;
            const int iphoneTop = 150;
            const int iphoneHeight = 208;
#if IOS_ONLY
            int footerTop = iphoneTop + iphoneHeight + 16;
#else
            const int androidTop = iphoneTop + iphoneHeight + 10;
            int footerTop = androidTop + AndroidSectionHeight + 16;
#endif
            ClientSize = new Size(WindowWidth, footerTop + 54);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = SystemIcons.Application;

            BrandHeader header = new BrandHeader();
            header.SetBounds(Gutter, 0, CardWidth, headerHeight);
            Label subtitle = new Label();
            subtitle.Text = "Экран телефона в Windows и OBS";
            subtitle.Font = new Font("Consolas", 10f);
            subtitle.ForeColor = Theme.TextMuted;
            subtitle.SetBounds(Gutter, 60, 332, 22);
            Controls.Add(subtitle);
            Controls.Add(header);
            BuildProfileRow(profileTop);

            GroupBox iphone = new ThemedGroupBox();
            iphone.Text = "iPhone";
            iphone.Font = new Font("Consolas", 11f, FontStyle.Bold);
            iphone.SetBounds(Gutter, iphoneTop, CardWidth, iphoneHeight);
            Font normal = Font;

            status = new Label();
            status.Font = new Font("Segoe UI Semibold", 12f);
            status.AutoEllipsis = true;
            status.SetBounds(CardInset, 25, CardContent, 27);
            detail = new Label();
            detail.Font = normal;
            detail.ForeColor = Theme.TextMuted;
            detail.AutoEllipsis = true;
            detail.SetBounds(CardInset, 52, CardContent, 48);
            iphoneDecoderStatus = AddDecoderStatus(iphone, 100);

            // слева — главное действие, справа — вывод в OBS (так же устроен блок Android)
            btnRestart = new ThemedButton();
            btnRestart.Font = normal;
            btnRestart.Text = IphoneOnText;
            btnRestart.SetBounds(CardInset, 126, CardButtonWidth, 36);
            Theme.Primary(btnRestart);
            btnRestart.Click += delegate
            {
                AppLog.Write("кнопка: " + btnRestart.Text);
                if (proc != null) { StopUxplay(); SetIphoneOff(); }
                else { EnsureFirewall(); StartUxplay(); }
            };

            btnObs = new ThemedButton();
            btnObs.Font = normal;
            btnObs.Text = "Добавить iPhone в OBS";
            btnObs.SetBounds(CardRight, 126, CardButtonWidth, 36);
            btnObs.Click += delegate { AddToObsClicked(btnObs, false); };

            iphoneSummary = new Label();
            iphoneSummary.Font = normal;
            iphoneSummary.ForeColor = Theme.TextMuted;
            iphoneSummary.SetBounds(CardInset, 169, CardContent - 132, 32);
            iphoneSummary.Text = Settings.IphoneSummary();

            btnIphoneSettings = new ThemedButton();
            btnIphoneSettings.Font = normal;
            btnIphoneSettings.Text = "Настройки";
            btnIphoneSettings.SetBounds(CardWidth - CardInset - 120, 168, 120, 32);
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
            BuildAndroidSection(androidTop);
#endif

            // общее для обоих телефонов
            btnLog = new ThemedButton();
            btnLog.Text = "Записать лог";
            btnLog.SetBounds(Gutter, footerTop, 132, 34);
            btnLog.Click += delegate { SaveLogClicked(); };
            Controls.Add(btnLog);
            LinkLabel help = new LinkLabel();
            help.Text = "Нет картинки?";
            help.TextAlign = ContentAlignment.MiddleRight;
            help.SetBounds(WindowWidth - Gutter - 120, footerTop + 6, 120, 22);
            help.LinkClicked += delegate { ShowBlackScreenHelp(); };
            Controls.Add(help);
#if TEST_BUILD
            // Только в тестовой сборке: в рабочей этих кнопок нет.
            Button btnFps = new ThemedButton();
            btnFps.Text = "FPS";
            btnFps.SetBounds(Gutter + 142, footerTop, 66, 34);
            btnFps.Click += delegate { ToggleFpsWindow(); };
            Controls.Add(btnFps);
            Button btnLatency = new ThemedButton();
            btnLatency.Text = "Замер задержки";
            btnLatency.SetBounds(Gutter + 218, footerTop, 144, 34);
            btnLatency.Click += delegate { OpenLatencyMeter(); };
            Controls.Add(btnLatency);
#endif

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Открыть PhoneCast", null, delegate { RestoreFromTray(); });
            menu.Items.Add("Выход", null, delegate { Close(); });
            Theme.Menu(menu);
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
                if (networkTimer != null) networkTimer.Stop();
                StopUxplay();
                StopAndroidOnClose();
                tray.Visible = false;
                try { if (showEvent != null) { showEvent.Set(); showEvent.Dispose(); } } catch { }
            };

            // Все контролы уже созданы: раскрашиваем окно целиком.
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96F, 96F);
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
            List<string> list = Net.HomeAddresses();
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
                AppLog.Write("сеть: изменились локальные адреса");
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
                DialogResult answer = NoticeDialog.Show(this,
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
            catch (Exception ex) { AppLog.Write("брандмауэр: ошибка " + AppLog.ErrorCode(ex)); }
        }

        void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            tray.Visible = false;
        }

        // ---------- UxPlay ----------

        void SetStatus(string title, string text, Color color, string diagnostic = null)
        {
            AppLog.Write("iPhone: " + (diagnostic ?? title));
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
            NoticeDialog.Show(this,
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
                "Нажмите «Включить приём iPhone», и компьютер появится на iPhone в списке «Повтор экрана».", Theme.Text);
        }

        void StopUxplay()
        {
            LogIphoneSmoothness("приём остановлен");
            iphoneStreamStart = DateTime.MinValue;
            Process p = proc;
            proc = null;
            ResetIphoneDecoder();
#if TEST_BUILD
            ResetIphoneFps();
#endif
            if (p != null)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(500); } } catch { }
                p.Dispose();
            }
        }

        /// <summary>Быстро останавливает Android при закрытии окна, не дожидаясь завершения adb.</summary>
        void StopAndroidOnClose()
        {
            androidSession++;   // отменяет отложенные поиск телефона и переподключение
#if TEST_BUILD
            CloseFpsWindow();
#endif
            Process p = scrcpyProc;
            scrcpyProc = null;
            if (p != null)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(500); } } catch { }
                p.Dispose();
            }
            Adb.ShuttingDown = true;
            if (Scrcpy.Dir != null)
            {
                try
                {
                    using (Process adb = new Process())
                    {
                        adb.StartInfo = Proc.Captured(Path.Combine(Scrcpy.Dir, "adb.exe"), "kill-server");
                        adb.Start();
                        // Освобождение объекта не останавливает запущенный процесс: окно можно закрывать сразу.
                    }
                }
                catch { }
            }
        }

        void StartUxplay()
        {
            StopUxplay();
            uxplayExited = 0;
            device = "";
            if (!File.Exists(UxplayPath))
            {
                btnRestart.Text = IphoneOnText;
                SetStatus("UxPlay не найден", "Нет файла " + UxplayPath, Theme.Error);
                return;
            }
            // Чужой экземпляр занял бы постоянные порты AirPlay.
            foreach (Process stray in Process.GetProcessesByName("uxplay"))
            {
                try { stray.Kill(); stray.WaitForExit(500); } catch { }
                stray.Dispose();
            }
            string uxplayArgs = Settings.UxplayArgs();
            AppLog.Write("uxplay " + uxplayArgs);
            ProcessStartInfo psi = Proc.Captured(UxplayPath, uxplayArgs);
            psi.WorkingDirectory = dir;
            // Базовые настройки (имя, порты, vsync) лежат в uxplayrc рядом с программой.
            psi.EnvironmentVariables["UXPLAYRC"] = Path.Combine(dir, "uxplayrc");
            psi.EnvironmentVariables.Remove("PHONECAST_HEVC_DECODER");
#if TEST_BUILD
            if (Settings.Int("iphone.mode") != 1)
                psi.EnvironmentVariables["PHONECAST_HEVC_DECODER"] = Settings.IphoneHevcDecoder();
#endif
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
            else psi.EnvironmentVariables["PATH"] = Path.GetDirectoryName(DevUxplayPath) + ";" + Environment.GetEnvironmentVariable("PATH");

            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(p, e.Data); };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(p, e.Data); };
            p.Exited += delegate { OnExited(p); };
            proc = p;
            try
            {
                p.Start();
            }
            catch (Exception ex)
            {
                proc = null;
                btnRestart.Text = IphoneOnText;
                SetStatus("Не удалось запустить UxPlay", ex.Message, Theme.Error,
                    "не удалось запустить UxPlay: " + AppLog.ErrorCode(ex));
                return;
            }
            KillOnExitJob.Add(p);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (p.HasExited) OnExited(p);
#if TEST_BUILD
            RefreshFpsWindow();
#endif
            btnRestart.Text = IphoneOffText;
            SetStatus("Запуск…", "Первый запуск после установки может занять до минуты.", Theme.Text);
        }

        void OnExited(Process p)
        {
            if (stopping || IsDisposed) return;
            // Защита от двойного вызова: событие Exited + явная проверка HasExited после Start.
            if (System.Threading.Interlocked.Exchange(ref uxplayExited, 1) != 0) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (proc != p) return; // это был намеренный перезапуск или выключение
                    StopUxplay();
                    btnRestart.Text = IphoneOnText;
                    SetStatus("Приём iPhone остановился", "Нажмите «Включить приём iPhone». Если повторится — «Записать лог».", Theme.Error);
                });
            }
            catch { }
        }

        static readonly Regex ReDevice = new Regex(@"connection request from (.+?) \((.+?)\) with deviceID");
        static readonly Regex ReVideo = new Regex(@"codec is (h26\d): geometry is \(w,h\)=\((\d+),(\d+)\)");
        static readonly Regex ReIphoneClockJump = new Regex(
            @"^PhoneCast: (audio|video) timestamps jumped by\s+([+-]?[0-9]+\.[0-9]+) secs, re-anchoring\s*$");
#if TEST_BUILD
        // Ключи plist от клиента AirPlay в порядке предпочтения: сколько кадров реально ушло,
        // сколько кодируется сейчас, сколько поверхностей отдано (наиболее «честный» FPS).
        static readonly string[] AirplayFpsKeys = { "sentFramesAvg", "encoderCurrentFPS", "submitSurfaceFPS" };
#endif

        void OnLine(Process p, string line)
        {
            if (line == null) return;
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
#if TEST_BUILD
        StringBuilder iphoneFpsXml;   // накапливает многострочный plist от опции -FPSdata
        string iphoneRemoteAddress;  // адрес нужен замеру задержки только в памяти
        int iphoneFpsSamples;
        double iphoneFpsCurrent, iphoneFpsMin, iphoneFpsSum;
#endif

        void LogIphoneSmoothness(string when)
        {
            if (iphoneStreamStart == DateTime.MinValue) return;
            double minutes = (DateTime.Now - iphoneStreamStart).TotalMinutes;
            AppLog.Write(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "iPhone, плавность ({0}): за {1:F1} мин рывков видео {2}, звука {3}", when, minutes, iphoneVideoJumps, iphoneAudioJumps));
        }

        void Parse(string line)
        {
            if (ParseIphoneDecoder(line)) return;
#if TEST_BUILD
            if (line.StartsWith("Remote:", StringComparison.OrdinalIgnoreCase))
            {
                if (System.Net.IPAddress.TryParse(line.Substring(7).Trim(), out System.Net.IPAddress address))
                    iphoneRemoteAddress = address.ToString();
                return;
            }

            // plist от -FPSdata выводится многострочно: собираем его между <?xml и </plist>, затем разбираем.
            if (line.IndexOf("<plist", StringComparison.Ordinal) >= 0)
            {
                iphoneFpsXml = new StringBuilder();
                iphoneFpsXml.AppendLine(line);
                return;
            }
            if (iphoneFpsXml != null)
            {
                iphoneFpsXml.AppendLine(line);
                if (line.IndexOf("</plist>", StringComparison.Ordinal) >= 0)
                {
                    ParseIphoneFps(iphoneFpsXml.ToString());
                    iphoneFpsXml = null;
                }
                return;
            }
#endif
            Match m = ReIphoneClockJump.Match(line);
            if (m.Success)
            {
                bool audio = m.Groups[1].Value == "audio";
                if (audio) iphoneAudioJumps++; else iphoneVideoJumps++;
                AppLog.Write("UxPlay: " + (audio ? "звук" : "видео") + ", скачок метки времени " + m.Groups[2].Value + " с");
                return;
            }
            if (line.Contains("Initialized server socket"))
            {
                ntpSendErrors = 0;
                SetWaiting();
            }
            else if ((m = ReDevice.Match(line)).Success)
            {
                device = m.Groups[1].Value;
                SetDecoderStatus(iphoneDecoderStatus, "определяется…");
                SetStatus("Подключается " + device + "…", "", Theme.Text, "подключается телефон");
            }
            else if ((m = ReVideo.Match(line)).Success)
            {
                // Эта строка повторяется при повороте экрана, поэтому отсчёт начинаем только один раз за сеанс.
                if (iphoneStreamStart == DateTime.MinValue)
                {
                    iphoneStreamStart = DateTime.Now;
                    iphoneVideoJumps = iphoneAudioJumps = 0;
                    SetDecoderStatus(iphoneDecoderStatus, "не определено");
                }
                string codec = m.Groups[1].Value == "h265" ? "HEVC" : "H.264";
                SetStatus("Идёт трансляция", (device.Length > 0 ? device + " · " : "") + m.Groups[2].Value + "×" + m.Groups[3].Value + " · " + codec
                    + "\nОкно с картинкой не сворачивайте — OBS перестанет его видеть.", Theme.Success,
                    "идёт трансляция · " + m.Groups[2].Value + "×" + m.Groups[3].Value + " · " + codec);
            }
            else if (line.Contains("Connection closed on socket") || line.Contains("Output window was closed"))
            {
                LogIphoneSmoothness("сеанс окончен");
                iphoneStreamStart = DateTime.MinValue;
                SetDecoderStatus(iphoneDecoderStatus, null);
#if TEST_BUILD
                ResetIphoneFps();
#endif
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
                    SetStatus("Сеть пропала", "Приём iPhone перезапущен. Когда сеть вернётся, подключите телефон заново.", Theme.Warning);
                }
            }
            else if (line.Contains("PhoneCast: audio output failed"))
            {
                SetStatus("Идёт трансляция без звука", "Устройство вывода звука на компьютере отключилось (наушники, колонки). Картинка продолжается;\nзвук вернётся при следующем подключении телефона.", Theme.Warning);
            }
            else if (line.Contains("client may be offline"))
            {
                SetStatus("Телефон не отвечает", "Экран iPhone заблокирован или пропала сеть. Трансляция продолжится сама.", Theme.Warning);
            }
            else if (line.StartsWith("GStreamer error", StringComparison.Ordinal))
                AppLog.Write("UxPlay: ошибка GStreamer");
        }

#if TEST_BUILD
        /// <summary>Извлекает частоту кадров из собранного plist (опция -FPSdata) и обновляет окно счётчика.</summary>
        void ParseIphoneFps(string xml)
        {
            if (iphoneStreamStart == DateTime.MinValue) return;
            foreach (string key in AirplayFpsKeys)
            {
                Match m = Regex.Match(xml, @"<key>" + Regex.Escape(key) + @"</key>\s*<(?:integer|real)>([0-9]+(?:\.[0-9]+)?)</(?:integer|real)>");
                if (!m.Success) continue;
                double val;
                if (double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out val) && val <= int.MaxValue)
                {
                    // UxPlay может прислать ноль до первого отправленного кадра.
                    if (iphoneFpsSamples == 0 && val == 0) return;
                    iphoneFpsCurrent = val;
                    iphoneFpsMin = iphoneFpsSamples == 0 ? val : Math.Min(iphoneFpsMin, val);
                    iphoneFpsSamples++;
                    iphoneFpsSum += val;
                    RefreshFpsWindow();
                    return;
                }
            }
        }

        void ResetIphoneFps()
        {
            iphoneFpsXml = null;
            iphoneRemoteAddress = null;
            iphoneFpsSamples = 0;
            iphoneFpsSum = 0;
            RefreshFpsWindow();
        }
#endif

        void SetWaiting()
        {
            SetStatus("Ждёт iPhone", "На iPhone: Пункт управления → «Повтор экрана» → PhoneCast.\nТелефон и ноутбук должны быть в одной сети Wi‑Fi.", Theme.Text);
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
                    await Task.Run(delegate { AppLog.SaveReport(dir, uxplay, target); });
                    AppLog.Write("лог сохранён");
                    try { Process.Start("explorer.exe", "/select,\"" + target + "\""); }
                    catch (Exception ex) { AppLog.Write("не удалось открыть папку отчёта: " + AppLog.ErrorCode(ex)); }
                }
                catch (Exception ex)
                {
                    AppLog.Write("не удалось сохранить лог: " + AppLog.ErrorCode(ex));
                    if (!IsDisposed)
                        NoticeDialog.Show(this, "Не удалось сохранить лог:\n" + ex.Message, "PhoneCast", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    if (!IsDisposed) { btnLog.Text = oldText; btnLog.Enabled = true; }
                }
            }
        }

        // ---------- Android (Miracast) ----------

        /// <summary>Открывает приёмник «Беспроводной дисплей»; пока он открыт, компьютер виден телефонам.</summary>
        bool OpenMiracastReceiver()
        {
            if (!Directory.Exists(MiracastPackageDir))
            {
                NoticeDialog.Show(this,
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
                NoticeDialog.Show(this, "Не удалось открыть приёмник:\n" + ex.Message, "PhoneCast и Android");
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
            AppLog.Write(ok ? "OBS: источник настроен" : "OBS: не удалось настроить источник");
            NoticeDialog.Show(this, message, "PhoneCast и OBS", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
    }
}
