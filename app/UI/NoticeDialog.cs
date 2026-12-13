using System;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    sealed class NoticeDialog : Form
    {
        const int Inset = 20;
        const int ContentWidth = 460;
        const int ActionWidth = 104;

        NoticeDialog(string message, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            Ui.Dialog(this, title);
            ShowInTaskbar = false;
            bool ask = buttons==MessageBoxButtons.YesNo || buttons==MessageBoxButtons.YesNoCancel;
            const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int measured = TextRenderer.MeasureText(message, Font, new Size(ContentWidth - 8, 0), flags).Height + 8;
            int messageHeight = Math.Clamp(measured, 32, 312);
            ClientSize = new Size(ContentWidth + 2 * Inset, messageHeight + 96);

            TextBox body = new TextBox
            {
                Text = message.ReplaceLineEndings(Environment.NewLine),
                AccessibleName = "Сообщение",
                Multiline = true,
                ReadOnly = true,
                ScrollBars = measured > messageHeight ? ScrollBars.Vertical : ScrollBars.None,
                TabStop = measured > messageHeight,
            };
            body.SetBounds(Inset, Inset, ContentWidth, messageHeight);
            Controls.Add(body);

            Panel rule = new Panel
            {
                BackColor = icon == MessageBoxIcon.Error ? Theme.Error
                    : icon == MessageBoxIcon.Warning ? Theme.Warning : Theme.Border
            };
            rule.SetBounds(Inset, Inset + messageHeight + 12, ContentWidth, 1);
            Controls.Add(rule);

            int actionTop = Inset + messageHeight + 24;
            int actionRight = Inset + ContentWidth - ActionWidth;
            Button Make(string text,DialogResult result,int index){
                var b=new ThemedButton{Text=text,DialogResult=result};
                b.SetBounds(actionRight-index*(ActionWidth+8),actionTop,ActionWidth,36);
                Controls.Add(b);return b;
            }
            bool cancel=buttons==MessageBoxButtons.YesNoCancel||buttons==MessageBoxButtons.OKCancel;
            var confirm=Make(ask?"Да":"ОК",ask?DialogResult.Yes:DialogResult.OK,(ask?1:0)+(cancel?1:0));
            Theme.Primary(confirm);AcceptButton=confirm;
            CancelButton=ask?Make("Нет",DialogResult.No,cancel?1:0):confirm;
            if(cancel)CancelButton=Make("Отмена",DialogResult.Cancel,0);
            Theme.Apply(this);
            body.BorderStyle = BorderStyle.None;
            body.BackColor = Theme.Background;
            ActiveControl = confirm;
            AutoScaleDimensions = new SizeF(96F, 96F);
        }

        public static DialogResult Show(IWin32Window owner, string message, string title,
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        {
            using NoticeDialog dialog = new NoticeDialog(message, title, buttons, icon);
            if (owner == null) dialog.StartPosition = FormStartPosition.CenterScreen;
            return dialog.ShowDialog(owner);
        }
    }
}
