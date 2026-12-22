using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace EmuLauncher
{
    public class Emulator : INotifyPropertyChanged
    {
        public string Id, WingetId, FolderKey;
        public string[] ExeNames;
        public string Name { get; set; }
        public string Systems { get; set; }
        public string Site { get; set; } // the official download page
        public string NoteText, NoteFolder;
        public string Note { get { return NoteText == null ? null : L.F(NoteText, NoteFolder); } }
        public EmulatorSetting Setting;

        public bool Found { get { return !string.IsNullOrEmpty(Setting.Path) && File.Exists(Setting.Path); } }
        public bool NotFound { get { return !Found; } }
        public string PathText { get { return Found ? Setting.Path : L.T("Not found on this PC"); } }

        public string Args
        {
            get { return string.IsNullOrWhiteSpace(Setting.Args) ? DefaultArgs : Setting.Args; }
            set { Setting.Args = string.IsNullOrWhiteSpace(value) || value == DefaultArgs ? null : value; }
        }

        bool IsRmg { get { return Found && Path.GetFileName(Setting.Path).StartsWith("RMG", StringComparison.OrdinalIgnoreCase); } }

        string DefaultArgs
        {
            get
            {
                switch (Id)
                {
                    case "duckstation":
                    case "pcsx2": return "{fs} -batch -- {rom}";
                    case "mesen": return "{rom} {fs}";
                    case "n64": return IsRmg ? "{fs} --quit-after-emulation {rom}" : "{rom}";
                    default: return "{fs} {rom}";
                }
            }
        }

        string FullscreenFlag
        {
            get
            {
                switch (Id)
                {
                    case "mgba": return "-f";
                    case "duckstation":
                    case "pcsx2": return "-fullscreen";
                    default: return "--fullscreen";
                }
            }
        }

        public string BuildArgs(string rom, bool fullscreen)
        {
            return Args.Replace("{fs}", fullscreen ? FullscreenFlag : "").Replace("{rom}", Inner(rom) + "\"" + rom + "\"").Trim();
        }

        // melonDS has to be told which file inside an archive is the game
        string Inner(string rom)
        {
            if (Id != "melonds" || !rom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return "";
            var exts = GameSystem.Get("nds").Extensions;
            using (var zip = ZipFile.OpenRead(rom))
            {
                var e = zip.Entries.FirstOrDefault(x => exts.Contains(Path.GetExtension(x.FullName).ToLowerInvariant()));
                return e == null ? "" : "-a \"" + e.FullName + "\" ";
            }
        }

        public ProcessStartInfo StartInfo(string args)
        {
            var info = new ProcessStartInfo(Setting.Path, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Setting.Path) };
            // mGBA and melonDS bind raw button numbers. SDL's HIDAPI driver numbers a DualSense differently from DirectInput,
            // so turn it off to keep the numbers in their config files valid.
            if (Id == "mgba" || Id == "melonds") info.EnvironmentVariables["SDL_JOYSTICK_HIDAPI"] = "0";
            return info;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(null));
        }

        public static Emulator[] Create(LibraryData data)
        {
            var list = new[]
            {
                new Emulator { Id = "mgba", Site = "https://mgba.io/downloads.html", Name = "mGBA", Systems = "Game Boy, Color, Advance", WingetId = "JeffreyPfau.mGBA",
                    FolderKey = "mgba", ExeNames = new[] { "mGBA.exe" } },
                new Emulator { Id = "melonds", Site = "https://melonds.kuribo64.net/downloads.php", Name = "melonDS", Systems = "Nintendo DS", WingetId = "melonDS.melonDS",
                    FolderKey = "melonds", ExeNames = new[] { "melonDS.exe" } },
                new Emulator { Id = "azahar", Site = "https://github.com/azahar-emu/azahar/releases", Name = "Azahar", Systems = "Nintendo 3DS", WingetId = "AzaharEmu.Azahar",
                    FolderKey = "azahar", ExeNames = new[] { "azahar.exe" },
                    NoteText = "Plays decrypted .3ds, .cci, .cxi and .3dsx files. A .cia file has to be installed inside Azahar." },
                new Emulator { Id = "mesen", Site = "https://github.com/SourMesen/Mesen2/releases", Name = "Mesen", Systems = "NES", WingetId = "SourMesen.Mesen2",
                    FolderKey = "mesen", ExeNames = new[] { "Mesen.exe" } },
                new Emulator { Id = "n64", Site = "https://www.pj64-emu.com/windows-downloads", Name = "Project64", Systems = "Nintendo 64", WingetId = "Project64.Project64",
                    FolderKey = "project64", ExeNames = new[] { "RMG.exe", "Project64.exe" },
                    NoteText = "RMG also works: choose RMG.exe with Browse. Project64 keeps its own fullscreen setting." },
                new Emulator { Id = "duckstation", Site = "https://github.com/stenzek/duckstation/releases", Name = "DuckStation", Systems = "PlayStation", WingetId = "Stenzek.DuckStation",
                    FolderKey = "duckstation", ExeNames = new[] { "duckstation-qt*.exe" },
                    NoteText = "Needs a PS1 BIOS from your own console, placed in {0}", NoteFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"DuckStation\bios") },
                new Emulator { Id = "pcsx2", Site = "https://pcsx2.net/downloads/", Name = "PCSX2", Systems = "PlayStation 2", WingetId = "PCSX2Team.PCSX2",
                    FolderKey = "pcsx2", ExeNames = new[] { "pcsx2-qt*.exe" },
                    NoteText = "Needs a PS2 BIOS from your own console, placed in {0}", NoteFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"PCSX2\bios") },
                new Emulator { Id = "ppsspp", Site = "https://www.ppsspp.org/download/", Name = "PPSSPP", Systems = "PSP", WingetId = "PPSSPPTeam.PPSSPP",
                    FolderKey = "ppsspp", ExeNames = new[] { "PPSSPPWindows64.exe", "PPSSPPWindows.exe" } },
            };
            foreach (var e in list)
            {
                EmulatorSetting s;
                if (!data.Emulators.TryGetValue(e.Id, out s) || s == null) data.Emulators[e.Id] = s = new EmulatorSetting();
                e.Setting = s;
            }
            return list;
        }

        // Looks in .\emulators first, then where winget and the installers put things.
        public string Locate()
        {
            var own = Path.Combine(Store.AppDir, "emulators");
            var hit = Find(own, 4);
            if (hit != null) return hit;

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            foreach (var root in new[] { Path.Combine(local, @"Microsoft\WinGet\Packages"), Path.Combine(pf, @"WinGet\Packages"),
                                         Path.Combine(local, "Programs"), pf, pf86 })
                foreach (var d in SafeDirs(root))
                    if (Path.GetFileName(d).IndexOf(FolderKey, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hit = Find(d, 3);
                        if (hit != null) return hit;
                    }
            return null;
        }

        string Find(string dir, int depth)
        {
            if (!Directory.Exists(dir)) return null;
            foreach (var pattern in ExeNames)
            {
                try
                {
                    var f = Directory.GetFiles(dir, pattern).FirstOrDefault();
                    if (f != null) return f;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (depth > 0)
                foreach (var d in SafeDirs(dir))
                {
                    var f = Find(d, depth - 1);
                    if (f != null) return f;
                }
            return null;
        }

        static IEnumerable<string> SafeDirs(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
    }
}
