#if IOS_USB_DEV
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
    internal sealed class UsbSession : IDisposable
    {
        const uint ApplyOptions = 0x8028, ReadOptions = 0x8029, OpenOptions = 0x802A;
        const uint CloseWindow = 0x0010, Command = 0x0111;
        const int FullScreen = 1 << 17, AlwaysOnTop = 1 << 18;
        const int PreviewReady = 1 << 24, SettingsMask = (1 << 23) - 1;
        const int PresenceInterval = 600, ReceiverInterval = 150;
        const string ReconnectSetting = "iosusb.reconnect";
        static readonly string bin = Path.Combine(AppContext.BaseDirectory, "bin");
        static readonly string exe = Path.Combine(bin, "PhoneCast-USB-x64-v17.exe");
        static readonly string journal = Path.Combine(bin, "usb-stage-v17.txt");

        readonly Form owner;
        readonly Action changed;
        readonly Timer timer = new Timer { Interval = PresenceInterval };
        OptionsWindow optionsWindow;
        Process receiver;
        bool firstFrame, stopping, editing, disposed, polling;
        string device, target;
        bool waitingForReturn, offeredReconnect;
        int absent, present;

        DateTime previousLogWrite;
        long previousLogLength, journalOffset;
        bool sawNewJournal, journalFailed;
        string partialLine = "", stageProblem = "";
        int? sampleFps;
        int samplePcMs = -1, overruns;

        internal static bool Available {
#if LOCAL_RECEIVER
            get => File.Exists(exe);
#else
            get => false;
#endif
        }

        internal UsbSession(Form owner, Action changed)
        {
            this.owner = owner;
            this.changed = changed;
            if (!Available)
            {
                Status = "iPhone по USB в разработке";
                Detail = "Для трансляции выберите Wi-Fi и используйте AirPlay. Здесь доступен тест видео без телефона.";
                return;
            }
            timer.Tick += Refresh;
            timer.Start();
        }

        internal string DeviceKey => Running ? target : device;
        internal int ReceiverProcessId => receiver?.Id ?? 0;
        internal bool Running => receiver != null;

        // Both receiver messages carry values, never process-local pointers.
        const uint BindOptions = 0x802B;
        static (long first, long second) PackBindings()
        {
            static bool TryParse(string csv, out long first, out long second)
            {
                first = second = 0;
                var parts = csv.Split(',');
                if (parts.Length != 10) return false;
                var unique = new System.Collections.Generic.HashSet<int>();
                for (int i = 0; i < parts.Length; ++i)
                {
                    if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int key)
                        || (key & ~0x300FF) != 0 || (key & 255) < 8 || (key & 255) == 255 || !unique.Add(key))
                        return false;
                    long entry = (key & 255) | ((key >> 16) << 8);
                    if (i < 5) first |= entry << (10 * i);
                    else second |= entry << (10 * (i - 5));
                }
                return true;
            }
            if (!TryParse(Settings.Get("iosusb.keys"), out long first, out long second))
                TryParse("121,122,27,49,48,38,40,37,39,77", out first, out second);
            if (Settings.On("iosusb.rotateWindow")) second |= 1L << 50;
            return (first, second);
        }

        internal void RefreshBindings()
        {
            if (disposed || !Streaming) return;
            IntPtr preview = VideoHandle();
            if (preview == IntPtr.Zero) return;
            var (first, second) = PackBindings();
            if (SendMessageTimeout(preview, BindOptions, (IntPtr)first, (IntPtr)second, 2, 500, out var ok) == IntPtr.Zero
                || ok != (IntPtr)1)
                SetState(Status, "Поворот окна и горячие клавиши обновятся при следующем запуске.");
        }
        internal bool CanStart => Available && !string.IsNullOrEmpty(device) && !Running && !editing;
        internal bool Stopping => stopping;
        internal bool Streaming => Running && firstFrame && !stopping;
        internal string Status { get; private set; } = "Проверяем подключение…";
        internal string Detail { get; private set; } = "Подключите iPhone по USB и разблокируйте его.";
        internal event Action<int, int, int> Metrics;

        internal void Start()
        {
            if (!Available || disposed || editing || Running) return;
            if (string.IsNullOrEmpty(device))
            {
                SetState("Подключите iPhone", "Подключите iPhone по USB и разблокируйте его.");
                return;
            }
            if (!File.Exists(exe))
            {
                SetState("Приёмник v17 не найден", @"Проверьте наличие bin\PhoneCast-USB-x64-v17.exe в папке сборки.");
                return;
            }

            waitingForReturn = offeredReconnect = firstFrame = stopping = false;
            absent = present = 0;
            target = device;
            try
            {
                ResetJournal();
                optionsWindow ??= new OptionsWindow(this);
                var start = new ProcessStartInfo(exe) { WorkingDirectory = bin, UseShellExecute = false };
                start.Environment["PHONECAST_USB_OWNER"] = optionsWindow.Handle.ToInt64().ToString(CultureInfo.InvariantCulture);
                start.Environment["PHONECAST_USB_SETTINGS"] = UsbPreferences.Pack().ToString(CultureInfo.InvariantCulture);
                var (first, second) = PackBindings();
                start.Environment["PHONECAST_USB_DASHBOARD"] = owner.Handle.ToInt64().ToString(CultureInfo.InvariantCulture);
                start.Environment["PHONECAST_USB_KEYS"] = FormattableString.Invariant($"{first},{second}");
                receiver = Process.Start(start);
                if (receiver == null) throw new InvalidOperationException();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                SetState("Не удалось открыть приёмник", "Проверьте комплектность сборки PhoneCast.");
                return;
            }

            timer.Interval = ReceiverInterval;
            SetState("Подтвердите запуск приёмника", "Подтвердите запуск в окне приёмника и доверие на iPhone, если появится запрос.", true);
        }

        internal void Stop()
        {
            if (disposed || !Running || stopping) return;
            stopping = true;
            waitingForReturn = offeredReconnect = false;
            RequestClose();
            SetState("Остановка трансляции…", "Приёмник завершает USB-сеанс.", true);
        }

        internal void FocusVideo()
        {
            if (disposed || editing || !Running || stopping) return;
            IntPtr preview = VideoHandle();
            if (preview == IntPtr.Zero || !IsWindowVisible(preview)) preview = ConfirmationHandle();
            if (preview == IntPtr.Zero) return;
            if (IsIconic(preview)) ShowWindow(preview, 9);
            SetForegroundWindow(preview);
        }

        internal void EditSettings()
        {
            if (disposed || editing || stopping || owner.IsDisposed || owner.Disposing) return;
            IntPtr preview = VideoHandle();
            int current = -1;
            if (Running)
            {
                if (preview == IntPtr.Zero || !IsWindowVisible(preview) || !SendOptions(preview, ReadOptions, 0, out var bits) ||
                    (bits.ToInt64() & PreviewReady) == 0)
                {
                    SetState(Status, "Настройки USB станут доступны после появления изображения.");
                    return;
                }
                current = bits.ToInt32() & SettingsMask;
                if (!ApplyToWindow(preview, current & ~(FullScreen | AlwaysOnTop)))
                {
                    SetState(Status, "Приёмник не ответил на запрос настроек USB.");
                    return;
                }
            }

            Process editingReceiver = receiver;
            editing = true;
            try
            {
                if (!owner.Visible && owner is MainForm dashboard) dashboard.ShowDashboard(); if (owner.Visible) owner.Activate();
                if (UsbPreferences.Show(owner, current))
                {
                    current = UsbPreferences.Pack();
                    if (editingReceiver == receiver) RefreshBindings();
                    if (!disposed) changed();
                }
            }
            finally
            {
                editing = false;
                if (!disposed && !stopping && preview != IntPtr.Zero && editingReceiver == receiver && VideoHandle() == preview)
                {
                    if (ApplyToWindow(preview, current)) SetForegroundWindow(preview);
                    else SetState(Status, "Приёмник не ответил. Сохранённые настройки будут применены при следующем запуске.");
                }
            }
        }

        async void Refresh(object sender, EventArgs e)
        {
            if (disposed || polling) return;
            polling = true;
            try
            {
                if (Running)
                {
                    RefreshReceiver();
                    return;
                }

                var info = await Task.Run(IosUsbPresence.Snapshot);
                if (!disposed && !Running) RefreshPresence(info.description, info.fingerprint);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                if (!disposed) SetState(Status, "Состояние подключения временно недоступно.");
            }
            finally
            {
                polling = false;
            }
        }

        void RefreshPresence(string description, string fingerprint)
        {
            bool deviceChanged = device != fingerprint;
            device = fingerprint;
            if (!Settings.On(ReconnectSetting))
            {
                waitingForReturn = false;
                deviceChanged |= offeredReconnect;
                offeredReconnect = false;
            }
            if (waitingForReturn)
            {
                if (device == null)
                {
                    absent = present = 0;
                    return;
                }
                if (device == "")
                {
                    present = 0;
                    if (absent < 2) absent++;
                    if (absent == 2) SetState("iPhone отключён", "Подключите тот же iPhone, чтобы запустить трансляцию снова.");
                    return;
                }
                if (device != target)
                {
                    waitingForReturn = false;
                    SetState("Подключено другое устройство", description);
                    return;
                }
                if (absent < 2)
                {
                    absent = 0;
                    return;
                }
                if (++present >= 2)
                {
                    waitingForReturn = false;
                    offeredReconnect = true;
                    SetState("iPhone снова подключён", "Нажмите «Показать экран» и подтвердите запуск приёмника.");
                }
                return;
            }
            if (offeredReconnect && !deviceChanged) return;
            offeredReconnect = false;
            if (deviceChanged || Status == "Проверяем подключение…")
            {
                string status = device == "" ? "Подключите iPhone" : device == null ? "Состояние подключения неизвестно" : "Готово к запуску";
                SetState(status, device=="" ? "Подключите iPhone кабелем USB-C, разблокируйте его и подтвердите доверие к компьютеру." : description);
            }
        }

        void RefreshReceiver()
        {
            bool ended = receiver.HasExited;
            bool wasStreaming = Streaming;
            try
            {
                ReadJournal();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                journalFailed = true;
                if (!stopping) SetState(Status, "Не удалось прочитать состояние приёмника.");
            }

            if (ended)
            {
                PublishSample();
                int code = receiver.ExitCode;
                receiver.Dispose();
                receiver = null;
                timer.Interval = PresenceInterval;
                bool failed = code != 0 || journalFailed || stageProblem != "";
                waitingForReturn = firstFrame && !stopping && !failed && Settings.On(ReconnectSetting) && !string.IsNullOrEmpty(target);
                stopping = false;
                if (failed)
                {
                    string detail = stageProblem != "" ? stageProblem :
                        code != 0 ? $"Код завершения {code}. Проверьте подключение и журнал приёмника." : "Не удалось прочитать состояние приёмника.";
                    SetState("Приёмник завершил работу", detail, true);
                }
                else if (firstFrame) SetState("Трансляция завершена", "Новый запуск можно подтвердить вручную.", true);
                else SetState("Запуск отменён", "Трансляция не началась.", true);
                return;
            }

            if (stopping) RequestClose();
            else if (!wasStreaming && Streaming)
            {
                SetState("Идёт трансляция по USB", "Двойной щелчок по видео включает и выключает полноэкранный режим.", true);
            }
            if (!stopping && stageProblem != "") SetState(Status, stageProblem);
        }

        void ResetJournal()
        {
            var file = new FileInfo(journal);
            previousLogWrite = file.LastWriteTimeUtc;
            previousLogLength = file.Exists ? file.Length : 0;
            journalOffset = 0;
            sawNewJournal = journalFailed = false;
            partialLine = stageProblem = "";
            sampleFps = null;
            samplePcMs = -1;
            overruns = 0;
        }

        void ReadJournal()
        {
            var file = new FileInfo(journal);
            // v17 truncates this file only after the user confirms the new run.
            if (!file.Exists || (!sawNewJournal && file.LastWriteTimeUtc == previousLogWrite && file.Length == previousLogLength)) return;
            using var stream = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            sawNewJournal = true;
            if (stream.Length < journalOffset)
            {
                journalFailed = true;
                return;
            }
            if (stream.Length == journalOffset) return;
            stream.Position = journalOffset;
            using var reader = new StreamReader(stream);
            var lines = (partialLine + reader.ReadToEnd()).Split('\n');
            journalOffset = stream.Position;
            partialLine = lines[^1];
            for (int i = 0; i < lines.Length - 1; i++) ReadStage(lines[i].TrimEnd('\r'));
        }

        void ReadStage(string line)
        {
            switch (line)
            {
                case "first-frame":
                    if (!firstFrame) stageProblem = "";
                    firstFrame = true;
                    return;
                case "list-apple-match":
                    if (!firstFrame) stageProblem = "";
                    return;
                case "waiting-video":
                    SetStage("Подключение…");
                    return;
                case "phonecast-usb-trust-pending":
                case "phonecast-usb-trust-request":
                    SetStage("Подтвердите доверие на iPhone");
                    return;
                case "phonecast-usb-session-verified":
                    SetStage("Доверие проверено");
                    return;
                case "phonecast-usb-reading":
                    SetStage("Ожидание экрана…");
                    return;
                case "phonecast-usb-ping":
                    SetStage("Согласование видео…");
                    return;
                case "list-win32=5" when !firstFrame:
                    stageProblem = "Windows отказала в доступе к USB. Закройте другие программы трансляции.";
                    return;
                case "list-win32=32" when !firstFrame:
                    stageProblem = "USB-интерфейс занят другой программой.";
                    return;
                case "phonecast-usb-in-win32=31":
                    stageProblem = "Связь с устройством потеряна. Повторный запуск отключён.";
                    return;
                case "video-invalid-sample":
                    stageProblem = "Не удалось разобрать видеокадр iPhone.";
                    return;
                case "phonecast-usb-handshake-timeout":
                    stageProblem = "iPhone не начал передачу видеопотока.";
                    return;
                case "phonecast-usb-trust-denied":
                    stageProblem = "Запрос доверия отклонён на iPhone.";
                    return;
            }

            if (stageProblem == "")
            {
                stageProblem = line switch
                {
                    "capture-unavailable" => "iPhone недоступен. Проверьте подключение и разблокируйте телефон.",
                    "phonecast-usb-interface-failed" => "Доступ к видеоинтерфейсу не получен.",
                    "no-frame" => "Приёмник не получил кадр с телефона.",
                    "capture-error" or "stop-timeout" or "video-pipeline-error" => "Сеанс прерван. Проверьте журнал приёмника v17.",
                    _ when line.EndsWith("-failed", StringComparison.Ordinal) || line.StartsWith("phonecast-usb-in-win32=", StringComparison.Ordinal)
                        => "Сеанс прерван. Проверьте журнал приёмника v17.",
                    _ => ""
                };
            }
            if (firstFrame) ReadMetrics(line);
        }

        void ReadMetrics(string line)
        {
            // FPS and the optional PC time precede the cumulative counter in the v17 flow report.
            if (line.StartsWith("video-gap-ms=", StringComparison.Ordinal)) PublishSample();
            else if (TryMetric(line, "video-fps=", out int fps))
            {
                PublishSample();
                sampleFps = fps;
            }
            else if (TryMetric(line, "video-pc-ms=", out int pcMs)) samplePcMs = pcMs;
            else if (TryMetric(line, "video-overruns=", out int total))
            {
                overruns = total;
                PublishSample();
            }
            else if (line.StartsWith("flow-ms=", StringComparison.Ordinal))
            {
                const string over = " over=";
                int start = line.LastIndexOf(over, StringComparison.Ordinal);
                if (start >= 0 && int.TryParse(line.AsSpan(start + over.Length), NumberStyles.None, CultureInfo.InvariantCulture, out total))
                {
                    overruns = total;
                    PublishSample();
                }
            }
        }

        static bool TryMetric(string line, string prefix, out int value)
        {
            value = 0;
            return line.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(line.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        void PublishSample()
        {
            int? fps = sampleFps;
            int pcMs = samplePcMs;
            sampleFps = null;
            samplePcMs = -1;
            if (fps.HasValue) Metrics?.Invoke(fps.Value, pcMs, overruns);
        }

        void SetStage(string status)
        {
            if (!firstFrame && !stopping) SetState(status, Detail);
        }

        void SetState(string status, string detail, bool refresh = false)
        {
            if (status == Status && detail == Detail && !refresh) return;
            Status = status;
            Detail = detail;
            changed();
        }

        IntPtr VideoHandle() => ReceiverWindow("PhoneCastIphoneUsbPreview", null);
        IntPtr ConfirmationHandle() => ReceiverWindow("#32770", "PhoneCast · USB x64 · локальная проверка");

        IntPtr ReceiverWindow(string windowClass, string title)
        {
            if (receiver == null || receiver.HasExited) return IntPtr.Zero;
            IntPtr window = IntPtr.Zero;
            while ((window = FindWindowEx(IntPtr.Zero, window, windowClass, title)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(window, out uint pid);
                if (pid == receiver.Id) return window;
            }
            return IntPtr.Zero;
        }

        void RequestClose()
        {
            IntPtr preview = VideoHandle();
            if (preview != IntPtr.Zero)
            {
                PostMessage(preview, CloseWindow, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            IntPtr dialog = ConfirmationHandle();
            if (dialog == IntPtr.Zero) return;
            const int no = 7;
            IntPtr noButton = GetDlgItem(dialog, no);
            if (noButton == IntPtr.Zero) PostMessage(dialog, CloseWindow, IntPtr.Zero, IntPtr.Zero);
            else PostMessage(dialog, Command, (IntPtr)no, noButton);
        }

        static bool SendOptions(IntPtr window, uint message, int value, out IntPtr result) =>
            SendMessageTimeout(window, message, (IntPtr)value, IntPtr.Zero, 2, 500, out result) != IntPtr.Zero;

        static bool ApplyToWindow(IntPtr window, int flags) =>
            SendOptions(window, ApplyOptions, flags, out var result) && result == (IntPtr)1;

        void RequestSettings(long pid)
        {
            if (disposed || receiver == null || receiver.Id != pid || editing || stopping || !owner.IsHandleCreated) return;
            owner.BeginInvoke(new Action(() =>
            {
                if (!disposed && receiver != null && receiver.Id == pid && !receiver.HasExited) EditSettings();
            }));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Dispose();

            try
            {
                // Give v17 time to release the USB interface through its normal shutdown path.
                if (receiver != null)
                {
                    var deadline = Stopwatch.StartNew();
                    while (!receiver.HasExited && deadline.ElapsedMilliseconds < 5200)
                    {
                        RequestClose();
                        receiver.WaitForExit(100);
                    }
                }
            }
            finally
            {
                receiver?.Dispose();
                receiver = null;
                optionsWindow?.DestroyHandle();
            }
        }

        sealed class OptionsWindow : NativeWindow
        {
            readonly UsbSession session;

            internal OptionsWindow(UsbSession session)
            {
                this.session = session;
                CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); // HWND_MESSAGE
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == OpenOptions) session.RequestSettings(message.WParam.ToInt64());
                else base.WndProc(ref message);
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string windowClass, string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern IntPtr GetDlgItem(IntPtr window, int item);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    }
}
#endif
