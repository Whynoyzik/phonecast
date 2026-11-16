// Брандмауэр Windows: одно разрешение вместо отдельных запросов Windows для каждой программы.
//
// Без этого Windows при первом запуске показывает свой запрос отдельно для uxplay.exe и для adb.exe,
// причём по умолчанию отмечает только «частные сети»: если Wi‑Fi помечен как «общедоступная сеть»,
// телефон компьютер не увидит. Здесь правила создаются сразу для всех типов сетей — одним запросом
// контроля учётных записей (UAC).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace PhoneCast
{
    static class Firewall
    {
        const string RuleIphone = "PhoneCast (iPhone, AirPlay)";
        const string RuleAndroid = "PhoneCast (Android, поиск телефона)";

        /// <summary>
        /// Есть ли включённое разрешающее входящее правило для программы и нет ли запрещающего
        /// (запрещающее Windows создаёт, если в её запросе нажать «Отмена», и оно сильнее разрешающего).
        /// Чтение правил не требует прав администратора. При любой ошибке считаем, что правила нет.
        /// </summary>
        public static bool IsAllowed(string exePath)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return false;
                object policy = Activator.CreateInstance(t);
                object rules = Get(policy, "Rules");
                int profiles = 0;   // 1 — доменная сеть, 2 — частная, 4 — общедоступная
                foreach (object rule in (System.Collections.IEnumerable)rules)
                {
                    string app = Get(rule, "ApplicationName") as string;
                    if (app == null || !SamePath(app, exePath)) continue;
                    if (!(bool)Get(rule, "Enabled")) continue;
                    if ((int)Get(rule, "Direction") != 1) continue;       // 1 — входящие
                    if ((int)Get(rule, "Action") == 0) return false;       // 0 — запрет
                    profiles |= (int)Get(rule, "Profiles");
                }
                // Разрешение должно покрывать тип сети, к которой компьютер подключён сейчас: Wi‑Fi часто помечен
                // как «общедоступная сеть», а запрос самой Windows по умолчанию разрешает только частные.
                int current = (int)Get(policy, "CurrentProfileTypes");
                return profiles != 0 && (profiles & current) == current;
            }
            catch { return false; }
        }

        static object Get(object o, string name)
        {
            return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null);
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>Разрешает программе принимать подключения на одном порту TCP (страница замера задержки).</summary>
        public static bool AllowServer(string exePath, int port)
        {
            const string rule = "PhoneCast (замер задержки)";
            string commands = "netsh advfirewall firewall delete rule name=\"" + rule + "\" & "
                + "netsh advfirewall firewall add rule name=\"" + rule + "\" dir=in action=allow program=\"" + exePath
                + "\" protocol=TCP localport=" + port + " enable=yes profile=any";
            try
            {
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
            catch (Exception ex)
            {
                AppLog.Write("брандмауэр: разрешение для замера не выдано: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Создаёт правила для перечисленных программ одним запуском с правами администратора.
        /// Возвращает false, если пользователь отказался в окне UAC или команда не выполнилась.
        /// </summary>
        public static bool Allow(string uxplayPath, string adbPath)
        {
            List<string> commands = new List<string>();
            if (uxplayPath != null && File.Exists(uxplayPath))
            {
                // Сначала убираем все старые правила этой программы, в том числе запрещающие.
                commands.Add("netsh advfirewall firewall delete rule name=all program=\"" + uxplayPath + "\"");
                commands.Add("netsh advfirewall firewall add rule name=\"" + RuleIphone + "\" dir=in action=allow program=\"" + uxplayPath + "\" enable=yes profile=any");
            }
            if (adbPath != null && File.Exists(adbPath))
            {
                // adb принимает из сети только ответы на поиск телефона (mDNS, UDP); сам сервер adb слушает лишь этот компьютер.
                commands.Add("netsh advfirewall firewall delete rule name=all program=\"" + adbPath + "\"");
                commands.Add("netsh advfirewall firewall add rule name=\"" + RuleAndroid + "\" dir=in action=allow program=\"" + adbPath + "\" protocol=UDP enable=yes profile=any");
            }
            if (commands.Count == 0) return true;
            try
            {
                // cmd /c "команда1 & команда2": внешняя пара кавычек нужна из-за кавычек внутри команд.
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + string.Join(" & ", commands.ToArray()) + "\"");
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
            catch (Exception ex)
            {
                // Отказ в окне UAC приходит сюда как Win32Exception «Операция отменена пользователем».
                AppLog.Write("брандмауэр: разрешение не выдано: " + ex.Message);
                return false;
            }
        }
    }
}
