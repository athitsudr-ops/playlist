using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The dialogs behind the Wi-Fi and Bluetooth buttons in the corner at the bottom right.
    public partial class App
    {
        class Choice
        {
            public string Key, Text, Note;
            public Action Act;
        }

        void OpenRadio(bool bluetooth)
        {
            var name = bluetooth ? "Bluetooth" : "Wi-Fi";
            var soft = (Brush)win.FindResource("Soft");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            var head = new DockPanel();
            var turn = new Button { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(turn, Dock.Right);
            head.Children.Add(turn);
            head.Children.Add(new TextBlock { Text = name, FontSize = 20, FontWeight = FontWeights.Black, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(head);
            var note = new TextBlock { Foreground = soft, TextWrapping = TextWrapping.Wrap, LineHeight = 20, MinHeight = 20, Margin = new Thickness(0, 10, 0, 12) };
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
            panel.Children.Add(note);
            var rows = new StackPanel { Margin = new Thickness(4, 4, 14, 4) };
            panel.Children.Add(new ScrollViewer { Content = rows, Height = Math.Max(200, Math.Min(400, win.ActualHeight - 340)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            var more = new Button { Content = L.T("Windows settings") };
            var close = new Button { Content = L.T("Close"), IsCancel = true };
            DockPanel.SetDock(close, Dock.Right);
            foot.Children.Add(more);
            foot.Children.Add(close);
            panel.Children.Add(foot);
            var dlg = Dialog(name, panel, 560);

            bool busy = false, reading = false, gone = false;
            bool? may = null; // whether Windows lets the app see the networks around
            string told = null, shown = null; // told: the outcome of the last action, which stays until the next one
            var state = SystemStatus.Radio.None;
            Radios.Search search = null;
            var again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(bluetooth ? 4 : 15) };

            Action<List<Choice>> fill = list =>
            {
                var key = string.Join("\n", list.Select(c => c.Key + "|" + c.Text + "|" + c.Note));
                if (key == shown) // only what happens on a press may be new
                {
                    for (int i = 0; i < list.Count; i++) ((Button)rows.Children[i]).DataContext = list[i];
                    return;
                }
                shown = key;
                var had = Keyboard.FocusedElement as Button;
                bool inside = had != null && rows.Children.Contains(had);
                var tag = inside ? had.Tag as string : null;
                int at = inside ? rows.Children.IndexOf(had) : 0;
                rows.Children.Clear();
                foreach (var c in list)
                {
                    var line = new DockPanel();
                    if (c.Note != null)
                    {
                        var side = new TextBlock { Text = c.Note, Foreground = soft, Margin = new Thickness(12, 0, 0, 0) };
                        DockPanel.SetDock(side, Dock.Right);
                        line.Children.Add(side);
                    }
                    line.Children.Add(new TextBlock { Text = c.Text, TextTrimming = TextTrimming.CharacterEllipsis });
                    var b = new Button { Style = (Style)win.FindResource("Plain"), Content = line, Tag = c.Key, DataContext = c, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 4) };
                    AutomationProperties.SetName(b, c.Text + (c.Note == null ? "" : ", " + c.Note));
                    b.Click += (s, e) => { if (!busy) ((Choice)((Button)s).DataContext).Act(); };
                    rows.Children.Add(b);
                }
                if (!inside) return;
                var next = rows.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == tag) ?? (rows.Children.Count > 0 ? (Button)rows.Children[Math.Min(at, rows.Children.Count - 1)] : turn);
                next.Focus();
            };
            Action<string> say = text => note.Text = text ?? "";
            Action refresh = null;
            // runs something that takes a moment, tells how it went and reads everything again
            Func<string, Func<string>, Task<bool>> run = async (doing, act) =>
            {
                if (busy) return false;
                busy = true;
                told = null;
                say(doing);
                turn.IsEnabled = false;
                string wrong;
                try { wrong = await Task.Run(act); }
                catch (Exception ex) { wrong = L.F("Windows could not do that: {0}", ex.Message); }
                busy = false;
                turn.IsEnabled = true;
                statusTurn = 0;
                if (gone) { if (wrong != null) SetStatus(wrong); return wrong == null; }
                Sounds.Play(wrong == null ? Sfx.Success : Sfx.Warn);
                told = wrong;
                say(told);
                refresh();
                return wrong == null;
            };

            Action<Radios.Network> join = async n =>
            {
                if (n.Here)
                {
                    if (AskCarefully(n.Name, L.T("Disconnect from this network?"), L.T("Disconnect"), L.T("Cancel"))) await run(L.T("Disconnecting..."), () => { Radios.Part(); return null; });
                    return;
                }
                if (n.Known)
                {
                    if (await run(L.F("Connecting to {0}...", n.Name), () => Radios.Join(n, null)) || gone || n.Found == null || n.Open || n.Company) return;
                    // the password may have changed: on to asking for it
                }
                else if (n.Company) { told = L.T("This network asks for an account. Join it once in the Windows settings; after that it works from here."); say(told); return; }
                else if (n.Open)
                {
                    if (AskCarefully(n.Name, L.T("This network has no password, so others nearby may be able to see what you send. Connect anyway?"), L.T("Connect"), L.T("Cancel")))
                        await run(L.F("Connecting to {0}...", n.Name), () => Radios.Join(n, null));
                    return;
                }
                var password = AskCode(n.Name, L.T("Password of the network"), true, L.T("Connect"));
                if (string.IsNullOrEmpty(password)) return;
                await run(L.F("Connecting to {0}...", n.Name), () => Radios.Join(n, password));
            };

            Action<Radios.Thing> press = async t =>
            {
                if (t.Paired)
                {
                    var text = t.Connected ? L.T("Connected.") : L.T("Switch the device on or press a button on it; it then connects by itself.");
                    if (AskCarefully(t.Name, text + "\n" + L.T("If you remove it, it has to be paired again before it can be used."), L.T("Remove device"), L.T("Close")))
                        await run(L.T("Removing..."), () => { Radios.Forget(t.Id); return null; });
                    return;
                }
                Func<string, bool, bool> ask = (pin, agree) => (bool)win.Dispatcher.Invoke(new Func<bool>(() =>
                {
                    if (agree) return Ask(t.Name, L.F("Does the device show this code?\n{0}", pin), L.T("Yes"), L.T("No"));
                    told = L.F("Type this code on the device, then press Enter there: {0}", pin); // no dialog: it has to go on while the person types
                    say(told);
                    return true;
                }));
                Func<string> code = () => (string)win.Dispatcher.Invoke(new Func<string>(() => AskCode(t.Name, L.T("Code of the device, often 0000 or 1234"), false, L.T("Pair"))));
                if (await run(L.F("Pairing with {0}...", t.Name), () => Radios.Pair(t.Id, ask, code)) && search != null) { search.Dispose(); search = null; refresh(); }
            };

            refresh = async () =>
            {
                if (busy || reading || gone) return;
                reading = true;
                try
                {
                    state = await Task.Run(() => bluetooth ? SystemStatus.ReadBluetooth() : SystemStatus.ReadWifi());
                    bool on = state == SystemStatus.Radio.On || state == SystemStatus.Radio.Connected;
                    if (busy || gone) return;
                    turn.Content = L.T(on ? "Turn off" : "Turn on");
                    AutomationProperties.SetName(turn, name + ": " + turn.Content);
                    if (!on)
                    {
                        if (search != null) { search.Dispose(); search = null; }
                        fill(new List<Choice>());
                        say(told ?? L.F("{0} is off.", name));
                        return;
                    }
                    if (bluetooth)
                    {
                        if (shown == null) say(told ?? L.T("Reading the devices..."));
                        var things = await Task.Run(() => Radios.Paired());
                        if (busy || gone) return;
                        var list = things.Select(t => new Choice { Key = t.Id, Text = t.Name, Note = L.T(t.Connected ? "connected" : "not connected"), Act = () => press(t) }).ToList();
                        if (search == null) list.Add(new Choice { Key = "add", Text = L.T("Add a device"), Act = () =>
                        {
                            told = null;
                            try { search = new Radios.Search(); }
                            catch (Exception ex) { told = L.F("Windows could not do that: {0}", ex.Message); }
                            refresh();
                        } });
                        else list.AddRange(search.Found.Where(f => things.All(t => t.Id != f.Id)).Select(t => new Choice { Key = t.Id, Text = t.Name, Note = L.T("Pair"), Act = () => press(t) }));
                        fill(list);
                        say(told ?? (search != null ? L.T("Looking for devices... Put the device in pairing mode.") : things.Count == 0 ? L.T("No devices yet.") : ""));
                        return;
                    }
                    if (shown == null) say(told ?? L.T("Looking for networks..."));
                    if (may == null)
                    {
                        try { may = await Task.Run(() => Radios.MayLook()); }
                        catch (Exception) { may = false; }
                    }
                    bool look = may == true;
                    var nets = await Task.Run(() => Radios.Networks(look));
                    if (busy || gone) return;
                    var found = nets.Select(n => new Choice
                    {
                        Key = n.Name, Text = n.Name, Act = () => join(n),
                        Note = (n.Here ? L.T("connected") : n.Known ? L.T("saved") : n.Open ? L.T("no password") : "") + (n.Bars < 0 ? "" : "  " + new string('●', n.Bars) + new string('○', Math.Max(0, 4 - n.Bars)))
                    }).ToList();
                    if (!look) found.Add(new Choice { Key = "allow", Text = L.T("Show all networks: allow location in Windows"), Act = () => { dlg.Close(); OpenWindowsSettings("ms-settings:privacy-location"); } });
                    fill(found);
                    say(told ?? (look ? nets.Count == 0 ? L.T("No networks found.") : "" : L.T("These are the networks this PC has saved. Windows counts new networks nearby as your location and hides them while location is off.")));
                }
                catch (Exception ex) { if (!busy && !gone) say(L.F("Windows could not do that: {0}", ex.Message)); }
                finally { reading = false; }
            };

            turn.Click += async (s, e) =>
            {
                if (busy) return;
                bool on = state == SystemStatus.Radio.On || state == SystemStatus.Radio.Connected;
                if (on && bluetooth && !AskCarefully(L.T("Turn Bluetooth off?"), L.T("Wireless controllers, headphones, mice and keyboards on Bluetooth stop working at once. Bluetooth comes back by itself after 15 seconds unless you choose to keep it off."), L.T("Turn off"), L.T("Cancel"))) return;
                bool done = await run(L.T(on ? "Turning off..." : "Turning on..."), () => { Radios.Switch(bluetooth, !on); return null; });
                if (!done || !on || !bluetooth || KeepOff()) return;
                while (busy) await Task.Delay(100);
                await run(L.T("Turning on..."), () => { Radios.Switch(true, true); return null; });
            };
            more.Click += (s, e) => { dlg.Close(); OpenWindowsSettings(bluetooth ? "ms-settings:bluetooth" : "ms-settings:network-wifi"); };
            again.Tick += (s, e) => refresh();
            dlg.Loaded += (s, e) => { SendKey(Key.F24); turn.Focus(); refresh(); again.Start(); };
            dlg.Closed += (s, e) =>
            {
                gone = true;
                again.Stop();
                if (search != null) search.Dispose();
                statusTurn = 0;
            };
            turn.Content = L.T("Turn on");
            dlg.ShowDialog();
        }

        // A wireless controller cannot answer any more, so no answer means that Bluetooth comes back.
        bool KeepOff()
        {
            int left = 15;
            var title = L.T("Bluetooth is off");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black });
            var text = new TextBlock { Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 10, 0, 0), Text = L.F("It comes back in {0} seconds.", left) };
            panel.Children.Add(text);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            var back = new Button { Content = L.T("Turn on again"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            var keep = new Button { Content = L.T("Keep it off"), Style = (Style)win.FindResource("Primary") };
            row.Children.Add(back);
            row.Children.Add(keep);
            panel.Children.Add(row);
            var dlg = Dialog(title, panel, 480);
            keep.Click += (s, e) => dlg.DialogResult = true;
            var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += (s, e) =>
            {
                text.Text = L.F("It comes back in {0} seconds.", --left);
                if (left <= 0) { clock.Stop(); dlg.DialogResult = false; }
            };
            dlg.Loaded += (s, e) => { SendKey(Key.F24); back.Focus(); clock.Start(); };
            dlg.Closed += (s, e) => clock.Stop();
            return dlg.ShowDialog() == true;
        }

        static readonly string SmallKeys = "1234567890qwertyuiopasdfghjkl-zxcvbnm_.@";
        static readonly string SignLayer = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

        // A password or code, typed on a real keyboard or on the keys shown here. They stand for every sign such a password can have. Null when cancelled.
        string AskCode(string title, string text, bool secret, string ok)
        {
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(new TextBlock { Text = text, Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10) });
            var box = new PasswordBox { FontSize = 16, MaxLength = 64, Padding = new Thickness(8, 6, 8, 6), Template = Get<PasswordBox>("SteamKey").Template };
            box.SetResourceReference(Control.ForegroundProperty, "Ink");
            box.SetResourceReference(Control.BackgroundProperty, "Fill");
            box.SetResourceReference(Control.BorderBrushProperty, "Line");
            box.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
            AutomationProperties.SetName(box, text);
            panel.Children.Add(box);
            bool seen = !secret, shift = false, signs = false;
            var plain = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, MinHeight = 24, Margin = new Thickness(9, 8, 0, 4) };
            panel.Children.Add(plain);
            Action show = () => plain.Text = seen ? box.Password : "";
            box.PasswordChanged += (s, e) => show();

            Func<object, Button> key = label => new Button { Style = (Style)win.FindResource("ScreenKey"), Focusable = true, Content = label, FontSize = 17, Height = 42 };
            var grid = new UniformGrid { Columns = 10 };
            var faces = new List<Button>();
            for (int i = 0; i < SmallKeys.Length; i++)
            {
                var b = key("");
                b.Click += (s, e) => { if (box.Password.Length < box.MaxLength) box.Password += (string)((Button)s).Tag; };
                faces.Add(b);
                grid.Children.Add(b);
            }
            Action label2 = () =>
            {
                for (int i = 0; i < faces.Count; i++)
                {
                    var sign = signs ? (i < SignLayer.Length ? SignLayer[i].ToString() : "") : SmallKeys[i].ToString();
                    if (shift && !signs) sign = sign.ToUpperInvariant();
                    faces[i].Tag = sign;
                    faces[i].Content = new TextBlock { Text = sign };
                    faces[i].Visibility = sign == "" ? Visibility.Hidden : Visibility.Visible;
                    AutomationProperties.SetName(faces[i], sign);
                }
            };
            label2();
            panel.Children.Add(grid);
            var tools = new UniformGrid { Rows = 1 };
            var up = key("Shift");
            var other = key("&?!");
            var space = key(L.T("Space"));
            var erase = key(L.T("Erase"));
            var eye = key(L.T(seen ? "Hide" : "Show"));
            foreach (var b in new[] { up, other, space, erase, eye }) { b.FontSize = 14; tools.Children.Add(b); }
            up.Click += (s, e) => { shift = !shift; signs = false; other.Content = "&?!"; up.FontWeight = shift ? FontWeights.Black : FontWeights.Normal; label2(); };
            other.Click += (s, e) => { signs = !signs; other.Content = signs ? "abc" : "&?!"; label2(); };
            space.Click += (s, e) => { if (box.Password.Length < box.MaxLength) box.Password += " "; };
            erase.Click += (s, e) => { if (box.Password.Length > 0) box.Password = box.Password.Substring(0, box.Password.Length - 1); };
            eye.Click += (s, e) => { seen = !seen; eye.Content = L.T(seen ? "Hide" : "Show"); show(); };
            panel.Children.Add(tools);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            row.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            var yes = new Button { Content = ok, IsDefault = true, Style = (Style)win.FindResource("Primary") };
            row.Children.Add(yes);
            panel.Children.Add(row);
            var dlg = Dialog(title, panel, 620);
            yes.Click += (s, e) => { if (box.Password.Length > 0) dlg.DialogResult = true; else Sounds.Play(Sfx.Warn); };
            dlg.Loaded += (s, e) => { SendKey(Key.F24); if (device == Device.Pad) faces[10].Focus(); else box.Focus(); };
            return dlg.ShowDialog() == true ? box.Password : null;
        }
    }
}
