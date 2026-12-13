using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PhoneCast
{
    // Preserves Win32 accessibility, keyboard focus and the standard resize/caption behaviour.
    static class WindowChrome
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static void Apply(Form f)
        {
            f.HandleCreated -= OnHandle;
            f.HandleCreated += OnHandle;
            if (f.IsHandleCreated) OnHandle(f, EventArgs.Empty);
        }

        static void OnHandle(object sender, EventArgs args)
        {
            IntPtr h = ((Form)sender).Handle;
            try
            {
                int Set(int attribute, int value) => DwmSetWindowAttribute(h, attribute, ref value, sizeof(int));
                if (Set(20, 1) != 0) Set(19, 1);
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                {
                    Set(33, 2);          // rounded system corners
                    Set(34, 0x383838);   // border
                    Set(35, 0x060606);   // caption
                    Set(36, 0xffffff);   // caption text
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
    }

    static class GlassDrawing
    {
        internal static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Clamp(radius * 2, 1, Math.Max(1, Math.Min(r.Width, r.Height)));
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static Color Gray(int value) => Color.FromArgb(value, value, value);

        internal static void Surface(Graphics g, Control c, bool primary, int hover, bool down)
        {
            if (c.Width < 3 || c.Height < 3) return;
            var bounds = new Rectangle(0, 0, c.Width - 1, c.Height - 1);
            MainForm.PaintBase(c,g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = c.DeviceDpi * 10 / 96;
            using var outline = Rounded(bounds, radius);
            int top = !c.Enabled ? 34 : primary ? (down ? 199 : 246 + hover) : (down ? 37 : 41 + hover * 2);
            int bottom = !c.Enabled ? 26 : primary ? (down ? 191 : 226 + hover * 3) : (down ? 29 : 26 + hover * 2);
            using var fill = new LinearGradientBrush(bounds, Gray(top), Gray(bottom), 90f);
            g.FillPath(fill, outline);
            using var edge = new Pen(!c.Enabled ? Gray(57) : primary ? Color.White : Gray(74 + hover * 6));
            g.DrawPath(edge, outline);
        }
    }

    sealed class ThemedButton : Button
    {
        readonly Timer animation = new Timer { Interval = 16 };
        int hover, target;
        bool down;

        public ThemedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            Theme.Button(this);
            animation.Tick += delegate
            {
                hover += Math.Sign(target - hover);
                if (hover == target) animation.Stop();
                Invalidate();
            };
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            target = 8;
            animation.Start();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            target = 0;
            down = false;
            animation.Start();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            down = e.Button == MouseButtons.Left;
            base.OnMouseDown(e);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            down = false;
            base.OnMouseUp(e);
            if (!IsDisposed) Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) { down = false; target = hover = 0; animation.Stop(); }
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            Graphics g = e.Graphics;
            bool primary = Theme.IsPrimary(this);
            GlassDrawing.Surface(g, this, primary, hover, down);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            else if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(g, Text, Font, ClientRectangle,
                !Enabled ? Theme.TextMuted : primary ? Color.Black : Color.White, flags);
            if (Focused && ShowFocusCues && Width > 12 && Height > 12)
            {
                using var ring = GlassDrawing.Rounded(new Rectangle(4, 4, Width - 9, Height - 9), DeviceDpi * 7 / 96);
                using var pen = new Pen(primary ? Color.Black : Color.White) { DashStyle = DashStyle.Dot };
                g.DrawPath(pen, ring);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animation.Dispose();
            base.Dispose(disposing);
        }
    }

    sealed class ThemedComboBox : ComboBox
    {
        const int WmPaint = 0x000F;
        const int WmPrint = 0x0317;
        const int WmPrintClient = 0x0318;
        bool hover;

        public ThemedComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            Theme.Combo(this);
            Cursor = Cursors.Hand;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            ItemHeight = Theme.ComboHeight(this);
        }

        protected override void OnDropDown(EventArgs e)
        {
            int width = Width;
            foreach (object item in Items)
                width = Math.Max(width, TextRenderer.MeasureText(GetItemText(item), Font).Width +
                    28 * DeviceDpi / 96 + SystemInformation.VerticalScrollBarWidth);
            int maxWidth = Screen.FromControl(this).WorkingArea.Width;
            DropDownWidth = Math.Min(width, Math.Max(1, maxWidth));
            base.OnDropDown(e);
            Invalidate();
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

        protected override void WndProc(ref Message m)
        {
            // Let the native combo manage navigation and its accessibility tree.
            base.WndProc(ref m);
            if (!IsHandleCreated || Disposing || IsDisposed || DropDownStyle != ComboBoxStyle.DropDownList) return;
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
            if (Width < 3 || Height < 3) return;
            int U(int n) => n * DeviceDpi / 96;
            GlassDrawing.Surface(g, this, false, Enabled && hover ? 5 : 0, false);
            if (Focused && Enabled)
            {
                using var border = GlassDrawing.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), U(10));
                g.DrawPath(Pens.White, border);
            }
            Color ink = Enabled ? Theme.Text : Theme.TextMuted;
            using var arrow = new Pen(ink, Math.Max(1.3f, DeviceDpi / 72f)) { LineJoin = LineJoin.Round };
            int x = Width - U(16), y = Height / 2, dy = DroppedDown ? -U(2) : U(2);
            g.DrawLines(arrow, new[] { new Point(x - U(5), y - dy), new Point(x, y + dy), new Point(x + U(5), y - dy) });
            Rectangle text = new Rectangle(U(10), 0, Math.Max(0, Width - U(40)), Height);
            TextRenderer.DrawText(g, Text, Font, text, ink,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
