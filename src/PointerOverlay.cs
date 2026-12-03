using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>
    /// A yellow ring on the parents' screen around the point where the helper's mouse is.
    /// Windows moves the real cursor too, but a small arrow is easy to miss, and a Remote
    /// Desktop client does not show cursor moves that come from the remote PC.
    /// The ring lets clicks through and never takes the focus. It hides when the parents
    /// move their own mouse away from it.
    /// </summary>
    public sealed class PointerOverlay : IDisposable
    {
        /// <summary>The ring's outer diameter at 100% scale (96 DPI).</summary>
        public const int Diameter = 44;
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        private RingWindow window;
        private volatile bool disposed;

        public PointerOverlay()
        {
            var thread = new Thread(() =>
            {
                // Per-monitor aware, like the capture and the input: all positions are physical pixels.
                Native.MakeThreadPerMonitorDpiAware();
                try
                {
                    window = new RingWindow();
                    _ = window.Handle;
                }
                finally { ready.Set(); }
                Application.Run();
                window.Dispose();
            }) { IsBackground = true, Name = "pointer overlay" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(5000);
        }

        /// <summary>The ring's window, for tests.</summary>
        public IntPtr WindowHandle => window?.Handle ?? IntPtr.Zero;

        /// <summary>Shows the ring centered on a screen point (physical pixels). Any thread.</summary>
        public void Show(Point screen) => Post(() => window.ShowAt(screen));

        public void Dispose()
        {
            if (disposed) return;
            Post(() => { window.HideRing(); Application.ExitThread(); });
            disposed = true;
        }

        private void Post(Action a)
        {
            var w = window;
            if (disposed || w == null || !w.IsHandleCreated) return;
            try { w.BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        /// <summary>Draws the ring for a monitor DPI. The bitmap has premultiplied alpha.</summary>
        public static Bitmap RenderRing(int dpi)
        {
            float scale = dpi / 96f;
            int size = (int)Math.Ceiling(Diameter * scale) + 2;
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            DrawRing(bmp, scale);
            return bmp;
        }

        private static void DrawRing(Bitmap bmp, float scale)
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float c = bmp.Width / 2f;
                float outline = 6f * scale, ring = 3.5f * scale;
                float r = Diameter * scale / 2f - outline / 2f;
                var circle = new RectangleF(c - r, c - r, 2 * r, 2 * r);
                using (var fill = new SolidBrush(Color.FromArgb(56, 255, 193, 7)))
                using (var dark = new Pen(Color.FromArgb(150, 0, 0, 0), outline))
                using (var amber = new Pen(Color.FromArgb(255, 255, 193, 7), ring))
                {
                    g.FillEllipse(fill, circle);
                    g.DrawEllipse(dark, circle);
                    g.DrawEllipse(amber, circle);
                }
            }
        }

        private sealed class RingWindow : Form
        {
            private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
                WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
            private readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 250 };
            private MicaWindow.Dib dib;
            private int dpi;
            private Point center;
            private bool shown;

            public RingWindow()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                watch.Tick += (s, e) => HideIfParentsMoved();
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
                if (m.Msg == WM_NCHITTEST) { m.Result = new IntPtr(HTTRANSPARENT); return; }
                if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(MA_NOACTIVATE); return; }
                base.WndProc(ref m);
            }

            public void ShowAt(Point p)
            {
                center = p;
                int d = Native.DpiAt(p);
                if (dib == null || d != dpi)
                {
                    dpi = d;
                    dib?.Dispose();
                    float scale = d / 96f;
                    int size = (int)Math.Ceiling(Diameter * scale) + 2;
                    dib = new MicaWindow.Dib(new Size(size, size));
                    DrawRing(dib.Bitmap, scale);
                }
                var dst = new Native.POINT { X = p.X - dib.Size.Width / 2, Y = p.Y - dib.Size.Height / 2 };
                var sz = new Native.SIZE { cx = dib.Size.Width, cy = dib.Size.Height };
                var src = new Native.POINT();
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz, dib.Hdc, ref src, 0, ref blend, 2); // ULW_ALPHA
                if (!shown)
                {
                    Native.ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
                    shown = true;
                    watch.Start();
                }
                // Stay above other topmost windows, including the session bar.
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }

            /// <summary>The parents moved their own mouse: the ring no longer shows where the helper points.</summary>
            private void HideIfParentsMoved()
            {
                if (!Native.GetCursorPos(out var now)) return;
                int limit = 16 * Math.Max(dpi, 96) / 96;
                if (Math.Abs(now.X - center.X) > limit || Math.Abs(now.Y - center.Y) > limit) HideRing();
            }

            public void HideRing()
            {
                watch.Stop();
                if (!shown) return;
                Native.ShowWindow(Handle, 0); // SW_HIDE
                shown = false;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { watch.Dispose(); dib?.Dispose(); dib = null; }
                base.Dispose(disposing);
            }
        }
    }
}
