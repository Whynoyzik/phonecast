using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PhoneCast
{
    // One modal drawer for Android, AirPlay and iPhone USB. A draft belongs to this
    // window until the user confirms it. No preference is committed on a tab switch.
    sealed class OptionsForm : Form
    {
        static readonly Color Canvas = Color.FromArgb(11,11,11), Surface = Color.FromArgb(26,26,26),
            Edge = Color.FromArgb(63,63,63), Ink = Color.FromArgb(246,246,246), Muted = Color.FromArgb(194,194,194);
        readonly List<Action> appliers = new();
        readonly List<Func<bool>> edits = new();
        readonly Dictionary<string, CheckBox> checks = new();
        readonly List<Page> pages = new();
        readonly Timer animation = new() { Interval = 15 };
        readonly Label title, subtitle;
        readonly ThemedButton close, save, cancel;
        readonly Panel separator = new() { BackColor=Edge };
        bool discard, committed;
        int selected = -1;
        int U(int n) => (int)Math.Round(n * DeviceDpi / 96.0);

        sealed class Page : Panel
        {
            internal readonly ThemedButton Tab = new();
            internal readonly List<Func<int,int,int>> Rows = new();
            public Page(){
                AutoScroll = true; BackColor=Surface; DoubleBuffered=true;
            }
        }

        public OptionsForm(string device)
        {
            Text = "Настройки · " + device;
            Font = new Font("Segoe UI", 10.5f);
            BackColor = Canvas; ForeColor = Ink;
            DoubleBuffered = true; ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            title = new Label { Text="Настройки", Font=new Font("Segoe UI Semibold",19f), TextAlign=ContentAlignment.MiddleLeft };
            subtitle = new Label { Text=device, ForeColor=Muted, TextAlign=ContentAlignment.MiddleLeft };
            close = new ThemedButton { Text="×", AccessibleName="Закрыть настройки", Font=new Font("Segoe UI",16f) };
            Theme.Button(close); close.Click += delegate { Close(); };
            save = new ThemedButton { Text="Сохранить", Font=new Font("Segoe UI Semibold",10.5f) };
            Theme.Primary(save); save.Click += delegate { Commit(); };
            cancel = new ThemedButton { Text="Отмена" };
            Theme.Button(cancel); cancel.Click += delegate { discard=true; DialogResult=DialogResult.Cancel; };
            Controls.AddRange(new Control[]{title,subtitle,close,separator,save,cancel});
            AcceptButton = save;
        }

        void Commit()
        {
            if(committed)return;
            foreach(var apply in appliers)apply();
            Settings.Save();
            committed = true;
            DialogResult = DialogResult.OK;
        }

        protected override bool ProcessDialogKey(Keys key)
        {
            if(key==Keys.Escape && !(ActiveControl is ComboBox c && c.DroppedDown)){
                Close();return true;
            }
            return base.ProcessDialogKey(key);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(!committed && !discard && e.CloseReason == CloseReason.UserClosing && edits.Exists(changed=>changed())){
                var answer=NoticeDialog.Show(this, "Сохранить изменения перед закрытием настроек?",
                    "Несохранённые изменения", MessageBoxButtons.YesNoCancel);
                if(answer==DialogResult.Yes)Commit();
                else if(answer==DialogResult.No)discard=true;
                else { e.Cancel=true; DialogResult=DialogResult.None; }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)animation.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Edge);
            e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }

        public void AddHeader(string caption)
        {
            var p = new Page { Visible=false, AccessibleName=caption };
            int index=pages.Count;
            p.Tab.Text=caption;
            p.Tab.Font=new Font("Segoe UI Semibold",10f);
            p.Tab.Click += delegate { SwitchTo(index); };
            Theme.Button(p.Tab);
            pages.Add(p);
            Controls.Add(p.Tab); Controls.Add(p);
        }

        void SwitchTo(int index)
        {
            if(selected==index)return;
            if(selected>=0){
                pages[selected].Visible=false;
                Theme.Button(pages[selected].Tab);
                pages[selected].Tab.Invalidate();
            }
            selected=index;
            var p=pages[index];
            Theme.Primary(p.Tab);p.Tab.Invalidate();
            p.Visible=true;p.Invalidate(true);
        }

        Label Caption(string text) => new Label {
            Text=text, ForeColor=Ink, BackColor=Surface, UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft
        };

        // Rows are measured after the actual owner's DPI and client bounds are known.
        void Field(string text,Control input, int preferred=0)
        {
            var p=pages[^1];
            var label=Caption(text);
            input.AccessibleName=text;
            p.Controls.Add(label);p.Controls.Add(input);
            p.Rows.Add((y,w)=>{
                int split=U(156), gap=U(8), x=U(16), h=Math.Max(U(38),input.Height);
                bool stacked=w< U(372);
                int start=stacked?0:split;
                label.SetBounds(x,y,stacked?w:split-gap,stacked?U(24):h);
                if(stacked)y+=U(26);
                int width=preferred>0?Math.Min(w-start,U(preferred)):w-start;
                input.SetBounds(x+w-width,y+(h-input.Height)/2,width,input.Height);
                return y+h+U(7);
            });
        }

        public ComboBox AddCombo(string label,string key,string[] names,string[] values)
        {
            var combo=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Font=Font };
            combo.Items.AddRange(names);
            int initial=Array.IndexOf(values,Settings.Get(key));
            if(initial<0)initial=Math.Max(0,Array.IndexOf(values,Settings.Default(key)));
            combo.SelectedIndex=initial;
            Field(label,combo);
            edits.Add(()=>combo.SelectedIndex!=initial);
            appliers.Add(()=>Settings.Set(key,values[combo.SelectedIndex]));
            return combo;
        }

        public void Locked(string label,string value)
        {
            var field=Caption(value);
            field.ForeColor=Muted;
            field.TextAlign=ContentAlignment.MiddleRight;
            field.Height=U(30);
            field.AccessibleDescription="Параметр недоступен для изменения";
            Field(label,field);
        }

        NumericUpDown Number(decimal min,decimal max,decimal step,decimal value,int precision=0)
        {
            return new NumericUpDown {
                Minimum=min,Maximum=max,Increment=step,DecimalPlaces=precision,
                Value=Math.Clamp(value,min,max),Font=Font,BorderStyle=BorderStyle.FixedSingle,
                TextAlign=HorizontalAlignment.Center,BackColor=Theme.Field,ForeColor=Ink
            };
        }
        public NumericUpDown AddNumber(string label,string key,int min,int max,int step)
        {
            var input=Number(min,max,step,Settings.Int(key));
            var initial=input.Value;
            Field(label,input,116);
            edits.Add(()=>input.Value!=initial);
            appliers.Add(()=>Settings.Set(key,((int)input.Value).ToString(CultureInfo.InvariantCulture)));
            return input;
        }

        public void AddAndroidBitrate()
        {
            int manual=Settings.AndroidManualBitrate();
            int initial=manual>0?manual:int.Parse(Settings.AndroidPresetBitrate(),CultureInfo.InvariantCulture)*1000;
            const int min=Settings.AndroidMinBitrateKbps,max=Settings.AndroidMaxBitrateKbps;
            var input=Number(min/1000m,max/1000m,1,initial/1000m,3);
            var slider=new RateSlider(min,max,initial) { AccessibleName="Битрейт видео, Мбит/с" };
            var p=pages[^1];
            var caption=Caption("Битрейт, Мбит/с");
            input.AccessibleName=caption.Text;
            p.Controls.AddRange(new Control[]{caption,slider,input});
            p.Rows.Add((y,w)=>{
                int x=U(16),height=Math.Max(U(36),input.Height);
                caption.SetBounds(x,y,w-U(120),height);
                input.SetBounds(x+w-U(116),y+(height-input.Height)/2,U(116),input.Height);
                slider.SetBounds(x,y+height,w,U(26));
                return y+height+U(33);
            });
            slider.Changed+=v=>input.Value=v/1000m;
            input.ValueChanged+=delegate{slider.Value=(int)(input.Value*1000);};
            edits.Add(()=>initial!=(int)(input.Value*1000));
            appliers.Add(()=>{
                int value=(int)(input.Value*1000);
                if(value==initial)return;
                string rate=(value/1000).ToString(CultureInfo.InvariantCulture);
                bool preset=value%1000==0 && Array.IndexOf(Settings.AndroidBitratePresets,rate)>=0;
                if(preset)Settings.Set("android.bitrate",rate);
                Settings.Set("android.bitrate.custom",preset?"0":value.ToString(CultureInfo.InvariantCulture));
            });
        }

        public CheckBox AddCheck(string text,string key)
        {
            bool initial=Settings.On(key);
            var c=new Switch { Text=text,AccessibleName=text,Checked=initial,BackColor=Surface,ForeColor=Ink };
            var p=pages[^1];
            p.Controls.Add(c);
            p.Rows.Add((y,w)=>{
                int lines=TextRenderer.MeasureText(text,c.Font,new Size(Math.Max(1,w-U(58)),0),
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                int height=Math.Max(U(44),lines+U(16));
                c.SetBounds(U(16),y,w,height);return y+height;
            });
            checks[key]=c;
            edits.Add(()=>initial!=c.Checked);
            appliers.Add(()=>Settings.Set(key,c.Checked?"1":"0"));
            return c;
        }

        public void AddNote(string text,int height)
        {
            var p=pages[^1];
            var note=Caption(text);
            note.ForeColor=Muted;note.Font=new Font("Segoe UI",10f);
            p.Controls.Add(note);
            p.Rows.Add((y,w)=>{
                int measured=TextRenderer.MeasureText(text,note.Font,new Size(Math.Max(1,w-U(3)),0),
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                note.SetBounds(U(16),y+U(3),w,measured+U(7));
                return y+measured+U(16);
            });
        }

        public void Depend(string master,params string[] dependents)
        {
            void UpdateChecks(){foreach(var key in dependents)checks[key].Enabled=checks[master].Checked;}
            checks[master].CheckedChanged+=delegate{UpdateChecks();};
            UpdateChecks();
        }

        public void Finish()
        {
            for(int i=0;i<pages.Count;i++){
                pages[i].Tab.TabIndex=i;
                pages[i].TabIndex=i+pages.Count;
            }
            save.TabIndex=pages.Count*2; cancel.TabIndex=save.TabIndex+1;close.TabIndex=save.TabIndex+2;
            SwitchTo(0);
        }

        protected override void OnLoad(EventArgs e)
        {
            var host=Owner?.RectangleToScreen(Owner.ClientRectangle) ?? Screen.FromControl(this).WorkingArea;
            int width=Math.Min(U(498),host.Width);
            Bounds=new Rectangle(host.Right-width,host.Top,width,host.Height);
            int margin=U(20), available=width-2*margin;
            title.SetBounds(margin,U(12),available-U(50),U(38));
            subtitle.SetBounds(margin,U(50),available-U(50),U(26));
            close.SetBounds(width-margin-U(36),U(20),U(36),U(36));
            int gap=U(6), tabWidth=available+gap;
            int y=U(92);
            for(int i=0;i<pages.Count;i++){
                var p=pages[i];
                p.Tab.SetBounds(margin+i*tabWidth/pages.Count,y,
                    (i+1)*tabWidth/pages.Count-i*tabWidth/pages.Count-gap,U(38));
                p.SetBounds(margin,U(144),available,Math.Max(U(80),Height-U(224)));
                p.SuspendLayout();
                int top=U(10), fieldWidth=available-U(32);
                foreach(var row in p.Rows)top=row(top,fieldWidth);
                if(top+U(8)>p.Height){
                    top=U(10);
                    foreach(var row in p.Rows)top=row(top,fieldWidth-SystemInformation.VerticalScrollBarWidth);
                }
                p.AutoScrollMinSize=new Size(0,top+U(8));
                p.ResumeLayout(true);
            }
            separator.SetBounds(margin,Height-U(67),available,1);
            int column=(available-U(12))/2;
            save.SetBounds(margin,Height-U(54),column,U(38));
            cancel.SetBounds(width-margin-column,Height-U(54),column,U(38));
            ActiveControl=pages[0].Tab;
            base.OnLoad(e);
            if(SystemInformation.IsMenuAnimationEnabled && Owner!=null){
                int finalLeft=Left;
                long start=Environment.TickCount64;
                void Slide(){
                    double progress=Math.Clamp((Environment.TickCount64-start)/165.0,0,1);
                    int offset=(int)Math.Round(Width*Math.Pow(1-progress,3));
                    if(offset==0){ animation.Stop();Left=finalLeft;Region=null;return; }
                    Region=new Region(new Rectangle(0,0,Width-offset,Height));
                    Left=finalLeft+offset;
                }
                Slide(); animation.Tick+=delegate{Slide();}; animation.Start();
            }
        }

        void AddAction(string label,Action action)
        {
            var p=pages[^1];
            var button=new ThemedButton { Text=label, AccessibleName=label, Font=Font };
            button.Click+=delegate{action();};
            p.Controls.Add(button);
            p.Rows.Add((y,w)=>{
                button.SetBounds(U(16),y+U(6),w,U(40));
                return y+U(54);
            });
        }

        public void AddAudioOutput()
        {
            Locked("Аудиовыход", "Выбирается в Windows");
            AddNote("Запустите трансляцию со звуком. В микшере Windows выберите устройство вывода и громкость для работающего приёмника.", 56);
            AddAction("Открыть микшер Windows",()=>{
                try {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "ms-settings:apps-volume"){UseShellExecute=true});
                } catch(Exception ex) when(ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) {
                    NoticeDialog.Show(this,"Откройте «Параметры» → «Система» → «Звук» → «Микшер громкости».","Звук Windows");
                }
            });
        }

#if IOS_USB_DEV
        // Keep the editor's draft private until this drawer is saved.
        public void AddShortcuts()
        {
            const string key="iosusb.keys";
            string initial=Settings.Get(key),draft=initial;
            AddAction("Горячие клавиши",()=>{
                string restored=Settings.Get(key);
                try {
                    Settings.Set(key,draft);
                    ShortcutDialog.Edit(this);
                    draft=Settings.Get(key);
                } finally { Settings.Set(key,restored); }
            });
            edits.Add(()=>draft!=initial);
            appliers.Add(()=>Settings.Set(key,draft));
        }
#endif

        sealed class Switch : CheckBox
        {
            int U(int n)=>DeviceDpi*n/96;
            public Switch(){
                Cursor=Cursors.Hand;
                SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|
                    ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw|ControlStyles.Opaque,true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g=e.Graphics;
                using(var bg=new SolidBrush(BackColor))g.FillRectangle(bg,ClientRectangle);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                int width=U(38), height=U(22), inset=U(4);
                int y=(Height-height)/2;
                var r=new Rectangle(Width-width-2,y,width,height);
                using var shape=GlassDrawing.Rounded(r,height/2);
                using var fill=new SolidBrush(!Enabled?Color.FromArgb(49,49,49):Checked?Ink:Color.FromArgb(68,68,68));
                using var outline=new Pen(Focused&&ShowFocusCues?Ink:Checked&&Enabled?Ink:Color.FromArgb(106,106,106));
                g.FillPath(fill,shape);g.DrawPath(outline,shape);
                using var thumb=new SolidBrush(Enabled?Checked?Canvas:Ink:Color.Gray);
                g.FillEllipse(thumb,Checked?r.Right-height+inset:r.Left+inset,r.Top+inset,height-2*inset,height-2*inset);
                var rect=new Rectangle(0,0,Math.Max(1,Width-U(58)),Height);
                TextRenderer.DrawText(g,Text,Font,rect,Enabled?Ink:Muted,TextFormatFlags.VerticalCenter|
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,rect,Ink,BackColor);
            }
        }

        sealed class RateSlider : Control
        {
            readonly int min,max;
            int value;
            int Radius=>Math.Max(5,DeviceDpi*7/96);
            internal event Action<int> Changed;
            internal RateSlider(int lower,int upper,int initial)
            {
                min=lower;max=upper;
                TabStop=true;
                AccessibleRole=AccessibleRole.Slider;
                Cursor=Cursors.Hand;
                SetStyle(ControlStyles.Selectable|ControlStyles.OptimizedDoubleBuffer|
                    ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
                Value=initial;
            }
            internal int Value {
                get=>value;
                set {
                    int next=Math.Clamp(value,min,max);
                    if(next==this.value)return;
                    this.value=next;
                    AccessibleDescription=(next/1000m).ToString("0.###",CultureInfo.CurrentCulture)+" Мбит/с";
                    Invalidate();
                }
            }
            void Pick(int next){
                Value=next;
                Changed?.Invoke(Value);
            }
            void PickX(int x){
                int left=Radius+2;
                double ratio=Math.Clamp((x-left)/(double)Math.Max(Width-left*2,1),0,1);
                Pick((int)Math.Round((min+ratio*(max-min))/500)*500);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                base.OnMouseDown(e);
                if(e.Button==MouseButtons.Left){Focus();Capture=true;PickX(e.X);}
            }
            protected override void OnMouseMove(MouseEventArgs e){
                base.OnMouseMove(e);
                if(Capture&&e.Button==MouseButtons.Left)PickX(e.X);
            }
            protected override void OnMouseUp(MouseEventArgs e){
                Capture=false;base.OnMouseUp(e);
            }
            protected override bool IsInputKey(Keys k)=>k is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End||base.IsInputKey(k);
            protected override void OnKeyDown(KeyEventArgs e){
                base.OnKeyDown(e);
                switch(e.KeyCode){
                    case Keys.Left:case Keys.Down:Pick(value-500);break;
                    case Keys.Right:case Keys.Up:Pick(value+500);break;
                    case Keys.Home:Pick(min);break;
                    case Keys.End:Pick(max);break;
                    default:return;
                }
                e.Handled=true;
            }
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                int r=Radius,first=r+2,last=Math.Max(first,Width-first),y=Height/2;
                int x=first+(int)Math.Round((value-min)*(last-first)/(double)(max-min));
                using var track=new Pen(Color.FromArgb(79,79,79),Math.Max(3,DeviceDpi*4/96));
                g.DrawLine(track,first,y,last,y);
                track.Color=Ink;
                g.DrawLine(track,first,y,x,y);
                g.FillEllipse(Brushes.White,x-r,y-r,2*r,2*r);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,Ink,Surface);
            }
        }
    }

    static class SettingsDialogs
    {
        public static bool ShowIphone(IWin32Window owner)
        {
            using var f=new OptionsForm("iPhone  ·  Wi-Fi  ·  AirPlay");
            f.AddHeader("Видео");
            var quality=f.AddCombo("Качество видео","iphone.mode",
                new[]{"HEVC · родное разрешение","H.264 · до 1080p"},new[]{"0","1"});
#if TEST_BUILD
            var decoder=f.AddCombo("Декодер HEVC","iphone.hevc.decoder",
                new[]{"Авто","Direct3D 12","Direct3D 11","Процессор"},new[]{"auto","d3d12","d3d11","software"});
            void ChangeCodec()=>decoder.Enabled=quality.SelectedIndex==0;
            quality.SelectedIndexChanged+=delegate{ChangeCodec();};
            ChangeCodec();
            f.AddNote("Ручной выбор декодера доступен только для HEVC.",30);
#endif
            f.AddCombo("Частота кадров","iphone.fps",
                new[]{"30 кадров/с","60 кадров/с","90 кадров/с","120 кадров/с"},new[]{"30","60","90","120"});
            f.Locked("Битрейт","Задаёт iPhone");
            f.AddNote("AirPlay запрашивает выбранную частоту. Фактическая частота и битрейт зависят от iPhone.",54);
            f.AddHeader("Звук");
            f.AddCheck("Передавать звук телефона","iphone.audio");
            f.Locked("Синхронизация","Автоматически в AirPlay");
            f.AddAudioOutput();
            f.AddHeader("Окно");
            f.AddCheck("Открывать видео на весь экран","iphone.fullscreen");
            f.Finish();
            return f.ShowDialog(owner)==DialogResult.OK;
        }

        public static bool ShowAndroid(IWin32Window owner)
        {
            using var f=new OptionsForm(Settings.On("android.transport")?"Android  ·  USB":"Android  ·  Wi-Fi");
            f.AddHeader("Видео");
            f.AddCombo("Разрешение","android.size",
                new[]{"Родное разрешение","До 1920 пикселей","До 1280 пикселей"},new[]{"0","1920","1280"});
            f.AddCombo("Частота кадров","android.fps",
                new[]{"30 кадров/с","60 кадров/с","90 кадров/с","120 кадров/с"},new[]{"30","60","90","120"});
            f.AddAndroidBitrate();
            f.AddCombo("Кодек","android.codec",new[]{"H.264","H.265","AV1"},new[]{"h264","h265","av1"});
#if TEST_BUILD
            f.AddCombo("Декодер на ПК","android.hwdec",
                new[]{"Авто","Direct3D 11 (D3D11VA)","Процессор"},new[]{"1","d3d11va","0"});
#else
            f.AddCombo("Декодер на ПК","android.hwdec",new[]{"Авто","Процессор"},new[]{"1","0"});
#endif
            f.AddNote("Если видео не запускается, выберите H.264, 60 кадров/с и автоматический выбор декодера.",52);
            f.AddHeader("Звук");
            var audio=f.AddCheck("Передавать звук телефона","android.audio");
            f.AddCheck("Оставить звук и на телефоне (Android 13 и новее)","android.audiodup");
            f.Depend("android.audio","android.audiodup");
            var buffer=f.AddCombo("Буфер звука","android.audiobuf",new[]{"40 мс","80 мс"},new[]{"40","80"});
            buffer.Enabled=audio.Checked;
            audio.CheckedChanged+=delegate{buffer.Enabled=audio.Checked;};
            f.AddNote("Включите передачу звука для настройки буфера. При прерываниях попробуйте 80 мс.",52);
            f.AddAudioOutput();
            f.AddHeader("Телефон");
            f.AddCheck("Управлять мышью и клавиатурой","android.control");
            f.AddCheck("Гасить экран телефона во время показа","android.screenoff");
            f.AddCheck("Показывать касания пальцев","android.touches");
            f.Depend("android.control","android.screenoff","android.touches");
            f.AddNote("Гашение экрана и показ касаний доступны при включённом управлении телефоном.",48);
            f.AddHeader("Окно");
            f.AddCheck("Окно без рамки","android.borderless");
            f.AddCheck("Поверх других окон","android.ontop");
            f.Finish();
            return f.ShowDialog(owner)==DialogResult.OK;
        }
    }
}
