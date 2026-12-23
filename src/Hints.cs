using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The thin bar at the bottom that names the buttons for what can be done right now, and the button guide in the settings.
    // Both start from the device that was used last and read what its buttons do from Bindings.cs. With the mouse the bar is empty:
    // everything is there to click. Its place stays free, so the page does not jump when the device changes.
    public partial class App
    {
        class Hint
        {
            public string Label;
            public string[] Values; // drawn in front of the words
        }

        Device device = Device.Key;
        bool deviceKnown, hintsQueued, guide;
        string hintsShown;
        System.Drawing.Point mouseFrom;
        int mouseAt;

        static readonly string[] GuideTabs = { "GuideSony", "GuideXbox", "GuideNintendo", "GuideKey", "GuideMouse" };

        void SetUpHints()
        {
            // sees the input of every window of the app, menus and dialogs included
            SetUpRing();
            mouseFrom = pointerAt = System.Windows.Forms.Cursor.Position;
            InputManager.Current.PreProcessInput += (s, e) =>
            {
                var input = e.StagingItem.Input;
                if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent)
                {
                    var key = RealKey((KeyEventArgs)input);
                    if (sending || Binds.IsModifier(key)) return; // not the keys the app sends for the controller
                    UseDevice(Device.Key);
                    if (key != Key.Escape) CloseKeys(); // Esc closes them itself and does nothing else
                }
                else if (input.RoutedEvent == Mouse.PreviewMouseDownEvent || input.RoutedEvent == Mouse.PreviewMouseWheelEvent) UseDevice(Device.Mouse);
                else if (input.RoutedEvent == Mouse.PreviewMouseMoveEvent)
                {
                    var at = System.Windows.Forms.Cursor.Position;
                    if (device != Device.Mouse) MouseMoved(at, Environment.TickCount);
                    PointerMoved(at);
                }
            };
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueHints()), true);
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueHints()), true);
            win.Activated += (s, e) => QueueHints();
            win.Deactivated += (s, e) => Touchpad.Swipes = false; // a dialog needs the pointer

            foreach (var pick in new[] { "auto", "sony", "xbox", "nintendo" })
            {
                var look = pick;
                var b = Get<RadioButton>("Look" + pick);
                b.IsChecked = (data.PadIcons ?? "auto") == look;
                b.Checked += (s, e) => { data.PadIcons = look; Pad.Force(look); Save(); };
            }
            if (new[] { "auto", "sony", "xbox", "nintendo" }.All(l => Get<RadioButton>("Look" + l).IsChecked != true)) Get<RadioButton>("Lookauto").IsChecked = true;

            Click("OpenGuide", () => OpenGuide());
            Click("GuideBack", () => CloseGuide(true));
            foreach (var t in GuideTabs) Get<RadioButton>(t).Checked += (s, e) => FillGuide();
        }

        static Key RealKey(KeyEventArgs e) { return e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key; }

        // ---------- which device ----------

        void UseDevice(Device d)
        {
            deviceKnown = true;
            if (d != Device.Mouse) { mouseFrom = System.Windows.Forms.Cursor.Position; mouseAt = Environment.TickCount; }
            if (device == d) return;
            device = d;
            QueueHints();
            QueueRing();
            ShowPointer();
        }

        // A nudge of the table is not a movement: it takes 8 pixels without a longer rest in between.
        void MouseMoved(System.Drawing.Point at, int now)
        {
            if (now - mouseAt > 500) mouseFrom = at;
            mouseAt = now;
            int x = at.X - mouseFrom.X, y = at.Y - mouseFrom.Y;
            if (x * x + y * y > 64) UseDevice(Device.Mouse);
        }

        void PadChanged()
        {
            // a controller that is already connected when the app opens is the likely one
            if (!deviceKnown && Pad.Kind != null) { deviceKnown = true; device = Device.Pad; }
            hintsShown = null;
            QueueHints();
            if (guide) FillGuide();
        }

        // ---------- the bar ----------

        void QueueHints()
        {
            if (hintsQueued) return;
            hintsQueued = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { hintsQueued = false; ShowHints(); }));
        }

        void ShowHints()
        {
            var on = Keyboard.FocusedElement;
            Touchpad.Swipes = flow.IsVisible && win.IsActive && !(on is MenuItem || on is ContextMenu);
            var list = Hints();
            if (list == null) return; // another program is in front: the bar stays as it was
            var key = device + "|" + Pad.Style + "|" + L.Thai + "|" + string.Join("|", list.Select(h => h.Label + ":" + string.Join(",", h.Values)));
            if (key == hintsShown) return;
            hintsShown = key;
            var line = Get<HintLine>("HintLine");
            line.Children.Clear();
            foreach (var h in list)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                foreach (var v in h.Values) row.Children.Add(new Glyph(device, v, Pad.Style) { Margin = new Thickness(0, 0, 6, 0) });
                row.Children.Add(new TextBlock { Text = h.Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
                line.Children.Add(row);
            }
        }

        string[] Bound(string id, Device d)
        {
            var v = binds.Row(id).Slots.First(s => s.Device == d).Value;
            return v == "" ? new string[0] : new[] { v };
        }

        // the four directions as one picture where they are the usual ones
        string[] Directions(Device d, params string[] ids)
        {
            var values = ids.SelectMany(id => Bound(id, d)).ToArray();
            return values.SequenceEqual(new[] { "Up", "Down", "Left", "Right" }) ? new[] { d == Device.Pad ? "Pad" : "Arrows" } : values;
        }

        // What can be done now, the most useful first. Null while no window of the app is in front.
        List<Hint> Hints()
        {
            var list = new List<Hint>();
            var d = device;
            if (d == Device.Mouse) return list;
            var focus = Keyboard.FocusedElement as DependencyObject;
            bool inMenu = focus is MenuItem || focus is ContextMenu;
            if (!inMenu && !win.IsActive && !Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) return hintsShown == null ? PageHints(d, focus) : null;
            if (!inMenu && win.IsActive) return PageHints(d, focus);

            // menus and dialogs: the keyboard works there as in any program, whatever is set for the pages
            Action<string, string[]> say = (label, values) => { if (values.Length > 0) list.Add(new Hint { Label = L.T(label), Values = values }); };
            bool key = d == Device.Key;
            say("Move", key ? new[] { "Arrows" } : Directions(d, "up", "down", "left", "right"));
            say("Select", key ? new[] { "Return" } : Bound("confirm", d));
            say("Back", key ? new[] { "Escape" } : Bound("back", d));
            return list;
        }

        List<Hint> PageHints(Device d, DependencyObject focus)
        {
            var list = new List<Hint>();
            bool inWeb = WebHasFocus, inList = InSections;
            bool typing = d == Device.Key && !inWeb && (focus is TextBoxBase || focus is PasswordBox);
            Func<string, bool> works = v => !typing || v.StartsWith("Ctrl+") || v.StartsWith("Alt+") || (v.Length > 1 && v[0] == 'F' && char.IsDigit(v[1]));

            if (keysOpen)
            {
                Action<string, string[]> say = (label, values) => { if (values.Length > 0) list.Add(new Hint { Label = L.T(label), Values = values }); };
                say("Move", Directions(d, "up", "down", "left", "right"));
                say("Type", Bound("confirm", d));
                say("Erase", KeysBound("erase"));
                say("Space", KeysBound("space"));
                say("Language", KeysBound("language"));
                say("OK", KeysBound("done"));
                say("Close", Bound("back", d));
                return list;
            }

            // a command without a button is left out
            Action<string, string> add = (id, label) =>
            {
                var values = Bound(id, d).Where(works).ToArray();
                if (values.Length > 0) list.Add(new Hint { Label = label, Values = values });
            };

            if (inWeb && d == Device.Pad)
            {
                Action<string, string[]> say = (label, values) => { if (values.Length > 0) list.Add(new Hint { Label = L.T(label), Values = values }); };
                say("Scroll", Directions(d, "up", "down"));
                say("Links", Directions(d, "left", "right"));
                say("Select", Bound("confirm", d));
                add("back", L.T("Back"));
            }
            else if (inWeb && d == Device.Key) list.Add(new Hint { Label = L.T("Address bar"), Values = new[] { "Ctrl+L" } });
            else
            {
                var move = Directions(d, "up", "down", "left", "right");
                if (move.Length > 0 && !typing) list.Add(new Hint { Label = L.T("Move"), Values = move });
                if (inList && !(GameList && tiles.Items.Count == 0)) add("right", L.T("Enter page"));
                var confirm = ConfirmLabel(focus);
                if (confirm != null) add("confirm", confirm);
                // the controller goes to the list on the left first, the keyboard straight to the home page
                if (view != "home" || (d == Device.Pad && !inList) || lifted != null) add("back", L.T("Back"));
            }

            var turn = Bound("prevtab", d).Concat(Bound("nexttab", d)).Where(works).ToArray();
            if (turn.Length > 0 && !inWeb && Tabs().Count > 1) list.Add(new Hint { Label = L.T("Tabs"), Values = turn });

            // early in the line, so it is not among the ones left out where the window is narrow
            if (!(d == Device.Key && (inWeb || focus == search))) add("search", L.T(d == Device.Pad ? "Keyboard" : "Search"));

            var game = view == "home" ? hero : GameList ? Selected : null;
            if (!(inWeb && d == Device.Key))
            {
                if (game != null) { add("favorite", L.T("Favorite")); add("more", L.T("Options")); }
                add("prev", L.T("Previous"));
                add("next", L.T("Next"));
            }
            // the shutdown options have their place on the window itself and in the guide
            return list;
        }

        // null when the button does nothing here
        string ConfirmLabel(DependencyObject focus)
        {
            var b = focus as ButtonBase;
            if (lifted != null) return L.T("Put it down");
            else if (InSections) return null;
            else if (InGames) b = Selected == null ? null : Get<Button>("Play");
            else if (b == null) return L.T("Select");
            if (b == null || !b.IsEnabled) return null;
            return b.Name == "HeroPlay" || b.Name == "Play" ? b.Content as string : L.T("Select");
        }

        // ---------- the button guide ----------

        void OpenGuide()
        {
            EndCapture();
            guide = true;
            var tab = device == Device.Key ? "GuideKey" : device == Device.Mouse ? "GuideMouse" : Pad.Style == "xbox" ? "GuideXbox" : Pad.Style == "nintendo" ? "GuideNintendo" : "GuideSony";
            Get<RadioButton>(tab).IsChecked = true;
            FillGuide();
            PlaceGuide();
            FocusSoon();
        }

        void CloseGuide(bool stay)
        {
            if (!guide) return;
            guide = false;
            PlaceGuide();
            if (!stay) return;
            // back to where it was opened
            win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => { SendKey(Key.F24); Get<Button>("OpenGuide").Focus(); }));
        }

        void PlaceGuide()
        {
            Show("SettingsTabs", !guide);
            Show("PaneControls", !guide && Get<RadioButton>("SetControls").IsChecked == true);
            Show("PaneGuide", guide);
            Get<ScrollViewer>("SettingsView").ScrollToTop();
            QueueHints();
        }

        void FillGuide()
        {
            var tab = GuideTabs.FirstOrDefault(t => Get<RadioButton>(t).IsChecked == true);
            if (tab == null || !guide) return; // it is filled again every time it opens
            var d = tab == "GuideKey" ? Device.Key : tab == "GuideMouse" ? Device.Mouse : Device.Pad;
            var style = tab == "GuideXbox" ? "xbox" : tab == "GuideNintendo" ? "nintendo" : "sony";

            var set = Get<Panel>("GuideSet");
            set.Children.Clear();
            foreach (var r in binds.Rows) set.Children.Add(GuideRow(d, style, r.Name, Bound(r.Id, d)));

            var always = Get<Panel>("GuideFixed");
            always.Children.Clear();
            Action<string, string[]> add = (text, values) => always.Children.Add(GuideRow(d, style, L.T(text), values));
            if (d == Device.Key)
            {
                add("Go back or clear the search", new[] { "Escape" });
                add("Go to the next control", new[] { "Tab" });
                add("Move and select in menus and dialogs", new[] { "Arrows", "Return" });
                add("Address bar of an open web page", new[] { "Ctrl+L" });
            }
            else if (d == Device.Mouse)
            {
                add("Select; twice on a cover plays the game", new[] { "Left" });
                add("Game options, on a cover", new[] { "Right" });
                add("Scroll the games or change the section", new[] { "Wheel" });
                add("Hold and drag to change the order of the systems", new[] { "Left" });
            }
            else
            {
                add("Move, like the direction buttons", new[] { "Stick" });
                add("On a web page: up and down scroll, left and right go from link to link", new[] { "Pad" });
                add("On-screen keyboard: erase", new[] { "West" });
                add("On-screen keyboard: space", new[] { "North" });
                add("On-screen keyboard: change the language", new[] { "L1", "R1" });
                add("On-screen keyboard: go to the results", new[] { "Start" });
                if (style == "sony" && data.Touchpad)
                {
                    add("Move the pointer, press to click, two fingers scroll", new[] { "Touch" });
                    add("On the covers: swipe left or right to flip through them", new[] { "Touch" });
                }
            }
        }

        FrameworkElement GuideRow(Device d, string style, string text, string[] values)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 18, 0), MinHeight = 40 };
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Width = 116, VerticalAlignment = VerticalAlignment.Center };
            foreach (var v in values) keys.Children.Add(new Glyph(d, v, style) { Margin = new Thickness(0, 0, 6, 0) });
            var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            string spoken = string.Join(", ", values.Where(v => v != "Arrows" && v != "Pad" && v != "Stick" && v != "Touch" && v != "Left" && v != "Right" && v != "Wheel").Select(v => d == Device.Pad ? Binds.PadName(v, style) : Binds.Show(d, v)));
            if (values.Length == 0)
            {
                var none = new TextBlock { Text = L.T("Not set"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
                none.SetResourceReference(TextBlock.ForegroundProperty, "Soft");
                keys.Children.Add(none);
            }
            if (spoken != "") AutomationProperties.SetName(words, text + ": " + spoken);
            row.Children.Add(keys);
            row.Children.Add(words);
            return row;
        }

        // The guide holds nothing to focus below its tabs, so up and down roll the page.
        bool RollGuide(string id)
        {
            if (!guide || view != "settings" || InSections || (id != "up" && id != "down")) return false;
            var page = Get<ScrollViewer>("SettingsView");
            page.ScrollToVerticalOffset(page.VerticalOffset + (id == "down" ? 90 : -90));
            return true;
        }
    }
}
