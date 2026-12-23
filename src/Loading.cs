using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace EmuLauncher
{
    // The chosen cover, grown to a loading screen. It lies over everything while the game opens behind it, and never takes
    // the keyboard away from what is opening until there is a button to press.
    public class Loading : Window
    {
        const double Fade = 400, FadeBack = 300; // ms

        public event Action Back, Reveal;
        public bool Waiting { get; private set; }  // the button to go back is there
        public bool Offering { get; private set; } // the button that shows the launcher behind is there
        public bool Covering { get; private set; } // false while it stands aside

        readonly IntPtr handle;
        readonly Border art;
        readonly TextBlock says;
        readonly Button back, reveal;
        readonly StackPanel buttons;
        readonly string opening;
        readonly Rectangle runner;
        readonly Grid track;
        bool done;

        // from: where the cover is on the screen now, in pixels; empty when it cannot be seen
        public Loading(Game g, Window over, Rect from, string text, bool grow)
        {
            Title = g.Title;
            opening = text;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true; // so that the whole window can fade
            Opacity = 0;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            FontFamily = AppFont.Main;
            FontSize = 14;
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Ink");

            handle = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x80); // never active, not in Alt+Tab
            var info = Win32.MonitorOf(new WindowInteropHelper(over).Handle);
            SetWindowPos(handle, new IntPtr(-1), info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top, 0x0010 | 0x0020);
            double dpi = VisualTreeHelper.GetDpi(over).DpiScaleX;
            double width = (info.Right - info.Left) / dpi, height = (info.Bottom - info.Top) / dpi;

            var cover = Picture(g, (int)(height * 0.56 * dpi));
            double ratio = cover == null ? 0.72 : (double)cover.PixelWidth / cover.PixelHeight;
            double h = height * 0.56, w = h * ratio;
            if (w > width * 0.5) { w = width * 0.5; h = w / ratio; }

            art = new Border { Width = Math.Round(w), Height = Math.Round(h), CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center };
            if (cover != null) art.Background = new ImageBrush(cover) { Stretch = Stretch.Fill };
            else
            {
                art.SetResourceReference(Border.BackgroundProperty, "ArtFill");
                var shape = new LineIcon { Icon = g.System.Icon, Line = 4, Width = w * 0.6, Height = w * 0.6 };
                shape.SetResourceReference(LineIcon.ForegroundProperty, "ArtShape");
                art.Child = shape;
            }
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);

            var title = new TextBlock { Text = g.Title, FontSize = 34, FontWeight = FontWeights.Black, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = width * 0.7, Margin = new Thickness(0, 28, 0, 6) };
            says = new TextBlock { Text = text, FontSize = 16, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 620 };
            says.SetResourceReference(TextBlock.ForegroundProperty, "Soft");
            AutomationProperties.SetLiveSetting(says, AutomationLiveSetting.Polite);

            track = new Grid { Width = 220, Height = 4, Margin = new Thickness(0, 18, 0, 0), ClipToBounds = true };
            var groove = new Rectangle { RadiusX = 2, RadiusY = 2 };
            groove.SetResourceReference(Shape.FillProperty, "Line");
            runner = new Rectangle { Width = 70, RadiusX = 2, RadiusY = 2, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform() };
            runner.SetResourceReference(Shape.FillProperty, "Ink");
            track.Children.Add(groove);
            track.Children.Add(runner);

            back = new Button { Content = L.T("Back"), FontSize = 16, Padding = new Thickness(34, 12, 34, 12), Margin = new Thickness(6, 0, 6, 0), Visibility = Visibility.Hidden };
            back.SetResourceReference(StyleProperty, "Primary");
            back.Click += (s, e) => GoBack();
            reveal = new Button { Content = L.T("Show the launcher"), FontSize = 16, Padding = new Thickness(34, 12, 34, 12), Margin = new Thickness(6, 0, 6, 0), Visibility = Visibility.Collapsed };
            reveal.Click += (s, e) => { if (Offering && !done && Reveal != null) Reveal(); };
            foreach (var b in new[] { reveal, back }) // the filled one is the one that a press on the controller means
            {
                var me = b;
                me.GotFocus += (s, e) =>
                {
                    (me == back ? reveal : back).ClearValue(StyleProperty);
                    me.SetResourceReference(StyleProperty, "Primary");
                };
            }
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(reveal);
            buttons.Children.Add(back);

            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var part in new FrameworkElement[] { art, title, says, track, buttons }) column.Children.Add(part);
            var root = new Grid();
            if (cover != null)
            {
                root.Children.Add(new Image { Source = Soften(cover, width / height), Stretch = Stretch.Fill });
                var veil = new Rectangle { Opacity = Theme.Light ? 0.62 : 0.58 };
                veil.SetResourceReference(Shape.FillProperty, "Bg");
                root.Children.Add(veil);
            }
            root.Children.Add(column);
            Content = root;

            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; GoBack(); } };
            Closing += (s, e) => { if (!done) { e.Cancel = true; GoBack(); } }; // Alt+F4
            Loaded += (s, e) =>
            {
                bool lively = Motion.Enabled && !Motion.Lite;
                if (Motion.Enabled) Run();
                else runner.Visibility = Visibility.Collapsed;
                if (grow && lively) Grow(from, info, dpi);
            };
            Covering = true;
            Show();
            if (grow) To(1, 260, null);
            else Veil(1); // a game has just closed: be there before the desktop is seen
        }

        void Run()
        {
            var run = new DoubleAnimation(-70, 220, TimeSpan.FromMilliseconds(1300)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(run, 30); // the power belongs to the game that is loading
            runner.RenderTransform.BeginAnimation(TranslateTransform.XProperty, run);
        }

        void Grow(Rect from, Win32.Monitor info, double dpi)
        {
            var at = art.TranslatePoint(new Point(), this);
            double scale = 0.86, x = 0, y = 0;
            if (!from.IsEmpty && from.Height > 0)
            {
                scale = Math.Max(0.1, from.Height / dpi / art.ActualHeight);
                x = (from.X + from.Width / 2 - info.Left) / dpi - at.X - art.ActualWidth / 2;
                y = (from.Y + from.Height / 2 - info.Top) / dpi - at.Y - art.ActualHeight / 2;
            }
            var size = new ScaleTransform();
            var place = new TranslateTransform();
            art.RenderTransformOrigin = new Point(0.5, 0.5);
            art.RenderTransform = new TransformGroup { Children = { size, place } };
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            var time = TimeSpan.FromMilliseconds(620);
            size.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, 1, time) { EasingFunction = ease });
            size.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, 1, time) { EasingFunction = ease });
            place.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, 0, time) { EasingFunction = ease });
            place.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, 0, time) { EasingFunction = ease });
        }

        // ---------- coming and going ----------

        void Veil(double to) { BeginAnimation(OpacityProperty, null); Opacity = to; }

        void To(double to, double ms, Action then)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } };
            if (then != null) a.Completed += (s, e) => then();
            BeginAnimation(OpacityProperty, a);
        }

        // out of the way of a window that needs an answer; the cover may come back
        public void Dodge()
        {
            if (!Covering) return;
            Covering = false;
            To(0, 220, () => { if (!Covering && !done) Hide(); });
        }

        public void Return()
        {
            if (Covering || done) return;
            Covering = true;
            Show();
            SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            To(1, 220, null);
        }

        // above whatever has opened since
        public void Stay()
        {
            if (Covering) SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        // for good
        public void Leave()
        {
            if (done) return;
            done = true;
            Covering = false;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20); // clicks already belong to what is behind
            To(0, FadeBack, Close);
        }

        // The game is there. The cover stays ready, unseen, so that it can be back at once when the game closes.
        public void Rest()
        {
            if (done) return;
            Covering = Waiting = Offering = false;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000020);
            To(0, Fade, () =>
            {
                if (Covering || done) return;
                Hide();
                runner.RenderTransform.BeginAnimation(TranslateTransform.XProperty, null);
                says.Visibility = track.Visibility = buttons.Visibility = Visibility.Hidden;
            });
        }

        // The game has closed: be there before the desktop is seen.
        public void Reappear()
        {
            Covering = true;
            says.Visibility = track.Visibility = buttons.Visibility = Visibility.Hidden;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) & ~0x20);
            Veil(1);
            Show();
            SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        // What closed was only the launcher; the game itself is still to come.
        public void Resume()
        {
            Reappear();
            says.Text = opening;
            reveal.Visibility = Visibility.Collapsed;
            back.Visibility = Visibility.Hidden;
            says.Visibility = track.Visibility = buttons.Visibility = Visibility.Visible;
            if (Motion.Enabled) Run();
        }

        public void Discard()
        {
            done = true;
            Close();
        }

        // It takes long: offer a way back, and now also take the keyboard so that it can be used.
        public void Wait()
        {
            if (Waiting) return;
            Waiting = true;
            back.Visibility = Visibility.Visible;
            if (Offering) return; // that text and the keyboard stay with the launcher
            says.Text = L.T("This is taking longer than usual. You can go back; what is opening stays open.");
            TakeKeys(back);
        }

        // The game has a launcher of its own. Most go on by themselves, so it stays behind the cover, but it can be asked for.
        public void Launching(bool offer)
        {
            if (Offering) return;
            if (!offer) { if (!Waiting) says.Text = L.T("Waiting for the game's own launcher..."); return; }
            Offering = true;
            says.Text = L.T("The game's own launcher is open. If it needs a sign-in or a click, show it.");
            reveal.Visibility = Visibility.Visible;
            if (!Waiting) back.Visibility = Visibility.Collapsed;
            TakeKeys(reveal);
        }

        // the launcher has gone, so there is nothing to show
        public void Launched()
        {
            if (Offering)
            {
                Offering = false;
                if (Waiting) back.Focus(); else back.Visibility = Visibility.Hidden;
                reveal.Visibility = Visibility.Collapsed;
            }
            if (!Waiting) says.Text = opening;
        }

        void TakeKeys(Button first)
        {
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) & ~0x08000000);
            Win32.ToFront(handle);
            Activate();
            first.Focus();
        }

        // from the controller
        public void Press()
        {
            if (Offering && !(Waiting && back.IsFocused)) { if (Reveal != null) Reveal(); }
            else GoBack();
        }

        public void Step(bool right)
        {
            if (Offering && Waiting) (right ? back : reveal).Focus();
        }
        public void GoBack()
        {
            if (Waiting && !done && Back != null) Back();
        }

        // ---------- pictures ----------

        static BitmapSource Picture(Game g, int height)
        {
            var path = g.ShownCover;
            if (path == null) return null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                b.DecodePixelHeight = height;
                b.UriSource = new Uri(path);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch (Exception) { return null; } // an unreadable cover: the shape of the system instead
        }

        // the cover out of focus, made once and small, so that nothing has to be blurred while a game loads
        static ImageSource Soften(BitmapSource cover, double shape)
        {
            const int w = 320, edge = 40;
            int h = (int)Math.Round(w / shape);
            var brush = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            var box = new Border { Width = w + 2 * edge, Height = h + 2 * edge, Background = brush, Effect = new BlurEffect { Radius = 28 } };
            box.Measure(new Size(box.Width, box.Height));
            box.Arrange(new Rect(0, 0, box.Width, box.Height));
            var all = new RenderTargetBitmap(w + 2 * edge, h + 2 * edge, 96, 96, PixelFormats.Pbgra32);
            all.Render(box);
            var middle = new CroppedBitmap(all, new Int32Rect(edge, edge, w, h));
            middle.Freeze();
            return middle;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    }

    // Looks for the window of the game that is opening, and for windows that wait for an answer: a sign-in, an update, an error.
    class GameWatch
    {
        const int Steady = 500, SteamSteady = 1000, Windowed = 2500, Little = 8000, Asking = 1500; // ms a window has to stay before it counts

        public IntPtr Found { get; private set; }
        public IntPtr Blocker { get; private set; }
        public IntPtr Launcher { get; private set; } // a window of Steam or of a program that stands between it and the game
        public int LauncherTime { get { return launchSince == 0 ? 0 : (Environment.TickCount | 1) - launchSince; } } // ms

        readonly bool full;
        readonly string folder;         // where a Steam game lives; null for an emulator
        readonly string steam;
        public readonly ProgramTrace Trace; // only for a PC game
        readonly int self = Process.GetCurrentProcess().Id;
        readonly HashSet<int> oldPrograms = new HashSet<int>();
        readonly HashSet<IntPtr> oldWindows = new HashSet<IntPtr>();
        readonly Dictionary<int, Kind> kinds = new Dictionary<int, Kind>();
        int program;
        int mainSince, fullSince, askSince, goneSince, launchSince, launchSeen;
        int owner;          // the program of the window that was found
        bool big, foundBig; // big enough to be the game; a little window may be a launcher too
        IntPtr asking, last;

        enum Kind { Old, Game, Steam, New }

        // Made before anything is started, so that it knows what was there already.
        public GameWatch(Game g, bool fullscreen)
        {
            full = fullscreen || g.IsSteam || g.IsPc;
            if (g.IsSteam)
            {
                folder = string.IsNullOrEmpty(g.Folder) ? "" : g.Folder.TrimEnd('\\') + "\\";
                steam = Steam.Root.TrimEnd('\\') + "\\";
            }
            foreach (var p in Process.GetProcesses()) { oldPrograms.Add(p.Id); p.Dispose(); }
            if (g.IsPc) { folder = ""; Trace = new ProgramTrace(g, oldPrograms); }
            Win32.EachWindow(h => { if (Win32.IsWindowVisible(h)) oldWindows.Add(h); });
        }

        public void Follow(int id) { program = id; }

        Kind KindOf(int id)
        {
            if (Trace != null) return Trace.IsGame(id) ? Kind.Game : oldPrograms.Contains(id) && !Trace.IsNear(id) ? Kind.Old : Kind.New; // changes as programs start others
            Kind k;
            if (kinds.TryGetValue(id, out k)) return k;
            return kinds[id] = Sort(id);
        }

        Kind Sort(int id)
        {
            if (folder == null)
            {
                if (id == program || Win32.ComesFrom(id, program)) return Kind.Game;
                return oldPrograms.Contains(id) ? Kind.Old : Kind.New;
            }
            var path = Win32.PathOf(id) ?? "";
            if (folder != "" && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return Kind.Game;
            if (path.StartsWith(steam, StringComparison.OrdinalIgnoreCase)) return Kind.Steam;
            return oldPrograms.Contains(id) ? Kind.Old : Kind.New;
        }

        public void Look()
        {
            IntPtr main = IntPtr.Zero, whole = IntPtr.Zero, ask = IntPtr.Zero, launcher = IntPtr.Zero;
            bool mainBig = false;
            if (Trace != null) Trace.Refresh();
            Win32.EachWindow(h =>
            {
                if (!Win32.IsWindowVisible(h) || Win32.IsIconic(h)) return;
                int id = Win32.ProgramOf(h);
                if (id == self) return;
                var kind = KindOf(id);
                if (kind == Kind.Old || Win32.Cloaked(h)) return;
                var r = Win32.RectOf(h);
                if (r.Width < 60 || r.Height < 40) return;
                int style = Win32.StyleOf(h);
                var m = Win32.MonitorOf(h);
                bool fills = r.X <= m.Left + 1 && r.Y <= m.Top + 1 && r.Right >= m.Right - 1 && r.Bottom >= m.Bottom - 1;
                bool caption = (style & 0xC00000) == 0xC00000, small = (style & 0x20000) != 0; // small: has a minimize button, which dialogs lack
                bool owned = Win32.OwnerOf(h) != IntPtr.Zero, dialog = owned || Win32.ClassOf(h) == "#32770";
                if (kind == Kind.Game && !dialog && (fills || small))
                {
                    bool large = fills || r.Height >= (m.Bottom - m.Top) * 0.7;
                    if (main == IntPtr.Zero || large && !mainBig) { main = h; mainBig = large; }
                    if (fills && whole == IntPtr.Zero && !Win32.IsHungAppWindow(h)) whole = h;
                    return;
                }
                if (kind == Kind.Game) { if (caption && ask == IntPtr.Zero) ask = h; return; } // without a caption it is a splash picture
                if (oldWindows.Contains(h)) return;
                if (kind == Kind.Steam)
                {
                    // Steam's own window and its list of friends come up by themselves when Steam was not running yet
                    var title = Win32.TitleOf(h);
                    if (title == "" || (title == "Steam" && r.Width >= 900) || r.Height > r.Width * 1.3) return;
                    if (launcher == IntPtr.Zero) launcher = h;
                    return;
                }
                // a Steam game may run from somewhere else, through the launcher of its maker
                if (folder != null && fills && !dialog && !caption && (Trace == null || !Trace.Named || Trace.Alive)) { if (main == IntPtr.Zero || !mainBig) { main = h; mainBig = true; } if (whole == IntPtr.Zero) whole = h; return; }
                if (folder != null) { if ((caption || small || r.Width >= 400 && r.Height >= 300) && launcher == IntPtr.Zero) launcher = h; return; }
                if ((caption || small) && ask == IntPtr.Zero) ask = h;
            });

            int now = Environment.TickCount | 1; // 0 stands for "not there"
            mainSince = main == IntPtr.Zero ? 0 : mainSince == 0 || mainBig != big ? now : mainSince;
            big = mainBig;
            fullSince = whole == IntPtr.Zero ? 0 : fullSince == 0 ? now : fullSince;
            last = main;
            Launcher = launcher;
            if (launcher != IntPtr.Zero) { launchSeen = now; if (launchSince == 0) launchSince = now; }
            else if (now - launchSeen > 3000) launchSince = 0; // it may go from one window to the next
            if (ask != asking) { asking = ask; askSince = now; }
            if (whole != IntPtr.Zero && now - fullSince >= (folder == null ? Steady : SteamSteady)) Take(whole, true);
            else if (main != IntPtr.Zero && now - mainSince >= (!full ? Steady : folder == null || big ? Windowed : Little)) Take(main, big);
            Blocker = main == IntPtr.Zero && ask != IntPtr.Zero && now - askSince >= Asking ? ask : IntPtr.Zero;
        }

        void Take(IntPtr h, bool large) 
        {
            Found = h;
            foundBig = large || Trace != null && Trace.Named;
            owner = Win32.ProgramOf(h);
            if (Trace != null) Trace.Follow(owner); // it may have been started by a program that was open already
        }

        // The little window that was taken for the game has gone, but its programs have not: it was a launcher.
        public bool HandedOver
        {
            get { return (Trace != null || !string.IsNullOrEmpty(folder)) && !foundBig && goneSince != 0 && (Environment.TickCount | 1) - goneSince >= 250 && Alive(); }
        }

        public bool Present { get { return last != IntPtr.Zero && big; } }

        // look for the next window, as at the start
        public void Again() { Found = IntPtr.Zero; mainSince = fullSince = goneSince = 0; }

        // Has the game closed its window? Asked all the time during play, so it only looks further once the window is gone:
        // a launcher hands over to the game, and some programs make a new window to change to fullscreen.
        public bool Closed(ref IntPtr window)
        {
            if (Win32.IsWindow(window) && Win32.IsWindowVisible(window)) { goneSince = 0; return false; }
            Look();
            if (last != IntPtr.Zero) { window = last; Take(last, big); goneSince = 0; return false; }
            int now = Environment.TickCount | 1;
            if (goneSince == 0) goneSince = now;
            if (asking != IntPtr.Zero || now - goneSince < 120) return false; // or it asks whether to save
            if (folder == null || !Alive()) return true;
            return foundBig && (now - goneSince > 500 || !Runs(owner)); // it is still ending, or its launcher tidies up
        }

        static bool Runs(int id)
        {
            try { using (var p = Process.GetProcessById(id)) return !p.HasExited; }
            catch (ArgumentException) { return false; }
            catch (Exception) { return true; } // it is there, but may not be asked
        }

        // is any program of the Steam game still there? Yes when its folder is not known: then Steam itself has to tell.
        bool Alive()
        {
            if (Trace != null) return Trace.Refresh();
            if (folder == "") return true;
            foreach (var p in Process.GetProcesses())
                using (p)
                    if ((Win32.PathOf(p.Id) ?? "").StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    // The few questions to Windows that the two above need.
    static class Win32
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Monitor { public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags; }
        [StructLayout(LayoutKind.Sequential)]
        struct Box { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Entry
        {
            public int Size, Usage, Id; public IntPtr Heap; public int Module, Threads, Parent, Priority, Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
        }
        delegate bool Each(IntPtr h, IntPtr l);

        public static void EachWindow(Action<IntPtr> act) { EnumWindows((h, l) => { act(h); return true; }, IntPtr.Zero); }

        public static Monitor MonitorOf(IntPtr h)
        {
            var info = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) };
            GetMonitorInfo(MonitorFromWindow(h, 2), ref info);
            return info;
        }

        public static Rect RectOf(IntPtr h)
        {
            Box b;
            return GetWindowRect(h, out b) ? new Rect(b.Left, b.Top, Math.Max(0, b.Right - b.Left), Math.Max(0, b.Bottom - b.Top)) : new Rect();
        }

        public static int ProgramOf(IntPtr h) { int id; GetWindowThreadProcessId(h, out id); return id; }
        public static int StyleOf(IntPtr h) { return GetWindowLong(h, -16); }
        public static IntPtr OwnerOf(IntPtr h) { return GetWindow(h, 4); }
        public static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }
        public static string ClassOf(IntPtr h) { var s = new StringBuilder(128); GetClassName(h, s, s.Capacity); return s.ToString(); }
        public static string TitleOf(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, s.Capacity); return s.ToString(); }

        public static string PathOf(int id)
        {
            var p = OpenProcess(0x1000, false, id); // enough for programs of an administrator too
            if (p == IntPtr.Zero) return null;
            try
            {
                var s = new StringBuilder(1024);
                int n = s.Capacity;
                return QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : null;
            }
            finally { CloseHandle(p); }
        }

        public struct Program { public int Id, Parent; public string Name; }

        // everything that runs right now
        public static List<Program> Programs()
        {
            var found = new List<Program>();
            var list = CreateToolhelp32Snapshot(2, 0);
            if (list == new IntPtr(-1)) return found;
            try
            {
                var e = new Entry { Size = Marshal.SizeOf(typeof(Entry)) };
                for (bool ok = Process32First(list, ref e); ok; ok = Process32Next(list, ref e)) found.Add(new Program { Id = e.Id, Parent = e.Parent, Name = e.File });
            }
            finally { CloseHandle(list); }
            return found;
        }

        // started by that program, directly or through others
        public static bool ComesFrom(int id, int root)
        {
            if (root == 0) return false;
            var parents = new Dictionary<int, int>();
            var list = CreateToolhelp32Snapshot(2, 0);
            if (list == new IntPtr(-1)) return false;
            try
            {
                var e = new Entry { Size = Marshal.SizeOf(typeof(Entry)) };
                for (bool ok = Process32First(list, ref e); ok; ok = Process32Next(list, ref e)) parents[e.Id] = e.Parent;
            }
            finally { CloseHandle(list); }
            for (int n = 0; n < 8 && parents.TryGetValue(id, out id); n++) if (id == root) return true;
            return false;
        }

        // Windows lets only the program in front pass the front on, or the one that made the last input: so make one, a mouse
        // movement of nothing at all. Sharing the input of the program in front works too, but would wait for it if it hangs,
        // as games do while they close.
        public static void ToFront(IntPtr h)
        {
            if (GetForegroundWindow() == h) return;
            SendInput(1, new[] { new Input() }, Marshal.SizeOf(typeof(Input)));
            SetForegroundWindow(h);
            var front = GetForegroundWindow();
            IntPtr answer;
            if (front == h || front == IntPtr.Zero || SendMessageTimeout(front, 0, IntPtr.Zero, IntPtr.Zero, 2, 30, out answer) == IntPtr.Zero) return;
            int none, other = GetWindowThreadProcessId(front, out none), own = GetCurrentThreadId();
            bool joined = other != 0 && other != own && AttachThreadInput(own, other, true);
            try { SetForegroundWindow(h); }
            finally { if (joined) AttachThreadInput(own, other, false); }
        }
        // above every normal window, even where Windows refuses to give it the keyboard
        public static void Lift(IntPtr h)
        {
            SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        // Did the person click, or switch windows by keyboard, since this was last asked?
        public static bool Switched()
        {
            bool any = false;
            foreach (int key in new[] { 0x01, 0x02, 0x04, 0x09, 0x5B, 0x5C }) any |= GetAsyncKeyState(key) != 0; // mouse buttons, Tab, Windows keys
            return any;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Input { public int Type, Pad, X, Y, Data, Flags, Time, Pad2; public IntPtr Extra; } // as a mouse input, 64-bit
        [DllImport("user32.dll")] static extern int SendInput(int count, Input[] list, int size);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int message, IntPtr w, IntPtr l, int flags, int ms, out IntPtr answer);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

        [DllImport("user32.dll")] static extern bool EnumWindows(Each act, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(int from, int to, bool on);
        [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int which);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box box);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr monitor, ref Monitor info);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int size);
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int id);
        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr list, ref Entry e);
        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr list, ref Entry e);
    }

    // How the app uses them: from the press on Play until the game is there, and again when it has closed.
    public partial class App
    {
        const int Patience = 30000; // ms until the button appears
        const int LauncherOffer = 10000; // ms until the launcher of a game can be shown

        Loading loading, resting; // resting: the cover of the game that is being played
        bool playing, returned;   // returned: the page is already back, though the program may still be closing
        bool behind;              // the page lies open behind the game
        GameWatch watch, after;   // after: looks whether a game that seemed closed only changed its window
        IntPtr gameWindow;
        int coveredAt, holding, clearSince;
        bool revealed; // the launcher was asked for
        readonly DispatcherTimer looker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };

        bool Covered { get { return loading != null && loading.Covering; } }

        void SetUpLoading()
        {
            looker.Tick += (s, e) => LookForGame();
            win.Closed += (s, e) => // a hidden window would keep the app alive
            {
                looker.Stop();
                if (loading != null) loading.Discard();
                if (resting != null) resting.Discard();
            };
        }

        void Cover(Game g)
        {
            StopRepeat();
            gameWindow = IntPtr.Zero;
            playing = returned = behind = false;
            after = null;
            holding++;
            looker.Interval = TimeSpan.FromMilliseconds(150);
            watch = new GameWatch(g, data.Fullscreen);
            loading = new Loading(g, win, CoverOnScreen(g), g.IsSteam ? L.T("Opening through Steam...") : L.T("Opening the game..."), true);
            loading.Back += BackFromCover;
            loading.Reveal += () => { revealed = true; LookForGame(); };
            revealed = false;
            clearSince = 0;
            coveredAt = Environment.TickCount;
            looker.Start();
        }

        void LookForGame()
        {
            if (watch != null && playing)
            {
                if (watch.Closed(ref gameWindow)) { BackAtOnce(running); return; }
                if (!watch.HandedOver) return;
                watch.Again();
                gameWindow = IntPtr.Zero;
                playing = revealed = false;
                loading = resting;
                resting = null;
                loading.Resume();
                coveredAt = Environment.TickCount;
                looker.Interval = TimeSpan.FromMilliseconds(150);
                return;
            }
            if (watch == null || loading == null) { looker.Stop(); return; }
            watch.Look();
            if (watch.Found != IntPtr.Zero)
            {
                gameWindow = watch.Found;
                if (Win32.ProgramOf(Win32.GetForegroundWindow()) != Win32.ProgramOf(gameWindow)) Win32.ToFront(gameWindow);
                behind = true;
                resting = loading;
                loading = null;
                resting.Rest();
                playing = true;
                looker.Interval = TimeSpan.FromMilliseconds(50);
                if (!Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) LeavePad();
                return;
            }
            var front = watch.Blocker;
            if (front == IntPtr.Zero && revealed) front = watch.Launcher;
            if (front != IntPtr.Zero)
            {
                clearSince = 0;
                if (!loading.Covering) return;
                loading.Dodge();
                Win32.ToFront(front); // it may lie behind this window as well
                return;
            }
            if (!loading.Covering)
            {
                int now = Environment.TickCount | 1;
                if (clearSince == 0) clearSince = now;
                if (now - clearSince < 300) return; // a launcher may go from one window to the next
                revealed = false;
                coveredAt = Environment.TickCount;
                loading.Return();
            }
            loading.Stay();
            if (watch.LauncherTime == 0) loading.Launched();
            else if (watch.Launcher != IntPtr.Zero && watch.LauncherTime > 1000 && !loading.Offering)
            {
                loading.Launching(watch.LauncherTime > LauncherOffer);
                if (loading.Offering) Pad.Listen(true);
            }
            if (!loading.Waiting && Environment.TickCount - coveredAt > Patience)
            {
                loading.Wait();
                Pad.Listen(true); // also when Windows kept the keyboard where it was
            }
        }

        // Another window is in front. The controller belongs to it, apart from two cases: a cover that waits for an answer, and the
        // touchpad as the stylus of a DS game.
        void LeavePad()
        {
            if (loading != null && loading.Waiting) { Pad.Listen(true); return; }
            var emu = running == null || running.System == null ? null : EmulatorOf(running.System); // PC and Steam games have none
            bool ds = Touchpad.On && playing && gameWindow != IntPtr.Zero && emu != null && emu.Id == "melonds";
            int program = ds ? Win32.ProgramOf(gameWindow) : 0;
            Pad.Listen(program != 0, program);
        }

        // takes the cover away for good
        void Uncover()
        {
            looker.Stop();
            watch = null;
            if (loading == null) return;
            var l = loading;
            loading = null;
            l.Leave();
            if (!Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) LeavePad();
        }

        void BackFromCover()
        {
            Sounds.Play(Sfx.Back);
            var g = running;
            behind = false;
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Activate();
            Uncover();
            if (g != null) SetStatus(L.F("{0} is still opening in its own window. Close it there if you want to play something else.", g.Title));
            ShowPlayed(g);
        }

        // the controller works on the cover even while another program has the keyboard
        void PadOnCover(PadButton b)
        {
            var slot = binds.Find(Device.Pad, b.ToString());
            if (slot == null) return;
            var id = slot.Row.Id;
            if (id == "confirm") { Pad.Shake(true); loading.Press(); }
            else if (id == "back" || id == "home") loading.GoBack();
            else if (id == "left" || id == "right") loading.Step(id == "right");
        }

        // The game has closed: its cover is there at once, and the page comes back behind it.
        void CoverReturn(Game g)
        {
            looker.Stop();
            watch = null;
            playing = false;
            if (!Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) LeavePad();
            var ready = resting;
            resting = null;
            if (Win32.GetForegroundWindow() == new WindowInteropHelper(win).Handle) behind = false; // the page is what came up behind the game
            if (loading != null || !behind) { if (ready != null) ready.Discard(); return; }
            if (ready != null) ready.Reappear();
            loading = ready ?? new Loading(g, win, Rect.Empty, "", false);
        }

        // The window of the game is gone. The page does not wait for the program behind it, which may still be saving.
        void BackAtOnce(Game g)
        {
            var was = watch;
            CoverReturn(g);
            returned = true;
            ComeBack(g);
            if (g == null || !g.IsSteam && !g.IsPc || was == null) return;
            was.Again();
            after = was;
        }

        // It had not closed: there is a window again, so the page goes back behind it.
        void StepAside()
        {
            if (after == null) return;
            after.Look();
            if (after.Found == IntPtr.Zero || !after.Present) return;
            watch = after;
            after = null;
            gameWindow = watch.Found;
            returned = false;
            playing = behind = true;
            holding++;
            Win32.ToFront(gameWindow);
            looker.Interval = TimeSpan.FromMilliseconds(50);
            looker.Start();
        }

        // the program itself has ended as well
        void Ended(Game g)
        {
            after = null;
            if (!returned || behind) ComeBack(g);
            else if (win.IsActive && device != Device.Mouse && !HasFocus(Keyboard.FocusedElement as DependencyObject)) FocusSoon();
        }

        async void ComeBack(Game g)
        {
            bool away = win.WindowState == WindowState.Minimized; // by hand
            if (away) { Unfolding(false); win.WindowState = WindowState.Normal; }
            LiquidBackdrop.PlayedOver();
            HoldFront();
            win.Activate();
            ShowPlayed(g);
            var mine = loading;
            if (away || behind) await Task.Delay(40); // a few frames, so that the page is painted behind the cover
            behind = false;
            if (away) Unfolding(true);
            if (loading == mine) Uncover();
        }

        // A closing game passes the front to whatever was open before it, and Steam may bring up its own window as well,
        // some of it only when the program has ended. So this window takes the front back until all that is over,
        // or until the person goes somewhere else.
        async void HoldFront()
        {
            int turn = ++holding, calm = Environment.TickCount, own = Process.GetCurrentProcess().Id;
            var h = new WindowInteropHelper(win).Handle;
            Win32.Switched(); // forget the click that closed the game
            Win32.Lift(h);
            Win32.ToFront(h);
            for (int n = 0; n < 200 && Environment.TickCount - calm < 2000; n++)
            {
                await Task.Delay(50);
                if (turn != holding || win.WindowState == WindowState.Minimized || Win32.Switched()) return;
                if (running != null) calm = Environment.TickCount;
                int id = Win32.ProgramOf(Win32.GetForegroundWindow());
                if (id == own || after != null && after.Present) continue;
                Win32.Lift(h);
                Win32.ToFront(h);
            }
        }

        // Windows' own animation for minimizing and restoring; behind the cover it would only take time
        void Unfolding(bool on)
        {
            int off = on ? 0 : 1;
            DwmSetWindowAttribute(new WindowInteropHelper(win).Handle, 3, ref off, 4);
        }
        // the game that was played is the one in front again
        void ShowPlayed(Game g)
        {
            if (g == null) return;
            if (GameList && tiles.Items.Contains(g)) tiles.SelectedItem = g;
            if (device != Device.Mouse) FocusSoon();
        }

        // where the cover of this game is on the screen, in pixels
        Rect CoverOnScreen(Game g)
        {
            FrameworkElement on = null;
            var r = Rect.Empty;
            if (view == "home") { on = Get<FrameworkElement>("HeroArt"); r = new Rect(on.RenderSize); }
            else if (flow.IsVisible) { on = flow; r = flow.FrontRect(g); }
            else if (tiles.IsVisible)
            {
                on = tiles.ItemContainerGenerator.ContainerFromItem(g) as ListBoxItem;
                if (on != null) r = new Rect(10, 10, Math.Max(1, on.ActualWidth - 20), Math.Max(1, on.ActualHeight - 76)); // the words are below
            }
            if (on == null || !on.IsVisible || r.IsEmpty || r.Width < 1) return Rect.Empty;
            return new Rect(on.PointToScreen(r.TopLeft), on.PointToScreen(r.BottomRight));
        }
    }
}
