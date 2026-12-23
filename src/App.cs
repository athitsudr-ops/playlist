using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

[assembly: AssemblyTitle("Playlist")]
[assembly: AssemblyVersion("2.7.1.0")]

namespace EmuLauncher
{
    public class NavEntry
    {
        public string Name { get; set; }
        public Icon Icon { get; set; }
        public string CountText { get; set; }
    }

    public partial class App
    {
        static string AppName { get { return L.T("Playlist"); } }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [STAThread]
        static void Main(string[] args)
        {
            if (Shell.Watcher(args)) return;
            bool boot = args.Contains(Startup.Argument, StringComparer.OrdinalIgnoreCase); // opened by Windows itself
            Hurry();
            WebParts.Register();
            WaitForOld(args);
            bool first;
            // one window per library folder, so that two copies never overwrite each other's data
            using (new Mutex(true, "EmuLauncher." + Store.AppDir.ToLowerInvariant().GetHashCode().ToString("x"), out first))
            {
                if (!first)
                {
                    if (!boot) MessageBox.Show(L.F("{0} is already open.", AppName), AppName);
                    return;
                }
                var app = new Application();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show(e.Exception.Message, L.F("{0} ran into a problem", AppName), MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                try { app.Run(new App().Build(boot)); }
                finally { Shell.Leave(shellClosed); }
                Sounds.Leave();
            }
        }

        // Windows notes what is compiled while opening and prepares it on the other processor cores the next time
        static void Hurry()
        {
            try
            {
                if (!Directory.Exists(Store.DataDir)) return;
                System.Runtime.ProfileOptimization.SetProfileRoot(Store.DataDir);
                System.Runtime.ProfileOptimization.StartProfile("startup.profile");
            }
            catch (Exception) { } // only slower
        }

        Window win;
        LibraryData data;
        Emulator[] emulators;
        ListBox tiles;
        CoverFlow flow; // the other way to look at the games in tiles, which stays in charge of the selection
        TextBox search;
        string view = "home"; // home, all, web, settings or a system id
        bool scanning, fetching, fetchAgain, reportCovers, sortByRecent, snapshotQueued;

        Game hero;
        Game nowRunning;
        // the game that is starting or being played; the music steps aside for it
        Game running { get { return nowRunning; } set { nowRunning = value; if (value != null) EndBootFront(); Sounds.Game(value != null); if (value != null && web != null) web.Pause(); } }
        readonly Dictionary<string, RadioButton> nav = new Dictionary<string, RadioButton>();
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };

        T Get<T>(string name) where T : class { return (T)win.FindName(name); }
        void Click(string name, Action act) { Get<Button>(name).Click += (s, e) => act(); }
        void Text(string name, string text) { Get<TextBlock>(name).Text = text; }
        void Show(string name, bool visible) { Get<UIElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }

        Window Build(bool boot)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                win = (Window)XamlReader.Load(s);
            // menus and dialogs live outside the window's tree but share its look
            Application.Current.Resources.MergedDictionaries.Add(win.Resources);

            string warning;
            data = Store.Load(out warning);
            L.Set(data.Language);
            Theme.Apply(win, data.Theme);
            emulators = Emulator.Create(data);
            tiles = Get<ListBox>("Tiles");
            search = Get<TextBox>("Search");

            AddNav("NavTop", "home", "Home");
            AddNav("NavTop", "all", "Collection");
            AddNav("NavTop", "web", "Browser");
            AddNav("NavTop", "settings", "Settings");
            BuildNav();

            SetUpWindow();
            SetUpMotion();
            Get<RadioButton>(L.Thai ? "LangTh" : "LangEn").IsChecked = true;
            Get<RadioButton>(Theme.Light ? "ThemeLight" : "ThemeDark").IsChecked = true;
            foreach (var pick in new[] { "LangTh", "LangEn" })
            {
                var lang = pick == "LangTh" ? "th" : "en";
                Get<RadioButton>(pick).Checked += (s, e) => { data.Language = lang; L.Set(lang); Save(); LanguageChanged(); };
            }
            foreach (var pick in new[] { "ThemeDark", "ThemeLight" })
            {
                var theme = pick == "ThemeLight" ? "light" : "dark";
                Get<RadioButton>(pick).Checked += (s, e) => { data.Theme = theme; Theme.Apply(win, theme); if (web != null) web.Light(Theme.Light); ShowGames(); Get<LiquidBackdrop>("Liquid").Update(); Save(); QueueSnapshot(); };
            }

            search.TextChanged += (s, e) =>
            {
                Show("SearchHint", search.Text.Length == 0);
                if (search.Text.Length > 0 && !GameList) Go("all");
                else ShowGames();
            };
            foreach (var p in Pills) Get<RadioButton>(p).Checked += (s, e) => ShowGames();
            Click("Sort", () => { sortByRecent = !sortByRecent; ShowGames(); });

            flow = Get<CoverFlow>("Flow");
            flow.Picked += i => { Sounds.Play(Sfx.Hover); tiles.SelectedIndex = i; };
            flow.Opened += () => Launch(Selected);
            flow.ContextMenu = new ContextMenu();
            flow.ContextMenuOpening += (s, e) => { e.Handled = true; if (Selected != null) OpenMenu(Selected, null); };
            Click("Layout", () => { data.CoverFlow = !data.CoverFlow; Save(); ShowGames(); });

            tiles.SelectionChanged += (s, e) => { if (!listing) ShowDetail(); };
            tiles.MouseDoubleClick += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || TileAt(e.OriginalSource) == null) return;
                Launch(Selected);
            };
            tiles.PreviewMouseRightButtonDown += (s, e) =>
            {
                var item = TileAt(e.OriginalSource);
                if (item == null) return;
                item.IsSelected = true;
                item.Focus();
            };
            tiles.ContextMenu = new ContextMenu(); // needed for ContextMenuOpening; the real menu is built per game
            tiles.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                if (Selected != null) OpenMenu(Selected, null);
            };

            Click("Play", () => Launch(Selected));
            Click("Fav", () => ToggleFavorite(Selected));
            Click("More", () => OpenMenu(Selected, Get<Button>("More")));
            Click("HeroPlay", () => { if (hero == null) AddFolder(); else Launch(hero); });
            Click("HeroFav", () => ToggleFavorite(hero));
            Click("HeroMore", () => OpenMenu(hero, Get<Button>("HeroMore")));
            Click("SeeAll", () => Go("all"));
            Click("Manage", () => { Get<RadioButton>("SetEmulators").IsChecked = true; Go("settings"); });
            Click("AddFolder", AddFolder);
            Click("AddFolder2", AddFolder);
            Click("NewFolder", CreateGameFolder);
            Click("NewFolder2", CreateGameFolder);
            Get<FrameworkElement>("Root").SizeChanged += (s, e) =>
            {
                bool tight = e.NewSize.Width < 1200;
                SizeMenu();
                Get<FrameworkElement>("SearchArea").Width = tight ? 200 : 270;
                if (tight != pillsTight) ShowGames();
            };
            Click("AddFiles", AddFiles);
            Click("Rescan", () => { RunScan(data.Folders.Select(f => f.Path).ToArray(), true); accountAsked = DateTime.MinValue; SyncSteam(); });
            Click("Detect", Detect);
            Click("InstallAll", () => Install(emulators.Where(x => x.NotFound && NeededEmulators().Contains(x)).ToList()));
            SetUpSystems();
            foreach (var list in new[] { "ShelfList", "RecentList" })
                Get<ItemsControl>(list).AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
                {
                    hero = ((FrameworkElement)e.OriginalSource).DataContext as Game;
                    ShowHome();
                }));

            var fs = Get<CheckBox>("Fullscreen");
            fs.IsChecked = data.Fullscreen;
            OnToggle(fs, () => { data.Fullscreen = fs.IsChecked == true; Save(); });

            var motion = Get<CheckBox>("Animations");
            motion.IsChecked = data.Animations;
            OnToggle(motion, () =>
            {
                data.Animations = motion.IsChecked == true;
                Motion.Enabled = data.Animations;
                Motion.Update();
                Save();
            });

            var lite = Get<CheckBox>("Performance");
            lite.IsChecked = Motion.Lite = data.Performance;
            OnToggle(lite, () => { data.Performance = Motion.Lite = lite.IsChecked == true; Save(); });

            SetUpStartup(boot);
            SetUpConsole(boot);

            Steam.Use(data.SteamFolders);
            ShowSteamFolders();
            Click("AddSteam", AddSteamFolder);
            Click("AddSteam2", AddSteamFolder);
            Get<ItemsControl>("SteamFolderList").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var l = ((FrameworkElement)e.OriginalSource).DataContext as Steam.Library;
                if (l == null || !l.Own) return;
                data.SteamFolders.RemoveAll(p => p.Equals(l.Path, StringComparison.OrdinalIgnoreCase));
                Steam.Use(data.SteamFolders);
                Save();
                ShowSteamFolders();
                SyncSteam(); // its games leave the view but keep their history
            }));
            var steam = Get<CheckBox>("SteamGames");
            steam.IsChecked = data.SteamGames;
            OnToggle(steam, () =>
            {
                data.SteamGames = steam.IsChecked == true;
                if (data.SteamGames) foreach (var g in data.Games.Where(g => g.IsSteam)) g.Hidden = false;
                Save();
                RefreshAll();
                SyncSteam();
            });

            var auto = Get<CheckBox>("AutoCovers");
            auto.IsChecked = data.AutoCovers;
            OnToggle(auto, () =>
            {
                data.AutoCovers = auto.IsChecked == true;
                Save();
                if (data.AutoCovers) { FetchCovers(null, true); FetchSteamArt(); }
            });
            var upscale = Get<CheckBox>("UpscaleCovers");
            upscale.IsChecked = Upscale.Enabled = data.UpscaleCovers;
            upscale.Visibility = Upscale.Found ? Visibility.Visible : Visibility.Collapsed;
            OnToggle(upscale, () =>
            {
                Upscale.Enabled = data.UpscaleCovers = upscale.IsChecked == true;
                Save();
                foreach (var g in data.Games.Where(g => !g.IsSteam)) g.Refresh();
                if (view == "home") ShowHeroArt();
                UpscaleCovers();
            });
            SetUpUpdate();
            SetUpSteamAccount();
            SetUpRetro();
            SetUpBackup();
            SetUpBrowser();
            Click("FindCovers", () => { FetchCovers(null, true); FetchSteamArt(); });

            var emus = Get<ItemsControl>("EmuList");
            emus.ItemsSource = emulators;
            emus.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnEmulatorButton));
            emus.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler((s, e) =>
            {
                var box = e.OriginalSource as TextBox;
                if (box == null) return;
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    ((Emulator)box.DataContext).Refresh();
                    Save();
                }));
            }));
            Get<ItemsControl>("FolderList").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var f = ((FrameworkElement)e.OriginalSource).DataContext as RomFolder;
                if (f == null) return;
                data.Folders.Remove(f); // games already in the library stay; hiding them is a per-game choice
                Save();
                ShowFolders();
            }));

            win.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            win.Drop += (s, e) =>
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null) win.Dispatcher.BeginInvoke(new Action(() => Import(paths)));
            };
            win.Loaded += (s, e) =>
            {
                if (warning != null) Ask(L.T("Library reset"), warning, L.T("OK"), null);
                Detect();
                SyncSteam();
                if (data.Folders.Count > 0) RunScan(data.Folders.Select(f => f.Path).ToArray(), false);
                else
                {
                    CheckMissing();
                    if (data.AutoCovers) FetchCovers(null, false);
                }
                UpscaleCovers();
                if (data.AutoUpdate) LookForUpdate(true);
            };
            win.Closing += (s, e) =>
            {
                Keyboard.ClearFocus();
                Save();
            };

            SetUpControls();
            ShowFolders();
            nav["home"].IsChecked = true;
            RefreshAll();
            return win;
        }

        // unlike Click, these also fire when a screen reader flips the switch
        static void OnToggle(CheckBox box, Action act)
        {
            box.Checked += (s, e) => act();
            box.Unchecked += (s, e) => act();
        }

        void SetUpWindow()
        {
            toastTimer.Tick += (s, e) => SetStatus(null);
            win.SourceInitialized += (s, e) =>
            {
                HwndSource.FromHwnd(new WindowInteropHelper(win).Handle).AddHook(OnScreenChange);
                FillScreen();
            };
            win.Loaded += (s, e) => FillScreen(); // WPF centres the window in between
            win.LocationChanged += (s, e) => win.Dispatcher.BeginInvoke(new Action(FillScreen)); // moved to another screen with the Windows key
            win.StateChanged += (s, e) => FillScreen();
            Get<Grid>("Backdrop").SizeChanged += (s, e) =>
            {
                // the artwork block sits behind the right-hand cards and grows on wide screens
                Get<Grid>("HeroArt").Width = 500 + (e.NewSize.Width - 1300) * (e.NewSize.Width > 1300 ? 0.42 : 0.35);
                Get<LineIcon>("HeroShape").MaxHeight = Math.Max(120, e.NewSize.Height * 0.46);
                // and ends above the corner with the clock, which has no box to keep it readable on a picture
                double tall = Math.Max(200, e.NewSize.Height);
                var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                fade.GradientStops.Add(new GradientStop(Colors.Black, 1 - 150 / tall));
                fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x50, 0, 0, 0), 1 - 80 / tall));
                fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1 - 48 / tall));
                fade.Freeze();
                Get<Grid>("HeroArt").OpacityMask = fade;
                QueueSnapshot();
                SizeTitle();
                artTimer.Stop();
                if (view == "home") artTimer.Start(); // a sharper picture once the size settles
            };
            Get<FrameworkElement>("HomeView").SizeChanged += (s, e) => ShowShelf();
            artTimer.Tick += (s, e) => ShowHeroArt();
            Get<FrameworkElement>("HeroText").SizeChanged += (s, e) => { if (e.WidthChanged) SizeTitle(); };
            Get<FrameworkElement>("Shelf").SizeChanged += (s, e) => { if (e.HeightChanged) SizeTitle(); };
        }

        void SetUpMotion()
        {
            Motion.Enabled = data.Animations && SystemParameters.ClientAreaAnimation; // follows the Windows "animation effects" switch
            Motion.Attach(win);
            TranslateTransform shape = Get<TranslateTransform>("ShapeDrift"), image = Get<TranslateTransform>("ImageDrift");
            Motion.Scene += dt =>
            {
                if (!Glass.Live) return; // without the shader the panels show a still picture of the backdrop
                double t = Motion.Time;
                if (view != "home") return;
                double px = (Motion.Light.X / Math.Max(1, win.ActualWidth) - 0.5) * Motion.Glow, py = (Motion.Light.Y / Math.Max(1, win.ActualHeight) - 0.5) * Motion.Glow;
                shape.X = -26 * px;
                shape.Y = -18 * py + 7 * Math.Sin(t * 0.8);
                image.X = -18 * px;
                image.Y = -12 * py;
            };
            Get<Grid>("NavArea").LayoutUpdated += (s, e) => PlaceMarkers();
            // a smaller window must not push the current section out of sight
            Get<ScrollViewer>("NavScroll").SizeChanged += (s, e) => win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => nav[view].BringIntoView()));
            foreach (var p in Pills) Get<RadioButton>(p).Checked += (s, e) => PlaceMarkers();
        }

        // The list on the left is as large as the screen allows without having to scroll.
        void SizeMenu()
        {
            var room = Get<FrameworkElement>("Root");
            bool wide = room.ActualWidth >= 1400, tall = room.ActualHeight >= 1000;
            double row = wide && tall ? 46 : wide ? 38 : 36;
            Get<ColumnDefinition>("MenuWidth").Width = new GridLength(wide ? 290 : 240);
            win.Resources["NavText"] = wide ? 16.0 : 13.0;
            win.Resources["NavCount"] = wide ? 14.0 : 12.0;
            win.Resources["NavIcon"] = wide ? 23.0 : 19.0;
            win.Resources["NavTitle"] = wide ? 36.0 : 28.0;
            win.Resources["NavRow"] = row;
            Get<LiquidMarker>("NavMarker").Radius = row / 2;
        }

        FrameworkElement navAt, pillAt;
        Rect navRect, pillRect;

        void PlaceMarkers()
        {
            Place(Get<LiquidMarker>("NavMarker"), Get<Grid>("NavArea"), nav[view], ref navAt, ref navRect);
            var list = Get<ScrollViewer>("NavScroll");
            if (list.IsVisible && list.ActualHeight > 0)
            {
                var seen = new Rect(list.TranslatePoint(new Point(), Get<Grid>("NavArea")), list.RenderSize);
                bool hidden = list.IsAncestorOf(nav[view]) && (navRect.Top < seen.Top - 0.5 || navRect.Bottom > seen.Bottom + 0.5);
                Get<LiquidMarker>("NavMarker").Limit = hidden ? seen : (Rect?)null;
            }
            Place(Get<LiquidMarker>("PillMarker"), Get<Grid>("PillArea"),
                Pills.Select(p => Get<RadioButton>(p)).First(p => p.IsChecked == true), ref pillAt, ref pillRect);
        }

        // slides to a new choice, but simply follows when the same choice moved because of layout or scrolling
        static void Place(LiquidMarker marker, FrameworkElement area, FrameworkElement target, ref FrameworkElement at, ref Rect rect)
        {
            if (!area.IsVisible || target.ActualWidth == 0 || !area.IsAncestorOf(target)) return;
            var origin = (Vector)target.TranslatePoint(new Point(), area);
            // undo the press animation, which scales around the centre
            var scale = target.RenderTransform is TransformGroup ? target.RenderTransform.Value.M11 : 1;
            origin -= new Vector(target.ActualWidth, target.ActualHeight) * ((1 - scale) / 2);
            var r = new Rect(Math.Round(origin.X), Math.Round(origin.Y), target.ActualWidth, target.ActualHeight);
            if (target == at && r == rect) return;
            marker.MoveTo(r, at != null && target != at);
            at = target;
            rect = r;
        }

        void QueueSnapshot()
        {
            if (snapshotQueued) return;
            snapshotQueued = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                snapshotQueued = false;
                Glass.Snapshot(Get<Grid>("Backdrop"));
            }));
        }

        void AddNav(string panel, string key, string name, Icon icon = null)
        {
            var b = new RadioButton
            {
                Tag = name, DataContext = new NavEntry { Name = L.T(name), Icon = icon ?? Icon.Get(key) }, Style = (Style)win.FindResource("Nav")
            };
            AutomationProperties.SetName(b, L.T(name));
            AutomationProperties.SetAutomationId(b, "nav-" + key);
            b.Checked += (s, e) => { view = key; ShowView(); };
            Get<Panel>(panel).Children.Add(b);
            nav[key] = b;
        }

        void Go(string key)
        {
            if (view == key && nav[key].IsChecked == true) ShowView();
            else nav[key].IsChecked = true;
        }

        Game Selected { get { return tiles.SelectedItem as Game; } }

        ListBoxItem TileAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as ListBoxItem;
        }

        void Save()
        {
            if (replaced) return;
            try { Store.Save(data); }
            catch (Exception ex) { SetStatus(L.F("The library could not be saved: {0}", ex.Message)); }
        }

        void SetStatus(string text)
        {
            toastTimer.Stop();
            Text("Status", text ?? "");
            bool fresh = !Get<UIElement>("Toast").IsVisible;
            Show("Toast", !string.IsNullOrEmpty(text) && !asleep);
            if (fresh && !string.IsNullOrEmpty(text)) Motion.Enter(Get<FrameworkElement>("Toast"), 0, 30, true);
            if (!string.IsNullOrEmpty(text)) toastTimer.Start();
        }

        // ---------- views ----------

        static readonly string[] Pills = { "PillHere", "PillFav", "PillPlayed", "PillAll" }; // in the order on the screen
        // the home page is about playing now, so it leaves out what would have to be installed first
        IEnumerable<Game> Playable { get { return Visible.Where(g => !g.NotInstalled); } }
        IEnumerable<Game> Visible { get { return data.Games.Where(g => !g.Hidden && !g.System.Removed && (!g.IsSteam || (data.SteamGames && !g.Missing))); } }

        void LanguageChanged()
        {
            if (!updating) ShowUpdate(null, newer == null ? "Check for updates" : "Update now");
            SetStatus(null);
            foreach (var g in data.Games) g.Refresh();
            foreach (var e in emulators) e.Refresh();
            foreach (var n in nav.Values) AutomationProperties.SetName(n, L.T((string)n.Tag));
            foreach (var r in binds.Rows) r.Refresh();
            QueueHints();
            FillGuide();
            ShowPadKind();
            ShowStatus();
            if (installing.Count > 0) LookAtInstalls();
            ShowInstallBar();
            RefreshAll();
            ShowEmulatorSummary();
            accountError = null;
            ShowAccount();
            retroError = null;
            ShowRetro();
            backupNote = null;
            ShowBackup();
        }

        void RefreshAll()
        {
            foreach (var n in nav)
            {
                var entry = (NavEntry)n.Value.DataContext;
                int count = n.Key == "all" ? Visible.Count() : Visible.Count(g => g.SystemId == n.Key);
                n.Value.DataContext = new NavEntry
                {
                    Name = L.T((string)n.Value.Tag), Icon = entry.Icon,
                    CountText = n.Key == "home" || n.Key == "settings" || count == 0 ? "" : count.ToString()
                };
            }
            foreach (var s in GameSystem.All) nav[s.Id].Visibility = Shown(s) ? Visibility.Visible : Visibility.Collapsed;
            ShowSystems();
            ShowView();
        }

        void KeepCalm()
        {
            if (asleep) { var saver = Get<Saver>("Saver"); Get<LiquidBackdrop>("Liquid").KeepCalmBehind(saver.Words, saver.Mark); return; }
            bool home = view == "home";
            Get<LiquidBackdrop>("Liquid").KeepCalmBehind(Get<FrameworkElement>(home ? "HeroText" : "LibraryHead"), home ? Get<FrameworkElement>("ShelfHead") : flow.IsVisible ? flow.Words : Get<FrameworkElement>("Empty"));
        }

        void ShowView()
        {
            bool home = view == "home", settings = view == "settings", web = view == "web";
            Show("HomeView", home);
            Show("WebView", web && !browsing);
            Show("WebPage", WebShown);
            Show("WebHost", WebShown);
            Get<FrameworkElement>("Toast").Margin = new Thickness(256, 0, 0, WebShown ? 64 : 156);
            if (webFull && !web) this.web.LeaveFullscreen();
            Show("SettingsView", settings);
            Show("LibraryView", GameList);
            Show("HeroArt", home);
            KeepCalm();
            if (!settings) CloseGuide(false);
            QueueHints();
            if (home) ShowHome();
            else if (WebShown) ShowWebState();
            else if (web) ShowBrowser();
            else if (!settings) ShowGames();
            QueueSnapshot();
            if (view == shownView) return;
            if (home)
            {
                Motion.Enter(Get<FrameworkElement>("HeroArt"), 0, 0);
                Motion.Enter(Get<FrameworkElement>("Shelf"), 90, 40);
                Motion.Enter(Get<FrameworkElement>("SideCards"), 150, 40);
            }
            // moving between systems stays inside the same page, so only its content is refreshed
            else if (!WebShown) Motion.Enter(Get<FrameworkElement>(settings ? "SettingsView" : web ? "WebView" : "LibraryView"), 0, 26);
            shownView = view;
        }

        string shownView;
        Game shownHero;

        // The big title grows with the window and steps down for long names, so no word is cut and the page still fits.
        void SizeTitle()
        {
            var t = Get<TextBlock>("HeroTitle");
            double width = Get<FrameworkElement>("HeroText").ActualWidth, room = Get<FrameworkElement>("HomeView").ActualHeight - Get<FrameworkElement>("Shelf").ActualHeight - 225;
            if (width < 50) return;
            bool thai = t.Text.Any(c => c >= 0x0E00 && c < 0x0E80); // no spaces, and wraps by itself
            double size = Math.Max(56, Math.Min(104, win.ActualWidth * 0.056));
            for (; size > 34; size -= 2)
            {
                int fit = (int)(width / (size * 0.6)), lines = 1, at = 0; // every letter is 0.6 wide
                bool cut = false;
                if (thai) lines = 1 + t.Text.Length / fit;
                else foreach (var word in t.Text.Split(' '))
                {
                    if (word.Length > fit) cut = true;
                    if (at > 0 && at + 1 + word.Length > fit) { lines++; at = 0; }
                    at += word.Length + (at > 0 ? 1 : 0);
                }
                if (!cut && lines <= 3 && lines * size * 1.12 <= room) break;
            }
            t.FontSize = size;
            t.LineHeight = Math.Round(size * 1.12);
            t.MaxHeight = t.LineHeight * Math.Max(1, Math.Min(3, (int)(room / t.LineHeight)));
            Get<LiquidBackdrop>("Liquid").HeroHalf = Math.Min(width / 2, 230 * Math.Max(1, size / 46));
        }

        void ShowHome()
        {
            QueueHints();
            var recent = Playable.Where(g => g.LastPlayed != null).OrderByDescending(g => g.LastPlayed).ToList();
            if (!Playable.Contains(hero)) hero = recent.FirstOrDefault() ?? Playable.OrderByDescending(g => g.Favorite).ThenBy(g => g.Title).FirstOrDefault();

            if (hero != shownHero || view != shownView) Motion.Enter(Get<FrameworkElement>("HeroText"), 40, 28);
            if (hero != shownHero && view == shownView) Motion.Enter(Get<FrameworkElement>("HeroArt"), 0, 0);
            shownHero = hero;
            Show("HeroFav", hero != null);
            Show("HeroMore", hero != null);
            Show("HeroStats", hero != null);
            Show("Shelf", hero != null);
            var play = Get<Button>("HeroPlay");
            play.IsEnabled = running == null;
            if (hero == null)
            {
                Text("HeroKicker", L.T("Welcome"));
                Text("HeroTitle", L.T("Add your first games").ToUpperInvariant());
                SizeTitle();
                Text("HeroInfo", L.T(HowToAdd));
                play.Content = L.T("Choose a folder");
                Get<LineIcon>("HeroShape").Icon = GameSystem.Get("ps1").Icon;
            }
            else
            {
                bool played = hero.LastPlayed != null;
                Text("HeroKicker", L.T(running == hero ? "Now playing" : played ? "Continue playing" : "Ready to play"));
                Text("HeroTitle", hero.Title.ToUpperInvariant());
                SizeTitle();
                Text("HeroInfo", hero.System.Name + " · " + (hero.Missing ? L.T("File not found") : hero.PlayedText));
                play.Content = L.T(running == hero ? "Playing" : played ? "Continue" : "Play");
                SetStar(Get<Button>("HeroFav"), hero);
                Text("StatTime", played ? Format.Duration(hero.PlaySeconds) : L.F("{0} min", 0));
                int n = Visible.Count();
                Text("StatGames", n.ToString());
                Text("StatGamesText", L.T("in your collection"));
                Get<LineIcon>("HeroShape").Icon = Get<LineIcon>("HeroSystem").Icon = hero.System.Icon;
            }
            ShowTrophies();
            ShowHeroArt();

            var others = recent.Where(g => g != hero).Take(3).ToList();
            Get<ItemsControl>("RecentList").ItemsSource = others;
            Show("NoRecent", others.Count == 0);
            ShowShelf();
            ShowEmulatorSummary();
            QueueSnapshot();
        }

        string artShown, artAsked;
        readonly DispatcherTimer artTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };

        // Prepares the picture away from the interface, at the size it takes up right now.
        async void ShowHeroArt()
        {
            artTimer.Stop();
            var image = Get<Image>("HeroImage");
            var game = hero;
            if (game == null || !game.HasCover)
            {
                artShown = artAsked = null;
                image.Source = null;
                ShowHeroShape();
                return;
            }
            var area = Get<Grid>("HeroArt");
            double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX * 1.08; // it is drawn slightly larger so that it can drift
            int w = (int)(area.Width * dpi), h = (int)(Get<Grid>("Backdrop").ActualHeight * dpi);
            if (w < 10 || h < 10) return;
            string cover = game.ShownCover, wide = game.WidePath, key = cover + "|" + (wide != null && File.Exists(wide)) + "|" + w + "|" + h;
            if (key == artShown || key == artAsked) return;
            artAsked = key;
            ImageSource made = null;
            try { made = await Task.Run(() => Artwork.Make(cover, wide, w, h)); }
            catch (Exception) { } // unreadable cover: fall back to the system artwork
            if (artAsked != key) return; // something newer is on its way
            artShown = key;
            artAsked = null;
            image.Source = made;
            ShowHeroShape();
            QueueSnapshot();
        }

        void ShowHeroShape() { Get<LineIcon>("HeroShape").Visibility = Get<Image>("HeroImage").Source == null ? Visibility.Visible : Visibility.Collapsed; }

        List<Game> shelf;

        void ShowShelf()
        {
            var home = Get<FrameworkElement>("HomeView");
            if (home.ActualWidth < 400) return; // not laid out yet; its first size brings us back
            // The window height sets how big the cards are, then they share the row.
            const double caption = 54, gap = 12;
            double height = Math.Round(Math.Max(190, Math.Min(360, home.ActualHeight * 0.47 - 75))), row = home.ActualWidth - 306 - 24 + 12;
            int fit = (int)Math.Round(row / ((height - caption) / 1.5 + gap)); // upright covers
            fit = Math.Max(2, Math.Min(fit, (int)(row / 130)));
            var list = Get<ItemsControl>("ShelfList");
            var games = Playable.Where(g => g != hero)
                .OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed).ThenBy(g => g.Title).Take(fit).ToList();
            double each = Math.Floor(row / fit);
            list.Height = height;
            list.Width = each * games.Count;
            if (shelf == null || !shelf.SequenceEqual(games)) list.ItemsSource = shelf = games;
        }

        void ShowEmulatorSummary()
        {
            var needed = NeededEmulators();
            var missing = needed.Where(e => e.NotFound).Select(e => e.Name).ToList();
            int ready = needed.Count - missing.Count;
            Text("EmuHead", L.F("{0} of {1} ready", ready, needed.Count));
            Text("EmuText", missing.Count == 0 ? L.T("All systems can play") : L.F("Missing: {0}", string.Join(", ", missing)));
            Get<ColumnDefinition>("EmuDone").Width = new GridLength(ready, GridUnitType.Star);
            Get<ColumnDefinition>("EmuLeft").Width = new GridLength(missing.Count, GridUnitType.Star);
        }

        string shownQuery;

        static TilePanel FindPanel(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                var hit = c as TilePanel ?? FindPanel(c);
                if (hit != null) return hit;
            }
            return null;
        }

        void ShowGames()
        {
            if (!GameList) return;
            var system = GameSystem.Get(view);
            var scope = Visible.Where(g => system == null || g.SystemId == view).ToList();
            bool fav = Get<RadioButton>("PillFav").IsChecked == true, played = Get<RadioButton>("PillPlayed").IsChecked == true, here = Get<RadioButton>("PillHere").IsChecked == true;
            pillsTight = Get<FrameworkElement>("Root").ActualWidth < 1200;
            Func<string, Func<Game, bool>, string> pill = (name, which) => L.T(name) + (pillsTight ? "" : " · " + scope.Count(which)); // four of them fit a small window only without numbers
            Get<RadioButton>("PillHere").Content = pill("Installed", OnThisPc);
            Get<RadioButton>("PillAll").Content = L.T("All games");
            Get<RadioButton>("PillFav").Content = pill("Favorites", g => g.Favorite);
            Get<RadioButton>("PillPlayed").Content = pill("Played", g => g.LastPlayed != null);
            Get<Button>("Sort").Content = L.T(sortByRecent ? "Sort: last played" : "Sort: title");
            Show("AddGames", system == null || system.Id != "steam"); // those come from Steam itself
            Show("AddFolder", view != "pc"); // programs are only taken one by one
            Show("NewFolder", system == null && !pillsTight); // a small screen has it in the settings only
            Show("AddSteam", view == "steam" && !pillsTight && !scope.Any(g => g.NotInstalled)); // it is in the settings too, and the row is full
            Text("Heading", (system == null ? L.T("Collection") : system.Name).ToUpperInvariant());
            Text("HeadingInfo", system == null
                ? L.F("{0} across {1}", L.N(scope.Count, "game"), L.N(scope.Select(g => g.SystemId).Distinct().Count(), "system"))
                : L.F("{0} · runs on {1}", L.N(scope.Count, "game"), system.Id == "steam" ? "Steam" : system.Id == "pc" ? "Windows" : EmulatorOf(system).Name));

            var words = search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Func<Game, bool> named = g => words.All(w => g.Title.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0);
            var q = scope.Where(g => (!fav || g.Favorite) && (!played || g.LastPlayed != null) && (!here || OnThisPc(g))).Where(named);
            q = sortByRecent ? q.OrderByDescending(g => g.LastPlayed).ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
                             : q.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase);
            var list = q.ToList();
            TileSection[] sections = null;
            if (system == null)
            {
                // the Collection shows each system under its own heading, in the order of the sidebar
                var groups = GameSystem.All.Select(s => new { System = s, Games = list.Where(g => g.SystemId == s.Id).ToList() }).Where(g => g.Games.Count > 0).ToList();
                list = groups.SelectMany(g => g.Games).ToList();
                sections = groups.Select(g => new TileSection { Name = g.System.Name, Icon = g.System.Icon, Count = g.Games.Count, Info = L.N(g.Games.Count, "game") }).ToArray();
            }
            var keep = Selected;
            int was = tiles.SelectedIndex;
            listing = true;
            tiles.SetValue(TilePanel.SectionsProperty, sections);
            tiles.ItemsSource = list;
            var query = string.Join("|", view, search.Text, fav, played, here, sortByRecent);
            if (query != shownQuery)
            {
                shownQuery = query;
                var panel = FindPanel(tiles);
                if (panel != null) panel.SetVerticalOffset(0);
            }
            if (keep != null && list.Contains(keep)) tiles.SelectedItem = keep;
            else if (data.CoverFlow && list.Count > 0) tiles.SelectedIndex = keep != null && keep.SystemId == list[0].SystemId ? Math.Min(Math.Max(was, 0), list.Count - 1) : 0; // one is always in front
            listing = false;
            Get<Button>("Layout").Content = L.T(data.CoverFlow ? "View: covers" : "View: grid");
            Show("Tiles", !data.CoverFlow);
            Show("Flow", data.CoverFlow && list.Count > 0);
            Show("DetailWords", !data.CoverFlow); // written under the cover instead
            Get<FrameworkElement>("Detail").HorizontalAlignment = data.CoverFlow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            Get<FrameworkElement>("Detail").Margin = new Thickness(0, 8, data.CoverFlow ? 16 : 0, 0);
            KeepCalm();

            string title = null, text = null;
            if (list.Count == 0)
            {
                if (words.Length > 0) { title = L.F("No games match \"{0}\"", search.Text.Trim()); text = here && scope.Any(named) ? L.F("Found {0} that are not installed. Look under All games.", L.N(scope.Count(named), "game")) : L.T("Try fewer letters, or search the whole Collection."); }
                else if (fav) { title = L.T("No favorites here yet"); text = L.T("Select a game and press the star to keep it close."); }
                else if (here && scope.Count > 0) { title = L.T("Nothing installed here yet"); text = L.T("Choose a game under All games and press Install."); }
                else if (played) { title = L.T("Nothing played here yet"); text = L.T("Games you start will be listed here."); }
                else
                {
                    title = system == null ? L.T("Your collection is empty") : L.F("No {0} games yet", system.Name);
                    text = view == "steam" ? L.T("Install a game in Steam, or add the Steam folder that holds your games.")
                        : view == "pc" ? L.T("Press Add files and choose the .exe or a shortcut of a game. You can also drag it into this window.") : L.T(HowToAdd);
                }
            }
            Show("Empty", title != null);
            Text("EmptyTitle", title ?? "");
            Text("EmptyText", text ?? "");
            ShowDetail();
        }

        // a game that is being installed counts too, so that its progress is seen on the first tab
        static bool OnThisPc(Game g) { return !g.NotInstalled || g.Installing; }

        bool listing, pillsTight;

        void ShowDetail()
        {
            var g = Selected;
            QueueHints();
            ShowTrophies();
            if (data.CoverFlow) flow.Show(tiles.Items.Cast<Game>().ToList(), tiles.SelectedIndex);
            bool fresh = !Get<UIElement>("Detail").IsVisible;
            Show("Detail", g != null);
            if (fresh && g != null) Motion.Enter(Get<FrameworkElement>("Detail"), 0, 34, true);
            if (g == null) return;
            Text("DetailTitle", g.Title);
            Show("DetailBar", g.Installing);
            Get<InstallBar>("DetailBar").Percent = g.InstallPercent;
            Text("DetailInfo", g.System.Name + " · " + (g.Missing ? L.T("File not found") : g.PlayedText + (g.LastPlayed == null ? "" : " · " + L.F("{0} in total", Format.Duration(g.PlaySeconds)))));
            Get<TextBlock>("DetailInfo").ToolTip = g.Path;
            SetStar(Get<Button>("Fav"), g);
            var play = Get<Button>("Play");
            play.IsEnabled = running == null;
            play.Content = L.T(running == g ? "Playing" : g.Removing ? "Uninstalling" : g.Installing ? "Install status" : g.NotInstalled ? "Install" : "Play");
        }

        static void SetStar(Button b, Game g)
        {
            b.Content = new LineIcon { Kind = g.Favorite ? "starred" : "star", Width = 19, Height = 19 };
            b.ToolTip = L.T(g.Favorite ? "Remove from favorites" : "Add to favorites");
            AutomationProperties.SetName(b, (string)b.ToolTip);
        }

        void ShowFolders()
        {
            Get<ItemsControl>("FolderList").ItemsSource = data.Folders.ToList();
            Show("NoFolders", data.Folders.Count == 0);
        }

        // ---------- dialogs ----------

        // input is null for a plain question; otherwise it is edited in place. No cancel text means a single button.
        bool Ask(string title, string text, string ok, string cancel) { string none = null; return Ask(title, text, ok, cancel, ref none); }

        // for what should not happen by accident: Cancel has the focus, so Enter or the controller's select button means no
        bool AskCarefully(string title, string text, string ok, string cancel) { string none = null; return Ask(title, text, ok, cancel, ref none, true); }

        bool Ask(string title, string text, string ok, string cancel, ref string input, bool careful = false)
        {
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black, TextWrapping = TextWrapping.Wrap });
            if (text != null)
                panel.Children.Add(new TextBlock { Text = text, Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), LineHeight = 20 });
            TextBox box = null;
            if (input != null)
            {
                box = new TextBox { Text = input, FontSize = 15, Margin = new Thickness(0, 14, 0, 0) };
                AutomationProperties.SetName(box, title);
                panel.Children.Add(box);
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            var no = cancel == null ? null : new Button { Content = cancel, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            if (no != null) row.Children.Add(no);
            var yes = new Button { Content = ok, IsDefault = !careful, IsCancel = cancel == null, Style = (Style)win.FindResource("Primary") };
            row.Children.Add(yes);
            panel.Children.Add(row);
            var dlg = Dialog(title, panel, 480);
            yes.Click += (s, e) => dlg.DialogResult = true;
            dlg.Loaded += (s, e) => { if (box != null) { box.Focus(); box.SelectAll(); } else if (careful) { SendKey(Key.F24); no.Focus(); } else yes.Focus(); };
            bool result = dlg.ShowDialog() == true;
            if (result && box != null) input = box.Text.Trim();
            return result;
        }

        Window Dialog(string title, UIElement panel, double width)
        {
            var dlg = new Window
            {
                Title = title, Owner = win, Width = width, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Foreground = win.Foreground, FontFamily = win.FontFamily, FontSize = win.FontSize,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(1), Child = panel,
                    BorderBrush = (Brush)win.FindResource("Line"),
                    Background = (Brush)win.FindResource("Popup")
                }
            };
            dlg.Loaded += (s, e) => Motion.Enter((FrameworkElement)dlg.Content, 0, 18, true);
            dlg.MouseLeftButtonDown += (s, e) => dlg.DragMove();
            return dlg;
        }

        // ---------- game actions ----------

        void ToggleFavorite(Game g)
        {
            if (g == null) return;
            g.Favorite = !g.Favorite;
            g.Refresh();
            Save();
            RefreshAll();
        }

        void OpenMenu(Game g, Button anchor)
        {
            if (g == null) return;
            var menu = new ContextMenu();
            Action<string, Action> add = (text, act) =>
            {
                var m = new MenuItem { Header = L.T(text) };
                m.Click += (s, e) => act();
                menu.Items.Add(m);
            };
            if (!g.Removing) add(g.Installing ? "Install status" : g.NotInstalled ? "Install" : "Play", () => Launch(g));
            if (HasTrophies(g)) add("Achievements", () => ShowAchievements(g));
            if (HasTrophies(g) && !g.IsSteam) add("Choose the game on RetroAchievements", () => ChooseRetro(g));
            add(g.Favorite ? "Remove from favorites" : "Add to favorites", () => ToggleFavorite(g));
            menu.Items.Add(new Separator());
            if (g.IsPc) add("Game details", () => PcDetails(g));
            add("Rename", () => Rename(g));
            if (!g.IsSteam && !Covers.Has(g.SystemId)) { } // nowhere to look
            else if (!g.IsSteam) add("Find cover online", () => FetchCovers(g, true));
            else if (!Steam.OwnsCover(g.CoverPath)) add("Use the Steam cover", () => { g.CoverPath = null; g.NoAutoCover = false; SyncSteam(); });
            add("Choose cover image", () => ChooseCover(g));
            if (g.HasCover) add("Remove cover", () =>
            {
                g.CoverPath = null;
                g.NoAutoCover = true;
                g.Refresh();
                Save();
                ShowView();
            });
            var sys = new MenuItem { Header = L.T("Change system") };
            foreach (var s in GameSystem.All.Where(s => s.Id != "steam" && s.Id != "pc" && Shown(s)))
            {
                var target = s;
                var m = new MenuItem { Header = s.Name, IsChecked = s.Id == g.SystemId };
                m.Click += (o, e) => { g.SystemId = target.Id; g.Refresh(); Save(); RefreshAll(); };
                sys.Items.Add(m);
            }
            if (!g.IsSteam && !g.IsPc) menu.Items.Add(sys);
            if (g.IsSteam && !g.NotInstalled && !g.Removing) add("Uninstall", () => RemoveSteam(g));
            if (!g.NotInstalled && !g.IsLink) add("Show file in folder", () =>
            {
                if (g.IsSteam && Directory.Exists(g.Folder)) ShowInExplorer("\"" + g.Folder + "\"");
                else if (File.Exists(g.Path)) ShowInExplorer("/select,\"" + g.Path + "\"");
                else SetStatus(L.F("File not found: {0}", g.Path));
            });
            menu.Items.Add(new Separator());
            add("Remove from collection", () =>
            {
                g.Hidden = true;
                Save();
                RefreshAll();
                SetStatus(L.F(g.NotInstalled ? "{0} was removed from the collection. It is still in your Steam account." : g.IsSteam ? "{0} was removed from the collection. It is still installed in Steam." : "{0} was removed from the collection. The file is still on your PC.", g.Title));
            });
            if (anchor != null)
            {
                menu.PlacementTarget = anchor;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            }
            menu.IsOpen = true;
        }

        void Rename(Game g)
        {
            var name = g.Title;
            if (!Ask(L.T("Rename game"), null, L.T("Rename"), L.T("Cancel"), ref name) || name.Length == 0) return;
            g.Title = name;
            g.Refresh();
            Save();
            ShowView();
        }

        void ChooseCover(Game g)
        {
            var file = AskCover(win);
            if (file == null) return;
            try
            {
                g.CoverPath = KeepCover(file);
                g.Refresh();
                Save();
                ShowView();
                UpscaleCovers();
            }
            catch (Exception ex) { SetStatus(L.F("This image could not be used: {0}", ex.Message)); }
        }

        void Launch(Game g)
        {
            if (g == null || running != null) return;
            if (g.IsSteam && removing != null) { SetStatus(L.F("{0} is still being removed. Try again in a moment.", removing.Title)); return; }
            if (g.IsSteam && entering != null && !g.Installing) { SetStatus(L.F("Steam is still getting ready to install {0}. Try again in a moment.", entering.Title)); return; }
            if (g.IsSteam) { if (g.NotInstalled) InstallSteam(g); else LaunchSteam(g); return; }
            if (!g.IsLink && !File.Exists(g.Path))
            {
                Sounds.Play(Sfx.Warn);
                g.Missing = true;
                g.Refresh();
                ShowView();
                SetStatus(L.F("File not found: {0}. If you moved it, add its new folder.", g.Path));
                return;
            }
            if (g.IsPc) { LaunchPc(g); return; }
            var emu = EmulatorOf(g.System);
            if (emu.NotFound)
            {
                Sounds.Play(Sfx.Warn);
                if (g.System.Own)
                {
                    if (Ask(L.F("Choose an emulator for {0}", g.System.Name), L.T("Its emulator program has not been chosen, or is no longer there."), L.T("Choose"), L.T("Cancel"))) EditSystem(g.System);
                    return;
                }
                if (Ask(L.F("{0} is not installed", emu.Name), L.F("{0} games run on {1}. Install it or choose its program file in Settings.", g.System.Name, emu.Name), L.T("Open Settings"), L.T("Cancel")))
                {
                    Get<RadioButton>("SetEmulators").IsChecked = true;
                    Go("settings");
                }
                return;
            }

            var p = new Process { EnableRaisingEvents = true };
            try { p.StartInfo = emu.StartInfo(emu.BuildArgs(g.Path, data.Fullscreen)); }
            catch (Exception ex) // an archive that cannot be read
            {
                p.Dispose();
                SetStatus(L.F("{0} could not be opened: {1}", g.Title, ex.Message));
                return;
            }
            if (emu.Id == "melonds") MelonButtons.Prepare(emu.Setting.Path);
            var started = DateTime.Now;
            p.Exited += (s, e) => win.Dispatcher.BeginInvoke(new Action(() =>
            {
                var seconds = (DateTime.Now - started).TotalSeconds;
                int code = p.ExitCode;
                p.Dispose();
                CoverReturn(g);
                g.PlaySeconds += seconds;
                running = null;
                g.Refresh();
                Save();
                RefreshAll();
                // PCSX2 in batch mode exits with code 0 when the BIOS is missing, so the exit code alone is not enough.
                bool needsBios = emu.Id == "pcsx2" || emu.Id == "duckstation";
                SetStatus(seconds < 8
                    ? L.F(needsBios ? "{0} closed very quickly. If the game did not start, check that the BIOS is set up, then open {0} from Settings to see what is missing."
                                    : "{0} closed very quickly. If the game did not start, open {0} from Settings to see what is missing.", emu.Name) + (code != 0 ? L.F(" (code {0})", code) : "")
                    : null);
                Ended(g);
                ForgetTrophies(g); // there may be new ones
                ShowTrophies();
                BackupSoon(5);
            }));
            Sounds.Play(Sfx.Launch);
            running = g;
            Cover(g);
            try { p.Start(); watch.Follow(p.Id); }
            catch (Exception ex)
            {
                Uncover();
                running = null;
                p.Dispose();
                SetStatus(L.F("{0} could not be opened: {1}", emu.Name, ex.Message));
                return;
            }
            g.LastPlayed = started;
            hero = g;
            g.Refresh();
            Save();
            RefreshAll();
        }

        // Steam starts the game itself, so its own "running" mark tells when play begins and ends.
        async void LaunchSteam(Game g)
        {
            var id = g.Path.Substring(Steam.Scheme.Length);
            Cover(g);
            try { 
                // when Steam is not open yet, it starts in the tray instead of with its own window
                var steam = Process.GetProcessesByName("steam");
                foreach (var one in steam) one.Dispose();
                Process.Start(new ProcessStartInfo(Steam.Exe, (steam.Length == 0 ? "-silent " : "") + g.Path) { UseShellExecute = false }).Dispose();
            }
            catch (Exception ex) { Uncover(); SetStatus(L.F("{0} could not be opened: {1}", "Steam", ex.Message)); return; }
            Sounds.Play(Sfx.Launch);
            running = g;
            hero = g;
            SetStatus(L.F("Starting {0} through Steam...", g.Title));
            RefreshAll();
            var asked = DateTime.Now;
            while (!Steam.IsRunning(id))
            {
                if ((DateTime.Now - asked).TotalSeconds > 90)
                {
                    running = null;
                    bool seen = Covered;
                    Uncover();
                    RefreshAll();
                    if (seen) { win.Activate(); ShowPlayed(g); }
                    SetStatus(L.F("{0} has not started yet. Steam may be updating it or waiting for an answer in its own window.", g.Title));
                    return;
                }
                await Task.Delay(500);
            }
            var started = DateTime.Now;
            g.LastPlayed = started;
            g.Refresh();
            Save();
            RefreshAll();
            if (loading == null && !returned) behind = true; // otherwise once its window is there
            // some games hand over from a launcher to the real program, so wait for a steady "not running"
            var ended = started;
            for (int quiet = 0; quiet < 16; quiet++)
            {
                await Task.Delay(250);
                if (Steam.IsRunning(id))
                {
                    if (returned) StepAside(); // it may have been only the launcher that closed
                    quiet = -1;
                    ended = DateTime.Now;
                }
                else if (!returned && gameWindow != IntPtr.Zero && !Win32.IsWindow(gameWindow)) BackAtOnce(g);
            }
            CoverReturn(g);
            g.PlaySeconds += (ended - started).TotalSeconds;
            trophies.Remove(TrophyKey(g)); // there may be new ones
            running = null;
            g.Refresh();
            Save();
            RefreshAll();
            SetStatus(null);
            Ended(g);
        }

        // ---------- library ----------

        void ShowSteamFolders()
        {
            try { Get<ItemsControl>("SteamFolderList").ItemsSource = Steam.Libraries(); }
            catch (Exception) { } // Steam is just writing its list; the next look shows it
        }

        void AddSteamFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = L.T("Choose a Steam library folder, for example D:\\SteamLibrary"), ShowNewFolderButton = false })
                if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) AddSteamLibrary(d.SelectedPath);
        }

        void AddSteamLibrary(string chosen)
        {
            string path = null;
            try { path = Steam.LibraryOf(chosen); }
            catch (Exception) { } // a folder without access counts as "not a library"
            if (path == null)
            {
                Sounds.Play(Sfx.Warn);
                SetStatus(L.T("That is not a Steam library. Choose the folder that contains \"steamapps\"."));
                return;
            }
            bool known = Steam.Libraries().Any(l => l.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (!known)
            {
                data.SteamFolders.Add(path);
                Steam.Use(data.SteamFolders);
            }
            if (!Steam.Found)
            {
                // kept, so the games appear once Steam is there
                Save();
                ShowSteamFolders();
                SetStatus(L.T("Steam itself was not found on this PC. Its games need Steam to open."));
                return;
            }
            data.SteamGames = true;
            Get<CheckBox>("SteamGames").IsChecked = true;
            Save();
            ShowSteamFolders();
            SyncSteam(path, known);
        }

        void SyncSteam() { SyncSteam(null, false); }
        int steamTurn;

        // added: the library just chosen by hand, to report on; null for the quiet run
        async void SyncSteam(string added, bool known)
        {
            if (!data.SteamGames) return;
            int turn = ++steamTurn;
            List<Steam.Entry> found;
            try { found = await Task.Run(() => Steam.Installed()); }
            catch (Exception ex) { SetStatus(L.F("The Steam games could not be read: {0}", ex.Message)); return; }
            if (turn != steamTurn) return; // the folders changed meanwhile and a newer look is under way
            int before = Visible.Count(g => g.IsSteam);
            var old = data.Games.Where(g => g.IsSteam).ToDictionary(g => g.Path);
            var here = new HashSet<string>();
            foreach (var e in found)
            {
                var path = Steam.Scheme + e.Id;
                here.Add(path);
                Game g;
                if (!old.TryGetValue(path, out g)) data.Games.Add(g = new Game { Path = path, SystemId = "steam", Title = e.Name });
                g.Folder = e.Folder;
                if (e.LastPlayed != null && (g.LastPlayed == null || e.LastPlayed > g.LastPlayed)) g.LastPlayed = e.LastPlayed;
                g.PlaySeconds = Math.Max(g.PlaySeconds, e.Seconds);
                if (!g.NoAutoCover && (g.CoverPath == null || Steam.OwnsCover(g.CoverPath) || !File.Exists(g.CoverPath))) g.CoverPath = e.Cover;
                g.Refresh();
            }
            // an uninstalled game disappears from view but keeps its history for when it comes back
            foreach (var g in data.Games.Where(g => g.IsSteam)) g.NotInstalled = !here.Contains(g.Path);
            MarkSteam();
            Save();
            RefreshAll();
            FindInstalls();
            if (added != null)
            {
                int more = Visible.Count(g => g.IsSteam) - before;
                if (!known || more > 0) Sounds.Play(Sfx.Success);
                SetStatus(more > 0 ? L.F("{0} added.", L.N(more, "game")) : L.F(known ? "{0} is already in use. No new games found." : "{0} was added. No new games found.", added));
            }
            if (data.AutoCovers) FetchSteamArt();
            if (DateTime.UtcNow - accountAsked > TimeSpan.FromMinutes(10)) SyncAccount(null);
        }

        bool steamArt, steamArtAgain;

        // full-size covers for Steam games that still show the small one
        async void FetchSteamArt()
        {
            if (steamArt) { steamArtAgain = true; return; }
            if (!data.SteamGames) return;
            steamArt = true;
            try
            {
                var todo = Visible.Where(g => g.IsSteam && !g.NoAutoCover && (g.CoverPath == null || !g.NotInstalled && Steam.OwnsCover(g.CoverPath))).OrderBy(g => g.NotInstalled).ThenByDescending(g => g.LastPlayed).ToList();
                foreach (var g in todo)
                {
                    var id = g.Path.Substring(Steam.Scheme.Length);
                    bool wide = !g.NotInstalled; // only the home page needs it
                    if (!data.AutoCovers && g.NotInstalled) break; // switched off meanwhile
                    try { if (!await Task.Run(() => SteamArt.Wanted(id, wide) && SteamArt.Fetch(id, wide))) continue; }
                    catch (System.Net.WebException) { throw; }
                    catch (Exception) { continue; } // one odd picture does not stop the others
                    if (g.NoAutoCover || (g.CoverPath != null && !Steam.OwnsCover(g.CoverPath))) continue; // changed by the user meanwhile
                    if (File.Exists(SteamArt.CoverPath(id))) g.CoverPath = SteamArt.CoverPath(id);
                    g.Refresh();
                    if (g == hero && view == "home") ShowHeroArt();
                }
                Save();
            }
            catch (Exception) { } // offline: the small covers stay, and the next start tries again
            finally { steamArt = false; }
            if (steamArtAgain) { steamArtAgain = false; FetchSteamArt(); }
        }

        bool upscaling;
        readonly HashSet<string> upscaled = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // tried since the start

        // Enlarges small emulator covers one after another. It pauses while a game is running.
        async void UpscaleCovers()
        {
            if (upscaling || !Upscale.Found) return;
            upscaling = true;
            try
            {
                while (Upscale.Enabled)
                {
                    if (running != null) { await Task.Delay(3000); continue; }
                    var g = Visible.FirstOrDefault(x => !x.IsSteam && x.CoverPath != null && x.ShownCover == x.CoverPath && !upscaled.Contains(x.CoverPath));
                    if (g == null) break;
                    var cover = g.CoverPath;
                    upscaled.Add(cover);
                    bool made = false;
                    var same = data.Games.Where(x => x.CoverPath == cover).ToList();
                    foreach (var x in same) { x.Busy = true; x.Refresh(); }
                    try { made = await Task.Run(() => Upscale.Make(cover)); }
                    catch (Exception) { } // unreadable cover or no suitable graphics card: the original stays
                    foreach (var x in same) { x.Busy = false; x.Refresh(); }
                    if (!made) continue;
                    if (hero != null && hero.CoverPath == cover && view == "home") ShowHeroArt();
                }
            }
            finally { upscaling = false; }
        }

        // the system whose page is open: games that do not say where they belong are taken for its own
        GameSystem OpenSystem { get { return GameList ? GameSystem.Get(view) : null; } }

        // nothing can be dragged in while Explorer is closed
        string HowToAdd { get { return data.FullConsole ? "Choose a folder or game files with the buttons for adding. Each game is sorted by system automatically." : "Drop a folder or game files anywhere in this window. Each game is sorted by system automatically."; } }

        void AddFolder()
        {
            var system = OpenSystem;
            var folder = ChooseFiles(L.T("Choose the folder that holds your games"), null, null);
            if (folder != null) Import(folder, system);
        }

        void AddFiles()
        {
            var system = OpenSystem;
            var types = system != null ? Scanner.TypesOf(system).ToList()
                : ".gb .sgb .gbc .cgb .gba .agb .nds .dsi .srl .3ds .cci .cxi .3dsx .zcci .zcxi .z3dsx .nes .fds .unf .unif .n64 .z64 .v64 .zip .iso .bin .img .mdf .cue .chd .cso .pbp .m3u".Split(' ')
                    .Concat(GameSystem.All.Where(s => s.Own && Shown(s)).SelectMany(s => s.Extensions)).ToList();
            var files = ChooseFiles(L.T("Choose game files"), types, system != null ? system.Name : L.T("Game files"));
            if (files != null) Import(files, system);
        }

        void Import(string[] paths, GameSystem system = null)
        {
            var programs = paths.Where(PcGame.Takes).ToList();
            if (programs.Count > 0)
            {
                ImportPc(programs);
                paths = paths.Except(programs).ToArray();
                if (paths.Length == 0) return;
            }
            if (scanning) { SetStatus(L.T("A scan is still running. Try again when it finishes.")); return; }
            foreach (var p in paths.Where(Directory.Exists))
                if (!data.Folders.Any(f => f.Path.Equals(p, StringComparison.OrdinalIgnoreCase))) data.Folders.Add(new RomFolder { Path = p });
            ShowFolders();
            Save();
            RunScan(paths, true, system);
        }

        async void RunScan(string[] paths, bool report, GameSystem system = null)
        {
            if (scanning) return;
            scanning = true;
            if (report) SetStatus(L.T("Looking for games..."));
            try
            {
                var r = await Task.Run(() => Scanner.Scan(paths, system));
                var known = data.Games.ToDictionary(g => g.Path, StringComparer.OrdinalIgnoreCase);
                int added = 0;
                var elsewhere = new List<Game>(); // added from the page of a system, but clearly made for another one
                foreach (var g in r.Games)
                {
                    Game old;
                    if (!known.TryGetValue(g.Path, out old))
                    {
                        if (g.System == null || g.System.Removed) continue; // found again when the system is added back
                        data.Games.Add(g);
                        known[g.Path] = g;
                        added++;
                        if (system != null && g.SystemId != system.Id) elsewhere.Add(g);
                        continue;
                    }
                    // adding a removed game's own file again brings it back; a folder scan does not
                    if (old.Hidden && paths.Contains(old.Path, StringComparer.OrdinalIgnoreCase)) { old.Hidden = false; added++; }
                    if ((old.CoverPath == null && !old.NoAutoCover) || !File.Exists(old.CoverPath)) { old.CoverPath = g.CoverPath; old.Refresh(); }
                }
                Save();
                RefreshAll();
                CheckMissing();
                if (report && added > 0) Sounds.Play(Sfx.Success);
                if (report || added > 0 || r.Errors.Count > 0)
                {
                    var msg = added > 0 ? L.F("{0} added.", L.N(added, "game")) : L.T("No new games found.");
                    if (elsewhere.Count > 0) msg += L.F(" {0} went to {1}, the system they are made for.", L.N(elsewhere.Count, "game"), string.Join(", ", elsewhere.Select(g => g.System.Name).Distinct()));
                    if (r.Unknown > 0) msg += L.F(" Skipped {0} with no recognizable system. Put them in a folder named PS1, PS2 or PSP and scan again.", L.N(r.Unknown, "file"));
                    if (r.Errors.Count > 0) msg += L.F(" Could not read {0}: {1}", L.N(r.Errors.Count, "item"), r.Errors[0]);
                    SetStatus(msg);
                }
            }
            catch (Exception ex) { SetStatus(L.F("The scan failed: {0}", ex.Message)); }
            finally { scanning = false; }
            if (data.AutoCovers) FetchCovers(null, false);
            UpscaleCovers();
        }

        // only is null to look for every game without a cover; report is false for the quiet automatic run
        async void FetchCovers(Game only, bool report)
        {
            if (fetching)
            {
                if (report) { reportCovers = true; SetStatus(L.T("Covers are already being downloaded.")); }
                else fetchAgain = true;
                return;
            }
            var todo = only != null ? new List<Game> { only }
                : Visible.Where(g => !g.IsSteam && Covers.Has(g.SystemId) && !g.NoAutoCover && (g.CoverPath == null || !File.Exists(g.CoverPath))).ToList();
            if (todo.Count == 0)
            {
                if (report) SetStatus(L.T(Visible.Any() ? "Every game already has a cover." : "Add some games first, then covers can be found for them."));
                return;
            }
            fetching = true;
            reportCovers = report; // a request made during a quiet run turns its report on
            if (report) SetStatus(L.F("Looking for {0}...", L.N(todo.Count, "cover")));
            var before = todo.ToDictionary(g => g, g => g.CoverPath);
            try
            {
                var r = await Task.Run(() => Covers.Fetch(todo, (g, path) => win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (g.CoverPath != before[g] || (only == null && g.NoAutoCover)) return; // the user chose something else meanwhile
                    g.CoverPath = path;
                    g.NoAutoCover = false;
                    g.Refresh();
                    if (g == hero && view == "home") ShowHome();
                }))));
                Save();
                if (only != null)
                {
                    if (r.Found == 1) SetStatus(L.F("Cover found for {0}.", only.Title));
                    else if (r.NoMatch == 1) SetStatus(L.F("No cover matches \"{0}\". Rename the game to its full official title, or choose an image yourself.", only.Title));
                    else SetStatus(L.F("The cover could not be downloaded: {0}", r.Error));
                }
                else if (reportCovers || r.Found > 0)
                {
                    var msg = L.F("{0} added.", L.N(r.Found, "cover"));
                    if (r.NoMatch > 0) msg += L.F(" No match for {0}.", L.N(r.NoMatch, "game"));
                    if (r.Failed > 0) msg += L.F(" {0} failed: {1}", L.N(r.Failed, "download"), r.Error);
                    SetStatus(msg);
                }
            }
            catch (Exception ex) { if (reportCovers) SetStatus(L.F("Covers could not be downloaded: {0}", ex.Message)); }
            finally { fetching = false; }
            UpscaleCovers();
            if (fetchAgain)
            {
                fetchAgain = false;
                FetchCovers(null, false);
            }
        }

        async void CheckMissing()
        {
            var games = data.Games.Where(g => !g.IsSteam && !g.IsLink).ToList();
            var missing = await Task.Run(() => new HashSet<Game>(games.Where(g => !File.Exists(g.Path))));
            foreach (var g in games)
                if (g.Missing != missing.Contains(g)) { g.Missing = !g.Missing; g.Refresh(); }
            ShowDetail();
        }

        // ---------- emulators ----------

        async void Detect()
        {
            var todo = emulators.Where(e => e.NotFound).ToList();
            var button = Get<Button>("Detect");
            button.IsEnabled = false;
            var hits = await Task.Run(() => todo.Select(e => e.Locate()).ToList());
            for (int i = 0; i < todo.Count; i++)
                if (hits[i] != null && todo[i].NotFound) todo[i].Setting.Path = hits[i];
            EmulatorsChanged();
            button.IsEnabled = true;
        }

        void EmulatorsChanged()
        {
            foreach (var e in emulators) e.Refresh();
            Show("InstallAll", NeededEmulators().Any(e => e.NotFound && emulators.Contains(e)));
            ShowSystems();
            ShowEmulatorSummary();
            Save();
        }

        void OnEmulatorButton(object sender, RoutedEventArgs e)
        {
            var choice = e.OriginalSource as RadioButton;
            if (choice != null) { OnPreset((Emulator)choice.DataContext, (string)choice.Tag); return; }
            var b = e.OriginalSource as Button;
            var link = b == null ? null : b.DataContext as EmuLink;
            if (link != null)
            {
                if (link.IsFolder) OpenFolder(link.Target); else OpenPage(link.Target);
                return;
            }
            var emu = b == null ? null : b.DataContext as Emulator;
            if (emu == null) return;
            switch (b.Tag as string)
            {
                case "install":
                    Install(new List<Emulator> { emu });
                    break;
                case "open":
                    try { Process.Start(emu.StartInfo("")); }
                    catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", emu.Name, ex.Message)); }
                    break;
                case "original":
                    OnPreset(emu, "original");
                    break;
                case "site":
                    OpenPage(emu.Site);
                    break;
                case "browse":
                    var d = new Microsoft.Win32.OpenFileDialog { Title = L.F("Choose the program file for {0}", emu.Name), Filter = L.T("Programs") + "|*.exe" };
                    if (d.ShowDialog(win) != true) return;
                    emu.Setting.Path = d.FileName;
                    EmulatorsChanged();
                    break;
            }
        }

        void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path); // the emulator only makes it on its first start
                ShowInExplorer("\"" + path + "\"");
            }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", path, ex.Message)); }
        }

        // ---------- updates ----------

        Update.Release newer;
        bool updating;

        void SetUpUpdate()
        {
            Text("VersionText", Update.Current.ToString());
            Click("UpdatePage", () => OpenPage(Update.Page));
            Click("Update", () => { if (newer == null) LookForUpdate(false); else InstallUpdate(); });
            Click("UpdateNav", InstallUpdate);
            var look = Get<CheckBox>("AutoUpdate");
            look.IsChecked = data.AutoUpdate;
            OnToggle(look, () => { data.AutoUpdate = look.IsChecked == true; Save(); });
            Task.Run(() => Update.Clean());
        }

        void ShowUpdate(string text, string button)
        {
            Text("UpdateText", text ?? "");
            Show("UpdateText", text != null);
            var b = Get<Button>("Update");
            b.Content = L.T(button);
            b.IsEnabled = !updating;
            var nav = Get<Button>("UpdateNav");
            if (newer != null) nav.Content = L.F("Update to {0}", newer.Version);
            nav.IsEnabled = !updating;
            Show("UpdateNav", newer != null);
        }

        // quiet is the check when the app opens: it only speaks up when there is something new
        async void LookForUpdate(bool quiet)
        {
            if (updating) return;
            if (quiet)
            {
                try
                {
                    var found = await Task.Run(() => Update.Newer());
                    if (found == null || updating || newer != null) return;
                    newer = found;
                    ShowUpdate(NewText(), "Update now");
                }
                catch (Exception) { } // offline, or GitHub is busy: the button in the settings says why
                return;
            }
            updating = true;
            ShowUpdate(L.T("Looking for a new version..."), "Check for updates");
            string text;
            try
            {
                newer = await Task.Run(() => Update.Newer());
                text = newer == null ? L.T("You have the latest version.") : NewText();
            }
            catch (Exception ex) { text = L.F("The update could not be checked: {0}", ex.Message); }
            updating = false;
            ShowUpdate(text, newer == null ? "Check for updates" : "Update now");
        }

        string NewText()
        {
            return L.F("Version {0} is available ({1} MB). Updating closes the app and opens it again. Your library, games and emulators stay as they are.", newer.Version, Math.Max(1, newer.Size >> 20));
        }

        async void InstallUpdate()
        {
            if (updating || newer == null) return;
            if (running != null) { SetStatus(L.T("Close the game first, then update.")); return; }
            updating = true;
            ShowUpdate(L.F("Downloading... {0}%", 0), "Update now");
            try
            {
                var show = new Progress<int>(p =>
                {
                    if (!updating) return;
                    Text("UpdateText", L.F("Downloading... {0}%", p));
                    Get<Button>("UpdateNav").Content = L.F("Downloading... {0}%", p);
                });
                var file = await Task.Run(() => Update.Download(newer, p => ((IProgress<int>)show).Report(p)));
                if (running != null) throw new InvalidOperationException(L.T("Close the game first, then update."));
                Update.Start(file);
                win.Close();
            }
            catch (Exception ex)
            {
                updating = false;
                ShowUpdate(L.F("The update did not work: {0}", ex.Message), "Update now");
                SetStatus(L.F("The update did not work: {0}", ex.Message));
            }
        }

        void Install(List<Emulator> list)
        {
            if (list.Count == 0) return;
            if (!Ask(L.T("Install with winget?"), L.F("Windows will download and install:\n{0}\n\nA command window opens. If it asks about license terms, read and answer there.",
                string.Join("\n", list.Select(e => e.Name + "  (" + e.WingetId + ")"))), L.T("Install"), L.T("Cancel"))) return;
            var cmd = string.Join(" & ", list.Select(e => "winget install --id " + e.WingetId + " -e --source winget --location \"" + Path.Combine(Store.AppDir, "emulators", e.Name) + "\"")); // keeps everything in one place
            try
            {
                var p = new Process { EnableRaisingEvents = true, StartInfo = new ProcessStartInfo("cmd.exe", "/c " + cmd + " & pause") { UseShellExecute = true } };
                p.Exited += (s, e) => win.Dispatcher.BeginInvoke(new Action(() => { p.Dispose(); Detect(); }));
                p.Start();
            }
            catch (Exception ex) { SetStatus(L.F("The install could not start: {0}", ex.Message)); }
        }
    }
}
