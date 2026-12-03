using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Dopomoha
{
    /// <summary>Colors of the Windows 11 light or dark theme (values from the WinUI design tokens).</summary>
    public sealed class Theme
    {
        public bool Dark;
        public Color Text, TextSecondary, TextDisabled, Background;
        public Color Fill, FillHover, FillPressed, FillDisabled, Stroke;
        public Color Accent, AccentHover, AccentPressed, AccentDisabled, OnAccent;
        public Color Success, Error, Info, CaptionHover, CaptionPressed, CloseHover, Glow;

        public static bool SystemIsDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch (Exception) { return false; }
        }

        public static Theme FromSystem() => SystemIsDark() ? DarkTheme() : LightTheme();

        public static Theme LightTheme() => new Theme
        {
            Dark = false,
            Text = Color.FromArgb(228, 0, 0, 0),
            TextSecondary = Color.FromArgb(158, 0, 0, 0),
            TextDisabled = Color.FromArgb(110, 0, 0, 0),
            Background = Color.FromArgb(243, 243, 243),
            Fill = Color.FromArgb(179, 255, 255, 255),
            FillHover = Color.FromArgb(128, 249, 249, 249),
            FillPressed = Color.FromArgb(77, 249, 249, 249),
            FillDisabled = Color.FromArgb(77, 249, 249, 249),
            Stroke = Color.FromArgb(28, 0, 0, 0),
            Accent = Color.FromArgb(22, 128, 61),
            AccentHover = Color.FromArgb(230, 22, 128, 61),
            AccentPressed = Color.FromArgb(204, 22, 128, 61),
            AccentDisabled = Color.FromArgb(55, 0, 0, 0),
            OnAccent = Color.White,
            Success = Color.FromArgb(15, 123, 15),
            Error = Color.FromArgb(196, 43, 28),
            Info = Color.FromArgb(0, 95, 184),
            CaptionHover = Color.FromArgb(10, 0, 0, 0),
            CaptionPressed = Color.FromArgb(18, 0, 0, 0),
            CloseHover = Color.FromArgb(196, 43, 28),
            Glow = Color.FromArgb(240, 175, 0),
        };

        public static Theme DarkTheme() => new Theme
        {
            Dark = true,
            Text = Color.White,
            TextSecondary = Color.FromArgb(197, 255, 255, 255),
            TextDisabled = Color.FromArgb(110, 255, 255, 255),
            Background = Color.FromArgb(32, 32, 32),
            Fill = Color.FromArgb(15, 255, 255, 255),
            FillHover = Color.FromArgb(21, 255, 255, 255),
            FillPressed = Color.FromArgb(8, 255, 255, 255),
            FillDisabled = Color.FromArgb(11, 255, 255, 255),
            Stroke = Color.FromArgb(24, 255, 255, 255),
            Accent = Color.FromArgb(34, 150, 74),
            AccentHover = Color.FromArgb(230, 34, 150, 74),
            AccentPressed = Color.FromArgb(204, 34, 150, 74),
            AccentDisabled = Color.FromArgb(40, 255, 255, 255),
            OnAccent = Color.White,
            Success = Color.FromArgb(108, 203, 95),
            Error = Color.FromArgb(255, 153, 164),
            Info = Color.FromArgb(96, 205, 255),
            CaptionHover = Color.FromArgb(15, 255, 255, 255),
            CaptionPressed = Color.FromArgb(10, 255, 255, 255),
            CloseHover = Color.FromArgb(196, 43, 28),
            Glow = Color.FromArgb(255, 205, 40),
        };
    }

    /// <summary>Glyphs of the Segoe Fluent Icons font (Segoe MDL2 Assets on older systems).</summary>
    public static class Icons
    {
        public const string Close = "\uE8BB", Minimize = "\uE921", Check = "\uE73E", Shield = "\uEA18",
            Link = "\uE71B", Power = "\uE7E8", Globe = "\uE774";

        private static FontFamily family;

        public static FontFamily Family
        {
            get
            {
                if (family == null)
                {
                    using (var installed = new InstalledFontCollection())
                    {
                        var names = installed.Families.Select(f => f.Name).ToList();
                        var name = names.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
                        try { family = new FontFamily(name); }
                        catch (ArgumentException) { family = FontFamily.GenericSansSerif; }
                    }
                }
                return family;
            }
        }

        public static Font Font(float px) => new Font(Family, px * Ui.Scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    /// <summary>Fonts in the Windows 11 type ramp. Sizes are pixels at 96 DPI and scale with the system DPI.</summary>
    public static class Fonts
    {
        public static readonly Font Caption = Make(12, false);
        public static readonly Font Body = Make(14, false);
        public static readonly Font BodyStrong = Make(14, true);
        public static readonly Font Subtitle = Make(20, true);
        public static readonly Font Code = Make(36, true);
        public static readonly Font Digit = Make(24, true);

        private static Font Make(float px, bool semibold)
        {
            string family = semibold ? "Segoe UI Semibold" : "Segoe UI";
            try { return new Font(family, px * Ui.Scale, FontStyle.Regular, GraphicsUnit.Pixel); }
            catch (ArgumentException) { return new Font("Segoe UI", px * Ui.Scale, semibold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        }

        private static readonly Bitmap measureBitmap = new Bitmap(1, 1);
        private static readonly Graphics measure = CreateMeasure();

        private static Graphics CreateMeasure()
        {
            var g = Graphics.FromImage(measureBitmap);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            return g;
        }

        public static readonly StringFormat Wrap = new StringFormat(StringFormatFlags.LineLimit) { Trimming = StringTrimming.None };
        public static readonly StringFormat Line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };

        public static int Height(string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            lock (measure) return (int)Math.Ceiling(measure.MeasureString(text, font, width, Wrap).Height);
        }

        public static int Width(string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            lock (measure) return (int)Math.Ceiling(measure.MeasureString(text, font, int.MaxValue, Line).Width);
        }
    }

    [Flags]
    public enum WidgetState { None = 0, Hover = 1, Pressed = 2, Focused = 4 }

    /// <summary>A part of a <see cref="MicaWindow"/> that draws itself and can react to the mouse and keyboard.</summary>
    public abstract class Widget
    {
        internal MicaWindow Owner;
        private bool visible = true, enabled = true;
        public Rectangle Bounds;
        public Action Click;

        public bool Visible { get => visible; set { if (visible != value) { visible = value; Changed(); } } }
        public bool Enabled { get => enabled; set { if (enabled != value) { enabled = value; Changed(); } } }

        /// <summary>True for widgets that take mouse input (the rest of the window drags the window).</summary>
        public virtual bool Interactive => Click != null;
        public virtual bool Focusable => Visible && Enabled && Interactive;
        public virtual Cursor Cursor => Cursors.Default;

        protected void Changed() => Owner?.Invalidate();

        public abstract void Paint(Graphics g, Theme t, WidgetState s);

        /// <summary>Key handling while the widget has the focus. Return true if the key was used.</summary>
        public virtual bool HandleKey(Keys key) => false;
        public virtual bool HandleChar(char c) => false;
        public virtual ContextMenuStrip Menu => null;

        /// <summary>True while the widget changes on its own (the window then repaints it about 30 times a second).</summary>
        public virtual bool Animating => false;

        /// <summary>The area that the widget paints, which can be larger than <see cref="Bounds"/>.</summary>
        public virtual Rectangle PaintBounds => Bounds;

        protected static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected static void DrawFocus(Graphics g, Theme t, Rectangle r)
        {
            var f = RectangleF.FromLTRB(r.Left - Ui.S(3) + 0.5f, r.Top - Ui.S(3) + 0.5f, r.Right + Ui.S(3) - 0.5f, r.Bottom + Ui.S(3) - 0.5f);
            using (var path = Round(f, Ui.S(7)))
            using (var pen = new Pen(t.Text, Ui.S(2)))
                g.DrawPath(pen, path);
        }
    }

    /// <summary>Text that wraps inside its bounds. It takes no input.</summary>
    public sealed class TextBlock : Widget
    {
        private string text;
        public Font Font = Fonts.Body;
        public Func<Theme, Color> Color = t => t.Text;
        public StringAlignment Align = StringAlignment.Near;

        public TextBlock(string text) { this.text = text; }

        public string Text { get => text; set { if (text != value) { text = value; Changed(); } } }

        public int Measure(int width) => Fonts.Height(text, Font, width);

        public override void Paint(Graphics g, Theme t, WidgetState s)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var b = new SolidBrush(Color(t)))
            using (var f = new StringFormat(Fonts.Wrap) { Alignment = Align })
                g.DrawString(text, Font, b, new RectangleF(Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height + Ui.S(4)), f);
        }
    }

    /// <summary>A small colored circle in front of a status text.</summary>
    public sealed class StatusDot : Widget
    {
        private Func<Theme, Color> color = t => t.Success;
        public Func<Theme, Color> Color { get => color; set { color = value; Changed(); } }

        public override void Paint(Graphics g, Theme t, WidgetState s)
        {
            using (var b = new SolidBrush(color(t))) g.FillEllipse(b, Bounds);
        }
    }

    public enum ButtonKind { Standard, Accent, Link }

    /// <summary>A Windows 11 style button. A setup button shows a green check mark when its task is done.</summary>
    public sealed class FluentButton : Widget
    {
        private string text, glyph;
        private bool done;
        public ButtonKind Kind;
        public Font Font = Fonts.Body;

        public FluentButton(string text, ButtonKind kind = ButtonKind.Standard, string glyph = null)
        {
            this.text = text;
            Kind = kind;
            this.glyph = glyph;
        }

        public string Text { get => text; set { if (text != value) { text = value; Changed(); } } }
        public string Glyph { get => glyph; set { if (glyph != value) { glyph = value; Changed(); } } }

        /// <summary>A yellow pulsing glow asks the user to press the button. It shows only while the button is enabled and not done.</summary>
        public bool Glow;
        public static int GlowSize => Ui.S(7);

        public bool Glowing => Glow && Visible && Enabled && !done;
        public override bool Animating => Glowing;
        public override Rectangle PaintBounds => Glowing ? Rectangle.Inflate(Bounds, GlowSize + 1, GlowSize + 1) : Bounds;

        /// <summary>A done button that can be pressed again: it shows the check mark but stays enabled.</summary>
        public bool Repeatable;

        /// <summary>A done button is disabled (unless repeatable) and shows a green check mark in front of its text.</summary>
        public bool Done
        {
            get => done;
            set { if (done != value) { done = value; Changed(); } Enabled = !value || Repeatable; }
        }

        public override bool Interactive => true;
        public override bool Focusable => Visible && Enabled && Click != null;
        public override Cursor Cursor => Kind == ButtonKind.Link && Enabled ? Cursors.Hand : Cursors.Default;

        public override void Paint(Graphics g, Theme t, WidgetState s)
        {
            var r = new RectangleF(Bounds.X + 0.5f, Bounds.Y + 0.5f, Bounds.Width - 1, Bounds.Height - 1);
            bool hover = Enabled && (s & WidgetState.Hover) != 0, pressed = Enabled && (s & WidgetState.Pressed) != 0;
            Color textColor;
            float pulse = Owner?.GlowPulse ?? 1f;
            if (Glowing) DrawGlow(g, t, r, pulse);

            if (Kind == ButtonKind.Link)
            {
                textColor = !Enabled ? t.TextDisabled : pressed ? t.TextSecondary : t.Info;
                if (hover || pressed)
                    using (var path = Round(r, Ui.S(4)))
                    using (var b = new SolidBrush(pressed ? t.CaptionPressed : t.CaptionHover))
                        g.FillPath(b, path);
            }
            else
            {
                Color fill, stroke;
                if (Kind == ButtonKind.Accent)
                {
                    fill = !Enabled ? t.AccentDisabled : pressed ? t.AccentPressed : hover ? t.AccentHover : t.Accent;
                    stroke = System.Drawing.Color.FromArgb(Enabled ? 40 : 0, 0, 0, 0);
                    textColor = Enabled ? t.OnAccent : t.TextDisabled;
                }
                else
                {
                    fill = !Enabled ? t.FillDisabled : pressed ? t.FillPressed : hover ? t.FillHover : t.Fill;
                    stroke = t.Stroke;
                    textColor = done ? t.TextSecondary : !Enabled ? t.TextDisabled : pressed ? t.TextSecondary : t.Text;
                }
                using (var path = Round(r, Ui.S(4)))
                {
                    using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                    using (var p = new Pen(stroke, 1)) g.DrawPath(p, path);
                    if (Glowing)
                        using (var p = new Pen(Color.FromArgb((int)(140 + 115 * pulse), t.Glow), Ui.Scale * 1.5f))
                            g.DrawPath(p, path);
                }
            }

            string icon = done ? Icons.Check : glyph;
            int pad = Ui.S(12);
            var textRect = new RectangleF(Bounds.X + pad, Bounds.Y, Bounds.Width - 2 * pad, Bounds.Height);
            var format = new StringFormat(Fonts.Line) { Alignment = icon == null && Kind != ButtonKind.Link ? StringAlignment.Center : StringAlignment.Near };
            if (Kind == ButtonKind.Link) { pad = Ui.S(8); textRect = new RectangleF(Bounds.X + pad, Bounds.Y, Bounds.Width - 2 * pad, Bounds.Height); }
            if (icon != null)
            {
                var iconColor = done ? t.Success : textColor;
                using (var f = Icons.Font(done ? 16 : 16))
                using (var b = new SolidBrush(iconColor))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    var iconRect = new RectangleF(Bounds.X + pad, Bounds.Y, Ui.S(20), Bounds.Height);
                    g.DrawString(icon, f, b, iconRect, fmt);
                    if (done)
                    {
                        // A slightly thicker check mark: draw it a second time one pixel to the right.
                        iconRect.Offset(Ui.Scale * 0.6f, 0);
                        g.DrawString(icon, f, b, iconRect, fmt);
                    }
                }
                textRect = new RectangleF(Bounds.X + pad + Ui.S(30), Bounds.Y, Bounds.Width - pad * 2 - Ui.S(30), Bounds.Height);
            }
            using (var b = new SolidBrush(textColor))
                g.DrawString(text, Font, b, textRect, format);
            format.Dispose();
            if ((s & WidgetState.Focused) != 0) DrawFocus(g, t, Bounds);
        }

        /// <summary>Soft rings around the button. They fade out to the outside, and their strength follows <paramref name="pulse"/> (0 to 1).</summary>
        private static void DrawGlow(Graphics g, Theme t, RectangleF r, float pulse)
        {
            int n = GlowSize;
            float level = 0.35f + 0.65f * pulse;
            for (int i = n; i >= 1; i--)
            {
                float k = 1f - (i - 1f) / n;
                int alpha = (int)(level * 110 * k * k);
                if (alpha <= 0) continue;
                var ring = RectangleF.Inflate(r, i, i);
                using (var path = Round(ring, Ui.S(4) + i))
                using (var p = new Pen(Color.FromArgb(alpha, t.Glow), 1.5f))
                    g.DrawPath(p, path);
            }
        }

        public override bool HandleKey(Keys key)
        {
            if ((key == Keys.Enter || key == Keys.Space) && Enabled) { Click?.Invoke(); return true; }
            return false;
        }

        public int PreferredWidth => Fonts.Width(text, Font) + Ui.S(Kind == ButtonKind.Link ? 18 : 28) + (glyph != null || done ? Ui.S(30) : 0);
    }

    /// <summary>Minimize or close button in the top right corner.</summary>
    public sealed class CaptionButton : Widget
    {
        private readonly string glyph;
        private readonly bool close;

        public CaptionButton(string glyph, bool close) { this.glyph = glyph; this.close = close; }

        public override bool Interactive => true;
        public override bool Focusable => false;

        public override void Paint(Graphics g, Theme t, WidgetState s)
        {
            bool hover = (s & WidgetState.Hover) != 0, pressed = (s & WidgetState.Pressed) != 0;
            Color glyphColor = t.Text;
            if (hover || pressed)
            {
                Color fill = close ? (pressed ? System.Drawing.Color.FromArgb(230, t.CloseHover) : t.CloseHover) : pressed ? t.CaptionPressed : t.CaptionHover;
                if (close) glyphColor = System.Drawing.Color.White;
                using (var b = new SolidBrush(fill))
                {
                    if (close)
                    {
                        // The top right corner of the window is round: keep the red fill inside it.
                        var r = new RectangleF(Bounds.X, Bounds.Y - Ui.S(8), Bounds.Width + Ui.S(8), Bounds.Height + Ui.S(8));
                        using (var path = Round(r, Ui.S(8))) { g.SetClip(Bounds); g.FillPath(b, path); g.ResetClip(); }
                    }
                    else g.FillRectangle(b, Bounds);
                }
            }
            using (var f = Icons.Font(10))
            using (var b = new SolidBrush(glyphColor))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, f, b, Bounds, fmt);
        }
    }

    /// <summary>Six boxes for the 6-digit code. Takes digits, Backspace, Delete, and Ctrl+V.</summary>
    public sealed class CodeEntry : Widget
    {
        private string digits = "";
        private ContextMenuStrip menu;
        public event Action Submit;
        public event Action TextChanged;

        public const int Length = 6;
        public static int CellWidth => Ui.S(36);
        public static int CellGap => Ui.S(6);
        public static int GroupGap => Ui.S(14);
        public static int PreferredWidth => Length * CellWidth + (Length - 2) * CellGap + GroupGap;
        public static int PreferredHeight => Ui.S(44);

        public string Digits
        {
            get => digits;
            set
            {
                var v = new string((value ?? "").Where(c => c >= '0' && c <= '9').Take(Length).ToArray());
                if (v != digits) { digits = v; Changed(); TextChanged?.Invoke(); }
            }
        }

        public override bool Interactive => true;
        public override bool Focusable => Visible && Enabled;
        public override Cursor Cursor => Cursors.IBeam;

        public override ContextMenuStrip Menu
        {
            get
            {
                if (menu == null)
                {
                    menu = new ContextMenuStrip();
                    menu.Items.Add(T.MenuPaste, null, (s, e) => Paste());
                }
                return menu;
            }
        }

        private void Paste()
        {
            try { if (Clipboard.ContainsText()) Digits = Clipboard.GetText(); }
            catch (ExternalException) { }
        }

        public override bool HandleKey(Keys key)
        {
            if (!Enabled) return false;
            switch (key)
            {
                case Keys.Back: if (digits.Length > 0) Digits = digits.Substring(0, digits.Length - 1); return true;
                case Keys.Delete: case Keys.Escape: Digits = ""; return true;
                case Keys.Control | Keys.V: case Keys.Shift | Keys.Insert: Paste(); return true;
                case Keys.Enter: Submit?.Invoke(); return true;
            }
            return false;
        }

        public override bool HandleChar(char c)
        {
            if (!Enabled || c < '0' || c > '9') return false;
            if (digits.Length < Length) Digits = digits + c;
            return true;
        }

        public override void Paint(Graphics g, Theme t, WidgetState s)
        {
            bool focused = (s & WidgetState.Focused) != 0 || (Owner != null && Owner.FocusedWidget == this && Owner.ContainsFocus);
            int x = Bounds.X;
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var textBrush = new SolidBrush(Enabled ? t.Text : t.TextDisabled))
            {
                for (int i = 0; i < Length; i++)
                {
                    var cell = new RectangleF(x + 0.5f, Bounds.Y + 0.5f, CellWidth - 1, Bounds.Height - 1);
                    bool current = focused && Enabled && (i == digits.Length || (i == Length - 1 && digits.Length == Length));
                    using (var path = Round(cell, Ui.S(4)))
                    {
                        using (var b = new SolidBrush(Enabled ? (current ? (t.Dark ? System.Drawing.Color.FromArgb(180, 30, 30, 30) : System.Drawing.Color.White) : t.Fill) : t.FillDisabled))
                            g.FillPath(b, path);
                        using (var p = new Pen(t.Stroke, 1)) g.DrawPath(p, path);
                    }
                    if (current)
                        using (var b = new SolidBrush(t.Accent))
                            g.FillRectangle(b, cell.X + Ui.S(1), cell.Bottom - Ui.S(2), cell.Width - Ui.S(2), Ui.S(2));
                    if (i < digits.Length)
                        g.DrawString(digits[i].ToString(), Fonts.Digit, textBrush, cell, fmt);
                    x += CellWidth + (i == 2 ? GroupGap : CellGap);
                }
            }
        }
    }

    /// <summary>
    /// A window without the standard title bar. Windows 11 fills it with the Mica material.
    /// All content is drawn by widgets into one 32-bit buffer with correct alpha, so text stays
    /// sharp over Mica. On older systems the window gets a solid background instead.
    /// </summary>
    public abstract class MicaWindow : Form
    {
        private readonly List<Widget> widgets = new List<Widget>();
        private Widget hover, pressed, focused;
        private bool keyboardFocus;
        private Dib buffer;
        protected Theme Th = Theme.FromSystem();
        public bool MicaActive { get; private set; }
        protected readonly CaptionButton CloseButton, MinimizeButton;
        private readonly Timer animation = new Timer { Interval = 33 };
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly bool animationsEnabled = Native.ClientAreaAnimationsEnabled();

        /// <summary>The glow strength, from 0 to 1, one pulse every 1.6 seconds. Always 1 if Windows animations are off.</summary>
        public float GlowPulse => animationsEnabled ? (float)(0.5 - 0.5 * Math.Cos(clock.Elapsed.TotalSeconds * 2 * Math.PI / 1.6)) : 1f;

        public static int CaptionWidth => Ui.S(46);
        public static int CaptionHeight => Ui.S(32);

        protected MicaWindow(bool minimizeBox)
        {
            Icon = Ui.AppIcon;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            base.MinimizeBox = minimizeBox;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);

            CloseButton = Add(new CaptionButton(Icons.Close, true) { Click = Close });
            if (minimizeBox) MinimizeButton = Add(new CaptionButton(Icons.Minimize, false) { Click = () => WindowState = FormWindowState.Minimized });

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            animation.Tick += (s, e) => Animate();
        }

        /// <summary>Repaints only the widgets that animate, and only while the window is on screen.</summary>
        private void Animate()
        {
            if (!animationsEnabled || !Visible || WindowState == FormWindowState.Minimized) return;
            Rectangle? area = null;
            foreach (var w in widgets)
                if (w.Visible && w.Animating) area = area.HasValue ? Rectangle.Union(area.Value, w.PaintBounds) : w.PaintBounds;
            if (area.HasValue) Invalidate(area.Value);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                animation.Dispose();
                buffer?.Dispose();
                buffer = null;
            }
            base.Dispose(disposing);
        }

        public Widget FocusedWidget => focused;

        protected TW Add<TW>(TW w) where TW : Widget
        {
            w.Owner = this;
            widgets.Add(w);
            return w;
        }

        /// <summary>Sets the size of the whole window (there is no frame) and keeps its top edge in place.</summary>
        protected void SetWindowSize(int width, int height)
        {
            var size = new Size(width, height);
            if (Size == size) return;
            if (IsHandleCreated && Visible && WindowState == FormWindowState.Normal)
            {
                var b = Bounds;
                var area = Screen.FromControl(this).WorkingArea;
                int top = Math.Max(area.Top, Math.Min(b.Top, area.Bottom - height));
                Bounds = new Rectangle(b.Left + (b.Width - width) / 2, top, width, height);
            }
            else Size = size;
            PlaceCaptionButtons();
            Invalidate();
        }

        private void PlaceCaptionButtons()
        {
            int w = Size.Width;
            CloseButton.Bounds = new Rectangle(w - CaptionWidth, 0, CaptionWidth, CaptionHeight);
            if (MinimizeButton != null) MinimizeButton.Bounds = new Rectangle(w - 2 * CaptionWidth, 0, CaptionWidth, CaptionHeight);
        }

        public void FocusWidget(Widget w)
        {
            focused = w;
            Invalidate();
        }

        // ---------- Window frame and Mica ----------

        /// <summary>
        /// Without WS_SYSMENU, DWM draws no caption buttons of its own over the Mica area.
        /// WS_MINIMIZEBOX stays, so a click on the taskbar button still minimizes the window.
        /// </summary>
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style &= ~0x00080000; // WS_SYSMENU
                cp.Style |= 0x00020000;  // WS_MINIMIZEBOX
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyBackdrop();
            animation.Start();
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_FRAMECHANGED | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            PlaceCaptionButtons();
        }

        private void ApplyBackdrop()
        {
            try
            {
                int dark = Th.Dark ? 1 : 0;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
                int round = Native.DWMWCP_ROUND;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
                int backdrop = Native.DWMSBT_MAINWINDOW;
                MicaActive = Environment.OSVersion.Version.Build >= 22621
                    && Native.DwmSetWindowAttribute(Handle, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, 4) == 0;
                var margins = new Native.MARGINS { Left = MicaActive ? -1 : 0, Right = MicaActive ? -1 : 0, Top = MicaActive ? -1 : 0, Bottom = MicaActive ? -1 : 0 };
                if (Native.DwmExtendFrameIntoClientArea(Handle, ref margins) != 0) MicaActive = false;
            }
            catch (DllNotFoundException) { MicaActive = false; }
            catch (EntryPointNotFoundException) { MicaActive = false; }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Color) return;
            Ui.Post(this, () =>
            {
                var t = Theme.FromSystem();
                if (t.Dark == Th.Dark) return;
                Th = t;
                ApplyBackdrop();
                Invalidate();
            });
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0083: // WM_NCCALCSIZE: the whole window is client area, so there is no title bar.
                    if (m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
                    break;
                case 0x0084: // WM_NCHITTEST: empty space drags the window.
                    base.WndProc(ref m);
                    if (m.Result == (IntPtr)1)
                    {
                        long lp = m.LParam.ToInt64();
                        var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                        if (HitTest(p) == null) m.Result = (IntPtr)2; // HTCAPTION
                    }
                    return;
                case 0x0014: // WM_ERASEBKGND
                    m.Result = (IntPtr)1;
                    return;
            }
            base.WndProc(ref m);
        }

        // ---------- Painting ----------

        protected override void OnPaintBackground(PaintEventArgs e) { }

        /// <summary>How many times the window was painted (the tests use it to see the animation).</summary>
        public int PaintCount { get; private set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintCount++;
            var size = ClientSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            if (buffer == null || buffer.Size != size)
            {
                buffer?.Dispose();
                buffer = new Dib(size);
            }
            var clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, size));
            using (var g = Graphics.FromImage(buffer.Bitmap))
            {
                g.SetClip(clip);
                Render(g, MicaActive);
            }
            var hdc = e.Graphics.GetHdc();
            try { Native.BitBlt(hdc, clip.X, clip.Y, clip.Width, clip.Height, buffer.Hdc, clip.X, clip.Y, Native.SRCCOPY); }
            finally { e.Graphics.ReleaseHdc(hdc); }
        }

        /// <summary>Draws the window. With <paramref name="transparent"/>, the background is left for Mica.</summary>
        public void Render(Graphics g, bool transparent)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(transparent ? Color.Transparent : Th.Background);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            foreach (var w in widgets)
            {
                if (!w.Visible) continue;
                var s = WidgetState.None;
                if (w == hover) s |= WidgetState.Hover;
                if (w == pressed && w == hover) s |= WidgetState.Pressed;
                if (w == focused && keyboardFocus && ContainsFocus) s |= WidgetState.Focused;
                g.PixelOffsetMode = PixelOffsetMode.None;
                w.Paint(g, Th, s);
            }
        }

        // ---------- Mouse ----------

        private Widget HitTest(Point p)
        {
            for (int i = widgets.Count - 1; i >= 0; i--)
            {
                var w = widgets[i];
                if (w.Visible && w.Interactive && w.Bounds.Contains(p)) return w;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var w = HitTest(e.Location);
            if (w != hover) { hover = w; Invalidate(); }
            Cursor = w?.Cursor ?? Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var w = HitTest(e.Location);
            if (w == null || !w.Enabled) return;
            if (e.Button == MouseButtons.Left)
            {
                pressed = w;
                if (w.Focusable) { focused = w; keyboardFocus = w is CodeEntry; }
                Invalidate();
            }
            else if (e.Button == MouseButtons.Right && w.Menu != null)
            {
                focused = w;
                w.Menu.Show(this, e.Location);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var w = pressed;
            pressed = null;
            Invalidate();
            if (w != null && e.Button == MouseButtons.Left && w.Enabled && w.Bounds.Contains(e.Location)) w.Click?.Invoke();
        }

        protected override void OnActivated(EventArgs e) { base.OnActivated(e); Invalidate(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Invalidate(); }

        // ---------- Keyboard ----------

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & ~Keys.Shift) == Keys.Tab)
            {
                MoveFocus((keyData & Keys.Shift) == 0);
                return true;
            }
            if (focused != null && focused.Visible && focused.HandleKey(keyData))
            {
                keyboardFocus = true;
                Invalidate();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled && focused != null && focused.Visible && focused.HandleKey(e.KeyData)) { e.Handled = true; Invalidate(); }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!e.Handled && focused != null && focused.Visible && focused.HandleChar(e.KeyChar)) { e.Handled = true; Invalidate(); }
        }

        private void MoveFocus(bool forward)
        {
            var list = widgets.Where(w => w.Focusable).ToList();
            if (list.Count == 0) return;
            int i = list.IndexOf(focused);
            i = i < 0 ? (forward ? 0 : list.Count - 1) : (i + (forward ? 1 : -1) + list.Count) % list.Count;
            focused = list[i];
            keyboardFocus = true;
            Invalidate();
        }

        /// <summary>A 32-bit top-down DIB section. GDI+ draws into it with real alpha, then GDI copies it to the window.</summary>
        internal sealed class Dib : IDisposable
        {
            public readonly Size Size;
            public readonly Bitmap Bitmap;
            public readonly IntPtr Hdc;
            private readonly IntPtr hbitmap, old;

            public Dib(Size size)
            {
                Size = size;
                var header = new Native.BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)),
                    biWidth = size.Width,
                    biHeight = -size.Height,
                    biPlanes = 1,
                    biBitCount = 32,
                };
                hbitmap = Native.CreateDIBSection(IntPtr.Zero, ref header, 0, out var bits, IntPtr.Zero, 0);
                if (hbitmap == IntPtr.Zero) throw new OutOfMemoryException();
                Hdc = Native.CreateCompatibleDC(IntPtr.Zero);
                old = Native.SelectObject(Hdc, hbitmap);
                Bitmap = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits);
            }

            public void Dispose()
            {
                Bitmap.Dispose();
                Native.SelectObject(Hdc, old);
                Native.DeleteDC(Hdc);
                Native.DeleteObject(hbitmap);
            }
        }
    }
}
