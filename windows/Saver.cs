// ASCII Reef as a Windows screen saver.
//
// Windows starts a .scr with /s to run it, /p <window> to show it small in the settings, and /c to set it up.
// The scenes are the site's (web/): the engine as WebAssembly, drawn with WebGL, here in a WebView2 on every
// display. Nothing is fetched from the network.
//
// Built by build.ps1 with the C# 5 compiler that comes with Windows, so no newer syntax.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("ASCII Reef")]
[assembly: AssemblyProduct("ASCII Reef")]
[assembly: AssemblyDescription("ASCII Reef screen saver")]
[assembly: AssemblyVersion("1.9.0.0")]

static class Program
{
    /// where the page and the WebView2 libraries are: next to the program in a build, else where Setup puts them
    public static string Home;

    [STAThread]
    static void Main(string[] args)
    {
        string own = AppDomain.CurrentDomain.BaseDirectory;
        Home = File.Exists(Path.Combine(own, @"page\index.html"))
            ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ASCII Reef");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            if (!name.StartsWith("Microsoft.Web.WebView2.")) return null;
            string file = Path.Combine(Home, name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // "/c:1234", "/p 1234", "-s", "/S"
        string first = args.Length > 0 ? args[0].TrimStart('/', '-').ToLowerInvariant() : "c";
        string mode = first.Length > 0 ? first.Substring(0, 1) : "c";
        long window = 0;
        int colon = first.IndexOf(':');
        if (colon >= 0) long.TryParse(first.Substring(colon + 1), out window);
        else if (args.Length > 1) long.TryParse(args[1], out window);

        if (mode == "s") RunSaver();
        else if (mode == "p") { if (window != 0) Application.Run(new Preview(new IntPtr(window))); }
        else RunSettings(new IntPtr(window));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RunSaver() { Application.Run(new Saver()); }

    static void RunSettings(IntPtr owner)
    {
        using (var form = new SettingsForm())
        {
            if (owner != IntPtr.Zero && Native.IsWindow(owner)) form.ShowDialog(new Owner(owner));
            else { form.StartPosition = FormStartPosition.CenterScreen; form.ShowDialog(); }
        }
    }

    public static Image Still()
    {
        return Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("still.png"));
    }

    class Owner : IWin32Window
    {
        readonly IntPtr handle;
        public Owner(IntPtr h) { handle = h; }
        public IntPtr Handle { get { return handle; } }
    }
}

/// What the user can choose, in %APPDATA%\AsciiReef\settings.ini, "key = value" a line.
class Settings
{
    public static readonly string[] Scenes = { "random", "reef", "aquarium", "forest", "surface" };
    public static readonly int[] Rates = { 30, 60, 0 };

    public string Scene = "random";
    // off, unlike on the Mac: while a program plays sound Windows does not put the computer to sleep
    public bool Music = false;
    public int Volume = 60;
    public int CharSize = 100;
    public int Fps = 30;

    static string FilePath
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"AsciiReef\settings.ini"); }
    }

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            foreach (string line in File.ReadAllLines(FilePath))
            {
                int at = line.IndexOf('=');
                if (at < 0) continue;
                string key = line.Substring(0, at).Trim(), value = line.Substring(at + 1).Trim();
                int n;
                bool whole = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                if (key == "scene" && Array.IndexOf(Scenes, value) >= 0) s.Scene = value;
                else if (key == "music") s.Music = value == "1";
                else if (key == "volume" && whole) s.Volume = Math.Min(Math.Max(n, 0), 100);
                else if (key == "charSize" && whole) s.CharSize = Math.Min(Math.Max(n, 25), 200);
                else if (key == "fps" && whole && Array.IndexOf(Rates, n) >= 0) s.Fps = n;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        File.WriteAllLines(FilePath, new[] {
            "scene = " + Scene, "music = " + (Music ? "1" : "0"), "volume = " + Volume,
            "charSize = " + CharSize, "fps = " + Fps });
    }

    public string Query(bool lead)
    {
        return string.Format(CultureInfo.InvariantCulture, "?scene={0}&music={1}&volume={2}&charSize={3}&fps={4}",
            Scene, Music && lead ? 1 : 0, Volume / 100.0, CharSize / 100.0, Fps);
    }
}

/// The screen saver itself: a window on every display, until a key, a click or the mouse.
class Saver : ApplicationContext
{
    readonly List<Tank> tanks = new List<Tank>();
    readonly Timer watch = new Timer { Interval = 40 };
    readonly DateTime started = DateTime.UtcNow;
    Point rest;
    bool settled, ending;
    Process browser;
    // for the build's own check: draws for a while, writes a picture of the first display here and ends
    readonly string shot = Environment.GetEnvironmentVariable("ASCII_REEF_SHOT");

    public Saver()
    {
        Settings settings = Settings.Load();
        foreach (Screen screen in Screen.AllScreens)
        {
            var tank = new Tank(screen, settings.Query(screen.Primary));
            tank.Wake += Wake;
            tank.FormClosed += (s, e) => End();
            tanks.Add(tank);
            tank.Show();
        }
        if (tanks.Count > 0) tanks[0].Activate();
        Cursor.Hide();
        watch.Tick += (s, e) => Watch();
        watch.Start();
        Open();
    }

    async void Open()
    {
        try
        {
            CoreWebView2Environment.SetLoaderDllFolderPath(Program.Home);
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"AsciiReef\WebView2");
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, data, options);
            foreach (Tank tank in tanks.ToArray())
            {
                uint id = await tank.Open(environment);
                if (browser == null) browser = Process.GetProcessById((int)id);
                if (ending) return;
            }
            if (shot != null) await Shoot();
        }
        catch (Exception e)
        {
            // no WebView2 runtime, most likely: the still picture stays up
            if (shot != null) { File.WriteAllText(shot + ".txt", "error: " + e); End(); }
        }
    }

    async Task Shoot()
    {
        await Task.Delay(8000);
        using (var file = File.Create(shot)) await tanks[0].Picture(file);
        File.WriteAllText(shot + ".txt", tanks[0].Said + "bounds " + tanks[0].Bounds);
        End();
    }

    void Watch()
    {
        // the moment it starts the mouse may still be coming to rest, and the key that started it is still down
        if (!settled)
        {
            if ((DateTime.UtcNow - started).TotalMilliseconds < 700) return;
            settled = true;
            rest = Cursor.Position;
            for (int key = 1; key < 255; key++) Native.GetAsyncKeyState(key);
            return;
        }
        if (shot != null) return;
        Point now = Cursor.Position;
        if (Math.Abs(now.X - rest.X) > 8 || Math.Abs(now.Y - rest.Y) > 8) { End(); return; }
        for (int key = 1; key < 255; key++) if (Native.GetAsyncKeyState(key) != 0) { End(); return; }
    }

    void Wake() { if (settled && shot == null) End(); }

    void End()
    {
        if (ending) return;
        ending = true;
        watch.Stop();
        Cursor.Show();
        foreach (Tank tank in tanks) tank.Hide();
        foreach (Tank tank in tanks) tank.Dispose();
        // the browser under the scenes is this program's alone, and does not always end by itself
        DateTime asked = DateTime.UtcNow;
        var wait = new Timer { Interval = 50 };
        wait.Tick += (s, e) =>
        {
            if (browser != null && !browser.HasExited)
            {
                if ((DateTime.UtcNow - asked).TotalMilliseconds < 1000) return;
                try { browser.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            wait.Stop();
            ExitThread();
        };
        wait.Start();
    }
}

/// One display.
class Tank : Form
{
    public event Action Wake;
    public string Said = "";
    readonly WebView2 view = new WebView2();
    readonly string query;
    readonly Rectangle place;

    public Tank(Screen screen, string settings)
    {
        query = settings;
        place = screen.Bounds;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(4, 18, 31);
        Bounds = place;
        KeyPreview = true;
        KeyDown += (s, e) => Woken();
        MouseDown += (s, e) => Woken();
        view.DefaultBackgroundColor = BackColor;
        view.Dock = DockStyle.Fill;
        view.Visible = false;
    }

    // moving to a display of another scale would otherwise resize the window
    protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds = place; }

    void Woken() { if (Wake != null) Wake(); }

    public async Task<uint> Open(CoreWebView2Environment environment)
    {
        Controls.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        CoreWebView2 core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.WebMessageReceived += (s, e) =>
        {
            string what = e.TryGetWebMessageAsString();
            if (what == "wake") Woken();
            else { Said += what + "\r\n"; if (what.StartsWith("failed")) Fail(); }
        };
        core.ProcessFailed += (s, e) => { Said += "process failed " + e.ProcessFailedKind + "\r\n"; Fail(); };
        // files of the page only; the name leads nowhere else
        core.SetVirtualHostNameToFolderMapping("ascii-reef.example", Path.Combine(Program.Home, "page"),
            CoreWebView2HostResourceAccessKind.Deny);
        view.Visible = true;
        core.Navigate("https://ascii-reef.example/index.html" + query);
        return core.BrowserProcessId;
    }

    /// no scene: the still picture, small, in place of an error nobody asked for
    void Fail()
    {
        view.Visible = false;
        BackgroundImage = Program.Still();
        BackgroundImageLayout = ImageLayout.Center;
    }

    public Task Picture(Stream to) { return view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, to); }
}

/// The small monitor in Windows' settings: a still picture, so that opening them starts no browser.
class Preview : Form
{
    readonly IntPtr parent;
    readonly Timer watch = new Timer { Interval = 500 };

    public Preview(IntPtr within)
    {
        parent = within;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        // off every display until it is inside the small monitor
        Location = new Point(-32000, -32000);
        ShowInTaskbar = false;
        BackgroundImage = Program.Still();
        BackgroundImageLayout = ImageLayout.Stretch;
        watch.Tick += (s, e) => { if (!Native.IsWindow(parent)) Close(); };
        watch.Start();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        const int style = -16, child = 0x40000000, popup = unchecked((int)0x80000000);
        Native.SetWindowLong(Handle, style, (Native.GetWindowLong(Handle, style) & ~popup) | child);
        Native.Rect r;
        if (Native.SetParent(Handle, parent) == IntPtr.Zero || !Native.GetClientRect(parent, out r)) { Close(); return; }
        Native.MoveWindow(Handle, 0, 0, r.Right, r.Bottom, true);
    }
}

class SettingsForm : Form
{
    static readonly bool spanish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
    static string T(string english, string inSpanish) { return spanish ? inSpanish : english; }

    readonly Settings settings = Settings.Load();
    readonly TableLayoutPanel table = new TableLayoutPanel();

    public SettingsForm()
    {
        Text = "ASCII Reef";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        table.AutoSize = true;
        table.Location = new Point(Padding.Left, Padding.Top);
        table.ColumnCount = 2;
        Controls.Add(table);

        ComboBox scene = Choice(T("Random", "Al azar"), T("Reef", "Arrecife"), T("Aquarium", "Acuario"),
                                T("Kelp forest", "Bosque de algas"), T("Surface", "Superficie"));
        scene.SelectedIndex = Array.IndexOf(Settings.Scenes, settings.Scene);
        Row(T("Scene", "Escena"), scene);
        TrackBar size = Slider(25, 200, settings.CharSize);
        Row(T("Character size", "Tamaño de los caracteres"), size);
        ComboBox rate = Choice("30 fps", "60 fps", T("Unlimited", "Sin límite"));
        rate.SelectedIndex = Array.IndexOf(Settings.Rates, settings.Fps);
        Row(T("Frame rate", "Fotogramas"), rate);
        var music = new CheckBox { Text = T("Play ambient music", "Reproducir música ambiental"), AutoSize = true, Checked = settings.Music };
        Row("", music);
        TrackBar volume = Slider(0, 100, settings.Volume);
        volume.Enabled = music.Checked;
        music.CheckedChanged += (s, e) => volume.Enabled = music.Checked;
        Row(T("Volume", "Volumen"), volume);
        Row("", new Label { AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = SystemColors.GrayText,
            Text = T("While music plays, Windows may not go to sleep by itself.",
                     "Mientras suena la música, es posible que Windows no se suspenda solo.") });

        var ok = new Button { Text = T("OK", "Aceptar"), AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = T("Cancel", "Cancelar"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        table.Controls.Add(buttons);
        table.SetColumnSpan(buttons, 2);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (s, e) =>
        {
            settings.Scene = Settings.Scenes[scene.SelectedIndex];
            settings.CharSize = size.Value;
            settings.Fps = Settings.Rates[rate.SelectedIndex];
            settings.Music = music.Checked;
            settings.Volume = volume.Value;
            try { settings.Save(); }
            catch (Exception problem)
            {
                MessageBox.Show(this, problem.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                DialogResult = DialogResult.None;
            }
        };
    }

    void Row(string name, Control control)
    {
        table.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left });
        control.Margin = new Padding(8, 5, 3, 5);
        table.Controls.Add(control);
    }

    static ComboBox Choice(params string[] items)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        box.Items.AddRange(items);
        return box;
    }

    static TrackBar Slider(int least, int most, int value)
    {
        return new TrackBar { Minimum = least, Maximum = most, Value = value, TickFrequency = 25, SmallChange = 5, LargeChange = 25, Width = 240 };
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr window, int what);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr window, int what, int value);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr window, IntPtr parent);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
}
