using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace EmuLauncher
{
    // One line on the Systems page of the settings.
    public class SystemRow : INotifyPropertyChanged
    {
        public GameSystem System { get; set; }
        public bool Lifted { get; set; } // being moved right now
        public Func<string> Describe;

        public string Name { get { return System.Name; } }
        public Icon Icon { get { return System.Icon; } }
        public bool Own { get { return System.Own; } }
        public string Info { get { return Describe(); } }
        public string GripName { get { return L.T("Change the order") + ": " + Name; } }
        public string EditName { get { return L.T("Edit") + ": " + Name; } }
        public string RemoveName { get { return L.T("Remove") + ": " + Name; } }
        public string RestoreName { get { return L.T("Add back") + ": " + Name; } }
        public string DeleteName { get { return L.T("Delete") + ": " + Name; } }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(null));
        }
    }

    // The user's own choice of systems: their order, which ones are shown, and ones that Playlist does not know by itself.
    public partial class App
    {
        // Steam has had its own switch from the start, so removing it here simply turns that off
        bool Shown(GameSystem s) { return s.Id == "steam" ? Steam.Found && data.SteamGames : !s.Removed; }

        Emulator EmulatorOf(GameSystem s) { return s.Own ? s.Emulator : emulators.FirstOrDefault(e => e.Id == s.EmulatorId); }

        // the emulators that at least one shown system runs on
        List<Emulator> NeededEmulators()
        {
            return GameSystem.All.Where(Shown).Select(EmulatorOf).Where(e => e != null).Distinct().ToList();
        }

        void SetUpSystems()
        {
            Click("AddSystem", () => EditSystem(null));
            Click("DefaultOrder", () =>
            {
                var standard = GameSystem.BuiltIn.Select(s => s.Id).ToList();
                data.Systems = data.Systems.OrderBy(e => { int i = standard.IndexOf(e.Id); return i < 0 ? int.MaxValue : i; }).ToList();
                SystemsChanged();
            });
            SetUpSystemDrag();
            foreach (var list in new[] { "SystemList", "RemovedList" })
                Get<ItemsControl>(list).AddHandler(Button.ClickEvent, new RoutedEventHandler(OnSystemButton));
        }

        void BuildNav()
        {
            var panel = Get<Panel>("NavSystems");
            panel.Children.Clear();
            foreach (var key in nav.Keys.Where(k => k != "home" && k != "all" && k != "web" && k != "settings").ToList()) nav.Remove(key);
            foreach (var s in GameSystem.All) AddNav("NavSystems", s.Id, s.Name, s.Icon);
        }

        void SystemsChanged()
        {
            GameSystem.Use(data.Systems);
            // the game page is filled again when it is opened; until then it must not hold on to a system that is gone
            listing = true;
            tiles.ItemsSource = null;
            listing = false;
            BuildNav();
            Save();
            if (nav.ContainsKey(view) && nav[view].IsChecked != true) nav[view].IsChecked = true;
            foreach (var g in data.Games) g.Refresh();
            RefreshAll();
            EmulatorsChanged();
        }

        List<SystemRow> rows = new List<SystemRow>(), removedRows = new List<SystemRow>();

        void ShowSystems()
        {
            var shown = GameSystem.All.Where(Shown).ToList();
            var gone = GameSystem.All.Where(s => !Shown(s) && (s.Id != "steam" || Steam.Found)).ToList();
            // unchanged lines stay in place, so that a scan finishing in the background does not take the focus away
            if (rows.Select(r => r.System).SequenceEqual(shown) && removedRows.Select(r => r.System).SequenceEqual(gone))
            {
                foreach (var r in rows.Concat(removedRows)) r.Refresh();
                return;
            }
            EndDrag(false);
            rows = shown.Select(s => new SystemRow { System = s, Lifted = s.Id == lifted, Describe = () => About(s) }).ToList();
            removedRows = gone.Select(s => new SystemRow { System = s, Describe = () => About(s) }).ToList();
            Get<ItemsControl>("SystemList").ItemsSource = rows;
            Get<ItemsControl>("RemovedList").ItemsSource = removedRows;
            Show("RemovedCard", gone.Count > 0);
            Show("NoSystems", shown.Count == 0);
        }

        string About(GameSystem s)
        {
            int n = data.Games.Count(g => g.SystemId == s.Id && !g.Hidden && !(g.IsSteam && g.Missing));
            var emu = EmulatorOf(s);
            var with = s.Id == "steam" ? "Steam" : s.Id == "pc" ? "Windows" : emu.NotFound && s.Own ? L.T("No emulator chosen") : emu.Name;
            return L.N(n, "game") + " · " + with + (s.Own ? " · " + string.Join(" ", s.Extensions) : "");
        }

        void OnSystemButton(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button;
            var row = b == null ? null : b.DataContext as SystemRow;
            if (row == null) return;
            var s = row.System;
            var entry = data.Systems.First(x => x.Id == s.Id);
            var act = b.Tag as string;
            switch (act)
            {
                case "grip":
                    PressGrip(row);
                    break;
                case "edit":
                    EditSystem(s);
                    break;
                case "remove":
                    int at = rows.IndexOf(row);
                    if (s.Id == "steam") Get<CheckBox>("SteamGames").IsChecked = false;
                    else { entry.Removed = true; SystemsChanged(); }
                    SetStatus(L.F("{0} was removed. Its games and play time are kept, and you can add it back below.", s.Name));
                    if (rows.Count > 0) FocusRow(rows[Math.Min(at, rows.Count - 1)].System.Id, "remove");
                    else Get<Button>("AddSystem").Focus();
                    break;
                case "restore":
                    if (s.Id == "steam") Get<CheckBox>("SteamGames").IsChecked = true;
                    else
                    {
                        entry.Removed = false;
                        SystemsChanged();
                        ScanFor(null); // files that were passed over while it was gone
                    }
                    SetStatus(L.F("{0} is back.", s.Name));
                    FocusRow(s.Id, "remove");
                    break;
                case "delete":
                    if (running != null && running.SystemId == s.Id) { SetStatus(L.T("Close the game first.")); return; }
                    int n = data.Games.Count(g => g.SystemId == s.Id);
                    if (!Ask(L.F("Delete {0} for good?", s.Name),
                        L.F("Its settings and {0}, with their play time, are deleted from Playlist. This cannot be undone. The game files stay on your PC.", L.N(n, "game")), L.T("Delete"), L.T("Cancel"))) return;
                    data.Systems.Remove(entry);
                    data.Games.RemoveAll(g => g.SystemId == s.Id);
                    SystemsChanged();
                    Get<Button>("AddSystem").Focus();
                    break;
            }
        }

        // the lines are new after a change, so the focus goes to the same button on the line that moved
        void FocusRow(string id, string act)
        {
            var list = Get<ItemsControl>("SystemList");
            list.UpdateLayout();
            var row = rows.FirstOrDefault(r => r.System.Id == id);
            var line = row == null ? null : list.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
            if (line == null) return;
            line.BringIntoView();
            var buttons = Buttons(line).Where(b => b.IsEnabled && b.IsVisible).ToList();
            var hit = buttons.FirstOrDefault(b => b.Tag as string == act) ?? buttons.FirstOrDefault();
            if (hit != null) hit.Focus();
        }

        static IEnumerable<Button> Buttons(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is Button) yield return (Button)c;
                else foreach (var b in Buttons(c)) yield return b;
            }
        }

        async void ScanFor(string folder)
        {
            while (scanning) await Task.Delay(200);
            var paths = data.Folders.Select(f => f.Path).ToList();
            if (folder != null && !paths.Contains(folder, StringComparer.OrdinalIgnoreCase)) paths.Add(folder);
            if (paths.Count > 0) RunScan(paths.ToArray(), folder != null);
        }

        // ---------- adding and editing ----------

        // Turns "iso, *.GCM" into { ".iso", ".gcm" }; null when a part cannot be a file type.
        static string[] ReadTypes(string text)
        {
            var parts = text.ToLowerInvariant().Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => "." + p.TrimStart('*', '.')).Distinct().ToArray();
            return parts.All(p => Regex.IsMatch(p, @"^\.[a-z0-9_+\-]{1,12}$")) ? parts : null;
        }

        void EditSystem(GameSystem old)
        {
            var entry = old == null ? null : data.Systems.First(e => e.Id == old.Id);
            var soft = (Brush)win.FindResource("Soft");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var title = L.T(old == null ? "Add a system" : "Edit system");
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black });

            Func<string, string, string, Action<TextBox>, TextBox> field = (label, hint, value, browse) =>
            {
                panel.Children.Add(new TextBlock { Text = L.T(label), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 5) });
                var box = new TextBox { Text = value ?? "", FontSize = 14 };
                AutomationProperties.SetName(box, L.T(label));
                var line = new DockPanel();
                if (browse != null)
                {
                    var b = new Button { Content = L.T("Choose"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
                    AutomationProperties.SetName(b, L.T("Choose") + ": " + L.T(label));
                    b.Click += (s, e) => browse(box);
                    DockPanel.SetDock(b, Dock.Right);
                    line.Children.Add(b);
                }
                line.Children.Add(box);
                panel.Children.Add(line);
                if (hint != null) panel.Children.Add(new TextBlock { Text = L.T(hint), Foreground = soft, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
                return box;
            };
            Window dlg = null;
            var name = field("Name", null, entry == null ? null : entry.Name, null);
            var types = field("File types", "For example: .sfc .smc", entry == null ? null : string.Join(" ", old.Extensions), null);
            var program = field("Emulator program", null, entry == null ? null : entry.Emulator.Path, box =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Emulator program"), Filter = L.T("Programs") + "|*.exe" };
                if (d.ShowDialog(dlg) == true) box.Text = d.FileName;
            });
            var folder = field("Game folder (optional)", "Every file of these types in this folder belongs to this system. Useful for .iso, .chd and .zip, which several systems share.", entry == null ? null : entry.Folder, box =>
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = L.T("Choose the folder that holds your games"), ShowNewFolderButton = false })
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) box.Text = d.SelectedPath;
            });
            var args = field("Launch command", "{rom} is the game file. Add the emulator's own options around it if it needs any.", entry == null || string.IsNullOrWhiteSpace(entry.Emulator.Args) ? "{rom}" : entry.Emulator.Args, null);

            var wrong = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
            AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Assertive);
            panel.Children.Add(wrong);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            row.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var ok = new Button { Content = L.T(old == null ? "Add" : "Save"), IsDefault = true, Style = (Style)win.FindResource("Primary") };
            row.Children.Add(ok);
            panel.Children.Add(row);

            string[] exts = null;
            ok.Click += (s, e) =>
            {
                exts = ReadTypes(types.Text);
                TextBox at = null;
                string text = null;
                var exe = program.Text.Trim().Trim('"');
                var dir = folder.Text.Trim().Trim('"');
                if (name.Text.Trim().Length == 0) { at = name; text = L.T("Enter a name."); }
                else if (GameSystem.All.Any(x => x != old && x.Name.Equals(name.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))) { at = name; text = L.T("There is already a system with this name. It may be under Removed systems."); }
                else if (exts == null || exts.Length == 0) { at = types; text = L.T("Enter at least one file type, for example .sfc"); }
                else if (exe.Length > 0 && !(File.Exists(exe) && Path.IsPathRooted(exe))) { at = program; text = L.T("This program was not found."); }
                else if (dir.Length > 0 && !(Directory.Exists(dir) && Path.IsPathRooted(dir))) { at = folder; text = L.T("This folder was not found."); }
                if (at != null)
                {
                    Sounds.Play(Sfx.Warn);
                    wrong.Text = text;
                    wrong.Visibility = Visibility.Visible;
                    at.Focus();
                    return;
                }
                program.Text = exe;
                folder.Text = dir.Length == 0 ? "" : Path.GetFullPath(dir);
                dlg.DialogResult = true;
            };
            dlg = Dialog(title, panel, 560);
            dlg.Loaded += (s, e) => { name.Focus(); name.SelectAll(); };
            if (dlg.ShowDialog() != true) return;

            if (entry == null)
            {
                entry = new SystemEntry { Id = GameSystem.OwnPrefix + Guid.NewGuid().ToString("N").Substring(0, 8), Emulator = new EmulatorSetting() };
                data.Systems.Add(entry);
            }
            entry.Name = name.Text.Trim();
            entry.Extensions = string.Join(" ", exts);
            entry.Folder = folder.Text.Length == 0 ? null : folder.Text;
            entry.Emulator.Path = program.Text.Length == 0 ? null : program.Text;
            var command = args.Text.Trim();
            entry.Emulator.Args = command.Length == 0 || command == "{rom}" ? null : command;

            GameSystem.Use(data.Systems);
            var system = GameSystem.Get(entry.Id);
            if (entry.Folder != null)
            {
                if (!data.Folders.Any(f => f.Path.Equals(entry.Folder, StringComparison.OrdinalIgnoreCase))) data.Folders.Add(new RomFolder { Path = entry.Folder });
                ShowFolders();
                // games from that folder that had been filed under another system
                foreach (var g in data.Games.Where(g => !g.IsSteam && !g.IsPc && system.Extensions.Contains(Path.GetExtension(g.Path).ToLowerInvariant()) && system.InFolder(g.Path))) g.SystemId = system.Id;
            }
            SystemsChanged();
            if (view == "settings") FocusRow(entry.Id, "edit");
            ScanFor(entry.Folder);
        }
    }
}
