using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace EmuLauncher
{
    // Graphics presets for three emulators. Choosing one writes a few values into the emulator's own settings file, once.
    // The whole file is copied before the first change, and that copy is never written again.
    static class Presets
    {
        public static readonly string[] Names = { "fast", "balanced", "pretty" };

        class Key { public string Section, Name; public string[] Values; } // in the order of Names

        static Key K(string section, string name, string fast, string balanced, string pretty) { return new Key { Section = section, Name = name, Values = new[] { fast, balanced, pretty } }; }

        // checked against the source of DuckStation, PCSX2 2.8.2 and PPSSPP 2.0.1
        static readonly Dictionary<string, Key[]> all = new Dictionary<string, Key[]>
        {
            { "duckstation", new[] { K("GPU", "ResolutionScale", "2", "4", "8"), K("GPU", "PGXPEnable", "false", "true", "true"), K("GPU", "Multisamples", "1", "1", "2") } },
            { "pcsx2", new[] { K("EmuCore/GS", "upscale_multiplier", "1", "3", "6"), K("EmuCore/GS", "MaxAnisotropy", "0", "4", "16"), K("EmuCore/GS", "accurate_blending_unit", "1", "1", "2") } },
            { "ppsspp", new[] { K("Graphics", "InternalResolution", "2", "5", "10"), K("Graphics", "AnisotropyLevel", "0", "3", "4"), K("Graphics", "TexScalingLevel", "1", "1", "3") } },
        };

        public static bool Has(string id) { return all.ContainsKey(id); }

        public class Trouble : Exception { public Trouble(string text) : base(text) { } }

        // ---------- where the files are ----------

        // The rules of the emulators themselves, portable copies included. The file does not have to be there.
        public static string FileOf(string id, string exe) { return FileOf(id, exe, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); }

        internal static string FileOf(string id, string exe, string docs, string local)
        {
            var home = Path.GetDirectoryName(exe);
            Func<string, bool> beside = name => File.Exists(Path.Combine(home, name));
            if (id == "duckstation")
            {
                var root = beside("portable.txt") || beside("settings.ini") ? home : Directory.Exists(Path.Combine(docs, "DuckStation")) ? Path.Combine(docs, "DuckStation") : Path.Combine(local, "DuckStation");
                return Path.Combine(root, "settings.ini");
            }
            if (id == "pcsx2")
            {
                var root = Path.Combine(docs, "PCSX2");
                if (beside("portable.txt")) root = Path.GetFullPath(Path.Combine(home, FirstLine(Path.Combine(home, "portable.txt")))); // may name a folder
                else if (beside("portable.ini")) root = home;
                return Path.Combine(root, @"inis\PCSX2.ini");
            }
            const string ini = @"PSP\SYSTEM\ppsspp.ini";
            if (beside("installed.txt"))
            {
                var named = FirstLine(Path.Combine(home, "installed.txt"));
                return Path.Combine(named == "" ? Path.Combine(docs, "PPSSPP") : Path.GetFullPath(Path.Combine(home, named)), ini);
            }
            var stick = Path.Combine(home, "memstick", ini);
            var other = Path.Combine(docs, "PPSSPP", ini); // where it goes when it may not write beside the program
            return !File.Exists(stick) && File.Exists(other) ? other : stick;
        }

        static string FirstLine(string file) { return (File.ReadLines(file, Encoding.UTF8).FirstOrDefault() ?? "").Trim(); }

        public static string CopyOf(string file) { return file + ".before-playlist"; }

        // ---------- changing them ----------

        // Every byte outside the values stays as it is, so the text is read one letter per byte.
        internal static readonly Encoding Bytes = Encoding.GetEncoding(28591);

        // Calls act with the section, the name and the value of each line; what it returns replaces the value, null leaves it.
        internal static string Edit(string text, Func<string, string, string, string> act)
        {
            var made = new StringBuilder(text.Length + 64);
            string section = "";
            for (int at = 0; at < text.Length; )
            {
                int end = text.IndexOf('\n', at);
                end = end < 0 ? text.Length : end + 1;
                var line = text.Substring(at, end - at);
                at = end;
                var bare = line.TrimStart('\u00EF', '\u00BB', '\u00BF').Trim(); // the mark some files begin with
                int eq = line.IndexOf('=');
                if (bare.StartsWith("[") && bare.EndsWith("]")) section = bare.Substring(1, bare.Length - 2).Trim();
                else if (eq > 0 && !bare.StartsWith(";") && !bare.StartsWith("#"))
                {
                    int from = eq + 1;
                    while (from < line.Length && (line[from] == ' ' || line[from] == '\t')) from++;
                    var value = line.Substring(from).TrimEnd();
                    var now = act(section, line.Substring(0, eq).Trim(), value);
                    if (now != null) line = line.Substring(0, from) + now + line.Substring(from + value.Length);
                }
                made.Append(line);
            }
            return made.ToString();
        }

        static Key Find(string id, string section, string name) { return all[id].FirstOrDefault(k => k.Section == section && k.Name == name); }

        // Returns the names that are not in the file and were passed over. Throws a Trouble that says why nothing was changed.
        public static List<string> Use(string id, string exe, string preset)
        {
            int which = Array.IndexOf(Names, preset);
            return Change(id, exe, k => k.Values[which], true);
        }

        // Puts back only the values a preset changes, so what was changed since, such as the buttons, stays.
        public static List<string> Restore(string id, string exe)
        {
            var copy = CopyOf(FileOf(id, exe));
            if (!File.Exists(copy)) throw new Trouble(L.F("File not found: {0}", copy));
            var old = new Dictionary<Key, string>();
            Edit(File.ReadAllText(copy, Bytes), (section, name, value) => { var k = Find(id, section, name); if (k != null) old[k] = value; return null; });
            return Change(id, exe, k => { string v; return old.TryGetValue(k, out v) ? v : null; }, false);
        }

        static List<string> Change(string id, string exe, Func<Key, string> want, bool keep)
        {
            var file = FileOf(id, exe);
            if (!File.Exists(file)) throw new Trouble(L.F("Its settings file was not found: {0}. Open the emulator once, then try again.", file));
            if (Runs(id, exe)) throw new Trouble(L.T("The emulator is open. Close it first, then choose again."));
            var before = File.ReadAllBytes(file);
            var seen = new HashSet<Key>();
            var made = Bytes.GetBytes(Edit(Bytes.GetString(before), (section, name, value) =>
            {
                var k = Find(id, section, name);
                var now = k == null ? null : want(k);
                if (now != null) seen.Add(k);
                return now;
            }));
            var missing = all[id].Where(k => !seen.Contains(k)).Select(k => k.Name).ToList();
            if (seen.Count == 0) throw new Trouble(L.F("None of the settings were found in {0}, so nothing was changed.", file));

            var copy = CopyOf(file);
            if (keep && !File.Exists(copy))
            {
                // under another name first, so that a copy cut short is never taken for the real one
                var part = copy + ".tmp";
                File.WriteAllBytes(part, before);
                File.Move(part, copy);
            }
            if (made.SequenceEqual(before)) return missing;
            var tmp = file + ".playlist-tmp";
            File.WriteAllBytes(tmp, made);
            try
            {
                if (Runs(id, exe)) throw new Trouble(L.T("The emulator is open. Close it first, then choose again."));
                File.Replace(tmp, file, null);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            return missing;
        }

        // any copy of it, not only the chosen one: they may share the file
        internal static bool Runs(string id, string exe)
        {
            var own = Path.GetFileNameWithoutExtension(exe);
            foreach (var p in Win32.Programs())
                if (p.Name.StartsWith(id, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(p.Name).Equals(own, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public partial class App
    {
        void OnPreset(Emulator emu, string act)
        {
            if (act == "mine")
            {
                bool had = emu.Setting.Preset != null;
                emu.Setting.Preset = null;
                Save();
                emu.Refresh();
                if (had) SetStatus(L.F("Playlist leaves the settings of {0} alone from now on. The last preset is still in them; Restore original takes it out.", emu.Name));
                return;
            }
            try
            {
                var missing = act == "original" ? Presets.Restore(emu.Id, emu.Setting.Path) : Presets.Use(emu.Id, emu.Setting.Path, act);
                emu.Setting.Preset = act == "original" ? null : act;
                Save();
                Sounds.Play(Sfx.Success);
                SetStatus(L.F(act == "original" ? "{0} has its earlier graphics settings back." : "The graphics settings of {0} were changed.", emu.Name)
                    + (missing.Count == 0 ? "" : " " + L.F("Not found and passed over: {0}", string.Join(", ", missing))));
            }
            catch (Exception ex)
            {
                Sounds.Play(Sfx.Warn);
                SetStatus(ex is Presets.Trouble ? emu.Name + ": " + ex.Message : L.F("The settings of {0} could not be changed: {1}", emu.Name, ex.Message));
            }
            emu.Refresh(); // the buttons show what is really chosen
        }
    }
}
