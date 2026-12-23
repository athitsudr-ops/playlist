using System;
using System.Diagnostics;
using System.Globalization;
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
    // The corner at the bottom right: Wi-Fi, Bluetooth, volume, batteries, clock and the shutdown options.
    public partial class App
    {
        readonly DispatcherTimer statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        SystemStatus.Radio wifi, bluetooth;
        SystemStatus.Sound sound;
        SystemStatus.Battery battery;
        bool statusBusy;
        int statusTurn, soundSet; // soundSet counts our own changes, so that an older reading never undoes one
        IInputElement statusFrom; // where the focus was before it came down here

        void SetUpStatus()
        {
            Click("Wifi", () => OpenRadio(false));
            Click("Bluetooth", () => OpenRadio(true));
            Click("SoundLevel", OpenSound);
            Click("Power", () => OpenPower(device != Device.Mouse));
            statusTimer.Tick += (s, e) => ReadStatus();
            statusTimer.Start();
            win.Activated += (s, e) => { statusTurn = 0; ReadStatus(); };
            ShowStatus();
            ReadStatus();
        }

        // Every second the volume, which people change with the keys of the keyboard; every fifth time the rest. Nothing while nobody can see it.
        async void ReadStatus()
        {
            if (statusBusy || win.WindowState == WindowState.Minimized || (running != null && !win.IsActive)) return;
            statusBusy = true;
            try
            {
                bool all = statusTurn++ % 5 == 0;
                int set = soundSet;
                SystemStatus.Radio w = wifi, b = bluetooth;
                var p = battery;
                SystemStatus.Sound v = null;
                await Task.Run(() =>
                {
                    v = SystemStatus.ReadSound();
                    if (!all) return;
                    w = SystemStatus.ReadWifi();
                    b = SystemStatus.ReadBluetooth();
                    p = SystemStatus.ReadBattery();
                });
                if (set == soundSet) sound = v;
                wifi = w;
                bluetooth = b;
                battery = p;
                ShowStatus();
            }
            catch (Exception) { } // the corner keeps what it showed and asks again in a second
            finally { statusBusy = false; }
        }

        void ShowStatus()
        {
            ShowRadio("Wifi", "wifi", "Wi-Fi", wifi);
            ShowRadio("Bluetooth", "bluetooth", "Bluetooth", bluetooth);

            var button = Get<Button>("SoundLevel");
            Show("SoundLevel", sound != null);
            if (sound != null)
            {
                bool silent = sound.Muted || sound.Volume == 0;
                Get<LineIcon>("SoundIcon").Kind = silent ? "muted" : sound.Volume < 50 ? "quiet" : "loud";
                Text("SoundText", sound.Volume + "%");
                Get<TextBlock>("SoundText").Opacity = sound.Muted ? 0.5 : 1;
                Tell(button, sound.Muted ? L.F("Volume: {0}%, muted", sound.Volume) : L.F("Volume: {0}%", sound.Volume));
            }

            var pad = Pad.Power;
            Show("PadPower", pad != null);
            if (pad != null)
            {
                var icon = Get<BatteryIcon>("PadBattery");
                icon.Cells = pad.Percent < 0 ? 3 : 0;
                icon.Level = pad.Percent < 0 ? pad.Level / 3.0 : pad.Percent / 100.0;
                icon.Charging = pad.Charging;
                Show("PadPowerText", pad.Percent >= 0);
                Text("PadPowerText", pad.Percent + "%");
                var amount = pad.Percent >= 0 ? pad.Percent + "%" : L.T(new[] { "empty", "low", "medium", "full" }[pad.Level]);
                Tell(Get<FrameworkElement>("PadPower"), pad.Charging ? L.F("Controller battery: {0}, charging", amount) : L.F("Controller battery: {0}", amount));
            }

            Show("PcPower", battery != null);
            if (battery != null)
            {
                var icon = Get<BatteryIcon>("PcBattery");
                icon.Level = battery.Percent / 100.0;
                icon.Charging = battery.Charging;
                Text("PcPowerText", battery.Percent + "%");
                Tell(Get<FrameworkElement>("PcPower"), battery.Charging ? L.F("PC battery: {0}%, plugged in", battery.Percent) : L.F("PC battery: {0}%", battery.Percent));
            }

            var now = DateTime.Now;
            Text("Clock", now.ToString("t", CultureInfo.CurrentCulture)); // as in the taskbar
            Get<TextBlock>("Clock").ToolTip = now.ToString("D", new CultureInfo(L.Thai ? "th-TH" : "en-GB"));
        }

        void ShowRadio(string name, string icon, string label, SystemStatus.Radio state)
        {
            var b = Get<Button>(name);
            if (b.IsKeyboardFocused && state == SystemStatus.Radio.None) Get<Button>("Power").Focus();
            Show(name, state != SystemStatus.Radio.None);
            bool off = state == SystemStatus.Radio.Off;
            Get<LineIcon>(name + "Icon").Kind = off ? icon + "-off" : icon;
            Get<LineIcon>(name + "Icon").Opacity = off || (name == "Wifi" && state == SystemStatus.Radio.On) ? 0.5 : 1;
            Tell(b, label + ": " + L.T(off ? "off" : state == SystemStatus.Radio.Connected ? "connected" : name == "Wifi" ? "not connected" : "on"));
        }

        static void Tell(FrameworkElement e, string text)
        {
            if (e.ToolTip as string == text) return;
            e.ToolTip = text;
            AutomationProperties.SetName(e, text);
        }

        void OpenWindowsSettings(string page)
        {
            WithDesktop(() =>
            {
                try { using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { } }
                catch (Exception ex) { SetStatus(L.F("Windows could not do that: {0}", ex.Message)); }
            });
        }

        // ---------- volume ----------

        void ChangeSound(int volume, bool muted)
        {
            soundSet++;
            var now = SystemStatus.SetSound(volume, muted);
            if (now != null) sound = now;
            ShowStatus();
        }

        // turning it up or down is also meant to be heard
        void StepSound(int by) { if (sound != null) ChangeSound(sound.Volume + by, false); }

        void OpenSound()
        {
            if (sound == null) return;
            var menu = MenuAbove(Get<Button>("SoundLevel"));
            var amount = new TextBlock { FontSize = 14 };
            var title = new DockPanel();
            DockPanel.SetDock(amount, Dock.Right);
            title.Children.Add(amount);
            title.Children.Add(new TextBlock { Text = L.T("Windows volume") });
            var slider = new Slider { Width = 240, Maximum = 100, Focusable = false, IsMoveToPointEnabled = true, Margin = new Thickness(0, 6, 0, 0) };
            var body = new StackPanel();
            body.Children.Add(title);
            body.Children.Add(slider);
            var level = new MenuItem { Header = body, StaysOpenOnClick = true };
            var mute = new MenuItem { Header = L.T("Mute"), StaysOpenOnClick = true };
            menu.Items.Add(level);
            menu.Items.Add(mute);

            bool filling = false;
            Action fill = () =>
            {
                if (sound == null) { menu.IsOpen = false; return; }
                filling = true;
                if (!slider.IsMouseCaptureWithin) slider.Value = sound.Volume;
                filling = false;
                amount.Text = sound.Volume + "%";
                mute.IsChecked = sound.Muted;
                AutomationProperties.SetName(level, L.F("Volume: {0}%", sound.Volume));
            };
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            settle.Tick += (s, e) => { settle.Stop(); Sounds.Play(Sfx.Click); }; // one sample once it rests
            Action<int> step = by => { StepSound(by); fill(); settle.Stop(); settle.Start(); };
            slider.ValueChanged += (s, e) =>
            {
                if (filling) return;
                ChangeSound((int)Math.Round(slider.Value), false);
                fill();
                settle.Stop();
                settle.Start();
            };
            level.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Left && e.Key != Key.Right) return;
                e.Handled = true;
                step(e.Key == Key.Right ? 5 : -5);
            };
            menu.PreviewMouseWheel += (s, e) => { e.Handled = true; step(e.Delta > 0 ? 2 : -2); };
            mute.Click += (s, e) => { if (sound != null) ChangeSound(sound.Volume, !sound.Muted); fill(); };

            EventHandler follow = (s, e) => fill(); // the keys of the keyboard change it as well
            statusTimer.Tick += follow;
            menu.Closed += (s, e) => { statusTimer.Tick -= follow; settle.Stop(); };
            fill();
            OpenAbove(menu, device != Device.Mouse);
        }

        // ---------- menus that open upwards, in line with the right side of their button ----------

        ContextMenu MenuAbove(Button anchor)
        {
            return new ContextMenu
            {
                PlacementTarget = anchor, Placement = PlacementMode.Custom,
                CustomPopupPlacementCallback = (size, target, offset) => new[] { new CustomPopupPlacement(new Point(target.Width - size.Width, -size.Height - 8), PopupPrimaryAxis.Vertical) }
            };
        }

        void OpenAbove(ContextMenu menu, bool pick)
        {
            menu.IsOpen = true;
            if (pick) win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => { if (Keyboard.FocusedElement is ContextMenu) SendKey(Key.Down); }));
        }

        // ---------- moving through the corner ----------

        bool InStatus { get { return Get<UIElement>("StatusBar").IsKeyboardFocusWithin; } }

        // from the end of a page, or of the list on the left
        bool FocusStatus()
        {
            var from = Keyboard.FocusedElement;
            SendKey(Key.F24); // see FocusView
            var first = Get<Panel>("StatusBar").Children.OfType<Button>().FirstOrDefault(b => b.IsVisible && b.Name == "SoundLevel") ?? Get<Button>("Power");
            if (!first.Focus()) return false;
            statusFrom = from;
            return true;
        }

        // up goes back to where down came from
        void LeaveStatus()
        {
            var back = statusFrom as FrameworkElement;
            statusFrom = null;
            if (back == null || !back.IsVisible || !back.IsEnabled || !back.Focus()) FocusView();
        }
    }

    // A battery lying on its side, in the colour of the text around it. With Cells it shows steps instead of a filled bar.
    public class BatteryIcon : FrameworkElement
    {
        double level;
        bool charging;
        int cells;
        public double Level { get { return level; } set { if (level == value) return; level = value; InvalidateVisual(); } }
        public bool Charging { get { return charging; } set { if (charging == value) return; charging = value; InvalidateVisual(); } }
        public int Cells { get { return cells; } set { if (cells == value) return; cells = value; InvalidateVisual(); } }

        public static readonly DependencyProperty ForegroundProperty = System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(BatteryIcon),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Foreground { get { return (Brush)GetValue(ForegroundProperty); } set { SetValue(ForegroundProperty, value); } }

        static readonly Geometry Bolt = Geometry.Parse("M4.6,0 L0,6 H3 L2,10.5 L6.8,4.2 H3.8 Z");

        public BatteryIcon()
        {
            Width = 24;
            Height = 12;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var ink = Foreground;
            dc.DrawRoundedRectangle(null, new Pen(ink, 1.3), new Rect(0.7, 0.7, 20, 10.6), 3, 3);
            dc.DrawRoundedRectangle(ink, null, new Rect(21.8, 4, 1.8, 4), 0.9, 0.9);
            double part = Math.Max(0, Math.Min(1, Level));
            if (Cells > 0)
            {
                double wide = (15.6 - (Cells - 1) * 1.4) / Cells;
                for (int i = 0; i < (int)Math.Round(part * Cells); i++) dc.DrawRoundedRectangle(ink, null, new Rect(2.9 + i * (wide + 1.4), 2.9, wide, 6.2), 0.8, 0.8);
            }
            else if (part > 0) dc.DrawRoundedRectangle(ink, null, new Rect(2.9, 2.9, Math.Max(1.6, 15.6 * part), 6.2), 1.2, 1.2);
            if (!Charging) return;
            // a rim in the colour of the window keeps the bolt readable on a full bar
            dc.PushTransform(new TranslateTransform(7.3, 0.8));
            var rim = TryFindResource("Bg") as Brush;
            if (rim != null) dc.DrawGeometry(rim, new Pen(rim, 2.4) { LineJoin = PenLineJoin.Round }, Bolt);
            dc.DrawGeometry(ink, null, Bolt);
            dc.Pop();
        }
    }
}
