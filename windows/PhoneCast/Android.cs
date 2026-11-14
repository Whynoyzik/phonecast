// Раздел Android: трансляция экрана через scrcpy по Wi‑Fi.
// На телефон ничего не устанавливается; один раз включается «Отладка по Wi‑Fi» и сканируется QR-код.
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
    /// <summary>Поиск установленного scrcpy: скачанное обновление, папка рядом с программой, папка разработки.</summary>
    static class Scrcpy
    {
        public static string Dir;       // папка с scrcpy.exe и adb.exe
        public static Version Version;  // её версия

        public static string DataRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PhoneCast\scrcpy");
            }
        }

        public static bool Locate(string appDir)
        {
            Dir = null;
            Version = null;
            List<string> candidates = new List<string>();
            AddWithChildren(candidates, DataRoot);
            AddWithChildren(candidates, Path.Combine(appDir, @"runtime\scrcpy"));
            AddWithChildren(candidates, Path.GetFullPath(Path.Combine(appDir, @"..\third_party\scrcpy")));
            foreach (string c in candidates)
            {
                if (!File.Exists(Path.Combine(c, "scrcpy.exe")) || !File.Exists(Path.Combine(c, "adb.exe"))) continue;
                Version v = ReadVersion(c);
                if (Dir == null || v > Version) { Dir = c; Version = v; }
            }
            return Dir != null;
        }

        static void AddWithChildren(List<string> list, string root)
        {
            if (!Directory.Exists(root)) return;
            list.Add(root);
            try { list.AddRange(Directory.GetDirectories(root)); } catch { }
        }

        static Version ReadVersion(string dir)
        {
            try
            {
                string marker = Path.Combine(dir, "version.txt");
                string text = File.Exists(marker) ? File.ReadAllText(marker) : Path.GetFileName(dir.TrimEnd('\\'));
                Version v = ParseVersion(text);
                if (v != null) return v;
                v = ParseVersion(Adb.RunProcess(Path.Combine(dir, "scrcpy.exe"), "--version", 5000));
                if (v != null) return v;
            }
            catch { }
            return new Version(0, 0);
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
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            StringBuilder sb = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    lock (sb) sb.AppendLine("(превышено время ожидания)");
                }
                else p.WaitForExit();
            }
            lock (sb) return sb.ToString();
        }

        public static string Run(string args, int timeoutMs)
        {
            return RunProcess(Path.Combine(Scrcpy.Dir, "adb.exe"), args, timeoutMs);
        }

        static readonly Regex ReService = new Regex(@"^(\S+)\s+(_adb-tls-(?:pairing|connect)\._tcp)\.?\s+(\S+:\d+)\s*$", RegexOptions.Multiline);

        /// <summary>Телефоны, которые объявляют себя в сети: ждут сопряжения или готовы к подключению.</summary>
        public static List<MdnsService> Services()
        {
            List<MdnsService> list = new List<MdnsService>();
            foreach (Match m in ReService.Matches(Run("mdns services", 8000).Replace("\r", "")))
            {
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
            AppLog.Write("adb pair " + address + " *** -> " + output);
            return output.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool Connect(string address, out string output)
        {
            output = Run("connect " + address, 15000).Trim();
            AppLog.Write("adb connect " + address + " -> " + output);
            return output.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0
                && output.IndexOf("failed", StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>Серийные номера устройств в состоянии «готово».</summary>
        public static List<string> Devices()
        {
            List<string> list = new List<string>();
            foreach (string line in Run("devices", 8000).Replace("\r", "").Split('\n'))
            {
                string[] parts = line.Split('\t');
                if (parts.Length == 2 && parts[1].Trim() == "device") list.Add(parts[0].Trim());
            }
            return list;
        }

        /// <summary>Подключается ко всем уже сопряжённым телефонам, которые видны в сети, и возвращает готовые устройства.</summary>
        public static List<string> ConnectKnown()
        {
            List<string> devices = Devices();
            if (devices.Count > 0) return devices;
            foreach (MdnsService s in Services())
            {
                if (s.IsPairing) continue;
                string ignored;
                Connect(s.Address, out ignored);
            }
            return Devices();
        }
    }

    partial class MainForm
    {
        const int AndroidSectionHeight = 208;

        Label androidStatus;
        Button btnAndroidConnect, btnAndroidStart, btnAndroidObs, btnScrcpyUpdate;
        Process scrcpyProc;
        StreamWriter scrcpyLog;
        string androidDevice = "";
        string lastScrcpyError = "";

        void BuildAndroidSection(int top)
        {
            Label line = new Label();
            line.BorderStyle = BorderStyle.Fixed3D;
            line.SetBounds(16, top - 2, 408, 2);

            Label title = new Label();
            title.Text = "Android";
            title.Font = new Font("Segoe UI Semibold", 13f);
            title.SetBounds(16, top + 8, 408, 30);

            androidStatus = new Label();
            androidStatus.ForeColor = SystemColors.GrayText;
            androidStatus.SetBounds(17, top + 40, 408, 40);

            btnAndroidConnect = new Button();
            btnAndroidConnect.Text = "Подключить телефон";
            btnAndroidConnect.SetBounds(16, top + 84, 200, 36);
            btnAndroidConnect.Click += delegate { ConnectAndroid(); };

            btnAndroidStart = new Button();
            btnAndroidStart.Text = "Вывод экрана";
            btnAndroidStart.SetBounds(224, top + 84, 200, 36);
            btnAndroidStart.Click += delegate { ToggleAndroid(); };

            btnAndroidObs = new Button();
            btnAndroidObs.Text = "Добавить Android в OBS";
            btnAndroidObs.SetBounds(16, top + 126, 200, 30);
            btnAndroidObs.Click += delegate { AddToObsClicked(btnAndroidObs, true); };

            btnScrcpyUpdate = new Button();
            btnScrcpyUpdate.Text = "Проверить обновление";
            btnScrcpyUpdate.SetBounds(224, top + 126, 200, 30);
            btnScrcpyUpdate.Click += delegate { UpdateScrcpyClicked(); };

            LinkLabel miracast = new LinkLabel();
            miracast.Text = "Без настройки телефона (Miracast, задержка около секунды)";
            miracast.SetBounds(17, top + 166, 408, 22);
            miracast.LinkClicked += delegate { OpenMiracastReceiver(); };

            Controls.AddRange(new Control[] { line, title, androidStatus, btnAndroidConnect, btnAndroidStart, btnAndroidObs, btnScrcpyUpdate, miracast });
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
            androidStatus.Text = text;
            androidStatus.ForeColor = color;
        }

        /// <summary>Состояние, когда трансляция не идёт.</summary>
        void RefreshAndroidIdle()
        {
            if (androidStatus == null) return;
            if (!Scrcpy.Locate(dir))
            {
                SetAndroidStatus("Компонент scrcpy не найден. Нажмите «Скачать scrcpy».", Color.Firebrick);
                btnScrcpyUpdate.Text = UpdateButtonText();
                btnAndroidConnect.Enabled = false;
                btnAndroidStart.Enabled = false;
                return;
            }
            btnAndroidConnect.Enabled = true;
            btnAndroidStart.Enabled = true;
            btnAndroidStart.Text = "Вывод экрана";
            SetAndroidStatus("Первый раз: «Подключить телефон». Дальше — сразу «Вывод экрана».", SystemColors.GrayText, false);
            btnScrcpyUpdate.Text = UpdateButtonText();
        }

        void ConnectAndroid()
        {
            AppLog.Write("кнопка: Подключить телефон");
            if (Scrcpy.Dir == null) return;
            using (ConnectForm f = new ConnectForm())
            {
                if (f.ShowDialog(this) == DialogResult.OK) StartAndroid();
            }
        }

        void ToggleAndroid()
        {
            AppLog.Write("кнопка: " + btnAndroidStart.Text);
            if (scrcpyProc != null) StopAndroid();
            else StartAndroid();
        }

        async void StartAndroid()
        {
            if (Scrcpy.Dir == null || scrcpyProc != null) return;
            btnAndroidStart.Enabled = false;
            SetAndroidStatus("Ищу телефон в сети…", SystemColors.ControlText);
            List<string> devices;
            try { devices = await Task.Run(() => Adb.ConnectKnown()); }
            catch (Exception ex) { devices = new List<string>(); lastScrcpyError = ex.Message; AppLog.Write("поиск телефона: ошибка " + ex); }
            AppLog.Write("найдено устройств Android: " + devices.Count + (devices.Count > 0 ? " (" + string.Join(", ", devices.ToArray()) + ")" : ""));
            btnAndroidStart.Enabled = true;
            if (IsDisposed) return;
            if (devices.Count == 0)
            {
                SetAndroidStatus("Телефон не найден. Проверьте, что на нём включена «Отладка по Wi‑Fi»\nи он в той же сети, или нажмите «Подключить телефон».", Color.DarkOrange);
                return;
            }
            RunScrcpy(devices[0]);
        }

        void RunScrcpy(string serial)
        {
            androidDevice = "";
            lastScrcpyError = "";
            try
            {
                string logPath = Path.Combine(dir, "scrcpy.log");
                scrcpyLog = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                scrcpyLog.AutoFlush = true;
            }
            catch { scrcpyLog = null; }

            // Настройки на минимальную задержку: без буферов видео, 60 к/с, высокий битрейт для локальной сети.
            string args = "--serial=" + serial
                + " --window-title=\"" + AndroidWindowTitle + "\""
                + " --max-fps=60 --video-bit-rate=16M --video-buffer=0 --audio-buffer=40"
                + " --disable-screensaver";
            AppLog.Write("scrcpy " + args);
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Scrcpy.Dir, "scrcpy.exe"), args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.WorkingDirectory = Scrcpy.Dir;
            psi.EnvironmentVariables["ADB"] = Path.Combine(Scrcpy.Dir, "adb.exe");

            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { OnScrcpyLine(p, e.Data); };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { OnScrcpyLine(p, e.Data); };
            p.Exited += delegate { OnScrcpyExited(p); };
            try { p.Start(); }
            catch (Exception ex)
            {
                SetAndroidStatus("Не удалось запустить scrcpy: " + ex.Message, Color.Firebrick);
                return;
            }
            KillOnExitJob.Add(p);
            scrcpyProc = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            btnAndroidStart.Text = "Остановить вывод";
            SetAndroidStatus("Запускаю трансляцию с " + serial + "…", SystemColors.ControlText);
        }

        static readonly Regex ReScrcpyDevice = new Regex(@"INFO: Device: (.+)$");
        static readonly Regex ReScrcpyTexture = new Regex(@"INFO: (?:Initial texture|Texture): (\d+)x(\d+)");

        void OnScrcpyLine(Process p, string line)
        {
            if (line == null) return;
            StreamWriter w = scrcpyLog;
            if (w != null) { try { lock (w) w.WriteLine(line); } catch { } }
            if (stopping || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (scrcpyProc != p) return;
                    Match m;
                    if ((m = ReScrcpyDevice.Match(line)).Success) androidDevice = m.Groups[1].Value.Trim();
                    else if ((m = ReScrcpyTexture.Match(line)).Success)
                    {
                        SetAndroidStatus("Идёт трансляция" + (androidDevice.Length > 0 ? ": " + androidDevice : "")
                            + "\n" + m.Groups[1].Value + "×" + m.Groups[2].Value + " · окно не сворачивайте, OBS перестанет его видеть.", Color.ForestGreen);
                    }
                    else if (line.StartsWith("ERROR:")) { lastScrcpyError = line.Substring(6).Trim(); AppLog.Write("scrcpy: " + line); }
                });
            }
            catch { }
        }

        void OnScrcpyExited(Process p)
        {
            if (stopping || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (scrcpyProc != p) return;
                    AppLog.Write("scrcpy завершился");
                    scrcpyProc = null;
                    CloseScrcpyLog();
                    RefreshAndroidIdle();
                    if (lastScrcpyError.Length > 0)
                        SetAndroidStatus("Трансляция прервалась: " + lastScrcpyError, Color.Firebrick);
                });
            }
            catch { }
        }

        void CloseScrcpyLog()
        {
            StreamWriter w = scrcpyLog;
            scrcpyLog = null;
            if (w != null) { try { lock (w) w.Dispose(); } catch { } }
        }

        void StopAndroid()
        {
            Process p = scrcpyProc;
            scrcpyProc = null;
            if (p != null)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch { }
                p.Dispose();
            }
            CloseScrcpyLog();
            if (stopping)
            {
                // Фоновый процесс adb держит файлы открытыми и мешает обновлению и удалению папки.
                if (Scrcpy.Dir != null)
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
                Version current = Scrcpy.Dir != null ? Scrcpy.Version : new Version(0, 0);
                AppLog.Write("обновление scrcpy: установлена " + current + ", последняя " + latest.Version);
                if (latest.Version <= current)
                {
                    MessageBox.Show(this, "Установлена последняя версия scrcpy: " + current.ToString(3) + ".", "PhoneCast");
                }
                else
                {
                    string question = (Scrcpy.Dir != null ? "Сейчас установлена версия " + current.ToString(3) + ".\n" : "")
                        + "Доступна версия " + latest.Version.ToString(3) + ".\n\n"
                        + "Скачать её с официальной страницы scrcpy на GitHub (" + (latest.Size / 1048576 + 1) + " МБ)?";
                    if (MessageBox.Show(this, question, "Обновление scrcpy", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        btnScrcpyUpdate.Text = "Скачиваю…";
                        await Task.Run(() => ScrcpyUpdater.Install(latest));
                        AppLog.Write("обновление scrcpy: установлена версия " + latest.Version);
                        if (scrcpyProc == null) RefreshAndroidIdle();
                        MessageBox.Show(this, "scrcpy " + latest.Version.ToString(3) + " установлен."
                            + (scrcpyProc != null ? "\nНовая версия начнёт работать со следующей трансляции." : ""), "PhoneCast");
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("обновление scrcpy: ошибка " + ex);
                MessageBox.Show(this, "Не удалось проверить или установить обновление:\n" + ex.Message, "PhoneCast",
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
