using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmuLauncher
{
    public class GameSystem
    {
        public string Id, EmulatorId;
        public string Name { get; set; }
        public Icon Icon { get; set; }
        public string[] Extensions;   // extensions that identify the system on their own
        public string[] FolderHints;  // folder names used when the file itself is ambiguous

        // the rest is the user's choice, see SystemEntry
        public const string OwnPrefix = "my-";
        public bool Own { get { return Id.StartsWith(OwnPrefix); } }
        public bool Removed;
        public string Folder;         // only for the user's own systems, like the emulator
        public Emulator Emulator;

        public bool InFolder(string file)
        {
            if (Folder != null && file.StartsWith(Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            return System.IO.Path.GetDirectoryName(file).ToLowerInvariant().Split('\\').Any(FolderHints.Contains);
        }

        static GameSystem Make(string id, string name, string emu, string exts, string hints)
        {
            return new GameSystem
            {
                Id = id, Name = name, EmulatorId = emu, Icon = Icon.Get(id.StartsWith(OwnPrefix) ? "own" : id),
                Extensions = exts.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries),
                FolderHints = hints.Split('|')
            };
        }

        // every system in the user's order, the removed ones included
        public static GameSystem[] All { get; private set; }

        static GameSystem() { All = BuiltIn; }

        // Takes over the saved choice and completes it with the systems it does not mention yet.
        public static void Use(List<SystemEntry> entries)
        {
            entries.RemoveAll(e => e == null || e.Id == null || (e.Id.StartsWith(OwnPrefix) ? string.IsNullOrWhiteSpace(e.Name) : !BuiltIn.Any(s => s.Id == e.Id)));
            foreach (var s in BuiltIn.Where(s => !entries.Any(e => e.Id == s.Id)).ToList()) entries.Add(new SystemEntry { Id = s.Id });
            All = entries.GroupBy(e => e.Id).Select(g => g.First()).Select(e =>
            {
                var s = BuiltIn.FirstOrDefault(b => b.Id == e.Id);
                if (s == null)
                {
                    s = Make(e.Id, e.Name, null, e.Extensions ?? "", e.Name.ToLowerInvariant());
                    s.Folder = e.Folder;
                    s.Emulator = Emulator.ForOwn(e);
                }
                s.Removed = e.Removed;
                return s;
            }).ToArray();
        }

        public static readonly GameSystem[] BuiltIn =
        {
            Make("gb",  "Game Boy",         "mgba", ".gb .sgb",       "gb|game boy|gameboy"),
            Make("gbc", "Game Boy Color",   "mgba", ".gbc .cgb",      "gbc|game boy color|gameboy color"),
            Make("gba", "Game Boy Advance", "mgba", ".gba .agb",      "gba|game boy advance|gameboy advance"),
            Make("nds", "Nintendo DS",      "melonds", ".nds .dsi .srl", "nds|ds|nintendo ds"),
            Make("3ds", "Nintendo 3DS",     "azahar", ".3ds .cci .cxi .3dsx .zcci .zcxi .z3dsx", "3ds|nintendo 3ds"),
            Make("nes", "NES",              "mesen", ".nes .fds .unf .unif", "nes|famicom|fc|nintendo entertainment system"),
            Make("n64", "Nintendo 64",      "n64", ".n64 .z64 .v64", "n64|nintendo 64|nintendo64"),
            Make("ps1", "PlayStation",      "duckstation", "",               "ps1|psx|psone|playstation|playstation 1|sony playstation"),
            Make("ps2", "PlayStation 2",    "pcsx2", "",               "ps2|playstation 2|playstation2|sony playstation 2"),
            Make("psp", "PSP",              "ppsspp", "",               "psp|playstation portable|sony psp"),
            Make("steam", "Steam",          "steam", "",               "steam"),
            Make("pc",  "PC",               null, "",                  "pc"),
        };

        public static GameSystem Get(string id) { return All.FirstOrDefault(s => s.Id == id); }
    }

    public class Game : INotifyPropertyChanged
    {
        public string Path { get; set; }
        public string Title { get; set; }
        public string SystemId { get; set; }
        public bool Favorite { get; set; }
        public bool Hidden { get; set; }
        public string CoverPath { get; set; }
        public bool NoAutoCover { get; set; } // the user removed the cover, so do not fetch one again
        public DateTime? LastPlayed { get; set; }
        public double PlaySeconds { get; set; }

        public int RetroId { get; set; } // the game on RetroAchievements: 0 not looked for or not found, -1 the user says there is none

        public bool Owned { get; set; } // in the connected Steam account
        public bool NotInstalled { get; set; } // a Steam game that is not on this PC

        // only for PC games
        public string Args { get; set; }
        public string StartIn { get; set; }
        public string ProcessName { get; set; } // the program to wait for, when a launcher stands in between

        [ScriptIgnore] public bool Missing { get; set; }
        [ScriptIgnore] public bool Busy { get; set; } // the cover is being enlarged right now
        [ScriptIgnore] public string Folder { get; set; } // where Steam installed the game
        [ScriptIgnore] public string InstallText { get; set; } // how far Steam is with installing it; null when it is not
        [ScriptIgnore] public double InstallPercent { get; set; } // below zero when Steam does not say
        [ScriptIgnore] public bool Removing { get; set; }
        [ScriptIgnore] public bool Installing { get { return (NotInstalled || Removing) && InstallText != null; } } // or being removed
        string Absent { get { return InstallText ?? L.T("Not installed"); } }
        [ScriptIgnore] public bool IsSteam { get { return SystemId == "steam"; } }
        [ScriptIgnore] public bool IsPc { get { return SystemId == "pc"; } }
        [ScriptIgnore] public bool IsLink { get { return IsPc && Path.Contains("://"); } } // opened by its address, there is no file
        [ScriptIgnore] public GameSystem System { get { return GameSystem.Get(SystemId); } }
        string hd, hdFor;
        // the enlarged copy of an emulator game's cover when there is one, otherwise the cover itself
        [ScriptIgnore]
        public string ShownCover
        {
            get
            {
                if (CoverPath == null || IsSteam || !Upscale.Enabled) return CoverPath;
                if (hd == null || hdFor != CoverPath) { hdFor = CoverPath; hd = Upscale.Existing(CoverPath); }
                return hd ?? CoverPath;
            }
        }
        // extra-wide artwork that goes with the automatic cover
        [ScriptIgnore] public string WidePath { get { return IsSteam && Steam.OwnsCover(CoverPath) ? SteamArt.WidePath(Path.Substring(Steam.Scheme.Length)) : null; } }
        [ScriptIgnore] public bool HasCover { get { return CoverPath != null; } }
        [ScriptIgnore] public string Subtitle { get { return Missing ? L.T("File not found") : (NotInstalled || Removing ? Absent : System.Name) + (LastPlayed == null ? "" : " · " + Format.Duration(PlaySeconds)); } }
        [ScriptIgnore] public string PlayedText { get { return (NotInstalled || Removing ? Absent + " · " : "") + (LastPlayed == null ? L.T("Not played yet") : L.F("Played {0}", Format.Ago(LastPlayed.Value))); } }
        [ScriptIgnore] public string AccessibleName { get { return Title + ", " + System.Name; } }

        BitmapImage image;
        string imagePath;

        [ScriptIgnore]
        public ImageSource CoverImage
        {
            get
            {
                var path = ShownCover;
                if (path == null) return null;
                if (image != null && imagePath == path) return image;
                try
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    b.DecodePixelWidth = 480;
                    b.UriSource = new Uri(path);
                    b.EndInit();
                    b.Freeze();
                    image = b;
                    imagePath = path;
                    return b;
                }
                catch (Exception) { return null; } // unreadable image: the tile stays empty rather than crashing
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(null));
        }
    }

    public class RomFolder
    {
        public string Path { get; set; }
    }

    public class EmulatorSetting
    {
        public string Path { get; set; }
        public string Args { get; set; }
        public string Preset { get; set; } // the graphics preset chosen last; null leaves the emulator alone
    }

    // A website on the browser page
    public class WebLink
    {
        public string Name { get; set; }
        public string Url { get; set; }
        [ScriptIgnore] public string Host { get { Uri u; return Uri.TryCreate(Url, UriKind.Absolute, out u) ? u.Host.StartsWith("www.") ? u.Host.Substring(4) : u.Host : ""; } }
        [ScriptIgnore] public string Letter { get { return string.IsNullOrEmpty(Name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant(); } }
        [ScriptIgnore] public string RemoveName { get { return L.T("Remove") + ": " + Name; } }
    }

    // The place of a system in the list, and everything about one that the user added.
    public class SystemEntry
    {
        public string Id { get; set; }
        public bool Removed { get; set; }
        public string Name { get; set; }
        public string Extensions { get; set; }
        public string Folder { get; set; }
        public EmulatorSetting Emulator { get; set; }
    }

    public class LibraryData
    {
        public LibraryData()
        {
            Games = new List<Game>();
            Folders = new List<RomFolder>();
            Systems = new List<SystemEntry>();
            SteamFolders = new List<string>();
            Emulators = new Dictionary<string, EmulatorSetting>();
            Fullscreen = true;
            AutoCovers = true;
            AutoUpdate = true;
            UpscaleCovers = true;
            Animations = true;
            CoverFlow = true;
            SteamGames = true;
            SteamOwned = true;
            Links = new List<WebLink>
            {
                new WebLink { Name = "Google", Url = "https://www.google.com/" }, new WebLink { Name = "YouTube", Url = "https://www.youtube.com/" },
                new WebLink { Name = "Steam", Url = "https://store.steampowered.com/" }
            };
            Sounds = true;
            Volume = 35;
            Touchpad = true;
            Rumble = true;
            RumbleLevel = "light";
            Music = true;
            MusicVolume = 40;
            Bindings = new Dictionary<string, string>();
            Language = "th";
            Theme = "dark";
            AutoBackup = true;
            SaverMinutes = 5;
        }
        public List<Game> Games { get; set; }
        public List<RomFolder> Folders { get; set; }
        public List<SystemEntry> Systems { get; set; }
        public List<string> SteamFolders { get; set; } // Steam libraries added by hand
        public Dictionary<string, EmulatorSetting> Emulators { get; set; }
        public bool Fullscreen { get; set; }
        public bool AutoCovers { get; set; }
        public bool AutoUpdate { get; set; } // only looks for a new version; installing is always up to the user
        public bool UpscaleCovers { get; set; }
        public bool Animations { get; set; }
        public bool Performance { get; set; } // a lighter backdrop and glass
        public bool FullConsole { get; set; } // Windows Explorer is closed while the app is open
        public bool CoverFlow { get; set; } // game pages as a row of covers instead of a grid
        public bool SteamGames { get; set; }
        public List<WebLink> Links { get; set; } // shortcuts on the browser page
        public string Browser { get; set; } // what opens websites: null is the app itself, "windows" the Windows default, otherwise a program
        public string OwnBrowser { get; set; } // one chosen by hand, so that it stays in the list
        public bool SteamOwned { get; set; } // with an account: also the games that are not installed
        public bool Sounds { get; set; }
        public int Volume { get; set; } // 0 to 100
        public bool Music { get; set; }
        public int MusicVolume { get; set; } // 0 to 100
        public Dictionary<string, string> Bindings { get; set; } // launcher controls that differ from the defaults
        public bool Touchpad { get; set; } // the touchpad of a Sony controller moves the mouse pointer
        public bool Rumble { get; set; } // short pulses in the controller when moving and selecting
        public string RumbleLevel { get; set; } // faint, light or normal
        public string PadIcons { get; set; } // whose controller buttons are shown: sony, xbox, nintendo; auto or null follows the controller
        public string Language { get; set; } // th or en
        public string Theme { get; set; } // dark or light
        public bool AutoBackup { get; set; }
        public string BackupFolder { get; set; } // null is the usual one in Documents
        public int SaverMinutes { get; set; } // without input until the covers drift across the screen; 0 never
    }

    public static class Store
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string DataDir = Path.Combine(AppDir, "data");
        static readonly string FilePath = Path.Combine(DataDir, "library.json");

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        // warning is set when the saved library could not be read
        public static LibraryData Load(out string warning)
        {
            warning = null;
            if (!File.Exists(FilePath)) return Fresh();
            try
            {
                var data = Json().Deserialize<LibraryData>(File.ReadAllText(FilePath, Encoding.UTF8));
                if (data == null) throw new InvalidDataException("empty file");
                if (data.Links == null) data.Links = new List<WebLink>();
                if (data.Systems == null) data.Systems = new List<SystemEntry>();
                GameSystem.Use(data.Systems); // first, because games of the user's own systems need them
                data.Games.RemoveAll(g => g.Path == null || g.System == null);
                foreach (var g in data.Games)
                    if (g.LastPlayed != null) g.LastPlayed = g.LastPlayed.Value.ToLocalTime();
                return data;
            }
            catch (Exception ex)
            {
                var backup = FilePath + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bad";
                File.Copy(FilePath, backup, true);
                warning = L.F("The game library could not be read, so a new one was started. The old file is kept at:\n{0}\n\n{1}", backup, ex.Message);
                return Fresh();
            }
        }

        // for backups: the library as text, and back again. Read throws when the text is not a library.
        public static string Write(LibraryData data) { return Json().Serialize(data); }

        public static LibraryData Read(string json)
        {
            LibraryData data;
            try { data = Json().Deserialize<LibraryData>(json); }
            catch (Exception ex) { throw new InvalidDataException(ex.Message); }
            if (data == null || data.Games == null || data.Emulators == null || data.Folders == null) throw new InvalidDataException(L.T("This is not a backup made by Playlist."));
            data.Games.RemoveAll(g => g == null || g.Path == null);
            return data;
        }

        public static void Replace(string json)
        {
            Read(json);
            Put(json);
        }

        static LibraryData Fresh()
        {
            var data = new LibraryData();
            GameSystem.Use(data.Systems);
            return data;
        }

        public static void Save(LibraryData data) { Put(Json().Serialize(data)); }

        static void Put(string json)
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }

    public static class Format
    {
        public static string Duration(double seconds)
        {
            var t = TimeSpan.FromSeconds(seconds);
            if (t.TotalMinutes < 1) return L.T("under 1 min");
            return t.TotalHours < 1 ? L.F("{0} min", t.Minutes) : L.F("{0} h {1} min", (int)t.TotalHours, t.Minutes);
        }

        public static string Ago(DateTime when)
        {
            var now = DateTime.Now;
            var t = now - when;
            if (t.TotalMinutes < 2) return L.T("just now");
            if (t.TotalHours < 1) return L.F("{0} min ago", (int)t.TotalMinutes);
            if (when.Date == now.Date) return L.F("today at {0}", when.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            if (when.Date == now.Date.AddDays(-1)) return L.T("yesterday");
            if (t.TotalDays < 7) return L.F("{0} days ago", (int)Math.Ceiling(t.TotalDays));
            return when.ToString("d MMM yyyy", L.Thai ? new System.Globalization.CultureInfo("th-TH") : System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public static class Titles
    {
        public static string FromPath(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.Equals("EBOOT", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileName(Path.GetDirectoryName(path));
            var original = name;
            var disc = Regex.Match(name, @"\((?:Disc|Disk|CD)\s*(\w+)[^)]*\)", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"^[A-Z]{4}[_-]\d{3}\.?\d{2}[. _-]+", "");
            name = Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " ").Replace('_', ' ');
            name = Regex.Replace(name, @"^(.+?), (The|A|An)\b(.*)$", "$2 $1$3");
            name = Regex.Replace(name, @"\s+", " ").Trim();
            if (name.Length == 0) name = original;
            if (disc.Success) name += " (Disc " + disc.Groups[1].Value + ")";
            return name;
        }
    }
}
