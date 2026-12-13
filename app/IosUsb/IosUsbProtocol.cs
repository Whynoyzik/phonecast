#if IOS_USB_DEV
using System;
using System.Buffers.Binary;
using System.IO;

namespace PhoneCast
{
    // Входящие сообщения QuickTime. Формат внешнего заголовка описан в разделе 3
    // https://github.com/danielpaulus/quicktime_video_hack/blob/main/doc/technical_documentation.md
    // Экземпляр принадлежит одному потоку. При ошибке или переподключении создаём новый.
    internal sealed class IosUsbProtocol
    {
        internal enum Kind : uint { Ping = 0x70696E67, Sync = 0x73796E63, Asyn = 0x6173796E }
        // Пакет с полем длины доступен только на время вызова. Буфер используется повторно.
        internal delegate void PacketHandler(Kind kind, ReadOnlySpan<byte> packet);

        const int HeaderSize = 8;
        const int MaxSize = 16 * 1024 * 1024; // Локальный предел памяти на пакет.
        byte[] buffer = new byte[HeaderSize];
        int used;
        int target = HeaderSize;
        Kind kind;

        internal void Feed(ReadOnlySpan<byte> input, PacketHandler receive)
        {
            while (!input.IsEmpty)
            {
                int count = Math.Min(target - used, input.Length);
                input[..count].CopyTo(buffer.AsSpan(used));
                used += count;
                input = input[count..];
                if (used < target) return;

                if (target == HeaderSize)
                {
                    // Длина включает саму длину и сигнатуру, обе записаны little-endian.
                    uint length = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
                    kind = (Kind)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4));
                    bool valid = kind switch
                    {
                        Kind.Ping => length == 16,
                        Kind.Sync => length >= 28, // часы, подтип, идентификатор запроса
                        Kind.Asyn => length >= 20, // часы и подтип
                        _ => false
                    };
                    if (!valid || length > MaxSize)
                        throw new InvalidDataException("Недопустимый заголовок QuickTime.");
                    target = (int)length;
                    if (target > buffer.Length)
                        Array.Resize(ref buffer, Math.Min(MaxSize, Math.Max(target, 2 * buffer.Length)));
                    continue;
                }

                receive(kind, buffer.AsSpan(0, used));
                used = 0;
                target = HeaderSize;
            }
        }

        internal void Complete()
        {
            if (used != 0) throw new InvalidDataException("Неполный пакет QuickTime.");
        }

        internal static string SelfTest()
        {
            // Синтетические пакеты. Тело ASYN здесь произвольно, это не видеокадр.
            byte[] data = Convert.FromHexString(
                "10000000676E69700000000001000000" +
                "1C000000636E79730100000000000000656D69740200000000000000" +
                "180000006E79736101000000000000006465656601020304");
            Kind[] expected = { Kind.Ping, Kind.Sync, Kind.Asyn };
            int[] offsets = { 0, 16, 44, 68 };
            for (int step = 1; step <= data.Length; step++)
            {
                var parser = new IosUsbProtocol();
                int index = 0;
                void Check(Kind type, ReadOnlySpan<byte> packet)
                {
                    if (index >= expected.Length || type != expected[index] ||
                        !packet.SequenceEqual(data.AsSpan(offsets[index], offsets[index + 1] - offsets[index])))
                        throw new InvalidOperationException("Ошибка сборки пакетов QuickTime.");
                    index++;
                }
                for (int i = 0; i < data.Length; i += step)
                    parser.Feed(data.AsSpan(i, Math.Min(step, data.Length - i)), Check);
                parser.Complete();
                if (index != expected.Length) throw new InvalidOperationException("Потерян пакет QuickTime.");
            }

            foreach (string hex in new[] { "1000", "10000000676E697000", "00000000676E6970",
                "1000000000000000", "1B000000636E7973", "130000006E797361",
                "010000016E797361", "FFFFFFFF6E797361" })
            {
                var parser = new IosUsbProtocol();
                try
                {
                    parser.Feed(Convert.FromHexString(hex), (_, _) =>
                        throw new InvalidOperationException("Передан повреждённый пакет QuickTime."));
                    // Некорректный заголовок должен быть отвергнут сразу, без ожидания тела.
                    if (hex.Length != 2 * HeaderSize) parser.Complete();
                }
                catch (InvalidDataException) { continue; }
                throw new InvalidOperationException("Не обнаружено повреждение пакета QuickTime.");
            }
            return "Проверка тестовых пакетов QuickTime пройдена.";
        }
    }
}
#endif
