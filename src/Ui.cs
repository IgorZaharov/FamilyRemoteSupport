using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>Small layout helpers. Sizes in pixels are scaled for the system DPI.</summary>
    public static class Ui
    {
        public static readonly float Scale;
        public static readonly Color Green = Color.FromArgb(22, 128, 61);
        public static readonly Color Red = Color.FromArgb(185, 28, 28);
        public static readonly Color Blue = Color.FromArgb(37, 99, 235);
        public static readonly Color Gray = Color.FromArgb(90, 90, 90);
        private static Icon appIcon;

        static Ui()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
        }

        public static int S(int v) => (int)Math.Round(v * Scale);

        public static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                {
                    try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                    catch (Exception) { appIcon = SystemIcons.Application; }
                }
                return appIcon;
            }
        }

        public static Font Font(float points, bool bold = false) =>
            new Font("Segoe UI", points, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);

        public static Label Text(string text, float points, bool bold = false, Color? color = null, int maxWidth = 560)
        {
            return new Label
            {
                Text = text,
                Font = Font(points, bold),
                ForeColor = color ?? Color.Black,
                AutoSize = true,
                MaximumSize = new Size(S(maxWidth), 0),
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.None,
                Margin = new Padding(S(4)),
                UseMnemonic = false,
            };
        }

        public static Button Button(string text, float points, int width, int height, Color back, Color fore, bool bold = false)
        {
            var b = new Button
            {
                Text = text,
                Font = Font(points, bold),
                Size = new Size(S(width), S(height)),
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.None,
                Margin = new Padding(S(6)),
                Cursor = Cursors.Hand,
                UseMnemonic = false,
            };
            b.FlatAppearance.BorderColor = ControlPaint.Dark(back);
            return b;
        }

        /// <summary>A Ukrainian context menu for a text box (the built-in one follows the Windows language).</summary>
        public static void AddTextMenu(TextBox box)
        {
            var m = new ContextMenuStrip();
            m.Items.Add(T.MenuCut, null, (s, e) => box.Cut());
            m.Items.Add(T.MenuCopy, null, (s, e) => box.Copy());
            m.Items.Add(T.MenuPaste, null, (s, e) => box.Paste());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(T.MenuSelectAll, null, (s, e) => box.SelectAll());
            box.ContextMenuStrip = m;
        }

        /// <summary>Runs an action on the UI thread of a control, if the control still exists.</summary>
        public static void Post(Control c, Action a)
        {
            if (c == null || c.IsDisposed || !c.IsHandleCreated) return;
            try { c.BeginInvoke(a); }
            catch (InvalidOperationException) { } // also covers ObjectDisposedException
        }

        public static void Info(IWin32Window owner, string text) => MessageForm.Show(owner, text, false);
        public static bool Ask(IWin32Window owner, string text) => MessageForm.Show(owner, text, true);
    }

    /// <summary>A message box with Ukrainian buttons.</summary>
    public sealed class MessageForm : Form
    {
        private MessageForm(string text, bool question)
        {
            Text = T.AppName;
            Icon = Ui.AppIcon;
            Font = Ui.Font(10);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Ui.S(16));
            BackColor = Color.White;
            TopMost = true; // never hidden behind other windows

            var label = Ui.Text(text, 10.5f, false, null, 380);
            label.TextAlign = ContentAlignment.MiddleLeft;
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Anchor = AnchorStyles.None, WrapContents = false };
            var ok = Ui.Button(question ? T.Yes : T.Ok, 10, 110, 34, Ui.Blue, Color.White);
            ok.DialogResult = DialogResult.OK;
            buttons.Controls.Add(ok);
            AcceptButton = ok;
            if (question)
            {
                var no = Ui.Button(T.No, 10, 110, 34, Color.Gainsboro, Color.Black);
                no.DialogResult = DialogResult.Cancel;
                buttons.Controls.Add(no);
                CancelButton = no;
            }
            else CancelButton = ok;

            var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
            t.Controls.Add(label, 0, 0);
            t.Controls.Add(buttons, 0, 1);
            label.Anchor = AnchorStyles.Left;
            label.Margin = new Padding(Ui.S(4), Ui.S(4), Ui.S(4), Ui.S(16));
            Controls.Add(t);
        }

        public static bool Show(IWin32Window owner, string text, bool question)
        {
            using (var f = new MessageForm(text, question))
            {
                if (owner == null) f.StartPosition = FormStartPosition.CenterScreen;
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }
    }

    /// <summary>Parents' settings: the helper's address.</summary>
    public sealed class SettingsForm : Form
    {
        private readonly TextBox box;

        public SettingsForm()
        {
            Text = T.SettingsTitle;
            Icon = Ui.AppIcon;
            Font = Ui.Font(10);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Ui.S(16));
            BackColor = Color.White;

            var label = Ui.Text(T.HelperAddressLabel, 10, false, null, 400);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Anchor = AnchorStyles.Left;
            box = new TextBox { Font = Ui.Font(12), Width = Ui.S(400), Text = AppSettings.HelperAddress, Margin = new Padding(Ui.S(4), Ui.S(8), Ui.S(4), Ui.S(16)) };
            Ui.AddTextMenu(box);

            var save = Ui.Button(T.Save, 10, 120, 34, Ui.Blue, Color.White);
            save.Click += (s, e) => OnSave();
            var cancel = Ui.Button(T.Cancel, 10, 120, 34, Color.Gainsboro, Color.Black);
            cancel.DialogResult = DialogResult.Cancel;
            var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false };
            buttons.Controls.Add(save);
            buttons.Controls.Add(cancel);
            AcceptButton = save; CancelButton = cancel;

            var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill };
            t.Controls.Add(label, 0, 0);
            t.Controls.Add(box, 0, 1);
            t.Controls.Add(buttons, 0, 2);
            Controls.Add(t);
        }

        private void OnSave()
        {
            if (!AppSettings.TryParseAddress(box.Text, out _, out _))
            {
                Ui.Info(this, T.BadAddress);
                return;
            }
            AppSettings.HelperAddress = box.Text.Trim();
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>
    /// A small bar that stays on top of the parents' screen during a session.
    /// It shows that someone is helping, and it ends the session with one click.
    /// </summary>
    public sealed class SessionBar : Form
    {
        public event Action StopClicked;
        private bool stopping;

        public SessionBar()
        {
            Text = T.AppName;
            Icon = Ui.AppIcon;
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(255, 236, 153);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Ui.S(6), Ui.S(2), Ui.S(2), Ui.S(2));

            var label = Ui.Text(T.BeingHelped, 9, true, Color.Black, 400);
            label.Margin = new Padding(Ui.S(2));
            label.Cursor = Cursors.SizeAll;
            label.MouseDown += (s, e) => { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); }; // drag
            var stop = Ui.Button(T.StopHelp, 9, 140, 24, Ui.Red, Color.White, true);
            stop.Margin = new Padding(Ui.S(4), Ui.S(1), Ui.S(1), Ui.S(1));
            stop.Width = TextRenderer.MeasureText(T.StopHelp, stop.Font).Width + Ui.S(20);
            stop.Click += (s, e) => RequestStop();

            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Ui.S(4), Ui.S(1), Ui.S(1), Ui.S(1)), WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = Padding.Empty };
            label.Anchor = AnchorStyles.Left;
            row.Controls.Add(label);
            row.Controls.Add(stop);
            Controls.Add(row);
            FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) RequestStop(); };

            // Other topmost windows can cover the bar, and the bar can be dragged off screen.
            // Every 2 seconds, put it back on top and back on the screen.
            var keepVisible = new Timer { Interval = 2000 };
            keepVisible.Tick += (s, e) =>
            {
                var area = Screen.PrimaryScreen.WorkingArea;
                if (!area.IntersectsWith(Bounds) || Top < area.Top || Bottom > area.Bottom)
                    Location = Home(atTop);
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
            };
            Shown += (s, e) => keepVisible.Start();
            FormClosed += (s, e) => keepVisible.Dispose();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 | 0x00000008; // WS_EX_TOOLWINDOW | WS_EX_TOPMOST
                return cp;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Location = Home(false);
        }

        private bool atTop;

        /// <summary>The bar's place: centered at the bottom of the work area (above the taskbar), or at the top.</summary>
        public Point Home(bool top)
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            int gap = Ui.S(4);
            return new Point(area.Left + (area.Width - Width) / 2, top ? area.Top + gap : area.Bottom - Height - gap);
        }

        /// <summary>
        /// Moves the bar to the other edge of the screen when the helper's pointer comes near it,
        /// so that the bar never covers what the helper wants to click. Any thread.
        /// The point is in physical pixels.
        /// </summary>
        public void AvoidPointer(Point physical)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke(new Action(() => Avoid(physical))); } catch (InvalidOperationException) { }
        }

        private void Avoid(Point physical)
        {
            var pt = new Native.POINT { X = physical.X, Y = physical.Y };
            Native.PhysicalToLogicalPoint(Handle, ref pt);
            var zone = Bounds;
            zone.Inflate(Ui.S(24), Ui.S(24));
            if (!zone.Contains(pt.X, pt.Y)) return;
            atTop = !atTop;
            Location = Home(atTop);
        }

        private void RequestStop()
        {
            if (stopping) return;
            stopping = true;
            StopClicked?.Invoke();
        }
    }
}
