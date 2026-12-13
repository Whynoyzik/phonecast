#if IOS_USB_DEV
using System;
using System.IO;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection.PortableExecutable;
using System.Collections.Generic;

namespace PhoneCast
{
    // Проверяем системные файлы как данные. Нет загрузки DLL, вызовов usb_init или usb_open.
    internal static class LibUsbFiles
    {
        static readonly string[] Required = {
            "usb_init", "usb_find_busses", "usb_find_devices", "usb_get_busses", "usb_open",
            "usb_close", "usb_get_descriptor", "usb_control_msg", "usb_set_configuration",
            "usb_claim_interface", "usb_set_altinterface", "usb_bulk_read", "usb_bulk_write",
            "usb_release_interface"
        };

        static bool CheckExports(string dll)
        {
            using var stream = File.OpenRead(dll);
            using var image = new PEReader(stream);
            if (image.PEHeaders.CoffHeader.Machine != Machine.Amd64) return false;
            var exports = image.PEHeaders.PEHeader.ExportTableDirectory;
            if (exports.Size < 40) return false;
            var table = image.GetSectionData(exports.RelativeVirtualAddress).GetReader();
            table.Offset = 24;
            int count = table.ReadInt32();
            table.ReadInt32(); // AddressOfFunctions
            if (count < Required.Length || count > 4096) return false;
            var names = image.GetSectionData(table.ReadInt32()).GetReader();
            var missing = new HashSet<string>(Required, StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                var name = image.GetSectionData(names.ReadInt32()).GetReader();
                int length = name.IndexOf(0);
                if (length is > 0 and < 128) missing.Remove(name.ReadUTF8(length));
            }
            return missing.Count == 0;
        }

        internal static string Inspect()
        {
            var dll = Path.Combine(Environment.SystemDirectory, "libusb0.dll");
            var sys = Path.Combine(Environment.SystemDirectory, "drivers", "libusb0.sys");
            try
            {
                if (!File.Exists(sys) || !File.Exists(dll)) return "Файлы libusb0.sys и libusb0.dll не найдены в полном составе.";
                if (!CheckExports(dll)) return "В libusb0.dll не найдены требуемые функции x64.";
                string version = FileVersionInfo.GetVersionInfo(sys).FileVersion;
                if (string.IsNullOrEmpty(version) || FileVersionInfo.GetVersionInfo(dll).FileVersion != version)
                    return "Версии libusb0.sys и libusb0.dll отличаются или неизвестны.";
                return $"libusb0 {version} · x64 · найдены все {Required.Length} функций DLL";
            }
            catch (Exception ex) when (ex is IOException or BadImageFormatException or
                UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                return "Проверка системных файлов libusb0 недоступна.";
            }
        }
    }

    // ABI usb_bulk_read / usb_bulk_write из lusb0_usb.h. Дескриптор принадлежит вызывающей
    // стороне и должен оставаться открытым до завершения обмена. Устройство здесь не открывается.
    internal sealed class LibUsbBulk
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Operation(nint device, int endpoint,
            [In, Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] byte[] buffer,
            int size, int timeoutMs);

        readonly nint handle;
        readonly Operation read, write;

        internal LibUsbBulk(nint handle, Operation read, Operation write)
        {
            if (handle == 0 || handle == -1) throw new ArgumentException(nameof(handle));
            this.handle = handle;
            this.read = read ?? throw new ArgumentNullException(nameof(read));
            this.write = write ?? throw new ArgumentNullException(nameof(write));
        }

        internal int Transfer(byte endpoint, byte[] payload, int timeoutMs)
        {
            if ((endpoint & 0x70) != 0 || (endpoint & 15) == 0 || payload.Length == 0 ||
                timeoutMs is < 1 or > 5000) throw new InvalidDataException("Параметры обмена libusb0.");
            Operation operation = (endpoint & 0x80) != 0 ? read : write;
            return operation(handle, endpoint, payload, payload.Length, timeoutMs);
        }
    }

    // Внешний владелец интерфейса передаёт ограниченные по времени операции bulk.
    // В Dev 5 к ним подключается только имитатор. Один объект на одно подключение.
    internal sealed class IosBulkSession
    {
        internal delegate int Transfer(byte endpoint, byte[] bytes, int timeoutMs);
        readonly IosUsbProtocol framing = new();
        readonly IosFeed video;
        readonly Transfer write;
        readonly byte input, output;
        readonly byte[] receive = new byte[65536];
        byte[] need;
        bool ping, ended;
        ulong hostClock;

        internal IosBulkSession(byte[][] configs, byte active, byte claimed, byte alternate, Transfer write, Action<byte[]> send)
        {
            var av = IosUsbDescriptors.FindVideo(configs) ?? throw new InvalidDataException("Нет FF/2A.");
            if (av.Configuration != active || av.Interface != claimed || av.Alternate != alternate)
                throw new InvalidDataException("Выбран другой интерфейс USB.");
            input = av.Input;
            output = av.Output;
            this.write = write;
            video = new IosFeed(send);
        }

        void Reply(byte[] data)
        {
            if (write(output, data, 500) != data.Length) throw new IOException("Неполная запись USB.");
        }

        void Packet(IosUsbProtocol.Kind kind, ReadOnlySpan<byte> packet)
        {
            if (kind == IosUsbProtocol.Kind.Ping)
            {
                if (need != null) throw new InvalidDataException("Сеанс перезапущен.");
                Reply(Convert.FromHexString("10000000676E69700000000001000000"));
                ping = true;
                return;
            }
            if (!ping) throw new InvalidDataException("Ожидался PING.");
            var tag = packet[16..20];
            if (kind == IosUsbProtocol.Kind.Sync && tag.SequenceEqual("prvc"u8))
            {
                if (packet.Length < 36 || need != null) throw new InvalidDataException("Ошибка CVRP.");
                ulong clock = BinaryPrimitives.ReadUInt64LittleEndian(packet[28..]);
                if (clock == 0 || clock > ulong.MaxValue - 0x1000AF) throw new InvalidDataException("Нет часов видео.");
                hostClock = clock + 0x1000AF;
                need = Convert.FromHexString("140000006E79736100000000000000006465656E");
                packet[28..36].CopyTo(need.AsSpan(8));
                Reply(need);
                byte[] response = new byte[28];
                response[0] = 28;
                "ylpr"u8.CopyTo(response.AsSpan(4));
                packet[20..28].CopyTo(response.AsSpan(8));
                BinaryPrimitives.WriteUInt64LittleEndian(response.AsSpan(20), hostClock);
                Reply(response);
                return;
            }
            if (kind == IosUsbProtocol.Kind.Asyn && tag.SequenceEqual("deef"u8))
            {
                if (need == null || BinaryPrimitives.ReadUInt64LittleEndian(packet[8..]) != hostClock)
                    throw new InvalidDataException("Пакет другого видеосеанса.");
                video.Receive(kind, packet);
                Reply(need);
                return;
            }
            throw new InvalidDataException("Пакет вне тестового профиля USB.");
        }

        internal void ReadOnce(Transfer read)
        {
            if (ended) throw new InvalidOperationException();
            try
            {
                int n = read(input, receive, 500);
                if (n <= 0 || n > receive.Length) throw new IOException("Ошибка чтения USB.");
                framing.Feed(receive.AsSpan(0, n), Packet);
            }
            catch { ended = true; throw; }
        }

        internal int Finish()
        {
            if (ended) throw new InvalidOperationException();
            ended = true;
            framing.Complete();
            return video.Frames;
        }
    }
}
#endif
