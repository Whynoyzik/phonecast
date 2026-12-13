using System;
using System.Threading;
using System.Windows.Forms;

namespace PhoneCast
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
#if IOS_USB_DEV
            if (args.Length == 2 && args[0] == "--ios-presence")
            {
                System.IO.File.WriteAllText(args[1], IosUsbPresence.Read() + Environment.NewLine + LibUsbFiles.Inspect());
                return;
            }
            if (args.Length == 1 && (args[0] == "--ios-video-worker" || args[0] == "--ios-gpu-worker"))
            {
                Environment.ExitCode = IosUsbOffline.Decode(args[0] == "--ios-gpu-worker");
                return;
            }
            if (args.Length == 2 && args[0] == "--ios-offline")
            {
                try { System.IO.File.WriteAllText(args[1], IosUsbOffline.CheckAsync().GetAwaiter().GetResult()); }
                catch (Exception ex) { System.IO.File.WriteAllText(args[1], ex.GetType().Name); Environment.ExitCode = 1; }
                return;
            }
#endif
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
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
                    sb.AppendLine("scrcpy: " + (found ? "v" + Scrcpy.Version : "не найден"));
                    if (found)
                    {
                        sb.AppendLine("adb devices: " + Adb.Devices().Count);
                        sb.AppendLine("adb mdns services: " + Adb.Services().Count);
                    }
                    ScrcpyRelease r = ScrcpyUpdater.Latest();
                    sb.AppendLine("latest: " + r.Version + ", размер " + r.Size + " байт");
#if TEST_BUILD
                    if (args[1].EndsWith(".install.txt")) { ScrcpyUpdater.Install(r); Scrcpy.Locate(AppDomain.CurrentDomain.BaseDirectory); sb.AppendLine("installed: v" + Scrcpy.Version); }
#endif
                }
                catch (Exception ex) { sb.AppendLine("ERROR: " + AppLog.ErrorCode(ex)); }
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
                AppLog.SaveReport(appDir, MainForm.ResolveUxplayPath(appDir), args[1]);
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
                string text = "uxplay allowed=" + Firewall.IsAllowed(MainForm.ResolveUxplayPath(appDir)) + System.Environment.NewLine;
                if (Scrcpy.Dir != null)
                {
                    string adb = System.IO.Path.Combine(Scrcpy.Dir, "adb.exe");
                    text += "adb allowed=" + Firewall.IsAllowed(adb) + System.Environment.NewLine;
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
                catch (Exception ex) { report = "ERROR: " + AppLog.ErrorCode(ex); }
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
                try { ScrcpyUpdater.CleanupOnStart(); }
                catch (Exception ex) { AppLog.Write("очистка файлов scrcpy: " + AppLog.ErrorCode(ex)); }
                Settings.Load(AppDomain.CurrentDomain.BaseDirectory);
                AppLog.Write("настройки: " + Settings.Dump());
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    AppLog.Write("НЕОБРАБОТАННАЯ ОШИБКА: " + AppLog.ErrorCode(e.Exception));
                    NoticeDialog.Show(Form.ActiveForm, "Ошибка в программе:\n" + e.Exception.Message
                        + "\n\nНажмите «Записать лог» и пришлите файл автору.", "PhoneCast", icon: MessageBoxIcon.Error);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    AppLog.Write(e.ExceptionObject is Exception ex ? "АВАРИЯ: " + AppLog.ErrorCode(ex) : "АВАРИЯ");
                };
                Application.Run(new MainForm());
                AppLog.Write("программа закрыта");
            }
        }
    }
}
