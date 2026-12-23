using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EmuLauncher
{
    // Installing Steam games from here: where to, and how far it is. Steam works in the background, see SteamInstall.
    public partial class App
    {
        readonly HashSet<Game> installing = new HashSet<Game>();
        readonly DispatcherTimer installTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        readonly Dictionary<Game, SteamInstall.Progress> progress = new Dictionary<Game, SteamInstall.Progress>();
        Game finished; // the last one that was installed, shown until it is pressed
        Game entering; // Steam is being asked to take this one, and may be opening again for it
        bool lookingAtInstalls;

        static string SteamId(Game g) { return g.Path.Substring(Steam.Scheme.Length); }

        async void InstallSteam(Game g)
        {
            if (g.Installing) { ShowInstall(g); return; }
            Sounds.Play(Sfx.Click);
            SteamInstall.Info info = null;
            List<SteamInstall.Target> targets = null;
            var id = SteamId(g);
            try
            {
                await Task.Run(() => { info = SteamInstall.Look(id); targets = SteamInstall.Targets(); });
            }
            catch (Exception) { info = null; } // then Steam's own window does it
            if (info == null || targets == null || targets.Count == 0) { AskSteamWindow(g, L.T("Steam has not stored enough about this game on this PC to install it from here.")); return; }
            if (info.Agreement) { AskSteamWindow(g, L.T("This game has a licence agreement that you have to read and accept yourself. Only Steam's own window can show it.")); return; }
            var folder = ChooseTarget(g, info, targets);
            if (folder == null || entering != null) return;

            entering = g;
            g.InstallText = L.T("Preparing");
            g.InstallPercent = -1;
            finished = null;
            installing.Add(g);
            Moved(g);
            SetStatus(L.F("Steam is getting ready to install {0} in the background.", g.Title));
            var answer = SteamInstall.Answer.Refused;
            string wrong = null;
            try { answer = await Task.Run(() => SteamInstall.Begin(id, g.Title, info, folder)); }
            catch (Exception ex) { wrong = L.F("The install could not start: {0}", ex.Message); }
            entering = null;
            if (answer == SteamInstall.Answer.Taken)
            {
                SetStatus(L.F("Steam is installing {0} in the background. You can go on playing.", g.Title));
                LookAtInstalls();
                return;
            }
            installing.Remove(g);
            g.InstallText = null;
            Moved(g);
            Sounds.Play(Sfx.Warn);
            AskSteamWindow(g, wrong ?? L.T(answer == SteamInstall.Answer.SignedOut ? "Nobody is signed in to Steam. Sign in there first."
                : answer == SteamInstall.Answer.Busy ? "Steam has to open again before it takes a new game, but a game is running or being downloaded. Try again later."
                : "Steam did not take the game."));
        }

        // the way out: Steam's own window, which asks where to put the game
        void AskSteamWindow(Game g, string why)
        {
            if (!Ask(L.F("Install {0} in Steam's window?", g.Title), why, L.T("Open Steam"), L.T("Cancel"))) return;
            if (!OpenSteam("steam://install/" + SteamId(g))) return;
            SetStatus(L.F("Continue in Steam to install {0}. It can be played here once Steam is done.", g.Title));
            installing.Add(g);
            installTimer.Start();
        }

        bool OpenSteam(string address)
        {
            try { Process.Start(new ProcessStartInfo(Steam.Exe, address) { UseShellExecute = false }).Dispose(); return true; }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", "Steam", ex.Message)); return false; }
        }

        void ShowInstall(Game g)
        {
            if (Ask(g.Title, g.InstallText + "\n" + L.T("Pausing, going on and cancelling are done in Steam's list of downloads."), L.T("Open Steam's downloads"), L.T("Close"))) OpenSteam("steam://open/downloads");
        }

        // The Steam libraries with their free room. Null when cancelled.
        string ChooseTarget(Game g, SteamInstall.Info info, List<SteamInstall.Target> targets)
        {
            string result = null;
            var soft = (Brush)win.FindResource("Soft");
            var title = L.F("Where should {0} go?", g.Title);
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock
            {
                Text = (info.Size > 0 ? L.F("Needs about {0}.", SizeText(info.Size)) + " " : "") + L.T("Steam installs it in the background and may open again for that, without its window."),
                Foreground = soft, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 10, 0, 12)
            });
            var rows = new StackPanel { Margin = new Thickness(4, 4, 14, 4) };
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = Math.Max(160, win.ActualHeight - 380), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            panel.Children.Add(new TextBlock { Text = L.T("For another place, add it in Steam under Settings, Storage. It is then listed here."), Foreground = soft, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            var cancel = new Button { Content = L.T("Cancel"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            panel.Children.Add(cancel);
            var dlg = Dialog(title, panel, 620);
            Button first = null;
            var most = targets.OrderByDescending(t => t.Free).First();
            foreach (var t in targets)
            {
                var path = t.Path;
                var note = L.F("{0} free", SizeText(t.Free)) + (info.Size > t.Free ? " · " + L.T("may be too small") : "");
                var line = new DockPanel();
                var icon = new LineIcon { Kind = "drive", Width = 20, Height = 20, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(icon, Dock.Left);
                line.Children.Add(icon);
                var side = new TextBlock { Text = note, Foreground = soft, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(side, Dock.Right);
                line.Children.Add(side);
                line.Children.Add(new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Style = (Style)win.FindResource("Plain"), Content = line, Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(b, path + ", " + note);
                b.Click += (s, e) => { result = path; dlg.DialogResult = true; };
                rows.Children.Add(b);
                if (t == most) first = b;
            }
            // the arrow keys stay inside the list, so the way to the button is made here
            dlg.PreviewKeyDown += (s, e) =>
            {
                bool last = rows.Children[rows.Children.Count - 1] == Keyboard.FocusedElement;
                if (e.Key == Key.Down && last) { cancel.Focus(); e.Handled = true; }
                else if (e.Key == Key.Up && cancel.IsFocused) { rows.Children[rows.Children.Count - 1].Focus(); e.Handled = true; }
            };
            dlg.Loaded += (s, e) => { SendKey(Key.F24); first.Focus(); };
            return dlg.ShowDialog() == true ? result : null;
        }

        // ---------- progress ----------

        // what Steam was already installing when the app opened, or was told to in its own window
        async void FindInstalls()
        {
            List<string> ids;
            try { ids = await Task.Run(() => SteamInstall.Unfinished()); }
            catch (Exception) { return; } // the next look finds them
            foreach (var g in data.Games.Where(g => g.IsSteam && g.NotInstalled && ids.Contains(SteamId(g)))) installing.Add(g);
            if (installing.Count > 0) LookAtInstalls();
        }

        static string Say(SteamInstall.Progress p)
        {
            switch (p.Stage)
            {
                case SteamInstall.Stage.Preparing: return L.T("Preparing");
                case SteamInstall.Stage.Waiting: return L.T("Waiting in Steam");
                case SteamInstall.Stage.Downloading: return p.Percent < 0 ? L.T("Installing") : L.F("Installing {0}%", p.Percent);
                case SteamInstall.Stage.Finishing: return L.T("Almost done");
                case SteamInstall.Stage.Paused: return L.T("Install paused");
                case SteamInstall.Stage.Failed: return L.T("Install failed") + (string.IsNullOrEmpty(p.Reason) ? "" : ": " + p.Reason);
                default: return null;
            }
        }

        async void LookAtInstalls()
        {
            if (lookingAtInstalls) return;
            lookingAtInstalls = true;
            installTimer.Stop();
            var games = installing.ToList();
            Dictionary<string, SteamInstall.Progress> found = null;
            try { found = await Task.Run(() => SteamInstall.Watch(games.Select(SteamId).ToList())); }
            catch (Exception) { } // Steam is just writing the file
            lookingAtInstalls = false;
            var done = new List<Game>();
            if (found != null)
                foreach (var g in games)
                {
                    var p = found[SteamId(g)];
                    if (g == entering && p.Stage != SteamInstall.Stage.Done) continue;
                    progress[g] = p;
                    if (p.Stage == SteamInstall.Stage.Done) { done.Add(g); installing.Remove(g); g.InstallText = null; finished = g; finishedGone = false; continue; }
                    var text = Say(p);
                    if (text == g.InstallText) continue; // also a game that Steam's window still asks about
                    if (text == null) installing.Remove(g); // cancelled in Steam
                    bool failed = p.Stage == SteamInstall.Stage.Failed && g.InstallText != null;
                    g.InstallText = text;
                    g.InstallPercent = p.Percent;
                    Moved(g);
                    if (failed) { Sounds.Play(Sfx.Warn); SetStatus(g.Title + ": " + text); }
                }
            if (done.Count > 0)
            {
                SyncSteam();
                SetStatus(L.F("{0} is installed and ready to play.", string.Join(", ", done.Select(g => g.Title))));
                Sounds.Play(Sfx.Success);
            }
            ShowInstallBar();
            if (installing.Count == 0) return;
            installTimer.Interval = TimeSpan.FromSeconds(running == null ? 1.5 : 10); // hardly any work while a game is played
            installTimer.Start();
        }

        // The bar at the bottom of the menu, seen from every page
        void ShowInstallBar()
        {
            var busy = installing.Where(g => g.Installing && g != removing).ToList();
            if (removing != null) busy.Insert(0, removing);
            var at = removing ?? busy.FirstOrDefault(g => progress.ContainsKey(g) && progress[g].Stage == SteamInstall.Stage.Downloading) ?? busy.FirstOrDefault() ?? finished;
            bool had = Get<Button>("InstallNav").IsKeyboardFocused;
            Show("InstallNav", at != null);
            if (at == null) { if (had) FocusSection(); return; }
            SteamInstall.Progress p;
            progress.TryGetValue(at, out p);
            var says = at == finished ? L.T(finishedGone ? "Uninstalled" : "Installed and ready to play") : at.InstallText
                + (at == removing ? removal.Deleting ? " · " + SizeText(removal.Got) + " / " + SizeText(removal.All) : "" : p != null && p.All > 0 && at != entering ? " · " + SizeText(p.Got) + " / " + SizeText(p.All) : "") + (busy.Count > 1 ? " · " + L.F("{0} more waiting", busy.Count - 1) : "");
            Text("InstallTitle", at.Title);
            Text("InstallSays", says);
            Get<InstallBar>("InstallNavBar").Percent = at == finished ? 100 : at.InstallPercent;
            AutomationProperties.SetName(Get<Button>("InstallNav"), at.Title + ", " + says);
        }

        void PressInstall()
        {
            if (removing != null) { SetStatus(L.F("{0} is being removed in the background.", removing.Title)); return; }
            var at = installing.FirstOrDefault(g => g.Installing && g.Title == Get<TextBlock>("InstallTitle").Text);
            if (at != null) { ShowInstall(at); return; }
            at = finished;
            finished = null;
            ShowInstallBar();
            if (at == null) return;
            if (finishedGone) { if (device != Device.Mouse) FocusSection(); return; }
            // on to the game, ready to be played
            Get<RadioButton>("PillHere").IsChecked = true;
            search.Text = "";
            Go("all");
            if (tiles.Items.Contains(at)) tiles.SelectedItem = at;
            if (device != Device.Mouse) FocusSoon();
        }

        // the words about this game have changed
        void Moved(Game g)
        {
            g.Refresh();
            if (GameList && Get<RadioButton>("PillHere").IsChecked == true && tiles.Items.Contains(g) != g.Installing) ShowGames();
            else if (GameList && Selected == g) ShowDetail();
            ShowInstallBar();
        }
    }
}