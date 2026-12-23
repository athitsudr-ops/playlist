using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EmuLauncher
{
    // Box art from the public libretro-thumbnails collection on GitHub. The list of available covers is downloaded
    // per system and matched on this PC, so the user's file names are never sent; only the chosen cover is requested.
    public static class Covers
    {
        static readonly Dictionary<string, string[]> Repos = new Dictionary<string, string[]>
        {
            // Game Boy cartridges that also run in colour can be filed under either system
            { "gb",  new[] { "Nintendo_-_Game_Boy", "Nintendo_-_Game_Boy_Color" } },
            { "gbc", new[] { "Nintendo_-_Game_Boy_Color", "Nintendo_-_Game_Boy" } },
            { "gba", new[] { "Nintendo_-_Game_Boy_Advance" } },
            { "nds", new[] { "Nintendo_-_Nintendo_DS" } },
            { "3ds", new[] { "Nintendo_-_Nintendo_3DS" } },
            { "nes", new[] { "Nintendo_-_Nintendo_Entertainment_System", "Nintendo_-_Family_Computer_Disk_System" } },
            { "n64", new[] { "Nintendo_-_Nintendo_64" } },
            { "ps1", new[] { "Sony_-_PlayStation" } },
            { "ps2", new[] { "Sony_-_PlayStation_2" } },
            { "psp", new[] { "Sony_-_PlayStation_Portable" } },
        };
        public static bool Has(string system) { return Repos.ContainsKey(system); } // no collection is known for systems the user added

        const int MaxBytes = 15 * 1024 * 1024;

        public class Outcome
        {
            public int Found, NoMatch, Failed;
            public string Error;
        }

        class Entry
        {
            public string Repo, File, Key;
            public string[] Tokens;
        }

        class Index
        {
            public readonly Dictionary<string, List<Entry>> ByKey = new Dictionary<string, List<Entry>>();
            public readonly Dictionary<string, List<Entry>> ByToken = new Dictionary<string, List<Entry>>();
        }

        static Covers()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 8;
        }

        // Blocking; run it in the background. found is called from worker threads.
        public static Outcome Fetch(IList<Game> games, Action<Game, string> found)
        {
            var result = new Outcome();
            var jobs = new List<KeyValuePair<Game, Entry>>();
            bool offline = false;
            foreach (var group in games.Where(g => Has(g.SystemId)).GroupBy(g => g.SystemId))
            {
                var indexes = new List<Index>();
                foreach (var repo in Repos[group.Key])
                {
                    try { indexes.Add(LoadIndex(repo, offline)); }
                    catch (Exception ex)
                    {
                        result.Error = ex.Message;
                        var web = ex as WebException;
                        if (web != null && web.Response == null) offline = true; // no connection: do not wait for every list
                    }
                }
                if (indexes.Count == 0) { result.Failed += group.Count(); continue; }
                foreach (var g in group)
                {
                    var hit = Match(g, indexes);
                    if (hit == null) result.NoMatch++;
                    else jobs.Add(new KeyValuePair<Game, Entry>(g, hit));
                }
            }
            // grouped so that two copies of a game never write the same file at once
            Parallel.ForEach(jobs.GroupBy(j => LocalPath(j.Key.SystemId, j.Value)), new ParallelOptions { MaxDegreeOfParallelism = 5 }, set =>
            {
                try
                {
                    if (!File.Exists(set.Key)) Download(set.First().Value, set.Key);
                    foreach (var j in set) found(j.Key, set.Key);
                    Interlocked.Add(ref result.Found, set.Count());
                }
                catch (Exception ex)
                {
                    Interlocked.Add(ref result.Failed, set.Count());
                    result.Error = ex.Message;
                }
            });
            return result;
        }

        // ---------- network ----------

        static WebClient Client()
        {
            var w = new WebClient();
            w.Headers[HttpRequestHeader.UserAgent] = "game-launcher";
            return w;
        }

        internal static byte[] Bytes(string url)
        {
            using (var w = Client())
            {
                var data = w.DownloadData(url);
                if (!IsImage(data)) throw new InvalidDataException(L.T("The server did not return an image."));
                if (data.Length > MaxBytes) throw new InvalidDataException(L.T("The cover image is too large."));
                return data;
            }
        }

        static Index LoadIndex(string repo, bool offline)
        {
            var dir = Path.Combine(Store.DataDir, "cover-index");
            var cache = Path.Combine(dir, repo + ".txt");
            if (!File.Exists(cache) || DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) > TimeSpan.FromDays(30))
            {
                try
                {
                    if (offline) throw new WebException(L.T("No connection to the cover collection."));
                    string json;
                    using (var w = Client())
                        json = Encoding.UTF8.GetString(w.DownloadData("https://api.github.com/repos/libretro-thumbnails/" + repo + "/git/trees/master:Named_Boxarts"));
                    var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
                    var names = ((object[])root["tree"]).Select(x => (string)((Dictionary<string, object>)x)["path"])
                        .Where(n => n.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (names.Length == 0) throw new InvalidDataException(L.T("The cover list was empty."));
                    Directory.CreateDirectory(dir);
                    File.WriteAllLines(cache + ".tmp", names, new UTF8Encoding(false));
                    File.Copy(cache + ".tmp", cache, true);
                    File.Delete(cache + ".tmp");
                }
                catch (Exception)
                {
                    if (!File.Exists(cache)) throw; // an old list is still useful
                }
            }
            var index = new Index();
            foreach (var name in File.ReadAllLines(cache, Encoding.UTF8))
            {
                var tokens = Tokens(Path.GetFileNameWithoutExtension(name));
                if (tokens.Length == 0) continue;
                var e = new Entry { Repo = repo, File = name, Tokens = tokens, Key = string.Concat(tokens) };
                Add(index.ByKey, e.Key, e);
                foreach (var t in tokens) Add(index.ByToken, t, e);
            }
            return index;
        }

        static void Add(Dictionary<string, List<Entry>> map, string key, Entry e)
        {
            List<Entry> list;
            if (!map.TryGetValue(key, out list)) map[key] = list = new List<Entry>();
            list.Add(e);
        }

        static string LocalPath(string system, Entry e)
        {
            var name = e.File;
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return Path.Combine(Store.DataDir, "covers", "auto", system, name);
        }

        static void Download(Entry e, string dest)
        {
            var file = e.File;
            for (int hop = 0; hop < 3; hop++)
            {
                byte[] data;
                using (var w = Client())
                    data = w.DownloadData("https://raw.githubusercontent.com/libretro-thumbnails/" + e.Repo + "/master/Named_Boxarts/" + Uri.EscapeDataString(file));
                if (IsImage(data))
                {
                    if (data.Length > MaxBytes) throw new InvalidDataException(L.T("The cover image is too large."));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.WriteAllBytes(dest + ".tmp", data);
                    File.Move(dest + ".tmp", dest);
                    return;
                }
                // regional duplicates are stored as links: a small text file holding another cover's name
                if (data.Length > 400) break;
                file = Encoding.UTF8.GetString(data).Trim().Split('/').Last();
            }
            throw new InvalidDataException(L.T("The server did not return an image."));
        }

        static bool IsImage(byte[] d)
        {
            return d.Length > 100 && ((d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') || (d[0] == 0xFF && d[1] == 0xD8));
        }

        // ---------- matching ----------

        static readonly HashSet<string> Skip = new HashSet<string> { "the", "a", "an", "and" };
        static readonly Dictionary<string, string> Roman = new Dictionary<string, string>
        {
            { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" }, { "xi", "11" }, { "xii", "12" }
        };

        internal static string[] Tokens(string name)
        {
            name = Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " ");
            var s = new StringBuilder();
            foreach (var c in name.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (c == '\'' || c == '\u2019' || c == '.' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                s.Append(char.IsLetterOrDigit(c) ? c : ' ');
            }
            return s.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => !Skip.Contains(t)).Select(t => Roman.ContainsKey(t) ? Roman[t] : t).ToArray();
        }

        static Entry Match(Game g, List<Index> indexes)
        {
            var fromFile = Titles.FromPath(g.Path);
            foreach (var title in new[] { g.Title, fromFile }.Distinct())
            {
                var tokens = Tokens(title);
                if (tokens.Length == 0) continue;
                var key = string.Concat(tokens);
                foreach (var index in indexes)
                {
                    List<Entry> same;
                    if (index.ByKey.TryGetValue(key, out same)) return Best(same, g.Path);
                }
                foreach (var index in indexes)
                {
                    var near = Near(tokens, index);
                    if (near != null) return Best(near, g.Path);
                }
            }
            return null;
        }

        // A shortened title ("Pokemon Red" for "Pokemon - Red Version"). A wrong cover is worse than none, so every word
        // must be present, all numbers must agree, and exactly one game may fit best.
        static List<Entry> Near(string[] tokens, Index index)
        {
            List<Entry> pool = null;
            foreach (var t in tokens)
            {
                List<Entry> list;
                if (!index.ByToken.TryGetValue(t, out list)) return null;
                if (pool == null || list.Count < pool.Count) pool = list;
            }
            var ranked = pool.GroupBy(e => e.Key)
                .Where(k => tokens.All(k.First().Tokens.Contains))
                .Where(k => k.First().Tokens.Where(HasDigit).All(tokens.Contains))
                .Select(k => new { Entries = k.ToList(), Score = 2.0 * tokens.Length / (tokens.Length + k.First().Tokens.Length) })
                .Where(k => k.Score >= 0.74).OrderByDescending(k => k.Score).Take(2).ToList();
            if (ranked.Count == 0 || (ranked.Count == 2 && ranked[1].Score == ranked[0].Score)) return null;
            return ranked[0].Entries;
        }

        static bool HasDigit(string s) { return s.Any(char.IsDigit); }

        // Same game, several releases: prefer the region in the ROM's own name, then plain retail versions.
        static Entry Best(List<Entry> list, string romPath)
        {
            var rom = Path.GetFileNameWithoutExtension(romPath);
            var order = new List<string> { "USA", "World", "Europe", "Japan" };
            string own = Regex.IsMatch(rom, @"\((USA|U|US|NTSC-U)\b", RegexOptions.IgnoreCase) ? "USA"
                : Regex.IsMatch(rom, @"\((Europe|E|EU|PAL)\b", RegexOptions.IgnoreCase) ? "Europe"
                : Regex.IsMatch(rom, @"\((Japan|J|JP|NTSC-J)\b", RegexOptions.IgnoreCase) ? "Japan" : null;
            if (own != null) { order.Remove(own); order.Insert(0, own); }
            var disc = Regex.Match(rom, @"\((?:Disc|Disk|CD)\s*(\w+)", RegexOptions.IgnoreCase);
            var wanted = disc.Success ? "(Disc " + disc.Groups[1].Value : "(Disc 1";
            return list.OrderBy(e =>
            {
                int region = order.FindIndex(r => Regex.IsMatch(e.File, @"\([^)]*\b" + r + @"\b[^)]*\)"));
                int score = (region < 0 ? order.Count : region) * 10;
                if (Regex.IsMatch(e.File, @"\((Beta|Proto|Demo|Sample|Pirate|Unl|Hack|Aftermarket|Kiosk|Taikenban)|Collection\)|Virtual Console", RegexOptions.IgnoreCase)) score += 100;
                if (e.File.Contains("(Disc ") && !e.File.Contains(wanted)) score += 5;
                return score + e.File.Count(c => c == '(');
            }).ThenBy(e => e.File.Length).First();
        }
    }
}
