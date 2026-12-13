#if IOS_USB_DEV
using System;
using System.Buffers.Binary;
using System.IO;

namespace PhoneCast
{
    // Один экземпляр на сеанс. Сигнатуры на проводе записаны в обратном порядке.
    internal sealed class IosFeed
    {
        readonly IosUsbProtocol framing = new();
        readonly Action<byte[]> send;
        bool configured;
        public int Frames { get; private set; }

        internal IosFeed(Action<byte[]> send) => this.send = send;
        internal void Push(ReadOnlySpan<byte> bytes) => framing.Feed(bytes, Receive);
        internal void Complete() => framing.Complete();

        static InvalidDataException Bad() => new("Некорректный видеопакет QuickTime FEED.");
        static uint Number(ReadOnlySpan<byte> data) =>
            data.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(data) : throw Bad();

        static ReadOnlySpan<byte> Take(scoped ref ReadOnlySpan<byte> data, out uint tag)
        {
            if (data.Length < 8) throw Bad();
            uint size = Number(data[..4]);
            if (size < 8 || size > data.Length) throw Bad();
            tag = Number(data[4..8]);
            var payload = data[8..(int)size];
            data = data[(int)size..];
            return payload;
        }

        // Ищем avcC только внутри дерева описания формата, не сканируем байты видеокадра.
        static void Format(ReadOnlySpan<byte> data, int depth, ref byte[] config)
        {
            if (depth > 8) throw Bad();
            while (!data.IsEmpty)
            {
                var value = Take(ref data, out uint tag);
                switch (tag)
                {
                    case 0x6d646961: if (Number(value) != 0x76696465) throw Bad(); break; // mdia vide
                    case 0x636f6463: if (Number(value) != 0x61766331) throw Bad(); break; // codc avc1
                    case 0x6578746e: // extn
                    case 0x6b657976: // keyv
                    case 0x64696374: // dict
                        Format(value, depth + 1, ref config);
                        break;
                    case 0x64617476: // datv
                        if (value.Length < 7 || value[0] != 1 || value[4] != 0xff) break;
                        if (config != null) throw Bad();
                        config = IosAvcConfig.ParameterSets(value);
                        break;
                }
            }
        }

        internal void Receive(IosUsbProtocol.Kind kind, ReadOnlySpan<byte> packet)
        {
            if (kind != IosUsbProtocol.Kind.Asyn || !packet[16..20].SequenceEqual("deef"u8)) return;
            var body = packet[20..];
            var fields = Take(ref body, out uint magic);
            if (magic != 0x73627566 || !body.IsEmpty) throw Bad(); // sbuf
            scoped ReadOnlySpan<byte> sample = default;
            byte[] config = null;
            uint? size = null, count = null;
            bool formatSeen = false;
            while (!fields.IsEmpty)
            {
                var value = Take(ref fields, out uint tag);
                switch (tag)
                {
                    case 0x73646174: // sdat
                        if (!sample.IsEmpty || value.IsEmpty) throw Bad();
                        sample = value;
                        break;
                    case 0x7373697a: // ssiz
                        if (size.HasValue) throw Bad();
                        size = Number(value);
                        break;
                    case 0x6e736d70: // nsmp
                        if (count.HasValue) throw Bad();
                        count = Number(value);
                        break;
                    case 0x66647363: // fdsc
                        if (formatSeen) throw Bad();
                        Format(value, 0, ref config);
                        formatSeen = true;
                        break;
                }
            }
            if (size.HasValue && size != sample.Length || count.HasValue && count != (sample.IsEmpty ? 0 : 1)) throw Bad();
            if ((formatSeen && config == null) || (sample.IsEmpty && config == null)) throw Bad();
            // При новом подключении нельзя использовать SPS/PPS предыдущего телефона.
            if (!configured && config == null) throw Bad();
            byte[] frame = sample.IsEmpty ? null : IosAvcc.ToAnnexB(sample);
            if (config != null) { send(config); configured = true; }
            if (frame != null) { send(frame); Frames++; }
        }

        internal static void Replay(Action<byte[]> send, int step = 257)
        {
            using var stream = typeof(IosFeed).Assembly.GetManifestResourceStream("PhoneCast.bars.feed");
            var parser = new IosFeed(send);
            byte[] chunk = new byte[step];
            int read;
            while ((read = stream.Read(chunk)) > 0) parser.Push(chunk.AsSpan(0, read));
            parser.Complete();
            if (parser.Frames != 12) throw Bad();
        }

        internal static void SelfTest()
        {
            using var original = typeof(IosFeed).Assembly.GetManifestResourceStream("PhoneCast.bars.avcc");
            byte[] raw = new byte[original.Length];
            original.ReadExactly(raw);
            byte[] expected = IosAvcc.ToAnnexB(raw);
            foreach (int step in new[] { 1, 7, 257, 4096 })
            {
                using var output = new MemoryStream();
                Replay(b => output.Write(b), step);
                if (!expected.AsSpan().SequenceEqual(output.ToArray())) throw Bad();
            }
            using var stream = typeof(IosFeed).Assembly.GetManifestResourceStream("PhoneCast.bars.feed");
            byte[] data = new byte[stream.Length];
            stream.ReadExactly(data);
            int first = (int)Number(data.AsSpan(0, 4));
            static void Reject(ReadOnlySpan<byte> input)
            {
                var reader = new IosFeed(_ => throw new InvalidOperationException("Повреждённый пакет передан декодеру."));
                try { reader.Push(input); reader.Complete(); }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Ожидался отказ при разборе FEED.");
            }
            Reject(data.AsSpan(first)); // новый сеанс без конфигурации
            Reject(data.AsSpan(0, first - 1));
            foreach (var tag in new[] { "fubs", "pmsn", "ziss", "tads", "csdf", "vtad" })
            {
                byte[] broken = data[..first];
                int index = broken.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(tag));
                if (index < 4) throw Bad();
                broken[index - 4] = 0xff;
                broken[index - 3] = 0xff;
                Reject(broken);
            }
        }
    }
}
#endif
