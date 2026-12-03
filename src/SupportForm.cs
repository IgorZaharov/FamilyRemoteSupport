using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace Dopomoha
{
    /// <summary>
    /// The helper's window. It shows the router setup steps and listens on a TCP port while it is
    /// open. The helper types the code that the parents read aloud and clicks "Connect". The code
    /// can be typed before or after the request arrives. Only one request or session at a time.
    /// </summary>
    public sealed class SupportForm : MicaWindow
    {
        private static SupportForm instance;

        /// <summary>Opens the window, or brings the open one to the front.</summary>
        public static void Open(int? portOverride)
        {
            if (instance != null && !instance.IsDisposed)
            {
                if (instance.WindowState == FormWindowState.Minimized) instance.WindowState = FormWindowState.Normal;
                instance.Activate();
                return;
            }
            instance = new SupportForm(portOverride);
            instance.FormClosed += (s, e) => instance = null;
            Program.ShowWindow(instance);
        }

        private readonly int port;
        private readonly TextBlock title, statusText, routerHeading, codeHeading, message;
        private readonly StatusDot statusDot;
        private readonly List<(TextBlock number, TextBlock text)> steps = new List<(TextBlock, TextBlock)>();
        private readonly FluentButton retryButton, connectButton, declineButton;
        private readonly CodeEntry codeEntry;
        private readonly System.Windows.Forms.Timer watchPending;
        private TcpListener listener;
        private int busy; // 1 while a request or session runs
        private ViewerForm viewer;
        private bool listening, working, autoSubmit;
        private Pending pending;

        private sealed class Pending
        {
            public TcpClient Client;
            public HelperHandshake Handshake;
            public string Ip;
        }

        public SupportForm(int? portOverride) : base(true)
        {
            port = portOverride ?? AppSettings.ListenPort;
            Text = T.AppName + " — " + T.ProvideSupport;

            title = Add(new TextBlock(T.ProvideSupport) { Font = Fonts.Subtitle });
            statusDot = Add(new StatusDot());
            statusText = Add(new TextBlock("") { Font = Fonts.BodyStrong });
            retryButton = Add(new FluentButton(T.Retry, ButtonKind.Link) { Font = Fonts.Caption, Click = StartListening });
            routerHeading = Add(new TextBlock(T.RouterHeading) { Font = Fonts.BodyStrong });
            var stepTexts = new[] { T.RouterStep1, T.RouterStep2, T.RouterStep3(port, LocalAddresses()), T.RouterStep4, T.RouterStep5, T.RouterStep6 };
            for (int i = 0; i < stepTexts.Length; i++)
            {
                var n = Add(new TextBlock((i + 1) + ".") { Color = t => t.TextSecondary });
                var s = Add(new TextBlock(stepTexts[i]));
                steps.Add((n, s));
            }
            codeHeading = Add(new TextBlock(T.CodeHeading) { Font = Fonts.BodyStrong });
            codeEntry = Add(new CodeEntry());
            codeEntry.Submit += Submit;
            codeEntry.TextChanged += () => { if (!working) SetMessage("", false); };
            connectButton = Add(new FluentButton(T.Connect, ButtonKind.Accent) { Font = Fonts.BodyStrong, Click = Submit });
            message = Add(new TextBlock(""));
            declineButton = Add(new FluentButton(T.Decline) { Click = Decline });

            UpdateStatus();
            LayoutContent();

            // A parent who cancels closes the connection. Notice it while nobody types the code.
            watchPending = new System.Windows.Forms.Timer { Interval = 1000 };
            watchPending.Tick += (s, e) => CheckPendingAlive();

            Load += (s, e) => { StartListening(); watchPending.Start(); };
            Shown += (s, e) => FocusWidget(codeEntry);
            FormClosing += (s, e) =>
            {
                watchPending.Stop();
                StopListening();
                ClosePending();
                viewer?.Close();
            };
            FormClosed += (s, e) => watchPending.Dispose();
        }

        // ---------- Layout ----------

        private void LayoutContent()
        {
            int width = Ui.S(480), pad = Ui.S(20), inner = width - 2 * pad;
            int y = Ui.S(14);
            title.Bounds = new Rectangle(pad, y, width - pad - 2 * CaptionWidth, title.Measure(width - pad - 2 * CaptionWidth));
            y = title.Bounds.Bottom + Ui.S(4);

            int dot = Ui.S(18);
            int statusWidth = inner - dot - (retryButton.Visible ? retryButton.PreferredWidth : 0);
            statusText.Bounds = new Rectangle(pad + dot, y, statusWidth, statusText.Measure(statusWidth));
            statusDot.Bounds = new Rectangle(pad, y + Ui.S(5), Ui.S(10), Ui.S(10));
            if (retryButton.Visible) retryButton.Bounds = new Rectangle(statusText.Bounds.Right, y - Ui.S(4), retryButton.PreferredWidth, Ui.S(28));
            y = statusText.Bounds.Bottom + Ui.S(16);

            y = Place(routerHeading, pad, y, inner) + Ui.S(6);
            int numberWidth = Ui.S(22);
            foreach (var (n, s) in steps)
            {
                n.Bounds = new Rectangle(pad, y, numberWidth, n.Measure(numberWidth));
                y = Math.Max(n.Bounds.Bottom, Place(s, pad + numberWidth, y, inner - numberWidth)) + Ui.S(6);
            }
            y += Ui.S(12);

            y = Place(codeHeading, pad, y, inner) + Ui.S(8);
            codeEntry.Bounds = new Rectangle(pad, y, CodeEntry.PreferredWidth, CodeEntry.PreferredHeight);
            int connectWidth = inner - CodeEntry.PreferredWidth - Ui.S(12);
            connectButton.Bounds = new Rectangle(codeEntry.Bounds.Right + Ui.S(12), y, connectWidth, CodeEntry.PreferredHeight);
            y = codeEntry.Bounds.Bottom + Ui.S(10);

            message.Visible = !string.IsNullOrEmpty(message.Text);
            if (message.Visible) y = Place(message, pad, y, inner) + Ui.S(6);
            if (declineButton.Visible)
            {
                int bw = declineButton.PreferredWidth;
                declineButton.Bounds = new Rectangle(width - pad - bw, y + Ui.S(4), bw, Ui.S(32));
                y = declineButton.Bounds.Bottom + Ui.S(6);
            }
            SetWindowSize(width, y + Ui.S(14));
        }

        private static int Place(TextBlock t, int x, int y, int width)
        {
            t.Bounds = new Rectangle(x, y, width, t.Measure(width));
            return t.Bounds.Bottom;
        }

        /// <summary>The status line starts with a colored dot: green while listening, red on error.</summary>
        private void UpdateStatus()
        {
            string text;
            Func<Theme, Color> color;
            if (Volatile.Read(ref busy) == 1 && viewer != null) { text = T.SessionActive; color = t => t.Info; }
            else if (listening) { text = T.Listening(port); color = t => t.Success; }
            else { text = T.PortBusy(port); color = t => t.Error; }
            statusText.Text = text;
            statusDot.Color = color;
            retryButton.Visible = !listening && listener == null && IsHandleCreated;
            declineButton.Visible = pending != null && !working;
            connectButton.Enabled = !working;
            codeEntry.Enabled = !working;
        }

        private void SetMessage(string text, bool error)
        {
            message.Text = text ?? "";
            message.Color = error ? (Func<Theme, Color>)(t => t.Error) : t => t.TextSecondary;
            UpdateStatus();
            LayoutContent();
        }

        // ---------- Listening ----------

        private static string LocalAddresses()
        {
            try
            {
                var list = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Select(u => u.Address)
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    .Select(a => a.ToString())
                    .Distinct()
                    .ToList();
                return list.Count > 0 ? string.Join(", ", list) : T.NoLocalAddress;
            }
            catch (Exception) { return T.NoLocalAddress; }
        }

        private void StartListening()
        {
            if (listener != null) return;
            try
            {
                var l = new TcpListener(IPAddress.IPv6Any, port);
                l.Server.DualMode = true;
                l.Start();
                listener = l;
                listening = true;
                new Thread(() => AcceptLoop(l)) { IsBackground = true, Name = "accept" }.Start();
                AppSettings.ListenPort = port;
            }
            catch (Exception)
            {
                listener = null;
                listening = false;
            }
            UpdateStatus();
            LayoutContent();
        }

        private void StopListening()
        {
            var l = listener;
            listener = null;
            listening = false;
            try { l?.Stop(); } catch { }
        }

        private const int MaxPendingConnections = 8;
        private const int RequestsPerAddressPerMinute = 3;
        private int pendingConnections;
        private readonly Dictionary<string, Queue<DateTime>> recentRequests = new Dictionary<string, Queue<DateTime>>();

        private void AcceptLoop(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch (Exception) { return; } // stopped
                if (Interlocked.Increment(ref pendingConnections) > MaxPendingConnections)
                {
                    Interlocked.Decrement(ref pendingConnections);
                    c.Close();
                    continue;
                }
                new Thread(() => ReadRequest(c)) { IsBackground = true, Name = "request" }.Start();
            }
        }

        /// <summary>
        /// Reads the request within 10 seconds in total. Only a valid request takes the single
        /// session slot, so a port scanner or a slow sender cannot block the parents.
        /// </summary>
        private void ReadRequest(TcpClient c)
        {
            HelperHandshake hs;
            int done = 0;
            var deadline = new System.Threading.Timer(_ => { if (Interlocked.CompareExchange(ref done, 1, 0) == 0) c.Close(); }, null, 10000, Timeout.Infinite);
            try
            {
                c.NoDelay = true;
                var stream = c.GetStream();
                stream.ReadTimeout = 10000;
                stream.WriteTimeout = 20000;
                hs = new HelperHandshake(stream);
                hs.ReadHello();
                if (Interlocked.CompareExchange(ref done, 1, 0) != 0) throw new TimeoutException();
            }
            catch (Exception)
            {
                c.Close();
                return;
            }
            finally
            {
                deadline.Dispose();
                Interlocked.Decrement(ref pendingConnections);
            }
            if (!AllowRequestFrom(Link.DescribeEndpoint(c)) || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                c.Close();
                return;
            }
            c.GetStream().ReadTimeout = 20000;
            var p = new Pending { Client = c, Handshake = hs, Ip = Link.DescribeEndpoint(c) };
            if (!IsHandleCreated || IsDisposed) { c.Close(); Volatile.Write(ref busy, 0); return; }
            Ui.Post(this, () => OnRequest(p));
        }

        /// <summary>Limits how often one address can send a request.</summary>
        private bool AllowRequestFrom(string ip)
        {
            lock (recentRequests)
            {
                var now = DateTime.UtcNow;
                if (!recentRequests.TryGetValue(ip, out var q)) recentRequests[ip] = q = new Queue<DateTime>();
                while (q.Count > 0 && now - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
                if (q.Count >= RequestsPerAddressPerMinute) return false;
                q.Enqueue(now);
                return true;
            }
        }

        // ---------- Code ----------

        private void OnRequest(Pending p)
        {
            pending = p;
            BringToUser();
            if (autoSubmit && Spake2.NormalizeCode(codeEntry.Digits) != null) Submit();
            else SetMessage(T.RequestArrived(p.Ip), false);
            FocusWidget(codeEntry);
        }

        private void Submit()
        {
            if (working) return;
            var secret = Spake2.NormalizeCode(codeEntry.Digits);
            if (secret == null) { SetMessage(T.EnterSixDigits, true); FocusWidget(codeEntry); return; }
            var p = pending;
            if (p == null)
            {
                autoSubmit = true;
                SetMessage(T.WaitingForRequest, false);
                return;
            }
            autoSubmit = false;
            working = true;
            SetMessage(T.CheckingCode, false);
            new Thread(() =>
            {
                HelperHandshake.Outcome outcome;
                SecureChannel ch = null;
                int left = 0;
                try { outcome = p.Handshake.TryCode(secret, out ch, out left); }
                catch (Exception) { Ui.Post(this, () => { working = false; Fail(p, T.LostDuringCode); }); return; }
                Ui.Post(this, () =>
                {
                    working = false;
                    switch (outcome)
                    {
                        case HelperHandshake.Outcome.Success:
                            StartSession(p, ch);
                            break;
                        case HelperHandshake.Outcome.WrongCodeRetry:
                            codeEntry.Digits = "";
                            SetMessage(T.WrongCode(left), true);
                            FocusWidget(codeEntry);
                            break;
                        default:
                            Fail(p, T.WrongCodeFinal);
                            break;
                    }
                });
            }) { IsBackground = true, Name = "code" }.Start();
        }

        private void Fail(Pending p, string text)
        {
            if (pending == p) ClosePending();
            codeEntry.Digits = "";
            SetMessage(text, true);
        }

        private void Decline()
        {
            if (working) return;
            ClosePending();
            SetMessage("", false);
        }

        private void ClosePending()
        {
            var p = pending;
            pending = null;
            if (p == null) return;
            try { p.Client.Close(); } catch { }
            if (viewer == null) Volatile.Write(ref busy, 0);
        }

        /// <summary>The parents send nothing while they wait, so a readable socket means that they left.</summary>
        private void CheckPendingAlive()
        {
            var p = pending;
            if (p == null || working) return;
            bool gone;
            try { gone = p.Client.Client.Poll(0, SelectMode.SelectRead) && p.Client.Client.Available == 0; }
            catch (Exception) { gone = true; }
            if (!gone) return;
            ClosePending();
            SetMessage(T.RequestCancelled, false);
        }

        private void StartSession(Pending p, SecureChannel channel)
        {
            pending = null;
            codeEntry.Digits = "";
            try
            {
                var session = new HelperSession(new Link(p.Client, channel));
                viewer = new ViewerForm(session, p.Ip);
                viewer.FormClosed += (s, e) =>
                {
                    viewer = null;
                    Volatile.Write(ref busy, 0);
                    if (!IsDisposed) SetMessage("", false);
                };
                SetMessage("", false);
                viewer.Show();
                session.Start();
            }
            catch (Exception)
            {
                try { p.Client.Close(); } catch { }
                viewer?.Dispose();
                viewer = null;
                Volatile.Write(ref busy, 0);
                SetMessage(T.ConnectionLost, true);
            }
        }

        private void BringToUser()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            var fi = new Native.FLASHWINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.FLASHWINFO)), hwnd = Handle, dwFlags = 3 | 12, uCount = 5 };
            Native.FlashWindowEx(ref fi);
            System.Media.SystemSounds.Asterisk.Play();
        }
    }
}
