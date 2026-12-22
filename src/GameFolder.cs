using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace EmuLauncher
{
    // Makes a folder for games with one folder per system inside, which is also how files that several systems share are told apart.
    partial class App
    {
        // next to the program, unless that is hidden away in AppData
        static string DefaultGameFolder()
        {
            var hidden = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\') + "\\";
            return Store.AppDir.StartsWith(hidden, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games")
                : Path.Combine(Store.AppDir, "games");
        }

        string[] SystemFolders()
        {
            return GameSystem.All.Where(s => !s.Own && s.Id != "steam" && Shown(s)).Select(s => s.Id).ToArray();
        }

        // Creates what is missing and leaves everything that is there alone. Returns the full path.
        static string MakeGameFolder(string text, string[] systems)
        {
            var path = text.Trim().Trim('"');
            if (path.Length < 3 || path[1] != ':' && !path.StartsWith(@"\\") || !Path.IsPathRooted(path)) throw new ArgumentException(L.T("Enter a full path, for example D:\\Games"));
            path = Path.GetFullPath(path);
            if (path.Equals(Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(L.T("Choose a folder, not a whole drive."));
            path = path.TrimEnd('\\');
            Directory.CreateDirectory(path);
            foreach (var s in systems) Directory.CreateDirectory(Path.Combine(path, s));
            return path;
        }

        void CreateGameFolder()
        {
            var systems = SystemFolders();
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var title = L.T("Create a game folder");
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black });
            panel.Children.Add(new TextBlock
            {
                Text = L.F("Makes a folder for each system inside: {0}. Put your games in them. Files that are already there stay as they are.", string.Join(", ", systems)),
                Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 10, 0, 14)
            });
            var line = new DockPanel();
            var browse = new Button { Content = L.T("Choose"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(browse, L.T("Choose where to create the folder"));
            DockPanel.SetDock(browse, Dock.Right);
            var box = new TextBox { Text = DefaultGameFolder(), FontSize = 14 };
            AutomationProperties.SetName(box, title);
            line.Children.Add(browse);
            line.Children.Add(box);
            panel.Children.Add(line);
            var wrong = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
            AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Assertive);
            panel.Children.Add(wrong);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            row.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var ok = new Button { Content = L.T("Create"), IsDefault = true, Style = (Style)win.FindResource("Primary") };
            row.Children.Add(ok);
            panel.Children.Add(row);

            browse.Click += (s, e) =>
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = L.T("Choose where to create the folder") })
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        box.Text = Path.GetFileName(d.SelectedPath).Equals("games", StringComparison.OrdinalIgnoreCase) ? d.SelectedPath : Path.Combine(d.SelectedPath, "Games");
            };
            string made = null;
            var dlg = Dialog(title, panel, 560);
            ok.Click += (s, e) =>
            {
                try { made = MakeGameFolder(box.Text, systems); }
                catch (Exception ex)
                {
                    Sounds.Play(Sfx.Warn);
                    wrong.Text = ex is ArgumentException && !(ex is ArgumentNullException) ? ex.Message : L.F("The folder could not be created: {0}", ex.Message);
                    wrong.Visibility = Visibility.Visible;
                    box.Focus();
                    return;
                }
                dlg.DialogResult = true;
            };
            dlg.Loaded += (s, e) => ok.Focus();
            if (dlg.ShowDialog() == true) UseGameFolder(made);
        }

        void UseGameFolder(string path)
        {
            // a folder inside one that is already scanned needs no entry of its own
            if (!data.Folders.Any(f => (path + "\\").StartsWith(f.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                data.Folders.Add(new RomFolder { Path = path });
                Save();
            }
            ShowFolders();
            SetStatus(L.F("{0} is ready. Put your games in it, then press Scan again.", path));
            Sounds.Play(Sfx.Success);
            try { Process.Start("explorer.exe", "\"" + path + "\"").Dispose(); }
            catch (System.ComponentModel.Win32Exception) { } // the folder is there either way
        }
    }
}
