using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace EmuLauncher
{
    // Asks Steam's Web API about the account used on this PC: owned games and achievements.
    // Only works with the user's own key, which is kept encrypted for this Windows user and is sent to Steam alone.
    // Everything here blocks; run it in the background.
    static class SteamWeb
    {
        internal const string KeyPage = "https://steamcommunity.com/dev/apikey";
        internal static string Server = "https://api.steampowered.com/";
        const string Pictures = "https://cdn.steamstatic.com/steamcommunity/public/images/apps/";
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("Playlist.SteamKey");
        static string KeyFile { get { return Path.Combine(Store.DataDir, "steam.key"); } }

        public class Owned
        {
            public string Id, Name;
            public double Seconds;
            public DateTime? LastPlayed;
            public string Cover; // what Steam already has on this PC
        }

        public class Achievement
        {
            public string Id, Picture; // the picture as "game/file name", once Steam was asked for it
            public string Name { get; set; }
            public string Text { get; set; }
            public DateTime? Got { get; set; }
            public bool Done { get; set; }
        }

        // ---------- the key ----------

        public static bool HasKey { get { return File.Exists(KeyFile); } }

        public static bool LooksRight(string key) { return Regex.IsMatch(key, "^[0-9A-Fa-f]{32}$"); }

        public static string Key()
        {
            try { return Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), Salt, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { throw new InvalidDataException(L.T("The saved key belongs to another Windows user. Disconnect, then enter it again.")); }
        }

        public static void Keep(string key)
        {
            Directory.CreateDirectory(Store.DataDir);
            File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.ASCII.GetBytes(key), Salt, DataProtectionScope.CurrentUser));
        }

        public static void Forget() { File.Delete(KeyFile); }

        // ---------- questions ----------

        static Dictionary<string, object> Ask(string key, string what)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(Server + what);
            r.UserAgent = "playlist-app";
            r.Timeout = r.ReadWriteTimeout = 20000;
            r.AllowAutoRedirect = false; // the key goes to this server and nowhere else
            r.AutomaticDecompression = DecompressionMethods.GZip;
            r.Headers["x-webapi-key"] = key; // not in the address, where it could end up in a log
            using (var a = (HttpWebResponse)r.GetResponse())
            using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                return (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 50000000 }.DeserializeObject(s.ReadToEnd());
        }

        static object Item(Dictionary<string, object> d, string name)
        {
            object v;
            return d != null && d.TryGetValue(name, out v) ? v : null;
        }

        static DateTime? Time(object unix)
        {
            long n = unix == null ? 0 : Convert.ToInt64(unix);
            return n <= 86400 ? (DateTime?)null : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(n).ToLocalTime(); // Steam writes 86400 for "long ago"
        }

        static string Account()
        {
            var id = Steam.AccountId();
            if (id == null) throw new InvalidDataException(L.T("No Steam account was found on this PC. Sign in to Steam first."));
            return id;
        }

        public static List<Owned> Games(string key)
        {
            Dictionary<string, object> answer;
            try { answer = Ask(key, "IPlayerService/GetOwnedGames/v1/?include_appinfo=true&include_played_free_games=true&steamid=" + Account()); }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && (r.StatusCode == HttpStatusCode.Unauthorized || r.StatusCode == HttpStatusCode.Forbidden))
                    throw new InvalidDataException(L.T("Steam did not accept this key. Check it, or get a new one."));
                if (r != null && (int)r.StatusCode == 429) throw new InvalidDataException(L.T("Steam has had too many questions for now. Try again later."));
                throw;
            }
            var list = Item(Item(answer, "response") as Dictionary<string, object>, "games") as IEnumerable;
            // no list at all means that Steam will not tell, which is not the same as owning nothing
            if (list == null) throw new InvalidDataException(L.T("Steam shows no games for this account. Use a key made with the same account, or set Game details to Public in your Steam privacy settings."));
            return list.Cast<Dictionary<string, object>>().Where(g => Item(g, "name") != null).Select(g =>
            {
                var id = Convert.ToInt64(g["appid"]).ToString();
                return new Owned
                {
                    Id = id, Name = (string)g["name"], Seconds = Convert.ToDouble(Item(g, "playtime_forever") ?? 0) * 60,
                    LastPlayed = Time(Item(g, "rtime_last_played")), Cover = Steam.FindCover(id)
                };
            }).ToList();
        }

        // An empty list for games without achievements, and for those that Steam keeps private.
        public static List<Achievement> Achievements(string key, string id, bool thai)
        {
            Dictionary<string, object> answer;
            try { answer = Ask(key, "ISteamUserStats/GetPlayerAchievements/v1/?appid=" + id + "&l=" + (thai ? "thai" : "english") + "&steamid=" + Account()); }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && (r.StatusCode == HttpStatusCode.BadRequest || r.StatusCode == HttpStatusCode.Forbidden)) return new List<Achievement>();
                throw;
            }
            var list = Item(Item(answer, "playerstats") as Dictionary<string, object>, "achievements") as IEnumerable;
            if (list == null) return new List<Achievement>();
            return list.Cast<Dictionary<string, object>>().Select(a =>
            {
                bool done = Convert.ToInt32(Item(a, "achieved") ?? 0) != 0;
                var name = Item(a, "name") as string;
                var text = Item(a, "description") as string;
                return new Achievement
                {
                    Id = Item(a, "apiname") as string ?? "",
                    Name = string.IsNullOrWhiteSpace(name) ? Item(a, "apiname") as string : name, Done = done, Got = done ? Time(Item(a, "unlocktime")) : null,
                    Text = string.IsNullOrWhiteSpace(text) ? done ? "" : L.T("Hidden until you get it") : text
                };
            }).OrderByDescending(a => a.Done).ThenByDescending(a => a.Got).ToList();
        }

        // Fills in which picture belongs to each achievement: the coloured one when it is done, otherwise the grey one.
        public static void FindPictures(string key, string id, List<Achievement> list)
        {
            var game = Item(Ask(key, "ISteamUserStats/GetSchemaForGame/v2/?appid=" + id), "game") as Dictionary<string, object>;
            var all = Item(Item(game, "availableGameStats") as Dictionary<string, object>, "achievements") as IEnumerable;
            if (all == null) return;
            var known = new Dictionary<string, Dictionary<string, object>>();
            foreach (var a in all.Cast<Dictionary<string, object>>()) known[Item(a, "name") as string ?? ""] = a;
            foreach (var a in list)
            {
                Dictionary<string, object> k;
                if (!known.TryGetValue(a.Id, out k)) continue;
                var m = Regex.Match(Item(k, a.Done ? "icon" : "icongray") as string ?? "", "/([0-9]+)/([0-9a-f]{40}\\.(jpg|png))$");
                if (m.Success) a.Picture = m.Groups[1].Value + "/" + m.Groups[2].Value;
            }
        }

        // The file on this PC, downloaded the first time. Only the name is taken from the answer above; the server is always Steam's own.
        public static string PictureFile(string picture)
        {
            var file = Path.Combine(Store.DataDir, "covers", "steam", "achievements", picture.Replace('/', '-'));
            if (File.Exists(file)) return file;
            var data = Covers.Bytes(Pictures + picture);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var part = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(part, data);
            try { File.Move(part, file); }
            catch (IOException) { File.Delete(part); } // two achievements may share a picture
            return file;
        }

        // Newer games keep their pictures under a random name. The store tells which; it needs no key and gets the game's number only.
        public static string StoreCover(string id)
        {
            var ask = "{\"ids\":[{\"appid\":" + id + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_assets\":true}}";
            string text;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var w = new WebClient()) text = Encoding.UTF8.GetString(w.DownloadData(Server + "IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(ask)));
            var m = Regex.Match(text, "\"library_capsule_2x\"\\s*:\\s*\"([0-9A-Za-z_/]+\\.jpg)\"");
            return m.Success ? id + "/" + m.Groups[1].Value : null;
        }
    }
}
