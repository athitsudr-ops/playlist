using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EmuLauncher
{
    // One cover at a time in the middle of the window, on the backdrop of the app, with the name of the game below it. The next picture is read in the
    // background at the size it is shown; only that one and the one on the screen are kept, and none afterwards.
    public class Saver : Grid
    {
        const double Tall = 0.46, Widest = 0.7; // of the height of the window
        const double Rest = 8, Fade = 1.1;      // seconds a cover stays, and the time it takes to go or come

        public class Card { public string Cover, Title; }
        class Page { public BitmapSource Picture; public string Title; }

        readonly StackPanel stage = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Border face = new Border { CornerRadius = new CornerRadius(16), HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock name = new TextBlock { FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 30, 0, 0) };
        readonly TextBlock mark = new TextBlock { Text = "playlist.", FontWeight = FontWeights.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Rest) };
        public FrameworkElement Words { get { return name; } }
        public FrameworkElement Mark { get { return mark; } }
        List<Card> cards;
        Page ahead;
        int next, turn, pixels;
        double tall;

        public Saver()
        {
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            Cursor = Cursors.None;
            Background = Brushes.Transparent; // the backdrop shows through, the mouse does not
            name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            mark.SetResourceReference(TextBlock.ForegroundProperty, "Soft");
            stage.Children.Add(face);
            stage.Children.Add(name);
            Children.Add(stage);
            Children.Add(mark);
            timer.Tick += (s, e) => Turn();
        }

        static BitmapSource Read(string path, int height)
        {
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
            catch (Exception) { return null; } // unreadable: the next one takes its place
        }

        // Has the first cover ready before anything is shown. False when there is none, or Stop was called meanwhile.
        public async Task<bool> Prepare(List<Card> list, double height, double dpi)
        {
            Stop();
            int mine = turn;
            cards = list;
            next = 0;
            tall = Math.Floor(height * Tall);
            if (cards.Count == 0 || tall < 40) return false;
            pixels = (int)Math.Ceiling(tall * dpi);
            name.FontSize = Math.Max(20, Math.Round(height * 0.023)); // grows with the screen
            mark.FontSize = Math.Max(28, Math.Round(height * 0.036));
            name.MaxWidth = height * 1.1;
            mark.Margin = new Thickness(0, 0, 0, Math.Round(height * 0.06));
            var first = await Next(mine);
            if (mine != turn) return false;
            if (first == null) { Stop(); return false; }
            Put(first);
            return true;
        }

        public void Start()
        {
            if (cards == null || cards.Count < 2) return; // nothing to change to
            ReadAhead();
            timer.Start();
        }

        public void Stop()
        {
            turn++;
            timer.Stop();
            stage.BeginAnimation(OpacityProperty, null);
            face.Background = null;
            ahead = null;
            cards = null;
        }

        // the next cover that can be read; null after a whole round without one
        async Task<Page> Next(int mine)
        {
            for (int tried = 0; mine == turn && tried < cards.Count; tried++)
            {
                var card = cards[next++ % cards.Count];
                int size = pixels;
                var b = await Task.Run(() => Read(card.Cover, size));
                if (b != null) return new Page { Picture = b, Title = card.Title };
            }
            return null;
        }

        async void ReadAhead()
        {
            int mine = turn;
            var page = await Next(mine);
            if (mine == turn) ahead = page;
        }

        void Put(Page page)
        {
            double wide = tall * page.Picture.PixelWidth / page.Picture.PixelHeight, most = tall / Tall * Widest;
            face.Height = Math.Round(Math.Min(1, most / wide) * tall); // a wide cover becomes lower instead of being cut
            face.Width = Math.Round(Math.Min(wide, most));
            var brush = new ImageBrush(page.Picture) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            face.Background = brush;
            name.Text = page.Title;
        }

        void Turn()
        {
            if (ahead == null) return; // still being read: with the next beat
            var page = ahead;
            ahead = null;
            int mine = turn;
            if (!Motion.Running) { Put(page); ReadAhead(); return; }
            var away = new DoubleAnimation(0, TimeSpan.FromSeconds(Fade)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            away.Completed += (s, e) =>
            {
                if (mine != turn) return;
                Put(page);
                ReadAhead();
                stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(Fade)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            };
            stage.BeginAnimation(OpacityProperty, away);
        }
    }
    // When the covers come up by themselves, and what sends them away. The press that does so has no other effect.
    partial class App
    {
        [StructLayout(LayoutKind.Sequential)]
        struct LastInput { public int Size; public uint Time; }
        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LastInput info);

        static readonly int[] SaverTimes = { 0, 2, 5, 10, 20 };
        readonly DispatcherTimer idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        bool asleep, waking, dozing; // dozing: the covers are being read
        int usedAt = Environment.TickCount, sleptAt;
        System.Drawing.Point usedFrom;
        IInputElement focusBefore;
        ToolTip tip; // the one that opened last; it would stay on top of the covers
        Key wokenBy;

        bool Dreaming { get { return asleep || waking; } }

        void SetUpSaver()
        {
            foreach (var time in SaverTimes)
            {
                int minutes = time;
                var b = Get<RadioButton>("Saver" + minutes);
                b.IsChecked = data.SaverMinutes == minutes;
                b.Checked += (s, e) => { data.SaverMinutes = minutes; Save(); };
            }
            Click("SaverTry", () => FallAsleep(true));
            usedFrom = System.Windows.Forms.Cursor.Position;
            idleTimer.Tick += (s, e) =>
            {
                var at = System.Windows.Forms.Cursor.Position; // also moved by the touchpad of a controller
                if (at != usedFrom && !asleep) { usedFrom = at; Used(); }
                if (data.SaverMinutes > 0 && !Dreaming && Idle >= data.SaverMinutes * 60000L) FallAsleep(false);
            };
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, e) => tip = s as ToolTip));
            idleTimer.Start();
            win.Activated += (s, e) => Used(); // back from a game or another program
            win.Deactivated += (s, e) => Wake(false);
            win.PreviewMouseMove += (s, e) =>
            {
                if (!asleep || Environment.TickCount - sleptAt < 700) return;
                var at = System.Windows.Forms.Cursor.Position;
                int x = at.X - usedFrom.X, y = at.Y - usedFrom.Y;
                if (x * x + y * y > 64) Wake(true); // not for a nudge of the table
            };
        }

        void Used() { usedAt = Environment.TickCount; }

        // milliseconds since the last key, mouse movement or button of the controller
        long Idle
        {
            get
            {
                var last = new LastInput { Size = Marshal.SizeOf(typeof(LastInput)) };
                long idle = unchecked((uint)(Environment.TickCount - usedAt));
                return GetLastInputInfo(ref last) ? Math.Min(idle, unchecked((uint)Environment.TickCount - last.Time)) : idle;
            }
        }

        bool MaySleep
        {
            get
            {
                var focus = Keyboard.FocusedElement;
                return win.IsActive && win.IsEnabled && win.WindowState != WindowState.Minimized && running == null && loading == null && !WebShown && !keysOpen && capture == null && !dragging && !backingUp
                    && !(focus is MenuItem || focus is ContextMenu) && !Application.Current.Windows.OfType<Window>().Any(w => w != win && w.IsVisible);
            }
        }

        async void FallAsleep(bool asked)
        {
            if (dozing || Dreaming || !MaySleep) return;
            var random = new Random();
            // only games that are on this PC
            var games = Playable.Where(g => g.HasCover && !g.Missing).OrderBy(g => random.Next()).Select(g => new Saver.Card { Cover = g.ShownCover, Title = g.Title }).ToList();
            if (games.Count == 0) { if (asked) SetStatus(L.T("No game on this PC has a cover yet.")); return; }
            dozing = true;
            var saver = Get<Saver>("Saver");
            var root = Get<FrameworkElement>("Root");
            bool ready = false;
            try { ready = await saver.Prepare(games, root.ActualHeight, VisualTreeHelper.GetDpi(win).DpiScaleY); }
            finally { dozing = false; }
            if (!ready || !MaySleep || !asked && Idle < 5000) { saver.Stop(); return; }

            asleep = true;
            ShowPointer();
            sleptAt = Environment.TickCount;
            usedFrom = System.Windows.Forms.Cursor.Position;
            focusBefore = Keyboard.FocusedElement;
            wokenBy = Key.None;
            StopRepeat();
            if (tip != null) tip.IsOpen = false;
            tip = null;
            saver.BeginAnimation(UIElement.OpacityProperty, null);
            saver.Visibility = Visibility.Visible;
            saver.Focus();
            saver.Start();
            KeepCalm();
            Show("Toast", false);
            FadePage(0, 700);
            if (Motion.Running) saver.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1400)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } });
        }

        // Everything but the backdrop: the page, and the picture of the game on the home page. Out of sight its glass stands still.
        void FadePage(double to, int ms)
        {
            Motion.Still = false;
            var page = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Motion.Running ? ms : 0));
            page.Completed += (s, e) =>
            {
                if (asleep != (to == 0)) return; // turned round meanwhile
                Motion.Still = asleep;
                if (!asleep) foreach (var part in PageParts) part.BeginAnimation(UIElement.OpacityProperty, null); // back to what they are by themselves
            };
            PageParts[1].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to * PagePicture, page.Duration));
            PageParts[0].BeginAnimation(UIElement.OpacityProperty, page);
        }

        const double PagePicture = 0.82; // as in the window
        UIElement[] PageParts { get { return new[] { Get<UIElement>("Content"), Get<Grid>("HeroArt").Children[0] }; } }

        async void Wake(bool mouse)
        {
            if (!asleep) return;
            asleep = false;
            waking = true; // the covers still catch what belongs to the same press, such as the second half of a double click
            Used();
            KeepCalm();
            FadePage(1, 180);
            var saver = Get<Saver>("Saver");
            if (Motion.Running) saver.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
            else saver.Opacity = 0;
            await Task.Delay(mouse ? 500 : 200);
            while (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed) await Task.Delay(50);
            saver.Stop();
            var back = focusBefore as UIElement;
            focusBefore = null;
            if (win.IsActive && saver.IsKeyboardFocused)
            {
                if (device != Device.Mouse) SendKey(Key.F24); // so that the focus frame shows
                if (back == null || !back.IsVisible || !back.Focus()) nav[view].Focus();
            }
            saver.Visibility = Visibility.Collapsed;
            saver.BeginAnimation(UIElement.OpacityProperty, null);
            saver.Opacity = 1;
            waking = false;
            ShowPointer();
            usedFrom = System.Windows.Forms.Cursor.Position;
        }

        // True when the key only sent the covers away, or is still held from doing so
        bool KeyWakes(KeyEventArgs e, Key key)
        {
            if (asleep) { wokenBy = key; Wake(false); return true; }
            if (waking) return true;
            if (e.IsRepeat && key == wokenBy) return true;
            wokenBy = Key.None;
            return false;
        }
    }
}
