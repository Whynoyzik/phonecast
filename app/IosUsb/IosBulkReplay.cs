#if IOS_USB_DEV
using System;
using System.IO;
using System.Buffers.Binary;

namespace PhoneCast
{
    internal static class IosBulkReplay
    {
        static readonly byte[][] Configs = {
            Convert.FromHexString("0902200001020080320904000002FFFE02000705810200020007050202000200"),
            Convert.FromHexString("0902200001050080320904000002FF2AFF000705860200020007050502000200")
        };
        static readonly byte[] Ping = Convert.FromHexString("10000000676E69700000000001000000");
        static readonly byte[] Cvrp = Convert.FromHexString("24000000636E7973010000000000000070727663" +
            "11223344556677880200000000000000");
        static readonly byte[] Request = Convert.FromHexString("140000006E79736102000000000000006465656E");
        static readonly byte[] ClockReply = Convert.FromHexString("1C000000796C7072112233445566778800000000B100100000000000");

        internal static void Replay(Action<byte[]> send, int step = 257)
        {
            using var stream = typeof(IosBulkReplay).Assembly.GetManifestResourceStream("PhoneCast.bars.feed");
            using var wire = new MemoryStream();
            wire.Write(Ping);
            wire.Write(Cvrp);
            byte[] frames = new byte[stream.Length];
            stream.ReadExactly(frames);
            for (int i = 0; i < frames.Length;)
            {
                int n = BinaryPrimitives.ReadInt32LittleEndian(frames.AsSpan(i));
                if (n < 20 || n > frames.Length - i) throw new InvalidDataException();
                BinaryPrimitives.WriteUInt64LittleEndian(frames.AsSpan(i + 8), 0x1000B1);
                i += n;
            }
            wire.Write(frames);
            wire.Position = 0;
            int sent = 0;
            int Write(nint device, int ep, byte[] bytes, int length, int timeout)
            {
                byte[] expected = sent switch { 0 => Ping, 2 => ClockReply, _ => Request };
                if (device != 1 || length != bytes.Length || timeout != 500 || ep != 5 || !bytes.AsSpan().SequenceEqual(expected)) throw new InvalidDataException("Ошибка ответа USB.");
                sent++;
                return bytes.Length;
            }
            int Read(nint device, int ep, byte[] bytes, int length, int timeout) =>
                device == 1 && ep == 0x86 && length == bytes.Length && timeout == 500
                    ? wire.Read(bytes, 0, Math.Min(length, step)) : -1;
            var channel = new LibUsbBulk(1, Read, Write);
            var session = new IosBulkSession(Configs, 5, 0, 0, channel.Transfer, send);
            while (wire.Position < wire.Length) session.ReadOnce(channel.Transfer);
            if (session.Finish() != 12 || sent != 15) throw new InvalidDataException("Неполный обмен USB.");
        }

        internal static void SelfTest()
        {
            static void Fail(Action run)
            {
                try { run(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
                throw new InvalidOperationException("Ошибка обмена не выявлена.");
            }
            static int Ok(byte ep, byte[] b, int ms) => b.Length;
            static IosBulkSession Test(IosBulkSession.Transfer write) =>
                new(Configs, 5, 0, 0, write, _ => throw new InvalidOperationException());
            static void Send(IosBulkSession s, byte[] packet) =>
                s.ReadOnce((ep, b, ms) => { packet.CopyTo(b, 0); return packet.Length; });
            Fail(() => new IosBulkSession(Configs, 2, 0, 0, Ok, _ => { }));
            Fail(() => Test(Ok).ReadOnce((ep, b, ms) => -116));
            Fail(() => Test(Ok).ReadOnce((ep, b, ms) => 0));
            Fail(() => Send(Test((ep, b, ms) => b.Length - 1), Ping));
            Fail(() => Send(Test(Ok), Cvrp));
            Fail(() => { var s = Test(Ok); Send(s, Ping[..8]); s.Finish(); });
            Fail(() => { var s = Test(Ok); Send(s, Ping); Send(s, Cvrp); Send(s, Cvrp); });
            Fail(() => { var s = Test(Ok); Send(s, Ping); Send(s, Cvrp);
                Send(s, Convert.FromHexString("140000006E797361010000000000000064656566")); });
            using var reference = new MemoryStream();
            IosFeed.Replay(b => reference.Write(b));
            foreach (int size in new[] { 1, 8, 64, 512, 65536 })
            {
                using var output = new MemoryStream();
                Replay(b => output.Write(b), size);
                if (!reference.ToArray().AsSpan().SequenceEqual(output.ToArray())) throw new InvalidDataException();
            }
        }
    }
}
#endif
