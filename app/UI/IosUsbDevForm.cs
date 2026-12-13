#if IOS_USB_DEV
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    sealed class IphoneTransportForm : Form
    {
        public IphoneTransportForm() : this(false) {}
        public IphoneTransportForm(bool settings)
        {
            Ui.Dialog(this, settings ? "Настройки iPhone" : "Подключить iPhone");
            ClientSize = new Size(420, 140);
            AutoScaleDimensions = new SizeF(96F, 96F);

            Label prompt = new Label { Text = settings ? "Какое подключение настроить?" : "Как подключить iPhone?" };
            prompt.SetBounds(18, 19, 384, 24);
            Button usb = new ThemedButton { Text = "USB-кабель" };
            usb.SetBounds(18, 56, 184, 38);
            usb.DialogResult=DialogResult.Yes;
            // Только выбор Wi-Fi должен запускать AirPlay в главном окне.
            Button wifi = new ThemedButton { Text = "Wi‑Fi", DialogResult = DialogResult.OK };
            wifi.SetBounds(218, 56, 184, 38);
            Label usbHint = new Label { Text = "Видео и звук", ForeColor = Theme.Warning, TextAlign = ContentAlignment.MiddleCenter };
            usbHint.SetBounds(18, 99, 184, 24);
            Label wifiHint = new Label { Text = "Трансляция AirPlay", ForeColor = Theme.TextMuted, TextAlign = ContentAlignment.MiddleCenter };
            wifiHint.SetBounds(218, 99, 184, 24);
            Controls.AddRange(new Control[] { prompt, usb, wifi, usbHint, wifiHint });
            Theme.Apply(this);
            KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();};
        }
    }
}
#endif
