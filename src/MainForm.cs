using System;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>
    /// The main window, for the person who needs help. Three setup buttons show a green check
    /// mark when their task is done. The green button starts a request: the click is the
    /// approval. The app then connects out to the helper and shows a one-time code to read aloud.
    /// Nothing listens on this PC, and nothing reconnects by itself.
    /// </summary>
    public sealed class MainForm : MicaWindow
    {
        private readonly string addressOverride;
        private readonly TextBlock title, intro, consent, result, codeCaption, code, codeHint, status;
        private readonly FluentButton adminButton, shortcutButton, autostartButton, firewallButton, helpButton, cancelButton, settingsButton, supportButton;
        private readonly object pendingLock = new object();
        private volatile bool cancelRequested;
        private TcpClient pendingClient;
        private int attemptId;
        private bool showingCode, setupRunning;

        private ParentSession session;
        private SessionBar bar;
        private PointerOverlay pointer;
        private ClipboardWatcher clipboard;

        public MainForm(string addressOverride, bool startMinimized) : base(true)
        {
            this.addressOverride = addressOverride;
            Text = T.AppName;
            if (startMinimized) WindowState = FormWindowState.Minimized;

            title = Add(new TextBlock(T.ParentTitle) { Font = Fonts.Subtitle });
            intro = Add(new TextBlock(T.ParentIntro) { Color = t => t.TextSecondary });

            adminButton = Add(new FluentButton(T.RelaunchAsAdmin, ButtonKind.Standard, Icons.Shield) { Click = RelaunchAsAdmin, Glow = true });
            shortcutButton = Add(new FluentButton(T.AddDesktopShortcut, ButtonKind.Standard, Icons.Link) { Click = () => RunSetup(Install.ShortcutArg), Glow = true });
            autostartButton = Add(new FluentButton(T.StartWithWindows, ButtonKind.Standard, Icons.Power) { Click = () => RunSetup(Install.AutostartArg), Glow = true });
            firewallButton = Add(new FluentButton(T.AddFirewallRules, ButtonKind.Standard, Icons.Globe) { Click = () => RunSetup(Install.FirewallArg), Glow = true, Repeatable = true });
            helpButton = Add(new FluentButton(T.AskHelp, ButtonKind.Accent) { Font = Fonts.BodyStrong, Click = StartRequest });
            consent = Add(new TextBlock(T.ParentConsent) { Font = Fonts.Caption, Color = t => t.TextSecondary });
            result = Add(new TextBlock("") { Font = Fonts.BodyStrong, Color = t => t.Info });

            codeCaption = Add(new TextBlock(T.YourCode) { Color = t => t.TextSecondary, Align = StringAlignment.Center });
            code = Add(new TextBlock("") { Font = Fonts.Code, Align = StringAlignment.Center });
            codeHint = Add(new TextBlock(T.ReadCodeAloud) { Font = Fonts.BodyStrong, Align = StringAlignment.Center });
            status = Add(new TextBlock("") { Font = Fonts.Caption, Color = t => t.TextSecondary, Align = StringAlignment.Center });
            cancelButton = Add(new FluentButton(T.Cancel) { Click = CancelRequest });

            settingsButton = Add(new FluentButton(T.SettingsLink, ButtonKind.Link) { Font = Fonts.Caption, Click = OpenSettings });
            supportButton = Add(new FluentButton(T.ProvideSupport, ButtonKind.Link) { Font = Fonts.Caption, Click = () => SupportForm.Open(null) });

            RefreshSetupState();
            LayoutContent();

            Activated += (s, e) => { if (!setupRunning) RefreshSetupState(); };
            FormClosing += (s, e) =>
            {
                CancelRequest();
                session?.Stop();
            };
        }

        // ---------- Layout ----------

        private void LayoutContent()
        {
            // As narrow as possible, but wide enough for the longest setup button on one line.
            int pad = Ui.S(20);
            int widest = SetupButtons.Max(b => b.PreferredWidth);
            int width = Math.Max(Ui.S(380), Math.Min(Ui.S(520), widest + 2 * pad + Ui.S(8))), inner = width - 2 * pad;
            int y = Ui.S(14);
            title.Bounds = new Rectangle(pad, y, width - pad - 2 * CaptionWidth, title.Measure(width - pad - 2 * CaptionWidth));
            y = title.Bounds.Bottom + Ui.S(4);

            bool start = !showingCode;
            foreach (var w in new Widget[] { intro, helpButton, consent, result, settingsButton, supportButton }.Concat(SetupButtons))
                w.Visible = start;
            foreach (var w in new Widget[] { codeCaption, code, codeHint, status, cancelButton })
                w.Visible = !start;

            if (start)
            {
                // The gaps leave room for the yellow glow around buttons that are not done.
                y = Place(intro, pad, y, inner) + Ui.S(16);
                foreach (var b in SetupButtons)
                {
                    b.Bounds = new Rectangle(pad, y, inner, Ui.S(36));
                    y += Ui.S(36) + Ui.S(12);
                }
                y += Ui.S(6);
                helpButton.Bounds = new Rectangle(pad, y, inner, Ui.S(44));
                y = helpButton.Bounds.Bottom + Ui.S(8);
                y = Place(consent, pad, y, inner);
                if (!string.IsNullOrEmpty(result.Text)) y = Place(result, pad, y + Ui.S(8), inner);
                y += Ui.S(10);
                int linkHeight = Ui.S(28);
                settingsButton.Bounds = new Rectangle(pad - Ui.S(8), y, settingsButton.PreferredWidth, linkHeight);
                supportButton.Bounds = new Rectangle(width - pad + Ui.S(8) - supportButton.PreferredWidth, y, supportButton.PreferredWidth, linkHeight);
                y += linkHeight + Ui.S(12);
            }
            else
            {
                y += Ui.S(12);
                y = Place(codeCaption, pad, y, inner);
                y = Place(code, pad, y + Ui.S(2), inner);
                y = Place(codeHint, pad, y + Ui.S(6), inner);
                y = Place(status, pad, y + Ui.S(10), inner);
                int bw = Ui.S(140);
                cancelButton.Bounds = new Rectangle((width - bw) / 2, y + Ui.S(16), bw, Ui.S(32));
                y = cancelButton.Bounds.Bottom + Ui.S(20);
            }
            SetWindowSize(width, y);
        }

        private static int Place(TextBlock t, int x, int y, int width)
        {
            t.Bounds = new Rectangle(x, y, width, t.Measure(width));
            return t.Bounds.Bottom;
        }

        private void ShowStart(string text)
        {
            result.Text = text ?? "";
            showingCode = false;
            LayoutContent();
            FocusWidget(null); // Enter must not start a request: the click is the parents' approval.
        }

        // ---------- Setup buttons ----------

        private FluentButton[] SetupButtons => new[] { adminButton, shortcutButton, autostartButton, firewallButton };

        private void RefreshSetupState()
        {
            adminButton.Done = Install.IsElevated;
            shortcutButton.Done = Install.ShortcutPresent;
            autostartButton.Done = Install.AutostartPresent;
            firewallButton.Done = Install.FirewallPresent(AppSettings.ListenPort);
        }

        private void RelaunchAsAdmin()
        {
            var args = addressOverride != null ? "--address \"" + addressOverride + "\"" : "";
            if (Install.StartElevated(args, false) == true) Application.Exit();
        }

        private async void RunSetup(string what)
        {
            if (setupRunning) return;
            setupRunning = true;
            shortcutButton.Enabled = autostartButton.Enabled = firewallButton.Enabled = false;
            bool? ok;
            try { ok = await Install.RunAsync(what); }
            finally { setupRunning = false; }
            if (IsDisposed) return;
            RefreshSetupState();
            if (ok == false) Ui.Info(this, what == Install.FirewallArg ? T.FirewallFailed : T.SetupFailed);
        }

        // ---------- Request ----------

        private void StartRequest()
        {
            var address = addressOverride ?? AppSettings.HelperAddress;
            if (!AppSettings.TryParseAddress(address, out var host, out var port))
            {
                Ui.Info(this, T.NoAddress);
                return;
            }
            var newCode = Spake2.NewCode();
            code.Text = newCode.Substring(0, 3) + " " + newCode.Substring(3);
            status.Text = T.Connecting;
            showingCode = true;
            LayoutContent();
            FocusWidget(cancelButton);
            cancelRequested = false;
            int id = Interlocked.Increment(ref attemptId);
            new Thread(() => ConnectLoop(id, host, port, newCode)) { IsBackground = true, Name = "connect" }.Start();
        }

        private void CancelRequest()
        {
            cancelRequested = true;
            Interlocked.Increment(ref attemptId);
            lock (pendingLock)
            {
                try { pendingClient?.Close(); } catch { }
                pendingClient = null;
            }
            if (session == null && showingCode) ShowStart("");
        }

        private bool Current(int id) => !cancelRequested && id == Volatile.Read(ref attemptId);

        private void Status(int id, string text) => Ui.Post(this, () => { if (Current(id)) { status.Text = text; LayoutContent(); } });

        private void Finish(int id, string text) => Ui.Post(this, () => { if (Current(id)) ShowStart(text); });

        private void ConnectLoop(int id, string host, int port, string secret)
        {
            var giveUp = DateTime.UtcNow.AddMinutes(15);
            while (Current(id))
            {
                if (DateTime.UtcNow > giveUp) { Finish(id, T.CouldNotConnect); return; }
                Status(id, T.Connecting);
                var client = TryConnect(host, port);
                if (client == null)
                {
                    Status(id, T.HelperNotAnswering);
                    for (int i = 0; i < 40 && Current(id); i++) Thread.Sleep(100);
                    continue;
                }
                lock (pendingLock)
                {
                    if (!Current(id)) { client.Close(); return; }
                    pendingClient = client;
                }
                try
                {
                    var stream = client.GetStream();
                    stream.ReadTimeout = 20 * 60 * 1000; // the helper types the code by hand
                    stream.WriteTimeout = 30000;
                    Status(id, T.WaitingForCode);
                    var channel = Handshake.RunParent(stream, secret);
                    lock (pendingLock)
                    {
                        pendingClient = null;
                        if (!Current(id)) { client.Close(); return; }
                    }
                    Ui.Post(this, () =>
                    {
                        if (Current(id)) StartSession(client, channel);
                        else client.Close();
                    });
                    return;
                }
                catch (WrongCodeException)
                {
                    client.Close();
                    Finish(id, T.CodeRejected);
                    return;
                }
                catch (Exception)
                {
                    client.Close();
                    Finish(id, T.HelperDeclined);
                    return;
                }
            }
        }

        private static TcpClient TryConnect(string host, int port)
        {
            IPAddress[] addresses;
            try { addresses = Dns.GetHostAddresses(host); }
            catch (Exception) { return null; }
            foreach (var a in addresses)
            {
                var c = new TcpClient(a.AddressFamily);
                try
                {
                    var task = c.ConnectAsync(a, port);
                    if (task.Wait(8000) && c.Connected) { c.NoDelay = true; return c; }
                }
                catch (Exception) { }
                c.Close();
            }
            return null;
        }

        private void StartSession(TcpClient client, SecureChannel channel)
        {
            var link = new Link(client, channel, Native.MakeThreadPerMonitorDpiAware);
            session = new ParentSession(link);
            session.Ended += r => Ui.Post(this, EndSession);

            clipboard = new ClipboardWatcher();
            var s = session;
            clipboard.TextCopied += t => s.SendClipboard(t);
            session.ClipboardFromHelper += t => Ui.Post(this, () => clipboard?.SetText(t));

            var b = bar = new SessionBar();
            bar.StopClicked += () => s.Stop();

            var ring = pointer = new PointerOverlay();
            session.HelperPointer += p => { ring.Show(p); b.AvoidPointer(p); };
            bar.Show();
            Hide();
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);
            session.Start();
        }

        private void EndSession()
        {
            if (session == null) return;
            session = null;
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
            clipboard?.Dispose(); clipboard = null;
            pointer?.Dispose(); pointer = null;
            var b = bar; bar = null;
            b?.Close();
            ShowStart(T.HelpFinished);
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void OpenSettings()
        {
            using (var f = new SettingsForm()) f.ShowDialog(this);
        }
    }
}
