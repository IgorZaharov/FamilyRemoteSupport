using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>The helper's view of the parents' screen, with mouse, keyboard and clipboard control.</summary>
    public sealed class ViewerForm : Form
    {
        private readonly HelperSession session;
        private readonly RemoteView view;
        private readonly ToolStrip toolbar;
        private readonly ToolStripButton fullScreenButton;
        private readonly KeyboardHook hook;
        private readonly ClipboardWatcher clipboard;
        private bool ended, fullScreen;
        private FormWindowState stateBeforeFullScreen;

        public ViewerForm(HelperSession session, string ip)
        {
            this.session = session;
            Text = T.ViewerTitle(ip);
            Icon = Ui.AppIcon;
            BackColor = Color.FromArgb(30, 30, 30);
            var area = Screen.PrimaryScreen.WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(area.Left + area.Width / 10, area.Top + area.Height / 10, area.Width * 8 / 10, area.Height * 8 / 10);

            view = new RemoteView(session) { Dock = DockStyle.Fill };
            toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Font = Ui.Font(10.5f), Padding = new Padding(Ui.S(4)), RenderMode = ToolStripRenderMode.System, BackColor = SystemColors.Control };
            var endButton = new ToolStripButton(T.EndSession) { ForeColor = Ui.Red, Font = Ui.Font(10.5f, true) };
            endButton.Click += (s, e) => Close();
            fullScreenButton = new ToolStripButton(T.FullScreen);
            fullScreenButton.Click += (s, e) => ToggleFullScreen();
            toolbar.Items.Add(endButton);
            toolbar.Items.Add(new ToolStripSeparator());
            toolbar.Items.Add(fullScreenButton);
            toolbar.Items.Add(new ToolStripSeparator());
            toolbar.Items.Add(new ToolStripLabel(T.ViewerHint) { ForeColor = Ui.Gray });
            Controls.Add(view);
            Controls.Add(toolbar);

            hook = new KeyboardHook(this);
            hook.Key += (vk, scan, up, ext) => session.SendKey(vk, scan, up, ext);
            // Clipboard text crosses only while this window is in front. A copy made in another
            // program on this PC is sent when the helper comes back to this window.
            var handle = Handle;
            clipboard = new ClipboardWatcher { SendAllowed = () => Native.GetForegroundWindow() == handle };
            clipboard.TextCopied += t => session.SendClipboard(t);
            Activated += (s, e) => clipboard.SendIfChanged();

            session.FrameUpdated += view.FrameArrived;
            session.ClipboardFromParent += t => Ui.Post(this, () =>
            {
                if (Native.GetForegroundWindow() == handle) clipboard.SetText(t);
            });
            session.Ended += r => Ui.Post(this, () => OnEnded(r));

            Deactivate += (s, e) => { hook.ReleaseAll(); view.ReleaseButtons(); };
            Shown += (s, e) => view.Focus();
            FormClosed += (s, e) =>
            {
                hook.ReleaseAll();
                view.ReleaseButtons();
                hook.Dispose();
                clipboard.Dispose();
                if (!ended) { ended = true; session.Stop(); }
            };
        }

        private void OnEnded(Link.CloseReason reason)
        {
            if (ended) return;
            ended = true;
            if (reason != Link.CloseReason.Local)
                Ui.Info(this, reason == Link.CloseReason.PeerEnded ? T.EndedByParent : T.ConnectionLost);
            Close();
        }

        private void ToggleFullScreen()
        {
            fullScreen = !fullScreen;
            if (fullScreen)
            {
                stateBeforeFullScreen = WindowState;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Maximized;
                fullScreenButton.Text = T.ExitFullScreen;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                WindowState = stateBeforeFullScreen;
                fullScreenButton.Text = T.FullScreen;
            }
            view.Focus();
        }
    }

    /// <summary>Paints the remote screen scaled to fit and turns mouse actions into messages.</summary>
    public sealed class RemoteView : Control
    {
        private static readonly Font WaitFont = Ui.Font(14);
        private readonly HelperSession session;
        private readonly HashSet<int> buttonsDown = new HashSet<int>();
        private int invalidatePending;
        private int lastX = -1, lastY = -1;

        public RemoteView(HelperSession session)
        {
            this.session = session;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(30, 30, 30);
            TabStop = true;
        }

        public void FrameArrived()
        {
            if (Interlocked.Exchange(ref invalidatePending, 1) == 0)
                Ui.Post(this, () => { Volatile.Write(ref invalidatePending, 0); Invalidate(); });
        }

        private Rectangle ImageRect(Size remote)
        {
            if (remote.Width <= 0 || remote.Height <= 0 || ClientSize.Width <= 0 || ClientSize.Height <= 0) return Rectangle.Empty;
            float s = Math.Min(ClientSize.Width / (float)remote.Width, ClientSize.Height / (float)remote.Height);
            int w = Math.Max(1, (int)(remote.Width * s)), h = Math.Max(1, (int)(remote.Height * s));
            return new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            lock (session.Decoder.Sync)
            {
                var img = session.Decoder.Screen;
                if (img == null)
                {
                    TextRenderer.DrawText(g, T.WaitingForPicture, WaitFont, ClientRectangle, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                var r = ImageRect(img.Size);
                g.InterpolationMode = r.Width == img.Width ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(img, r);
            }
        }

        private bool Map(Point p, bool clamp, out int x, out int y)
        {
            x = y = 0;
            Size remote;
            lock (session.Decoder.Sync)
            {
                if (session.Decoder.Screen == null) return false;
                remote = session.Decoder.Screen.Size;
            }
            var r = ImageRect(remote);
            if (r.IsEmpty) return false;
            if (!clamp && !r.Contains(p)) return false;
            x = (int)((long)(p.X - r.X) * remote.Width / r.Width);
            y = (int)((long)(p.Y - r.Y) * remote.Height / r.Height);
            x = Math.Max(0, Math.Min(remote.Width - 1, x));
            y = Math.Max(0, Math.Min(remote.Height - 1, y));
            return true;
        }

        private static int ButtonIndex(MouseButtons b) =>
            b == MouseButtons.Left ? 0 : b == MouseButtons.Right ? 1 : b == MouseButtons.Middle ? 2 : -1;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Map(e.Location, buttonsDown.Count > 0, out int x, out int y) && (x != lastX || y != lastY))
            {
                lastX = x; lastY = y;
                session.SendMouseMove(x, y);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int b = ButtonIndex(e.Button);
            if (b >= 0 && Map(e.Location, false, out int x, out int y))
            {
                buttonsDown.Add(b);
                session.SendButton(b, true, x, y);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int b = ButtonIndex(e.Button);
            if (b >= 0 && buttonsDown.Remove(b) && Map(e.Location, true, out int x, out int y))
                session.SendButton(b, false, x, y);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            session.SendWheel(e.Delta, false);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (Form.ActiveForm == FindForm()) Focus();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEHWHEEL = 0x020E;
            if (m.Msg == WM_MOUSEHWHEEL)
            {
                session.SendWheel((short)((m.WParam.ToInt64() >> 16) & 0xFFFF), true);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>Sends button-up for buttons still down, so nothing stays pressed on the parents' PC.</summary>
        public void ReleaseButtons()
        {
            foreach (var b in buttonsDown)
                session.SendButton(b, false, Math.Max(lastX, 0), Math.Max(lastY, 0));
            buttonsDown.Clear();
        }
    }
}
