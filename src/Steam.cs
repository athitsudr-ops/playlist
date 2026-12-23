using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace EmuLauncher
{
    // Reads what Steam already keeps on this PC: installed games, play time and cover art. Nothing is sent anywhere.
    public static class Steam
    {
        public const string Scheme = "steam://rungameid/";

        internal static string Key = @"Software\Valve\Steam";
        static string root;
        static volatile string[] extra = new string[0];

        // One line of the folder list in the settings. Own: added by hand, so it can be removed.
        public class Library
        {
            public string Path { get; set; }
            public bool Own { get; set; }
            public bool Auto { get { return !Own; } }
        }

        // Libraries added by hand, on top of those Steam itself knows about
        public static void Use(IEnumerable<string> folders)
        {
            extra = folders.ToArray();
            root = null;
        }

        static string Clean(string path)
        {
            path = Path.GetFullPath(path);
            return path.Length > 3 ? path.TrimEnd('\\') : path;
        }

        // The library a chosen folder belongs to: the library itself, anything inside it, or the folder right above it. Null if there is none.
        public static string LibraryOf(string path)
        {
            for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "steamapps"))) return Clean(d.FullName);
            foreach (var name in new[] { "SteamLibrary", "Steam" })
                if (Directory.Exists(Path.Combine(path, name, "steamapps"))) return Clean(Path.Combine(path, name));
            return null;
        }

        public static List<Library> Libraries()
        {
            var list = new List<Library>();
            Action<string, bool> add = (p, own) =>
            {
                p = Clean(p);
                if (!list.Any(x => x.Path.Equals(p, StringComparison.OrdinalIgnoreCase))) list.Add(new Library { Path = p, Own = own || extra.Contains(p, StringComparer.OrdinalIgnoreCase) });
            };
            if (Root != "") add(Root, false);
            var file = Root == "" ? null : Path.Combine(Root, @"steamapps\libraryfolders.vdf");
            if (file != null && File.Exists(file))
                foreach (Match m in Regex.Matches(ReadText(file), "\"path\"\\s+\"([^\"]+)\"")) add(m.Groups[1].Value.Replace(@"\\", @"\"), false);
            foreach (var p in extra) add(p, true);
            return list;
        }

        public class Entry
        {
            public string Id, Name, Folder, Cover;
            public DateTime? LastPlayed;
            public double Seconds;
        }

        public static string Root
        {
            get
            {
                if (root != null) return root;
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    var path = k == null ? null : k.GetValue("SteamPath") as string;
                    path = path == null ? "" : Path.GetFullPath(path);
                    // Steam copied to this PC without its installer leaves no mark; a folder added by hand may hold it
                    if (path == "" || !File.Exists(Path.Combine(path, "steam.exe"))) path = extra.FirstOrDefault(p => File.Exists(Path.Combine(p, "steam.exe"))) ?? path;
                    return root = path;
                }
            }
        }

        public static string Exe { get { return Path.Combine(Root, "steam.exe"); } }
        public static bool Found { get { return Root != "" && File.Exists(Exe); } }

        public static bool IsRunning(string id)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key + @"\Apps\" + id))
                return k != null && (k.GetValue("Running") as int? ?? 0) != 0;
        }

        public static bool OwnsCover(string path)
        {
            return SteamArt.Owns(path) || path != null && Root != "" && path.StartsWith(Path.Combine(Root, "appcache"), StringComparison.OrdinalIgnoreCase);
        }

        // Blocking; run it in the background.
        public static List<Entry> Installed()
        {
            var list = new List<Entry>();
            if (!Found) return list;

            var times = PlayTimes();
            foreach (var folder in Libraries().Select(l => l.Path))
            {
                var apps = Path.Combine(folder, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var file in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    var text = ReadText(file);
                    int state;
                    int.TryParse(Value(text, "StateFlags"), out state);
                    var e = new Entry { Id = Value(text, "appid"), Name = Value(text, "name") };
                    if ((state & 4) == 0 || e.Id == null || e.Name == null || IsRuntime(e)) continue; // 4 = fully installed
                    if (list.Any(x => x.Id == e.Id)) continue;
                    e.Folder = Path.Combine(apps, "common", Value(text, "installdir") ?? "");
                    long[] t;
                    times.TryGetValue(e.Id, out t);
                    long last;
                    long.TryParse(Value(text, "LastPlayed"), out last);
                    if (t != null) { last = Math.Max(last, t[0]); e.Seconds = t[1] * 60.0; }
                    if (last > 0) e.LastPlayed = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(last).ToLocalTime();
                    e.Cover = FindCover(e.Id);
                    list.Add(e);
                }
            }
            return list;
        }

        // support packages that Steam installs next to the games
        static bool IsRuntime(Entry e)
        {
            return e.Id == "228980" || Regex.IsMatch(e.Name, @"^(Proton( |$)|Steam Linux Runtime|Steamworks )");
        }

        public static bool IsInstalled(string id)
        {
            foreach (var folder in Libraries().Select(l => l.Path))
            {
                var file = Path.Combine(folder, "steamapps", "appmanifest_" + id + ".acf");
                int state;
                if (File.Exists(file) && int.TryParse(Value(ReadText(file), "StateFlags"), out state) && (state & 4) != 0) return true;
            }
            return false;
        }

        // The folder of the account used most recently on this PC, named after its number. Null if nobody has signed in.
        static string AccountDir()
        {
            var users = Root == "" ? null : Path.Combine(Root, "userdata");
            if (users == null || !Directory.Exists(users)) return null;
            return Directory.GetDirectories(users).Where(d => Regex.IsMatch(Path.GetFileName(d), "^[1-9][0-9]{0,9}$") && File.Exists(Path.Combine(d, @"config\localconfig.vdf")))
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, @"config\localconfig.vdf"))).FirstOrDefault();
        }

        // the settings of that account, or null
        internal static string AccountFile()
        {
            var dir = AccountDir();
            return dir == null ? null : Path.Combine(dir, @"config\localconfig.vdf");
        }

        // the long form that the Web API uses
        public static string AccountId()
        {
            var dir = AccountDir();
            return dir == null ? null : (76561197960265728UL + ulong.Parse(Path.GetFileName(dir))).ToString();
        }

        public static string FindCover(string id)
        {
            if (File.Exists(SteamArt.CoverPath(id))) return SteamArt.CoverPath(id);
            var dir = Path.Combine(Root, @"appcache\librarycache", id);
            if (!Directory.Exists(dir)) return null;
            var files = Directory.GetFiles(dir, "library_*.jpg", SearchOption.AllDirectories);
            return new[] { "library_600x900.jpg", "library_capsule.jpg" }
                .Select(n => files.FirstOrDefault(f => Path.GetFileName(f).Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f != null);
        }

        // app id -> last played (unix time), minutes; from the account used most recently on this PC
        static Dictionary<string, long[]> PlayTimes()
        {
            var result = new Dictionary<string, long[]>();
            var dir = AccountDir();
            if (dir == null) return result;
            var file = Path.Combine(dir, @"config\localconfig.vdf");
            var path = new List<string>();
            string key = null;
            foreach (Match m in Regex.Matches(ReadText(file), "\"((?:[^\"\\\\]|\\\\.)*)\"|[{}]"))
            {
                if (m.Value == "{") { path.Add(key ?? ""); key = null; }
                else if (m.Value == "}") { if (path.Count > 0) path.RemoveAt(path.Count - 1); key = null; }
                else if (key == null) key = m.Groups[1].Value;
                else
                {
                    int n = path.Count;
                    bool last = key.Equals("LastPlayed", StringComparison.OrdinalIgnoreCase), played = key.Equals("Playtime", StringComparison.OrdinalIgnoreCase);
                    long value;
                    if ((last || played) && n >= 3 && path[n - 2].Equals("apps", StringComparison.OrdinalIgnoreCase)
                        && path[n - 3].Equals("Steam", StringComparison.OrdinalIgnoreCase) && long.TryParse(m.Groups[1].Value, out value))
                    {
                        long[] t;
                        if (!result.TryGetValue(path[n - 1], out t)) result[path[n - 1]] = t = new long[2];
                        t[last ? 0 : 1] = value;
                    }
                    key = null;
                }
            }
            return result;
        }

        internal static string Value(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
            return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1") : null;
        }

        internal static string ReadText(string file)
        {
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}
