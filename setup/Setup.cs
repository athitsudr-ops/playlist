using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Playlist Setup")]
[assembly: AssemblyProduct("Playlist")]
[assembly: AssemblyVersion("2.7.0.0")]

// One source for two programs: with a payload inside it installs, without one it is the uninstaller.
// Installs for the current user only, so it never needs administrator rights.
// /update: used by the app itself. Waits until the app has closed, installs over it and opens it again.
// Silent use: /silent [/dir="folder"] [/nodesktop] [/noregister] [/data (uninstall: also remove library and covers)]
static class Setup
{
    const string Name = "Playlist", Exe = "Playlist.exe", Remover = "Uninstall.exe", ListFile = "installed.txt";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Playlist";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool thai = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "th" || CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "th";
    static string T(string en, string th) { return thai ? th : en; }

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Func<string, bool> has = a => args.Contains(a, StringComparer.OrdinalIgnoreCase);
        bool installer = Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.zip");
        var given = args.FirstOrDefault(a => a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase));
        var dir = given != null ? Path.GetFullPath(given.Substring(5).Trim('"')) : installer ? DefaultDir() : AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        if (installer && has("/update")) return Update(dir, !has("/noregister"));
        if (!has("/silent"))
        {
            Application.Run(installer ? InstallForm(dir) : RemoveForm(dir));
            return 0;
        }
        try
        {
            if (installer) Install(dir, !has("/nodesktop"), !has("/noregister"), p => { });
            else Remove(dir, has("/data"));
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    static int Update(string dir, bool register)
    {
        Exception error = null;
        for (var until = DateTime.Now.AddSeconds(40); DateTime.Now < until; System.Threading.Thread.Sleep(500))
        {
            // the app, or a cover it was still enlarging, may need a moment to finish
            try { Install(dir, false, register, p => { }); error = null; break; }
            catch (Exception ex) { error = ex; if (ex is UnauthorizedAccessException) break; }
        }
        if (error != null) MessageBox.Show(T("The update did not work: ", "อัปเดตไม่สำเร็จ: ") + error.Message, T("Playlist Setup", "ติดตั้งเพลย์ลิสต์"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        var exe = Path.Combine(dir, Exe);
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false }).Dispose();
        return error == null ? 0 : 1;
    }

    // an earlier installation is updated where it is
    static string DefaultDir()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(Key))
        {
            var old = k == null ? null : k.GetValue("InstallLocation") as string;
            if (!string.IsNullOrEmpty(old) && File.Exists(Path.Combine(old, Exe))) return old;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    }

    static string Menu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }
    static string Desktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }

    static void CheckClosed(string dir)
    {
        var exe = Path.Combine(dir, Exe);
        if (!File.Exists(exe)) return;
        try { using (File.Open(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
        catch (IOException) { throw new Exception(T("Playlist is open. Close it and try again.", "เพลย์ลิสต์เปิดอยู่ ปิดโปรแกรมก่อนแล้วลองอีกครั้ง")); }
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int what, uint flags, IntPtr a, IntPtr b);

    static void Install(string dir, bool desktop, bool register, Action<int> progress)
    {
        CheckClosed(dir);
        Directory.CreateDirectory(dir);
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        var files = new List<string>();
        long size = 0;
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")))
        {
            long total = Math.Max(1, zip.Entries.Sum(e => e.Length));
            foreach (var e in zip.Entries.Where(e => e.Name != ""))
            {
                var name = e.FullName.Replace('/', '\\');
                var target = Path.GetFullPath(root + name);
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Bad file name in the package: " + name);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                e.ExtractToFile(target, true);
                files.Add(name);
                size += e.Length;
                progress((int)(size * 100 / total));
            }
        }
        File.WriteAllLines(root + ListFile, files, Encoding.UTF8);
        if (register) Register(dir, desktop);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // Windows keeps showing the old icon otherwise
    }

    // start menu, desktop and the list of installed apps
    static void Register(string dir, bool desktop)
    {
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        long size = File.ReadAllLines(root + ListFile).Sum(n => new FileInfo(root + n).Length);
        Shortcut(Menu, root);
        if (desktop) Shortcut(Desktop, root);
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            k.SetValue("DisplayIcon", root + Exe);
            k.SetValue("InstallLocation", root.TrimEnd('\\'));
            k.SetValue("UninstallString", "\"" + root + Remover + "\"");
            k.SetValue("QuietUninstallString", "\"" + root + Remover + "\" /silent");
            k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    static void Shortcut(string path, string root)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        Action<string, string> set = (p, v) => link.GetType().InvokeMember(p, BindingFlags.SetProperty, null, link, new object[] { v });
        set("TargetPath", root + Exe);
        set("WorkingDirectory", root);
        link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }

    // Removes only what setup put there. Games, emulators and anything else in the folder stay;
    // the library and covers go only when asked for.
    static void Remove(string dir, bool data)
    {
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        if (!File.Exists(root + ListFile)) throw new Exception(T("No installation was found in this folder.", "ไม่พบการติดตั้งในโฟลเดอร์นี้"));
        CheckClosed(dir);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in File.ReadAllLines(root + ListFile))
        {
            var target = Path.GetFullPath(root + name);
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || name.Equals(Remover, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(target)) File.Delete(target);
            for (var d = Path.GetDirectoryName(target); d.Length > root.Length; d = Path.GetDirectoryName(d)) folders.Add(d);
        }
        File.Delete(root + ListFile);
        if (data && Directory.Exists(root + "data")) Directory.Delete(root + "data", true);
        foreach (var d in folders.OrderByDescending(d => d.Length)) if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);

        using (var k = Registry.CurrentUser.OpenSubKey(Key))
        {
            var place = k == null ? null : k.GetValue("InstallLocation") as string;
            if (place != null && (place.TrimEnd('\\') + "\\").Equals(root, StringComparison.OrdinalIgnoreCase))
            {
                k.Close();
                Registry.CurrentUser.DeleteSubKeyTree(Key, false);
                File.Delete(Menu);
                File.Delete(Desktop);
            }
        }
        // the "open with Windows" switch of this copy (src\Startup.cs); one of a copy elsewhere stays
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
        {
            var command = k == null ? null : k.GetValue(Name) as string;
            if (command != null && command.StartsWith("\"" + root + Exe + "\"", StringComparison.OrdinalIgnoreCase)) k.DeleteValue(Name, false);
        }
        RemoveTasks(root + Exe);
        // a running program cannot delete itself: a moment later this removes it, and the folder if nothing is left in it
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & del \"" + root + Remover + "\" & rmdir \"" + root.TrimEnd('\\') + "\"")
        { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    // the same switch in full console mode is a task
    static void RemoveTasks(string exe)
    {
        try
        {
            Func<object, string, object[], object> call = (o, n, a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);
            Func<object, string, object> get = (o, n) => o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null);
            var service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            call(service, "Connect", new object[0]);
            var folder = call(service, "GetFolder", new object[] { "\\" });
            var names = new List<string>();
            foreach (var t in (System.Collections.IEnumerable)call(folder, "GetTasks", new object[] { 0 }))
            {
                var name = (string)get(t, "Name");
                if (name.StartsWith(Name + " ") && ((string)get(t, "Xml")).IndexOf("<Command>" + System.Security.SecurityElement.Escape(exe) + "</Command>", StringComparison.OrdinalIgnoreCase) >= 0) names.Add(name);
            }
            foreach (var name in names) call(folder, "DeleteTask", new object[] { name, 0 });
        }
        catch (Exception) { } // it would only open nothing
    }

    // ---------- windows ----------

    static Form Window(string title, string heading, string text)
    {
        var f = new Form
        {
            Text = title, ClientSize = new Size(520, 330), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterScreen, BackColor = Color.FromArgb(18, 18, 18), ForeColor = Color.White,
            Font = new Font("Segoe UI", 10f), AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi,
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)
        };
        f.Controls.Add(new Label { Text = heading, Font = new Font("Segoe UI", 20f, FontStyle.Bold), Location = new Point(24, 20), Size = new Size(472, 44) });
        f.Controls.Add(new Label { Text = text, ForeColor = Color.Silver, Location = new Point(26, 68), Size = new Size(468, 62) });
        return f;
    }

    static Button MakeButton(string text, int x, bool main)
    {
        var b = new Button
        {
            Text = text, Location = new Point(x, 276), Size = new Size(116, 36), FlatStyle = FlatStyle.Flat,
            BackColor = main ? Color.White : Color.FromArgb(40, 40, 40), ForeColor = main ? Color.Black : Color.White
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    static CheckBox Tick(string text, int y, bool on)
    {
        return new CheckBox { Text = text, Checked = on, Location = new Point(28, y), Size = new Size(466, 28) };
    }

    static Form InstallForm(string dir)
    {
        var f = Window(T("Playlist Setup", "ติดตั้งเพลย์ลิสต์"), T("Playlist", "เพลย์ลิสต์"),
            T("Your emulators and Steam games in one place. Games, BIOS files and emulators are not included; the app can install the emulators for you.",
              "รวมอีมูเลเตอร์และเกม Steam ไว้ที่เดียว ไม่มีเกม ไฟล์ BIOS หรืออีมูเลเตอร์แถมมา แอปช่วยติดตั้งอีมูเลเตอร์ให้ได้ภายหลัง"));
        var box = new TextBox { Text = dir, Location = new Point(28, 140), Size = new Size(350, 28), BackColor = Color.FromArgb(40, 40, 40), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        var pick = MakeButton(T("Browse", "เลือก"), 388, false);
        pick.Location = new Point(388, 137);
        pick.Size = new Size(106, 32);
        var desktop = Tick(T("Create a desktop shortcut", "สร้างทางลัดบนเดสก์ท็อป"), 182, true);
        var start = Tick(T("Open Playlist when finished", "เปิดเพลย์ลิสต์เมื่อติดตั้งเสร็จ"), 212, true);
        var bar = new ProgressBar { Location = new Point(28, 250), Size = new Size(466, 8), Visible = false };
        var go = MakeButton(T("Install", "ติดตั้ง"), 378, true);
        var cancel = MakeButton(T("Cancel", "ยกเลิก"), 252, false);
        bool busy = false;
        cancel.Click += (s, e) => f.Close();
        f.FormClosing += (s, e) => { if (busy) e.Cancel = true; };
        pick.Click += (s, e) =>
        {
            using (var d = new FolderBrowserDialog())
                if (d.ShowDialog(f) == DialogResult.OK)
                    // never pour the files into a folder that holds other things
                    box.Text = File.Exists(Path.Combine(d.SelectedPath, Exe)) || !Directory.EnumerateFileSystemEntries(d.SelectedPath).Any() ? d.SelectedPath : Path.Combine(d.SelectedPath, Name);
        };
        go.Click += async (s, e) =>
        {
            busy = true;
            go.Enabled = cancel.Enabled = pick.Enabled = box.Enabled = false;
            bar.Visible = true;
            try
            {
                var target = Path.GetFullPath(box.Text.Trim());
                bool link = desktop.Checked;
                var show = new Progress<int>(p => bar.Value = Math.Min(100, p));
                await Task.Run(() => Install(target, false, false, p => ((IProgress<int>)show).Report(p)));
                Register(target, link);
                busy = false;
                if (start.Checked) Process.Start(new ProcessStartInfo(Path.Combine(target, Exe)) { WorkingDirectory = target });
                else MessageBox.Show(f, T("Playlist is installed.", "ติดตั้งเพลย์ลิสต์เรียบร้อยแล้ว"), f.Text);
                f.Close();
            }
            catch (Exception ex)
            {
                busy = false;
                MessageBox.Show(f, ex.Message, f.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                go.Enabled = cancel.Enabled = pick.Enabled = box.Enabled = true;
                bar.Visible = false;
            }
        };
        f.Controls.AddRange(new Control[] { box, pick, desktop, start, bar, cancel, go });
        f.AcceptButton = go;
        f.CancelButton = cancel;
        f.Shown += (s, e) => go.Focus();
        return f;
    }

    static Form RemoveForm(string dir)
    {
        var f = Window(T("Remove Playlist", "ถอนการติดตั้งเพลย์ลิสต์"), T("Remove Playlist?", "ถอนการติดตั้ง?"),
            T("Your games and emulators stay on this PC, including those inside the Playlist folder.", "เกมและอีมูเลเตอร์ของคุณจะยังอยู่ในเครื่อง รวมถึงที่อยู่ในโฟลเดอร์ของเพลย์ลิสต์"));
        var data = Tick(T("Also delete my library, covers and settings", "ลบคลังเกม ภาพปก และการตั้งค่าของฉันด้วย"), 150, false);
        var go = MakeButton(T("Remove", "ถอนการติดตั้ง"), 378, true);
        var cancel = MakeButton(T("Cancel", "ยกเลิก"), 252, false);
        cancel.Click += (s, e) => f.Close();
        go.Click += (s, e) =>
        {
            try
            {
                Remove(dir, data.Checked);
                MessageBox.Show(f, T("Playlist was removed.", "ถอนการติดตั้งเรียบร้อยแล้ว"), f.Text);
                f.Close();
            }
            catch (Exception ex) { MessageBox.Show(f, ex.Message, f.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        f.Controls.AddRange(new Control[] { data, cancel, go });
        f.CancelButton = cancel;
        return f;
    }
}
