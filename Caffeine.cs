// Caffeine: an Android-style keep-awake tile for the Windows 11 taskbar.
// Copyright (C) 2026 kaixenberg
// SPDX-License-Identifier: GPL-3.0-or-later
//
// Click the cup to open the tile. Tap the tile to cycle:
// Off > 5 min > 10 min > 30 min > infinite > Off.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Caffeine")]
[assembly: AssemblyProduct("Caffeine")]
[assembly: AssemblyVersion("1.0.0.0")]

public static class Native
{
    public const uint ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2, ES_CONTINUOUS = 0x80000000;
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [StructLayout(LayoutKind.Sequential)]
    public struct Margins { public int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct IconId { public int Size; public IntPtr Window; public uint Id; public Guid Guid; }

    [DllImport("shell32.dll")] public static extern int Shell_NotifyIconGetRect(ref IconId id, out Rect rect);

    public static bool AnimationsEnabled
    {
        get { int on = 1; SystemParametersInfo(0x1042, 0, ref on, 0); return on != 0; } // SPI_GETCLIENTAREAANIMATION
    }}

public static class Theme
{
    const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string AccentKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    public static bool Light
    {
        get { object v = Registry.GetValue(Personalize, "SystemUsesLightTheme", 0); return v is int && (int)v == 1; }
    }

    public static bool Transparency
    {
        get { object v = Registry.GetValue(Personalize, "EnableTransparency", 1); return !(v is int) || (int)v != 0; }
    }

    // Quick Settings tiles use a light accent shade in dark mode and a dark one in light mode.
    public static Color Accent
    {
        get
        {
            byte[] p = Registry.GetValue(AccentKey, "AccentPalette", null) as byte[];
            int i = Light ? 16 : 4;
            if (p == null || p.Length < i + 3) return Light ? Color.FromArgb(0, 95, 184) : Color.FromArgb(96, 205, 255);
            return Color.FromArgb(p[i], p[i + 1], p[i + 2]);
        }
    }
}

public static class Cup
{
    // Draws the cup on a 16x16 design grid scaled into the given square.
    public static void Draw(Graphics g, RectangleF r, Color color, bool on)
    {
        GraphicsState saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(r.Width / 16f, r.Height / 16f);
        using (Pen pen = new Pen(color, 1.25f))
        using (SolidBrush brush = new SolidBrush(color))
        using (GraphicsPath body = new GraphicsPath())
        {
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            body.AddLine(2.2f, 5.5f, 11.2f, 5.5f);
            body.AddLine(11.2f, 5.5f, 11.2f, 9.5f);
            body.AddArc(5.2f, 6.5f, 6f, 6f, 0, 90);
            body.AddArc(2.2f, 6.5f, 6f, 6f, 90, 90);
            body.CloseFigure();
            if (on) g.FillPath(brush, body);
            g.DrawPath(pen, body);
            g.DrawArc(pen, 9.2f, 6.4f, 4.6f, 4f, -90, 180);
            g.DrawLine(pen, 2.2f, 14.6f, 11.2f, 14.6f);
            if (on)
            {
                g.DrawLine(pen, 4.9f, 1.4f, 4.9f, 3.2f);
                g.DrawLine(pen, 8.5f, 1.4f, 8.5f, 3.2f);
            }
        }
        g.Restore(saved);
    }

    public static Bitmap Render(int size, Color color, bool on)
    {
        Bitmap bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp)) Draw(g, new RectangleF(0, 0, size, size), color, on);
        return bmp;
    }
}

// Panel with one Quick Settings style tile. Like Twinkle Tray's panel it slides out of the
// taskbar, takes focus, and stays open until focus moves elsewhere.
public class Flyout : Form
{
    const int SlideMs = 180;

    public bool On;
    public string Status = "Off";
    public event EventHandler TileClicked;

    readonly float scale;
    readonly System.Windows.Forms.Timer slide = new System.Windows.Forms.Timer();
    readonly Stopwatch clock = new Stopwatch();
    Point from, to;
    bool acrylic, hover;
    DateTime openedAt, hiddenAt;

    public Flyout()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        BackColor = Color.Black;
        Text = "Caffeine";
        ClientSize = new Size(S(136), S(118));
        slide.Interval = 10;
        slide.Tick += delegate { SlideStep(); };
    }

    int S(float v) { return (int)Math.Round(v * scale); }

    RectangleF TileRect { get { return new RectangleF(S(12), S(12), ClientSize.Width - S(24), S(52)); } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80; // tool window: keep it out of Alt+Tab
            return cp;
        }
    }

    // Visible now, or closed by the very mouse press that is being handled.
    public bool OpenOrJustClosed
    {
        get { return Visible || (DateTime.UtcNow - hiddenAt).TotalMilliseconds < 250; }
    }

    public void Open(Point anchor)
    {
        // DWM draws acrylic as flat grey once a borderless window has been hidden and shown again,
        // so every opening gets a fresh window.
        if (IsHandleCreated) RecreateHandle();
        ApplyBackdrop();
        Screen screen = Screen.FromPoint(anchor);
        Rectangle wa = screen.WorkingArea, all = screen.Bounds;
        bool top = wa.Top > all.Top || (wa.Bottom == all.Bottom && anchor.Y < all.Top + all.Height / 2);
        bool left = wa.Left > all.Left;
        int gap = S(12);
        // Centre on the icon, but stay on screen.
        int x = left ? wa.Left + gap : Math.Max(wa.Left + gap, Math.Min(anchor.X - Width / 2, wa.Right - Width - gap));
        to = new Point(x, top ? wa.Top + gap : wa.Bottom - Height - gap);
        from = Native.AnimationsEnabled ? new Point(to.X, top ? wa.Top : wa.Bottom - Height) : to;
        Location = from;
        hover = false;
        openedAt = DateTime.UtcNow;
        Show();
        Activate();
        clock.Restart();
        slide.Start();
    }

    public void Dismiss()
    {
        if (!Visible) return;
        slide.Stop();
        hiddenAt = DateTime.UtcNow;
        Hide();
    }

    // Safety net: if Windows never gave us focus, Deactivate would never fire.
    public void CloseIfUnfocused()
    {
        if (Visible && (DateTime.UtcNow - openedAt).TotalMilliseconds > 400 && Native.GetForegroundWindow() != Handle) Dismiss();
    }

    void SlideStep()
    {
        double t = Math.Min(1, clock.ElapsedMilliseconds / (double)SlideMs);
        double eased = 1 - (1 - t) * (1 - t);
        Location = new Point(to.X, from.Y + (int)Math.Round((to.Y - from.Y) * eased));
        if (t >= 1) slide.Stop();
    }

    void ApplyBackdrop()
    {
        acrylic = false;
        try
        {
            int round = 2, dark = Theme.Light ? 0 : 1, backdrop = Theme.Transparency ? 3 : 1; // 3 = acrylic, 1 = none
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
            Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            bool ok = Native.DwmSetWindowAttribute(Handle, 38, ref backdrop, 4) == 0 && backdrop == 3;
            int m = ok ? -1 : 0;
            Native.Margins margins = new Native.Margins { Left = m, Right = m, Top = m, Bottom = m };
            acrylic = Native.DwmExtendFrameIntoClientArea(Handle, ref margins) == 0 && ok;
        }
        catch (DllNotFoundException) { }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Dismiss();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 only hides the panel.
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(); }
        base.OnFormClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Dismiss();
        else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) RaiseTileClicked();
        base.OnKeyDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && TileRect.Contains(e.Location)) RaiseTileClicked();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetHover(TileRect.Contains(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false); }

    void SetHover(bool value)
    {
        if (hover == value) return;
        hover = value;
        Invalidate();
    }

    void RaiseTileClicked() { if (TileClicked != null) TileClicked(this, EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e) { PaintTile(e.Graphics); }

    public void PaintTile(Graphics g)
    {
        bool light = Theme.Light;
        Color text = light ? Color.FromArgb(27, 27, 27) : Color.White;
        Color tile = On ? Theme.Accent : (light ? Color.FromArgb(179, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255));
        if (hover) tile = On ? Color.FromArgb(225, tile) : (light ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(36, 255, 255, 255));
        Color glyph = On ? (light ? Color.White : Color.Black) : text;
        g.Clear(acrylic ? Color.Transparent : (light ? Color.FromArgb(243, 243, 243) : Color.FromArgb(36, 36, 36)));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        RectangleF r = TileRect;
        float d = S(8);
        using (GraphicsPath p = new GraphicsPath())
        using (SolidBrush b = new SolidBrush(tile))
        {
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            g.FillPath(b, p);
        }
        float s = S(20);
        Cup.Draw(g, new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s), glyph, On);

        using (Font name = new Font("Segoe UI", S(12), GraphicsUnit.Pixel))
        using (Font status = new Font("Segoe UI", S(11), GraphicsUnit.Pixel))
        using (StringFormat f = new StringFormat())
        using (SolidBrush t = new SolidBrush(text))
        using (SolidBrush dim = new SolidBrush(Color.FromArgb(180, text)))
        {
            f.Alignment = StringAlignment.Center;
            g.DrawString("Caffeine", name, t, new RectangleF(0, S(70), ClientSize.Width, S(20)), f);
            g.DrawString(Status, status, dim, new RectangleF(0, S(89), ClientSize.Width, S(20)), f);
        }
    }
}

public class CaffeineApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Minutes per step; 0 = off, -1 = until turned off.
    static readonly int[] Steps = { 0, 5, 10, 30, -1 };

    readonly NotifyIcon tray = new NotifyIcon();
    readonly Flyout flyout = new Flyout();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly ToolStripMenuItem[] items = new ToolStripMenuItem[Steps.Length];
    int step;
    DateTime endsAt;
    bool closeOnMouseUp;

    public bool On { get { return Steps[step] != 0; } }

    public CaffeineApp()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        string[] names = { "Off", "5 minutes", "10 minutes", "30 minutes", "Until I turn it off" };
        for (int i = 0; i < Steps.Length; i++)
        {
            int index = i;
            items[i] = new ToolStripMenuItem(names[i], null, delegate { SetStep(index); });
            menu.Items.Add(items[i]);
        }
        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem startup = new ToolStripMenuItem("Start with Windows");
        startup.Click += delegate { SetStartup(!StartupEnabled()); };
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { ExitThread(); }));
        menu.Opening += delegate { startup.Checked = StartupEnabled(); };
        if (StartupEnabled()) SetStartup(true); // keep the path right if the exe was moved

        tray.ContextMenuStrip = menu;
        // Pressing the icon takes focus from an open panel and so closes it; remember that,
        // or releasing the button would open it straight away again.
        tray.MouseDown += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) closeOnMouseUp = flyout.OpenOrJustClosed;
        };
        tray.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (closeOnMouseUp) flyout.Dismiss();
            else flyout.Open(IconCenter());
            closeOnMouseUp = false;
        };
        flyout.TileClicked += delegate { Cycle(); };
        flyout.VisibleChanged += delegate { UpdateText(); UpdateTimer(); };
        timer.Interval = 500;
        timer.Tick += delegate { Tick(); };
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

        SetStep(0);
        tray.Visible = true;
    }

    // Centre of the clicked icon, so the panel lines up wherever on the icon the click landed.
    // NotifyIcon keeps its window and id private; without them the cursor is close enough.
    Point IconCenter()
    {
        Point cursor = Cursor.Position;
        BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        FieldInfo window = typeof(NotifyIcon).GetField("window", hidden), id = typeof(NotifyIcon).GetField("id", hidden);
        if (window == null || id == null) return cursor;
        NativeWindow owner = window.GetValue(tray) as NativeWindow;
        if (owner == null) return cursor;

        Native.IconId icon = new Native.IconId();
        icon.Size = Marshal.SizeOf(typeof(Native.IconId));
        icon.Window = owner.Handle;
        icon.Id = Convert.ToUInt32(id.GetValue(tray));
        Native.Rect r;
        if (Native.Shell_NotifyIconGetRect(ref icon, out r) != 0) return cursor;
        Rectangle bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        // Taskbars on other monitors show a copy of the icon, but only the main one is reported.
        return bounds.Contains(cursor) ? new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2) : cursor;
    }

    public void Cycle() { SetStep((step + 1) % Steps.Length); }

    public void SetStep(int index)
    {
        step = index;
        if (Steps[step] > 0) endsAt = DateTime.UtcNow.AddMinutes(Steps[step]);
        uint keep = On ? Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED : 0;
        bool ok = Native.SetThreadExecutionState(Native.ES_CONTINUOUS | keep) != 0;
        if (!ok && On)
        {
            step = 0;
            tray.ShowBalloonTip(4000, "Caffeine", "Windows refused the keep-awake request.", ToolTipIcon.Error);
        }
        for (int i = 0; i < items.Length; i++) items[i].Checked = i == step;
        UpdateIcon();
        UpdateText();
        UpdateTimer();
    }

    void UpdateTimer() { timer.Enabled = Steps[step] > 0 || flyout.Visible; }

    void Tick()
    {
        if (Steps[step] > 0 && DateTime.UtcNow >= endsAt) SetStep(0);
        UpdateText();
        flyout.CloseIfUnfocused();
    }

    public string StatusText()
    {
        if (Steps[step] == 0) return "Off";
        if (Steps[step] < 0) return "\u221E";
        int left = Math.Max(0, (int)Math.Ceiling((endsAt - DateTime.UtcNow).TotalSeconds));
        return string.Format("{0}:{1:00}", left / 60, left % 60);
    }

    void UpdateText()
    {
        string s = StatusText();
        string tip = "Caffeine: " + (s == "\u221E" ? "on until turned off" : s == "Off" ? "off" : s + " left");
        if (tray.Text != tip) tray.Text = tip;
        if (flyout.Status != s || flyout.On != On)
        {
            flyout.Status = s;
            flyout.On = On;
            flyout.Invalidate();
        }
    }

    void UpdateIcon()
    {
        Color c = On ? Theme.Accent : (Theme.Light ? Color.FromArgb(27, 27, 27) : Color.White);
        using (Bitmap bmp = Cup.Render(SystemInformation.SmallIconSize.Width, c, On))
        {
            IntPtr h = bmp.GetHicon();
            Icon old = tray.Icon;
            using (Icon temp = Icon.FromHandle(h)) tray.Icon = (Icon)temp.Clone();
            // Clone shares the handle in .NET Framework, so copies are released with the old icon.
            if (old != null) { IntPtr oh = old.Handle; old.Dispose(); Native.DestroyIcon(oh); }
        }
    }

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color) UpdateIcon();
    }

    static bool StartupEnabled()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("CaffeineTile") != null;
    }

    static void SetStartup(bool enable)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (enable) k.SetValue("CaffeineTile", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("CaffeineTile", false);
        }
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        timer.Stop();
        Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
        tray.Visible = false;
        tray.Dispose();
        flyout.Dispose();
        base.ExitThreadCore();
    }
}

public static class Program
{
    [STAThread]
    public static void Main()
    {
        bool first;
        using (Mutex mutex = new Mutex(true, "CaffeineTile.SingleInstance", out first))
        {
            if (!first) return;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new CaffeineApp());
            GC.KeepAlive(mutex);
        }
    }
}
