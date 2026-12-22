using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The Steam account: every owned game in the collection, installing through Steam, and achievements.
    partial class App
    {
        bool asking;
        string accountError;
        DateTime accountAsked;

        void SetUpSteamAccount()
        {
            var box = Get<PasswordBox>("SteamKey");
            Click("SteamConnect", ConnectSteam);
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; ConnectSteam(); } };
            Click("SteamKeyPage", () => OpenPage(SteamWeb.KeyPage));
            Click("SteamForget", ForgetSteam);
            var owned = Get<CheckBox>("SteamOwned");
            owned.IsChecked = data.SteamOwned;
            OnToggle(owned, () =>
            {
                data.SteamOwned = owned.IsChecked == true;
                MarkSteam();
                Save();
                RefreshAll();
                if (data.AutoCovers) FetchSteamArt();
            });
            Click("Trophies", () => ShowAchievements(Selected));
            trophyTimer.Tick += (s, e) => { trophyTimer.Stop(); AskTrophies(); };
            installTimer.Tick += (s, e) => LookForInstalled();
            ShowAccount();
        }

        void ShowAccount()
        {
            bool on = SteamWeb.HasKey;
            Show("SteamKeyRow", !on);
            Show("SteamOnRow", on);
            Get<Button>("SteamConnect").IsEnabled = !asking;
            var text = asking ? L.T("Asking Steam...") : accountError ?? (on ? L.F("Connected. {0} in your account.", L.N(data.Games.Count(g => g.Owned), "game")) : null);
            Text("SteamSays", text ?? "");
            Show("SteamSays", text != null);
        }

        // not installed games are shown only if the account has them and the user wants to see them
        void MarkSteam()
        {
            foreach (var g in data.Games.Where(g => g.IsSteam)) g.Missing = g.NotInstalled && !(g.Owned && data.SteamOwned);
        }

        void ConnectSteam()
        {
            var box = Get<PasswordBox>("SteamKey");
            var key = box.Password.Trim();
            if (asking) return;
            if (!SteamWeb.LooksRight(key))
            {
                Sounds.Play(Sfx.Warn);
                accountError = L.T("A key has 32 letters and numbers. Copy it from the Steam page.");
                ShowAccount();
                box.Focus();
                return;
            }
            SyncAccount(key);
        }

        void ForgetSteam()
        {
            if (!Ask(L.T("Disconnect the Steam account?"), L.T("The key is deleted from this PC. Installed Steam games stay in the collection. To make the key useless everywhere, revoke it on the Steam page too."), L.T("Disconnect"), L.T("Cancel"))) return;
            try { SteamWeb.Forget(); }
            catch (Exception ex) { SetStatus(L.F("The key could not be deleted: {0}", ex.Message)); return; }
            accountError = null;
            trophies.Clear();
            foreach (var g in data.Games) g.Owned = false;
            MarkSteam();
            Save();
            RefreshAll();
            ShowAccount();
        }

        // newKey is one that was just typed in: it is kept only if Steam accepts it. Null for the quiet look with the kept one.
        async void SyncAccount(string newKey)
        {
            if (asking || newKey == null && (!SteamWeb.HasKey || !data.SteamGames || !Steam.Found)) return;
            asking = true;
            accountError = null;
            accountAsked = DateTime.UtcNow;
            ShowAccount();
            List<SteamWeb.Owned> list = null;
            try
            {
                list = await Task.Run(() =>
                {
                    var games = SteamWeb.Games(newKey ?? SteamWeb.Key());
                    if (newKey != null) SteamWeb.Keep(newKey);
                    return games;
                });
            }
            catch (Exception ex) { accountError = L.F("Steam account: {0}", ex.Message); }
            asking = false;
            if (list != null && SteamWeb.HasKey) UseAccount(list);
            if (newKey != null)
            {
                if (list != null) Get<PasswordBox>("SteamKey").Clear();
                Sounds.Play(list != null ? Sfx.Success : Sfx.Warn);
            }
            ShowAccount();
        }

        void UseAccount(List<SteamWeb.Owned> list)
        {
            var old = data.Games.Where(g => g.IsSteam).ToDictionary(g => g.Path);
            foreach (var g in old.Values) g.Owned = false;
            foreach (var o in list)
            {
                var path = Steam.Scheme + o.Id;
                Game g;
                if (!old.TryGetValue(path, out g)) data.Games.Add(old[path] = g = new Game { Path = path, SystemId = "steam", Title = o.Name, NotInstalled = true });
                g.Owned = true;
                if (o.LastPlayed != null && (g.LastPlayed == null || o.LastPlayed > g.LastPlayed)) g.LastPlayed = o.LastPlayed;
                g.PlaySeconds = Math.Max(g.PlaySeconds, o.Seconds); // the account counts every PC
                if (!g.NoAutoCover && (g.CoverPath == null || !File.Exists(g.CoverPath))) g.CoverPath = o.Cover;
                g.Refresh();
            }
            MarkSteam();
            Save();
            RefreshAll();
            if (data.AutoCovers) FetchSteamArt();
        }

        // ---------- installing ----------

        readonly HashSet<Game> installing = new HashSet<Game>();
        readonly DispatcherTimer installTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };

        // Steam asks where to put the game and downloads it; this only notices when it is done.
        void InstallSteam(Game g)
        {
            try { Process.Start(new ProcessStartInfo(Steam.Exe, "steam://install/" + g.Path.Substring(Steam.Scheme.Length)) { UseShellExecute = false }).Dispose(); }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", "Steam", ex.Message)); return; }
            Sounds.Play(Sfx.Click);
            SetStatus(L.F("Continue in Steam to install {0}. It can be played here once Steam is done.", g.Title));
            installing.Add(g);
            installTimer.Start();
        }

        async void LookForInstalled()
        {
            installTimer.Stop();
            var waiting = installing.ToList();
            List<Game> done;
            try { done = await Task.Run(() => waiting.Where(g => Steam.IsInstalled(g.Path.Substring(Steam.Scheme.Length))).ToList()); }
            catch (Exception) { done = new List<Game>(); } // Steam is just writing the file
            foreach (var g in done) installing.Remove(g);
            if (done.Count > 0)
            {
                SyncSteam();
                SetStatus(L.F("{0} is installed and ready to play.", string.Join(", ", done.Select(g => g.Title))));
                Sounds.Play(Sfx.Success);
            }
            if (installing.Count > 0) installTimer.Start();
        }

        // ---------- achievements ----------

        class Trophy { public List<SteamWeb.Achievement> List; public DateTime At; }
        readonly Dictionary<string, Trophy> trophies = new Dictionary<string, Trophy>();
        readonly DispatcherTimer trophyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) }; // not for every cover that flies by

        static string TrophyKey(Game g) { return g.Path + (L.Thai ? "|th" : "|en"); }

        Game TrophyGame { get { return view == "home" ? hero : view == "settings" ? null : Selected; } }

        // The count for the game in front. Steam is asked only after it has stayed there for a moment.
        void ShowTrophies()
        {
            trophyTimer.Stop();
            var g = TrophyGame;
            Trophy t = null;
            bool can = g != null && g.IsSteam && SteamWeb.HasKey;
            if (can) trophies.TryGetValue(TrophyKey(g), out t);
            bool any = t != null && t.List != null && t.List.Count > 0;
            var count = any ? t.List.Count(a => a.Done) + "/" + t.List.Count : "";
            Show("Trophies", any && view != "home");
            Get<Button>("Trophies").Content = L.F("Achievements {0}", count);
            Show("StatTrophyRow", any && view == "home");
            Text("StatTrophies", count);
            // an answer lasts half an hour; after a failure the next try waits five minutes
            if (can && (t == null || DateTime.UtcNow - t.At > TimeSpan.FromMinutes(t.List == null ? 5 : 30))) trophyTimer.Start();
        }

        async void AskTrophies()
        {
            var g = TrophyGame;
            if (g == null || !g.IsSteam) return;
            var name = TrophyKey(g);
            bool thai = L.Thai;
            var id = g.Path.Substring(Steam.Scheme.Length);
            Trophy t;
            if (!trophies.TryGetValue(name, out t)) trophies[name] = t = new Trophy();
            t.At = DateTime.UtcNow;
            try { t.List = await Task.Run(() => SteamWeb.Achievements(SteamWeb.Key(), id, thai)); }
            catch (Exception) { return; } // offline: the game page works without them
            if (TrophyGame == g) ShowTrophies();
        }

        async void ShowAchievements(Game g)
        {
            if (g == null) return;
            Trophy t;
            trophies.TryGetValue(TrophyKey(g), out t);
            var list = t == null ? null : t.List;
            if (list == null)
            {
                bool thai = L.Thai;
                var name = TrophyKey(g);
                try { list = await Task.Run(() => SteamWeb.Achievements(SteamWeb.Key(), g.Path.Substring(Steam.Scheme.Length), thai)); }
                catch (Exception ex) { SetStatus(L.F("The achievements could not be read: {0}", ex.Message)); return; }
                trophies[name] = new Trophy { List = list, At = DateTime.UtcNow };
                ShowTrophies();
            }
            if (list.Count == 0) { SetStatus(L.F("Steam shows no achievements for {0}.", g.Title)); return; }

            var soft = (Brush)win.FindResource("Soft");
            var edge = (Brush)win.FindResource("Line");
            int done = list.Count(a => a.Done);
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = g.Title, FontSize = 20, FontWeight = FontWeights.Black, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(new TextBlock { Text = L.F("{0} of {1} achievements", done, list.Count) + " · " + done * 100 / list.Count + "%", Foreground = soft, Margin = new Thickness(0, 6, 0, 12) });
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 0, 0, 12) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(list.Count - done, GridUnitType.Star) });
            var back = new Border { Background = edge, CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(back, 2);
            bar.Children.Add(back);
            bar.Children.Add(new Border { Background = (Brush)win.FindResource("Ink"), CornerRadius = new CornerRadius(2) });
            panel.Children.Add(bar);
            var frames = new Dictionary<SteamWeb.Achievement, Border>();
            var rows = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            foreach (var a in list)
            {
                var line = new DockPanel();
                var picture = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Background = (Brush)win.FindResource("Fill"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(picture, Dock.Left);
                line.Children.Add(picture);
                frames[a] = picture;
                var when = new TextBlock { Text = a.Done ? a.Got == null ? L.T("Done") : Format.Ago(a.Got.Value) : L.T("Not yet"), Foreground = a.Done ? (Brush)win.FindResource("Ink") : soft, FontSize = 12, Margin = new Thickness(14, 2, 0, 0) };
                DockPanel.SetDock(when, Dock.Right);
                line.Children.Add(when);
                var words = new StackPanel();
                words.Children.Add(new TextBlock { Text = a.Name, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Foreground = a.Done ? (Brush)win.FindResource("Ink") : soft });
                if (a.Text.Length > 0) words.Children.Add(new TextBlock { Text = a.Text, Foreground = soft, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                line.Children.Add(words);
                rows.Children.Add(new Border { BorderBrush = edge, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = line });
            }
            var scroll = new ScrollViewer { Content = rows, MaxHeight = Math.Max(200, Math.Min(460, win.ActualHeight - 260)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true, FocusVisualStyle = null };
            AutomationProperties.SetName(scroll, L.F("{0} of {1} achievements", done, list.Count));
            panel.Children.Add(scroll);
            var close = new Button { Content = L.T("Close"), IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Style = (Style)win.FindResource("Primary") };
            panel.Children.Add(close);
            var dlg = Dialog(g.Title, panel, 560);
            dlg.Loaded += (s, e) => scroll.Focus(); // so that up and down scroll at once
            bool open = true;
            dlg.Closed += (s, e) => open = false;
            ShowPictures(g.Path.Substring(Steam.Scheme.Length), list, frames, () => open);
            dlg.ShowDialog();
        }

        // Puts the pictures into the open list from the top down, a few at a time. Without them the list still reads fine.
        async void ShowPictures(string id, List<SteamWeb.Achievement> list, Dictionary<SteamWeb.Achievement, Border> frames, Func<bool> open)
        {
            try
            {
                if (list.All(a => a.Picture == null)) await Task.Run(() => SteamWeb.FindPictures(SteamWeb.Key(), id, list));
                var left = new Queue<SteamWeb.Achievement>(list.Where(a => a.Picture != null));
                Func<Task> work = async () =>
                {
                    while (left.Count > 0 && open())
                    {
                        var a = left.Dequeue();
                        try
                        {
                            var made = await Task.Run(() =>
                            {
                                var b = new BitmapImage();
                                b.BeginInit();
                                b.CacheOption = BitmapCacheOption.OnLoad;
                                b.DecodePixelWidth = 88;
                                b.UriSource = new Uri(SteamWeb.PictureFile(a.Picture));
                                b.EndInit();
                                b.Freeze();
                                return b;
                            });
                            frames[a].Background = new ImageBrush(made) { Stretch = Stretch.UniformToFill };
                        }
                        catch (Exception) { } // this one stays empty
                    }
                };
                await Task.WhenAll(work(), work(), work(), work());
            }
            catch (Exception) { } // offline
        }
    }
}
