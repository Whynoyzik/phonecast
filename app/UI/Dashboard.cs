using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PhoneCast
{
    partial class MainForm
    {
        static readonly Color Canvas=Color.FromArgb(7,7,7), Surface=Color.FromArgb(22,22,22),
            Ink=Color.FromArgb(250,250,250), Soft=Color.FromArgb(202,202,202), Sky=Color.FromArgb(240,240,240);

        sealed class Tile : Panel
        {

            internal Tile(){
                DoubleBuffered=true;
                SetStyle(ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint,true);
            }
            Bitmap glass;
            protected override void OnSizeChanged(EventArgs e){
                glass?.Dispose();glass=null;base.OnSizeChanged(e);
            }
            protected override void Dispose(bool disposing){
                if(disposing){glass?.Dispose();glass=null;}
                base.Dispose(disposing);
            }
            protected override void OnPaintBackground(PaintEventArgs e)=>DrawSurface(e.Graphics,0,0);
            internal void DrawSurface(Graphics target,int x,int y)
            {
                if(Width<3||Height<3){target.Clear(Canvas);return;}
                if(glass==null){
                    glass=new Bitmap(Width,Height);
                    using var g=Graphics.FromImage(glass);
                    g.Clear(Canvas);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    using var path=Shape(Width,Height,DeviceDpi*21/96);
                    using var body=new LinearGradientBrush(ClientRectangle,
                        Color.FromArgb(32,32,32),Color.FromArgb(16,16,16),67f);
                    g.FillPath(body,path);
                    var state=g.Save();
                    g.SetClip(path);
                    void Glow(float x0,float y0,float w,float h,int alpha){
                        using var ellipse=new GraphicsPath();
                        ellipse.AddEllipse(x0,y0,w,h);
                        using var brush=new PathGradientBrush(ellipse){
                            CenterColor=Color.FromArgb(alpha,124,124,124),
                            SurroundColors=new[]{Color.FromArgb(0,124,124,124)}};
                        g.FillEllipse(brush,x0,y0,w,h);
                    }

                    Glow(Width*.42f,-Height*.58f,Width*1.1f,Height*1.8f,52);
                    g.Restore(state);
                    using var edge=new LinearGradientBrush(ClientRectangle,Color.FromArgb(75,75,75),Color.FromArgb(46,46,46),68f);
                    using var outline=new Pen(edge);
                    g.DrawPath(outline,path);
                }
                target.DrawImageUnscaled(glass,-x,-y);
            }
        }
        // Each child paints a slice of the same cached surface. No recursive transparent parent painting.
        internal static void PaintBase(Control c,Graphics g){
            if(c.Parent is Tile tile){var state=g.Save();g.SetClip(c.ClientRectangle,CombineMode.Intersect);tile.DrawSurface(g,c.Left,c.Top);g.Restore(state);}
            else {using var bg=new SolidBrush(c.Parent?.BackColor ?? c.BackColor);g.FillRectangle(bg,c.ClientRectangle);}
        }
        sealed class GlassLabel : Label {
            internal GlassLabel(){DoubleBuffered=true;}
            protected override void OnPaintBackground(PaintEventArgs e)=>PaintBase(this,e.Graphics);
        }
        sealed class GlassCheck : CheckBox {
            internal GlassCheck(){
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|
                    ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
            }
            protected override void OnPaint(PaintEventArgs e){
                int U(int n)=>DeviceDpi*n/96;
                var g=e.Graphics;PaintBase(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;
                int w=U(35),h=U(20),y=(Height-h)/2,pad=U(3);
                using var track=Shape(w,h,h/2);
                var state=g.Save();
                g.TranslateTransform(1,y);
                using var fill=new SolidBrush(Checked?Color.FromArgb(145,145,145):Color.FromArgb(54,54,54));
                using var edge=new Pen(ShowFocusCues&&Focused?Ink:Checked?Sky:Color.FromArgb(110,110,110));
                g.FillPath(fill,track);g.DrawPath(edge,track);
                g.FillEllipse(Brushes.White,Checked?w-h+pad:pad,pad,h-pad*2,h-pad*2);
                g.Restore(state);
                int start=w+U(10);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(start,0,Math.Max(1,Width-start),Height),ForeColor,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            }
        }
        sealed class GlassLink : LinkLabel {
            protected override void OnPaintBackground(PaintEventArgs e)=>PaintBase(this,e.Graphics);
        }

        sealed class PagePanel : Panel
        {
            internal PagePanel(){DoubleBuffered=true;ResizeRedraw=true;}
        }
        static GraphicsPath Shape(int w,int h,int radius)
        {
            var p=new GraphicsPath();
            int d=Math.Max(1,Math.Min(Math.Min(w-1,h-1),radius*2));
            p.AddArc(0,0,d,d,180,90);p.AddArc(w-1-d,0,d,d,270,90);
            p.AddArc(w-1-d,h-1-d,d,d,0,90);p.AddArc(0,h-1-d,d,d,90,90);p.CloseFigure();
            return p;
        }
        sealed class Key : Button
        {
            internal bool Accent, Side, Active, Live, Compact;
            internal string Glyph;
            readonly Timer motion=new(){Interval=15};
            int level;
            bool hover,down;
            internal Key(){
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|
                    ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
                Cursor=Cursors.Hand;
                motion.Tick+=delegate{
                    int to=hover?8:0;
                    level+=Math.Sign(to-level);
                    if(level==to)motion.Stop();
                    Invalidate();
                };
            }
            protected override void Dispose(bool disposing){if(disposing)motion.Dispose();base.Dispose(disposing);}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;motion.Start();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=down=false;motion.Start();}
            protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
            protected override void OnMouseUp(MouseEventArgs e){down=false;base.OnMouseUp(e);if(!IsDisposed)Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                int U(int n)=>DeviceDpi*n/96;
                Graphics g=e.Graphics;PaintBase(this,g);if(Width<4||Height<4)return;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                bool lit=Enabled&&(Active||Accent);
                int heat=Enabled?level:0;
                Color fg=Enabled?(lit?Color.Black:Ink):Gray(156);
                using var path=Shape(Width,Height,U(Side?10:12));
                if(!Side||lit||heat>0){
                    int v=lit?(down?190:251-heat*3):!Enabled?34:down?64:Side?32+heat*2:43+heat*3;
                    using var fill=new LinearGradientBrush(ClientRectangle,Gray(v),Gray(v-(lit?15:9)),85f);
                    g.FillPath(fill,path);
                    using var line=new Pen(Gray(lit?248:!Enabled?49:66+heat*4));g.DrawPath(line,path);
                }
                if(Focused&&ShowFocusCues){using var ring=new Pen(lit?Gray(130):Color.White,2);g.DrawPath(ring,path);}
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
                int left=0;
                if(Glyph!=null){
                    left=Compact?(Width-U(28))/2:Side?U(9):Math.Max(0,(Width-TextRenderer.MeasureText(Text,Font).Width-U(34))/2);
                    if(Glyph=="telegram"){
                        var state=g.Save();g.TranslateTransform(left+(U(28)-U(22))/2,(Height-U(22))/2);
                        g.ScaleTransform(U(22)/22f,U(22)/22f);
                        using var brush=new SolidBrush(fg);
                        g.FillPolygon(brush,new[]{new PointF(1,10),new PointF(21,2),new PointF(17,21),new PointF(9,15),new PointF(17,6),new PointF(6,12)});
                        g.Restore(state);
                    }else{
                        using var symbols=new Font("Segoe MDL2 Assets",Compact?11:13);
                        TextRenderer.DrawText(g,Glyph,symbols,new Rectangle(left,0,U(28),Height),fg,flags|TextFormatFlags.HorizontalCenter);
                    }
                    left+=U(34);
                }
                if(!Compact)TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Math.Max(1,Width-left-(Side?U(10):0)),Height),fg,flags|(Glyph==null?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
                if(Live){using var dot=new SolidBrush(fg);g.FillEllipse(dot,Width-U(20),Height/2-U(3),U(6),U(6));}
            }
        }
        static Color Gray(int value)=>Color.FromArgb(value,value,value);

        Panel Card(Control parent,int x,int y,int w,int h)
        {
            var card=new Tile{BackColor=Canvas};
            card.SetBounds(x,y,w,h);parent.Controls.Add(card);return card;
        }
        Label Caption(Control parent,string text,int x,int y,int w,int h,float size=11,bool bold=false)
        {
            var label=new GlassLabel{Text=text,Font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size),
                ForeColor=bold?Ink:Soft,BackColor=parent is Tile?Surface:Canvas,TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,AutoEllipsis=true};
            label.SetBounds(x,y,w,h);parent.Controls.Add(label);return label;
        }
        Button ActionButton(Control parent,string text,int x,int y,int w,int h,Action click,bool primary=false)
        {
            var b=new Key{BackColor=parent is Tile?Surface:Canvas,Text=text,Accent=primary,Font=new Font("Segoe UI Semibold",10.5f)};
            b.SetBounds(x,y,w,h);parent.Controls.Add(b);b.Click+=delegate{click();};return b;
        }
        Panel usbPage,airPage,androidPage;
        Label heading,usbTitle,usbDetail,usbSummary,profileLabel;
        Key apple,droid,cable,wifi;
        Button startUsb,focusUsb,testUsb,editUsb;
#if TEST_BUILD
        readonly UsbFps usbFps=new();
#endif
        UsbSession usbSession;
        bool isUsb,isAndroid,closingUsb,testing;
        internal void ShowDashboard()=>RestoreFromTray();
        bool forceExit,layoutReady,arranging;
        PagePanel viewport,body;
        Panel toolsBox,profiles;
        Key savePreset,telegram,minimize,maximize,exit;
        Label version,toast;
        readonly Timer toastTimer=new(){Interval=3500};
        readonly System.Collections.Generic.Dictionary<Control,Rectangle> pageGrid=new();
        int U(int n)=>(int)Math.Round(DeviceDpi*n/96.0);
        protected override CreateParams CreateParams{
            get{var cp=base.CreateParams;cp.Style|=0x20000|0x10000|0x80000;return cp;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84&&layoutReady){
                var p=PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if(WindowState==FormWindowState.Normal){
                    bool l=p.X<U(7),r=p.X>=ClientSize.Width-U(7),t=p.Y<U(7),b=p.Y>=ClientSize.Height-U(7);
                    int hit=t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:r?11:0;
                    if(hit!=0){m.Result=(IntPtr)hit;return;}
                }
                if(p.Y<U(60)&&p.X<minimize.Left){m.Result=(IntPtr)2;return;}
            }
            base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using var rule=new Pen(Gray(44));
            g.DrawLine(rule,0,U(59),ClientSize.Width,U(59));
            using var stroke=new Pen(Color.White,U(2)){StartCap=LineCap.Round,EndCap=LineCap.Round};
            var state=g.Save();g.TranslateTransform(U(26),U(17));
            using var screen=Shape(U(30),U(21),U(5));g.DrawPath(stroke,screen);
            using var hand=Shape(U(12),U(21),U(3));g.TranslateTransform(U(17),U(7));

            using var back=new SolidBrush(Canvas);
            g.FillRectangle(back,-U(2),-U(2),U(18),U(26));g.DrawPath(stroke,hand);g.DrawLine(stroke,U(4),U(17),U(7),U(17));
            g.Restore(state);
            using var brand=new Font("Segoe UI Semibold",16);
            TextRenderer.DrawText(g,"PhoneCast",brand,new Rectangle(U(67),0,U(144),U(58)),Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
            using var dev=new Font("Segoe UI",10);
            TextRenderer.DrawText(g,AppInfo.Version,dev,new Rectangle(U(200),0,U(161),U(60)),Gray(166),TextFormatFlags.VerticalCenter);
        }
        void BuildDashboard(){
            DoubleBuffered=true;SuspendLayout();Font=new Font("Segoe UI",10);
            WindowChrome.Apply(this);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            BackColor=Canvas;ForeColor=Ink;FormBorderStyle=FormBorderStyle.None;
            MinimumSize=new Size(U(570),U(445));ClientSize=new Size(U(932),U(678));
            StartPosition=FormStartPosition.CenterScreen;
            Key WindowButton(string glyph,string name,Action click){
                var b=(Key)ActionButton(this,"",0,0,44,36,click);b.Glyph=glyph;b.Compact=b.Side=true;
                b.AccessibleName=name;return b;
            }
            minimize=WindowButton("\uE921","Свернуть",()=>WindowState=FormWindowState.Minimized);
            maximize=WindowButton("\uE922","Развернуть",()=>WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized);
            exit=WindowButton("\uE8BB","Закрыть",Close);
            viewport=new PagePanel{AutoScroll=true,BackColor=Canvas};Controls.Add(viewport);
            body=new PagePanel{BackColor=Canvas};viewport.Controls.Add(body);
            heading=Caption(body,"Подключение",0,0,400,40,19,true);
            Key Option(string name,string icon,Action click){
                var b=(Key)ActionButton(body,name,0,0,200,44,click);b.Glyph=icon;return b;
            }
            apple=Option("iPhone","\uE8EA",()=>Choose(false));droid=Option("Android","\uE8CC",()=>Choose(true));
            cable=Option("USB-кабель","\uE88E",()=>Transport(true));wifi=Option("Wi-Fi","\uE701",()=>Transport(false));
            Panel Page(){
                var p=new PagePanel{BackColor=Canvas,Visible=false};p.SetBounds(0,0,566,410);body.Controls.Add(p);return p;
            }
            usbPage=Page();airPage=Page();androidPage=Page();
            BuildUsb();BuildAir();BuildAndroidSection(0);
            btnAndroidStart.EnabledChanged+=delegate{MarkSessions();};btnAndroidStart.TextChanged+=delegate{MarkSessions();};
            profiles=Card(body,0,0,270,166);
            profileLabel=Caption(profiles,"Профиль",0,0,228,34,13,true);
            BuildProfileRow(0);profiles.Controls.Add(profileBox);
            savePreset=(Key)ActionButton(profiles,"Сохранить профиль",0,0,226,39,()=>SaveCustomProfile());
            savePreset.Glyph="\uE74E";
            toolsBox=Card(body,0,0,270,326);
            Caption(toolsBox,"Инструменты",0,0,244,36,13,true);
            Key Tool(string text,string glyph,Action action){
                var b=(Key)ActionButton(toolsBox,text,0,0,226,44,action);b.Side=true;b.Glyph=glyph;return b;
            }
#if TEST_BUILD
            Tool("Окно FPS","\uE9D9",()=>{ToggleFpsWindow();RefreshFpsWindow();});
#endif
#if TEST_BUILD
            Tool("Замер задержки","\uE916",()=>OpenLatencyMeter());
#endif
            Tool("Диагностика","\uE9F9",()=>{using var f=new DiagnosticsForm();f.ShowDialog(this);});
            btnLog=Tool("Сохранить журнал","\uE896",()=>SaveLogClicked());
            Tool("Нет изображения?","\uE897",ShowBlackScreenHelp);
            version=Caption(body,"Связаться с разработчиком",0,0,228,38,10);
            telegram=(Key)ActionButton(body,"",0,0,44,38,()=>{
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://t.me/noyzikvidecode"){UseShellExecute=true});}
                catch{Toast("Telegram   ·   t.me/noyzikvidecode");}
            });
            telegram.Glyph="telegram";telegram.Compact=true;telegram.AccessibleName="Связаться в Telegram";
            profileTip.SetToolTip(telegram,"Связаться в Telegram");
            foreach(var k in new[]{minimize,maximize,exit})profileTip.SetToolTip(k,k.AccessibleName);
            toast=new Label{BackColor=Ink,ForeColor=Canvas,TextAlign=ContentAlignment.MiddleCenter,Visible=false,AutoEllipsis=true};
            Controls.Add(toast);toastTimer.Tick+=delegate{toastTimer.Stop();toast.Hide();};
            FormClosed+=delegate{toastTimer.Dispose();profileTip.Dispose();};
            foreach(var page in new[]{usbPage,airPage,androidPage})
                foreach(Control tile in page.Controls){
                    pageGrid[tile]=tile.Bounds;
                    foreach(Control field in tile.Controls)pageGrid[field]=field.Bounds;
                }
            usbSession=new UsbSession(this,UsbChanged);
#if TEST_BUILD
            usbSession.Metrics+=(fps,ms,over)=>{usbFps.Add(fps,ms,over);RefreshFpsWindow();};
#endif
            Choose(false);UsbChanged();
            Load+=delegate{
                var work=Screen.FromControl(this).WorkingArea;
                Size=new Size(Math.Min(Width,work.Width),Math.Min(Height,work.Height));
                if(StartPosition==FormStartPosition.CenterScreen)CenterToScreen();
                layoutReady=true;Arrange();
            };
            ClientSizeChanged+=delegate{if(layoutReady&&WindowState!=FormWindowState.Minimized)Arrange();};
            ResumeLayout(true);
        }
        void Toast(string message){
            toast.Text=message;toast.BringToFront();toast.Show();toastTimer.Stop();toastTimer.Start();
        }
        void Arrange(){
            if(arranging||IsDisposed)return;
            arranging=true;body.SuspendLayout();
            try{
                var work=Screen.FromControl(this).WorkingArea;
                if(WindowState==FormWindowState.Normal)MaximizedBounds=new Rectangle(Point.Empty,work.Size);
                maximize.Glyph=WindowState==FormWindowState.Maximized?"\uE923":"\uE922";
                maximize.Invalidate();
                int w=ClientSize.Width,h=ClientSize.Height;
                exit.SetBounds(w-U(58),U(10),U(44),U(38));
                maximize.SetBounds(w-U(105),U(10),U(44),U(38));
                minimize.SetBounds(w-U(152),U(10),U(44),U(38));
                viewport.SetBounds(0,U(60),w,Math.Max(1,h-U(60)));
                bool wide=w>=U(889);
                int pageH=wide?610:960;
                int width=w-(viewport.Height<U(pageH)?SystemInformation.VerticalScrollBarWidth:0);
                body.Size=new Size(width,U(pageH));
                int total=Math.Min(width-U(40),U(1140));
                int x=(width-total)/2,sw=wide?Math.Clamp(total/3,U(258),U(315)):total;
                int main=wide?total-sw-U(20):total;
                int half=(main-U(12))/2,second=main-half-U(12);
                heading.SetBounds(x,U(11),main,U(42));
                apple.SetBounds(x,U(65),half,U(44));droid.SetBounds(x+main-second,U(65),second,U(44));
                cable.SetBounds(x,U(119),half,U(44));wifi.SetBounds(x+main-second,U(119),second,U(44));
                foreach(var page in new[]{usbPage,airPage,androidPage}){
                    page.SetBounds(x,U(181),main,U(410));
                    foreach(Control tile in page.Controls){
                        var t=pageGrid[tile];tile.SetBounds(0,U(t.Y),main,U(t.Height));
                        foreach(Control c in tile.Controls){
                            if(!pageGrid.TryGetValue(c,out var r))continue;
                            int diff=main-U(566);bool full=r.Width>400,right=r.X>270;
                            int dw=full?diff:right?diff-diff/2:diff/2;
                            c.SetBounds(U(r.X)+(right?diff/2:0),U(r.Y),Math.Max(1,U(r.Width)+dw),U(r.Height));
                        }
                    }
                }
                int rx=wide?x+main+U(20):x,ry=wide?U(18):U(607);
                int side=wide?sw:half;
                profiles.SetBounds(rx,ry,side,U(164));
                profileLabel.SetBounds(U(20),U(13),side-U(40),U(31));
                profileBox.SetBounds(U(19),U(55),side-U(38),U(34));
                savePreset.SetBounds(U(19),U(104),side-U(38),U(40));
                toolsBox.SetBounds(wide?rx:x+main-second,wide?U(199):ry,wide?sw:second,U(315));
                int i=0;
                foreach(Control c in toolsBox.Controls)
                    if(c is Label)c.SetBounds(U(20),U(12),toolsBox.Width-U(40),U(33));
                    else c.SetBounds(U(10),U(54+49*i++),toolsBox.Width-U(20),U(45));
                int bottom=wide?U(540):U(790);
                version.SetBounds(rx+U(4),bottom,side-U(55),U(40));telegram.SetBounds(rx+side-U(45),bottom,U(44),U(40));
                toast.SetBounds((w-U(444))/2,h-U(62),U(444),U(42));
            }finally{body.ResumeLayout(false);arranging=false;}
        }
        string ChooseClose(){
            using var f=new Form();
            Ui.Dialog(f,"Закрытие PhoneCast");
            f.ClientSize=new Size(504,166);
            Caption(f,"Что делать при нажатии на крестик?",20,14,464,38,13,true);
            Caption(f,"PhoneCast запомнит ваш выбор. Выйти можно и через меню в трее.",20,53,464,48,10);
            ActionButton(f,"Выйти",20,110,142,38,()=>f.DialogResult=DialogResult.Yes,true);
            ActionButton(f,"Свернуть в трей",172,110,168,38,()=>f.DialogResult=DialogResult.No);
            ActionButton(f,"Отмена",350,110,134,38,()=>f.DialogResult=DialogResult.Cancel);
            return f.ShowDialog(this) switch{DialogResult.Yes=>"exit",DialogResult.No=>"tray",_=>null};
        }

        void Transport(bool usb)
        {
            if(usb==isUsb)return;
            if(isAndroid){
                if(androidWanted || scrcpyProc!=null || (Scrcpy.Dir!=null && !btnAndroidStart.Enabled))return;
                Settings.Set("android.transport",usb?"1":"0");preferredSerial=null;RefreshAndroidIdle();
            }else UsbPreferences.Last(usb);
            Settings.Save();Choose(isAndroid);
        }
        void Choose(bool android)
        {
            isAndroid=android;
            isUsb=android?SelectedAndroidTransport==AndroidTransport.Usb:Settings.On("iosusb.last");
            SwitchProfileContext(android?(isUsb?"androidusb":"androidwifi"):(isUsb?"iosusb":"iphone"),android?preferredSerial:isUsb?usbSession.DeviceKey:null);
            apple.Active=!android;droid.Active=android;cable.Active=isUsb;wifi.Active=!isUsb;
            Panel active=android?androidPage:isUsb?usbPage:airPage;
            SuspendLayout();
            try{
                active.BringToFront();active.Visible=true;
                foreach(var page in new[]{androidPage,airPage,usbPage})if(page!=active)page.Visible=false;
            }finally{ResumeLayout(true);}
            active.Invalidate(true);
            if(!android&&isUsb)UsbChanged();
            MarkSessions();
#if TEST_BUILD
            RefreshFpsWindow();
#endif
        }
        void MarkSessions()
        {
            if(usbSession==null)return;
            apple.Live=usbSession.Running||proc!=null;droid.Live=androidWanted||scrcpyProc!=null;
            cable.Live=isAndroid?isUsb&&droid.Live:usbSession.Running;
            wifi.Live=isAndroid?!isUsb&&droid.Live:proc!=null;
            bool locked=isAndroid&&(droid.Live || (Scrcpy.Dir!=null && !btnAndroidStart.Enabled));
            cable.Enabled=isUsb||!locked;wifi.Enabled=!isUsb||!locked;
            foreach(var k in new[]{apple,droid,cable,wifi})k.Invalidate();
        }
        void BuildUsb()
        {
            var upper=Card(usbPage,0,0,566,212);
            usbTitle=Caption(upper,"",22,13,522,44,16,true);
            usbDetail=Caption(upper,"",22,57,522,78,11);
            startUsb=ActionButton(upper,"Показать экран",22,148,253,44,()=>{
                if(usbSession.Running)usbSession.Stop();
                else{
#if TEST_BUILD
                    usbFps.Reset();
#endif
                    usbSession.Start();}
            },true);
            focusUsb=ActionButton(upper,"К окну видео",291,148,253,44,()=>usbSession.FocusVideo());
            var lower=Card(usbPage,0,228,566,182);
            Caption(lower,"Видео и звук",22,12,522,32,14,true);
            usbSummary=Caption(lower,"",22,45,522,28,10.5f);
            var offer=new GlassCheck{Text="Предлагать запуск при повторном подключении",BackColor=Surface,
                ForeColor=Ink,Checked=Settings.On("iosusb.reconnect")};
            offer.Enabled=UsbSession.Available;offer.Font=new Font("Segoe UI",10.5f);offer.SetBounds(25,75,520,30);lower.Controls.Add(offer);
            offer.CheckedChanged+=delegate{Settings.Set("iosusb.reconnect",offer.Checked?"1":"0");Settings.Save();};
            editUsb=ActionButton(lower,"Настройки USB",22,120,253,42,()=>{usbSession.EditSettings();UsbChanged();RefreshProfile();});
            testUsb=ActionButton(lower,"Тест без телефона",291,120,253,42,TestOffline);
        }
        async void TestOffline()
        {
            testing=true;UsbChanged();usbDetail.Text="Проверяем декодирование тестового видео…";
            try{
                var message=await IosUsbOffline.CheckAsync();
                if(!IsDisposed)NoticeDialog.Show(this,message,"Тест без телефона");
            }catch(Exception){if(!IsDisposed)NoticeDialog.Show(this,"Проверьте комплектность сборки.","Тест без телефона");}
            finally{testing=false;if(!IsDisposed)UsbChanged();}
        }
        void UsbChanged()
        {
            if(usbSession==null || IsDisposed)return;
            if(closingUsb&&!usbSession.Running){closingUsb=false;BeginInvoke((Action)Close);return;}
            if(isUsb&&!isAndroid&&!usbSession.Running)SwitchProfileContext("iosusb",usbSession.DeviceKey);usbTitle.Text=usbSession.Status;
            if(!testing){
                usbDetail.Text=usbSession.CanStart && usbSession.Status=="Готово к запуску"
                    ? "Разблокируйте iPhone и нажмите «Показать экран». Если появится запрос, выберите «Доверять» на телефоне."
                    : usbSession.Detail;
                profileTip.SetToolTip(usbDetail,usbSession.Detail);
            }
            usbSummary.Text=(Settings.On("iosusb.native")?"Масштаб 1:1":"Вписать в окно")+"   ·   "+
                (Settings.On("iosusb.cpu")?"CPU":"Автовыбор GPU")+"   ·   "+
                (Settings.On("iosusb.audio")?"Звук на ПК "+Settings.Int("iosusb.volume")+"%":"Без звука");
            startUsb.Text=usbSession.Stopping?"Остановка…":usbSession.Running?"Остановить":"Показать экран";
            startUsb.Enabled=!testing&&!closingUsb&&!usbSession.Stopping&&(usbSession.Running||usbSession.CanStart);
            focusUsb.Enabled=usbSession.Streaming;
            editUsb.Enabled=UsbSession.Available&&!testing&&(!usbSession.Running||usbSession.Streaming);
            testUsb.Enabled=!testing&&!usbSession.Running;
            MarkSessions();
#if TEST_BUILD
            RefreshFpsWindow();
#endif
        }
        void BuildAir()
        {
            var upper=Card(airPage,0,0,566,212);
            status=Caption(upper,"",22,13,522,38,15,true);
            detail=Caption(upper,"",22,53,522,65,10.5f);
            iphoneDecoderStatus=Caption(upper,"",22,118,522,24,10);
            btnRestart=ActionButton(upper,IphoneOnText,22,148,253,44,()=>{
                if(proc!=null){StopUxplay();SetIphoneOff();}
                else{EnsureFirewall();StartUxplay();}
            },true);
            btnRestart.Width=522;
            var lower=Card(airPage,0,228,566,182);
            Caption(lower,"Видео и звук",22,12,522,32,14,true);
            iphoneSummary=Caption(lower,Settings.IphoneSummary(),22,46,522,64);
            btnIphoneSettings=ActionButton(lower,"Настройки AirPlay",22,120,522,42,()=>{
                if(!SettingsDialogs.ShowIphone(this))return;
                iphoneSummary.Text=Settings.IphoneSummary();RefreshProfile();
                if(proc!=null && NoticeDialog.Show(this,"Перезапустить AirPlay для применения настроек?","Настройки сохранены",MessageBoxButtons.YesNo)==DialogResult.Yes)StartUxplay();else Toast("Настройки сохранены");
            });
            btnRestart.TextChanged+=delegate{MarkSessions();};status.TextChanged+=delegate{MarkSessions();};
        }
    }
}
