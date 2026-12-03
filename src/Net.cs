using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Dopomoha
{
    public sealed class WrongCodeException : Exception { }

    /// <summary>Length-prefixed frames: 4-byte big-endian length, then the bytes.</summary>
    public static class Framing
    {
        public const int MaxFrame = 64 * 1024 * 1024;

        public static void Write(Stream s, byte[] data)
        {
            var buf = new byte[4 + data.Length];
            buf[0] = (byte)(data.Length >> 24); buf[1] = (byte)(data.Length >> 16);
            buf[2] = (byte)(data.Length >> 8); buf[3] = (byte)data.Length;
            Buffer.BlockCopy(data, 0, buf, 4, data.Length);
            // Small chunks: the write timeout applies to each call, so a slow upload does not time out.
            for (int o = 0; o < buf.Length; o += 65536)
                s.Write(buf, o, Math.Min(65536, buf.Length - o));
            s.Flush();
        }

        public static byte[] Read(Stream s, int maxLength = MaxFrame)
        {
            var h = ReadExact(s, 4);
            int len = (h[0] << 24) | (h[1] << 16) | (h[2] << 8) | h[3];
            if (len < 0 || len > maxLength) throw new IOException("frame too large");
            return ReadExact(s, len);
        }

        private static byte[] ReadExact(Stream s, int n)
        {
            var b = new byte[n];
            int o = 0;
            while (o < n)
            {
                int r = s.Read(b, o, n - o);
                if (r <= 0) throw new EndOfStreamException();
                o += r;
            }
            return b;
        }
    }

    /// <summary>
    /// Handshake. The parent connects and sends HELLO (magic + SPAKE2 element A).
    /// The helper answers with element B + helper confirmation.
    /// The parent answers 1 + parent confirmation (success) or 0 + attempts left (wrong code).
    /// After a wrong code with attempts left, the parent sends a new HELLO.
    /// </summary>
    public static class Handshake
    {
        public const int MaxAttempts = 3;
        public static readonly byte[] Magic = Encoding.ASCII.GetBytes("DOPOMOHA/1");

        public static SecureChannel RunParent(Stream s, string code)
        {
            for (int attempt = 1; ; attempt++)
            {
                var sp = new Spake2(true, code);
                Framing.Write(s, CryptoUtil.Concat(Magic, sp.OwnMessage));
                var resp = Framing.Read(s, Spake2.ElementSize + 32);
                if (resp.Length != Spake2.ElementSize + 32) throw new SecurityException("bad helper reply");
                var b = CryptoUtil.Slice(resp, 0, Spake2.ElementSize);
                var keys = SessionKeys.Derive(sp.Finish(b));
                var transcript = CryptoUtil.Concat(sp.OwnMessage, b);
                var expected = CryptoUtil.Hmac(keys.ConfirmHelper, transcript);
                if (CryptoUtil.FixedTimeEquals(expected, CryptoUtil.Slice(resp, Spake2.ElementSize, 32)))
                {
                    Framing.Write(s, CryptoUtil.Concat(new byte[] { 1 }, CryptoUtil.Hmac(keys.ConfirmParent, transcript)));
                    return keys.ParentChannel();
                }
                int left = MaxAttempts - attempt;
                Framing.Write(s, new byte[] { 0, (byte)Math.Max(left, 0) });
                if (left <= 0) throw new WrongCodeException();
            }
        }
    }

    /// <summary>Helper side of the handshake. The code comes from a person, so it runs in steps.</summary>
    public sealed class HelperHandshake
    {
        public enum Outcome { Success, WrongCodeRetry, WrongCodeFinal }

        private readonly Stream s;
        private byte[] elementA;

        public HelperHandshake(Stream s) { this.s = s; }

        /// <summary>Reads HELLO. Throws if the peer does not speak this protocol.</summary>
        public void ReadHello()
        {
            var f = Framing.Read(s, Handshake.Magic.Length + Spake2.ElementSize);
            if (f.Length != Handshake.Magic.Length + Spake2.ElementSize) throw new SecurityException("bad hello");
            for (int i = 0; i < Handshake.Magic.Length; i++)
                if (f[i] != Handshake.Magic[i]) throw new SecurityException("bad magic");
            elementA = CryptoUtil.Slice(f, Handshake.Magic.Length, Spake2.ElementSize);
            if (!Spake2.IsValidElement(CryptoUtil.FromBigEndian(elementA, 0, Spake2.ElementSize)))
                throw new SecurityException("bad element");
        }

        public Outcome TryCode(string code, out SecureChannel channel, out int attemptsLeft)
        {
            channel = null; attemptsLeft = 0;
            var sp = new Spake2(false, code);
            var keys = SessionKeys.Derive(sp.Finish(elementA));
            var transcript = CryptoUtil.Concat(elementA, sp.OwnMessage);
            Framing.Write(s, CryptoUtil.Concat(sp.OwnMessage, CryptoUtil.Hmac(keys.ConfirmHelper, transcript)));
            var r = Framing.Read(s, 33);
            if (r.Length == 33 && r[0] == 1)
            {
                if (!CryptoUtil.FixedTimeEquals(CryptoUtil.Slice(r, 1, 32), CryptoUtil.Hmac(keys.ConfirmParent, transcript)))
                    throw new SecurityException("bad parent confirmation");
                channel = keys.HelperChannel();
                return Outcome.Success;
            }
            if (r.Length == 2 && r[0] == 0)
            {
                attemptsLeft = r[1];
                if (attemptsLeft <= 0) return Outcome.WrongCodeFinal;
                ReadHello();
                return Outcome.WrongCodeRetry;
            }
            throw new SecurityException("bad parent reply");
        }
    }

    /// <summary>Message types inside the encrypted link. The first byte of each record.</summary>
    public static class Msg
    {
        public const byte Frame = 1;       // parent -> helper: screen tiles
        public const byte FrameAck = 2;    // helper -> parent
        public const byte MouseMove = 3;   // helper -> parent: int x, int y
        public const byte MouseButton = 4; // helper -> parent: byte button, byte down, int x, int y
        public const byte MouseWheel = 5;  // helper -> parent: int delta, byte horizontal
        public const byte Key = 6;         // helper -> parent: ushort vk, ushort scan, byte flags
        public const byte ClipText = 7;    // both ways: UTF-8 text
        public const byte Ping = 8;
        public const byte Bye = 9;

        public const int MaxClipboardChars = 1000000;
    }

    /// <summary>
    /// Encrypted, message-based connection. One thread sends from a queue, one thread receives.
    /// Each side sends a ping every 5 seconds. With no data for 30 seconds, the link closes.
    /// </summary>
    public sealed class Link
    {
        public enum CloseReason { Local, PeerEnded, Lost }

        private readonly TcpClient tcp;
        private readonly NetworkStream stream;
        private readonly SecureChannel channel;
        private readonly Action receiveThreadInit;
        private readonly BlockingCollection<byte[]> queue = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>());
        private readonly object closeLock = new object();
        private Thread sendThread, receiveThread;
        private Timer pingTimer;
        private bool closed;

        public event Action<byte, byte[]> MessageReceived;
        public event Action<CloseReason> Closed;
        public string RemoteAddress { get; }

        public Link(TcpClient tcp, SecureChannel channel, Action receiveThreadInit = null)
        {
            this.tcp = tcp;
            this.channel = channel;
            this.receiveThreadInit = receiveThreadInit;
            stream = tcp.GetStream();
            stream.ReadTimeout = 30000;
            stream.WriteTimeout = 30000;
            tcp.NoDelay = true;
            RemoteAddress = DescribeEndpoint(tcp);
        }

        public static string DescribeEndpoint(TcpClient c)
        {
            try
            {
                var ep = (IPEndPoint)c.Client.RemoteEndPoint;
                var a = ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4() : ep.Address;
                return a.ToString();
            }
            catch { return "?"; }
        }

        public void Start()
        {
            // The timer exists before the threads start, so Shutdown always disposes it.
            pingTimer = new Timer(_ => Send(Msg.Ping, new byte[0]), null, 5000, 5000);
            sendThread = new Thread(SendLoop) { IsBackground = true, Name = "send" };
            receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "receive" };
            sendThread.Start();
            receiveThread.Start();
        }

        public bool IsClosed { get { lock (closeLock) return closed; } }

        public void Send(byte type, byte[] payload)
        {
            var m = new byte[1 + payload.Length];
            m[0] = type;
            Buffer.BlockCopy(payload, 0, m, 1, payload.Length);
            try { queue.Add(m); } catch (InvalidOperationException) { } // already closing
        }

        /// <summary>Ends the session from this side and tells the peer.</summary>
        public void Close()
        {
            lock (closeLock) if (closed) return;
            try { queue.Add(new[] { Msg.Bye }); queue.CompleteAdding(); } catch (InvalidOperationException) { }
            if (sendThread != null && Thread.CurrentThread != sendThread) sendThread.Join(1500);
            Shutdown(CloseReason.Local);
        }

        private void SendLoop()
        {
            try
            {
                foreach (var m in queue.GetConsumingEnumerable())
                    Framing.Write(stream, channel.Seal(m));
            }
            catch (Exception) { Shutdown(CloseReason.Lost); }
        }

        private void ReceiveLoop()
        {
            try
            {
                receiveThreadInit?.Invoke();
                while (true)
                {
                    var m = channel.Open(Framing.Read(stream));
                    if (m.Length == 0) continue;
                    var type = m[0];
                    if (type == Msg.Ping) continue;
                    if (type == Msg.Bye) { Shutdown(CloseReason.PeerEnded); return; }
                    var payload = CryptoUtil.Slice(m, 1, m.Length - 1);
                    try { MessageReceived?.Invoke(type, payload); }
                    catch (Exception) { /* a malformed message must not end the session */ }
                }
            }
            catch (Exception) { Shutdown(CloseReason.Lost); }
        }

        private void Shutdown(CloseReason reason)
        {
            lock (closeLock)
            {
                if (closed) return;
                closed = true;
            }
            try { queue.CompleteAdding(); } catch { }
            try { pingTimer?.Dispose(); } catch { }
            try { tcp.Close(); } catch { }
            Closed?.Invoke(reason);
        }
    }

    /// <summary>Little-endian payload helpers.</summary>
    public static class Payload
    {
        public static byte[] Build(Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                write(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        public static BinaryReader Reader(byte[] data) => new BinaryReader(new MemoryStream(data, false));
    }
}
