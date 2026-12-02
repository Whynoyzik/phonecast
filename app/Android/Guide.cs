// Окно «Подключить телефон»: пошаговая подсказка со схемами экранов и QR-код для сопряжения по Wi‑Fi.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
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
            Ui.Dialog(this, "Подключить телефон Android");
            ClientSize = new Size(860, 560);

            StepsPanel steps = new StepsPanel();
            steps.SetBounds(0, 0, 520, 560);

            Label qrTitle = new Label();
            qrTitle.Text = "Шаг 3: наведите камеру на код";
            qrTitle.Font = new Font("Segoe UI Semibold", 11f);
            qrTitle.ForeColor = Theme.Text;
            qrTitle.SetBounds(536, 20, 310, 26);

            PictureBox qr = new PictureBox();
            qr.SizeMode = PictureBoxSizeMode.Zoom;
            qr.SetBounds(546, 54, 290, 290);
            qr.Image = Qr.Render("WIFI:T:ADB;S:" + pairName + ";P:" + pairPassword + ";;", 8);

            state = new Label();
            state.SetBounds(536, 354, 310, 84);
            state.ForeColor = Theme.TextMuted;
            state.Text = "Жду, когда телефон отсканирует код…";

            LinkLabel manual = new LinkLabel();
            manual.Text = "Код не сканируется? Ввести цифры вручную";
            manual.SetBounds(536, 446, 310, 22);
            manual.LinkClicked += delegate { ManualPair(); };

            Label once = new Label();
            once.ForeColor = Theme.TextMuted;
            once.Text = "Всё это делается один раз. Дальше достаточно нажать «Вывод экрана».";
            once.SetBounds(536, 476, 310, 40);

            Button close = new ThemedButton();
            close.Text = "Закрыть";
            close.SetBounds(736, 518, 110, 30);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;

            Controls.AddRange(new Control[] { steps, qrTitle, qr, state, manual, once, close });
            Theme.Apply(this);

            timer = new Timer();
            timer.Interval = 1200;
            timer.Tick += delegate { Poll(); };
            Shown += delegate { AppLog.Write("окно подключения Android открыто"); timer.Start(); };
            FormClosed += delegate { timer.Stop(); };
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
                            SetState("Связать автоматически не получилось. Нажмите «Код не сканируется? Ввести цифры вручную» "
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
            Ui.Dialog(this, "Подключение по коду");
            ClientSize = new Size(420, 236);

            Label hint = new Label();
            hint.Text = "На телефоне: «Отладка по Wi‑Fi» → «Подключить устройство с помощью кода подключения». "
                + "Телефон покажет код из 6 цифр и адрес вида 192.168.1.67:37123.";
            hint.SetBounds(16, 12, 388, 62);

            Label l1 = new Label();
            l1.Text = "Код (6 цифр)";
            l1.SetBounds(16, 84, 150, 22);
            code = new TextBox();
            code.SetBounds(170, 81, 234, 26);
            code.MaxLength = 6;

            Label l2 = new Label();
            l2.Text = "IP‑адрес и порт";
            l2.SetBounds(16, 120, 150, 22);
            address = new TextBox();
            address.SetBounds(170, 117, 234, 26);
            address.Text = knownAddress;

            Label found = new Label();
            found.ForeColor = Theme.TextMuted;
            found.Text = knownAddress.Length > 0 ? "Адрес найден автоматически — проверьте, что он совпадает с телефоном." : "";
            found.SetBounds(16, 150, 388, 36);

            Button ok = new ThemedButton();
            ok.Text = "Подключить";
            ok.SetBounds(184, 194, 110, 30);
            Theme.Primary(ok);
            ok.Click += delegate
            {
                if (Code.Length != 6 || Address.IndexOf(':') < 0)
                {
                    NoticeDialog.Show(this, "Введите 6 цифр кода и адрес с портом, как на экране телефона.", Text);
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            Button cancel = new ThemedButton();
            cancel.Text = "Отмена";
            cancel.SetBounds(300, 194, 104, 30);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;

            Controls.AddRange(new Control[] { hint, l1, code, l2, address, found, ok, cancel });
            Theme.Apply(this);
            AutoScaleDimensions = new SizeF(96F, 96F);
        }
    }

    /// <summary>Три шага со схематичными экранами телефона. Это схемы, а не снимки: названия пунктов у производителей немного отличаются.</summary>
    class StepsPanel : Panel
    {
        /// <summary>
        /// Шрифт в пиксельных единицах: вся схема нарисована в координатах при 96 точках на дюйм,
        /// а масштаб экрана добавляет ScaleTransform в OnPaint. В пунктах шрифт масштабировался бы дважды.
        /// </summary>
        static Font Px(string family, float pixels, FontStyle style)
        {
            return new Font(family, pixels, style, GraphicsUnit.Pixel);
        }

        public StepsPanel()
        {
            DoubleBuffered = true;
            BackColor = Theme.Background;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float k = g.DpiX / 96f;
            g.ScaleTransform(k, k);

            // Тонкая линия отделяет схемы от правой части с QR-кодом.
            using (Pen divider = new Pen(Theme.Border))
                g.DrawLine(divider, ClientSize.Width / k - 1, 16, ClientSize.Width / k - 1, ClientSize.Height / k - 16);

            using (SolidBrush text = new SolidBrush(Theme.Text))
            using (Font title = Px("Segoe UI Semibold", 16f, FontStyle.Regular))
                g.DrawString("Как подключить телефон", title, text, 20, 16);

            DrawStep(g, 0, "1", "Включите режим разработчика",
                "Настройки → «О телефоне» (на Samsung — «Сведения о телефоне»). Найдите «Номер сборки» и нажмите его семь раз подряд.",
                "О телефоне", new[] { "Имя устройства", "Версия Android", "Номер сборки", "Версия ядра" }, 2, false, "нажать 7 раз");
            DrawStep(g, 1, "2", "Включите отладку по Wi‑Fi",
                "Настройки → «Параметры разработчика». Включите «Отладка по Wi‑Fi» (или «Беспроводная отладка»). Телефон должен быть в той же сети Wi‑Fi, что и компьютер.",
                "Параметры разработчика", new[] { "Отладка по USB", "Отладка по Wi‑Fi", "Отчёт об ошибке", "Не выключать экран" }, 1, true, "включить");
            DrawStep(g, 2, "3", "Отсканируйте код",
                "Нажмите на саму строку «Отладка по Wi‑Fi», затем «Подключить устройство с помощью QR‑кода» и наведите камеру на код справа.",
                "Отладка по Wi‑Fi", new[] { "Имя устройства", "IP‑адрес и порт", "Подключить по QR‑коду", "Подключить по коду" }, 2, false, "нажать");
        }

        static void DrawStep(Graphics g, int index, string number, string title, string text,
            string screenTitle, string[] rows, int highlight, bool toggle, string action)
        {
            float top = 56 + index * 166;
            // схема экрана телефона
            RectangleF phone = new RectangleF(20, top, 168, 150);
            using (GraphicsPath path = Rounded(phone, 12))
            using (SolidBrush fill = new SolidBrush(Theme.Surface))
            using (Pen border = new Pen(Theme.Border, 2f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            using (Font small = Px("Segoe UI", 10f, FontStyle.Regular))
            using (Font smallBold = Px("Segoe UI Semibold", 10f, FontStyle.Regular))
            using (SolidBrush mark = new SolidBrush(Theme.AccentSoft))
            using (Pen markPen = new Pen(Theme.Accent, 1.5f))
            using (SolidBrush blue = new SolidBrush(Theme.Accent))
            using (SolidBrush textBrush = new SolidBrush(Theme.Text))
            {
                g.DrawString("‹ " + screenTitle, smallBold, textBrush, phone.X + 8, phone.Y + 8);
                for (int i = 0; i < rows.Length; i++)
                {
                    RectangleF row = new RectangleF(phone.X + 6, phone.Y + 30 + i * 28, phone.Width - 12, 25);
                    if (i == highlight)
                    {
                        using (GraphicsPath rp = Rounded(row, 5))
                        {
                            g.FillPath(mark, rp);
                            g.DrawPath(markPen, rp);
                        }
                    }
                    g.DrawString(rows[i], small, textBrush, new RectangleF(row.X + 5, row.Y + 5, row.Width - (toggle && i == highlight ? 34 : 8), 16));
                    if (toggle && i == highlight)
                    {
                        RectangleF sw = new RectangleF(row.Right - 28, row.Y + 7, 22, 11);
                        using (GraphicsPath sp = Rounded(sw, 5.5f)) g.FillPath(blue, sp);
                        using (SolidBrush knob = new SolidBrush(Theme.Background))
                            g.FillEllipse(knob, sw.Right - 10, sw.Y + 1.5f, 8, 8);
                    }
                }
            }

            // номер и текст шага
            using (SolidBrush marker = new SolidBrush(Theme.Accent))
            using (SolidBrush markerText = new SolidBrush(Theme.Background))
            using (Font num = Px("Segoe UI Semibold", 15f, FontStyle.Regular))
            using (Font head = Px("Segoe UI Semibold", 14f, FontStyle.Regular))
            using (Font body = Px("Segoe UI", 13f, FontStyle.Regular))
            using (Font act = Px("Segoe UI Semibold", 11f, FontStyle.Regular))
            using (SolidBrush gray = new SolidBrush(Theme.TextMuted))
            using (SolidBrush textBrush = new SolidBrush(Theme.Text))
            {
                g.FillRectangle(marker, 204, top + 2, 26, 26);
                using StringFormat center = new StringFormat();
                center.Alignment = StringAlignment.Center;
                center.LineAlignment = StringAlignment.Center;
                g.DrawString(number, num, markerText, new RectangleF(204, top + 2, 26, 26), center);
                g.DrawString(title, head, textBrush, 238, top + 4);
                g.DrawString(text, body, gray, new RectangleF(204, top + 36, 300, 92));
                g.DrawString("На схеме: " + action + " выделенную строку", act, marker, 204, top + 130);
            }
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
