// Общие мелочи, которые нужны нескольким частям программы: запуск внешних программ и оформление окон.
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace PhoneCast
{
    static class Proc
    {
        /// <summary>Запуск без окна, с перехватом вывода в UTF-8 (uxplay, scrcpy, adb).</summary>
        public static ProcessStartInfo Captured(string exe, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            return psi;
        }

        /// <summary>
        /// Выполняет команды cmd с правами администратора (один запрос UAC) и ждёт их до 20 секунд.
        /// Возвращает false, если запуск не состоялся; отказ в окне UAC приходит исключением Win32Exception.
        /// </summary>
        public static bool RunElevated(string commands)
        {
            // cmd /c "команда1 & команда2": внешняя пара кавычек нужна из-за кавычек внутри команд.
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + commands + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                if (p == null) return false;
                p.WaitForExit(20000);
            }
            return true;
        }
    }

    static class Ui
    {
        /// <summary>Единый вид вспомогательных окон: заголовок, шрифт, фиксированный размер, по центру родителя.</summary>
        public static void Dialog(Form f, string title)
        {
            f.Text = title;
            f.Font = new Font("Segoe UI", 9.5f);
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.StartPosition = FormStartPosition.CenterParent;
        }
    }
}
