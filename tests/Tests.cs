// Automated tests for Dopomoha.exe. Build and run with: .\build.ps1 -Test
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dopomoha;

static class Tests
{
    static int passed, failed;

    static void Check(bool ok, string name)
    {
        if (ok) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    static void Run(string name, Action test)
    {
        try { test(); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + ": " + e.GetType().Name + ": " + e.Message); }
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Run("group", GroupTests);
        Run("spake2", Spake2Tests);
        Run("codes", CodeTests);
        Run("channel", ChannelTests);
        Run("handshake ok", () => HandshakeTest(new[] { "123456" }, "123456", expectSuccess: true));
        Run("handshake retry", () => HandshakeTest(new[] { "000000", "999999", "123456" }, "123456", expectSuccess: true));
        Run("handshake 3 wrong", () => HandshakeTest(new[] { "000001", "000002", "000003" }, "123456", expectSuccess: false));
        Run("handshake garbage", GarbageHelloTest);
        Run("link", LinkTest);
        Run("sessions", SessionTest);
        Run("frame decoder", FrameDecoderTests);
        Run("address", AddressTests);
        Run("mouse mapping", MouseMappingTests);
        Run("pointer overlay", PointerOverlayTests);
        Run("keyboard", KeyboardTests);
        Run("clipboard", ClipboardTests);
        Run("ukrainian", UkrainianTests);
        Run("windows", WindowTests);
        Run("install", InstallTests);
        Run("support flow", SupportFlowTest);
        Console.WriteLine();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---------- crypto ----------

    static bool IsProbablePrime(BigInteger n, int rounds)
    {
        if (n < 2) return false;
        foreach (int sp in new[] { 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37 })
        {
            if (n == sp) return true;
            if (n % sp == 0) return false;
        }
        var d = n - 1; int r = 0;
        while (d.IsEven) { d >>= 1; r++; }
        for (int i = 0; i < rounds; i++)
        {
            var a = CryptoUtil.FromBigEndian(CryptoUtil.RandomBytes(260), 0, 260) % (n - 4) + 2;
            var x = BigInteger.ModPow(a, d, n);
            if (x.IsOne || x == n - 1) continue;
            bool composite = true;
            for (int j = 1; j < r; j++)
            {
                x = BigInteger.ModPow(x, 2, n);
                if (x == n - 1) { composite = false; break; }
            }
            if (composite) return false;
        }
        return true;
    }

    static void GroupTests()
    {
        Check(Spake2.P.ToByteArray().Length == 257 && Spake2.P.IsEven == false, "P is a 2048-bit odd number");
        Check(IsProbablePrime(Spake2.P, 12), "P is prime");
        Check(IsProbablePrime(Spake2.Q, 12), "Q = (P-1)/2 is prime (safe prime)");
        Check(BigInteger.ModPow(Spake2.G, Spake2.Q, Spake2.P).IsOne, "G generates the order-Q subgroup");
        Check(Spake2.IsValidElement(Spake2.M) && Spake2.IsValidElement(Spake2.N) && Spake2.M != Spake2.N, "M and N are distinct subgroup elements");
        Check(!Spake2.IsValidElement(0) && !Spake2.IsValidElement(1) && !Spake2.IsValidElement(Spake2.P - 1) && !Spake2.IsValidElement(Spake2.P),
            "invalid elements rejected (0, 1, P-1, P)");
    }

    static void Spake2Tests()
    {
        var a = new Spake2(true, "482913");
        var b = new Spake2(false, "482913");
        var ka = a.Finish(b.OwnMessage);
        var kb = b.Finish(a.OwnMessage);
        Check(ka.SequenceEqual(kb), "same code gives the same key");

        var c = new Spake2(true, "482913");
        var d = new Spake2(false, "482914");
        Check(!c.Finish(d.OwnMessage).SequenceEqual(d.Finish(c.OwnMessage)), "different code gives different keys");

        var e = new Spake2(true, "111111");
        Check(!e.OwnMessage.SequenceEqual(new Spake2(true, "111111").OwnMessage), "messages are randomized");

        bool threw = false;
        try { a.Finish(CryptoUtil.ToBigEndian(Spake2.P - 1, 256)); } catch (SecurityException) { threw = true; }
        Check(threw, "Finish rejects an element of order 2");
    }

    static void CodeTests()
    {
        var codes = Enumerable.Range(0, 2000).Select(_ => Spake2.NewCode()).ToList();
        Check(codes.All(c => c.Length == 6 && c.All(char.IsDigit)), "codes are 6 digits");
        Check(codes.Distinct().Count() > 1900, "codes are random");
        Check(Spake2.NormalizeCode(" 482 913 ") == "482913", "spaces in typed code ignored");
        Check(Spake2.NormalizeCode("48291") == null && Spake2.NormalizeCode("4829130") == null, "wrong length rejected");
    }

    static (SecureChannel parent, SecureChannel helper) Pair()
    {
        var keys = SessionKeys.Derive(CryptoUtil.RandomBytes(32));
        return (keys.ParentChannel(), keys.HelperChannel());
    }

    static void ChannelTests()
    {
        var (p, h) = Pair();
        var msg = Encoding.UTF8.GetBytes("Привіт, мамо!");
        Check(Encoding.UTF8.GetString(h.Open(p.Seal(msg))) == "Привіт, мамо!", "parent -> helper round trip");
        Check(Encoding.UTF8.GetString(p.Open(h.Seal(msg))) == "Привіт, мамо!", "helper -> parent round trip");

        var rec = p.Seal(msg);
        Check(!Encoding.UTF8.GetString(rec).Contains("Привіт"), "ciphertext hides plaintext");
        var tampered = (byte[])rec.Clone(); tampered[20] ^= 1;
        Check(Throws<SecurityException>(() => h.Open(tampered)), "tampered record rejected");
        h.Open(rec);
        Check(Throws<SecurityException>(() => h.Open(rec)), "replayed record rejected");

        var r1 = p.Seal(msg); var r2 = p.Seal(msg);
        Check(Throws<SecurityException>(() => h.Open(r2)), "reordered record rejected");

        var (p2, h2) = Pair();
        Check(Throws<SecurityException>(() => h2.Open(p.Seal(msg))), "record from another session rejected");
        Check(Throws<SecurityException>(() => p.Open(p.Seal(msg))), "own record cannot be reflected back");
    }

    static bool Throws<TE>(Action a) where TE : Exception
    {
        try { a(); return false; } catch (TE) { return true; } catch (Exception) { return false; }
    }

    // ---------- handshake over TCP ----------

    static (TcpClient a, TcpClient b) SocketPair()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        var a = new TcpClient();
        var t = a.ConnectAsync(IPAddress.Loopback, port);
        var b = l.AcceptTcpClient();
        t.Wait();
        l.Stop();
        a.GetStream().ReadTimeout = b.GetStream().ReadTimeout = 20000;
        return (a, b);
    }

    static void HandshakeTest(string[] helperTries, string parentCode, bool expectSuccess)
    {
        var (pc, hc) = SocketPair();
        SecureChannel parentChannel = null;
        Exception parentError = null;
        var parentTask = Task.Run(() =>
        {
            try { parentChannel = Handshake.RunParent(pc.GetStream(), parentCode); }
            catch (Exception e) { parentError = e; }
        });

        var hs = new HelperHandshake(hc.GetStream());
        hs.ReadHello();
        SecureChannel helperChannel = null;
        var outcomes = new List<HelperHandshake.Outcome>();
        foreach (var code in helperTries)
        {
            var o = hs.TryCode(code, out helperChannel, out int left);
            outcomes.Add(o);
            if (o != HelperHandshake.Outcome.WrongCodeRetry) break;
        }
        parentTask.Wait(20000);
        string name = "handshake with tries [" + string.Join(",", helperTries) + "]";
        if (expectSuccess)
        {
            Check(outcomes.Last() == HelperHandshake.Outcome.Success && parentChannel != null && helperChannel != null, name + ": success");
            var data = Encoding.UTF8.GetBytes("тест");
            Check(helperChannel.Open(parentChannel.Seal(data)).SequenceEqual(data) &&
                  parentChannel.Open(helperChannel.Seal(data)).SequenceEqual(data), name + ": channels match");
        }
        else
        {
            Check(outcomes.Count == 3 && outcomes.Last() == HelperHandshake.Outcome.WrongCodeFinal, name + ": helper sees final failure");
            Check(parentError is WrongCodeException && parentChannel == null, name + ": parent refuses");
        }
        pc.Close(); hc.Close();
    }

    static void GarbageHelloTest()
    {
        var (a, b) = SocketPair();
        Framing.Write(a.GetStream(), Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"));
        Check(Throws<SecurityException>(() => new HelperHandshake(b.GetStream()).ReadHello()), "non-protocol data rejected without a prompt");
        a.Close(); b.Close();

        var (c, d) = SocketPair();
        var bad = CryptoUtil.Concat(Handshake.Magic, CryptoUtil.ToBigEndian(1, 256));
        Framing.Write(c.GetStream(), bad);
        Check(Throws<SecurityException>(() => new HelperHandshake(d.GetStream()).ReadHello()), "hello with invalid element rejected");
        c.Close(); d.Close();
    }

    // ---------- link and sessions ----------

    static void LinkTest()
    {
        var (pc, hc) = SocketPair();
        var (p, h) = Pair();
        var lp = new Link(pc, p);
        var lh = new Link(hc, h);
        var got = new BlockingQueue();
        Link.CloseReason? helperReason = null, parentReason = null;
        var closed = new ManualResetEventSlim();
        lh.MessageReceived += (t, d) => got.Add("H:" + t + ":" + Encoding.UTF8.GetString(d));
        lp.MessageReceived += (t, d) => got.Add("P:" + t + ":" + Encoding.UTF8.GetString(d));
        lh.Closed += r => { helperReason = r; closed.Set(); };
        lp.Closed += r => parentReason = r;
        lp.Start(); lh.Start();
        lp.Send(Msg.ClipText, Encoding.UTF8.GetBytes("від отримувача"));
        lh.Send(Msg.ClipText, Encoding.UTF8.GetBytes("від помічника"));
        var a = got.Take(5000); var b = got.Take(5000);
        var all = new[] { a, b };
        Check(all.Contains("H:7:від отримувача") && all.Contains("P:7:від помічника"), "clipboard text crosses both ways");
        lp.Close();
        Check(closed.Wait(5000) && helperReason == Link.CloseReason.PeerEnded && parentReason == Link.CloseReason.Local, "ending a session tells the other side");
    }

    sealed class BlockingQueue
    {
        private readonly System.Collections.Concurrent.BlockingCollection<string> q = new System.Collections.Concurrent.BlockingCollection<string>();
        public void Add(string s) => q.Add(s);
        public string Take(int ms) => q.TryTake(out var s, ms) ? s : null;
    }

    static void SessionTest()
    {
        var (pc, hc) = SocketPair();
        var (p, h) = Pair();
        var parent = new ParentSession(new Link(pc, p, Native.MakeThreadPerMonitorDpiAware));
        var helper = new HelperSession(new Link(hc, h));
        var frames = new SemaphoreSlim(0);
        var clip = new BlockingQueue();
        var ended = new ManualResetEventSlim();
        Link.CloseReason? reason = null;
        helper.FrameUpdated += () => frames.Release();
        parent.ClipboardFromHelper += t => clip.Add(t);
        helper.Ended += r => { reason = r; ended.Set(); };
        parent.Start(); helper.Start();

        bool gotFrame = frames.Wait(15000);
        Check(gotFrame, "first screen frame arrives");
        int w = 0, hgt = 0;
        RunPerMonitorAware(() => { w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN); hgt = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN); });
        lock (helper.Decoder.Sync)
            Check(helper.Decoder.Screen != null && helper.Decoder.Screen.Width == w && helper.Decoder.Screen.Height == hgt,
                $"helper picture has the parents' full screen size ({w}x{hgt}, physical pixels)");

        helper.SendClipboard("Скопійований текст 123");
        Check(clip.Take(5000) == "Скопійований текст 123", "helper clipboard text reaches the parent");

        parent.Stop();
        Check(ended.Wait(5000) && reason == Link.CloseReason.PeerEnded, "parent's stop ends the helper's session");
    }

    static byte[] Encode(int w, int h, System.Drawing.Imaging.ImageFormat format)
    {
        using (var bmp = new System.Drawing.Bitmap(w, h))
        using (var ms = new System.IO.MemoryStream())
        {
            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(System.Drawing.Color.SteelBlue);
            bmp.Save(ms, format);
            return ms.ToArray();
        }
    }

    static byte[] FrameOf(int w, int h, params (int x, int y, int tw, int th, byte[] data)[] tiles) => Payload.Build(bw =>
    {
        bw.Write(w); bw.Write(h); bw.Write(tiles.Length);
        foreach (var t in tiles) { bw.Write(t.x); bw.Write(t.y); bw.Write(t.tw); bw.Write(t.th); bw.Write(t.data.Length); bw.Write(t.data); }
    });

    static void FrameDecoderTests()
    {
        var jpeg = Encode(64, 64, System.Drawing.Imaging.ImageFormat.Jpeg);
        var d = new FrameDecoder();
        d.Apply(FrameOf(200, 100, (0, 0, 64, 64, jpeg)));
        Check(d.Screen != null && d.Screen.Width == 200 && d.Screen.GetPixel(10, 10).B > 150, "valid JPEG tile is drawn");
        Check(FrameDecoder.JpegSize(jpeg, out int jw, out int jh) && jw == 64 && jh == 64, "JPEG size read from header");

        var png = Encode(64, 64, System.Drawing.Imaging.ImageFormat.Png);
        Check(Throws<System.IO.InvalidDataException>(() => d.Apply(FrameOf(200, 100, (0, 0, 64, 64, png)))), "non-JPEG tile rejected before decoding");
        Check(Throws<System.IO.InvalidDataException>(() => d.Apply(FrameOf(200, 100, (0, 0, 32, 32, jpeg)))), "tile with a wrong size rejected");
        Check(Throws<System.IO.InvalidDataException>(() => d.Apply(FrameOf(200, 100, (int.MaxValue - 10, 0, 64, 64, jpeg)))), "overflowing tile position rejected");
        Check(Throws<System.IO.InvalidDataException>(() => d.Apply(FrameOf(100000, 100, (0, 0, 64, 64, jpeg)))), "huge screen size rejected");
        Check(d.Screen != null && d.Screen.Width == 200, "picture stays usable after bad frames");

        var (a, b) = SocketPair();
        var big = new byte[1000];
        Framing.Write(a.GetStream(), big);
        Check(Throws<System.IO.IOException>(() => Framing.Read(b.GetStream(), 500)), "frame over the size limit rejected");
        a.Close(); b.Close();
    }

    static void RunPerMonitorAware(Action a)
    {
        var t = new Thread(() => { Native.MakeThreadPerMonitorDpiAware(); a(); });
        t.Start(); t.Join();
    }

    // ---------- settings ----------

    static void AddressTests()
    {
        bool P(string s, string host, int port) => AppSettings.TryParseAddress(s, out var h, out var p) && h == host && p == port;
        Check(P("myhome.ddns.net:5000", "myhome.ddns.net", 5000), "host:port");
        Check(P("myhome.ddns.net", "myhome.ddns.net", AppSettings.DefaultPort), "host only uses default port");
        Check(P(" 93.184.216.34:47821 ", "93.184.216.34", 47821), "IPv4 with spaces");
        Check(P("[2001:db8::1]:6000", "2001:db8::1", 6000), "IPv6 in brackets");
        Check(P("2001:db8::1", "2001:db8::1", AppSettings.DefaultPort), "bare IPv6");
        Check(P("http://myhome.ddns.net:5000/", "myhome.ddns.net", 5000), "pasted URL");
        Check(!AppSettings.TryParseAddress("", out _, out _) && !AppSettings.TryParseAddress("host:99999", out _, out _) &&
              !AppSettings.TryParseAddress("my host:80", out _, out _) && !AppSettings.TryParseAddress("host:abc", out _, out _), "bad addresses rejected");
    }

    // ---------- input ----------

    [DllImport("user32.dll")] static extern bool GetCursorPos(out Native.POINT p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    static void MouseMappingTests()
    {
        // Math: Windows maps normalized n to pixel floor(n * size / 65536).
        bool mathOk = true;
        foreach (int size in new[] { 1024, 1280, 1366, 1920, 2560, 3840, 5120, 7680 })
            for (int x = 0; x < size; x++)
                if ((long)InputInjector.Normalize(x, size) * size / 65536 != x) { mathOk = false; break; }
        Check(mathOk, "normalized coordinates land on the right pixel (math)");

        // Real cursor: move it, read it back, put it back.
        string result = null;
        RunPerMonitorAware(() =>
        {
            GetCursorPos(out var start);
            int left = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), top = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            var bad = new List<string>();
            foreach (var (x, y) in new[] { (5, 5), (w / 2, h / 2), (w - 3, h - 3), (w / 3, h * 2 / 3), (1, h - 1) })
            {
                InputInjector.MoveTo(x, y);
                Thread.Sleep(60);
                GetCursorPos(out var now);
                if (now.X - left != x || now.Y - top != y) bad.Add($"({x},{y})->({now.X - left},{now.Y - top})");
            }
            SetCursorPos(start.X, start.Y);
            result = bad.Count == 0 ? null : string.Join(" ", bad);
        });
        Check(result == null, "injected mouse lands on the right pixel (real cursor)" + (result == null ? "" : ": " + result));
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    static bool WaitFor(Func<bool> done, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (done()) return true; Thread.Sleep(20); }
        return done();
    }

    static void PointerOverlayTests()
    {
        using (var b = PointerOverlay.RenderRing(96))
        {
            int c = b.Width / 2;
            var center = b.GetPixel(c, c); var ring = b.GetPixel(c + 19, c); var corner = b.GetPixel(0, 0);
            Check(b.Width == 46 && corner.A == 0 && center.A > 20 && center.A < 100 && ring.A == 255 && ring.R > 200 && ring.G > 150 && ring.B < 100,
                $"pointer ring: opaque yellow ring, light fill, clear corners (center A={center.A}, ring {ring}, corner A={corner.A})");
        }
        using (var b = PointerOverlay.RenderRing(144)) Check(b.Width == 68, "pointer ring grows with the monitor scale (150%)");

        // End to end: the helper moves the mouse, and the ring appears at that point on the parents' screen.
        var (pc, hc) = SocketPair();
        var (p, h) = Pair();
        var parent = new ParentSession(new Link(pc, p, Native.MakeThreadPerMonitorDpiAware));
        var helper = new HelperSession(new Link(hc, h));
        var overlay = new PointerOverlay();
        System.Drawing.Point? got = null;
        parent.HelperPointer += pt => { got = pt; overlay.Show(pt); };
        parent.Start(); helper.Start();
        IntPtr hwnd = overlay.WindowHandle;
        Native.POINT start = default;
        int left = 0, top = 0, w = 0, hgt = 0;
        RunPerMonitorAware(() =>
        {
            GetCursorPos(out start);
            left = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN); top = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN); hgt = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
        });
        try
        {
            int tx = w / 2 + 7, ty = hgt / 2 + 3;
            helper.SendMouseMove(tx, ty);
            bool shown = WaitFor(() => got != null && Native.IsWindowVisible(hwnd), 4000);
            Check(shown && got.Value.X == left + tx && got.Value.Y == top + ty,
                $"helper's mouse move shows the ring on the parents' screen (point {got})");

            RECT r = default; IntPtr under = IntPtr.Zero;
            RunPerMonitorAware(() =>
            {
                GetWindowRect(hwnd, out r);
                under = WindowFromPoint(new Native.POINT { X = left + tx, Y = top + ty });
            });
            int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
            Check(Math.Abs(cx - (left + tx)) <= 1 && Math.Abs(cy - (top + ty)) <= 1 && r.Right - r.Left >= 46,
                $"ring is centered on the helper's pointer (window {r.Left},{r.Top}-{r.Right},{r.Bottom})");
            int ex = GetWindowLong(hwnd, -20); // GWL_EXSTYLE
            Check((ex & 0x80000) != 0 && (ex & 0x20) != 0 && (ex & 0x08000000) != 0 && (ex & 0x8) != 0 && under != hwnd,
                "ring is topmost, never takes the focus, and lets clicks through");

            // The parents move their own mouse away: the ring hides.
            RunPerMonitorAware(() => SetCursorPos(left + tx + 200, top + ty + 120));
            Check(WaitFor(() => !Native.IsWindowVisible(hwnd), 2000), "ring hides when the parents move their own mouse");
        }
        finally
        {
            overlay.Dispose();
            parent.Stop();
            RunPerMonitorAware(() => SetCursorPos(start.X, start.Y));
        }
    }

    static bool Pump(Func<bool> done, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            System.Windows.Forms.Application.DoEvents();
            if (done()) return true;
            Thread.Sleep(10);
        }
        System.Windows.Forms.Application.DoEvents();
        return done();
    }

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    static void ForceForeground(System.Windows.Forms.Form f)
    {
        for (int i = 0; i < 5 && Native.GetForegroundWindow() != f.Handle; i++)
        {
            keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); // Alt tap unlocks SetForegroundWindow
            Native.SetForegroundWindow(f.Handle);
            f.Activate();
            Pump(() => false, 150);
        }
    }

    static void SendRawKey(ushort scan, bool up)
    {
        var ki = new Native.KEYBDINPUT { wScan = scan, dwFlags = Native.KEYEVENTF_SCANCODE | (up ? Native.KEYEVENTF_KEYUP : 0) };
        Native.SendInput(1, new[] { new Native.INPUT { type = Native.INPUT_KEYBOARD, u = new Native.INPUTUNION { ki = ki } } },
            Marshal.SizeOf(typeof(Native.INPUT)));
    }

    static void KeyboardTests()
    {
        var form = new System.Windows.Forms.Form { Text = "Тест", TopMost = true, Width = 420, Height = 160, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
        var box = new System.Windows.Forms.TextBox { Dock = System.Windows.Forms.DockStyle.Top };
        form.Controls.Add(box);
        form.Show();
        ForceForeground(form);
        box.Focus();
        if (Native.GetForegroundWindow() != form.Handle) { Check(false, "keyboard test window could not get focus"); form.Close(); return; }

        // 1. Keys from the helper are typed on the parents' PC (session -> injection -> focused text box).
        var (pc, hc) = SocketPair();
        var (p, h) = Pair();
        var parent = new ParentSession(new Link(pc, p, Native.MakeThreadPerMonitorDpiAware));
        var helper = new HelperSession(new Link(hc, h));
        parent.Start(); helper.Start();
        foreach (ushort scan in new ushort[] { 0x23, 0x17 }) // the keys H and I
        {
            helper.SendKey(0, scan, false, false);
            helper.SendKey(0, scan, true, false);
        }
        Check(Pump(() => box.Text.Length == 2, 4000), "keys sent by the helper are typed on the parents' PC (got \"" + box.Text + "\")");

        // A key held when the connection drops is released on the parents' PC.
        helper.SendKey(0, 0x2A, false, false); // left Shift down, never released by the helper
        bool shiftDown = Pump(() => (GetAsyncKeyState(0x10) & 0x8000) != 0, 2000);
        var endedEvt = new ManualResetEventSlim();
        parent.Ended += r => endedEvt.Set();
        hc.Close(); // the connection drops
        endedEvt.Wait(35000);
        Check(shiftDown && Pump(() => (GetAsyncKeyState(0x10) & 0x8000) == 0, 2000), "a key still held when the connection drops is released");
        box.Clear();

        // 2. The helper's hook takes real key presses while its window is in front, and does not type them locally.
        var forwarded = new List<string>();
        using (var hook = new KeyboardHook(form))
        {
            hook.Key += (vk, scan, up, ext) => forwarded.Add(scan.ToString("X") + (up ? "u" : "d"));
            ForceForeground(form);
            box.Focus();
            SendRawKey(0x2D, false); SendRawKey(0x2D, true); // the X key, as a keyboard would send it
            Pump(() => forwarded.Count >= 2, 2000);
            Check(forwarded.SequenceEqual(new[] { "2Dd", "2Du" }) && box.Text.Length == 0, "hook forwards a key press and keeps it from this PC");

            // 3. Input that this app injected passes through the hook (no loop when both copies run on one PC).
            forwarded.Clear();
            InputInjector.Key(0, 0x2D, false, false);
            InputInjector.Key(0, 0x2D, true, false);
            Check(Pump(() => box.Text.Length == 1, 2000) && forwarded.Count == 0, "hook ignores keys injected by this app");
        }
        form.Close();
    }

    static void ClipboardTests()
    {
        var cb = typeof(System.Windows.Forms.Clipboard);
        string saved = System.Windows.Forms.Clipboard.ContainsText() ? System.Windows.Forms.Clipboard.GetText() : null;
        var watcher = new ClipboardWatcher();
        string got = null;
        watcher.TextCopied += t => got = t;
        try
        {
            System.Windows.Forms.Clipboard.SetText("перевірка буфера 42");
            Check(Pump(() => got != null, 3000) && got == "перевірка буфера 42", "copied text is noticed");

            got = null;
            watcher.SetText("текст від іншого комп'ютера");
            Pump(() => got != null, 700);
            Check(got == null && System.Windows.Forms.Clipboard.GetText() == "текст від іншого комп'ютера", "received text is set and not sent back");
            Check(System.Windows.Forms.Clipboard.ContainsData("CanIncludeInClipboardHistory"), "received text is kept out of clipboard history");

            got = null;
            watcher.SendAllowed = () => false;
            System.Windows.Forms.Clipboard.SetText("не надсилати");
            Pump(() => got != null, 700);
            Check(got == null, "nothing is sent while sending is not allowed (viewer in background)");
            watcher.SendAllowed = () => true;
            watcher.SendIfChanged();
            Check(got == "не надсилати", "the copy is sent when the viewer comes back to front");

            got = null;
            var files = new System.Collections.Specialized.StringCollection { Assembly.GetExecutingAssembly().Location };
            System.Windows.Forms.Clipboard.SetFileDropList(files);
            Pump(() => got != null, 700);
            Check(got == null, "copied files are never sent (no file transfer)");
        }
        finally
        {
            watcher.Dispose();
            if (saved != null) System.Windows.Forms.Clipboard.SetText(saved); else System.Windows.Forms.Clipboard.Clear();
        }
    }

    // ---------- language ----------

    static void UkrainianTests()
    {
        var allowedLatin = new[] { "TCP", "DDNS", "myhome", "ddns", "net", "Windows", "Port Forwarding", "Virtual Server", "NAT", "DHCP" };
        var texts = new List<(string name, string text)>();
        foreach (var f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
            texts.Add((f.Name, (string)f.GetValue(null)));
        foreach (var m in typeof(T).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(string)))
        {
            var args = m.GetParameters().Select(p => p.ParameterType == typeof(int) ? (object)47821 : "192.168.1.10").ToArray();
            texts.Add((m.Name, (string)m.Invoke(null, args)));
        }
        var bad = new List<string>();
        foreach (var (name, text) in texts)
        {
            var stripped = text;
            foreach (var a in allowedLatin) stripped = stripped.Replace(a, "");
            if (Regex.IsMatch(stripped, "[A-Za-z]") || !Regex.IsMatch(text, "[А-Яа-яІіЇїЄєҐґ]")) bad.Add(name);
        }
        Check(texts.Count > 60 && bad.Count == 0, $"all {texts.Count} UI texts are Ukrainian" + (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));

        // The source must not put literal text on screen outside the strings class.
        var root = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location));
        var leaks = new List<string>();
        foreach (var file in System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "src"), "*.cs"))
        {
            if (file.EndsWith("Strings.cs")) continue;
            var lines = System.IO.File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"(Text\s*=|new ToolStrip\w*\(|Items\.Add\()\s*""[^""]*[A-Za-zА-Яа-я]"))
                    leaks.Add(System.IO.Path.GetFileName(file) + ":" + (i + 1));
        }
        Check(leaks.Count == 0, "no hard-coded UI text outside Strings.cs" + (leaks.Count > 0 ? ": " + string.Join(", ", leaks) : ""));
    }

    // ---------- windows ----------

    /// <summary>Counts pixels that differ from the background, to see that something was drawn.</summary>
    static int DrawnPixels(System.Drawing.Bitmap b, System.Drawing.Color background)
    {
        int n = 0;
        for (int y = 0; y < b.Height; y += 2)
            for (int x = 0; x < b.Width; x += 2)
            {
                var c = b.GetPixel(x, y);
                if (Math.Abs(c.R - background.R) + Math.Abs(c.G - background.G) + Math.Abs(c.B - background.B) + Math.Abs(c.A - background.A) > 60) n++;
            }
        return n;
    }

    static void WindowTests()
    {
        foreach (var dark in new[] { false, true })
        {
            using (var main = new MainForm(null, false))
            using (var support = new SupportForm(47999))
            {
                foreach (MicaWindow w in new MicaWindow[] { main, support })
                {
                    var size = w.Size;
                    string name = w.GetType().Name + (dark ? " dark" : " light");
                    Check(size.Width >= 300 && size.Width <= 600 && size.Height >= 250 && size.Height <= 900, name + ": compact size " + size);
                    var bg = dark ? Theme.DarkTheme().Background : Theme.LightTheme().Background;
                    using (var bmp = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        typeof(MicaWindow).GetField("Th", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, dark ? Theme.DarkTheme() : Theme.LightTheme());
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) w.Render(g, false);
                        Check(DrawnPixels(bmp, bg) > 300, name + ": content is drawn");
                    }
                    using (var bmp = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) w.Render(g, true);
                        Check(bmp.GetPixel(size.Width / 2, size.Height - 3).A == 0 && DrawnPixels(bmp, System.Drawing.Color.Transparent) > 300,
                            name + ": background is left for Mica, content is opaque");
                    }
                }
            }
        }

        // The code entry takes digits, paste with other characters, and Backspace.
        var entry = new CodeEntry();
        foreach (var c in "12a3") entry.HandleChar(c);
        entry.HandleKey(System.Windows.Forms.Keys.Back);
        Check(entry.Digits == "12", "code entry: digits and Backspace");
        entry.Digits = "987 654 321";
        Check(entry.Digits == "987654", "code entry: paste keeps 6 digits");

        // A button that is not done glows yellow outside its bounds. A done button does not glow.
        foreach (var done in new[] { false, true })
        {
            var gb = new FluentButton("x", ButtonKind.Standard) { Glow = true, Bounds = new System.Drawing.Rectangle(20, 20, 120, 36) };
            gb.Done = done;
            using (var bmp = new System.Drawing.Bitmap(160, 76, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    gb.Paint(g, Theme.LightTheme(), WidgetState.None);
                }
                var outside = bmp.GetPixel(80, 17); // 3 pixels above the button
                bool yellow = outside.A > 20 && outside.R > 150 && outside.G > 100 && outside.B < 80;
                Check(done ? outside.A == 0 : yellow, done ? "done button has no glow" : "button that is not done glows yellow (" + outside + ")");
            }
            Check(gb.Animating == !done, done ? "done button does not animate" : "glowing button animates");
        }

        // The window repaints the glow on its own, and the glow strength changes over time.
        using (var main = new MainForm("127.0.0.1:1", false))
        {
            main.Show();
            Pump(() => false, 300);
            bool anyGlow = main.GetType().GetField("adminButton", BindingFlags.NonPublic | BindingFlags.Instance) != null;
            int before = main.PaintCount;
            var pulses = new List<float>();
            Pump(() => { pulses.Add(main.GlowPulse); return false; }, 1000);
            int paints = main.PaintCount - before;
            bool glowing = new[] { "adminButton", "shortcutButton", "autostartButton", "firewallButton" }
                .Any(f => ((FluentButton)main.GetType().GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(main)).Glowing);
            if (!Native.ClientAreaAnimationsEnabled()) Check(pulses.All(v => v == 1f), "glow stays still when Windows animations are off");
            else if (glowing) Check(paints >= 10 && pulses.Max() - pulses.Min() > 0.3f, $"glow pulses ({paints} repaints in 1 s, strength {pulses.Min():0.00} to {pulses.Max():0.00})");
            else Check(paints < 5, "no repaints when all setup buttons are done");
            main.Close();
            Pump(() => false, 200);
        }

        // A done button is disabled.
        var b = new FluentButton("x") { Done = true };
        Check(!b.Enabled && b.Done, "done button is disabled");
        b.Done = false;
        Check(b.Enabled, "button is enabled again when not done");
        var again = new FluentButton("x") { Repeatable = true, Glow = true, Done = true };
        Check(again.Enabled && again.Done && !again.Glowing, "repeatable done button (firewall) stays enabled, with the check mark and no glow");

        // The session bar is small, starts above the taskbar, and moves away from the helper's pointer.
        var bar = new SessionBar();
        bar.Show();
        Pump(() => false, 200);
        var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
        Check(bar.Height <= Ui.S(36) && bar.Bottom <= area.Bottom && bar.Bottom >= area.Bottom - Ui.S(10),
            $"session bar is small and sits above the taskbar ({bar.Width}x{bar.Height} at {bar.Location})");
        var bottom = bar.Location;
        var center = new System.Drawing.Point(bar.Left + bar.Width / 2, bar.Top + bar.Height / 2);
        var phys = new Native.POINT { X = center.X, Y = center.Y };
        LogicalToPhysicalPointForPerMonitorDPI(bar.Handle, ref phys);
        bar.AvoidPointer(new System.Drawing.Point(phys.X, phys.Y));
        Check(Pump(() => bar.Top < area.Top + Ui.S(10), 1000), $"session bar moves to the top when the helper's pointer comes near (now at {bar.Location}, was {bottom})");
        bar.AvoidPointer(new System.Drawing.Point(phys.X, phys.Y)); // far from the bar now
        Pump(() => false, 200);
        Check(bar.Top < area.Top + Ui.S(10), "session bar stays when the pointer is not near");
        bar.Close();
    }

    [DllImport("user32.dll")] static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr hwnd, ref Native.POINT p);

    static void InstallTests()
    {
        Check(Install.AutostartCommand.StartsWith("\"" + Install.InstalledExe + "\"") && Install.AutostartCommand.EndsWith("--minimized"), "start entry runs the installed copy minimized");
        Check(Install.ShortcutPath.EndsWith(T.AppName + ".lnk") &&
              Install.ShortcutPath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)), "shortcut is on the common desktop");
        Check(Install.SamePath(@"C:\A\b.exe", @"c:\a\B.EXE") && !Install.SamePath(@"C:\A\b.exe", @"C:\A\c.exe"), "path comparison ignores case");
        if (!Install.IsElevated) Check(!Install.Run(Install.ShortcutArg, null, 47821) && !Install.Run(Install.FirewallArg, null, 47821), "setup refuses to run without administrator rights");
        var isAppExe = typeof(Install).GetMethod("IsAppExe", BindingFlags.NonPublic | BindingFlags.Static);
        bool App(string path) => (bool)isAppExe.Invoke(null, new object[] { path });
        Check(App(@"C:\Users\a\Desktop\Dopomoha.exe") && App("\"C:\\Program Files\\Dopomoha\\DOPOMOHA.EXE\"") && App(@"D:\Допомога.exe")
              && !App(@"C:\Windows\notepad.exe") && !App("") && !App(null), "firewall block rules are matched by this app's exe name only");
        // Rules from a policy, as Windows stores them in the registry.
        const string ours = "v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=47821|Name=Допомога (вхідний TCP 47821)|";
        Check(Install.PolicyRulePresent(47821, new[] { ours }), "policy rule: our rule counts");
        Check(Install.PolicyRulePresent(47821, new[] { "v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=47000-48000|Profile=Domain|Profile=Private|Profile=Public|Name=x|" }),
              "policy rule: port range in all three profiles counts");
        Check(Install.PolicyRulePresent(47821, new[] { @"v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|App=D:\Install\Dopomoha.exe|Name=x|" }),
              "policy rule: rule for this app's exe counts");
        Check(!Install.PolicyRulePresent(47821, new[]
        {
            ours.Replace("Action=Allow", "Action=Block"),
            ours.Replace("Active=TRUE", "Active=FALSE"),
            ours.Replace("Dir=In", "Dir=Out"),
            ours.Replace("Protocol=6", "Protocol=17"),
            ours.Replace("LPort=47821", "LPort=47822"),
            ours.Replace("|Name=", "|Profile=Private|Name="),
            ours.Replace("|Name=", "|RA4=LocalSubnet|Name="),
            ours.Replace("|Name=", @"|App=C:\Windows\notepad.exe|Name="),
            "", null,
        }), "policy rule: blocked, off, outbound, UDP, other port, one profile, restricted or other app do not count");
        Check(Enum.IsDefined(typeof(Install.FirewallModifyState), Install.FirewallState), "firewall policy state is read (" + Install.FirewallState + ")");

        // The PowerShell script that writes the policy rule has no syntax errors.
        var scriptPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dopomoha-policy-rule-test.ps1");
        System.IO.File.WriteAllText(scriptPath, Install.PolicyRuleScript(47821), new UTF8Encoding(true));
        try
        {
            var check = "$e = $null; [void][Management.Automation.Language.Parser]::ParseFile('" + scriptPath + "', [ref]$null, [ref]$e); exit $e.Count";
            var psi = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(check))) { UseShellExecute = false, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                p.WaitForExit(60000);
                Check(p.ExitCode == 0 && Install.PolicyRuleScript(47821).Contains("Допомога (вхідний TCP 47821)") && Install.PolicyRuleScript(47821).Contains("комп''ютеру"),
                      "policy rule script parses, keeps the Ukrainian name, and escapes the apostrophe (parse errors: " + p.ExitCode + ")");
            }
        }
        finally { System.IO.File.Delete(scriptPath); }

        bool fw = Install.FirewallPresent(47821);
        Check(!Install.FirewallPresent(1), "firewall check reads the rules without error (rule for port 47821: " + (fw ? "present" : "absent") + ")");
    }

    // ---------- support window flow ----------

    static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

    /// <summary>
    /// The helper types a code before the request arrives (a wrong one), sees the error and the
    /// tries left, types the right code, and the viewer opens while the parent gets its channel.
    /// </summary>
    static void SupportFlowTest()
    {
        const int port = 47993;
        using (var form = new SupportForm(port))
        {
            form.Show();
            Pump(() => (bool)Field(form, "listening"), 3000);
            Check((bool)Field(form, "listening"), "support window listens while it is open");
            var entry = (CodeEntry)Field(form, "codeEntry");
            var message = (TextBlock)Field(form, "message");
            var submit = typeof(SupportForm).GetMethod("Submit", BindingFlags.NonPublic | BindingFlags.Instance);

            entry.Digits = "000000";
            submit.Invoke(form, null);
            Check(message.Text == T.WaitingForRequest, "code typed before the request waits for it");

            SecureChannel parentChannel = null;
            Exception parentError = null;
            var parent = new Thread(() =>
            {
                try
                {
                    var c = new TcpClient();
                    c.Connect(IPAddress.Loopback, port);
                    var st = c.GetStream();
                    st.ReadTimeout = 20000;
                    parentChannel = Handshake.RunParent(st, "123456");
                }
                catch (Exception e) { parentError = e; }
            }) { IsBackground = true };
            parent.Start();

            Pump(() => message.Text == T.WrongCode(2), 10000);
            Check(message.Text == T.WrongCode(2), "wrong code shows the tries left (got \"" + message.Text + "\")");

            entry.Digits = "123456";
            submit.Invoke(form, null);
            Pump(() => Field(form, "viewer") != null && parentChannel != null, 10000);
            Check(Field(form, "viewer") != null && parentChannel != null && parentError == null, "right code opens the viewer and the parent's channel");
            Check(Field(form, "pending") == null, "the request is no longer pending");
            form.Close();
            Pump(() => false, 300);
        }

        // The parents cancel while the helper has not typed a code yet.
        using (var form = new SupportForm(port + 1))
        {
            form.Show();
            Pump(() => (bool)Field(form, "listening"), 3000);
            var message = (TextBlock)Field(form, "message");
            var c = new TcpClient();
            c.Connect(IPAddress.Loopback, port + 1);
            new Thread(() => { try { Handshake.RunParent(c.GetStream(), "123456"); } catch (Exception) { } }) { IsBackground = true }.Start();
            Pump(() => Field(form, "pending") != null, 10000);
            Check(message.Text == T.RequestArrived("127.0.0.1") || message.Text.StartsWith(T.RequestArrived("").Split('(')[0]), "request without a code asks the helper to type it");
            c.Close();
            Pump(() => message.Text == T.RequestCancelled, 5000);
            Check(message.Text == T.RequestCancelled && Field(form, "pending") == null, "a cancelled request is noticed and cleared");
            form.Close();
            Pump(() => false, 300);
        }
    }
}
