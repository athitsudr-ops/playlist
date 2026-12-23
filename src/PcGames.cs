using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace EmuLauncher
{
    // Games that are Windows programs. Each one is picked by hand: a scan of a folder never takes a program.
    static class PcGame
    {
        public static readonly string[] Types = { ".exe", ".lnk", ".url" };

        public static bool Takes(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            return Types.Contains(ext) && !GameSystem.All.Any(s => s.Own && s.Extensions.Contains(ext)) && File.Exists(file);
        }

        // Reads a program or a shortcut. A shortcut to a program is taken over, so the game stays when the shortcut is deleted.
        // Throws an ArgumentException that says what is wrong when it does not lead to a program.
        public static Game Read(string file)
        {
            file = Path.GetFullPath(file);
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var g = new Game { SystemId = "pc", Path = file, Title = Path.GetFileNameWithoutExtension(file) };
            if (ext == ".exe") { g.Title = NameOf(file); return g; }
            var wrong = new ArgumentException(L.F("{0} is not a shortcut to a game.", Path.GetFileName(file)));
            if (ext == ".url")
            {
                var line = File.ReadAllLines(file, Encoding.Default).FirstOrDefault(x => x.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                Uri to;
                if (line == null || !line.Contains("://") || !Uri.TryCreate(line.Substring(4).Trim(), UriKind.Absolute, out to) || to.Scheme == "http" || to.Scheme == "https") throw wrong;
                if (!to.IsFile) { g.Path = line.Substring(4).Trim(); return g; }
                if (!to.LocalPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw wrong;
                if (!File.Exists(to.LocalPath)) throw new ArgumentException(L.F("File not found: {0}", to.LocalPath));
                g.Path = to.LocalPath;
                return g;
            }
            string target, args, start;
            ReadLink(file, out target, out args, out start);
            g.Title = System.Text.RegularExpressions.Regex.Replace(g.Title, @"( - (Shortcut|ทางลัด)|\.exe)( \(\d+\))?$", "");
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // apps from the Store have no file to point at, and installers may leave only a stand-in: Windows opens those by the shortcut itself
            if (target == "" || target.StartsWith(Path.Combine(windows, "Installer"), StringComparison.OrdinalIgnoreCase)) return g;
            if (!new[] { ".exe", ".bat", ".cmd", ".com" }.Contains(Path.GetExtension(target).ToLowerInvariant())) throw wrong;
            if (!File.Exists(target)) throw new ArgumentException(L.F("File not found: {0}", target));
            g.Path = target;
            g.Args = args == "" ? null : args;
            g.StartIn = start == "" ? null : start;
            return g;
        }

        // what the program calls itself; made with an engine it may only carry the name of that
        static string NameOf(string exe)
        {
            string name = null;
            try { name = FileVersionInfo.GetVersionInfo(exe).ProductName; }
            catch (IOException) { }
            name = name == null ? "" : name.Trim();
            return name.Length < 2 || name.IndexOf("Unreal", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Electron", StringComparison.OrdinalIgnoreCase) >= 0 ? Path.GetFileNameWithoutExtension(exe) : name;
        }

        // "C:\Games\x.exe", "x.exe" and "x" all mean x.exe; null when it cannot be the name of a program
        public static string ProcessOf(string text)
        {
            var name = text.Trim().Trim('"');
            name = name.Substring(name.LastIndexOf('\\') + 1).Trim();
            if (name == "" || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
        }

        public static ProcessStartInfo StartInfo(Game g)
        {
            var info = new ProcessStartInfo(g.Path) { UseShellExecute = true }; // the shell also asks for administrator rights where a game needs them
            if (g.IsLink) return info;
            info.Arguments = g.Args ?? "";
            info.WorkingDirectory = !string.IsNullOrEmpty(g.StartIn) && Directory.Exists(g.StartIn) ? g.StartIn : Path.GetDirectoryName(g.Path);
            return info;
        }

        static void ReadLink(string file, out string target, out string args, out string start)
        {
            var link = (IShellLink)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(file, 0);
                var s = new StringBuilder(2048);
                link.GetPath(s, s.Capacity, IntPtr.Zero, 0);
                target = Environment.ExpandEnvironmentVariables(s.ToString());
                s = new StringBuilder(8192);
                link.GetArguments(s, s.Capacity);
                args = s.ToString().Trim();
                s = new StringBuilder(2048);
                link.GetWorkingDirectory(s, s.Capacity);
                start = Environment.ExpandEnvironmentVariables(s.ToString()).Trim().Trim('"');
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        // only as far down as it is needed; the order is what counts
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr found, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        }
    }

    // Which programs belong to a PC game that was started: the one with the name the user gave. Without a name it is
    // the program itself, what it starts, and what runs from its folder. Asked from two threads.
    class ProgramTrace
    {
        readonly object gate = new object();
        readonly string name, file, folder;
        readonly HashSet<int> old, family = new HashSet<int>(), near = new HashSet<int>(), games = new HashSet<int>();
        readonly Dictionary<int, bool> inside = new Dictionary<int, bool>();

        public ProgramTrace(Game g, HashSet<int> before)
        {
            old = before;
            name = string.IsNullOrEmpty(g.ProcessName) ? null : g.ProcessName;
            if (g.IsLink || !g.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
            file = g.Path;
            folder = HomeOf(file);
        }

        public bool Named { get { return name != null; } }
        public bool Alive { get { lock (gate) return games.Count > 0; } }
        public bool Near { get { lock (gate) return near.Count > 0; } } // something of the launcher or of the game is there
        public bool IsGame(int id) { lock (gate) return games.Contains(id); }
        public bool IsNear(int id) { lock (gate) return near.Contains(id); }
        public void Follow(int id) { lock (gate) family.Add(id); }

        // the folder of a game; null where a program lies among others that have nothing to do with it
        internal static string HomeOf(string exe)
        {
            var dir = Path.GetDirectoryName(exe).TrimEnd('\\') + "\\";
            var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var shared = new[]
            {
                Path.GetPathRoot(exe), user, Path.Combine(user, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Store.AppDir
            };
            if (shared.Any(s => s != "" && dir.Equals(s.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) return null;
            return dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? null : dir;
        }

        bool Inside(int id)
        {
            if (file == null) return false;
            bool yes;
            if (inside.TryGetValue(id, out yes)) return yes;
            var path = Win32.PathOf(id);
            if (path == null) return false; // may not be asked, or only just starting
            // what ran from the folder before, such as an updater, does not count; the game itself does
            yes = path.Equals(file, StringComparison.OrdinalIgnoreCase) || folder != null && !old.Contains(id) && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
            return inside[id] = yes;
        }

        // Looks again. True while the game runs.
        public bool Refresh()
        {
            var list = Win32.Programs();
            lock (gate)
            {
                if (list.Count == 0) return games.Count > 0; // Windows did not answer
                for (bool more = true; more; )
                {
                    more = false;
                    foreach (var p in list) if (family.Contains(p.Parent) && !old.Contains(p.Id) && family.Add(p.Id)) more = true;
                }
                var here = new HashSet<int>(list.Select(p => p.Id));
                family.IntersectWith(here); // numbers are given out again
                foreach (var id in inside.Keys.Where(k => !here.Contains(k)).ToList()) inside.Remove(id);
                near.Clear();
                games.Clear();
                foreach (var p in list) if (family.Contains(p.Id) || Inside(p.Id)) near.Add(p.Id);
                foreach (var p in list) if (name == null ? near.Contains(p.Id) : p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) games.Add(p.Id);
                return games.Count > 0;
            }
        }
    }

    public partial class App
    {
        // ---------- adding and editing ----------

        void ImportPc(List<string> files)
        {
            var entry = data.Systems.First(e => e.Id == "pc");
            int added = 0;
            string trouble = null;
            Game last = null;
            for (int i = 0; i < files.Count; i++)
            {
                Game g;
                try { g = PcGame.Read(files[i]); }
                catch (Exception ex) { trouble = ex is ArgumentException ? ex.Message : L.F("{0} could not be opened: {1}", Path.GetFileName(files[i]), ex.Message); continue; }
                var old = data.Games.FirstOrDefault(x => x.Path.Equals(g.Path, StringComparison.OrdinalIgnoreCase) && (x.Args ?? "") == (g.Args ?? ""));
                if (old != null && !old.Hidden && !old.System.Removed) { trouble = L.F("{0} is already in the collection.", old.Title); last = old; continue; }
                if (old != null && !old.IsPc) { old.Hidden = false; added++; last = old; continue; } // a Steam shortcut to a game that had been removed
                if (!EditPc(old ?? g, true, files.Count > 1 ? " " + (i + 1) + "/" + files.Count : "")) continue;
                last = old ?? g;
                last.Hidden = last.Missing = false;
                if (old == null) data.Games.Add(g);
                added++;
            }
            if (added > 0)
            {
                Sounds.Play(Sfx.Success);
                if (entry.Removed && last != null && last.IsPc) { entry.Removed = false; SystemsChanged(); }
                Save();
                RefreshAll();
                UpscaleCovers();
            }
            if (last != null && GameList && tiles.Items.Contains(last)) tiles.SelectedItem = last;
            if (added > 0 || trouble != null) SetStatus(((added > 0 ? L.F("{0} added.", L.N(added, "game")) + " " : "") + trouble).Trim());
        }

        // The name, the cover and the program to wait for. Nothing changes before it is confirmed.
        bool EditPc(Game g, bool adding, string count)
        {
            var soft = (Brush)win.FindResource("Soft");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var title = L.T(adding ? "Add a PC game" : "Game details");
            panel.Children.Add(new TextBlock { Text = title + count, FontSize = 20, FontWeight = FontWeights.Black });
            panel.Children.Add(new TextBlock { Text = g.Path, Foreground = soft, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = g.Path, Margin = new Thickness(0, 6, 0, 0) });
            Action<string> head = text => panel.Children.Add(new TextBlock { Text = L.T(text), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 5) });
            Window dlg = null;

            head("Name");
            var name = new TextBox { Text = g.Title, FontSize = 14 };
            AutomationProperties.SetName(name, L.T("Name"));
            panel.Children.Add(name);

            head("Cover");
            string cover = g.CoverPath;
            var picture = new Image { Stretch = Stretch.UniformToFill };
            var shape = new LineIcon { Icon = g.System.Icon, Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.5 };
            var frame = new Border { Width = 72, Height = 108, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = (Brush)win.FindResource("Line"), Background = (Brush)win.FindResource("Fill"), ClipToBounds = true, Child = new Grid { Children = { shape, picture } } };
            var drop = new Button { Content = L.T("Remove cover"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
            Func<string, ImageSource> read = file =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                b.DecodePixelWidth = 216;
                b.UriSource = new Uri(file);
                b.EndInit();
                return b;
            };
            Action show = () =>
            {
                picture.Source = null;
                if (cover != null) try { picture.Source = read(cover); } catch (Exception) { } // the picture is gone: as without one
                drop.Visibility = cover == null ? Visibility.Collapsed : Visibility.Visible;
            };
            show();
            var wrong = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
            AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Assertive);
            Action<string> say = text => { if (text != null) Sounds.Play(Sfx.Warn); wrong.Text = text ?? ""; wrong.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible; };
            var pick = new Button { Content = L.T("Choose cover image"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(14, 0, 0, 0) };
            pick.Click += (s, e) =>
            {
                var file = AskCover(dlg);
                if (file == null) return;
                try { read(file); }
                catch (Exception ex) { say(L.F("This image could not be used: {0}", ex.Message)); return; }
                say(null);
                cover = file;
                show();
            };
            drop.Click += (s, e) => { cover = null; show(); pick.Focus(); };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(frame);
            line.Children.Add(pick);
            line.Children.Add(drop);
            pick.VerticalAlignment = drop.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(line);

            head("Process name (optional)");
            var process = new TextBox { Text = g.ProcessName ?? "", FontSize = 14 };
            AutomationProperties.SetName(process, L.T("Process name (optional)"));
            var find = new Button { Content = L.T("Choose"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(find, L.T("Choose") + ": " + L.T("Process name (optional)"));
            find.Click += (s, e) =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Choose the game's own program"), Filter = L.T("Programs") + "|*.exe" };
                if (!g.IsLink && File.Exists(g.Path)) d.InitialDirectory = Path.GetDirectoryName(g.Path);
                if (d.ShowDialog(dlg) == true) process.Text = Path.GetFileName(d.FileName);
            };
            DockPanel.SetDock(find, Dock.Right);
            var dock = new DockPanel();
            dock.Children.Add(find);
            dock.Children.Add(process);
            panel.Children.Add(dock);
            panel.Children.Add(new TextBlock
            {
                Text = L.T("For a game that opens through its own launcher: the program of the game itself, for example game.exe. Play time counts while it runs. Task Manager shows the name under Details."),
                Foreground = soft, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0)
            });

            panel.Children.Add(wrong);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            row.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var ok = new Button { Content = L.T(adding ? "Add" : "Save"), IsDefault = true, Style = (Style)win.FindResource("Primary") };
            row.Children.Add(ok);
            panel.Children.Add(row);

            string own = null;
            ok.Click += (s, e) =>
            {
                own = process.Text.Trim() == "" ? null : PcGame.ProcessOf(process.Text);
                if (name.Text.Trim() == "") { say(L.T("Enter a name for the game.")); name.Focus(); return; }
                if (own == null && process.Text.Trim() != "") { say(L.T("That is not the name of a program. Try something like game.exe")); process.Focus(); return; }
                if (cover != null && cover != g.CoverPath)
                    try { cover = KeepCover(cover); }
                    catch (Exception ex) { say(L.F("This image could not be used: {0}", ex.Message)); return; }
                dlg.DialogResult = true;
            };
            dlg = Dialog(title, panel, 560);
            dlg.Loaded += (s, e) => { if (device == Device.Pad) ok.Focus(); else { name.Focus(); name.SelectAll(); } };
            if (dlg.ShowDialog() != true) return false;

            g.Title = name.Text.Trim();
            g.CoverPath = cover;
            g.ProcessName = own;
            g.Refresh();
            return true;
        }

        void PcDetails(Game g)
        {
            if (running == g) { SetStatus(L.T("Close the game first.")); return; }
            if (!EditPc(g, false, "")) return;
            Save();
            ShowView();
            UpscaleCovers();
        }

        string AskCover(Window owner)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Choose cover image"), Filter = L.T("Images") + "|*.png;*.jpg;*.jpeg;*.webp;*.bmp" };
            return d.ShowDialog(owner) == true ? d.FileName : null;
        }

        // a copy of its own, so that the picture may be moved or deleted
        static string KeepCover(string file)
        {
            var dir = Path.Combine(Store.DataDir, "covers");
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
            File.Copy(file, dest);
            return dest;
        }

        // ---------- playing ----------

        async void LaunchPc(Game g)
        {
            running = g;
            hero = g;
            Sounds.Play(Sfx.Launch);
            Cover(g);
            var trace = watch.Trace;
            RefreshAll();
            var asked = DateTime.Now;
            try
            {
                // in the background, because Windows may ask for permission first
                using (var p = await Task.Run(() => Process.Start(PcGame.StartInfo(g))))
                    if (p != null) try { trace.Follow(p.Id); } catch (InvalidOperationException) { } // handed to a program that was open already
            }
            catch (Exception ex)
            {
                running = null;
                Uncover();
                RefreshAll();
                win.Activate();
                ShowPlayed(g);
                var no = ex as Win32Exception;
                SetStatus(no != null && no.NativeErrorCode == 1223 ? L.F("{0} was not opened, because Windows did not get permission.", g.Title) : L.F("{0} could not be opened: {1}", g.Title, ex.Message));
                return;
            }

            while (!await Task.Run(() => trace.Refresh()))
            {
                double waited = (DateTime.Now - asked).TotalSeconds;
                // a launcher may be updating the game, so it gets longer while it is open and the cover is still up
                if (waited > 900 || waited > 180 && (loading == null || !trace.Near))
                {
                    running = null;
                    bool seen = Covered;
                    Uncover();
                    RefreshAll();
                    if (seen) { win.Activate(); ShowPlayed(g); }
                    SetStatus(trace.Named ? L.F("{0} was not seen running. Its launcher may still be busy, or the process name {1} is not right.", g.Title, g.ProcessName)
                        : L.F("{0} was not seen running. If it opens through a launcher, enter its process name in the game options.", g.Title));
                    return;
                }
                await Task.Delay(400);
            }
            var started = DateTime.Now;
            g.LastPlayed = started;
            g.Refresh();
            Save();
            RefreshAll();
            if (loading == null && !returned) behind = true;

            var ended = started;
            bool window = false;
            int gone = 0, idle = 0; // since when the programs, or the windows, are not there
            while (true)
            {
                await Task.Delay(400);
                bool alive = await Task.Run(() => trace.Refresh());
                int now = Environment.TickCount | 1;
                window |= playing || returned;
                if (alive)
                {
                    gone = 0;
                    ended = DateTime.Now;
                    if (returned) StepAside(); // it may have been only the launcher that closed
                    // without a name, a launcher that stays in the background must not count as the game for ever
                    bool none = !trace.Named && !playing && (returned || loading == null);
                    if (!none) idle = 0;
                    else if (idle == 0) idle = now;
                    else if (now - idle > (returned ? 20000 : 60000)) { ended = ended.AddMilliseconds(idle - now); break; }
                    continue;
                }
                if (!returned && gameWindow != IntPtr.Zero && !Win32.IsWindow(gameWindow)) BackAtOnce(g);
                if (gone == 0) gone = now;
                // some games hand over from one program to the next, which takes longest at the start
                if (now - gone > (window ? 4000 : 12000)) break;
            }
            CoverReturn(g);
            double seconds = Math.Max(0, (ended - started).TotalSeconds);
            g.PlaySeconds += seconds;
            running = null;
            g.Refresh();
            Save();
            RefreshAll();
            SetStatus(window || trace.Named || seconds > 15 ? null : L.F("{0} closed before its window appeared. If it opens through a launcher, enter its process name in the game options.", g.Title));
            Ended(g);
        }
    }
}
