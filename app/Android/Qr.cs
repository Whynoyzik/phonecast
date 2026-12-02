// Генератор QR-кодов (байтовый режим, уровень коррекции M, версии 1–9) без сторонних библиотек.
// Нужен для подключения Android: телефон сканирует код в разделе «Отладка по Wi‑Fi».
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace PhoneCast
{
    static class Qr
    {
        // Для уровня M: число кодовых слов коррекции на блок и состав блоков {число блоков, слов данных в блоке, ...}.
        static readonly int[] EcPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22 };
        static readonly int[][] Blocks = {
            null,
            new[] { 1, 16 }, new[] { 1, 28 }, new[] { 1, 44 }, new[] { 2, 32 }, new[] { 2, 43 },
            new[] { 4, 27 }, new[] { 4, 31 }, new[] { 2, 38, 2, 39 }, new[] { 3, 36, 2, 37 }
        };
        static readonly int[][] Align = {
            null, new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 },
            new[] { 6, 34 }, new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }
        };

        /// <summary>Возвращает матрицу модулей: true — тёмный. Индексы [строка, столбец].</summary>
        public static bool[,] Encode(string text)
        {
            byte[] payload = Encoding.UTF8.GetBytes(text);
            // Байты 0x80 и выше в байтовом режиме без ECI читаются сканером как Latin-1, и кириллица
            // превращается в мусор. Добавляем ECI 26 (UTF-8): 12 лишних бит заголовка.
            bool eci = false;
            foreach (byte b in payload) if (b >= 0x80) { eci = true; break; }
            int overhead = 2 + (eci ? 2 : 0);   // 4 бита режима + 8 бит длины, плюс 4 + 8 бит ECI
            int version = 0;
            for (int v = 1; v <= 9; v++)
            {
                if (payload.Length + overhead <= DataCodewords(v)) { version = v; break; }
            }
            if (version == 0) throw new ArgumentException("Текст слишком длинный для QR-кода.");

            // Поток бит: ECI (0111 + номер 26), режим (0100), длина (8 бит), данные, завершение,
            // выравнивание, заполнители.
            int capacity = DataCodewords(version);
            List<bool> bits = new List<bool>();
            if (eci)
            {
                Append(bits, 0x7, 4);    // режим ECI
                Append(bits, 26, 8);     // 26 — UTF-8
            }
            Append(bits, 4, 4);
            Append(bits, payload.Length, 8);
            foreach (byte b in payload) Append(bits, b, 8);
            for (int i = 0; i < 4 && bits.Count < capacity * 8; i++) bits.Add(false);
            while (bits.Count % 8 != 0) bits.Add(false);
            byte[] data = new byte[capacity];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(0x80 >> (i & 7));
            for (int i = bits.Count / 8, pad = 0; i < capacity; i++, pad++) data[i] = (byte)(pad % 2 == 0 ? 0xEC : 0x11);

            byte[] all = Interleave(data, version);

            int size = version * 4 + 17;
            bool[,] m = new bool[size, size];
            bool[,] fn = new bool[size, size];
            DrawFunctionPatterns(m, fn, version, size);
            PlaceData(m, fn, all, size);

            int bestMask = 0, bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(m, fn, mask, size);
                DrawFormat(m, fn, mask, size);
                int penalty = Penalty(m, size);
                if (penalty < bestPenalty) { bestPenalty = penalty; bestMask = mask; }
                ApplyMask(m, fn, mask, size); // маска снимается повторным наложением
            }
            ApplyMask(m, fn, bestMask, size);
            DrawFormat(m, fn, bestMask, size);
            return m;
        }

        public static Bitmap Render(string text, int pixelsPerModule)
        {
            bool[,] m = Encode(text);
            int n = m.GetLength(0), quiet = 4;
            int side = (n + quiet * 2) * pixelsPerModule;
            Bitmap bmp = new Bitmap(side, side);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        if (m[y, x])
                            g.FillRectangle(Brushes.Black, (x + quiet) * pixelsPerModule, (y + quiet) * pixelsPerModule, pixelsPerModule, pixelsPerModule);
            }
            return bmp;
        }

        static int DataCodewords(int v)
        {
            int[] b = Blocks[v];
            int sum = 0;
            for (int i = 0; i < b.Length; i += 2) sum += b[i] * b[i + 1];
            return sum;
        }

        static void Append(List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        // ---------- коррекция ошибок (Рид — Соломон над GF(256), многочлен 0x11D) ----------

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        static byte[] Divisor(int degree)
        {
            byte[] result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = Mul(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Mul(root, 2);
            }
            return result;
        }

        static byte[] Remainder(byte[] data, byte[] divisor)
        {
            byte[] result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= Mul(divisor[i], factor);
            }
            return result;
        }

        static byte[] Interleave(byte[] data, int version)
        {
            int ecLen = EcPerBlock[version];
            byte[] divisor = Divisor(ecLen);
            List<byte[]> dataBlocks = new List<byte[]>(), ecBlocks = new List<byte[]>();
            int[] spec = Blocks[version];
            int offset = 0;
            for (int i = 0; i < spec.Length; i += 2)
            {
                for (int k = 0; k < spec[i]; k++)
                {
                    byte[] block = new byte[spec[i + 1]];
                    Array.Copy(data, offset, block, 0, block.Length);
                    offset += block.Length;
                    dataBlocks.Add(block);
                    ecBlocks.Add(Remainder(block, divisor));
                }
            }
            List<byte> result = new List<byte>();
            int longest = dataBlocks[dataBlocks.Count - 1].Length;
            for (int i = 0; i < longest; i++)
                foreach (byte[] block in dataBlocks)
                    if (i < block.Length) result.Add(block[i]);
            for (int i = 0; i < ecLen; i++)
                foreach (byte[] block in ecBlocks) result.Add(block[i]);
            return result.ToArray();
        }

        // ---------- служебные узоры ----------

        static void Set(bool[,] m, bool[,] fn, int x, int y, bool dark)
        {
            m[y, x] = dark;
            fn[y, x] = true;
        }

        static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version, int size)
        {
            for (int i = 0; i < size; i++)
            {
                Set(m, fn, 6, i, i % 2 == 0);
                Set(m, fn, i, 6, i % 2 == 0);
            }
            DrawFinder(m, fn, 3, 3, size);
            DrawFinder(m, fn, size - 4, 3, size);
            DrawFinder(m, fn, 3, size - 4, size);

            int[] pos = Align[version];
            for (int i = 0; i < pos.Length; i++)
            {
                for (int j = 0; j < pos.Length; j++)
                {
                    bool corner = (i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0);
                    if (corner) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            Set(m, fn, pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            }
            DrawFormat(m, fn, 0, size);   // резервируем место под сведения о формате
            DrawVersion(m, fn, version, size);
        }

        static void DrawFinder(bool[,] m, bool[,] fn, int cx, int cy, int size)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || x >= size || y < 0 || y >= size) continue;
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(m, fn, x, y, dist != 2 && dist != 4);
                }
            }
        }

        static void DrawFormat(bool[,] m, bool[,] fn, int mask, int size)
        {
            int data = (0 << 3) | mask;          // уровень M кодируется битами 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) Set(m, fn, 8, i, Bit(bits, i));
            Set(m, fn, 8, 7, Bit(bits, 6));
            Set(m, fn, 8, 8, Bit(bits, 7));
            Set(m, fn, 7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Set(m, fn, 14 - i, 8, Bit(bits, i));

            for (int i = 0; i < 8; i++) Set(m, fn, size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) Set(m, fn, 8, size - 15 + i, Bit(bits, i));
            Set(m, fn, 8, size - 8, true);       // всегда тёмный модуль
        }

        static void DrawVersion(bool[,] m, bool[,] fn, int version, int size)
        {
            if (version < 7) return;
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool bit = Bit(bits, i);
                int a = size - 11 + i % 3, b = i / 3;
                Set(m, fn, a, b, bit);
                Set(m, fn, b, a, bit);
            }
        }

        static bool Bit(int value, int index) { return ((value >> index) & 1) != 0; }

        // ---------- данные, маски, оценка ----------

        static void PlaceData(bool[,] m, bool[,] fn, byte[] data, int size)
        {
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!fn[y, x] && i < data.Length * 8)
                        {
                            m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
                }
            }
        }

        static void ApplyMask(bool[,] m, bool[,] fn, int mask, int size)
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (fn[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) m[y, x] = !m[y, x];
                }
            }
        }

        static int Penalty(bool[,] m, int size)
        {
            int result = 0, dark = 0;
            for (int a = 0; a < size; a++)
            {
                int runRow = 1, runCol = 1;
                for (int b = 0; b < size; b++)
                {
                    if (m[a, b]) dark++;
                    if (b == 0) continue;
                    if (m[a, b] == m[a, b - 1]) { runRow++; if (runRow == 5) result += 3; else if (runRow > 5) result++; } else runRow = 1;
                    if (m[b, a] == m[b - 1, a]) { runCol++; if (runCol == 5) result += 3; else if (runCol > 5) result++; } else runCol = 1;
                }
            }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                    if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) result += 3;
            // Правило 3: последовательность 1:1:3:1:1 (тёмный-светлый-тёмный×3-светлый-тёмный) похожа
            // на глазок поиска и мешает распознаванию — 40 баллов за каждое вхождение в строке и в столбце.
            for (int a = 0; a < size; a++)
            {
                for (int b = 0; b + 6 < size; b++)
                {
                    if (m[a, b] && !m[a, b + 1] && m[a, b + 2] && m[a, b + 3] && m[a, b + 4] && !m[a, b + 5] && m[a, b + 6]) result += 40;
                    if (m[b, a] && !m[b + 1, a] && m[b + 2, a] && m[b + 3, a] && m[b + 4, a] && !m[b + 5, a] && m[b + 6, a]) result += 40;
                }
            }
            // Правило 4: доля тёмных модулей. Каждые 5 % отклонения от 50 % дают 10 баллов,
            // полоса 45–55 % остаётся без штрафа.
            int total = size * size;
            int percent = (dark * 100 + total / 2) / total;
            result += Math.Abs(percent - 50) / 5 * 10;
            return result;
        }
    }
}
