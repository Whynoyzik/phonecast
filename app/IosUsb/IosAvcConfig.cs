#if IOS_USB_DEV
using System;
using System.Buffers.Binary;
using System.IO;

namespace PhoneCast
{
    internal static class IosAvcConfig
    {
        // Содержимое avcC без размера и имени контейнера. IosAvcc читает длины NAL по 4 байта.
        internal static byte[] ParameterSets(ReadOnlySpan<byte> avcC)
        {
            if (avcC.Length < 7 || avcC.Length > 1024 * 1024 || avcC[0] != 1 ||
                avcC[4] != 0xff || (avcC[5] & 0xe0) != 0xe0)
                throw new InvalidDataException("Повреждён заголовок avcC или не поддерживается длина NAL.");

            int spsCount = avcC[5] & 31;
            ReadOnlySpan<byte> rest = avcC[6..];
            using var output = new MemoryStream(avcC.Length);
            ReadSets(ref rest, spsCount, 7, output);
            if (rest.IsEmpty) throw new InvalidDataException("Отсутствует число PPS.");
            int ppsCount = rest[0];
            rest = rest[1..];
            ReadSets(ref rest, ppsCount, 8, output);

            // Некоторые кодировщики опускают расширение даже для High Profile.
            if (!rest.IsEmpty)
            {
                if (avcC[1] is not (100 or 110 or 122 or 144 or 244) || rest.Length < 4 ||
                    (rest[0] & 0xfc) != 0xfc || (rest[1] & 0xf8) != 0xf8 || (rest[2] & 0xf8) != 0xf8)
                    throw new InvalidDataException("Недопустимое расширение avcC.");
                int extCount = rest[3];
                rest = rest[4..];
                if (extCount > 0) ReadSets(ref rest, extCount, 13, output);
                if (!rest.IsEmpty) throw new InvalidDataException("Лишние данные после расширения avcC.");
            }
            return output.ToArray();
        }

        static void ReadSets(ref ReadOnlySpan<byte> rest, int count, int kind, MemoryStream output)
        {
            if (count == 0) throw new InvalidDataException("Нет обязательного набора параметров H.264.");
            for (int i = 0; i < count; i++)
            {
                if (rest.Length < 2) throw new InvalidDataException("Неполная длина параметра avcC.");
                int size = BinaryPrimitives.ReadUInt16BigEndian(rest);
                rest = rest[2..];
                if (size < 2 || size > rest.Length || (rest[0] & 0x9f) != kind)
                    throw new InvalidDataException("Неверная длина или тип параметра avcC.");
                output.Write("\0\0\0\u0001"u8);
                output.Write(rest[..size]);
                rest = rest[size..];
            }
        }

        internal static void SelfTest()
        {
            const string baseline = "0142001EFFE100046742001E01000268AB";
            const string high = "0164001FFFE100046764001F01000268AB";
            static void Check(string input, string expected)
            {
                if (!ParameterSets(Convert.FromHexString(input)).AsSpan().SequenceEqual(Convert.FromHexString(expected)))
                    throw new InvalidOperationException("Ошибка извлечения параметров H.264 из avcC.");
            }
            Check(baseline, "000000016742001E0000000168AB");
            Check("0142001EFFE200046742001E00046742001F02000268AB000268AC",
                  "000000016742001E000000016742001F0000000168AB0000000168AC");
            Check(high + "FDF8F800", "000000016764001F0000000168AB");
            Check(high + "FDF8F80100026D80", "000000016764001F0000000168AB000000016D80");

            foreach (string input in new[] { "", baseline[..12], "02" + baseline[2..],
                baseline.Replace("FFE1", "FDE1"), baseline.Replace("FFE1", "FFE0"),
                baseline.Replace("0004", "FFFF"), baseline.Replace("0004", "0000"),
                baseline.Replace("0467", "0468"), baseline.Replace("0268", "02E8"),
                baseline[..^10], baseline[..^10] + "00", baseline[..^2], baseline + "00",
                high + "FDF8F8", high + "FDF8F801", high + "FDF8F80000" })
            {
                try { ParameterSets(Convert.FromHexString(input)); }
                catch (InvalidDataException) { continue; }
                throw new InvalidOperationException("Не обнаружено повреждение avcC.");
            }
        }
    }
}
#endif
