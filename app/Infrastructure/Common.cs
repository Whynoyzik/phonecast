// Общие мелочи, которые нужны нескольким частям программы: запуск внешних программ и оформление окон.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PhoneCast
{
    static class Proc
    {
        /// <summary>Запуск без окна, с перехватом вывода в UTF-8 (uxplay, scrcpy, adb).</summary>
        public static ProcessStartInfo Captured(string exe, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            return psi;
        }

        /// <summary>
        /// Выполняет команды cmd с правами администратора (один запрос UAC) и ждёт их до 20 секунд.
        /// Возвращает false при ошибке запуска, таймауте или ненулевом коде выхода; отказ в окне UAC приходит исключением Win32Exception.
        /// </summary>
        public static bool RunElevated(string commands)
        {
            // cmd /c "команда1 & команда2": внешняя пара кавычек нужна из-за кавычек внутри команд.
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + commands + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                if (p == null) return false;
                bool exited = p.WaitForExit(20000);
                return exited && p.ExitCode == 0;
            }
        }
    }

    static class Net
    {
        // Виртуальные адаптеры VPN и виртуальных машин часто выдают себя за Ethernet и даже имеют шлюз
        // (так Radmin VPN подсунул странице замера адрес 26.x, недоступный телефону). Отсеиваем их по описанию.
        static readonly string[] VirtualWords = {
            "vpn", "virtual", "tunnel", "tun", "kakadu", "tap-", "tap ", "wintun", "wireguard", "radmin", "hamachi", "zerotier",
            "tailscale", "openvpn", "sing-tun", "hyper-v", "vmware", "virtualbox", "npcap", "loopback", "bluetooth"
        };

        static bool IsVirtual(System.Net.NetworkInformation.NetworkInterface n)
        {
            string d = (n.Description + " " + n.Name).ToLowerInvariant();
            foreach (string w in VirtualWords) if (d.Contains(w)) return true;
            return false;
        }

        static bool IsPrivate(System.Net.IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }

        /// <summary>
        /// IPv4‑адреса компьютера в домашней сети: Wi‑Fi и Ethernet со шлюзом, без VPN и виртуальных адаптеров.
        /// Частные адреса (192.168.x, 10.x, 172.16–31.x) идут первыми, Wi‑Fi раньше Ethernet при равенстве.
        /// </summary>
        public static List<string> HomeAddresses()
        {
            List<string> list = Collect(true);
            // Если адрес висит только на виртуальном адаптере (внешний коммутатор Hyper-V: «vEthernet»),
            // лучше отдать его, чем ничего.
            return list.Count > 0 ? list : Collect(false);
        }

        static List<string> Collect(bool skipVirtual)
        {
            List<KeyValuePair<int, string>> found = new List<KeyValuePair<int, string>>();
            try
            {
                foreach (System.Net.NetworkInformation.NetworkInterface n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    bool wifi = n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211;
                    if (!wifi && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Ethernet) continue;
                    if (skipVirtual && IsVirtual(n)) continue;
                    System.Net.NetworkInformation.IPInterfaceProperties ip = n.GetIPProperties();
                    if (ip.GatewayAddresses.Count == 0) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation a in ip.UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        int rank = (IsPrivate(a.Address) ? 0 : 2) + (wifi ? 0 : 1);
                        found.Add(new KeyValuePair<int, string>(rank, a.Address.ToString()));
                    }
                }
            }
            catch { }
            List<string> list = new List<string>();
            for (int rank = 0; rank <= 3; rank++)
                foreach (KeyValuePair<int, string> f in found) if (f.Key == rank && !list.Contains(f.Value)) list.Add(f.Value);
            return list;
        }

#if TEST_BUILD
        /// <summary>
        /// Адрес, по которому до компьютера дотянется телефон. Если адрес телефона известен (Android по Wi‑Fi),
        /// берём адрес компьютера из той же подсети /24; иначе — первый из HomeAddresses.
        /// </summary>
        public static string HomeAddress(string phoneAddress)
        {
            List<string> list = HomeAddresses();
            if (!string.IsNullOrEmpty(phoneAddress))
            {
                int dot = phoneAddress.LastIndexOf('.');
                if (dot > 0)
                {
                    string prefix = phoneAddress.Substring(0, dot + 1);
                    foreach (string a in list) if (a.StartsWith(prefix)) return a;
                }
            }
            return list.Count > 0 ? list[0] : null;
        }
#endif
    }

    /// <summary>
    /// Тёмная тема программы: единая палитра и раскраска окон. Все цвета собраны здесь,
    /// чтобы оформление можно было поменять в одном месте.
    /// </summary>
    static class Theme
    {
        public static readonly Color Background = Color.FromArgb(9, 9, 9);
        public static readonly Color Surface = Color.FromArgb(17, 17, 17);
        public static readonly Color Field = Color.FromArgb(28, 28, 28);
        public static readonly Color FieldHover = Color.FromArgb(50, 50, 50);
        public static readonly Color ButtonHover = Color.FromArgb(34, 34, 34);
        public static readonly Color ButtonPress = Color.FromArgb(48, 48, 48);
        public static readonly Color Accent = Color.FromArgb(233, 233, 233);
        public static readonly Color AccentHover = Color.White;
        public static readonly Color AccentPress = Color.FromArgb(202, 202, 202);
        public static readonly Color AccentSoft = Color.FromArgb(35, 233, 233, 233);
        public static readonly Color Text = Color.FromArgb(237, 237, 237);
        public static readonly Color TextMuted = Color.FromArgb(171, 171, 171);
        public static readonly Color Success = Color.FromArgb(244, 244, 244);
        public static readonly Color Error = Color.FromArgb(250, 250, 250);
        public static readonly Color Warning = Color.FromArgb(221, 221, 221);
        public static readonly Color Border = Color.FromArgb(71, 71, 71);

        // Метка главной кнопки окна: переживает повторную раскраску в Apply.
        const string PrimaryTag = "theme:primary";

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>Тёмный фон и светлый текст окна. Вызывать до создания контролов, чтобы цвета наследовались.</summary>
        public static void Window(Form f)
        {
            WindowChrome.Apply(f);f.BackColor = Background;
            f.ForeColor = Text;
            f.AutoScroll = true;
            f.Load += delegate
            {
                Rectangle workArea = Screen.FromControl(f.Owner ?? f).WorkingArea;
                if (f.Width <= workArea.Width && f.Height <= workArea.Height) return;
                int width = f.Width + (f.Height > workArea.Height ? SystemInformation.VerticalScrollBarWidth : 0);
                f.Size = new Size(Math.Min(width, workArea.Width), Math.Min(f.Height, workArea.Height));
                f.Location = new Point(
                    Math.Clamp(f.Left, workArea.Left, workArea.Right - f.Width),
                    Math.Clamp(f.Top, workArea.Top, workArea.Bottom - f.Height));
            };
            f.HandleCreated += delegate { DarkTitle(f); };
            if (f.IsHandleCreated) DarkTitle(f);
        }

        /// <summary>Тёмный заголовок окна в Windows 10/11; на старых системах молча остаётся системный.</summary>
        static void DarkTitle(Form f)
        {
            try
            {
                int on = 1;
                // 20 — DWMWA_USE_IMMERSIVE_DARK_MODE в Windows 11 и свежих сборках Windows 10,
                // 19 — тот же параметр в Windows 10 1809–1909.
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref on, sizeof(int));
            }
            catch { }
        }

        /// <summary>Обычная кнопка: тёмная поверхность с тонкой рамкой.</summary>
        internal static bool IsPrimary(Button b)=>Equals(b.Tag,PrimaryTag);
        internal static int ComboHeight(ComboBox c)=>Math.Max(24*c.DeviceDpi/96,c.Font.Height+8*c.DeviceDpi/96);
        public static void Button(Button b)
        {
            b.Tag = null;
            StyleButton(b, false);
        }

        /// <summary>Главная кнопка окна: заливка акцентным цветом.</summary>
        public static void Primary(Button b)
        {
            b.Tag = PrimaryTag;
            StyleButton(b, true);
        }

        /// <summary>Ссылка: акцентный цвет, при наведении — светлее.</summary>
        public static void Link(LinkLabel l)
        {
            l.LinkColor = Accent;
            l.ActiveLinkColor = AccentHover;
            l.VisitedLinkColor = Accent;
            l.DisabledLinkColor = TextMuted;
            l.BackColor = Color.Transparent;
            l.ForeColor = Text;
        }

        /// <summary>Второстепенная подпись: приглушённый цвет.</summary>
        public static void Muted(Label l)
        {
            l.ForeColor = TextMuted;
            l.BackColor = Color.Transparent;
        }

        /// <summary>Поле ввода и списки: тёмная заливка, светлый текст, раскрытый список тоже тёмный.</summary>
        public static void Combo(ComboBox c)
        {
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Field;
            c.ForeColor = Text;
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.ItemHeight = ComboHeight(c);
            c.DrawItem -= DrawComboItem;
            c.DrawItem += DrawComboItem;
        }

        /// <summary>Контекстное меню (значок программы в трее) в тёмных цветах.</summary>
        public static void Menu(ContextMenuStrip m)
        {
            m.BackColor = Surface;
            m.ForeColor = Text;
            m.ShowImageMargin = false;
            m.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
            foreach (ToolStripItem item in m.Items) item.ForeColor = Text;
        }

        /// <summary>Красит окно и все вложенные контролы. Явно заданные цвета темы сохраняются.</summary>
        public static void Apply(Form f)
        {
            WindowChrome.Apply(f);f.BackColor = Background;
            f.ForeColor = Text;
            ApplyChildren(f);
        }

        static void ApplyChildren(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                Style(c);
                ApplyChildren(c);
            }
        }

        static void Style(Control c)
        {
            Button button = c as Button;
            if (button != null) { StyleButton(button, Equals(button.Tag, PrimaryTag)); return; }
            LinkLabel link = c as LinkLabel;
            if (link != null) { Link(link); return; }
            Label label = c as Label;
            if (label != null)
            {
                label.BackColor = Color.Transparent;
                // Системные серый и чёрный заменяем цветами темы, остальные (успех, ошибка и т. п.) не трогаем.
                if (label.ForeColor == SystemColors.GrayText) label.ForeColor = TextMuted;
                else if (label.ForeColor == SystemColors.ControlText || label.ForeColor == Color.Black) label.ForeColor = Text;
                return;
            }
            GroupBox group = c as GroupBox;
            if (group != null) { group.BackColor = Surface; group.ForeColor = Text; return; }
            ComboBox combo = c as ComboBox;
            if (combo != null) { Combo(combo); return; }
            NumericUpDown number = c as NumericUpDown;
            if (number != null) { number.BackColor = Field; number.ForeColor = Text; return; }
            TextBox text = c as TextBox;
            if (text != null)
            {
                text.BackColor = Field;
                text.ForeColor = Text;
                if (!(text.Parent is NumericUpDown)) text.BorderStyle = BorderStyle.FixedSingle;
                return;
            }
            CheckBox check = c as CheckBox;
            if (check != null)
            {
                // Стандартный флажок: системный знак «галочка» остаётся хорошо видимым на тёмном фоне,
                // а плоский режим рисовал белую клетку почти без отметки.
                check.FlatStyle = FlatStyle.Standard;
                check.BackColor = Color.Transparent;
                check.ForeColor = Text;
                return;
            }
            PictureBox picture = c as PictureBox;
            if (picture != null) picture.BackColor = Surface;
        }

        static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderSize = 1;
            if (primary)
            {
                b.BackColor = Accent;
                b.ForeColor = Background;
                b.FlatAppearance.BorderColor = Accent;
                b.FlatAppearance.MouseOverBackColor = AccentHover;
                b.FlatAppearance.MouseDownBackColor = AccentPress;
            }
            else
            {
                b.BackColor = Surface;
                b.ForeColor = Text;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = ButtonHover;
                b.FlatAppearance.MouseDownBackColor = ButtonPress;
            }
            b.Cursor = Cursors.Hand;
        }

        static void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            ComboBox combo = (ComboBox)sender;
            // Закрытое поле списка тоже приходит в DrawItem, но с флагом ComboBoxEdit:
            // его нельзя красить как выбранный пункт, иначе весь список всегда выглядит подсвеченным.
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool selected = !edit && (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush back = new SolidBrush(selected ? Color.White : Background))
                e.Graphics.FillRectangle(back, e.Bounds);
            if (e.Index < 0 || e.Index >= combo.Items.Count) return;
            Font font = e.Font != null ? e.Font : combo.Font;
            Rectangle bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 4), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, Convert.ToString(combo.Items[e.Index]), font, bounds,
                !combo.Enabled ? TextMuted : selected ? Background : Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (!edit) e.DrawFocusRectangle();
        }
    }

    /// <summary>GroupBox с тёмным фоном и тонкой рамкой: системная рамка на тёмном фоне выглядит светлой полосой.</summary>
    class ThemedGroupBox : GroupBox
    {
        public ThemedGroupBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using(var bg=new SolidBrush(BackColor))g.FillRectangle(bg,ClientRectangle);
            int top = Font.Height / 2;
            using (Pen border = new Pen(Theme.Border))
                g.DrawRectangle(border, 0, top, Width - 1, Height - top - 1);
            if (string.IsNullOrEmpty(Text)) return;
            // Заголовок рисуем на фоне, разрывая верхнюю линию рамки.
            Size caption = TextRenderer.MeasureText(Text, Font);
            using (SolidBrush back = new SolidBrush(BackColor))
                g.FillRectangle(back, 6, 0, caption.Width + 4, Font.Height + 2);
            TextRenderer.DrawText(g, Text, Font, new Point(8, 0), ForeColor, TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Цвета выпадающих меню: стандартная светлая подсветка на тёмном фоне выглядит чужой.</summary>
    class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
        public override Color MenuItemSelected { get { return Theme.FieldHover; } }
        public override Color MenuItemBorder { get { return Theme.Border; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    static class Ui
    {
        /// <summary>Единый вид вспомогательных окон: заголовок, шрифт, фиксированный размер, по центру родителя.</summary>
        public static void Dialog(Form f, string title)
        {
            f.Text = title;
            f.Font = new Font("Segoe UI", 9.5f);
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.StartPosition = FormStartPosition.CenterParent;
            Theme.Window(f);
        }
    }
}
