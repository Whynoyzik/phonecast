using System;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    internal sealed class ShortcutDialog : Form
    {
        static readonly string[] Titles = { "Настройки USB","Полный экран","Выйти из полного экрана","Масштаб 1:1",
            "Вписать в окно","Громче","Тише","Звук раньше","Звук позже","Включить или выключить звук" };
        readonly int[] keys = new int[Titles.Length];
        readonly Button[] fields = new Button[Titles.Length];
        readonly Label hint = new Label { ForeColor=Theme.TextMuted,TextAlign=ContentAlignment.MiddleLeft };
        int editing=-1;

        public static void Edit(Form owner){
            using var f=new ShortcutDialog();
            if(f.ShowDialog(owner)==DialogResult.OK)Settings.Set("iosusb.keys",string.Join(",",f.keys));
        }
        ShortcutDialog(){
            Ui.Dialog(this,"Горячие клавиши · iPhone USB");KeyPreview=true;
            ClientSize=new Size(504,552);AutoScroll=true;
            hint.SetBounds(18,9,465,52);Controls.Add(hint);
            for(int i=0;i<keys.Length;i++){
                var title=new Label{Text=Titles[i],TextAlign=ContentAlignment.MiddleLeft};
                title.SetBounds(18,65+i*42,286,35);Controls.Add(title);
                var b=fields[i]=new ThemedButton{AccessibleName=Titles[i]};
                b.SetBounds(305,65+i*42,178,35);Controls.Add(b);
                int ix=i;b.Click+=delegate{editing=ix;RefreshKeys();};
            }
            Button Action(string text,int x,int width,Action run){
                var b=new ThemedButton{Text=text};b.SetBounds(x,500,width,38);
                b.Click+=delegate{run();};Controls.Add(b);return b;
            }
            Action("По умолчанию",18,157,()=>Read(Settings.Default("iosusb.keys")));
            Theme.Primary(Action("Готово",208,134,()=>DialogResult=DialogResult.OK));
            CancelButton=Action("Отмена",352,131,()=>DialogResult=DialogResult.Cancel);
            Theme.Apply(this);Read(Settings.Get("iosusb.keys"));AutoScaleDimensions=new SizeF(96,96);
        }
        void Read(string data){
            string[] parts=data.Split(',');
            var defaults=Settings.Default("iosusb.keys").Split(',');
            for(int i=0;i<keys.Length;i++)keys[i]=i<parts.Length&&int.TryParse(parts[i],out int k)?k:int.Parse(defaults[i]);
            editing=-1;RefreshKeys();
        }
        void RefreshKeys(){
            hint.Text=editing==-1?"Выберите действие и нажмите новую клавишу. Изменения вступят в силу после сохранения настроек.":"Нажмите клавишу. Можно использовать Ctrl и Shift.";
            for(int i=0;i<keys.Length;i++){
                var code=(Keys)keys[i];var letter=code&Keys.KeyCode;
                string name=letter switch{Keys.Up=>"↑",Keys.Down=>"↓",Keys.Left=>"←",Keys.Right=>"→",Keys.Escape=>"Esc",Keys.Space=>"Пробел",_=>((int)letter>=48&&(int)letter<=57)?((char)letter).ToString():letter.ToString()};
                fields[i].Text=editing==i?"Нажмите клавишу":(code.HasFlag(Keys.Control)?"Ctrl + ":"")+(code.HasFlag(Keys.Shift)?"Shift + ":"")+name;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys code){
            if(editing<0||code.HasFlag(Keys.Alt))return base.ProcessCmdKey(ref msg,code);
            var key=code&Keys.KeyCode;
            if(key is Keys.ControlKey or Keys.ShiftKey or Keys.LWin or Keys.RWin or Keys.Menu)return true;
            int duplicate=Array.IndexOf(keys,(int)code);
            if(duplicate>=0&&duplicate!=editing){hint.Text="Уже назначено для действия «"+Titles[duplicate]+"». Выберите другую клавишу.";return true;}
            keys[editing]=(int)code;editing=-1;RefreshKeys();return true;
        }
    }
}
