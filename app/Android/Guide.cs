// Окна выбора подключения Android, USB-отладки и сопряжения по Wi‑Fi.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
    sealed class AndroidTransportForm : Form
    {
        public AndroidTransport Transport { get; private set; }

        public AndroidTransportForm()
        {
            Ui.Dialog(this, "Подключить Android");
            ClientSize = new Size(420, 116);
            AutoScaleDimensions = new SizeF(96F, 96F);

            Label prompt = new Label { Text = "Как подключить телефон?" };
            prompt.SetBounds(18, 19, 384, 24);

            Button usb = new ThemedButton { Text = "USB-кабель" };
            usb.SetBounds(18, 56, 184, 38);
            usb.Click += delegate { Transport = AndroidTransport.Usb; DialogResult = DialogResult.OK; };

            Button wifi = new ThemedButton { Text = "Wi‑Fi" };
            wifi.SetBounds(218, 56, 184, 38);
            wifi.Click += delegate { Transport = AndroidTransport.Wifi; DialogResult = DialogResult.OK; };

            Controls.AddRange(new Control[] { prompt, usb, wifi });
            Theme.Apply(this);
        }
    }

    // Keep connection identifiers in memory. Show only a short distinguishing suffix.
    sealed class AndroidPicker : Form
    {
        readonly ThemedComboBox phones = new ThemedComboBox();
        AndroidPicker(List<string> devices, AndroidTransport transport)
        {
            Ui.Dialog(this, "Android · Выбор телефона");
            ClientSize = new Size(480, 226);
            string via = transport == AndroidTransport.Usb ? "USB" : "Wi-Fi";
            Label title = new Label { Text = "Выберите телефон", Font = new Font("Segoe UI Semibold", 16) };
            title.SetBounds(22, 16, 436, 40);
            Label hint = new Label { Text = "Для трансляции по " + via + " доступны следующие устройства.", ForeColor = Theme.TextMuted };
            hint.SetBounds(22, 59, 436, 42);
            phones.SetBounds(22, 104, 436, 34);
            phones.Font = new Font("Segoe UI", 11);
            foreach (string value in devices)
            {
                string key = value.Split(new[] { "._adb-tls-" }, StringSplitOptions.None)[0];
                int colon = key.LastIndexOf(':');
                if (colon > 0) key = key.Substring(0, colon);
                string suffix = key.Length > 4 ? key.Substring(key.Length - 4) : key;
                phones.Items.Add($"Android {phones.Items.Count + 1}   ·   {via}   ·   …{suffix}");
            }
            phones.SelectedIndex = 0;
            var cancel = new ThemedButton { Text = "Отмена", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(22, 163, 209, 42);
            var ok = new ThemedButton { Text = "Начать показ", DialogResult = DialogResult.OK };
            ok.SetBounds(249, 163, 209, 42);
            Theme.Primary(ok);
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[]{ title, hint, phones, cancel, ok });
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96, 96);
        }

        internal static string SelectPhone(Form owner,List<string> devices,AndroidTransport transport)
        {
            if (devices.Count == 0) return null;
            using var picker = new AndroidPicker(devices, transport);
            return picker.ShowDialog(owner) == DialogResult.OK && picker.phones.SelectedIndex >= 0
                ? devices[picker.phones.SelectedIndex] : null;
        }
    }

    sealed class UsbConnectForm : Form
    {
        public const string AuthorizationHint = "Подтвердите «Разрешить отладку по USB?» на разблокированном телефоне.";
        public const string CableHint = "Телефон не найден по USB. Проверьте кабель с передачей данных, USB-отладку и драйвер ADB.";
        public const string MultipleHint = "Выберите Android для трансляции из списка доступных устройств.";

        readonly Label state = new Label();
        readonly Timer timer = new Timer();
        bool busy, closed;
        public string Serial { get; private set; }

        public UsbConnectForm()
        {
            Ui.Dialog(this, "Подключить Android по USB");
            ClientSize = new Size(548, 328);
            AutoScaleDimensions = new SizeF(96F, 96F);
            var title = new Label {Text="Подключение по USB", Font=new Font("Segoe UI Semibold",16)};
            title.SetBounds(22, 14, 504, 38);
            var steps = new Label
            {
                Text = "1.  Разблокируйте телефон и подключите кабель с передачей данных.\n\n"
                    + "2.  В параметрах разработчика включите «Отладку по USB».\n\n"
                    + "3.  На телефоне подтвердите «Разрешить отладку по USB?»."
            };
            steps.SetBounds(22, 64, 504, 126);
            state.SetBounds(22, 193, 504, 61);
            state.ForeColor = Theme.TextMuted;
            state.Text = "Ищу телефон по USB…";
            Button cancel = new ThemedButton { Text = "Отмена", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(382, 268, 144, 40);
            CancelButton = cancel;
            Controls.AddRange(new Control[] { title, steps, state, cancel });
            Theme.Apply(this);

            timer.Interval = 1200;
            timer.Tick += delegate { Poll(); };
            Shown += delegate { timer.Start(); Poll(); };
            FormClosed += delegate { closed = true; timer.Stop(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { closed = true; timer.Dispose(); }
            base.Dispose(disposing);
        }

        async void Poll()
        {
            if (busy || closed) return;
            busy = true;
            try
            {
                bool unauthorized = false;
                List<string> devices = await Task.Run(() => Adb.ReadDevices(AndroidTransport.Usb, out unauthorized));
                if (closed) return;
                if (devices.Count == 1 && !unauthorized)
                {
                    Serial = devices[0];
                    timer.Stop();
                    DialogResult = DialogResult.OK;
                }
                else if (devices.Count > 0)
                {
                    timer.Stop();
                    state.Text = MultipleHint;
                    Serial = AndroidPicker.SelectPhone(this, devices, AndroidTransport.Usb);
                    if (!closed) DialogResult = Serial == null ? DialogResult.Cancel : DialogResult.OK;
                }
                else state.Text = unauthorized ? AuthorizationHint : CableHint;
            }
            catch (Exception ex)
            {
                if (closed) return;
                AppLog.Write("поиск Android по USB: ошибка " + AppLog.ErrorCode(ex));
                state.Text = "Не удалось проверить подключённые USB-устройства. Проверьте драйвер ADB.";
            }
            finally { busy = false; }
        }
    }

    class ConnectForm : Form
    {
        // Телефон, отсканировав код, объявляет в сети службу сопряжения с этим именем;
        // по имени мы находим его адрес, а пароль из кода подтверждает сопряжение.
        readonly string pairName = "PhoneCast-" + RandomText(6);
        readonly string pairPassword = RandomText(10);

        Label state;
        Timer timer;
        bool busy, done, paired;

        // Автоматическое сопряжение: не больше трёх попыток на один адрес службы, с паузой 2 → 4 → 8 с.
        // Пока телефон не сменил адрес (не перезапустил «Отладку по Wi‑Fi»), повторы прекращаются.
        const int PairMaxAttempts = 3;
        string pairAttemptAddress = "";
        int pairFailures;
        bool pairGaveUp;
        long pairRetryAt;   // время (Environment.TickCount64), раньше которого новую попытку не делаем

        /// <summary>Серийный номер телефона, который только что связали (для запуска вывода именно с него).</summary>
        public string Serial;
        string seenPairingAddress = "";
        string pairedHost = "";

        public ConnectForm()
        {
            Ui.Dialog(this, "Подключить Android по Wi‑Fi");
            ClientSize = new Size(860, 560);

            StepsPanel steps = new StepsPanel();
            steps.SetBounds(0, 0, 520, 560);

            Label qrTitle = new Label();
            qrTitle.Text = "Сопряжение по QR-коду";
            qrTitle.Font = new Font("Segoe UI Semibold", 14f);
            qrTitle.ForeColor = Theme.Text;
            qrTitle.SetBounds(536, 16, 310, 35);

            PictureBox qr = new PictureBox();
            qr.SizeMode = PictureBoxSizeMode.Zoom;
            qr.SetBounds(546, 54, 290, 290);
            qr.Visible = false;

            Panel qrGate = new Panel();
            qrGate.SetBounds(536, 54, 310, 290);
            Label scannerHint = new Label
            {
                Text = "Используйте сканер в разделе «Отладка по Wi-Fi» на телефоне. Обычная камера не выполнит сопряжение.",
                ForeColor = Theme.TextMuted
            };
            scannerHint.SetBounds(0, 0, 310, 92);
            CheckBox confirmed = new CheckBox
            {
                Text = "Я открыл сканер в настройках отладки по Wi-Fi",
                AutoSize = false
            };
            confirmed.SetBounds(0, 103, 310, 54);
            Button showQr = new ThemedButton { Text = "Показать QR-код", Enabled = false };
            showQr.SetBounds(0, 169, 310, 44);
            Theme.Primary(showQr);
            confirmed.CheckedChanged += delegate { showQr.Enabled = confirmed.Checked; };
            showQr.Click += delegate
            {
                if (!confirmed.Checked || qr.Image != null) return;
                qr.Image = Qr.Render("WIFI:T:ADB;S:" + pairName + ";P:" + pairPassword + ";;", 8);
                qrTitle.Text = "Отсканируйте QR-код";
                qrGate.Visible = false;
                qr.Visible = true;
                SetState("Жду сопряжения…", Theme.TextMuted);
                AppLog.Write("QR Android показан после подтверждения инструкции");
                timer.Start();
            };
            qrGate.Controls.AddRange(new Control[] { scannerHint, confirmed, showQr });

            state = new Label();
            state.SetBounds(536, 354, 310, 84);
            state.ForeColor = Theme.TextMuted;

            LinkLabel manual = new LinkLabel();
            manual.Text = "Ввести код вручную";
            manual.SetBounds(536, 446, 310, 22);
            manual.LinkClicked += delegate { ManualPair(); };

            Label once = new Label();
            once.ForeColor = Theme.TextMuted;
            once.Text = "При следующем подключении нажмите «Запустить трансляцию».";
            once.SetBounds(536, 476, 310, 40);

            Button close = new ThemedButton();
            close.Text = "Закрыть";
            close.SetBounds(706, 516, 140, 36);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;

            Controls.AddRange(new Control[] { steps, qrTitle, qr, qrGate, state, manual, once, close });
            Theme.Apply(this);

            timer = new Timer();
            timer.Interval = 1200;
            timer.Tick += delegate { Poll(); };
            Shown += delegate { AppLog.Write("окно подключения Android открыто"); };
            FormClosed += delegate
            {
                timer.Stop();
                qr.Image?.Dispose();
            };
            AutoScaleDimensions = new SizeF(96F, 96F);
        }

        static string RandomText(int length)
        {
            const string alphabet = "abcdefghijkmnpqrstuvwxyz23456789";
            byte[] bytes = new byte[length];
            using (System.Security.Cryptography.RandomNumberGenerator rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            char[] chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
            return new string(chars);
        }

        void SetState(string text, Color color)
        {
            if (IsDisposed) return;
            state.Text = text;
            state.ForeColor = color;
        }

        /// <summary>Раз в секунду смотрим, не появился ли в сети телефон, отсканировавший наш код.</summary>
        async void Poll()
        {
            if (busy || done) return;
            busy = true;
            try
            {
                if (paired)
                {
                    // Сопряжение уже было: ждём только появления телефона среди устройств.
                    string host = pairedHost;
                    string found = await Task.Run(() => Adb.FindByHost(host));
                    if (IsDisposed || done) return;
                    if (found != null)
                    {
                        Serial = found;
                        AppLog.Write("телефон появился в сети после ожидания");
                        done = true;
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    return;
                }
                List<MdnsService> services = await Task.Run(() => Adb.Services());
                if (IsDisposed || done) return;
                MdnsService mine = null;
                foreach (MdnsService s in services)
                {
                    if (!s.IsPairing) continue;
                    // Адрес для ручного ввода берём только от нашей службы: рядом могут ждать сопряжения другие телефоны.
                    if (s.Name == pairName) { mine = s; seenPairingAddress = s.Address; }
                }
                if (mine != null)
                {
                    if (mine.Address != pairAttemptAddress)
                    {
                        // Телефон сменил адрес службы — это новый сеанс сопряжения, считаем попытки заново.
                        pairAttemptAddress = mine.Address;
                        pairFailures = 0;
                        pairGaveUp = false;
                        pairRetryAt = 0;
                    }
                    if (pairFailures >= PairMaxAttempts)
                    {
                        if (!pairGaveUp)
                        {
                            pairGaveUp = true;
                            SetState("Связать автоматически не получилось. Нажмите «Ввести код вручную» "
                                + "и введите код из раздела «Отладка по Wi‑Fi» на телефоне.", Theme.Warning);
                        }
                        return;
                    }
                    if (Environment.TickCount64 < pairRetryAt) return;   // пауза после неудачной попытки
                    AppLog.Write("телефон отсканировал код");
                    if (!await PairAndConnect(mine.Address, pairPassword))
                    {
                        pairFailures++;
                        // 2 с, 4 с, 8 с: не заваливаем телефон и adb одинаковыми командами подряд.
                        int delay = 2000 << Math.Min(pairFailures - 1, 2);
                        pairRetryAt = Environment.TickCount64 + Math.Min(delay, 8000);
                        AppLog.Write("сопряжение не удалось, попытка " + pairFailures + " из " + PairMaxAttempts
                            + ", следующая через " + Math.Min(delay, 8000) / 1000 + " с");
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("подключение Android: ошибка поиска " + AppLog.ErrorCode(ex));
                SetState("Ошибка поиска телефона: " + ex.Message, Theme.Error);
            }
            finally { busy = false; }
        }

        async Task<bool> PairAndConnect(string address, string code)
        {
            SetState("Телефон найден, связываю…", Theme.Text);
            string output = "";
            bool pairedNow = await Task.Run(() => Adb.Pair(address, code, out output));
            if (IsDisposed) return false;
            if (!pairedNow)
            {
                SetState("Не удалось связать телефон:\n" + output, Theme.Error);
                return false;
            }
            SetState("Связано. Подключаюсь…", Theme.Text);
            string host = address.Substring(0, address.LastIndexOf(':'));
            bool connected = false;
            // После сопряжения телефон объявляет службу подключения — обычно в течение пары секунд.
            for (int attempt = 0; attempt < 30 && !connected && !IsDisposed; attempt++)
            {
                string found = await Task.Run(() => Adb.FindByHost(host));
                if (found != null) { Serial = found; connected = true; }
                if (!connected)
                {
                    if (attempt == 5) SetState("Связано. Жду, когда телефон появится в сети — это может занять до полминуты…", Theme.Text);
                    await Task.Delay(1000);
                }
            }
            if (IsDisposed) return true;
            if (connected)
            {
                done = true;
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                // Не сдаёмся: телефон уже связан, и как только он появится в сети, окно закроется само.
                paired = true;
                pairedHost = host;
                timer.Start();
                SetState("Телефон связан, но пока не виден в сети. Окно закроется само, как только он появится.\nЕсли этого не происходит — выключите и включите «Отладку по Wi‑Fi» на телефоне.", Theme.Warning);
            }
            return true;
        }

        async void ManualPair()
        {
            using (CodeForm f = new CodeForm(seenPairingAddress))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                while (busy && !IsDisposed) await Task.Delay(100);
                if (IsDisposed || done) return;
                busy = true;
                try { await PairAndConnect(f.Address, f.Code); }
                catch (Exception ex)
                {
                    AppLog.Write("подключение Android: ошибка ручного сопряжения " + AppLog.ErrorCode(ex));
                    SetState("Не удалось связать телефон: " + ex.Message, Theme.Error);
                }
                finally { busy = false; }
            }
        }
    }

    /// <summary>Запасной способ: шестизначный код из пункта «Подключить устройство с помощью кода».</summary>
    class CodeForm : Form
    {
        TextBox code, address;

        public string Code { get { return code.Text.Trim(); } }
        public string Address { get { return address.Text.Trim(); } }

        public CodeForm(string knownAddress)
        {
            Ui.Dialog(this, "Android · Подключение по коду");
            ClientSize = new Size(490, 314);

            var title = new Label { Text = "Подключение по коду", Font = new Font("Segoe UI Semibold", 16) };
            title.SetBounds(22, 14, 446, 38);Controls.Add(title);
            Label hint = new Label();
            hint.Text = "На телефоне: «Отладка по Wi‑Fi» → «Подключить устройство с помощью кода подключения». "
                + "Телефон покажет код из 6 цифр и адрес вида 192.168.1.67:37123.";
            hint.SetBounds(22, 59, 446, 65);

            Label l1 = new Label();
            l1.Text = "Код (6 цифр)";
            l1.SetBounds(22, 137, 160, 25);
            code = new TextBox();
            code.Font = new Font("Segoe UI",11);code.SetBounds(181, 133, 287, 28);
            code.MaxLength = 6;

            Label l2 = new Label();
            l2.Text = "IP‑адрес и порт";
            l2.SetBounds(22, 176, 160, 25);
            address = new TextBox();
            address.Font = new Font("Segoe UI",11);address.SetBounds(181, 172, 287, 28);
            address.Text = knownAddress;

            Label found = new Label();
            found.ForeColor = Theme.TextMuted;
            found.Text = knownAddress.Length > 0 ? "Адрес найден автоматически — проверьте, что он совпадает с телефоном." : "";
            found.SetBounds(22, 208, 446, 39);

            Button ok = new ThemedButton();
            ok.Text = "Подключить";
            ok.SetBounds(254, 254, 214, 40);
            Theme.Primary(ok);
            ok.Click += delegate
            {
                int split = Address.LastIndexOf(':');
                if (Code.Length != 6 || Array.Exists(Code.ToCharArray(), c => c < '0' || c > '9') ||
                    split <= 0 || !System.Net.IPAddress.TryParse(Address.Substring(0,split), out _) ||
                    !ushort.TryParse(Address.Substring(split+1), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out ushort port) || port == 0)
                {
                    NoticeDialog.Show(this, "Введите 6 цифр кода и адрес с портом, как на экране телефона.", Text);
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            Button cancel = new ThemedButton();
            cancel.Text = "Отмена";
            cancel.SetBounds(22, 254, 214, 40);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;

            Controls.AddRange(new Control[] { hint, l1, code, l2, address, found, ok, cancel });
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96F, 96F);
        }
    }

    // Keep instructions visible next to the code, including at a high system scale.
    class StepsPanel : Panel
    {
        public StepsPanel() { DoubleBuffered = true; BackColor = Theme.Background; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            using var title = new Font("Segoe UI Semibold", 21f, GraphicsUnit.Pixel);
            using var heading = new Font("Segoe UI Semibold", 17f, GraphicsUnit.Pixel);
            using var body = new Font("Segoe UI", 15f, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Theme.Text);
            using var secondary = new SolidBrush(Color.FromArgb(209,209,209));
            using var edge = new Pen(Theme.Border);
            using var center = new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center };
            g.DrawString("Настройка Android по Wi-Fi", title, ink, 19, 16);
            void Step(int index, string caption, string instructions)
            {
                int y = 60 + (index-1)*164;
                var r = new Rectangle(18,y,490,150);
                using var card = GlassDrawing.Rounded(r,16);
                using var fill = new LinearGradientBrush(r,Color.FromArgb(37,37,37),Color.FromArgb(18,18,18),60f);
                g.FillPath(fill,card);
                g.DrawPath(edge,card);
                var badge = new RectangleF(36,y+17,30,30);
                g.FillEllipse(Brushes.White,badge);
                g.DrawString(index.ToString(),heading,Brushes.Black,badge,center);
                g.DrawString(caption,heading,ink,76,y+20);
                g.DrawString(instructions,body,secondary,new RectangleF(36,y+56,453,86));
            }
            Step(1,"Включите режим разработчика",
                "В настройках откройте «О телефоне». На Samsung выберите «Сведения о телефоне» → «Сведения о ПО». Семь раз нажмите «Номер сборки».");
            Step(2,"Включите отладку по Wi-Fi",
                "Подключите телефон и компьютер к одной сети Wi-Fi. В разделе «Для разработчиков» включите «Отладку по Wi-Fi» или «Беспроводную отладку».");
            Step(3,"Откройте сканер на телефоне",
                "Нажмите на строку «Отладка по Wi-Fi» и выберите «Подключить устройство с помощью QR-кода». Справа отметьте, что сканер открыт, и нажмите «Показать QR-код».");
        }
    }
}
