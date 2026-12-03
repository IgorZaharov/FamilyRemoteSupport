using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>Applies Frame payloads to a back buffer that holds the parents' whole screen.</summary>
    public sealed class FrameDecoder
    {
        public const int MaxSide = 16384;
        public readonly object Sync = new object();
        public Bitmap Screen { get; private set; }

        public void Apply(byte[] payload)
        {
            using (var r = Payload.Reader(payload))
            {
                int w = r.ReadInt32(), h = r.ReadInt32(), count = r.ReadInt32();
                if (w <= 0 || h <= 0 || w > MaxSide || h > MaxSide || count < 0 || count > 100000)
                    throw new InvalidDataException();
                // Check every tile before decoding any of them. The data comes from the other PC.
                var tiles = new List<(Rectangle rect, byte[] jpeg)>(count);
                long area = 0;
                for (int i = 0; i < count; i++)
                {
                    int x = r.ReadInt32(), y = r.ReadInt32(), tw = r.ReadInt32(), th = r.ReadInt32();
                    int len = r.ReadInt32();
                    if (len <= 0 || len > payload.Length || tw <= 0 || th <= 0 || x < 0 || y < 0 ||
                        (long)x + tw > w || (long)y + th > h)
                        throw new InvalidDataException();
                    area += (long)tw * th;
                    if (area > (long)w * h) throw new InvalidDataException();
                    var jpeg = r.ReadBytes(len);
                    if (jpeg.Length != len || !JpegSize(jpeg, out int jw, out int jh) || jw != tw || jh != th)
                        throw new InvalidDataException();
                    tiles.Add((new Rectangle(x, y, tw, th), jpeg));
                }

                lock (Sync)
                {
                    if (Screen == null || Screen.Width != w || Screen.Height != h)
                    {
                        var fresh = new Bitmap(w, h, PixelFormat.Format32bppRgb); // may throw: then the old picture stays valid
                        var old = Screen;
                        Screen = fresh;
                        old?.Dispose();
                    }
                }

                // Decode one tile at a time, outside the lock, so painting is not blocked for long.
                foreach (var t in tiles)
                {
                    using (var ms = new MemoryStream(t.jpeg, false))
                    using (var img = Image.FromStream(ms, false, true))
                    {
                        if (!img.RawFormat.Equals(ImageFormat.Jpeg) || img.Width != t.rect.Width || img.Height != t.rect.Height)
                            throw new InvalidDataException();
                        lock (Sync)
                        {
                            using (var g = Graphics.FromImage(Screen))
                            {
                                g.CompositingMode = CompositingMode.SourceCopy;
                                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                                g.DrawImage(img, t.rect);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Reads the picture size from a JPEG header. False if the data is not a baseline or progressive JPEG.</summary>
        public static bool JpegSize(byte[] d, out int width, out int height)
        {
            width = height = 0;
            if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8 || d[2] != 0xFF) return false;
            int i = 2;
            while (i + 3 < d.Length)
            {
                if (d[i] != 0xFF) return false;
                byte marker = d[i + 1];
                if (marker == 0xFF) { i++; continue; } // fill byte
                int segment = (d[i + 2] << 8) | d[i + 3];
                if (segment < 2) return false;
                bool sof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                if (sof)
                {
                    if (i + 8 >= d.Length) return false;
                    height = (d[i + 5] << 8) | d[i + 6];
                    width = (d[i + 7] << 8) | d[i + 8];
                    return width > 0 && height > 0;
                }
                if (marker == 0xD9 || marker == 0xDA) return false; // end or scan data before any frame header
                i += 2 + segment;
            }
            return false;
        }
    }

    /// <summary>The helper's side of a session.</summary>
    public sealed class HelperSession
    {
        public readonly Link Link;
        public readonly FrameDecoder Decoder = new FrameDecoder();

        public event Action FrameUpdated;
        public event Action<string> ClipboardFromParent;
        public event Action<Link.CloseReason> Ended;

        public HelperSession(Link link)
        {
            Link = link;
            link.MessageReceived += OnMessage;
            link.Closed += r => Ended?.Invoke(r);
        }

        public void Start() => Link.Start();
        public void Stop() => Link.Close();

        private void OnMessage(byte type, byte[] p)
        {
            if (type == Msg.Frame)
            {
                try { Decoder.Apply(p); }
                finally { Link.Send(Msg.FrameAck, new byte[0]); }
                FrameUpdated?.Invoke();
            }
            else if (type == Msg.ClipText && p.Length <= Msg.MaxClipboardChars * 4)
            {
                ClipboardFromParent?.Invoke(Encoding.UTF8.GetString(p));
            }
        }

        public void SendMouseMove(int x, int y) => Link.Send(Msg.MouseMove, Payload.Build(w => { w.Write(x); w.Write(y); }));

        public void SendButton(int button, bool down, int x, int y) =>
            Link.Send(Msg.MouseButton, Payload.Build(w => { w.Write((byte)button); w.Write((byte)(down ? 1 : 0)); w.Write(x); w.Write(y); }));

        public void SendWheel(int delta, bool horizontal) =>
            Link.Send(Msg.MouseWheel, Payload.Build(w => { w.Write(delta); w.Write((byte)(horizontal ? 1 : 0)); }));

        public void SendKey(ushort vk, ushort scan, bool up, bool extended) =>
            Link.Send(Msg.Key, Payload.Build(w => { w.Write(vk); w.Write(scan); w.Write((byte)((up ? 1 : 0) | (extended ? 2 : 0))); }));

        public void SendClipboard(string text)
        {
            if (text == null || text.Length > Msg.MaxClipboardChars) return;
            Link.Send(Msg.ClipText, Encoding.UTF8.GetBytes(text));
        }
    }

    /// <summary>
    /// Low-level keyboard hook. While the owner window is in the foreground, it takes every key
    /// (also Win, Alt+Tab, Alt+F4) and forwards it instead of letting this PC act on it.
    /// </summary>
    public sealed class KeyboardHook : IDisposable
    {
        private readonly Form owner;
        private readonly Native.LowLevelProc proc;
        private readonly HashSet<(ushort vk, ushort scan, bool ext)> down = new HashSet<(ushort, ushort, bool)>();
        private IntPtr hook;
        private IntPtr ownerHandle;

        public event Action<ushort, ushort, bool, bool> Key; // vk, scan, up, extended

        public KeyboardHook(Form owner)
        {
            this.owner = owner;
            proc = Callback;
            ownerHandle = owner.Handle;
            hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
        }

        private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && Native.GetForegroundWindow() == ownerHandle)
            {
                var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                if (k.dwExtraInfo != InputInjector.Marker)
                {
                    bool up = (k.flags & Native.LLKHF_UP) != 0;
                    bool ext = (k.flags & Native.LLKHF_EXTENDED) != 0;
                    var id = ((ushort)k.vkCode, (ushort)k.scanCode, ext);
                    if (up) down.Remove(id); else down.Add(id);
                    Key?.Invoke(id.Item1, id.Item2, up, ext);
                    return new IntPtr(1);
                }
            }
            return Native.CallNextHookEx(hook, code, wParam, lParam);
        }

        /// <summary>Sends key-up for every key that is still down, so no key stays stuck on the parents' PC.</summary>
        public void ReleaseAll()
        {
            foreach (var k in down) Key?.Invoke(k.vk, k.scan, true, k.ext);
            down.Clear();
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }
    }

    /// <summary>
    /// Watches the clipboard for text only. Files, pictures and other formats are ignored,
    /// so nothing except text can cross between the PCs.
    /// </summary>
    public sealed class ClipboardWatcher : NativeWindow, IDisposable
    {
        private string lastExchanged; // the text last sent or received, so it is not sent back
        public event Action<string> TextCopied;

        /// <summary>When this returns false, a copy is not sent now. The helper sends only while its viewer is in front.</summary>
        public Func<bool> SendAllowed = () => true;

        public ClipboardWatcher()
        {
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // message-only window
            Native.AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE) SendIfChanged();
            base.WndProc(ref m);
        }

        /// <summary>Sends the clipboard text if it is new and sending is allowed now.</summary>
        public void SendIfChanged()
        {
            try
            {
                if (!SendAllowed()) return;
                var data = Clipboard.GetDataObject();
                if (data == null || !data.GetDataPresent(DataFormats.UnicodeText)) return;
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return; // set by password managers
                var text = data.GetData(DataFormats.UnicodeText) as string;
                if (string.IsNullOrEmpty(text) || text == lastExchanged || text.Length > Msg.MaxClipboardChars) return;
                lastExchanged = text;
                TextCopied?.Invoke(text);
            }
            catch (Exception) { /* the clipboard can be locked by another program */ }
        }

        /// <summary>Puts text from the other PC on the clipboard, kept out of clipboard history and cloud sync.</summary>
        public void SetText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lastExchanged = text;
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text);
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetDataObject(data, true); return; }
                catch (ExternalException) { Thread.Sleep(50); }
            }
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                Native.RemoveClipboardFormatListener(Handle);
                DestroyHandle();
            }
        }
    }
}
