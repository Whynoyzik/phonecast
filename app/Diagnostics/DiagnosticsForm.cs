#if IOS_USB_DEV
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhoneCast
{
    // Only the rendered rows are exported. No process arguments, log tails, local
    // paths, names, network addresses, pairing records or device IDs are included.
    sealed class DiagnosticsForm : Form
    {
        readonly Label components, connection, network, video, state;
        readonly Button run, export;
        bool busy, tested;

        internal sealed class Card : Panel
        {
            public Card() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Theme.Background; }
            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                using(var bg=new SolidBrush(Theme.Background))g.FillRectangle(bg,ClientRectangle);
                if (Width < 3 || Height < 3) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = GlassDrawing.Rounded(new Rectangle(0,0,Width-1,Height-1), DeviceDpi*16/96);
                using var fill = new LinearGradientBrush(ClientRectangle, Color.FromArgb(32,32,32), Color.FromArgb(19,19,19), 75f);
                using var rim = new Pen(Color.FromArgb(60,60,60));
                g.FillPath(fill,path); g.DrawPath(rim,path);
            }
        }

        public DiagnosticsForm()
        {
            Ui.Dialog(this, "Диагностика");
            WindowChrome.Apply(this);
            DoubleBuffered = true;
            ClientSize = new Size(620, 616);
            Label TextAt(Control parent, string text, int x, int y, int w, int h, float size, bool title = false)
            {
                var label = new Label { Text=text, ForeColor=title ? Color.White : Color.FromArgb(207,207,207),
                    Font=new Font(title ? "Segoe UI Semibold" : "Segoe UI",size), BackColor=Color.Transparent,
                    UseMnemonic=false, TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
                label.SetBounds(x,y,w,h);parent.Controls.Add(label);return label;
            }
            Label Section(string name, int y, int height)
            {
                var panel = new Card();
                panel.SetBounds(20,y,580,height);
                Controls.Add(panel);
                TextAt(panel,name,17,7,544,28,12,true);
                return TextAt(panel,"Ожидание проверки",17,35,544,height-43,10);
            }
            Button Action(string label, int x, int width)
            {
                var b = new ThemedButton { Text=label, Font=new Font("Segoe UI Semibold",10.5f) };
                b.SetBounds(x,552,width,42);Controls.Add(b);return b;
            }
            TextAt(this,"Диагностика",18,10,570,42,19,true);
            TextAt(this,"Проверка на компьютере без запуска трансляции и ADB.",20,53,580,26,10.5f);
            components=Section("Компоненты PhoneCast",90,83);
            connection=Section("Устройства Apple и драйверы Windows",183,130);
            network=Section("Локальная сеть",323,81);
            video=Section("Декодирование H.264",414,90);
            video.Text="Нажмите «Проверить», чтобы декодировать встроенный ролик.";
            state=TextAt(this,"Отчёт не содержит журналов и идентификаторов устройств.",20,508,580,37,10);
            run=Action("Проверить",20,180);Theme.Primary(run);
            export=Action("Экспорт отчёта",210,210);
            Button close=Action("Закрыть",430,170); close.DialogResult=DialogResult.Cancel;
            CancelButton=close;
            run.Click+=async delegate{await RefreshAsync(true);};
            export.Click+=delegate{Export();};
            Shown+=async delegate{await RefreshAsync(false);};
            AutoScaleDimensions = new SizeF(96,96);
        }

        static string Components()
        {
            string root=AppContext.BaseDirectory;
            string Found(bool present)=>present?"есть":"нет";
            bool android=Scrcpy.Dir!=null && File.Exists(Path.Combine(Scrcpy.Dir,"scrcpy.exe")) && File.Exists(Path.Combine(Scrcpy.Dir,"adb.exe"));
            return "Android · scrcpy и ADB — "+Found(android)+"     AirPlay · UxPlay — "+
                Found(File.Exists(MainForm.ResolveUxplayPath(root)))+"\r\nПриёмник iPhone USB — "+
                (UsbSession.Available ? "есть" : "в разработке");
        }

        static string Device()
        {
            // Read only the filtered Windows driver state. Omit the pairing
            // status appended by the presence helper for one matching device.
            string text=IosUsbPresence.Read();
            if(text.StartsWith("Apple USB · ",StringComparison.Ordinal) ||
                text.StartsWith("Состояние устройства Apple",StringComparison.Ordinal))
            {
                int end=text.LastIndexOf("\r\n",StringComparison.Ordinal);
                if(end>=0)text=text.Substring(0,end);
            }
            return text;
        }

        static string Network()
        {
            int count=Net.HomeAddresses().Count;
            return count==0?"Локальная сеть не найдена. Проверьте Wi-Fi или Ethernet.":
                "Локальная сеть доступна. Связь с телефоном по сети не проверялась.";
        }

        async Task RefreshAsync(bool full)
        {
            if(busy)return;
            busy=true;
            run.Enabled=export.Enabled=false;
            state.Text="Проверка компонентов и системы…";
            string Read(Func<string> get)
            {
                try{return get();}catch(Exception){return "Не удалось получить сведения.";}
            }
            try
            {
                var rows=await Task.Run(()=>(Read(Components),Read(Device),Read(Network)));
                if(IsDisposed||Disposing)return;
                components.Text=rows.Item1;connection.Text=rows.Item2;network.Text=rows.Item3;
                if(full)
                {
                    if(System.Reflection.Assembly.GetEntryAssembly()!=typeof(DiagnosticsForm).Assembly)
                    {
                        video.Text="Откройте диагностику в приложении PhoneCast для проверки декодера.";
                        state.Text="Проверка видео доступна в самостоятельной сборке.";
                        return;
                    }
                    tested=true;
                    state.Text="Проверяем 12 тестовых кадров. Это может занять до 30 секунд.";
                    video.Text="Проверка декодера…";
                    string result=await Task.Run(IosUsbOffline.CheckAsync);
                    if(IsDisposed||Disposing)return;
                    video.Text=result.Contains("GPU, D3D11",StringComparison.Ordinal)?
                        "Декодировано 12 из 12 кадров на GPU (D3D11).":
                        "Декодировано 12 из 12 кадров на CPU в резервном режиме.";
                    video.Text+=" Задержка телефона не измерялась.";
                    run.Text="Повторить";
                }
                state.Text="Отчёт не содержит журналов и идентификаторов устройств.";
            }
            catch(Exception)
            {
                if(IsDisposed||Disposing)return;
                video.Text="Тест не пройден. Проверьте комплектность сборки и видеодрайвер.";
                state.Text="Результаты можно сохранить для диагностики.";
            }
            finally
            {
                busy=false;
                if(!IsDisposed&&!Disposing)run.Enabled=export.Enabled=true;
            }
        }

        internal string Report()
        {
            return string.Join(Environment.NewLine,AppInfo.Title+" · Диагностика",
                DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"),
                "Windows "+Environment.OSVersion.Version+" · "+(Environment.Is64BitOperatingSystem?"64 бита":"32 бита"),
                "", "Компоненты",components.Text,"","Устройства Apple и драйверы",connection.Text,
                "","Локальная сеть",network.Text,"","Декодирование H.264",
                tested?video.Text:"Проверка не запускалась.",
                "", "USB-захват и ADB не запускались.");
        }

        void Export()
        {
            if(busy)return;
            using var dialog = new SaveFileDialog { Title="Сохранить отчёт",Filter="Текстовый документ (*.txt)|*.txt",
                DefaultExt="txt",FileName="PhoneCast-diagnostics-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt" };
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try
            {
                File.WriteAllText(dialog.FileName,Report(),new UTF8Encoding(true));
                state.Text="Отчёт сохранён.";
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                state.Text="Не удалось сохранить отчёт. Выберите другую папку.";
            }
        }
    }
}
#endif
