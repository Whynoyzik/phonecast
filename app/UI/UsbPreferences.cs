#if IOS_USB_DEV
using System;
using System.Globalization;
using System.Windows.Forms;

namespace PhoneCast
{
    internal static class UsbPreferences
    {
        const int Native=1<<16, Full=1<<17, Top=1<<18, Stats=1<<19, Smooth=1<<20, Mute=1<<21, Cpu=1<<22;
        internal static int Pack()
        {
            int Bit(string key,int mask) => Settings.On("iosusb."+key)?mask:0;
            return Math.Clamp(Settings.Int("iosusb.volume"),1,100) |
                (Math.Clamp(Settings.Int("iosusb.delay"),0,500)<<7) |
                Bit("native",Native) | Bit("full",Full) | Bit("top",Top) |
                Bit("stats",Stats) | Bit("smooth",Smooth) | Bit("cpu",Cpu) |
                (Settings.On("iosusb.audio")?0:Mute);
        }

        internal static string Summary() => Settings.On("iosusb.last")
            ? "USB · H.264 · "+(Settings.On("iosusb.native")?"1:1":"Вписать")+" · "+
                (Settings.On("iosusb.audio")?Math.Clamp(Settings.Int("iosusb.volume"),1,100)+"%":"без звука")
            : Settings.IphoneSummary();

        internal static void Last(bool usb)
        {
            Settings.Set("iosusb.last",usb?"1":"0");
        }

        // Import current hotkey state only into the dialog draft.
        internal static bool Show(Form owner,int current=-1)
        {
            string[] keys={"volume","delay","native","full","top","stats","smooth","audio","cpu","last","rotateWindow","keys"};
            var old=Array.ConvertAll(keys,k=>Settings.Get("iosusb."+k));
            bool saved=false;
            try {
                if(current>=0){
                    void Flag(string key,int mask) => Settings.Set("iosusb."+key,(current&mask)!=0?"1":"0");
                    Settings.Set("iosusb.volume",(current&127).ToString(CultureInfo.InvariantCulture));
                    Settings.Set("iosusb.delay",((current>>7)&511).ToString(CultureInfo.InvariantCulture));
                    Flag("native",Native);Flag("full",Full);Flag("top",Top);
                    Flag("stats",Stats);Flag("smooth",Smooth);
                    Settings.Set("iosusb.audio",(current&Mute)==0?"1":"0");
                }

                using var f=new OptionsForm("iPhone  ·  USB");
                f.AddHeader("Видео");
                var cpu=f.AddCombo("Декодер на ПК","iosusb.cpu",new[]{"Авто · GPU Direct3D 11","Процессор"},new[]{"0","1"});
                if(current>=0){
                    cpu.Enabled=false;
                    f.AddNote("Завершите трансляцию, чтобы изменить декодер.",28);
                }
                f.AddCheck("Сглаживать неравномерную подачу кадров","iosusb.smooth");
                f.Locked("Разрешение","Задаёт iPhone");
                f.Locked("Частота кадров","Задаёт iPhone");
                f.Locked("Битрейт","Задаёт iPhone");
                f.AddNote("При подключении по USB параметры потока выбирает телефон. Масштаб на вкладке «Окно» меняет только размер изображения на ПК.",60);
                f.AddHeader("Звук");
                var audio=f.AddCheck("Передавать звук телефона","iosusb.audio");
                var volume=f.AddNumber("Громкость на ПК, %","iosusb.volume",1,100,5);
                var delay=f.AddNumber("Задержка, мс","iosusb.delay",0,500,10);
                void UpdateAudio()=>volume.Enabled=delay.Enabled=audio.Checked;
                audio.CheckedChanged+=delegate{UpdateAudio();};UpdateAudio();
                f.AddNote("Включите передачу звука для настройки громкости и синхронизации. Если звук опережает видео, увеличьте задержку.",56);
                f.AddAudioOutput();
                f.AddHeader("Окно");
                f.AddCombo("Масштаб","iosusb.native",new[]{"Вписать в окно","1:1 · пиксель в пиксель"},new[]{"0","1"});
                f.AddCheck("Менять размер окна при повороте телефона","iosusb.rotateWindow");
                f.AddCheck("Открывать видео на весь экран","iosusb.full");
                f.AddCheck("Поверх других окон","iosusb.top");
                f.AddShortcuts();
                f.AddNote("Двойной щелчок по видео включает и выключает полноэкранный режим.",42);
                f.Finish();
                saved=f.ShowDialog(owner)==DialogResult.OK;
                return saved;
            } finally {
                if(!saved)for(int i=0;i<keys.Length;i++)Settings.Set("iosusb."+keys[i],old[i]);
            }
        }
    }
}
#endif
