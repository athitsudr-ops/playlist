using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EmuLauncher
{
    // One line in the file chooser
    public class FileRow : INotifyPropertyChanged
    {
        public string Path, Kind; // Kind: up, folder or file
        public string Name { get; set; }
        public string Note { get; set; }
        public Icon Icon { get; set; }
        bool picked;
        public bool Picked
        {
            get { return picked; }
            set
            {
                picked = value;
                var h = PropertyChanged;
                if (h != null) { h(this, new PropertyChangedEventArgs("Picked")); h(this, new PropertyChangedEventArgs("Spoken")); }
            }
        }
        public string Spoken { get { return Name + (Picked ? ", " + L.T("chosen") : ""); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    // The app's own way to choose games. The one of Windows does not listen to a controller, and nothing can be dragged in without Explorer.
    public partial class App
    {
        static string lastFolder; // where the chooser was left

        // Files of these types, or a whole folder. types is null to choose only a folder. Null when cancelled.
        string[] ChooseFiles(string title, ICollection<string> types, string label)
        {
            bool every = false;
            string here = null;
            int turn = 0;
            string[] result = null;
            var picked = new List<string>();
            var soft = (Brush)win.FindResource("Soft");
            Window dlg = null;

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black, TextWrapping = TextWrapping.Wrap });
            var place = new TextBlock { Foreground = soft, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 12) };
            panel.Children.Add(place);
            var list = new ListBox
            {
                Height = Math.Max(220, Math.Min(560, win.ActualHeight - 330)), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                ItemContainerStyle = (Style)win.FindResource("FileItem"), ItemTemplate = (DataTemplate)win.FindResource("FileRow"), HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list, title);
            var empty = new TextBlock { Foreground = soft, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            panel.Children.Add(new Grid { Children = { list, empty } });

            var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            var filter = new Button();
            var cancel = new Button { Content = L.T("Cancel"), Margin = new Thickness(8, 0, 0, 0) };
            var whole = new Button { Content = L.T("Add this folder"), Margin = new Thickness(8, 0, 0, 0) };
            var add = new Button { Style = (Style)win.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0) };
            if (types != null) foot.Children.Add(filter);
            else whole.Style = (Style)win.FindResource("Primary");
            foreach (var b in new[] { types == null ? whole : add, types == null ? null : whole, cancel })
            {
                if (b == null) continue;
                DockPanel.SetDock(b, Dock.Right);
                foot.Children.Add(b);
            }
            panel.Children.Add(foot);

            Action count = () =>
            {
                add.Content = picked.Count == 0 ? L.T("Add") : L.F("Add {0}", L.N(picked.Count, "file"));
                add.IsEnabled = picked.Count > 0;
                whole.IsEnabled = here != null;
                filter.Content = every ? L.T("All files") : label;
            };
            // the row the focus belongs on, once it exists
            Action<int> focus = at =>
            {
                if (list.Items.Count == 0) { cancel.Focus(); return; }
                at = Math.Max(0, Math.Min(list.Items.Count - 1, at));
                list.SelectedIndex = at;
                list.ScrollIntoView(list.Items[at]);
                list.UpdateLayout();
                var item = list.ItemContainerGenerator.ContainerFromIndex(at) as ListBoxItem;
                if (item != null) item.Focus();
            };
            Action<string, string> open = null;
            open = async (folder, from) =>
            {
                int mine = ++turn;
                empty.Text = L.T("Reading the folder...");
                List<FileRow> rows = null;
                string wrong = null;
                var wanted = types == null ? null : every ? new string[0] : types.ToArray();
                var own = data.Folders.Select(f => f.Path).ToArray();
                try { rows = await Task.Run(() => folder == null ? Places(own) : RowsOf(folder, wanted)); }
                catch (UnauthorizedAccessException) { wrong = L.F("No permission to open {0}", folder); }
                catch (Exception ex) { wrong = L.F("{0} could not be opened: {1}", folder, ex.Message); }
                if (mine != turn) return; // another one was opened in the meantime
                if (rows == null)
                {
                    Sounds.Play(Sfx.Warn);
                    empty.Text = "";
                    if (folder != null && folder == lastFolder) { lastFolder = null; open(null, null); }
                    else place.Text = wrong;
                    return;
                }
                here = lastFolder = folder;
                foreach (var r in rows) r.Picked = picked.Contains(r.Path, StringComparer.OrdinalIgnoreCase);
                place.Text = folder ?? L.T("This PC");
                place.ToolTip = folder;
                list.ItemsSource = rows;
                empty.Text = rows.Any(r => r.Kind != "up") ? "" : types == null ? L.T("There are no folders in here.") : L.T("There is nothing to add in here.");
                count();
                int at = from == null ? -1 : rows.FindIndex(r => from.Equals(r.Path, StringComparison.OrdinalIgnoreCase) && r.Kind != "up");
                focus(at >= 0 ? at : rows.Count > 1 && rows[0].Kind == "up" ? 1 : 0);
            };
            Action up = () =>
            {
                if (here == null) return;
                var parent = Path.GetDirectoryName(here); // null above a drive
                Sounds.Play(Sfx.Back);
                open(parent, here);
            };
            Action<FileRow> act = row =>
            {
                if (row == null) return;
                if (row.Kind == "up") { up(); return; }
                if (row.Kind == "folder") { Sounds.Play(Sfx.Click); open(row.Path, null); return; }
                row.Picked = !row.Picked;
                Sounds.Play(row.Picked ? Sfx.On : Sfx.Off);
                if (row.Picked) picked.Add(row.Path);
                else picked.RemoveAll(p => p.Equals(row.Path, StringComparison.OrdinalIgnoreCase));
                count();
            };

            filter.Click += (s, e) => { every = !every; count(); open(here, null); };
            cancel.Click += (s, e) => dlg.DialogResult = false;
            whole.Click += (s, e) => { result = new[] { here }; dlg.DialogResult = true; };
            add.Click += (s, e) => { result = picked.ToArray(); dlg.DialogResult = true; };
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (item != null) act(item.DataContext as FileRow);
            };

            dlg = Dialog(title, panel, 760);
            // The list keeps the arrow keys to itself, so the way to the buttons and back is made here.
            dlg.PreviewKeyDown += (s, e) =>
            {
                var item = Keyboard.FocusedElement as ListBoxItem;
                bool taken = true;
                if (e.Key == Key.Escape || e.Key == Key.Back) { if (here == null) dlg.DialogResult = false; else up(); }
                else if (item != null && (e.Key == Key.Enter || e.Key == Key.Space)) act(item.DataContext as FileRow);
                else if (item != null && e.Key == Key.Left) up();
                else if (item != null && (e.Key == Key.Right || e.Key == Key.Down && list.SelectedIndex == list.Items.Count - 1))
                    (types != null && add.IsEnabled ? add : whole.IsEnabled ? whole : cancel).Focus();
                else if (item == null && e.Key == Key.Up) focus(list.SelectedIndex);
                else taken = false;
                if (taken) e.Handled = true;
            };
            dlg.Loaded += (s, e) => { SendKey(Key.F24); open(lastFolder, null); };
            count();
            return dlg.ShowDialog() == true ? result : null;
        }

        // where to begin: game folders in use, the usual places and the drives
        static List<FileRow> Places(string[] own)
        {
            var rows = new List<FileRow>();
            Action<string, string, string> add = (path, name, kind) =>
            {
                if (string.IsNullOrEmpty(path) || rows.Any(r => r.Path.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) || !Directory.Exists(path)) return;
                rows.Add(new FileRow { Path = path, Name = name, Note = name == path ? "" : path, Kind = "folder", Icon = Icon.Get(kind) });
            };
            foreach (var d in DriveInfo.GetDrives())
            {
                bool ready;
                string label = "";
                try { ready = d.IsReady; if (ready) label = d.VolumeLabel; }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (ready) add(d.RootDirectory.FullName, d.Name.TrimEnd('\\') + (label == "" ? "" : "  " + label), "drive");
            }
            add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), L.T("Desktop"), "folder");
            add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), L.T("Downloads"), "folder");
            foreach (var f in own) add(f, f, "folder");
            return rows;
        }

        // types: null for folders only, none for every file
        static List<FileRow> RowsOf(string folder, string[] types)
        {
            var here = new DirectoryInfo(folder);
            const FileAttributes Out = FileAttributes.Hidden | FileAttributes.System;
            var rows = new List<FileRow> { new FileRow { Path = folder, Name = L.T("Up one level"), Kind = "up", Icon = Icon.Get("back") } };
            var order = StringComparer.CurrentCultureIgnoreCase;
            rows.AddRange(here.EnumerateDirectories().Where(d => (d.Attributes & Out) == 0).OrderBy(d => d.Name, order)
                .Select(d => new FileRow { Path = d.FullName, Name = d.Name, Kind = "folder", Icon = Icon.Get("folder") }));
            if (types == null) return rows;
            rows.AddRange(here.EnumerateFiles().Where(f => (f.Attributes & Out) == 0 && (types.Length == 0 || types.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))).OrderBy(f => f.Name, order)
                .Select(f => new FileRow { Path = f.FullName, Name = f.Name, Note = SizeText(f.Length), Kind = "file", Icon = Icon.Get("file") }));
            return rows;
        }

        static string SizeText(long size)
        {
            return size >= 1L << 30 ? (size / (double)(1L << 30)).ToString("0.0") + " GB" : size >= 1 << 20 ? (size >> 20) + " MB" : Math.Max(1, size >> 10) + " KB";
        }
    }
}
