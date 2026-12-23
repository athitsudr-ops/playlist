using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace EmuLauncher
{
    // Reads achievements from RetroAchievements with the user's own Web API key, which is kept encrypted for this Windows user
    // and sent to that site alone. Only reading: achievements are earned in the emulator, where the user signs in.
    // Everything here blocks; run it in the background.
    static class Retro
    {
        internal const string KeyPage = "https://retroachievements.org/controlpanel.php";
        internal static string Server = "https://retroachievements.org/API/";
        const string Pictures = "https://media.retroachievements.org/Badge/";
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("Playlist.RetroKey");
        static string KeyFile { get { return Path.Combine(Store.DataDir, "retro.key"); } }

        // the site's own numbers for the systems; it has none of the 3DS
        static readonly Dictionary<string, int[]> Consoles = new Dictionary<string, int[]>
        {
            { "gb", new[] { 4, 6 } }, { "gbc", new[] { 6, 4 } }, { "gba", new[] { 5 } }, { "nds", new[] { 18 } }, { "nes", new[] { 7, 81 } },
            { "n64", new[] { 2 } }, { "ps1", new[] { 12 } }, { "ps2", new[] { 21 } }, { "psp", new[] { 41 } }
        };

        public static bool Knows(string system) { return Consoles.ContainsKey(system); }

        public class Title { public int Id, Count; public string Name; public string[] Hashes; }
        public class Answer { public int Id; public List<SteamWeb.Achievement> List = new List<SteamWeb.Achievement>(); }

        // ---------- the account ----------

        public static bool Connected { get { return File.Exists(KeyFile); } }

        public static bool LooksRight(string key) { return Regex.IsMatch(key, "^[0-9A-Za-z]{20,64}$"); }

        // name and key
        static string[] Account()
        {
            try
            {
                var parts = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), Salt, DataProtectionScope.CurrentUser)).Split('\n');
                if (parts.Length == 2) return parts;
            }
            catch (CryptographicException) { }
            throw new InvalidDataException(L.T("The saved key belongs to another Windows user. Disconnect, then enter it again."));
        }

        public static string User() { return Account()[0]; }

        // Kept only if the site accepts it
        public static void Connect(string user, string key)
        {
            var profile = Ask("API_GetUserProfile.php?u=" + Uri.EscapeDataString(user), key) as Dictionary<string, object>;
            var name = Item(profile, "User") as string;
            if (string.IsNullOrEmpty(name)) throw new InvalidDataException(L.T("There is no RetroAchievements user with this name."));
            Directory.CreateDirectory(Store.DataDir);
            File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(name + "\n" + key), Salt, DataProtectionScope.CurrentUser));
        }

        public static void Forget() { File.Delete(KeyFile); }

        // ---------- questions ----------

        static object Ask(string what, string key)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(Server + what + (what.Contains("?") ? "&" : "?") + "y=" + key); // the site takes it in no other way
            r.UserAgent = "playlist-app";
            r.Timeout = r.ReadWriteTimeout = 30000;
            r.AllowAutoRedirect = false; // the key goes to this server and nowhere else
            r.AutomaticDecompression = DecompressionMethods.GZip;
            try
            {
                using (var a = (HttpWebResponse)r.GetResponse())
                using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    if (a.StatusCode != HttpStatusCode.OK) throw new InvalidDataException(L.T("RetroAchievements did not answer as expected."));
                    return Parse(s.ReadToEnd());
                }
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                int code = a == null ? 0 : (int)a.StatusCode;
                if (a != null) a.Close();
                if (code == 401 || code == 403) throw new InvalidDataException(L.T("RetroAchievements did not accept this key. Check it, or copy it again."));
                if (code == 404) throw new InvalidDataException(L.T("There is no RetroAchievements user with this name."));
                if (code == 429) throw new InvalidDataException(L.T("RetroAchievements has had too many questions for now. Try again later."));
                throw;
            }
        }

        static object Parse(string json)
        {
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json); }
            catch (ArgumentException) { throw new InvalidDataException(L.T("RetroAchievements did not answer as expected.")); }
        }

        static object Item(Dictionary<string, object> d, string name)
        {
            object v;
            return d != null && d.TryGetValue(name, out v) ? v : null;
        }

        static int Number(object v)
        {
            int n;
            return v != null && int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        // Every game with achievements of a system. The site asks for this list to be kept, so it is fetched once a week.
        public static List<Title> Titles(string system)
        {
            var all = new List<Title>();
            foreach (var console in Consoles[system])
            {
                var cache = Path.Combine(Store.DataDir, "retro", console + ".json");
                bool have = File.Exists(cache);
                object list = null;
                if (!have || DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) > TimeSpan.FromDays(7))
                    try
                    {
                        list = Ask("API_GetGameList.php?h=1&f=1&i=" + console, Account()[1]);
                        if (!(list is object[])) throw new InvalidDataException(L.T("RetroAchievements did not answer as expected."));
                        Directory.CreateDirectory(Path.GetDirectoryName(cache));
                        File.WriteAllText(cache, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(list), new UTF8Encoding(false));
                    }
                    catch (Exception) { if (!have) throw; list = null; } // an old list is still useful
                if (list == null) list = Parse(File.ReadAllText(cache, Encoding.UTF8));
                foreach (var g in ((IEnumerable)list).OfType<Dictionary<string, object>>())
                {
                    var hashes = Item(g, "Hashes") as IEnumerable;
                    all.Add(new Title
                    {
                        Id = Number(Item(g, "ID")), Count = Number(Item(g, "NumAchievements")), Name = Item(g, "Title") as string ?? "",
                        Hashes = hashes == null ? new string[0] : hashes.OfType<string>().Select(h => h.ToLowerInvariant()).ToArray()
                    });
                }
            }
            return all;
        }

        // The game by its content, or else by its exact name; 0 when neither is certain
        public static int Match(string system, string path, string title)
        {
            var all = Titles(system);
            string hash = null;
            try { hash = Hash(system, path); }
            catch (Exception) { } // a type of file that cannot be looked into: the name may do
            var hit = hash == null ? null : all.FirstOrDefault(t => t.Hashes.Contains(hash));
            if (hit != null) return hit.Id;
            foreach (var name in new[] { title, EmuLauncher.Titles.FromPath(path) }.Distinct())
            {
                var key = Key(name);
                if (key == "") continue;
                // hacks and extra sets carry the name of the game they belong to
                var same = all.Where(t => !t.Name.StartsWith("~") && t.Name.IndexOf("[Subset", StringComparison.OrdinalIgnoreCase) < 0 && t.Name.Split('|').Any(n => Key(n) == key)).Select(t => t.Id).Distinct().ToList();
                if (same.Count == 1) return same[0];
            }
            return 0;
        }

        static string Key(string name) { return string.Concat(Covers.Tokens(name)); }

        // the names most like this one, best first
        public static List<Title> Like(List<Title> all, string text, int count)
        {
            var words = Covers.Tokens(text).Distinct().ToList();
            if (words.Count == 0) return new List<Title>();
            return all.Select(t =>
            {
                var own = Covers.Tokens(t.Name).Distinct().ToList();
                double both = words.Sum(w => own.Contains(w) ? 1 : own.Any(o => o.StartsWith(w)) ? 0.7 : 0);
                return new { Title = t, Score = both == 0 ? 0 : 2 * both / (words.Count + own.Count) - (t.Name.StartsWith("~") || t.Name.Contains("[Subset") ? 0.2 : 0) };
            }).Where(x => x.Score > 0.15).OrderByDescending(x => x.Score).ThenBy(x => x.Title.Name).Take(count).Select(x => x.Title).ToList();
        }

        // id is the game chosen or found before; 0 looks for it first
        public static Answer Look(string system, string path, string title, int id)
        {
            var answer = new Answer { Id = id != 0 ? id : Match(system, path, title) };
            if (answer.Id <= 0) return answer;
            var me = Account();
            var game = Ask("API_GetGameInfoAndUserProgress.php?g=" + answer.Id + "&u=" + Uri.EscapeDataString(me[0]), me[1]) as Dictionary<string, object>;
            var set = Item(game, "Achievements") as Dictionary<string, object>; // an empty set comes as a list
            if (set == null) return answer;
            answer.List = set.Values.OfType<Dictionary<string, object>>().Select(a =>
            {
                var got = Time(Item(a, "DateEarnedHardcore") as string) ?? Time(Item(a, "DateEarned") as string);
                var badge = Convert.ToString(Item(a, "BadgeName"), CultureInfo.InvariantCulture);
                return new
                {
                    Order = Number(Item(a, "DisplayOrder")),
                    One = new SteamWeb.Achievement
                    {
                        Id = Number(Item(a, "ID")).ToString(), Name = Item(a, "Title") as string ?? "", Text = Item(a, "Description") as string ?? "", Done = got != null, Got = got,
                        Picture = Regex.IsMatch(badge ?? "", "^[0-9A-Za-z]{1,20}$") ? badge + (got != null ? ".png" : "_lock.png") : null
                    }
                };
            }).OrderByDescending(a => a.One.Done).ThenByDescending(a => a.One.Got).ThenBy(a => a.Order).Select(a => a.One).ToList();
            return answer;
        }

        static DateTime? Time(string utc)
        {
            DateTime t;
            return utc != null && DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t) ? t.ToLocalTime() : (DateTime?)null;
        }

        public static string PictureFile(string picture)
        {
            var file = Path.Combine(Store.DataDir, "covers", "retro", picture);
            if (File.Exists(file)) return file;
            var data = Covers.Bytes(Pictures + picture);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var part = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(part, data);
            try { File.Move(part, file); }
            catch (IOException) { File.Delete(part); } // two achievements may share a picture
            return file;
        }

        // ---------- which game a file is ----------

        const int MaxFile = 64 << 20; // the site's own limit for programs on discs

        static string Md5(params byte[][] parts)
        {
            using (var md5 = MD5.Create())
            {
                foreach (var p in parts) md5.TransformBlock(p, 0, p.Length, null, 0);
                md5.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(md5.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        // The way RetroAchievements tells games apart, see "Game Identification" in its documentation. Null when the file cannot be read that way.
        internal static string Hash(string system, string path)
        {
            if (path.EndsWith(".pbp", StringComparison.OrdinalIgnoreCase)) return system == "psp" && new FileInfo(path).Length <= MaxFile ? Md5(File.ReadAllBytes(path)) : null;
            if (system == "ps1" || system == "ps2" || system == "psp") return HashDisc(system, path);
            var d = Content(system, path);
            if (d == null || d.Length < 512) return null;
            if (system == "nes" && (Starts(d, "NES\x1a") || Starts(d, "FDS\x1a"))) return Md5(Part(d, 16, d.Length - 16));
            if (system == "n64")
            {
                if (d[0] == 0x37) for (int i = 0; i + 1 < d.Length; i += 2) Swap(d, i, i + 1);
                else if (d[0] == 0x40) for (int i = 0; i + 3 < d.Length; i += 4) { Swap(d, i, i + 3); Swap(d, i + 1, i + 2); }
            }
            if (system == "nds")
            {
                var arm9 = Part(d, BitConverter.ToUInt32(d, 0x20), BitConverter.ToUInt32(d, 0x2C));
                var arm7 = Part(d, BitConverter.ToUInt32(d, 0x30), BitConverter.ToUInt32(d, 0x3C));
                var icon = Part(d, BitConverter.ToUInt32(d, 0x68), 0xA00);
                return arm9 == null || arm7 == null || icon == null ? null : Md5(Part(d, 0, 0x160), arm9, arm7, icon);
            }
            return Md5(d);
        }

        static bool Starts(byte[] d, string text) { return d.Length >= text.Length && Encoding.ASCII.GetString(d, 0, text.Length) == text; }
        static void Swap(byte[] d, int a, int b) { var t = d[a]; d[a] = d[b]; d[b] = t; }

        static byte[] Part(byte[] d, long at, long count)
        {
            if (at < 0 || count < 0 || at + count > d.Length) return null;
            var p = new byte[count];
            Array.Copy(d, at, p, 0, count);
            return p;
        }

        // the game itself, also from inside a .zip
        static byte[] Content(string system, string path)
        {
            const long most = 600L << 20;
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return new FileInfo(path).Length > most ? null : File.ReadAllBytes(path);
            var types = GameSystem.BuiltIn.First(s => s.Id == system).Extensions;
            using (var zip = ZipFile.OpenRead(path))
            {
                var e = zip.Entries.FirstOrDefault(x => types.Contains(Path.GetExtension(x.FullName).ToLowerInvariant()));
                if (e == null || e.Length > most) return null;
                using (var s = e.Open())
                using (var m = new MemoryStream((int)e.Length)) { s.CopyTo(m); return m.ToArray(); }
            }
        }

        static string HashDisc(string system, string path)
        {
            for (int hop = 0; hop < 2 && (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)); hop++)
            {
                path = Scanner.References(path).FirstOrDefault(File.Exists);
                if (path == null) return null;
            }
            using (var disc = new DiscReader(path))
            {
                if (system == "psp")
                {
                    byte[] sfo = disc.ReadFile(@"PSP_GAME\PARAM.SFO", MaxFile), boot = disc.ReadFile(@"PSP_GAME\SYSDIR\EBOOT.BIN", MaxFile);
                    return sfo == null || boot == null ? null : Md5(sfo, boot);
                }
                var cnf = disc.ReadFile("SYSTEM.CNF", 1 << 16);
                string name = system == "ps1" ? "PSX.EXE" : null;
                if (cnf != null)
                {
                    var m = Regex.Match(Encoding.ASCII.GetString(cnf), system == "ps1" ? @"BOOT\s*=\s*cdrom:\\*([^\s;]+)" : @"BOOT2\s*=\s*cdrom0:\\*([^\s;]+)", RegexOptions.IgnoreCase);
                    if (m.Success) name = m.Groups[1].Value;
                }
                var program = name == null ? null : disc.ReadFile(name, MaxFile);
                if (program == null) return null;
                // a PS1 program says itself how long it is, which can differ from the list of files
                if (system == "ps1" && Starts(program, "PS-X EXE")) program = Part(program, 0, Math.Min(program.Length, BitConverter.ToUInt32(program, 28) + 2048L));
                return Md5(Encoding.ASCII.GetBytes(name), program);
            }
        }
    }

    // The RetroAchievements card in the settings and choosing the game by hand. The list itself is the one Steam games have.
    partial class App
    {
        bool askingRetro;
        string retroError;

        void SetUpRetro()
        {
            var box = Get<PasswordBox>("RetroKey");
            Click("RetroConnect", ConnectRetro);
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; ConnectRetro(); } };
            Click("RetroKeyPage", () => OpenPage(Retro.KeyPage));
            Click("RetroForget", ForgetRetro);
            ShowRetro();
        }

        void ShowRetro()
        {
            bool on = Retro.Connected;
            Show("RetroKeyRow", !on);
            Show("RetroOnRow", on);
            Get<Button>("RetroConnect").IsEnabled = !askingRetro;
            if (on)
                try { Text("RetroWho", L.F("Connected as {0}.", Retro.User())); }
                catch (Exception ex) { Text("RetroWho", ex.Message); }
            var text = askingRetro ? L.T("Asking RetroAchievements...") : retroError;
            Text("RetroSays", text ?? "");
            Show("RetroSays", text != null);
        }

        async void ConnectRetro()
        {
            if (askingRetro) return;
            var box = Get<PasswordBox>("RetroKey");
            string user = Get<TextBox>("RetroUser").Text.Trim(), key = box.Password.Trim();
            if (user == "" || !Retro.LooksRight(key))
            {
                Sounds.Play(Sfx.Warn);
                retroError = L.T(user == "" ? "Enter your RetroAchievements user name." : "That does not look like a Web API key. Copy it from the settings page of RetroAchievements.");
                ShowRetro();
                if (user == "") Get<TextBox>("RetroUser").Focus(); else box.Focus();
                return;
            }
            askingRetro = true;
            retroError = null;
            ShowRetro();
            try
            {
                await Task.Run(() => Retro.Connect(user, key));
                box.Clear();
                Sounds.Play(Sfx.Success);
            }
            catch (Exception ex)
            {
                retroError = L.F("RetroAchievements: {0}", ex.Message);
                Sounds.Play(Sfx.Warn);
            }
            askingRetro = false;
            ShowRetro();
            if (Retro.Connected) Get<Button>("RetroForget").Focus();
        }

        void ForgetRetro()
        {
            if (!Ask(L.T("Disconnect RetroAchievements?"), L.T("The key is deleted from this PC. Your achievements stay in your account."), L.T("Disconnect"), L.T("Cancel"))) return;
            try { Retro.Forget(); }
            catch (Exception ex) { SetStatus(L.F("The key could not be deleted: {0}", ex.Message)); return; }
            retroError = null;
            foreach (var g in data.Games.Where(g => !g.IsSteam)) ForgetTrophies(g);
            ShowRetro();
            Get<TextBox>("RetroUser").Focus();
        }

        // The games of this system on the site, best match first; typing narrows them down.
        async void ChooseRetro(Game g)
        {
            List<Retro.Title> all;
            SetStatus(L.T("Asking RetroAchievements..."));
            try { all = await Task.Run(() => Retro.Titles(g.SystemId)); }
            catch (Exception ex) { SetStatus(L.F("RetroAchievements: {0}", ex.Message)); return; }
            SetStatus(null);
            if (!win.IsActive || running != null) return;

            var title = L.T("Choose the game on RetroAchievements");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black, TextWrapping = TextWrapping.Wrap });
            var box = new TextBox { Text = g.Title, FontSize = 15, Margin = new Thickness(0, 14, 0, 14) };
            AutomationProperties.SetName(box, title);
            panel.Children.Add(box);
            var rows = new StackPanel { MinHeight = 200 };
            int picked = 0;
            Window dlg = null;
            Action fill = () =>
            {
                rows.Children.Clear();
                foreach (var t in Retro.Like(all, box.Text, 6))
                {
                    int id = t.Id;
                    var b = new Button { Content = new TextBlock { Text = t.Name + " · " + L.F("{0} achievements", t.Count), TextTrimming = TextTrimming.CharacterEllipsis }, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
                    AutomationProperties.SetName(b, t.Name);
                    b.Click += (s, e) => { picked = id; dlg.DialogResult = true; };
                    rows.Children.Add(b);
                }
                if (rows.Children.Count == 0) rows.Children.Add(new TextBlock { Text = L.T("No game with a name like this has achievements."), Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap });
            };
            box.TextChanged += (s, e) => fill();
            panel.Children.Add(rows);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var none = new Button { Content = L.T("None of these"), Margin = new Thickness(0, 0, 8, 0) };
            none.Click += (s, e) => { picked = -1; dlg.DialogResult = true; };
            row.Children.Add(none);
            row.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true });
            panel.Children.Add(row);
            dlg = Dialog(title, panel, 560);
            fill();
            dlg.Loaded += (s, e) => { var first = rows.Children[0] as Button; if (first != null) first.Focus(); else { box.Focus(); box.SelectAll(); } };
            if (dlg.ShowDialog() != true || picked == 0) return;
            g.RetroId = picked;
            ForgetTrophies(g);
            Save();
            if (picked > 0) ShowAchievements(g); else ShowTrophies();
        }
    }
}
