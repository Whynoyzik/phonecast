// Брандмауэр Windows: одно разрешение вместо отдельных запросов Windows для каждой программы.
//
// Без этого Windows при первом запуске показывает свой запрос отдельно для uxplay.exe и для adb.exe,
// причём по умолчанию отмечает только «частные сети»: если Wi‑Fi помечен как «общедоступная сеть»,
// телефон компьютер не увидит. Здесь правила создаются сразу для всех типов сетей — одним запросом
// контроля учётных записей (UAC).
using System;
using System.Collections.Generic;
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

#if TEST_BUILD
        /// <summary>Разрешает программе принимать подключения на одном порту TCP (страница замера задержки).</summary>
        public static bool AllowServer(string exePath, int port)
        {
            const string rule = "PhoneCast (замер задержки)";
            string commands = "netsh advfirewall firewall delete rule name=" + Quote(rule) + " & "
                + "netsh advfirewall firewall add rule name=" + Quote(rule) + " dir=in action=allow program=" + Quote(exePath)
                + " protocol=TCP localport=" + port + " enable=yes profile=any";
            try { return Proc.RunElevated(commands); }
            catch (Exception ex)
            {
                AppLog.Write("брандмауэр: разрешение для замера не выдано: " + AppLog.ErrorCode(ex));
                return false;
            }
        }
#endif

        /// <summary>
        /// Создаёт правила для перечисленных программ одним запуском с правами администратора.
        /// Возвращает false, если пользователь отказался в окне UAC или команда не выполнилась.
        /// </summary>
        public static bool Allow(string uxplayPath, string adbPath)
        {
            List<string> commands = new List<string>();
            if (uxplayPath != null && File.Exists(uxplayPath))
                AddProgram(commands, RuleIphone, uxplayPath, "");
            if (adbPath != null && File.Exists(adbPath))
                // adb принимает из сети только ответы на поиск телефона (mDNS, UDP); сам сервер adb слушает лишь этот компьютер.
                AddProgram(commands, RuleAndroid, adbPath, " protocol=UDP");
            if (commands.Count == 0) return true;
            try { return Proc.RunElevated(string.Join(" & ", commands.ToArray())); }
            catch (Exception ex)
            {
                // Отказ в окне UAC приходит сюда как Win32Exception «Операция отменена пользователем».
                AppLog.Write("брандмауэр: разрешение не выдано: " + AppLog.ErrorCode(ex));
                return false;
            }
        }

        /// <summary>
        /// Убирает прежние правила PhoneCast (только свои, по имени) и запрещающие правила, созданные
        /// запросом Windows, после чего добавляет разрешающее. Чужие правила этой же программы не трогаем.
        /// </summary>
        static void AddProgram(List<string> commands, string rule, string exePath, string extra)
        {
            commands.Add("netsh advfirewall firewall delete rule name=" + Quote(rule));
            // Запрещающее правило сильнее разрешающего: без его удаления добавление не даст доступа.
            // Удаляем только запрещающие и только по имени — не все правила программы подряд.
            foreach (string blocked in BlockRuleNames(exePath))
            {
                if (blocked == rule) continue;
                commands.Add("netsh advfirewall firewall delete rule name=" + Quote(blocked));
            }
            commands.Add("netsh advfirewall firewall add rule name=" + Quote(rule) + " dir=in action=allow program=" + Quote(exePath) + extra + " enable=yes profile=any");
        }

        /// <summary>
        /// Имена входящих запрещающих правил для программы. Windows создаёт такие правила, если в своём
        /// запросе нажать «Отмена»; удалять их нужно по имени, не задевая остальные правила.
        /// </summary>
        static List<string> BlockRuleNames(string exePath)
        {
            List<string> names = new List<string>();
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return names;
                object policy = Activator.CreateInstance(t);
                object rules = Get(policy, "Rules");
                foreach (object rule in (System.Collections.IEnumerable)rules)
                {
                    string app = Get(rule, "ApplicationName") as string;
                    if (app == null || !SamePath(app, exePath)) continue;
                    if ((int)Get(rule, "Direction") != 1) continue;   // 1 — входящие
                    if ((int)Get(rule, "Action") != 0) continue;      // 0 — запрет
                    string name = Get(rule, "Name") as string;
                    if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
                }
            }
            catch { }
            return names;
        }

        /// <summary>
        /// Значение в кавычках для командной строки cmd: пробелы и &amp;|&lt;&gt; внутри кавычек безопасны,
        /// а знак % раскрывается даже там — перед ним ставим ^. Кавычек в путях Windows не бывает,
        /// но на всякий случай удваиваем и их.
        /// </summary>
        static string Quote(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "\"\"").Replace("%", "^%") + "\"";
        }
    }
}
