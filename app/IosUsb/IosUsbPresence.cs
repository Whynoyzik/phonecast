#if IOS_USB_DEV
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PhoneCast
{
    // Только список присутствующих узлов Windows. Не открываем устройство и не сохраняем ID.
    internal static class IosUsbPresence
    {
        const uint PresentUsb = 0x100 | 1; // CM_GETIDLIST_FILTER_PRESENT | ENUMERATOR
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, uint size, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_Child(out uint child, uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_DevNode_Registry_PropertyW(uint node, uint property, out uint type,
            [Out] char[] buffer, ref uint bytes, uint flags);

        internal static string Pairing(string serial)
        {
            // Локально проверяем атрибуты только одного файла, не читаем содержимое.
            if (serial.Length == 25 && serial[8] == '-') serial = serial.Remove(8, 1);
            if (serial.Length != 24 || !Array.TrueForAll(serial.ToCharArray(), Uri.IsHexDigit))
                return "Сопряжение проверить не удалось.";
            string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (root.Length == 0) return "Данные о сопряжении недоступны.";
            try
            {
                var attrs = File.GetAttributes(Path.Combine(root, "Apple", "Lockdown", serial.Insert(8, "-") + ".plist"));
                if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
                    return "Запись сопряжения найдена.";
            }
            catch (FileNotFoundException) { return "На ПК не найдена запись сопряжения для этого устройства."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            return "Данные о сопряжении недоступны.";
        }

        const uint Service = 5, UpperFilters = 0x12, LowerFilters = 0x13;
        const uint Started = 8, HasProblem = 0x400;

        // null означает ошибку чтения. Отсутствие значения у фильтра — пустой список.
        static string Property(uint node, uint key)
        {
            char[] chars = new char[2048];
            uint size = (uint)chars.Length * 2;
            uint code = CM_Get_DevNode_Registry_PropertyW(node, key, out uint type, chars, ref size, 0);
            if (code == 0x25) return ""; // CR_NO_SUCH_VALUE
            if (code != 0 || type != (key == Service ? 1u : 7u) || size % 2 != 0 || size > chars.Length * 2)
                return null;
            return new string(chars, 0, (int)size / 2).TrimEnd('\0');
        }

        static bool Libusb(string name) => string.Equals(name, "libusb0", StringComparison.OrdinalIgnoreCase);
        static bool HasLibusb(string filters) => filters != null && Array.Exists(filters.Split('\0'), Libusb);

        static string DriverSummary(uint status, uint problem, string service, string upper, string lower,
            Func<string> appleInterfaces)
        {
            string driver = Libusb(service) ? "libusb0" :
                string.Equals(service, "usbccgp", StringComparison.OrdinalIgnoreCase) ? "USBCCGP" :
                string.IsNullOrEmpty(service) ? "не определён" : "другой";
            string state = (status & HasProblem) != 0
                ? (problem == 22 ? "узел отключён" : $"код ошибки {problem}")
                : (status & Started) != 0 ? "узел запущен" : "узел не запущен";
            string result = $"Apple USB · основной драйвер {driver} · {state}";
            bool high = HasLibusb(upper), low = HasLibusb(lower);
            if (high || low)
                result += "\r\nlibusb0 указан как " + (high && low ? "верхний и нижний" : high ? "верхний" : "нижний") + " фильтр.";
            else if (upper == null || lower == null)
                result += "\r\nСведения о фильтрах устройства неполны.";
            else if (Libusb(service))
                result += (upper.Length == 0 && lower.Length == 0)
                    ? "\r\nФильтры узла не заданы."
                    : "\r\nУ родительского узла есть дополнительные фильтры.";

            // При прямой привязке libusb0 наличие дочерних узлов USBCCGP не требуется.
            if (!Libusb(service) && (status & (Started | HasProblem)) == Started)
                result += "\r\n" + appleInterfaces();
            return result;
        }

        static string Parent(string id)
        {
            if (CM_Locate_DevNodeW(out uint node, id, 0) != 0 ||
                CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) != 0)
                return "Состояние устройства Apple в Windows неизвестно.";
            return DriverSummary(status, problem, Property(node, Service), Property(node, UpperFilters),
                Property(node, LowerFilters), () => Interfaces(node));
        }

        // Классы присутствующих дочерних устройств по данным PnP, без запросов к USB.
        static string Interfaces(uint parent)
        {
            const string unknown = "Данные об интерфейсах USB неполны.";
            if (CM_Get_Child(out uint child, parent, 0) != 0) return unknown;
            bool mux = false, av = false;
            char[] buffer = new char[2048];
            for (int i = 0; i < 64; i++)
            {
                uint bytes = (uint)buffer.Length * 2;
                if (CM_Get_DevNode_Registry_PropertyW(child, 3, out uint type, buffer, ref bytes, 0) != 0 || type != 7)
                    return unknown;
                string list = new string(buffer, 0, (int)bytes / 2);
                mux |= list.Contains(@"USB\Class_FF&SubClass_FE", StringComparison.OrdinalIgnoreCase);
                av |= list.Contains(@"USB\Class_FF&SubClass_2A", StringComparison.OrdinalIgnoreCase);
                uint code = CM_Get_Sibling(out uint next, child, 0);
                if (code == 0x0d) // CR_NO_SUCH_DEVNODE
                {
                    if (av) return "Виден интерфейс FF/2A. Получение видео не проверялось.";
                    return (mux ? "USBMux доступен в Windows. " : "") + "Видеоинтерфейс FF/2A не виден.";
                }
                if (code != 0) return unknown;
                child = next;
            }
            return unknown;
        }

        internal static string Describe(string[] ids)
        {
            const string vendor = @"USB\VID_05AC&PID_";
            int mobile = 0;
            string selected = null;
            bool apple = false;
            foreach (string id in ids)
            {
                if (!id.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)) continue;
                apple = true;
                // Отбрасываем дочерние интерфейсы составных устройств. PID не доказывает модель.
                if (id.Length > vendor.Length + 4 && id[vendor.Length + 4] == '\\'
                    && ushort.TryParse(id.AsSpan(vendor.Length, 4), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out ushort pid)
                    && pid >= 0x1290 && pid <= 0x12ff && pid is not (0x12a7 or 0x12af or 0x12b0)) { mobile++; selected = id; }
            }
            if (mobile > 1) return "Windows видит несколько мобильных устройств Apple по USB.";
            if (mobile == 1)
                return Parent(selected) + "\r\n" + Pairing(selected[(vendor.Length + 5)..]);
            if (apple) return "Windows видит устройство Apple по USB. Определить, что это iPhone, не удалось.";
            return "В списке USB-устройств Windows сейчас нет устройств Apple.";
        }

        internal static void SelfTest()
        {
            static string Unexpected() => throw new InvalidOperationException("Лишний запрос интерфейсов PnP.");
            static void Expect(string actual, string part)
            {
                if (!actual.Contains(part, StringComparison.Ordinal))
                    throw new InvalidOperationException("Ошибка проверки состояния USB-драйвера.");
            }
            string direct = DriverSummary(Started, 0, "LIBUSB0", "", "", Unexpected);
            Expect(direct, "основной драйвер libusb0");
            Expect(direct, "Фильтры узла не заданы");
            Expect(DriverSummary(Started, 0, "libusb0", "", "AppleLowerFilter", Unexpected), "дополнительные");
            Expect(DriverSummary(Started, 0, "libusb0", null, "", Unexpected), "неполны");
            string filtered = DriverSummary(Started, 0, "usbccgp", "WUDFRd\0libusb0", "", () => "USBMux");
            Expect(filtered, "основной драйвер USBCCGP");
            Expect(filtered, "верхний фильтр");
            Expect(filtered, "USBMux");
            Expect(DriverSummary(Started, 0, "usbccgp", "", "libusb0", () => "USBMux"), "нижний фильтр");
            Expect(DriverSummary(HasProblem, 22, "libusb0", "", "", Unexpected), "узел отключён");
            Expect(DriverSummary(HasProblem | Started, 10, "usbccgp", "", "", Unexpected), "код ошибки 10");
            Expect(DriverSummary(0, 0, null, "", "", Unexpected), "не определён");
            Expect(DriverSummary(0, 0, "other", "", "", Unexpected), "не запущен");
            Expect(Describe(Array.Empty<string>()), "нет устройств Apple");
        }

        internal static string Read() => Snapshot().description;
        internal static (string description,string fingerprint) Snapshot()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (CM_Get_Device_ID_List_SizeW(out uint size, "USB", PresentUsb) != 0 || size == 0 || size > 4194304) break;
                char[] list = new char[size];
                uint code = CM_Get_Device_ID_ListW("USB", list, size, PresentUsb);
                if (code == 0)
                {
                    var all=new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                    const string prefix=@"USB\VID_05AC&PID_12A8\";
                    var phones=Array.FindAll(all,id=>id.StartsWith(prefix,StringComparison.OrdinalIgnoreCase));
                    string hash=phones.Length==0 ? "" : phones.Length==1 && phones[0].Length>prefix.Length ?
                        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(phones[0].ToUpperInvariant()))) : null;
                    return (Describe(all),hash);
                }
                if (code != 0x1a) break; // CR_BUFFER_SMALL при изменении списка
            }
            return ("Список USB-устройств Windows недоступен. Состояние подключения неизвестно.",null);
        }
    }
}
#endif
