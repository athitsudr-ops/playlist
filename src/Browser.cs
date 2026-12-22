using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace EmuLauncher
{
    // The browsers that are installed on this PC, as they registered themselves with Windows.
    static class Browsers
    {
        public class Entry { public string Name, Exe; }

        internal static string Place = @"Software\Clients\StartMenuInternet";

        public static List<Entry> Installed()
        {
            var list = new List<Entry>();
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var bits in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    using (var root = RegistryKey.OpenBaseKey(hive, bits))
                    using (var all = root.OpenSubKey(Place))
                    {
                        if (all == null) continue;
                        foreach (var id in all.GetSubKeyNames())
                        {
                            if (id.Equals("IEXPLORE.EXE", StringComparison.OrdinalIgnoreCase)) continue; // only opens Edge nowadays
                            using (var k = all.OpenSubKey(id))
                            using (var c = all.OpenSubKey(id + @"\shell\open\command"))
                            {
                                var exe = Program(c == null ? null : c.GetValue("") as string);
                                if (exe == null || list.Any(b => b.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) continue;
                                list.Add(new Entry { Name = k.GetValue("") as string ?? Describe(exe), Exe = exe });
                            }
                        }
                    }
            return list.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // the program in a command such as "C:\...\browser.exe" --option; null if it is not there any more
        static string Program(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var m = Regex.Match(Environment.ExpandEnvironmentVariables(command.Trim()), "^\"([^\"]+)\"|^(.+?\\.exe)(\\s|$)", RegexOptions.IgnoreCase);
            var exe = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            return exe.Length > 0 && File.Exists(exe) ? exe : null;
        }

        public static string Describe(string exe)
        {
            var name = FileVersionInfo.GetVersionInfo(exe).FileDescription;
            return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(exe) : name;
        }

        // Turns what was typed into an address; anything that is not one becomes a search. Only web pages, never files or programs.
        public static string Address(string text)
        {
            text = text.Trim();
            if (text.Length == 0) return null;
            Uri u;
            if (Regex.IsMatch(text, "^https?://", RegexOptions.IgnoreCase))
                return Uri.TryCreate(text, UriKind.Absolute, out u) && u.Host.Length > 0 ? u.AbsoluteUri : null;
            bool local = Regex.IsMatch(text, @"^(localhost|\d{1,3}(\.\d{1,3}){3})(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase);
            if ((local || Regex.IsMatch(text, @"^[^\s/:?#@]+\.[^\s/:?#@.\d][^\s/:?#@.]+(:\d+)?([/?#]\S*)?$")) && Uri.TryCreate((local ? "http://" : "https://") + text, UriKind.Absolute, out u)) return u.AbsoluteUri;
            return "https://www.google.com/search?q=" + Uri.EscapeDataString(text);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int w, int h, IntPtr[] icons, uint[] ids, uint count, uint flags);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        public static ImageSource Picture(string exe)
        {
            var icons = new IntPtr[1];
            if (PrivateExtractIcons(exe, 0, 48, 48, icons, new uint[1], 1, 0) == 0 || icons[0] == IntPtr.Zero) return null;
            try
            {
                var b = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                b.Freeze();
                return b;
            }
            finally { DestroyIcon(icons[0]); }
        }
    }

    // The browser page: an address box, shortcuts, and the choice of the browser that opens them.
    partial class App
    {
        // home, settings and the browser are pages of their own; every other view is a list of games
        bool GameList { get { return view != "home" && view != "settings" && view != "web"; } }

        void SetUpBrowser()
        {
            var box = Get<TextBox>("Address");
            Action open = () =>
            {
                var url = Browsers.Address(box.Text);
                if (url == null) { Sounds.Play(Sfx.Warn); box.Focus(); return; }
                if (OpenWeb(url)) box.Clear();
            };
            box.TextChanged += (s, e) => Show("AddressHint", box.Text.Length == 0);
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; open(); } };
            Click("AddressOpen", open);
            Click("AddLink", AddLink);
            Click("OtherBrowser", ChooseBrowser);
            Get<ItemsControl>("LinkList").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = (FrameworkElement)e.OriginalSource;
                var link = b.DataContext as WebLink;
                if (link == null) return;
                if ((string)b.Tag == "remove")
                {
                    data.Links.Remove(link);
                    Save();
                    ShowLinks();
                    SetStatus(L.F("{0} was removed from the shortcuts.", link.Name));
                }
                else OpenWeb(link.Url);
            }));
            SetUpWebPage();
        }

        // A site from the browser page: inside the app, or in the chosen browser. True when it is being opened.
        bool OpenWeb(string url)
        {
            if (data.Browser != null) return OpenPage(url);
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
            OpenInApp(url);
            return true;
        }

        void ShowBrowser()
        {
            ShowLinks();
            var panel = Get<WrapPanel>("BrowserList");
            panel.Children.Clear();
            AddBrowser(panel, L.T("In this app"), null);
            AddBrowser(panel, L.T("Windows default"), "windows");
            var list = Browsers.Installed();
            foreach (var own in new[] { data.OwnBrowser, data.Browser }.Where(p => p != null && p != "windows" && File.Exists(p)))
                if (!list.Any(b => b.Exe.Equals(own, StringComparison.OrdinalIgnoreCase))) list.Add(new Browsers.Entry { Name = Browsers.Describe(own), Exe = own });
            foreach (var b in list) AddBrowser(panel, b.Name, b.Exe);
            if (!panel.Children.OfType<RadioButton>().Any(r => r.IsChecked == true)) ((RadioButton)panel.Children[1]).IsChecked = true; // the chosen one is gone
            foreach (RadioButton r in panel.Children)
            {
                var exe = (string)r.Tag;
                r.Checked += (s, e) => { data.Browser = exe; Save(); };
            }
        }

        void AddBrowser(Panel panel, string name, string exe)
        {
            var words = new StackPanel { Orientation = Orientation.Horizontal };
            ImageSource picture = null;
            try { if (exe != null && exe != "windows") picture = Browsers.Picture(exe); }
            catch (Exception) { } // the name is enough
            if (picture != null)
            {
                var image = new Image { Source = picture, Width = 20, Height = 20, Margin = new Thickness(0, 0, 9, 0) };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                words.Children.Add(image);
            }
            words.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var r = new RadioButton
            {
                GroupName = "browser", Style = (Style)win.FindResource("Segment"), Content = words, Tag = exe, ToolTip = exe == "windows" ? null : exe, Margin = new Thickness(0, 0, 8, 8),
                IsChecked = exe == null ? data.Browser == null : exe.Equals(data.Browser, StringComparison.OrdinalIgnoreCase)
            };
            AutomationProperties.SetName(r, name);
            panel.Children.Add(r);
        }

        void ShowLinks()
        {
            Get<ItemsControl>("LinkList").ItemsSource = data.Links.ToList();
            Show("NoLinks", data.Links.Count == 0);
        }

        void ChooseBrowser()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Choose a browser program"), Filter = L.T("Programs") + "|*.exe" };
            if (d.ShowDialog(win) != true) return;
            data.Browser = data.OwnBrowser = d.FileName;
            Save();
            ShowBrowser();
        }

        void AddLink()
        {
            var url = "";
            string wrong = null;
            while (true)
            {
                if (!Ask(L.T("Add a shortcut"), wrong ?? L.T("Type the address of a website, for example youtube.com"), L.T("Next"), L.T("Cancel"), ref url)) return;
                var made = url.Contains(" ") ? null : Browsers.Address(url);
                if (made != null && (!made.StartsWith("https://www.google.com/search?q=") || url.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase))) { url = made; break; }
                wrong = L.T("That is not a web address. Try something like youtube.com");
                Sounds.Play(Sfx.Warn);
            }
            var name = new WebLink { Url = url }.Host;
            if (!Ask(L.T("Name of the shortcut"), url, L.T("Add"), L.T("Cancel"), ref name)) return;
            data.Links.Add(new WebLink { Name = name.Length == 0 ? new WebLink { Url = url }.Host : name, Url = url });
            Save();
            ShowLinks();
            Sounds.Play(Sfx.Success);
        }

        // Opens a website outside the app; also used by the links elsewhere in the app. True when a browser was started.
        bool OpenPage(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https" && u.Scheme != "http") return false;
            var exe = data.Browser == "windows" ? null : data.Browser;
            bool gone = exe != null && !File.Exists(exe);
            try
            {
                var start = exe == null || gone ? new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }
                    : new ProcessStartInfo(exe, "\"" + u.AbsoluteUri + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
                using (Process.Start(start)) { } // null when a browser that is already open takes over
            }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", url, ex.Message)); return false; }
            if (gone) SetStatus(L.T("The chosen browser is no longer there, so the Windows default was used."));
            return true;
        }
    }
}
