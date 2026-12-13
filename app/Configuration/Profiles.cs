using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PhoneCast
{
    // Presets touch only fields supported by this receiver. Saved profiles capture
    // the complete transport-specific settings, including manually edited fields.
    static class Profiles
    {
        internal static readonly string[] Names = { "Минимальная задержка", "Сбалансированный", "Максимальное качество" };
        internal const string CustomName = "Пользовательский";

        static (string[] Keys,string[][] Values) Presets(string mode) => mode switch {
            "iosusb" => (new[]{"iosusb.native","iosusb.smooth","iosusb.cpu"},
                new[]{new[]{"0","0","0"},new[]{"0","1","0"},new[]{"1","1","0"}}),
            "iphone" => (new[]{"iphone.mode","iphone.fps"},
                new[]{new[]{"1","60"},new[]{"0","60"},new[]{"0","120"}}),
            _ => (new[]{"android.size","android.fps","android.bitrate","android.bitrate.custom","android.codec","android.audiobuf"},
                new[]{new[]{"1920","60","8","0","h264","40"},new[]{"0","60","16","0","h264","40"},
                    new[]{"0","60","32","0","h264","40"}})
        };

        internal static int Current(string mode)
        {
            var (keys,values)=Presets(mode);
            for(int i=0;i<values.Length;i++)
                if(keys.Select(Settings.Get).SequenceEqual(values[i]))return i;
            return -1;
        }

        internal static void Apply(string mode,int index)
        {
            var (keys,values)=Presets(mode);
            for(int i=0;i<keys.Length;i++)Settings.Set(keys[i],values[index][i]);
        }
    }

    partial class MainForm
    {
        ComboBox profileBox;
        ToolTip profileTip;
        bool profileUpdating;
        string profileMode="iosusb";
        string selectedName;
        const int NamedStart=4;

        void BuildProfileRow(int top)
        {
            profileBox=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Font=Font, AccessibleName="Профиль качества" };
            profileBox.SetBounds(538,top,288,28);
            profileTip=new ToolTip();
            profileBox.SelectedIndexChanged+=delegate{ProfileChosen();};
            Controls.Add(profileBox);
            RefreshProfile();
        }

        void SwitchProfileContext(string mode,string device)
        {
            bool changed=Settings.SelectContext(mode,device);
            if(mode.StartsWith("android",StringComparison.Ordinal) && androidSummary!=null)
                androidSummary.Text=Settings.AndroidSummary();
            if(mode=="iphone" && iphoneSummary!=null)iphoneSummary.Text=Settings.IphoneSummary();
            // The async Android search may have finished while another page is open.
            if(mode!=(isAndroid?(isUsb?"androidusb":"androidwifi"):(isUsb?"iosusb":"iphone")))return;
            if(!changed && profileMode==mode)return;
            profileMode=mode;
            selectedName=null;
            RefreshProfile();
        }

        void RefreshProfile()
        {
            if(profileBox==null || profileBox.IsDisposed || profileUpdating)return;
            profileUpdating=true;
            profileBox.BeginUpdate();
            try{
                string[] names=Settings.ProfileNames(profileMode).OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
                var items=Profiles.Names.Append(Profiles.CustomName).Concat(names).ToArray();
                if(!profileBox.Items.Cast<string>().SequenceEqual(items)){
                    profileBox.Items.Clear();
                    profileBox.Items.AddRange(items);
                }
                if(selectedName==null || !Settings.ProfileMatches(profileMode,selectedName))
                    selectedName=names.FirstOrDefault(n=>Settings.ProfileMatches(profileMode,n));
                int index=selectedName==null ? Profiles.Current(profileMode) : NamedStart+Array.IndexOf(names,selectedName);
                profileBox.SelectedIndex=index<0?Profiles.Names.Length:index;
                profileTip.SetToolTip(profileBox,profileMode=="iosusb"
                    ? "Профили USB меняют масштаб и сглаживание. Разрешение, битрейт и частоту кадров выбирает iPhone."
                    : "Выберите готовый профиль или сохраните текущие настройки под своим именем.");
            }finally{
                profileBox.EndUpdate();
                profileUpdating=false;
            }
        }

        void SaveCustomProfile()
        {
            string mode=profileMode;
            using var dialog=new Form();
            Ui.Dialog(dialog,"Сохранить профиль");
            dialog.ClientSize=new Size(424,180);
            dialog.ShowInTaskbar=false;
            var caption=new Label { Text="Название профиля",Font=new Font("Segoe UI Semibold",12) };
            caption.SetBounds(20,15,382,30);
            var name=new TextBox { MaxLength=40,Font=new Font("Segoe UI",11),AccessibleName=caption.Text,Text=selectedName??"" };
            name.SetBounds(21,51,380,30);
            var hint=new Label{Text="Сохранит параметры выбранного способа подключения."};
            hint.SetBounds(18,85,392,29);
            var ok=new ThemedButton{Text="Сохранить"};
            var cancel=new ThemedButton{Text="Отмена",DialogResult=DialogResult.Cancel};
            ok.SetBounds(20,122,186,40);cancel.SetBounds(218,122,186,40);
            Theme.Primary(ok);
            dialog.Controls.AddRange(new Control[]{caption,name,hint,ok,cancel});
            dialog.AcceptButton=ok;
            dialog.CancelButton=cancel;
            Theme.Apply(dialog);
            dialog.Shown+=delegate{name.Focus();name.SelectAll();};
            ok.Click+=delegate{
                string entered=name.Text.Trim();
                if(entered.Length==0 || entered.Any(char.IsControl) ||
                    Profiles.Names.Append(Profiles.CustomName).Contains(entered,StringComparer.CurrentCultureIgnoreCase)){
                    hint.Text="Введите непустое название, отличное от встроенных.";
                    name.Focus();return;
                }
                string known=Settings.ProfileNames(mode).FirstOrDefault(n=>string.Equals(n,entered,StringComparison.CurrentCultureIgnoreCase));
                if(known!=null && NoticeDialog.Show(dialog,"Заменить профиль «"+known+"» текущими настройками?",
                    "Сохранить профиль",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                if(!Settings.SaveNamed(mode,known??entered)){
                    hint.Text="Не удалось записать файл настроек.";return;
                }
                selectedName=known??entered;
                dialog.DialogResult=DialogResult.OK;
            };
            if(dialog.ShowDialog(this)==DialogResult.OK)RefreshProfile();
        }

        void ProfileChosen()
        {
            if(profileUpdating)return;
            int p=profileBox.SelectedIndex;
            if(p<0)return;
            if(p==Profiles.Names.Length){
                // This marks a manually configurable profile without overwriting fields.
                selectedName=null;
                profileTip.SetToolTip(profileBox,"Измените параметры в настройках и сохраните профиль под своим именем.");
                return;
            }
            string mode=profileMode;
            bool usb=mode=="iosusb", air=mode=="iphone";
            bool restart=false;
            if(usb && usbSession!=null && usbSession.Running){
                if(NoticeDialog.Show(this,"Сохранить профиль для следующего запуска USB? Текущая трансляция продолжится без изменений.",
                    "Профиль iPhone",MessageBoxButtons.YesNo)!=DialogResult.Yes){RefreshProfile();return;}
            }
            else if((air && proc!=null) || (!air && !usb && scrcpyProc!=null)){
                restart=NoticeDialog.Show(this,"Перезапустить трансляцию для применения профиля? Если выбрать «Нет», изменения вступят в силу при следующем запуске.",
                    "Профиль трансляции",MessageBoxButtons.YesNo)==DialogResult.Yes;
            }
            selectedName=p>=NamedStart?(string)profileBox.SelectedItem:null;
            if(selectedName==null)Profiles.Apply(mode,p);
            else Settings.ApplyNamed(mode,selectedName);
            Settings.Save();
            RefreshProfile();
            if(usb)UsbChanged();
            else if(air){
                iphoneSummary.Text=Settings.IphoneSummary();
                if(restart && proc!=null)StartUxplay();
            }else{
                androidSummary.Text=Settings.AndroidSummary();
                if(restart && scrcpyProc!=null)RestartAndroid();
            }
        }
    }
}
