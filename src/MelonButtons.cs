using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EmuLauncher
{
    // melonDS starts without any controller buttons. This gives it those of a DualSense or DualShock 4, but only while none are set,
    // so buttons that somebody chose are never touched.
    static class MelonButtons
    {
        // The numbers of DirectInput, see Emulator.StartInfo. The directions answer to both the direction buttons and the left stick.
        static readonly Dictionary<string, string> sony = new Dictionary<string, string>
        {
            { "A", "2" }, { "B", "1" }, { "X", "3" }, { "Y", "0" }, { "L", "4" }, { "R", "5" }, { "Select", "8" }, { "Start", "9" },
            { "Up", "17891585" }, { "Down", "16843012" }, { "Left", "1114376" }, { "Right", "65794" },
        };
        const string Section = "Instance0.Joystick";

        // The rules of melonDS itself: a folder "portable" beside the program, else beside the program, else the profile of the user.
        internal static string FileOf(string exe, string roaming)
        {
            var home = Path.GetDirectoryName(exe);
            var portable = Path.Combine(home, "portable");
            if (Directory.Exists(portable)) return Path.Combine(portable, "melonDS.toml");
            var beside = Path.Combine(home, "melonDS.toml");
            var other = Path.Combine(roaming, @"melonDS\melonDS.toml");
            return !File.Exists(beside) && File.Exists(other) ? other : beside;
        }

        // The text with the buttons in it, or null when there is nothing to do
        internal static string Fill(string text)
        {
            var seen = new HashSet<string>();
            bool section = false, chosen = false;
            Presets.Edit(text, (s, name, value) =>
            {
                if (s != Section) return null;
                section = true;
                if (!sony.ContainsKey(name)) return null;
                seen.Add(name);
                if (value != "-1") chosen = true;
                return null;
            });
            if (chosen) return null;
            var end = text.Contains("\r\n") ? "\r\n" : "\n";
            var missing = string.Concat(sony.Where(b => !seen.Contains(b.Key)).Select(b => b.Key + " = " + b.Value + end));
            if (!section)
            {
                if (text.Contains("[" + Section + "]")) return null; // there, but empty or written in a way not known here
                // melonDS 1.1 crashes while it saves, and leaves an empty file, when the section above this one is not written out
                bool above = text.Split('\n').Any(l => l.Trim() == "[Instance0]");
                return text + (text == "" || text.EndsWith("\n") ? "" : end) + (text == "" ? "" : end)
                    + (above ? "" : "[Instance0]" + end + "JoystickID = 0" + end + end) + "[" + Section + "]" + end + missing;
            }
            var made = Presets.Edit(text, (s, name, value) => { string v; return s == Section && sony.TryGetValue(name, out v) ? v : null; });
            var head = "[" + Section + "]";
            int at = made.IndexOf(head, StringComparison.Ordinal);
            int line = at < 0 ? -1 : made.IndexOf('\n', at);
            return line < 0 ? null : made.Insert(line + 1, missing);
        }

        public static void Prepare(string exe)
        {
            if (Pad.Kind != "DualSense" && Pad.Kind != "DualShock 4") return; // other controllers count their buttons differently
            try
            {
                if (Presets.Runs("melonds", exe)) return; // it would write its own over them
                Write(FileOf(exe, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
            }
            catch (IOException) { } // the game opens all the same
            catch (UnauthorizedAccessException) { }
        }

        internal static void Write(string file)
        {
            bool there = File.Exists(file);
            if (!there && File.Exists(Path.ChangeExtension(file, ".ini"))) return; // melonDS takes over the settings of its older versions first
            var before = there ? File.ReadAllBytes(file) : new byte[0];
            var made = Fill(Presets.Bytes.GetString(before));
            if (made == null) return;
            var tmp = file + ".playlist-tmp";
            File.WriteAllBytes(tmp, Presets.Bytes.GetBytes(made));
            try
            {
                if (there) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
