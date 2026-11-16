// PhoneCast Android: собственный приёмник Miracast (пробная версия).
// Вместо штатного окна Windows «Беспроводной дисплей» принимает поток через Windows.Media.Miracast
// и проигрывает его MediaPlayer в режиме реального времени (без буфера) в обычном окне,
// которое удобно захватывать в OBS.
// Сборка: build.cmd в этой папке (штатный csc .NET Framework, код в рамках C# 5).
using System;
using System.Drawing;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Windows.Media.Core;
using Windows.Media.Miracast;
using Windows.Media.Playback;
using Windows.UI.Composition;

namespace PhoneCastAndroid
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new ReceiverForm());
            }
            catch (Exception ex)
            {
                Log.Write("FATAL " + ex);
                MessageBox.Show(ex.ToString(), "PhoneCast Android");
            }
        }
    }

    static class Log
    {
        static readonly object gate = new object();
        static readonly string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "miracast.log");
        static bool started;

        public static void Write(string line)
        {
            lock (gate)
            {
                try
                {
                    if (!started)
                    {
                        // Историю прошлых запусков сохраняем, но не даём файлу расти бесконечно.
                        if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                        File.AppendAllText(path, "\r\n===== запуск " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + " =====\r\n");
                        started = true;
                    }
                    File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\r\n");
                }
                catch { }
            }
        }
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr target);
        void EnsureOnThread(uint threadId);
    }

    class ReceiverForm : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DispatcherQueueOptions { public int dwSize; public int threadType; public int apartmentType; }

        [DllImport("CoreMessaging.dll")]
        static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

        Label status;
        IntPtr queueController;
        Compositor compositor;
        CompositionTarget target;
        SpriteVisual sprite;

        MiracastReceiver receiver;
        MiracastReceiverSession session;
        MiracastReceiverConnection connection;
        MediaPlayer player;
        MediaPlayerSurface surface;
        Timer statsTimer;
        Timer catchTimer;
        bool catching;
        int slowTicks, idleTicks;
        double lastPos, catchStartPos;
        DateTime lastTick, catchStartTime;
        DateTime playStart;

        public ReceiverForm()
        {
            Text = "PhoneCast Android";
            BackColor = Color.Black;
            ClientSize = new Size(960, 540);
            StartPosition = FormStartPosition.CenterScreen;

            status = new Label();
            status.ForeColor = Color.White;
            status.BackColor = Color.Black;
            status.Font = new Font("Segoe UI", 12f);
            status.TextAlign = ContentAlignment.MiddleCenter;
            status.Dock = DockStyle.Fill;
            Controls.Add(status);

            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { OnKey(e.KeyCode); };
            Shown += delegate { Start(); };
            Resize += delegate { Layout2(); };
            FormClosing += delegate { Stop(); };
        }

        void SetStatus(string text)
        {
            Log.Write("status: " + text.Replace("\n", " | "));
            status.Text = text;
        }

        void Ui(MethodInvoker action)
        {
            if (IsDisposed) return;
            try { BeginInvoke(action); } catch { }
        }

        async void Start()
        {
            try
            {
                // Композитору нужна очередь диспетчера на этом потоке.
                DispatcherQueueOptions o = new DispatcherQueueOptions();
                o.dwSize = Marshal.SizeOf(typeof(DispatcherQueueOptions));
                o.threadType = 2;     // DQTYPE_THREAD_CURRENT
                o.apartmentType = 2;  // DQTAT_COM_STA
                int hr = CreateDispatcherQueueController(o, out queueController);
                Log.Write("CreateDispatcherQueueController hr=0x" + hr.ToString("X8"));

                compositor = new Compositor();
                IntPtr raw;
                ((ICompositorDesktopInterop)(object)compositor).CreateDesktopWindowTarget(Handle, false, out raw);
                target = (CompositionTarget)Marshal.GetObjectForIUnknown(raw);
                Marshal.Release(raw);
                sprite = compositor.CreateSpriteVisual();
                target.Root = sprite;
                Layout2();
                Log.Write("composition ready");

                receiver = new MiracastReceiver();
                MiracastReceiverStatus st = receiver.GetStatus();
                Log.Write("receiver status: listening=" + st.ListeningStatus + " wifi=" + st.WiFiStatus);
                if (st.WiFiStatus != MiracastReceiverWiFiStatus.MiracastSupported)
                {
                    SetStatus("Wi‑Fi этого компьютера не поддерживает приём Miracast (" + st.WiFiStatus + ").");
                    return;
                }

                Log.Write("creating session");
                session = await Wait(receiver.CreateSessionAsync(null));
                Log.Write("session created, starting");
                session.AllowConnectionTakeover = true;
                session.MaxSimultaneousConnections = 1;
                session.ConnectionCreated += OnConnectionCreated;
                session.MediaSourceCreated += OnMediaSourceCreated;
                session.Disconnected += OnDisconnected;

                MiracastReceiverSessionStartResult result = await Wait(session.StartAsync());
                Log.Write("session start: " + result.Status + " ext=" + (result.ExtendedError == null ? "" : result.ExtendedError.Message));
                if (result.Status != MiracastReceiverSessionStartStatus.Success)
                {
                    SetStatus("Не удалось начать приём: " + result.Status
                        + "\nЗакройте окно Windows «Беспроводной дисплей», если оно открыто, и запустите снова.");
                    return;
                }
                SetWaiting();
            }
            catch (Exception ex)
            {
                Log.Write("start failed: " + ex);
                SetStatus("Ошибка запуска приёмника:\n" + ex.Message);
            }
        }

        /// <summary>Мост от асинхронной операции WinRT к Task (штатного GetAwaiter у этого компилятора нет).</summary>
        static System.Threading.Tasks.Task<T> Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            System.Threading.Tasks.TaskCompletionSource<T> tcs = new System.Threading.Tasks.TaskCompletionSource<T>();
            op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> o, Windows.Foundation.AsyncStatus st)
            {
                if (st == Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else tcs.TrySetException(o.ErrorCode != null ? o.ErrorCode : new Exception("Операция завершилась: " + st));
            };
            return tcs.Task;
        }

        void SetWaiting()
        {
            string name = "";
            try { name = receiver.GetCurrentSettings().FriendlyName; } catch { }
            SetStatus("Ждёт Android\n\nНа телефоне в шторке: «Трансляция» или Smart View →\n«" + name + "»");
            status.Visible = true;
        }

        void OnConnectionCreated(MiracastReceiverSession sender, MiracastReceiverConnectionCreatedEventArgs args)
        {
            MiracastReceiverConnection c = args.Connection;
            string pin = args.Pin;
            Log.Write("connection created: " + c.Transmitter.Name + " pin=" + (string.IsNullOrEmpty(pin) ? "-" : "shown"));
            try
            {
                // Опыт: без звука проигрывателю не нужно выравнивать видео по звуковым часам.
                c.StreamControl.MuteAudio = StartMuted;
                Log.Write("start muted = " + StartMuted);
            }
            catch (Exception ex) { Log.Write("start mute failed: " + ex.Message); }
            Ui(delegate
            {
                connection = c;
                SetStatus("Подключается " + c.Transmitter.Name + "…"
                    + (string.IsNullOrEmpty(pin) ? "" : "\n\nВведите на телефоне код: " + pin));
            });
        }

        void OnMediaSourceCreated(MiracastReceiverSession sender, MiracastReceiverMediaSourceCreatedEventArgs args)
        {
            MediaSource source = args.MediaSource;
            Log.Write("media source created");
            Ui(delegate { Play(source); });
        }

        void OnDisconnected(MiracastReceiverSession sender, MiracastReceiverDisconnectedEventArgs args)
        {
            Log.Write("disconnected");
            Ui(delegate
            {
                StopPlayer();
                connection = null;
                SetWaiting();
            });
        }

        void Play(MediaSource source)
        {
            try
            {
                StopPlayer();
                player = new MediaPlayer();
                player.RealTimePlayback = true;   // без буферизации: кадр показывается сразу
                player.AutoPlay = true;
                player.MediaOpened += delegate { Log.Write("player: media opened"); };
                player.MediaFailed += delegate(MediaPlayer s, MediaPlayerFailedEventArgs e)
                {
                    Log.Write("player: FAILED " + e.Error + " " + e.ErrorMessage + " hr=" + (e.ExtendedErrorCode == null ? "" : "0x" + e.ExtendedErrorCode.HResult.ToString("X8")));
                    Ui(delegate { SetStatus("Не удалось показать видео: " + e.Error + "\n" + e.ErrorMessage); status.Visible = true; });
                };
                player.PlaybackSession.PlaybackStateChanged += delegate(MediaPlaybackSession s, object e)
                {
                    Log.Write("player: state " + s.PlaybackState);
                };
                player.PlaybackSession.NaturalVideoSizeChanged += delegate(MediaPlaybackSession s, object e)
                {
                    Log.Write("player: video " + s.NaturalVideoWidth + "x" + s.NaturalVideoHeight);
                };
                player.Source = source;

                player.SetSurfaceSize(new Windows.Foundation.Size(ClientSize.Width, ClientSize.Height));
                surface = player.GetSurface(compositor);
                CompositionSurfaceBrush brush = compositor.CreateSurfaceBrush(surface.CompositionSurface);
                brush.Stretch = CompositionStretch.Uniform;
                sprite.Brush = brush;
                status.Visible = false;
                player.Play();
                Log.Write("player started");
                playStart = DateTime.Now;
                ShowStream("старт");
                if (statsTimer == null)
                {
                    statsTimer = new Timer();
                    statsTimer.Interval = 2000;
                    statsTimer.Tick += delegate { LogStats(); };
                }
                statsTimer.Start();
                if (catchTimer == null)
                {
                    catchTimer = new Timer();
                    catchTimer.Interval = 500;
                    catchTimer.Tick += delegate { CatchUpTick(); };
                }
                catching = false;
                idleTicks = 0;
                lastPos = -1;
                // catchTimer.Start();  // ускорение не действует на живой поток (проверено 12.11.2026)
            }
            catch (Exception ex)
            {
                Log.Write("play failed: " + ex);
                SetStatus("Не удалось показать видео:\n" + ex.Message);
                status.Visible = true;
            }
        }

        /// <summary>Диагностика задержки: отставание позиции проигрывания от реального времени.</summary>
        void LogStats()
        {
            if (player == null) return;
            System.Text.StringBuilder sb = new System.Text.StringBuilder("stats:");
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            double wall = (DateTime.Now - playStart).TotalSeconds;
            sb.Append(" wall=" + wall.ToString("F1", inv));
            MediaPlaybackSession ps = null;
            try { ps = player.PlaybackSession; } catch (Exception ex) { sb.Append(" session!" + ex.Message); }
            if (ps != null)
            {
                try { double pos = ps.Position.TotalSeconds; sb.Append(" pos=" + pos.ToString("F1", inv) + " lag=" + (wall - pos).ToString("F2", inv)); } catch { sb.Append(" pos=?"); }
                try { sb.Append(" state=" + ps.PlaybackState); } catch { sb.Append(" state=?"); }
                try { sb.Append(" rate=" + ps.PlaybackRate.ToString(inv)); } catch { sb.Append(" rate=?"); }
                try { sb.Append(" buf=" + ps.BufferingProgress.ToString("F2", inv)); } catch { sb.Append(" buf=?"); }
                try { sb.Append(" size=" + ps.NaturalVideoWidth + "x" + ps.NaturalVideoHeight); } catch { sb.Append(" size=?"); }
            }
            Log.Write(sb.ToString());
        }

        // ---------- догон реального времени ----------
        // Пока проигрыватель открывает поток (около 2 с), данные копятся, и дальше картинка идёт
        // с этим отставанием. Ускоряем проигрывание, пока накопленное не кончится: когда буфер пуст,
        // позиция не может расти быстрее реального времени — по этому признаку и останавливаемся.

        const double CatchRate = 2.0;
        static readonly bool StartMuted = Array.IndexOf(Environment.GetCommandLineArgs(), "--audio") < 0;

        void CatchUpTick()
        {
            if (player == null) return;
            try
            {
                MediaPlaybackSession ps = player.PlaybackSession;
                if (ps.PlaybackState != MediaPlaybackState.Playing) { lastPos = -1; return; }
                double pos = ps.Position.TotalSeconds;
                DateTime now = DateTime.Now;
                if (lastPos < 0) { lastPos = pos; lastTick = now; StartCatchUp(ps, pos, now); return; }
                double dt = (now - lastTick).TotalSeconds;
                double speed = dt > 0 ? (pos - lastPos) / dt : 1;
                lastPos = pos; lastTick = now;

                if (catching)
                {
                    slowTicks = speed < 1.25 ? slowTicks + 1 : 0;
                    double elapsed = (now - catchStartTime).TotalSeconds;
                    if (slowTicks >= 2 || elapsed > 15)
                    {
                        ps.PlaybackRate = 1.0;
                        catching = false;
                        idleTicks = 0;
                        double removed = (pos - catchStartPos) - elapsed;
                        Log.Write(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "catch-up: done in {0:F1}s, removed {1:F2}s of delay", elapsed, removed));
                    }
                }
                else if (++idleTicks >= 40)   // раз в ~20 с проверяем, не накопилось ли снова
                {
                    StartCatchUp(ps, pos, now);
                }
            }
            catch (Exception ex) { Log.Write("catch-up failed: " + ex.Message); }
        }

        void StartCatchUp(MediaPlaybackSession ps, double pos, DateTime now)
        {
            ps.PlaybackRate = CatchRate;
            catching = true;
            slowTicks = 0;
            catchStartPos = pos;
            catchStartTime = now;
        }

        // ---------- настройка потока на лету (для подбора минимальной задержки) ----------

        void OnKey(Keys key)
        {
            if (connection == null) return;
            if (key == Keys.D1) Suggest(1920, 1080, 0);
            else if (key == Keys.D7) Suggest(1280, 720, 0);
            else if (key == Keys.D5) Suggest(960, 540, 0);
            else if (key == Keys.B) Suggest(0, 0, 2);
            else if (key == Keys.M) ToggleMute();
            else if (key == Keys.I) ShowStream("сейчас");
        }

        /// <summary>Просит телефон сменить разрешение и/или уменьшить битрейт (divider > 0).</summary>
        void Suggest(int w, int h, int divider)
        {
            MiracastReceiverConnection c = connection;
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    MiracastReceiverVideoStreamSettings v = c.StreamControl.GetVideoStreamSettings();
                    string before = v.Size.Width + "x" + v.Size.Height + " " + (v.Bitrate / 1000) + " кбит/с";
                    if (w > 0)
                    {
                        Windows.Graphics.SizeInt32 size = new Windows.Graphics.SizeInt32();
                        size.Width = w; size.Height = h;
                        v.Size = size;
                    }
                    if (divider > 0) v.Bitrate = Math.Max(500000, v.Bitrate / divider);
                    c.StreamControl.SuggestVideoStreamSettings(v);
                    Log.Write("suggest: было " + before + " -> просим " + v.Size.Width + "x" + v.Size.Height + " " + (v.Bitrate / 1000) + " кбит/с");
                    System.Threading.Thread.Sleep(1500);
                }
                catch (Exception ex) { Log.Write("suggest failed: " + ex.Message); }
                Ui(delegate { ShowStream("после запроса"); });
            });
        }

        void ToggleMute()
        {
            try
            {
                bool m = !connection.StreamControl.MuteAudio;
                connection.StreamControl.MuteAudio = m;
                Log.Write("mute audio = " + m);
                ShowStream("звук " + (m ? "выключен" : "включён"));
            }
            catch (Exception ex) { Log.Write("mute failed: " + ex.Message); }
        }

        void ShowStream(string what)
        {
            if (connection == null) return;
            MiracastReceiverConnection c = connection;
            System.Threading.Tasks.Task.Run(delegate
            {
                string info;
                try
                {
                    MiracastReceiverVideoStreamSettings v = c.StreamControl.GetVideoStreamSettings();
                    info = v.Size.Width + "x" + v.Size.Height + ", " + (v.Bitrate / 1000) + " кбит/с";
                }
                catch (Exception ex) { info = "нет данных (" + ex.Message + ")"; }
                Log.Write("stream (" + what + "): " + info);
                Ui(delegate { Text = "PhoneCast Android — " + info + "   [1=1080p 7=720p 5=540p B=битрейт/2 M=звук]"; });
            });
        }

        void Layout2()
        {
            if (sprite == null) return;
            sprite.Size = new Vector2(ClientSize.Width, ClientSize.Height);
            if (player != null && ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                try { player.SetSurfaceSize(new Windows.Foundation.Size(ClientSize.Width, ClientSize.Height)); } catch { }
            }
        }

        void StopPlayer()
        {
            if (statsTimer != null) statsTimer.Stop();
            if (catchTimer != null) catchTimer.Stop();
            if (sprite != null) sprite.Brush = null;
            if (surface != null) { try { surface.Dispose(); } catch { } surface = null; }
            if (player != null)
            {
                try { player.Source = null; player.Dispose(); } catch { }
                player = null;
            }
        }

        void Stop()
        {
            StopPlayer();
            try { if (connection != null) connection.Disconnect(MiracastReceiverDisconnectReason.AppSpecificError); } catch { }
            try { if (session != null) session.Dispose(); } catch { }
            Log.Write("stopped");
        }
    }
}
