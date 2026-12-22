using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace EmuLauncher
{
    // Fullscreen, keyboard / mouse / controller actions, the screen that rebinds them, and interface sounds.
    public partial class App
    {
        Binds binds;
        bool sending;

        void SetUpControls()
        {
            if (data.Bindings == null) data.Bindings = new System.Collections.Generic.Dictionary<string, string>();
            binds = new Binds(data.Bindings);
            Get<ItemsControl>("BindList").ItemsSource = binds.Rows;
            Get<ItemsControl>("BindList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnBindButton));
            Click("ResetBinds", () =>
            {
                if (!Ask(L.T("Reset all controls?"), L.T("Every keyboard, mouse and controller setting on this page goes back to its default."), L.T("Reset"), L.T("Cancel"))) return;
                EndCapture();
                binds.ResetAll();
                Save();
                SetStatus(L.T("All controls are back to their defaults."));
            });
            captureTimer.Tick += (s, e) => EndCapture();

            win.PreviewKeyDown += OnKey;
            win.PreviewMouseDown += OnMouseButton;
            repeat.Tick += (s, e) => { repeat.Interval = TimeSpan.FromMilliseconds(95); if (held != null) Do(held, Device.Pad); };
            Pad.Changed += OnPad;
            Pad.KindChanged += () => { ShowPadKind(); foreach (var r in binds.Rows) r.Refresh(); };
            Pad.Start(win.Dispatcher);
            Application.Current.Activated += (s, e) => { Pad.Listen(true); Sounds.Active(true); };
            Application.Current.Deactivated += (s, e) => { Pad.Listen(false); Sounds.Active(false); StopRepeat(); EndCapture(); };
            ShowPadKind();

            Click("Full", ToggleFull);
            win.StateChanged += (s, e) => { if (full && win.WindowState == WindowState.Maximized) LeaveFull(false); };

            foreach (var tab in new[] { "General", "Controls", "Systems", "Emulators" })
            {
                var name = tab;
                Get<RadioButton>("Set" + name).Checked += (s, e) =>
                {
                    EndCapture();
                    foreach (var t in new[] { "General", "Controls", "Systems", "Emulators" }) Show("Pane" + t, t == name);
                    Get<ScrollViewer>("SettingsView").ScrollToTop();
                };
            }
            SetUpSounds();
            win.PreviewMouseWheel += OnWheel;
        }

        void ShowPadKind()
        {
            Text("PadKind", Pad.Kind == null ? L.T("No controller detected yet. Connect one and press any button.") : L.F("Controller: {0}", Pad.Kind));
        }

        // ---------- sounds ----------

        void SetUpSounds()
        {
            Sounds.Enabled = data.Sounds;
            win.PreviewMouseMove += (s, e) => Sounds.Touch();
            win.PreviewKeyDown += (s, e) => Sounds.Touch();
            Sounds.Volume = data.Volume;
            var on = Get<CheckBox>("SoundOn");
            var level = Get<Slider>("Volume");
            on.IsChecked = data.Sounds;
            level.Value = data.Volume;
            level.IsEnabled = data.Sounds;
            Text("VolumeText", data.Volume + "%");
            // the switch itself decides whether it is heard: turning on answers at once, turning off is silent
            OnToggle(on, () => { data.Sounds = Sounds.Enabled = level.IsEnabled = on.IsChecked == true; Save(); });
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            settle.Tick += (s, e) => { settle.Stop(); Sounds.Play(Sfx.Click); Save(); }; // one sample once the slider rests
            level.ValueChanged += (s, e) =>
            {
                data.Volume = Sounds.Volume = (int)Math.Round(level.Value);
                Text("VolumeText", data.Volume + "%");
                settle.Stop();
                settle.Start();
            };

            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                if (s != e.OriginalSource || s is RepeatButton) return;
                var b = s as Button;
                var box = s as CheckBox;
                if (box != null) Sounds.Play(box.IsChecked == true ? Sfx.On : Sfx.Off);
                else if (b != null && (b.Name == "Play" || (b.Name == "HeroPlay" && hero != null))) return; // Launch answers itself
                else if (b != null && b.IsCancel && !b.IsDefault) Sounds.Play(Sfx.Back);
                else if (b != null && b.Style != null && b.Style == win.TryFindResource("Primary")) Sounds.Play(Sfx.Confirm);
                else Sounds.Play(Sfx.Click);
            }));
            Sounds.MusicVolume = data.MusicVolume;
            Sounds.MusicEnabled = data.Music;
            var music = Get<CheckBox>("MusicOn");
            var loud = Get<Slider>("MusicVolume");
            music.IsChecked = loud.IsEnabled = data.Music;
            loud.Value = data.MusicVolume;
            Text("MusicVolumeText", data.MusicVolume + "%");
            OnToggle(music, () => { data.Music = Sounds.MusicEnabled = loud.IsEnabled = music.IsChecked == true; Save(); });
            var keep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            keep.Tick += (s, e) => { keep.Stop(); Save(); };
            loud.ValueChanged += (s, e) =>
            {
                data.MusicVolume = Sounds.MusicVolume = (int)Math.Round(loud.Value); // heard straight away
                Text("MusicVolumeText", data.MusicVolume + "%");
                keep.Stop();
                keep.Start();
            };

            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler((s, e) => { if (s == e.OriginalSource) Sounds.Play(Sfx.Click); }));
            EventManager.RegisterClassHandler(typeof(ListBoxItem), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) => Sounds.Play(Sfx.Click)));
            // only game cards and sections answer the pointer, and only once it rests on one: sweeping across, or scrolling past, stays silent
            UIElement over = null;
            var rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            rest.Tick += (s, e) => { rest.Stop(); if (over != null && over.IsMouseOver && win.IsActive) Sounds.Play(Sfx.Hover); };
            var enter = new MouseEventHandler((s, e) =>
            {
                if (!(s is ListBoxItem) && !(s is RadioButton && nav.ContainsValue((RadioButton)s))) return;
                over = (UIElement)s;
                rest.Stop();
                rest.Start();
            });
            win.AddHandler(UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((s, e) => rest.Stop()), true);
            foreach (var type in new[] { typeof(RadioButton), typeof(ListBoxItem) }) EventManager.RegisterClassHandler(type, Mouse.MouseEnterEvent, enter);
            win.GotKeyboardFocus += (s, e) => { if (!(e.NewFocus is RadioButton && nav.ContainsValue((RadioButton)e.NewFocus)) && InputManager.Current.MostRecentInputDevice is KeyboardDevice) Sounds.Play(Sfx.Hover); };
        }

        // ---------- fullscreen ----------

        bool full, wasMaximized;
        Rect before;

        void ToggleFull() { if (full) LeaveFull(true); else EnterFull(); }

        void EnterFull()
        {
            wasMaximized = win.WindowState == WindowState.Maximized;
            before = win.RestoreBounds;
            win.WindowState = WindowState.Normal;
            full = true;
            var h = new WindowInteropHelper(win).Handle;
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            GetMonitorInfo(MonitorFromWindow(h, 2), ref info);
            Chrome(0, 0, 1, unchecked((int)0xFFFFFFFE)); // nothing to drag, square corners, no border line
            SetWindowPos(h, IntPtr.Zero, info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top, 0x0004 | 0x0020);
            FullChanged();
        }

        void LeaveFull(bool place)
        {
            full = false;
            Chrome(74, 6, 2, -1);
            if (place)
            {
                win.Left = before.Left;
                win.Top = before.Top;
                win.Width = before.Width;
                win.Height = before.Height;
                if (wasMaximized) win.WindowState = WindowState.Maximized;
            }
            FullChanged();
        }

        void Chrome(double caption, double border, int corners, int line)
        {
            WindowChrome.SetWindowChrome(win, new WindowChrome
            {
                CaptionHeight = caption, ResizeBorderThickness = new Thickness(border), CornerRadius = new CornerRadius(0),
                GlassFrameThickness = full ? new Thickness(0) : new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false
            });
            var h = new WindowInteropHelper(win).Handle;
            DwmSetWindowAttribute(h, 33, ref corners, 4);
            DwmSetWindowAttribute(h, 34, ref line, 4);
        }

        void FullChanged()
        {
            Show("Max", !full);
            var b = Get<Button>("Full");
            b.Content = new LineIcon { Kind = full ? "unfull" : "full", Width = 14, Height = 14 };
            NameFull();
        }

        void NameFull()
        {
            var b = Get<Button>("Full");
            b.ToolTip = L.T(full ? "Exit fullscreen (Esc)" : "Fullscreen");
            AutomationProperties.SetName(b, (string)b.ToolTip);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags; }
        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

        // ---------- input ----------

        void OnKey(object sender, KeyEventArgs e)
        {
            if (sending) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (capture != null)
            {
                e.Handled = true;
                if (!e.IsRepeat) CaptureKey(key);
                return;
            }
            if (web != null && e.OriginalSource == web.Element) { WebKey(e, key); return; }
            if (key == Key.Escape && !e.IsRepeat && WebShown && web != null && Get<TextBox>("WebAddress").IsKeyboardFocused) { e.Handled = true; web.Element.Focus(); return; }
            if (key == Key.Escape)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                if (dragging) { EndDrag(false); return; }
                if (PutDown()) return;
                if (search.IsKeyboardFocused && search.Text.Length > 0) search.Clear();
                else if (full) { Sounds.Play(Sfx.Back); LeaveFull(true); }
                else GoBack();
                return;
            }
            if (key == Key.Down && search.IsKeyboardFocused && Get<UIElement>("LibraryView").IsVisible && tiles.Items.Count > 0) { FocusView(); e.Handled = true; return; }

            var held = Keyboard.Modifiers;
            bool typing = Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox;
            if (typing && (held & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && !(key >= Key.F1 && key <= Key.F24)) return;
            var slot = binds.Find(Device.Key, Binds.Gesture(key, held));
            if (slot == null) return;
            var id = slot.Row.Id;
            bool move = Arrow(id) != Key.None;
            e.Handled = true;
            if (!e.IsRepeat || move) Do(id, Device.Key);
        }

        void OnMouseButton(object sender, MouseButtonEventArgs e)
        {
            var name = e.ChangedButton == MouseButton.Middle ? "Middle" : e.ChangedButton == MouseButton.XButton1 ? "X1" : e.ChangedButton == MouseButton.XButton2 ? "X2" : null;
            if (capture != null)
            {
                e.Handled = true;
                if (capture.Device == Device.Mouse && name != null) Offer(name);
                else if (capture.Device == Device.Mouse && e.ChangedButton == MouseButton.Right) Reject(L.T("Left and right click are reserved. Press the wheel or a side button."));
                else EndCapture();
                return;
            }
            var slot = name == null ? null : binds.Find(Device.Mouse, name);
            if (slot == null) return;
            e.Handled = true;
            Do(slot.Row.Id, Device.Mouse);
        }

        string held;
        PadButton heldBy;
        readonly DispatcherTimer repeat = new DispatcherTimer();

        void StopRepeat() { repeat.Stop(); held = null; }

        void OnPad(PadButton b, bool down)
        {
            if (!down) { if (b == heldBy) StopRepeat(); return; }
            if (!Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) return;
            Sounds.Touch();
            if (capture != null) { if (capture.Device == Device.Pad) Offer(b.ToString()); return; }
            var slot = binds.Find(Device.Pad, b.ToString());
            if (slot == null) return;
            StopRepeat();
            Do(slot.Row.Id, Device.Pad);
            if (Arrow(slot.Row.Id) == Key.None) return;
            held = slot.Row.Id;
            heldBy = b;
            repeat.Interval = TimeSpan.FromMilliseconds(380);
            repeat.Start();
        }

        static Key Arrow(string id) { return id == "up" ? Key.Up : id == "down" ? Key.Down : id == "left" ? Key.Left : id == "right" ? Key.Right : Key.None; }

        static readonly MethodInfo press = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);

        void Do(string id, Device from)
        {
            var focus = Keyboard.FocusedElement as DependencyObject;
            bool inMenu = focus is MenuItem || focus is ContextMenu, inDialog = !inMenu && !win.IsActive;
            var arrow = Arrow(id);
            if (from == Device.Pad && !inMenu && !inDialog && WebHasFocus && WebPad(id)) return;
            if (arrow != Key.None)
            {
                if (inMenu || inDialog) SendKey(arrow);
                else if (!HasFocus(focus)) FocusSection();
                else Move(id, arrow);
                return;
            }
            if (id == "confirm")
            {
                var button = focus as ButtonBase;
                if (inMenu) SendKey(Key.Enter);
                else if (button != null) { if (button.IsEnabled) press.Invoke(button, null); }
                else if (inDialog) SendKey(Key.Enter);
                else if (InGames) Launch(Selected);
                else FocusView();
                return;
            }
            if (id == "back" && (inMenu || inDialog)) { Sounds.Play(Sfx.Back); SendKey(Key.Escape); return; }
            if (inMenu || inDialog) return;
            if (id == "back" && PutDown()) { Sounds.Play(Sfx.Back); return; }
            if (id == "back" && from == Device.Pad && !InSections) { Sounds.Play(Sfx.Back); FocusSection(); return; }

            var game = view == "home" ? hero : GameList ? Selected : null;
            switch (id)
            {
                case "back": GoBack(); break;
                case "favorite": if (game != null) { Sounds.Play(game.Favorite ? Sfx.Off : Sfx.On); bool inTiles = InGames; ToggleFavorite(game); if (inTiles) FocusSoon(); } break;
                case "more":
                    if (game == null) break;
                    Sounds.Play(Sfx.Click);
                    OpenMenu(game, Get<Button>(view == "home" ? "HeroMore" : "More"));
                    if (from != Device.Mouse) win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => { if (Keyboard.FocusedElement is ContextMenu) SendKey(Key.Down); }));
                    break;
                case "search": Sounds.Play(Sfx.Click); search.Focus(); search.SelectAll(); break;
                case "fullscreen": Sounds.Play(full ? Sfx.Off : Sfx.On); ToggleFull(); break;
                case "prev":
                case "next":
                    bool follow = from != Device.Mouse && !InSections;
                    StepSection(id == "next" ? 1 : -1, true);
                    if (follow) FocusSoon();
                    else if (from != Device.Mouse) FocusSection();
                    break;
            }
        }

        // ---------- the list of sections on the left ----------

        bool InGames { get { return flow.IsKeyboardFocused || (Keyboard.FocusedElement is ListBoxItem && tiles.IsKeyboardFocusWithin); } }
        bool InSections { get { return nav.Values.Any(n => n.IsKeyboardFocused); } }

        // Up and down in the list open the section straight away, right goes into its page, left comes back.
        void Move(string id, Key arrow)
        {
            if (MoveLifted(id)) return;
            if (InSections)
            {
                if (id == "right") { Sounds.Play(Sfx.Hover); FocusView(); }
                else if (id != "left" && StepSection(id == "down" ? 1 : -1, false)) FocusSection();
                return;
            }
            if (flow.IsKeyboardFocused && (id == "left" || id == "right"))
            {
                if (!flow.Step(id == "left" ? -1 : 1) && id == "left") FocusSection();
                return;
            }
            if (flow.IsKeyboardFocused && id == "down" && Get<Button>("Play").Focus()) return;
            var was = Keyboard.FocusedElement;
            SendKey(arrow);
            // coming from the page, always land on the section that is open
            if (InSections || (id == "left" && Keyboard.FocusedElement == was && !(was is Slider) && !(was is TextBoxBase) && !(was is PasswordBox))) FocusSection();
        }

        int wheel, lastWheel;
        bool wheelScrolls;

        // The wheel changes the section from anywhere in the window. A list of games that is longer than the page scrolls first;
        // at its end the wheel goes on to the next section after a short pause, so that a quick spin never overshoots.
        // Whatever a spin started with, sections or scrolling, it keeps doing until the wheel rests.
        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            var area = Get<Grid>("NavArea");
            var source = e.OriginalSource as Visual;
            bool overList = source != null && (source == area || area.IsAncestorOf(source));
            if ((view == "settings" || WebShown) && !overList) return; // a long page of its own
            e.Handled = true;
            int now = Environment.TickCount;
            bool covers = flow.IsVisible;
            var page = !GameList || covers ? null : FindPanel(tiles);
            var sheet = view == "web" ? Get<ScrollViewer>("WebView") : null;
            bool fresh = now - lastWheel > 400;
            lastWheel = now;
            if (overList) wheelScrolls = false;
            else if (fresh && covers) wheelScrolls = e.Delta < 0 ? tiles.SelectedIndex < tiles.Items.Count - 1 : tiles.SelectedIndex > 0;
            else if (fresh && sheet != null) wheelScrolls = e.Delta < 0 ? sheet.VerticalOffset < sheet.ScrollableHeight - 1 : sheet.VerticalOffset > 1;
            else if (fresh) wheelScrolls = page != null && (e.Delta < 0 ? page.VerticalOffset < page.ExtentHeight - page.ViewportHeight - 1 : page.VerticalOffset > 1);
            if (wheelScrolls && covers)
            {
                if (fresh || Math.Sign(wheel) != Math.Sign(e.Delta)) wheel = 0;
                wheel += e.Delta;
                int by = wheel / 120;
                wheel -= by * 120;
                if (by != 0) flow.Step(-by);
                return;
            }
            if (wheelScrolls)
            {
                wheel = 0;
                if (sheet != null) sheet.ScrollToVerticalOffset(sheet.VerticalOffset - e.Delta * 0.5);
                if (page == null) return;
                if (e.Delta < 0) page.MouseWheelDown(); else page.MouseWheelUp();
                return;
            }
            // touchpads send many small parts, which add up to a notch
            if (fresh || Math.Sign(wheel) != Math.Sign(e.Delta)) wheel = 0;
            wheel += e.Delta;
            while (Math.Abs(wheel) >= 120)
            {
                int step = wheel > 0 ? -1 : 1;
                wheel += step * 120;
                bool inList = InSections;
                // stops at the last system: a quick spin should not end up in the settings
                var end = GameSystem.All.LastOrDefault(Shown);
                if (step > 0 && view == (end == null ? "web" : end.Id)) { wheel = 0; return; }
                if (!StepSection(step, false)) { wheel = 0; return; }
                if (inList) nav[view].Focus();
            }
        }
        bool StepSection(int step, bool around)
        {
            var order = new[] { "home", "all", "web" }.Concat(GameSystem.All.Select(s => s.Id)).Concat(new[] { "settings" }).Where(k => nav[k].Visibility == Visibility.Visible).ToList();
            int at = order.IndexOf(view) + step;
            if (around) at = (at + order.Count) % order.Count;
            else if (at < 0 || at >= order.Count) return false;
            Sounds.Play(Sfx.Click);
            Go(order[at]);
            nav[view].BringIntoView();
            return true;
        }

        void FocusSection()
        {
            SendKey(Key.F24);
            nav[view].Focus();
        }

        void GoBack()
        {
            if (view == "home") return;
            Sounds.Play(Sfx.Back);
            bool inList = InSections;
            Go("home");
            if (inList) FocusSection();
            else FocusSoon();
        }

        bool HasFocus(DependencyObject focus)
        {
            var e = focus as UIElement;
            return e != null && e != win && e != tiles && e.IsVisible; // the list itself has the focus after its items were rebuilt
        }

        void FocusSoon() { win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(FocusView)); }

        // puts the focus where using the current page starts
        void FocusView()
        {
            SendKey(Key.F24); // a key nobody uses: tells WPF that the focus frame should be visible
            if (view == "home") Get<Button>("HeroPlay").Focus();
            else if (view == "settings") Get<RadioButton>(new[] { "SetGeneral", "SetControls", "SetSystems", "SetEmulators" }.First(n => Get<RadioButton>(n).IsChecked == true)).Focus();
            else if (WebShown) { if (web != null) web.Element.Focus(); else nav[view].Focus(); }
            else if (view == "web")
            {
                // not the address box: a controller could not type there
                if (!Get<ItemsControl>("LinkList").MoveFocus(new TraversalRequest(FocusNavigationDirection.First))) Get<Button>("AddressOpen").Focus();
            }
            else if (tiles.Items.Count == 0) nav[view].Focus();
            else if (data.CoverFlow) flow.Focus();
            else
            {
                if (tiles.SelectedIndex < 0) tiles.SelectedIndex = 0;
                tiles.ScrollIntoView(tiles.SelectedItem);
                tiles.UpdateLayout();
                var c = tiles.ItemContainerGenerator.ContainerFromItem(tiles.SelectedItem) as ListBoxItem;
                if (c != null) c.Focus();
            }
        }

        void SendKey(Key key)
        {
            var focus = Keyboard.FocusedElement as Visual;
            var source = focus == null ? null : PresentationSource.FromVisual(focus);
            if (source == null) source = PresentationSource.FromVisual(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? win);
            if (source == null) return;
            sending = true;
            try { InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
            finally { sending = false; }
        }

        // ---------- rebinding ----------

        BindSlot capture;
        string offered; // a value that is taken by another action and waits for a second press
        readonly DispatcherTimer captureTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };

        void OnBindButton(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as FrameworkElement;
            var slot = b == null ? null : b.DataContext as BindSlot;
            if (slot != null)
            {
                foreach (var r in binds.Rows) if (r.Message != null) r.Message = null;
                capture = slot;
                offered = null;
                slot.State = "listening";
                slot.Row.Message = L.T(slot.Device == Device.Mouse ? "Press the wheel or a side button. Esc cancels, Delete clears." : slot.Device == Device.Pad ? "Press a button on the controller. Esc cancels, Delete clears." : "Press the new key, with Ctrl, Alt or Shift if you like. Esc cancels, Delete clears.");
                captureTimer.Stop();
                captureTimer.Start();
                return;
            }
            var row = b == null ? null : b.DataContext as BindRow;
            if (row == null) return;
            EndCapture();
            foreach (var r in binds.Rows) if (r.Message != null) r.Message = null;
            foreach (var s in row.Slots.Where(s => s.Value != s.Default)) Told(s, binds.Set(s, s.Default));
            if (row.Message == null) row.Message = L.T("Back to default.");
            Save();
        }

        void CaptureKey(Key key)
        {
            if (key == Key.Escape) { Sounds.Play(Sfx.Back); EndCapture(); return; }
            if (key == Key.Delete)
            {
                var s = capture;
                EndCapture();
                binds.Set(s, "");
                s.Row.Message = L.T("Cleared.");
                Save();
                return;
            }
            if (capture.Device != Device.Key || Binds.IsModifier(key)) return;
            if (key == Key.Tab || key == Key.Snapshot || (key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)) { Reject(L.T("That key is reserved. Press another one.")); return; }
            Offer(Binds.Gesture(key, Keyboard.Modifiers));
        }

        void Reject(string why)
        {
            Sounds.Play(Sfx.Warn);
            capture.Row.Message = why;
            captureTimer.Stop();
            captureTimer.Start();
        }

        void Offer(string value)
        {
            var slot = capture;
            var other = binds.Find(slot.Device, value);
            if (other != null && other != slot && offered != value)
            {
                offered = value;
                slot.State = "conflict";
                Reject(L.F("{0} is already used for \"{1}\". Press it again to move it here, or press something else.", Binds.Show(slot.Device, value), other.Row.Name));
                return;
            }
            EndCapture();
            other = binds.Set(slot, value);
            slot.Row.Message = L.F("Saved: {0}", Binds.Show(slot.Device, value));
            Told(slot, other);
            Sounds.Play(Sfx.Confirm);
            Save();
        }

        // the action that lost its button says so in its own row
        void Told(BindSlot winner, BindSlot loser)
        {
            if (loser != null) loser.Row.Message = L.F("Not set any more: {0} now belongs to \"{1}\".", Binds.Show(winner.Device, winner.Value), winner.Row.Name);
        }

        void EndCapture()
        {
            captureTimer.Stop();
            offered = null;
            if (capture == null) return;
            var s = capture;
            capture = null;
            s.State = null;
            s.Row.Message = null;
        }
    }
}
