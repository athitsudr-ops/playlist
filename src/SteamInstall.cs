using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace EmuLauncher
{
    // Installs a Steam game without Steam's own window: the game is entered in the list of a Steam library as "to be downloaded",
    // and Steam does the rest. Valve does not describe this way, so every step is checked and Steam's window stays as the way out.
    // Everything here blocks; run it in the background.
    static class SteamInstall
    {
        public class Info
        {
            public string Folder;     // the name of the game's folder, as Steam wants it
            public long Size;         // about how much room it takes; 0 when not known
            public bool Agreement;    // there is a licence to read and accept, which only Steam's window can ask for
        }

        public class Target { public string Path; public long Free; }

        public enum Stage { None, Preparing, Waiting, Downloading, Finishing, Paused, Failed, Done }

        public class Progress
        {
            public Stage Stage;
            public int Percent = -1; // -1: Steam does not say
            public string Reason;    // Steam's own words for a failure
            public long Got, All;    // bytes of the finished game; All is 0 when not known
        }

        public enum Answer { Taken, SignedOut, Busy, Refused }

        // ---------- what Steam knows about a game ----------

        // Null when Steam has not stored anything usable about it on this PC.
        public static Info Look(string id)
        {
            uint app;
            var dir = Path.Combine(Steam.Root, @"appcache\appinfo");
            if (!uint.TryParse(id, out app) || !Directory.Exists(dir)) return null;
            foreach (var file in Directory.GetFiles(dir, "appinfo_*.vdf"))
            {
                byte[] b;
                try
                {
                    using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        b = new byte[s.Length];
                        for (int n = 0, got; n < b.Length && (got = s.Read(b, n, b.Length - n)) > 0; n += got) { }
                    }
                    var tree = Find(b, app);
                    if (tree != null) return Read(tree);
                }
                catch (IOException) { }                 // Steam is just writing it
                catch (ArgumentException) { return null; } // not laid out as expected
            }
            return null;
        }

        // The files hold a header, a table with one line for every game, the names of all fields, and then the fields of each game.
        static Dictionary<string, object> Find(byte[] b, uint app)
        {
            const int head = 44, line = 80;
            if (b.Length < head || BitConverter.ToUInt32(b, 0) != 0x0756442A) return null;
            int count = BitConverter.ToInt32(b, 16), table = BitConverter.ToInt32(b, 20), names = BitConverter.ToInt32(b, 24), nameBytes = BitConverter.ToInt32(b, 28);
            if (table != count * line) return null;
            for (int i = 0; i < count; i++)
            {
                int at = head + i * line;
                if (BitConverter.ToUInt32(b, at) != app) continue;
                var keys = new string[names];
                int p = head + table;
                for (int k = 0; k < names; k++) keys[k] = Text(b, ref p);
                p = head + table + nameBytes + BitConverter.ToInt32(b, at + 4) + 20; // after a checksum
                return Fields(b, ref p, keys);
            }
            return null;
        }

        static string Text(byte[] b, ref int p)
        {
            int end = Array.IndexOf(b, (byte)0, p);
            if (end < 0) throw new ArgumentException();
            var s = Encoding.UTF8.GetString(b, p, end - p);
            p = end + 1;
            return s;
        }

        static Dictionary<string, object> Fields(byte[] b, ref int p, string[] keys)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (p < b.Length)
            {
                int kind = b[p++];
                if (kind == 8) return d;
                int k = BitConverter.ToInt32(b, p);
                p += 4;
                if (k < 0 || k >= keys.Length) throw new ArgumentException();
                if (kind == 0) d[keys[k]] = Fields(b, ref p, keys);
                else if (kind == 1) d[keys[k]] = Text(b, ref p);
                else if (kind == 2) { d[keys[k]] = BitConverter.ToInt32(b, p).ToString(CultureInfo.InvariantCulture); p += 4; }
                else if (kind == 3 || kind == 4 || kind == 6) p += 4;
                else if (kind == 7) { d[keys[k]] = BitConverter.ToUInt64(b, p).ToString(CultureInfo.InvariantCulture); p += 8; }
                else if (kind == 10) { d[keys[k]] = BitConverter.ToInt64(b, p).ToString(CultureInfo.InvariantCulture); p += 8; }
                else throw new ArgumentException();
            }
            return d;
        }

        static object At(Dictionary<string, object> d, params string[] path)
        {
            object v = d;
            foreach (var name in path)
            {
                var m = v as Dictionary<string, object>;
                if (m == null || !m.TryGetValue(name, out v)) return null;
            }
            return v;
        }

        static Info Read(Dictionary<string, object> tree)
        {
            var app = At(tree, "appinfo") as Dictionary<string, object> ?? tree;
            var folder = At(app, "config", "installdir") as string;
            // it becomes a folder name, so nothing that leads elsewhere is accepted
            if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || folder.Trim('.', ' ').Length == 0) return null;
            var info = new Info { Folder = folder, Agreement = At(app, "common", "eulas") is Dictionary<string, object> || At(app, "extended", "eulas") is Dictionary<string, object> };
            var depots = At(app, "depots") as Dictionary<string, object>;
            if (depots == null) return info;
            foreach (var one in depots)
            {
                var d = one.Value as Dictionary<string, object>;
                if (d == null || !char.IsDigit(one.Key[0]) || d.ContainsKey("dlcappid") || d.ContainsKey("depotfromapp") || d.ContainsKey("sharedinstall")) continue;
                string os = At(d, "config", "oslist") as string, tongue = At(d, "config", "language") as string;
                if (!string.IsNullOrEmpty(os) && !os.Contains("windows") || !string.IsNullOrEmpty(tongue) && tongue != "english") continue;
                long size;
                if (long.TryParse(At(d, "manifests", "public", "size") as string, out size)) info.Size += size;
            }
            return info;
        }

        // ---------- where it can go ----------

        // Only folders that Steam itself uses; one that was added to Playlist by hand may be unknown to it.
        static List<string> Folders()
        {
            var list = new List<string>();
            var file = Path.Combine(Steam.Root, @"steamapps\libraryfolders.vdf");
            if (File.Exists(file))
                foreach (Match m in Regex.Matches(Steam.ReadText(file), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var p = Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\")).TrimEnd('\\');
                    if (!list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
                }
            var root = Path.GetFullPath(Steam.Root).TrimEnd('\\');
            if (!list.Contains(root, StringComparer.OrdinalIgnoreCase)) list.Insert(0, root);
            return list;
        }

        public static List<Target> Targets()
        {
            var list = new List<Target>();
            foreach (var p in Folders())
                try
                {
                    if (Directory.Exists(Path.Combine(p, "steamapps"))) list.Add(new Target { Path = p, Free = new DriveInfo(Path.GetPathRoot(p)).AvailableFreeSpace });
                }
                catch (IOException) { }                 // a drive that is not there right now
                catch (ArgumentException) { }           // a network folder
                catch (UnauthorizedAccessException) { }
            return list;
        }

        static string ListFile(string folder, string id) { return Path.Combine(folder, "steamapps", "appmanifest_" + id + ".acf"); }

        // the file in which Steam keeps this game, or null
        internal static string Listed(string id) { return Folders().Select(f => ListFile(f, id)).FirstOrDefault(File.Exists); }

        // ---------- starting ----------

        static RegistryKey Open(string name) { return Registry.CurrentUser.OpenSubKey(Steam.Key + name); }

        internal static bool Running()
        {
            var all = Process.GetProcessesByName("steam");
            foreach (var p in all) p.Dispose();
            return all.Length > 0;
        }

        static bool SignedIn()
        {
            using (var k = Open(@"\ActiveProcess")) return k != null && (k.GetValue("ActiveUser") as int? ?? 0) != 0;
        }

        // A game that runs or loads would suffer from a restart of Steam.
        internal static bool InUse()
        {
            using (var apps = Open(@"\Apps"))
                if (apps != null)
                    foreach (var id in apps.GetSubKeyNames())
                        using (var k = apps.OpenSubKey(id))
                            if (k != null && ((k.GetValue("Running") as int? ?? 0) != 0 || (k.GetValue("Updating") as int? ?? 0) != 0)) return true;
            return false;
        }

        internal static void Start(string arguments) { Process.Start(new ProcessStartInfo(Steam.Exe, arguments) { UseShellExecute = false }).Dispose(); }

        internal static bool Wait(int seconds, Func<bool> done)
        {
            for (int n = 0; n < seconds * 4; n++)
            {
                if (done()) return true;
                Thread.Sleep(250);
            }
            return done();
        }

        static string Escape(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }

        public static Answer Begin(string id, string title, Info info, string folder)
        {
            bool running = Running();
            if (running && !SignedIn()) return Answer.SignedOut;
            if (Listed(id) != null) return Answer.Taken; // Steam is at it already; the progress tells how far

            var file = ListFile(folder, id);
            // 1026: has to be updated, and that has begun
            var text = "\"AppState\"\n{\n\t\"appid\"\t\t\"" + id + "\"\n\t\"Universe\"\t\t\"1\"\n\t\"name\"\t\t\"" + Escape(title) + "\"\n\t\"StateFlags\"\t\t\"1026\"\n\t\"installdir\"\t\t\"" + Escape(info.Folder) + "\"\n}\n";
            Action write = () =>
            {
                using (var s = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) // never over one of Steam's
                {
                    var b = new UTF8Encoding(false).GetBytes(text);
                    s.Write(b, 0, b.Length);
                }
            };
            Func<bool> taken = () =>
            {
                if (Directory.Exists(Path.Combine(folder, @"steamapps\downloading", id))) return true;
                try { return File.Exists(file) && Steam.ReadText(file) != text; }
                catch (IOException) { return false; } // being written right now
            };
            write();
            var answer = Answer.Refused;
            try
            {
                if (running)
                {
                    if (Wait(4, taken)) return answer = Answer.Taken;
                    if (InUse()) return answer = Answer.Busy;
                    Start("-shutdown");
                    if (!Wait(40, () => !Running())) return answer = Answer.Busy;
                    if (!File.Exists(file)) write();
                }
                Start("-silent");
                return answer = Wait(90, taken) ? Answer.Taken : Running() && !SignedIn() ? Answer.SignedOut : Answer.Refused;
            }
            finally
            {
                // nothing half-made stays behind, but what Steam has changed is Steam's
                if (answer != Answer.Taken)
                    try { if (File.Exists(file) && Steam.ReadText(file) == text) File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            }
        }

        // ---------- how far it is ----------

        // every game that is in Steam's list, but not completely there
        public static List<string> Unfinished()
        {
            var list = new List<string>();
            foreach (var apps in Folders().Select(f => Path.Combine(f, "steamapps")).Where(Directory.Exists))
                foreach (var file in Directory.GetFiles(apps, "appmanifest_*.acf"))
                    try
                    {
                        int state;
                        if (int.TryParse(Steam.Value(Steam.ReadText(file), "StateFlags"), out state) && (state & 4) == 0) list.Add(Path.GetFileNameWithoutExtension(file).Substring("appmanifest_".Length));
                    }
                    catch (IOException) { }
            return list;
        }

        // the end of Steam's record of downloads
        static string Record()
        {
            var file = Path.Combine(Steam.Root, @"logs\content_log.txt");
            if (!File.Exists(file)) return "";
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                s.Seek(-Math.Min(s.Length, 400000), SeekOrigin.End);
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        public static Dictionary<string, Progress> Watch(ICollection<string> ids)
        {
            var result = new Dictionary<string, Progress>();
            string record = null;
            var before = last;
            last = Now();
            foreach (var id in ids)
            {
                var p = result[id] = new Progress();
                var file = Listed(id);
                if (file == null) continue; // cancelled in Steam, or not begun
                var text = Steam.ReadText(file);
                int state;
                int.TryParse(Steam.Value(text, "StateFlags"), out state);
                if ((state & 4) != 0) { p.Stage = Stage.Done; continue; }
                if (record == null) record = Record();
                Judge(p, id, record);
                long all, got;
                if (p.Stage == Stage.Downloading) Measure(p, id, record, before, last);
                else if (long.TryParse(Steam.Value(text, "BytesToStage"), out all) && long.TryParse(Steam.Value(text, "BytesStaged"), out got) && all > 0 && got > 0) { p.All = all; p.Got = Math.Min(all, got); }
                if (p.Stage == Stage.Finishing) p.Percent = 100;
                else if (p.All > 0) p.Percent = (int)Math.Min(99, p.Got * 100 / p.All);
            }
            return result;
        }

        // Steam's files only tell the numbers when a download stops. In between, what Steam has written to the disk since the
        // download began is as good: it is the finished game, piece by piece.
        internal class Sample { public int Program; public long Written; public DateTime At, Started; }
        class Begun { public string Line; public int Program; public long Written; }
        static Sample last;
        static readonly Dictionary<string, Begun> begun = new Dictionary<string, Begun>();

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct Counters { public long Reads, Writes, Others, Read, Written, Other; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GetProcessIoCounters(IntPtr process, out Counters counters);

        static Sample Now()
        {
            Sample found = null;
            foreach (var p in Process.GetProcessesByName("steam"))
                using (p)
                    try
                    {
                        Counters c;
                        if (found == null && GetProcessIoCounters(p.Handle, out c)) found = new Sample { Program = p.Id, Written = c.Written, At = DateTime.Now, Started = p.StartTime };
                    }
                    catch (InvalidOperationException) { }               // it has just ended
                    catch (System.ComponentModel.Win32Exception) { }    // it runs as administrator
            return found;
        }

        internal static void Measure(Progress p, string id, string record, Sample before, Sample now)
        {
            var m = Regex.Matches(record, @"\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] AppID " + id + @" update started : [^\r\n]*stage (\d+)/(\d+)").Cast<Match>().LastOrDefault();
            DateTime when;
            if (m == null || now == null || !DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out when)) return;
            Begun b;
            if (!begun.TryGetValue(id, out b) || b.Line != m.Value || b.Program != now.Program)
            {
                // where the count stood when this download began
                b = new Begun { Line = m.Value, Program = now.Program, Written = -1 };
                if (before != null && before.Program == now.Program && Math.Abs((before.At - when).TotalSeconds) < 15) b.Written = before.Written;
                else if ((when - now.Started).TotalSeconds < 60) b.Written = 0; // Steam had only just opened
                else if ((now.At - when).TotalSeconds < 15) b.Written = now.Written;
                begun[id] = b;
            }
            p.All = long.Parse(m.Groups[3].Value);
            if (b.Written < 0) { p.All = 0; return; } // it was well under way before anyone looked
            p.Got = Math.Min(p.All, long.Parse(m.Groups[2].Value) + now.Written - b.Written);
        }

        internal static void Judge(Progress p, string id, string record)
        {
            p.Stage = Stage.Preparing;
            foreach (Match m in Regex.Matches(record, @"AppID " + id + @" (App update changed|state changed|update canceled) : ([^\r\n]*)"))
            {
                var what = m.Groups[2].Value;
                if (m.Groups[1].Value == "update canceled")
                {
                    var why = Regex.Match(what, @"\(([^()]*)\)\s*$");
                    p.Reason = why.Success ? why.Groups[1].Value : what.Trim();
                    p.Stage = p.Reason == "Suspended" ? Stage.Paused : Stage.Failed;
                }
                else if (m.Groups[1].Value == "state changed")
                {
                    if (what.Contains("(Suspended)")) p.Stage = Stage.Paused;
                    else if (what.Contains("Uninstalled")) { p.Stage = Stage.Preparing; p.Reason = null; }
                    else if (what.Contains("Update Queued") && !what.Contains("Update Running") && p.Stage != Stage.Failed && p.Stage != Stage.Paused) p.Stage = Stage.Waiting;
                }
                else if (what.Contains("Stopping") || what.Trim() == "Running Update," || what.Trim() == "None") { }
                else
                {
                    p.Reason = null;
                    p.Stage = what.Contains("Downloading") || what.Contains("Staging") ? Stage.Downloading : what.Contains("Committing") || what.Contains("Verifying Staged") ? Stage.Finishing : Stage.Preparing;
                }
            }
        }
    }
}
