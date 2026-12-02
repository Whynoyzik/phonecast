using System;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneCast
{
    sealed class ThemedButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled)
            {
                base.OnPaint(e);
                return;
            }

            e.Graphics.Clear(Theme.Surface);
            using Pen border = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Theme.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    sealed class ThemedComboBox : ComboBox
    {
        const int WmPaint = 0x000F;
        const int WmPrint = 0x0317;
        const int WmPrintClient = 0x0318;

        protected override void WndProc(ref Message m)
        {
            // Список, клавиатура и обработка мыши остаются у WinForms. Перерисовываем только поле.
            base.WndProc(ref m);
            if (!IsHandleCreated || Disposing) return;
            if (m.Msg == WmPaint)
            {
                using Graphics g = CreateGraphics();
                DrawField(g);
            }
            else if ((m.Msg == WmPrint || m.Msg == WmPrintClient) && m.WParam != IntPtr.Zero)
            {
                using Graphics g = Graphics.FromHdc(m.WParam);
                DrawField(g);
            }
        }

        void DrawField(Graphics g)
        {
            if (Width < 2 || Height < 2) return;
            using SolidBrush field = new SolidBrush(Theme.Field);
            g.FillRectangle(field, ClientRectangle);
            using Pen border = new Pen(Focused ? Theme.TextMuted : Theme.Border);
            using Pen arrow = new Pen(Enabled ? Theme.Text : Theme.TextMuted);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            int buttonWidth = Math.Min(Width, Math.Max(Height, SystemInformation.VerticalScrollBarWidth));
            int split = Width - buttonWidth;
            int x = split + buttonWidth / 2;
            int y = Height / 2;
            int halfArrow = Math.Max(3, DeviceDpi / 24);
            g.DrawLine(border, split, 1, split, Height - 2);
            g.DrawLine(arrow, x - halfArrow, y - 2, x, y + 2);
            g.DrawLine(arrow, x, y + 2, x + halfArrow, y - 2);
            Rectangle text = new Rectangle(8, 0, Math.Max(0, split - 12), Height);
            TextRenderer.DrawText(g, Text, Font, text, Enabled ? Theme.Text : Theme.TextMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
