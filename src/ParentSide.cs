using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Dopomoha
{
    /// <summary>
    /// Captures the whole virtual screen, compares it with the previous capture in 64x64 tiles,
    /// and encodes the changed areas as JPEG. Call only from a per-monitor DPI aware thread.
    /// </summary>
    public sealed unsafe class ScreenCapturer : IDisposable
    {
        public const int TileSize = 64;
        private readonly ImageCodecInfo jpegCodec;
        private readonly EncoderParameters jpegParams;
        private Bitmap bitmap;
        private byte[] current, previous;
        private int width, height;

        public ScreenCapturer(long jpegQuality = 70)
        {
            jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            jpegParams = new EncoderParameters(1);
            jpegParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
        }

        /// <summary>Returns a Frame payload, or null if nothing changed or the screen is not readable.</summary>
        public byte[] Capture(bool full)
        {
            int left = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
            int top = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            int h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            if (w <= 0 || h <= 0) return null;
            if (bitmap == null || w != width || h != height)
            {
                bitmap?.Dispose();
                bitmap = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                width = w; height = h;
                current = new byte[w * h * 4];
                previous = null;
            }

            bool ok;
            using (var g = Graphics.FromImage(bitmap))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    IntPtr screen = Native.GetDC(IntPtr.Zero);
                    try { ok = Native.BitBlt(hdc, 0, 0, w, h, screen, left, top, Native.SRCCOPY); }
                    finally { Native.ReleaseDC(IntPtr.Zero, screen); }
                    if (ok) DrawCursor(hdc, left, top);
                }
                finally { g.ReleaseHdc(hdc); }
            }
            if (!ok) return null; // for example the secure desktop (UAC) or a locked screen

            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, current, y * w * 4, w * 4);
            }
            finally { bitmap.UnlockBits(data); }

            var rects = new List<Rectangle>();
            bool all = full || previous == null;
            for (int ty = 0; ty < h; ty += TileSize)
            {
                int th = Math.Min(TileSize, h - ty);
                int runStart = -1;
                for (int tx = 0; tx < w; tx += TileSize)
                {
                    int tw = Math.Min(TileSize, w - tx);
                    bool changed = all || TileChanged(tx, ty, tw, th);
                    if (changed && runStart < 0) runStart = tx;
                    if (!changed && runStart >= 0) { rects.Add(new Rectangle(runStart, ty, tx - runStart, th)); runStart = -1; }
                }
                if (runStart >= 0) rects.Add(new Rectangle(runStart, ty, w - runStart, th));
            }

            var swap = previous ?? new byte[current.Length];
            previous = current;
            current = swap;
            if (rects.Count == 0) return null;

            return Payload.Build(bw =>
            {
                bw.Write(w); bw.Write(h); bw.Write(rects.Count);
                foreach (var r in rects)
                {
                    bw.Write(r.X); bw.Write(r.Y); bw.Write(r.Width); bw.Write(r.Height);
                    using (var part = bitmap.Clone(r, PixelFormat.Format24bppRgb))
                    using (var ms = new MemoryStream())
                    {
                        part.Save(ms, jpegCodec, jpegParams);
                        bw.Write((int)ms.Length);
                        bw.Write(ms.GetBuffer(), 0, (int)ms.Length);
                    }
                }
            });
        }

        private bool TileChanged(int x0, int y0, int tw, int th)
        {
            fixed (byte* a = current, b = previous)
            {
                for (int y = y0; y < y0 + th; y++)
                {
                    int off = (y * width + x0) * 4;
                    if (Native.memcmp(a + off, b + off, (UIntPtr)(uint)(tw * 4)) != 0) return true;
                }
            }
            return false;
        }

        private static void DrawCursor(IntPtr hdc, int left, int top)
        {
            var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Native.CURSORINFO)) };
            if (!Native.GetCursorInfo(ref ci) || (ci.flags & Native.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;
            if (!Native.GetIconInfo(ci.hCursor, out var ii)) return;
            try
            {
                Native.DrawIconEx(hdc, ci.ptScreenPos.X - ii.xHotspot - left, ci.ptScreenPos.Y - ii.yHotspot - top,
                    ci.hCursor, 0, 0, 0, IntPtr.Zero, Native.DI_NORMAL);
            }
            finally
            {
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
        }

        public void Dispose() { bitmap?.Dispose(); bitmap = null; }
    }

    /// <summary>Injects mouse and keyboard input. Coordinates are pixels of the captured image.</summary>
    public static class InputInjector
    {
        private static readonly int InputSize = Marshal.SizeOf(typeof(Native.INPUT));

        /// <summary>Marks input injected by this app, so a helper window on the same PC does not forward it again.</summary>
        public static readonly IntPtr Marker = new IntPtr(0x44505048); // "DPPH"

        private static Native.INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new Native.INPUT
        {
            type = Native.INPUT_MOUSE,
            u = new Native.INPUTUNION { mi = new Native.MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = Marker } }
        };

        private static Native.INPUT AbsoluteMove(int x, int y)
        {
            int w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            int h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            return Mouse(Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK,
                Normalize(x, w), Normalize(y, h));
        }

        /// <summary>Maps a pixel to 0..65535 so that Windows lands exactly on that pixel.</summary>
        public static int Normalize(int pixel, int size)
        {
            if (size <= 1) return 0;
            pixel = Math.Max(0, Math.Min(size - 1, pixel));
            long v = ((long)pixel * 65536 + size - 1) / size;
            return (int)Math.Min(65535, v);
        }

        private static void Send(params Native.INPUT[] inputs) => Native.SendInput((uint)inputs.Length, inputs, InputSize);

        public static void MoveTo(int x, int y) => Send(AbsoluteMove(x, y));

        public static void Button(int button, bool down, int x, int y)
        {
            uint f;
            switch (button)
            {
                case 0: f = down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP; break;
                case 1: f = down ? Native.MOUSEEVENTF_RIGHTDOWN : Native.MOUSEEVENTF_RIGHTUP; break;
                case 2: f = down ? Native.MOUSEEVENTF_MIDDLEDOWN : Native.MOUSEEVENTF_MIDDLEUP; break;
                default: return;
            }
            Send(AbsoluteMove(x, y), Mouse(f));
        }

        public static void Wheel(int delta, bool horizontal) =>
            Send(Mouse(horizontal ? Native.MOUSEEVENTF_HWHEEL : Native.MOUSEEVENTF_WHEEL, 0, 0, delta));

        /// <summary>Uses the scan code when there is one, so the parents' keyboard layout decides the character.</summary>
        public static void Key(ushort vk, ushort scan, bool up, bool extended)
        {
            var ki = new Native.KEYBDINPUT { dwExtraInfo = Marker };
            if (scan != 0)
            {
                ki.wScan = scan;
                ki.dwFlags = Native.KEYEVENTF_SCANCODE;
            }
            else
            {
                ki.wVk = vk;
            }
            if (extended) ki.dwFlags |= Native.KEYEVENTF_EXTENDEDKEY;
            if (up) ki.dwFlags |= Native.KEYEVENTF_KEYUP;
            Send(new Native.INPUT { type = Native.INPUT_KEYBOARD, u = new Native.INPUTUNION { ki = ki } });
        }
    }

    /// <summary>
    /// The parent's side of a session: sends the screen, applies the helper's input,
    /// and exchanges clipboard text. A new frame goes out only after the helper confirms the last one.
    /// </summary>
    public sealed class ParentSession
    {
        private readonly Link link;
        private readonly AutoResetEvent ack = new AutoResetEvent(false);
        private readonly object inputLock = new object();
        private readonly HashSet<(ushort vk, ushort scan, bool ext)> keysDown = new HashSet<(ushort, ushort, bool)>();
        private readonly HashSet<int> buttonsDown = new HashSet<int>();
        private int lastX, lastY;
        private bool closed;
        private volatile bool running = true;
        private Thread captureThread;

        public event Action<Link.CloseReason> Ended;
        public event Action<string> ClipboardFromHelper;

        /// <summary>The helper moved or clicked the mouse. The point is on the screen, in physical pixels.</summary>
        public event Action<Point> HelperPointer;

        private void ReportPointer()
        {
            // The link thread is per-monitor DPI aware, so these are physical pixels, like the capture.
            int left = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), top = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            int x = Math.Max(0, Math.Min(w - 1, lastX)), y = Math.Max(0, Math.Min(h - 1, lastY));
            try { HelperPointer?.Invoke(new Point(left + x, top + y)); } catch (Exception) { }
        }

        public ParentSession(Link link)
        {
            this.link = link;
            link.MessageReceived += OnMessage;
            link.Closed += r =>
            {
                running = false;
                ack.Set();
                ReleaseEverything();
                Ended?.Invoke(r);
            };
        }

        /// <summary>
        /// Releases keys and mouse buttons that the helper pressed and did not release,
        /// for example when the connection drops during a drag or while Ctrl is down.
        /// </summary>
        private void ReleaseEverything()
        {
            lock (inputLock)
            {
                closed = true;
                foreach (var k in keysDown) InputInjector.Key(k.vk, k.scan, true, k.ext);
                foreach (var b in buttonsDown) InputInjector.Button(b, false, lastX, lastY);
                keysDown.Clear();
                buttonsDown.Clear();
            }
        }

        public void Start()
        {
            captureThread = new Thread(CaptureLoop) { IsBackground = true, Name = "capture" };
            link.Start();
            captureThread.Start();
        }

        public void Stop() { running = false; ack.Set(); link.Close(); }

        public void SendClipboard(string text)
        {
            if (text == null || text.Length > Msg.MaxClipboardChars) return;
            link.Send(Msg.ClipText, Encoding.UTF8.GetBytes(text));
        }

        private void CaptureLoop()
        {
            Native.MakeThreadPerMonitorDpiAware();
            using (var capturer = new ScreenCapturer())
            {
                bool full = true;
                while (running)
                {
                    var started = DateTime.UtcNow;
                    byte[] frame = null;
                    try { frame = capturer.Capture(full); } catch (Exception) { frame = null; }
                    if (frame == null) { Thread.Sleep(100); continue; }
                    full = false;
                    link.Send(Msg.Frame, frame);
                    if (!ack.WaitOne(15000) && running) full = true; // no answer: send everything again later
                    var spent = (DateTime.UtcNow - started).TotalMilliseconds;
                    if (spent < 66) Thread.Sleep(66 - (int)spent); // at most about 15 frames per second
                }
            }
        }

        private void OnMessage(byte type, byte[] p)
        {
            if (type == Msg.FrameAck) { ack.Set(); return; }
            if (type == Msg.ClipText)
            {
                if (p.Length <= Msg.MaxClipboardChars * 4) ClipboardFromHelper?.Invoke(Encoding.UTF8.GetString(p));
                return;
            }
            lock (inputLock)
            {
                if (closed) return;
                switch (type)
                {
                    case Msg.MouseMove:
                        using (var r = Payload.Reader(p))
                        {
                            lastX = r.ReadInt32(); lastY = r.ReadInt32();
                            InputInjector.MoveTo(lastX, lastY);
                        }
                        ReportPointer();
                        break;
                    case Msg.MouseButton:
                        using (var r = Payload.Reader(p))
                        {
                            int button = r.ReadByte(); bool down = r.ReadByte() != 0;
                            lastX = r.ReadInt32(); lastY = r.ReadInt32();
                            if (button < 0 || button > 2) break;
                            if (down) buttonsDown.Add(button); else buttonsDown.Remove(button);
                            InputInjector.Button(button, down, lastX, lastY);
                        }
                        ReportPointer();
                        break;
                    case Msg.MouseWheel:
                        using (var r = Payload.Reader(p))
                        {
                            int delta = r.ReadInt32();
                            InputInjector.Wheel(Math.Max(-1200, Math.Min(1200, delta)), r.ReadByte() != 0);
                        }
                        break;
                    case Msg.Key:
                        using (var r = Payload.Reader(p))
                        {
                            ushort vk = r.ReadUInt16(), scan = r.ReadUInt16(); byte flags = r.ReadByte();
                            bool up = (flags & 1) != 0, ext = (flags & 2) != 0;
                            if (up) keysDown.Remove((vk, scan, ext)); else keysDown.Add((vk, scan, ext));
                            InputInjector.Key(vk, scan, up, ext);
                        }
                        break;
                }
            }
        }
    }
}
