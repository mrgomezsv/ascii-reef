// The installer of the Windows screen saver, and its uninstaller: one program, with the files inside it.
//
// The window runs as the user. Only the copying is done as administrator, by a second run of this program with
// "/install" or "/uninstall", since Windows lists only the screen savers in its own System32 folder.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ASCII Reef Setup")]
[assembly: AssemblyProduct("ASCII Reef")]
[assembly: AssemblyVersion("1.9.0.0")]

static class Setup
{
    const string Version = "1.9.0";
    const string Entry = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AsciiReef";
    static readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ASCII Reef");
    static readonly string saver = Path.Combine(Environment.SystemDirectory, "AsciiReef.scr");
    static readonly string self = Assembly.GetExecutingAssembly().Location;
    static readonly bool spanish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
    static string T(string english, string inSpanish) { return spanish ? inSpanish : english; }

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string what = args.Length > 0 ? args[0] : "";
        try
        {
            if (what == "/install") { Install(); return 0; }
            if (what == "/uninstall") { Uninstall(); return 0; }
            // the build's own check: only unpacks, needs no administrator
            if (what == "/extract" && args.Length > 1) { Unpack(args[1]); return 0; }
        }
        catch (Exception e)
        {
            Show(e.Message, MessageBoxIcon.Error);
            return 1;
        }
        if (what == "/remove") AskRemove();
        else AskInstall();
        return 0;
    }

    static DialogResult Show(string text, MessageBoxIcon icon, MessageBoxButtons buttons = MessageBoxButtons.OK)
    {
        return MessageBox.Show(text, "ASCII Reef", buttons, icon);
    }

    static void AskInstall()
    {
        if (Show(T("Install the ASCII Reef " + Version + " screen saver?\n\nWindows will ask for permission, and then open the screen saver settings with it selected.",
                   "¿Instalar el protector de pantalla ASCII Reef " + Version + "?\n\nWindows pedirá permiso y después se abrirá la configuración del protector de pantalla con ASCII Reef seleccionado."),
                 MessageBoxIcon.Question, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        if (!AsAdministrator("/install")) return;
        if (!HasWebView2())
            Show(T("Installed, but the Microsoft Edge WebView2 Runtime is missing, and the scenes need it. Get it from Microsoft: https://developer.microsoft.com/microsoft-edge/webview2/",
                   "Instalado, pero falta Microsoft Edge WebView2 Runtime y las escenas lo necesitan. Descárgalo de Microsoft: https://developer.microsoft.com/microsoft-edge/webview2/"),
                 MessageBoxIcon.Warning);
        // what "Install" in the menu of a .scr does: the settings, with this one selected
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
            "desk.cpl,InstallScreenSaver " + saver) { UseShellExecute = false });
    }

    static void AskRemove()
    {
        if (Show(T("Remove the ASCII Reef screen saver and its settings?", "¿Quitar el protector de pantalla ASCII Reef y su configuración?"),
                 MessageBoxIcon.Question, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        if (!AsAdministrator("/uninstall")) return;
        using (RegistryKey desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
        {
            string chosen = desktop == null ? null : desktop.GetValue("SCRNSAVE.EXE") as string;
            if (chosen != null && string.Equals(Path.GetFileName(chosen), "AsciiReef.scr", StringComparison.OrdinalIgnoreCase))
                desktop.DeleteValue("SCRNSAVE.EXE", false);
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            string mine = Path.Combine(Environment.GetFolderPath(folder), "AsciiReef");
            try { if (Directory.Exists(mine)) Directory.Delete(mine, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Show(T("ASCII Reef has been removed.", "ASCII Reef se ha quitado."), MessageBoxIcon.Information);
    }

    static bool AsAdministrator(string what)
    {
        try
        {
            using (Process p = Process.Start(new ProcessStartInfo(self, what) { UseShellExecute = true, Verb = "runas" }))
            {
                p.WaitForExit();
                return p.ExitCode == 0;
            }
        }
        catch (Win32Exception e)
        {
            // 1223: the user said no
            if (e.NativeErrorCode != 1223) Show(e.Message, MessageBoxIcon.Error);
            return false;
        }
    }

    static void Install()
    {
        if (Directory.Exists(home)) Directory.Delete(home, true);
        Unpack(home);
        Retry(() => File.Copy(Path.Combine(home, "AsciiReef.scr"), saver, true));
        File.Delete(Path.Combine(home, "AsciiReef.scr"));
        string remover = Path.Combine(home, "uninstall.exe");
        File.Copy(self, remover, true);
        using (RegistryKey key = Registry.LocalMachine.CreateSubKey(Entry))
        {
            key.SetValue("DisplayName", "ASCII Reef");
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "ASCII Reef");
            key.SetValue("DisplayIcon", remover);
            key.SetValue("InstallLocation", home);
            key.SetValue("UninstallString", "\"" + remover + "\" /remove");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
            key.SetValue("EstimatedSize", 25000);
        }
    }

    static void Uninstall()
    {
        Retry(() => File.Delete(saver));
        Registry.LocalMachine.DeleteSubKeyTree(Entry, false);
        if (!Directory.Exists(home)) return;
        string page = Path.Combine(home, "page");
        if (Directory.Exists(page)) Directory.Delete(page, true);
        foreach (string file in Directory.GetFiles(home))
            if (!string.Equals(file, self, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
        // this program is still running from the folder, and so is the one that asked: they go once both have ended
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c for /l %i in (1,1,120) do @if exist \"" + home + "\" (rmdir /s /q \"" + home + "\" 2>nul & ping -n 2 127.0.0.1 >nul)")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
    }

    /// The settings window may be showing the saver small, which holds the file for a moment.
    static void Retry(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (Exception e)
            {
                if (i >= 10 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                Thread.Sleep(300);
            }
        }
    }

    static void Unpack(string to)
    {
        using (Stream packed = Assembly.GetExecutingAssembly().GetManifestResourceStream("files.zip"))
        using (var zip = new ZipArchive(packed, ZipArchiveMode.Read))
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string file = Path.Combine(to, entry.FullName.Replace('/', '\\'));
                if (entry.Name.Length == 0) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (Stream from = entry.Open())
                using (FileStream into = File.Create(file)) from.CopyTo(into);
            }
    }

    static bool HasWebView2()
    {
        const string id = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (string at in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\" + id, @"HKEY_LOCAL_MACHINE\SOFTWARE\" + id, @"HKEY_CURRENT_USER\Software\" + id })
        {
            string version = Registry.GetValue(at, "pv", null) as string;
            if (!string.IsNullOrEmpty(version) && version != "0.0.0.0") return true;
        }
        return false;
    }
}
