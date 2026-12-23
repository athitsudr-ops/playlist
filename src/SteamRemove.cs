using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EmuLauncher
{
    // Removes a Steam game without Steam's own window. Steam keeps a list of the files of every game; exactly those are deleted,
    // so that saves, mods and anything else in the folder stay. Steam has to be closed meanwhile, or it would lose track.
    // Everything here blocks; run it in the background.
    static class SteamRemove
    {
        public class Plan
        {
            public string List;         // Steam's entry for the game
            public string Folder;
            public List<string> Files;  // those that are there, with their whole path
            public long Size;
            public int Others;          // files in the folder that are not Steam's
        }

        public class Progress { public volatile bool Deleting; public long Got, All; }

        public enum Answer { Done, Busy, Changed, Partly }

        // Null when it is not certain what belongs to the game: then only Steam itself should remove it.
        public static Plan Look(string id)
        {
            var list = SteamInstall.Listed(id);
            return list == null ? null : Look(list, Path.Combine(Steam.Root, "depotcache"));
        }

        internal static Plan Look(string list, string cache)
        {
            var text = Steam.ReadText(list);
            var name = Steam.Value(text, "installdir");
            int state;
            if (!int.TryParse(Steam.Value(text, "StateFlags"), out state) || (state & 4) == 0) return null;
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.', ' ').Length == 0) return null;
            var apps = Path.GetDirectoryName(list);
            var folder = Path.Combine(apps, "common", name);
            if (!Directory.Exists(folder) || IsLink(folder)) return null;
            // some old games share one folder
            foreach (var other in Directory.GetFiles(apps, "appmanifest_*.acf"))
                if (!other.Equals(list, StringComparison.OrdinalIgnoreCase) && name.Equals(Steam.Value(Steam.ReadText(other), "installdir"), StringComparison.OrdinalIgnoreCase)) return null;

            var depots = Regex.Match(text, "\"InstalledDepots\"\\s*\\{((?:[^{}]|\\{[^{}]*\\})*)\\}");
            var parts = Regex.Matches(depots.Groups[1].Value, "\"(\\d+)\"\\s*\\{[^{}]*?\"manifest\"\\s+\"(\\d+)\"");
            if (parts.Count == 0) return null;
            var plan = new Plan { List = list, Folder = folder, Files = new List<string>() };
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var safe = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (Match part in parts)
            {
                var file = Path.Combine(cache, part.Groups[1].Value + "_" + part.Groups[2].Value + ".manifest");
                var names = File.Exists(file) ? Names(File.ReadAllBytes(file)) : null;
                if (names == null) return null;
                foreach (var one in names)
                {
                    var path = Inside(folder, one);
                    if (path == null) return null;
                    if (!known.Add(path) || !File.Exists(path) || !Straight(folder, Path.GetDirectoryName(path), safe)) continue;
                    plan.Files.Add(path);
                    plan.Size += new FileInfo(path).Length;
                }
            }
            plan.Others = Walk(folder).Count(f => !known.Contains(f));
            return plan;
        }

        static bool IsLink(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }

        // the whole path of a name from the list, or null if it leads out of the folder
        static string Inside(string folder, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOf(':') >= 0) return null;
            try
            {
                var path = Path.GetFullPath(Path.Combine(folder, name.Replace('/', '\\').TrimStart('\\')));
                return path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase) ? path : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        // no folder on the way is a link to somewhere else
        static bool Straight(string folder, string at, Dictionary<string, bool> known)
        {
            if (at.Length <= folder.Length) return true;
            bool ok;
            if (!known.TryGetValue(at, out ok)) known[at] = ok = !IsLink(at) && Straight(folder, Path.GetDirectoryName(at), known);
            return ok;
        }

        static IEnumerable<string> Walk(string folder)
        {
            foreach (var f in Directory.GetFiles(folder)) yield return f;
            foreach (var d in Directory.GetDirectories(folder))
                if (!IsLink(d)) foreach (var f in Walk(d)) yield return f;
        }

        // ---------- Steam's list of files ----------

        // The names in a depot manifest: a mark, a length, and then one entry after the other, each with the name as its first field.
        // Null when it is not laid out like that, or when the names are scrambled.
        internal static List<string> Names(byte[] b)
        {
            if (b.Length < 8 || BitConverter.ToUInt32(b, 0) != 0x71F617D0) return null;
            var names = new List<string>();
            int p = 8, end = 8 + BitConverter.ToInt32(b, 4);
            if (end < 8 || end > b.Length) return null;
            try
            {
                while (p < end)
                {
                    if (Number(b, ref p) != 10) return null; // field 1, with a length
                    int stop = (int)Number(b, ref p) + p;
                    if (stop < p || stop > end) return null;
                    string name = null;
                    long flags = 0;
                    while (p < stop)
                    {
                        long tag = Number(b, ref p);
                        if ((tag & 7) == 0) { long v = Number(b, ref p); if (tag >> 3 == 3) flags = v; }
                        else if ((tag & 7) == 2)
                        {
                            int n = (int)Number(b, ref p);
                            if (n < 0 || p + n > stop) return null;
                            if (tag >> 3 == 1) name = Encoding.UTF8.GetString(b, p, n).TrimEnd('\0');
                            p += n;
                        }
                        else if ((tag & 7) == 5) p += 4;
                        else if ((tag & 7) == 1) p += 8;
                        else return null;
                    }
                    if (name == null) return null;
                    if ((flags & 64) == 0) names.Add(name); // 64: a folder
                }
                // the part after it tells whether the names are scrambled
                if (end + 8 > b.Length || BitConverter.ToUInt32(b, end) != 0x1F4812BE) return null;
                p = end + 8;
                int last = p + BitConverter.ToInt32(b, end + 4);
                while (p < last)
                {
                    long tag = Number(b, ref p);
                    if ((tag & 7) == 0) { if (Number(b, ref p) != 0 && tag >> 3 == 4) return null; }
                    else if ((tag & 7) == 5) p += 4;
                    else if ((tag & 7) == 1) p += 8;
                    else if ((tag & 7) == 2) { int n = (int)Number(b, ref p); if (n < 0) return null; p += n; }
                    else return null;
                }
            }
            catch (IndexOutOfRangeException) { return null; }
            return names;
        }

        static long Number(byte[] b, ref int p)
        {
            long v = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte one = b[p++];
                v |= (long)(one & 127) << shift;
                if (one < 128) return v;
            }
            throw new IndexOutOfRangeException();
        }

        // ---------- removing ----------

        // seen: what the person agreed to
        public static Answer Run(string id, Plan seen, Progress progress)
        {
            if (SteamInstall.InUse()) return Answer.Busy;
            bool open = SteamInstall.Running();
            if (open)
            {
                SteamInstall.Start("-shutdown");
                if (!SteamInstall.Wait(40, () => !SteamInstall.Running())) return Answer.Busy;
            }
            try
            {
                var plan = Look(id); // Steam may have changed something until it closed
                if (plan == null || !plan.Folder.Equals(seen.Folder, StringComparison.OrdinalIgnoreCase) || plan.Files.Count != seen.Files.Count) return Answer.Changed;
                return Delete(plan, progress) ? Answer.Done : Answer.Partly;
            }
            finally { if (open) SteamInstall.Start("-silent"); }
        }

        // Steam's entry goes last, and only when all the rest is gone: until then it can be tried again.
        internal static bool Delete(Plan plan, Progress progress)
        {
            bool all = true;
            progress.All = plan.Size;
            progress.Deleting = true;
            foreach (var file in plan.Files)
                try
                {
                    var f = new FileInfo(file);
                    long size = f.Length;
                    if (f.IsReadOnly) f.IsReadOnly = false;
                    f.Delete();
                    progress.Got += size;
                }
                catch (FileNotFoundException) { }
                catch (IOException) { all = false; } // in use
                catch (UnauthorizedAccessException) { all = false; }
            Tidy(plan.Folder);
            if (all) File.Delete(plan.List);
            return all;
        }

        // folders that are empty now
        static void Tidy(string folder)
        {
            try
            {
                if (IsLink(folder)) return;
                foreach (var d in Directory.GetDirectories(folder)) Tidy(d);
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
