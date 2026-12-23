using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
    // The library, covers chosen by hand and the saves of the emulators, together in one .zip.
    // Keys, BIOS files, browser data and Steam's own saves are never part of it. Everything here blocks; run it in the background.
    static class Backup
    {
        public const int Keep = 10;
        const string Library = "library.json", Saves = "saves/", Covers = "covers/";
        static readonly Regex Named = new Regex(@"^Playlist (\d{4}-\d\d-\d\d \d\d-\d\d-\d\d)( before restore)?\.zip$");
        static readonly Regex OwnCover = new Regex(@"^[0-9a-f]{32}\.(png|jpg|jpeg|webp|bmp)$", RegexOptions.IgnoreCase);
        static readonly Regex BesideGame = new Regex(@"^\.(sav|srm|rtc|ss\d|ml\d)$", RegexOptions.IgnoreCase);
        static readonly string[] SaveBeside = { "gb", "gbc", "gba", "nds" };

        public static string DefaultFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Playlist Backup"); } }

        // What a backup needs to know, copied on the app's own thread
        public class Plan
        {
            public string Folder, Json;
            public List<string> Games = new List<string>();
            public Dictionary<string, string> Programs = new Dictionary<string, string>(); // emulator id to program file

            public static Plan Of(LibraryData data, string folder)
            {
                var p = new Plan { Folder = folder, Json = Store.Write(data) };
                p.Games.AddRange(data.Games.Where(g => SaveBeside.Contains(g.SystemId)).Select(g => g.Path));
                foreach (var e in data.Emulators) if (e.Value != null && !string.IsNullOrEmpty(e.Value.Path)) p.Programs[e.Key] = e.Value.Path;
                return p;
            }
        }

        public class Entry
        {
            public string File;
            public DateTime When;
            public long Size;
            public bool BeforeRestore;
        }

        public class Outcome
        {
            public bool Made;     // false when nothing had changed
            public int Files;
            public List<string> Failed = new List<string>();
        }

        // ---------- where the saves are ----------

        class Place
        {
            public string Key, Dir;
            public Func<string, bool> Takes; // by the path inside the folder; null takes everything
        }

        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

        static string RomKey(string dir)
        {
            using (var sha = SHA1.Create()) return "games-" + Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(dir.TrimEnd('\\').ToLowerInvariant()))).Substring(0, 10);
        }

        static string Setting(string file, string section, string key)
        {
            if (!File.Exists(file)) return null;
            string now = "";
            foreach (var raw in File.ReadAllLines(file))
            {
                var line = raw.Trim();
                if (line.StartsWith("[")) { now = line.Trim('[', ']'); continue; }
                int at = line.IndexOf('=');
                if (at < 0 || section != null && now != section || line.Substring(0, at).Trim() != key) continue;
                var value = line.Substring(at + 1).Trim().Trim('"', '\'');
                return value == "" ? null : value;
            }
            return null;
        }

        static List<Place> Places(Plan plan)
        {
            var list = new List<Place>();
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Func<string, string> home = id => { string exe; return plan.Programs.TryGetValue(id, out exe) ? Path.GetDirectoryName(exe) : null; };
            Action<string, string, Func<string, bool>> add = (key, dir, takes) =>
            {
                if (dir != null && !list.Any(p => p.Key == key || takes == null && p.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase))) list.Add(new Place { Key = key, Dir = dir.TrimEnd('\\'), Takes = takes });
            };

            // mGBA and melonDS write next to the game, under its name, unless told otherwise
            var names = new HashSet<string>(plan.Games.Select(g => Path.GetFileNameWithoutExtension(g)), StringComparer.OrdinalIgnoreCase);
            Func<string, bool> named = rel => rel.IndexOf('\\') < 0 && BesideGame.IsMatch(Path.GetExtension(rel)) && names.Contains(Path.GetFileNameWithoutExtension(rel));
            foreach (var dir in plan.Games.Select(g => Path.GetDirectoryName(g)).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase)) add(RomKey(dir), dir, named);
            var mgba = home("mgba");
            if (mgba != null)
            {
                var ini = Path.Combine(File.Exists(Path.Combine(mgba, "portable.ini")) ? mgba : Path.Combine(roaming, "mGBA"), "config.ini");
                add("mgba-saves", Setting(ini, null, "savegamePath"), named);
                add("mgba-states", Setting(ini, null, "savestatePath"), named);
            }
            var melon = home("melonds");
            if (melon != null)
            {
                var toml = new[] { Path.Combine(melon, "melonDS.toml"), Path.Combine(roaming, @"melonDS\melonDS.toml") }.FirstOrDefault(File.Exists);
                if (toml != null)
                {
                    add("melonds-saves", Folder(melon, Setting(toml, "Instance0", "SaveFilePath")), named);
                    add("melonds-states", Folder(melon, Setting(toml, "Instance0", "SavestatePath")), named);
                }
            }

            var duck = home("duckstation");
            if (duck != null)
            {
                var root = File.Exists(Path.Combine(duck, "portable.txt")) || File.Exists(Path.Combine(duck, "settings.ini")) ? duck
                    : File.Exists(Path.Combine(docs, @"DuckStation\settings.ini")) && !File.Exists(Path.Combine(local, @"DuckStation\settings.ini")) ? Path.Combine(docs, "DuckStation") : Path.Combine(local, "DuckStation");
                var ini = Path.Combine(root, "settings.ini");
                add("duckstation-cards", Folder(root, Setting(ini, "MemoryCards", "Directory") ?? "memcards"), null);
                add("duckstation-states", Folder(root, Setting(ini, "Folders", "SaveStates") ?? "savestates"), null);
            }
            var ps2 = home("pcsx2");
            if (ps2 != null)
            {
                var root = File.Exists(Path.Combine(ps2, "portable.ini")) || File.Exists(Path.Combine(ps2, "portable.txt")) ? ps2 : Path.Combine(docs, "PCSX2");
                var ini = Path.Combine(root, @"inis\PCSX2.ini");
                add("pcsx2-cards", Folder(root, Setting(ini, "Folders", "MemoryCards") ?? "memcards"), null);
                add("pcsx2-states", Folder(root, Setting(ini, "Folders", "Savestates") ?? "sstates"), null);
            }
            var nes = home("mesen");
            if (nes != null)
            {
                var root = File.Exists(Path.Combine(nes, "settings.json")) ? nes : Path.Combine(docs, "Mesen2");
                add("mesen-saves", MesenFolder(root, "SaveData") ?? Path.Combine(root, "Saves"), null);
                add("mesen-states", MesenFolder(root, "SaveState") ?? Path.Combine(root, "SaveStates"), null);
            }
            var n64 = home("n64");
            if (n64 != null)
            {
                add("n64", Path.Combine(n64, "Save"), null); // Project64, and RMG when it is portable
                add("rmg", new[] { Path.Combine(local, @"RMG\Save"), Path.Combine(roaming, @"RMG\Save") }.FirstOrDefault(Directory.Exists), null);
            }
            var psp = home("ppsspp");
            if (psp != null)
            {
                var root = Directory.Exists(Path.Combine(psp, @"memstick\PSP")) ? Path.Combine(psp, @"memstick\PSP") : Path.Combine(docs, @"PPSSPP\PSP");
                add("ppsspp-saves", Path.Combine(root, "SAVEDATA"), null);
                add("ppsspp-states", Path.Combine(root, "PPSSPP_STATE"), null);
            }
            var three = home("azahar");
            if (three != null)
            {
                var root = Directory.Exists(Path.Combine(three, "user")) ? Path.Combine(three, "user") : Path.Combine(roaming, "Azahar");
                // installed games lie among the saves and are far too large
                add("azahar-sd", Path.Combine(root, @"sdmc\Nintendo 3DS"), rel => { var r = rel.ToLowerInvariant(); return r.Contains(@"\extdata\") || r.Contains(@"\title\") && r.Contains(@"\data\"); });
                add("azahar-nand", Path.Combine(root, @"nand\data"), null);
                add("azahar-states", Path.Combine(root, "states"), null);
            }
            return list;
        }

        static string Folder(string root, string path) { return path == null ? null : Path.GetFullPath(Path.Combine(root, path)); }

        static string MesenFolder(string root, string what)
        {
            try
            {
                var file = Path.Combine(root, "settings.json");
                if (!File.Exists(file)) return null;
                var all = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(file));
                var set = (Dictionary<string, object>)all["Preferences"];
                var path = set[what + "Folder"] as string;
                return true.Equals(set["Override" + what + "Folder"]) && !string.IsNullOrEmpty(path) ? path : null;
            }
            catch (Exception) { return null; } // another version: its usual folders
        }

        // the paths inside a folder; links are not followed
        static void Walk(string root, string dir, List<string> found, List<string> failed)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir)) found.Add(f.Substring(root.Length + 1));
                foreach (var d in Directory.GetDirectories(dir))
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) Walk(root, d, found, failed);
            }
            catch (IOException) { failed.Add(dir); }
            catch (UnauthorizedAccessException) { failed.Add(dir); }
        }

        class Item { public string Name, File; public long Size; public DateTime Changed; }

        static List<Item> Collect(Plan plan, List<string> failed)
        {
            var items = new List<Item>();
            foreach (var p in Places(plan).Where(p => Directory.Exists(p.Dir)))
            {
                var inside = new List<string>();
                if (p.Key.StartsWith("games-")) // only the folder itself: a game folder can be huge
                    try { inside.AddRange(Directory.GetFiles(p.Dir).Select(f => Path.GetFileName(f))); }
                    catch (IOException) { failed.Add(p.Dir); }
                    catch (UnauthorizedAccessException) { failed.Add(p.Dir); }
                else Walk(p.Dir, p.Dir, inside, failed);
                foreach (var rel in inside.Where(r => p.Takes == null || p.Takes(r)))
                {
                    var f = new FileInfo(Path.Combine(p.Dir, rel));
                    if (f.Exists) items.Add(new Item { Name = Saves + p.Key + "/" + rel.Replace('\\', '/'), File = f.FullName, Size = f.Length, Changed = f.LastWriteTimeUtc });
                }
            }
            return items.OrderBy(i => i.Name, StringComparer.Ordinal).ToList();
        }

        // ---------- making one ----------

        static string Notes { get { return Path.Combine(Store.DataDir, "backup.txt"); } } // what the last one held: list, content, library

        static string HashText(string text) { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(text))); }

        static FileStream Open(string file) { return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan); }

        static string HashFiles(List<Item> items)
        {
            var all = new StringBuilder();
            using (var sha = SHA256.Create())
                foreach (var i in items)
                {
                    string one;
                    try { using (var s = Open(i.File)) one = Hex(sha.ComputeHash(s)); }
                    catch (IOException) { one = "?"; }
                    catch (UnauthorizedAccessException) { one = "?"; }
                    all.Append(i.Name).Append('|').Append(one).Append('\n');
                }
            return HashText(all.ToString());
        }

        public static List<Entry> List(string folder)
        {
            var list = new List<Entry>();
            if (!Directory.Exists(folder)) return list;
            foreach (var f in new DirectoryInfo(folder).GetFiles("Playlist *.zip"))
            {
                var m = Named.Match(f.Name);
                DateTime when;
                if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
                    list.Add(new Entry { File = f.FullName, When = when, Size = f.Length, BeforeRestore = m.Groups[2].Success });
            }
            return list.OrderByDescending(e => e.When).ToList();
        }

        // force: also when nothing has changed. Without it a changed library counts only once a day, changed saves always.
        public static Outcome Make(Plan plan, bool force, bool beforeRestore = false)
        {
            var result = new Outcome();
            var items = Collect(plan, result.Failed);
            var known = List(plan.Folder);
            var notes = File.Exists(Notes) ? File.ReadAllLines(Notes) : new string[0];
            string stat = HashText(plan.Folder + "\n" + string.Join("\n", items.Select(i => i.Name + "|" + i.Size + "|" + i.Changed.Ticks))), library = HashText(plan.Json), content = null;
            bool any = known.Count > 0 && notes.Length == 3;
            if (!force && any)
            {
                bool same = notes[0] == stat;
                if (!same) { content = HashFiles(items); same = content == notes[1]; }
                if (same && (known[0].When.Date >= DateTime.Today || notes[2] == library)) return result;
            }

            Directory.CreateDirectory(plan.Folder);
            foreach (var old in Directory.GetFiles(plan.Folder, "Playlist *.zip.tmp")) // from a run that was cut short
                if (Named.IsMatch(Path.GetFileNameWithoutExtension(old))) File.Delete(old);
            var when = DateTime.Now;
            string dest;
            do
            {
                dest = Path.Combine(plan.Folder, "Playlist " + when.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + (beforeRestore ? " before restore" : "") + ".zip");
                when = when.AddSeconds(1);
            } while (File.Exists(dest));
            var tmp = dest + ".tmp";
            try
            {
                using (var zip = new ZipArchive(File.Create(tmp), ZipArchiveMode.Create))
                {
                    using (var s = zip.CreateEntry(Library).Open())
                    {
                        var text = new UTF8Encoding(false).GetBytes(plan.Json);
                        s.Write(text, 0, text.Length);
                    }
                    var covers = Path.Combine(Store.DataDir, "covers");
                    if (Directory.Exists(covers))
                        foreach (var f in new DirectoryInfo(covers).GetFiles().Where(f => OwnCover.IsMatch(f.Name)))
                            Put(zip, new Item { Name = Covers + f.Name, File = f.FullName, Size = 0, Changed = f.LastWriteTimeUtc }, result);
                    foreach (var i in items) if (Put(zip, i, result)) result.Files++;
                }
                File.Move(tmp, dest);
            }
            catch { try { File.Delete(tmp); } catch (IOException) { } throw; }
            result.Made = true;
            if (beforeRestore) return result; // the one that is about to be restored must not be pushed out

            // a file that could not be read is tried again next time
            if (result.Failed.Count == 0)
            {
                Directory.CreateDirectory(Store.DataDir);
                File.WriteAllLines(Notes, new[] { stat, content ?? HashFiles(items), library });
            }
            else File.Delete(Notes);
            foreach (var old in List(plan.Folder).Skip(Keep))
                try { File.Delete(old.File); }
                catch (IOException) { } // open somewhere: the next backup removes it
                catch (UnauthorizedAccessException) { }
            return result;
        }

        static bool Put(ZipArchive zip, Item i, Outcome result)
        {
            FileStream from;
            try { from = Open(i.File); }
            catch (IOException) { result.Failed.Add(i.File); return false; }
            catch (UnauthorizedAccessException) { result.Failed.Add(i.File); return false; }
            using (from)
            {
                var e = zip.CreateEntry(i.Name, i.Size > 16 << 20 ? CompressionLevel.Fastest : CompressionLevel.Optimal);
                var local = i.Changed.ToLocalTime();
                if (local.Year >= 1980 && local.Year < 2107) e.LastWriteTime = local;
                using (var to = e.Open()) from.CopyTo(to);
            }
            return true;
        }

        // ---------- bringing one back ----------

        // Saves that are not in the backup stay as they are. The library is written last, and only if it can be read.
        public static Outcome Restore(string file, Plan now, bool saves, bool library)
        {
            var result = new Outcome();
            using (var zip = ZipFile.OpenRead(file))
            {
                var entry = zip.GetEntry(Library);
                if (entry == null) throw new InvalidDataException(L.T("This is not a backup made by Playlist."));
                string json;
                using (var s = new StreamReader(entry.Open(), Encoding.UTF8)) json = s.ReadToEnd();
                var then = Store.Read(json);

                var places = Places(now);
                if (library) places = Places(Plan.Of(then, now.Folder)).Concat(places).ToList();
                else places.AddRange(Places(Plan.Of(then, now.Folder)));
                foreach (var e in zip.Entries.Where(e => e.Name != ""))
                {
                    string target = null;
                    if (library && e.FullName.StartsWith(Covers, StringComparison.Ordinal) && OwnCover.IsMatch(e.FullName.Substring(Covers.Length)))
                        target = Path.Combine(Store.DataDir, "covers", e.FullName.Substring(Covers.Length));
                    else if (saves && e.FullName.StartsWith(Saves, StringComparison.Ordinal))
                    {
                        var rest = e.FullName.Substring(Saves.Length);
                        int cut = rest.IndexOf('/');
                        if (cut > 0) target = Target(places, rest.Substring(0, cut), rest.Substring(cut + 1).Replace('/', '\\'));
                        if (target == null) { result.Failed.Add(e.FullName); continue; }
                    }
                    if (target == null) continue;
                    try { Write(e, target); result.Files++; }
                    catch (IOException) { result.Failed.Add(target); }
                    catch (UnauthorizedAccessException) { result.Failed.Add(target); }
                }
                if (library) { Store.Replace(json); result.Files++; }
            }
            result.Made = true;
            return result;
        }

        // Only into the folders the emulators use, and only what a backup would take from there
        static string Target(List<Place> places, string key, string rel)
        {
            var fit = places.Where(p => p.Key == key && (p.Takes == null || p.Takes(rel))).ToList();
            var place = fit.FirstOrDefault(p => Directory.Exists(p.Dir)) ?? fit.FirstOrDefault();
            if (place == null) return null;
            try
            {
                var full = Path.GetFullPath(Path.Combine(place.Dir, rel));
                return full.StartsWith(place.Dir + "\\", StringComparison.OrdinalIgnoreCase) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        static void Write(ZipArchiveEntry e, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var tmp = target + ".restoring";
            try
            {
                using (var from = e.Open())
                using (var to = File.Create(tmp)) from.CopyTo(to);
                File.SetLastWriteTime(tmp, e.LastWriteTime.LocalDateTime);
                if (File.Exists(target)) File.Replace(tmp, target, null);
                else File.Move(tmp, target);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    // The backup card in the settings, and when backups are made by themselves.
    partial class App
    {
        bool backingUp, replaced; // replaced: the library on the disk is a restored one, so this run must not write its own over it
        string backupNote;

        string BackupFolder { get { return string.IsNullOrEmpty(data.BackupFolder) ? Backup.DefaultFolder : data.BackupFolder; } }

        void SetUpBackup()
        {
            var auto = Get<CheckBox>("AutoBackup");
            auto.IsChecked = data.AutoBackup;
            OnToggle(auto, () => { data.AutoBackup = auto.IsChecked == true; Save(); });
            Click("BackupNow", () => RunBackup(true));
            Click("BackupRestore", ChooseBackup);
            Click("BackupOpen", () => OpenFolder(BackupFolder));
            Click("BackupChange", ChangeBackupFolder);
            Get<RadioButton>("SetGeneral").Checked += (s, e) => ShowBackup();
            Get<UIElement>("SettingsView").IsVisibleChanged += (s, e) => { if (Get<UIElement>("SettingsView").IsVisible) ShowBackup(); };
            win.Loaded += (s, e) => BackupSoon(15); // once the app has settled
        }

        // Quietly, a moment later, and never while a game is running: after the next game there is another chance
        async void BackupSoon(int seconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            if (data.AutoBackup && running == null && !replaced) RunBackup(false);
        }

        static string BackupDate(DateTime when) { return when.ToString("d MMM yyyy HH:mm", L.Thai ? new CultureInfo("th-TH") : CultureInfo.InvariantCulture); }
        static string BackupSize(long bytes) { return bytes < 1 << 20 ? L.F("{0} KB", Math.Max(1, bytes >> 10)) : L.F("{0} MB", (bytes / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture)); }

        async void ShowBackup()
        {
            var folder = BackupFolder;
            Text("BackupPath", folder);
            Get<FrameworkElement>("BackupPath").ToolTip = folder;
            Get<Button>("BackupNow").IsEnabled = Get<Button>("BackupRestore").IsEnabled = !backingUp;
            List<Backup.Entry> list;
            try { list = await Task.Run(() => Backup.List(folder)); }
            catch (Exception ex) { Text("BackupText", L.F("The backup folder could not be read: {0}", ex.Message)); return; }
            if (folder != BackupFolder) return;
            Text("BackupText", backingUp ? L.T("Backing up...") : backupNote ?? (list.Count == 0 ? L.T("No backup yet.")
                : L.F("Last backup: {0} · {1} kept, {2}", BackupDate(list[0].When), L.N(list.Count, "backup"), BackupSize(list.Sum(e => e.Size)))));
        }

        async void RunBackup(bool asked)
        {
            if (backingUp) return;
            backingUp = true;
            backupNote = null;
            ShowBackup();
            string say = null;
            try
            {
                var plan = Backup.Plan.Of(data, BackupFolder);
                var r = await Task.Run(() => Backup.Make(plan, asked));
                if (r.Failed.Count > 0) say = backupNote = L.F("The backup was made, but {0} could not be read, for example {1}", L.N(r.Failed.Count, "file"), Path.GetFileName(r.Failed[0]));
                else if (asked) say = L.F("Backup made: the library and {0} of saves.", L.N(r.Files, "file"));
                if (asked) Sounds.Play(r.Failed.Count > 0 ? Sfx.Warn : Sfx.Success);
            }
            catch (Exception ex)
            {
                say = backupNote = L.F("The backup could not be made: {0}", ex.Message);
                if (asked) Sounds.Play(Sfx.Warn);
            }
            backingUp = false;
            ShowBackup();
            if (say != null) SetStatus(say);
        }

        void ChangeBackupFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = L.T("Choose the folder for the backups. Another drive is safer."), SelectedPath = Directory.Exists(BackupFolder) ? BackupFolder : "" })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                var path = d.SelectedPath;
                if (path.Equals(Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase)) path = Path.Combine(path, "Playlist Backup");
                data.BackupFolder = path.Equals(Backup.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? null : path;
            }
            backupNote = null;
            Save();
            ShowBackup();
        }

        void ChooseBackup()
        {
            if (backingUp) return;
            if (running != null) { Sounds.Play(Sfx.Warn); SetStatus(L.T("Close the game first.")); return; }
            List<Backup.Entry> list;
            try { list = Backup.List(BackupFolder); }
            catch (Exception ex) { SetStatus(L.F("The backup folder could not be read: {0}", ex.Message)); return; }
            if (list.Count == 0) { Sounds.Play(Sfx.Warn); SetStatus(L.T("No backup yet.")); return; }

            var title = L.T("Restore a backup");
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Black });
            panel.Children.Add(new TextBlock
            {
                Text = L.T("Choose what to bring back, then a backup. What you have now is backed up first."),
                Foreground = (Brush)win.FindResource("Soft"), TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 10, 0, 14)
            });
            var saves = new CheckBox { Content = L.T("Game saves"), IsChecked = true, HorizontalAlignment = HorizontalAlignment.Left };
            var library = new CheckBox { Content = L.T("Library and settings"), IsChecked = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 16) };
            panel.Children.Add(saves);
            panel.Children.Add(library);
            var rows = new StackPanel();
            Backup.Entry chosen = null;
            Window dlg = null;
            foreach (var e in list)
            {
                var entry = e;
                var b = new Button
                {
                    Content = BackupDate(e.When) + " · " + BackupSize(e.Size) + (e.BeforeRestore ? " · " + L.T("before a restore") : ""),
                    HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 14, 8)
                };
                b.Click += (s, a) => { chosen = entry; dlg.DialogResult = true; };
                rows.Children.Add(b);
            }
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = Math.Max(160, Math.Min(360, win.ActualHeight - 380)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            panel.Children.Add(new Button { Content = L.T("Cancel"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) });
            RoutedEventHandler check = (s, e) => rows.IsEnabled = saves.IsChecked == true || library.IsChecked == true;
            foreach (var box in new[] { saves, library }) { box.Checked += check; box.Unchecked += check; }
            dlg = Dialog(title, panel, 520);
            dlg.Loaded += (s, e) => ((Button)rows.Children[0]).Focus();
            if (dlg.ShowDialog() != true || chosen == null) return;

            bool both = library.IsChecked == true;
            var text = L.F("The backup of {0} replaces what is there now.", BackupDate(chosen.When)) + " " + L.T("Close every emulator first.") + (both ? " " + L.T("Playlist then opens again.") : "");
            if (AskCarefully(L.T("Restore this backup?"), text, L.T("Restore"), L.T("Cancel"))) RestoreBackup(chosen, saves.IsChecked == true, both);
        }

        async void RestoreBackup(Backup.Entry chosen, bool saves, bool library)
        {
            if (backingUp || running != null) return;
            backingUp = true;
            ShowBackup();
            SetStatus(L.T("Restoring..."));
            Backup.Outcome r = null;
            string wrong = null;
            win.IsEnabled = false; // nothing may start or change meanwhile
            try
            {
                Save();
                var plan = Backup.Plan.Of(data, BackupFolder);
                replaced = library;
                r = await Task.Run(() =>
                {
                    var first = Backup.Make(plan, true, true);
                    if (first.Failed.Count > 0) throw new IOException(L.F("{0} could not be read. Close every emulator and try again.", Path.GetFileName(first.Failed[0])));
                    return Backup.Restore(chosen.File, plan, saves, library);
                });
            }
            catch (Exception ex) { wrong = ex.Message; }
            win.IsEnabled = true;
            backingUp = false;
            if (wrong != null)
            {
                replaced = false;
                Save(); // the library stays the one that is open
                Sounds.Play(Sfx.Warn);
                backupNote = L.F("The backup could not be restored: {0}", wrong);
                ShowBackup();
                SetStatus(backupNote);
                return;
            }
            Sounds.Play(r.Failed.Count > 0 ? Sfx.Warn : Sfx.Success);
            var done = r.Failed.Count == 0 ? L.F("Restored: {0}.", L.N(r.Files, "file"))
                : L.F("Restored: {0}. {1} could not be written, for example {2}", L.N(r.Files, "file"), L.N(r.Failed.Count, "file"), Path.GetFileName(r.Failed[0]));
            ShowBackup();
            if (!library) { SetStatus(done); FocusSoon(); return; }
            Ask(L.T("Backup restored"), done + " " + L.T("Playlist opens again now."), L.T("OK"), null);
            try { Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, AfterArgument + " " + Process.GetCurrentProcess().Id) { UseShellExecute = false }).Dispose(); }
            catch (System.ComponentModel.Win32Exception) { } // it can be opened by hand; the restored library is in place
            win.Close();
        }

        const string AfterArgument = "/after";

        // started again by a copy that is just closing: wait until it has let go of the library
        static void WaitForOld(string[] args)
        {
            int at = Array.IndexOf(args, AfterArgument), id;
            if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out id)) return;
            try { using (var p = Process.GetProcessById(id)) p.WaitForExit(15000); }
            catch (ArgumentException) { } // already gone
            catch (InvalidOperationException) { }
        }
    }
}
