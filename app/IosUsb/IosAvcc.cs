#if IOS_USB_DEV
using System;
using System.Buffers.Binary;
using System.IO;

namespace PhoneCast
{
    // Один полный образец H.264 с четырёхбайтовыми длинами NAL в сетевом порядке.
    // SPS/PPS из отдельной конфигурации avcC при необходимости подаёт вызывающий код.
    internal static class IosAvcc
    {
        internal static byte[] ToAnnexB(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty || data.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Недопустимый размер образца H.264.");

            // Длина и стартовый код занимают по 4 байта. Исходный буфер принадлежит парсеру.
            byte[] output = data.ToArray();
            Span<byte> rest = output;
            while (!rest.IsEmpty)
            {
                if (rest.Length < 4)
                    throw new InvalidDataException("Неполная длина NAL.");
                uint size = BinaryPrimitives.ReadUInt32BigEndian(rest);
                if (size == 0 || size > (uint)(rest.Length - 4))
                    throw new InvalidDataException("Некорректная длина NAL.");
                if ((rest[4] & 0x80) != 0)
                    throw new InvalidDataException("Установлен запрещённый бит NAL.");

                BinaryPrimitives.WriteUInt32BigEndian(rest, 1);
                rest = rest[(4 + (int)size)..];
            }
            return output;
        }

        internal static void SelfTest()
        {
            static void Check(string avcc, string annexB)
            {
                byte[] input = Convert.FromHexString(avcc);
                byte[] result = ToAnnexB(input);
                if (!result.AsSpan().SequenceEqual(Convert.FromHexString(annexB)) ||
                    !input.AsSpan().SequenceEqual(Convert.FromHexString(avcc)))
                    throw new InvalidOperationException("Ошибка преобразования NAL в Annex B.");
            }

            Check("000000026580", "000000016580");
            Check("000000046742001E0000000268AB00000006650000030180",
                  "000000016742001E0000000168AB00000001650000030180");

            foreach (string hex in new[] { "", "00", "000000", "00000000", "00000002", "0000000265",
                "FFFFFFFF65", "0000000180", "00000002658000", "0000000265800000000368" })
            {
                try { ToAnnexB(Convert.FromHexString(hex)); }
                catch (InvalidDataException) { continue; }
                throw new InvalidOperationException("Не обнаружено повреждение образца H.264.");
            }
        }
    }
}
#endif
