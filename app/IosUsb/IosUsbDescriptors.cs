#if IOS_USB_DEV
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace PhoneCast
{
    // Вход: полные массивы байтов дескрипторов конфигурации одного устройства.
    // Результат содержит bConfigurationValue, а не порядковый номер в массиве.
    internal static class IosUsbDescriptors
    {
        static InvalidDataException Bad() => new("Повреждён USB-дескриптор конфигурации.");
        static InvalidDataException Ambiguous() => new("Невозможно однозначно выбрать видеоканал USB.");

        internal static (byte Configuration, byte Interface, byte Alternate, byte Input, byte Output)?
            FindVideo(byte[][] configs)
        {
            ArgumentNullException.ThrowIfNull(configs);
            if (configs.Length > 255) throw Bad();
            var values = new HashSet<byte>();
            (byte, byte, byte, byte, byte)? match = null;
            foreach (byte[] bytes in configs)
            {
                ReadOnlySpan<byte> data = bytes;
                if (data.Length < 9 || data[0] != 9 || data[1] != 2 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) != data.Length ||
                    data[4] == 0 || data[5] == 0 || !values.Add(data[5])) throw Bad();

                byte configuration = data[5], expected = data[4];
                var settings = new HashSet<(byte, byte)>();
                var defaults = new HashSet<byte>();
                var owners = new Dictionary<byte, byte>();
                var endpoints = new HashSet<byte>();
                byte number = 0, alternate = 0, input = 0, output = 0;
                int declared = -1;
                bool video = false;

                void FinishInterface()
                {
                    if (declared < 0) return;
                    if (declared != endpoints.Count) throw Bad();
                    // У нулевой альтернативы могут отсутствовать конечные точки.
                    if (!video || declared == 0) return;
                    if (input == 0 || output == 0) throw Bad();
                    if (match.HasValue) throw Ambiguous();
                    match = (configuration, number, alternate, input, output);
                }

                data = data[9..];
                while (!data.IsEmpty)
                {
                    if (data.Length < 2 || data[0] < 2 || data[0] > data.Length) throw Bad();
                    var item = data[..data[0]];
                    data = data[item.Length..];
                    switch (item[1])
                    {
                        case 2: throw Bad(); // Вложенная конфигурация
                        case 4: // Интерфейс и одна его альтернатива
                            FinishInterface();
                            if (item.Length != 9) throw Bad();
                            number = item[2];
                            alternate = item[3];
                            declared = item[4];
                            if (!settings.Add((number, alternate))) throw Bad();
                            if (alternate == 0) defaults.Add(number);
                            else if (!defaults.Contains(number)) throw Bad();
                            video = item[5] == 0xff && item[6] == 0x2a;
                            endpoints.Clear();
                            input = output = 0;
                            break;
                        case 5: // Конечная точка
                            if (declared < 0 || item.Length < 7 || (video && item.Length != 7)) throw Bad();
                            byte address = item[2];
                            if ((address & 0x70) != 0 || (address & 15) == 0 || !endpoints.Add(address)) throw Bad();
                            // Одна и та же точка допустима в разных альтернативах одного интерфейса.
                            if (owners.TryGetValue(address, out byte owner) && owner != number) throw Bad();
                            owners[address] = number;
                            if (!video || (item[3] & 3) != 2) break; // Только bulk
                            ushort packet = BinaryPrimitives.ReadUInt16LittleEndian(item[4..]);
                            if (packet == 0 || packet > 1024) throw Bad();
                            if ((address & 0x80) != 0)
                            {
                                if (input != 0) throw Ambiguous();
                                input = address;
                            }
                            else
                            {
                                if (output != 0) throw Ambiguous();
                                output = address;
                            }
                            break;
                        // Дескрипторы конкретного класса и USB SuperSpeed пропускаем по bLength.
                    }
                }
                FinishInterface();
                if (defaults.Count != expected) throw Bad();
            }
            return match;
        }

        internal static void SelfTest()
        {
            byte[] mux = Convert.FromHexString("0902200001020080320904000002FFFE02000705810200020007050202000200");
            byte[] av = Convert.FromHexString("0902200001050080320904000002FF2AFF000705860200020007050502000200");
            // Два интерфейса, FF/FD не является видеоканалом. В активной альтернативе OUT идёт первой.
            byte[] alt = Convert.FromHexString("0902350002070080320904000000FFFD00000904010000FF2AFF00" +
                "0904010102FF2AFF000324000705030200020007058402000200");
            if (FindVideo([]) != null || FindVideo([mux]) != null ||
                FindVideo([mux, av]) != (5, 0, 0, 0x86, 5) || FindVideo([alt, mux]) != (7, 1, 1, 0x84, 3))
                throw new InvalidOperationException("Ошибка выбора видеоканала USB.");

            static void Reject(params byte[][] data)
            {
                try { FindVideo(data); }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Принята неверная или неоднозначная конфигурация USB.");
            }
            Reject(av, alt);
            Reject(av, av);
            Reject(av, mux[..^1]); // Проверяется и хвост после уже найденного канала.
            for (int length = 0; length < av.Length; length++) Reject(av[..length]);
            foreach (var (index, value) in new (int, byte)[]
            {
                (0, 8), (1, 1), (2, 31), (4, 2), (5, 0), (9, 0), (9, 1), (9, 10), (12, 1),
                (13, 3), (18, 6), (20, 0x80), (20, 0x96), (21, 3), (23, 0), (25, 8), (27, 0x86), (27, 0x87)
            })
            {
                byte[] broken = (byte[])av.Clone();
                broken[index] = value;
                Reject(broken);
            }
        }
    }
}
#endif
