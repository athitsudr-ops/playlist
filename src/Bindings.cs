using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;

namespace EmuLauncher
{
    public enum Device { Key, Mouse, Pad }

    // One chip in the controls table: what one device does for one action. State is what the chip shows.
    public class BindSlot : INotifyPropertyChanged
    {
        public BindRow Row;
        public Device Device;
        public string Default;
        public string Value;    // "" when nothing is set
        string state;           // null, listening or conflict

        public string State
        {
            get { return state ?? (Value == "" ? "unset" : "set"); }
            set { state = value; Refresh(); }
        }
        public string Text
        {
            get
            {
                if (state == "listening") return L.T(Device == Device.Key ? "Press a key..." : Device == Device.Mouse ? "Press a mouse button..." : "Press a button...");
                return Value == "" ? L.T("Not set") : Binds.Show(Device, Value);
            }
        }
        public string Spoken { get { return Row.Name + ", " + L.T(Device == Device.Key ? "Keyboard" : Device == Device.Mouse ? "Mouse" : "Controller") + ": " + Text; } }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(null)); }
    }

    public class BindRow : INotifyPropertyChanged
    {
        public string Id, Label;
        public string Name { get { return L.T(Label); } }
        public BindSlot Key { get; set; }
        public BindSlot Mouse { get; set; }
        public BindSlot Pad { get; set; }
        public BindSlot[] Slots { get { return new[] { Key, Mouse, Pad }; } }
        public bool IsChanged { get { return Slots.Any(s => s.Value != s.Default); } }
        string message;
        public string Message { get { return message; } set { message = value; Refresh(); } }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh()
        {
            foreach (var s in Slots) s.Refresh();
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(null));
        }
    }

    // What the keyboard, mouse and controller do in the launcher. Only differences from the defaults are saved.
    public class Binds
    {
        public readonly BindRow[] Rows;
        readonly Dictionary<string, string> saved;

        public Binds(Dictionary<string, string> saved)
        {
            this.saved = saved;
            Rows = new[]
            {
                Make("up", "Move up", "Up", "", "Up"), Make("down", "Move down", "Down", "", "Down"),
                Make("left", "Move left", "Left", "", "Left"), Make("right", "Move right", "Right", "", "Right"),
                Make("confirm", "Select or play", "Enter", "", "South"),
                Make("back", "Go back", "Backspace", "X1", "East"),
                Make("favorite", "Add or remove favorite", "F", "", "West"),
                Make("more", "Game options", "M", "Middle", "North"),
                Make("prev", "Previous section", "Q", "", ""), Make("next", "Next section", "E", "X2", ""),
                Make("search", "Search", "Ctrl+F", "", "Select"),
                Make("fullscreen", "Fullscreen on or off", "F11", "", "Start"),
            };
        }

        BindRow Make(string id, string label, string key, string mouse, string pad)
        {
            var row = new BindRow { Id = id, Label = label };
            row.Key = Slot(row, Device.Key, key);
            row.Mouse = Slot(row, Device.Mouse, mouse);
            row.Pad = Slot(row, Device.Pad, pad);
            return row;
        }

        BindSlot Slot(BindRow row, Device d, string normal)
        {
            string value;
            if (!saved.TryGetValue(row.Id + "." + d, out value) || value == null) value = normal;
            return new BindSlot { Row = row, Device = d, Default = normal, Value = value };
        }

        public BindSlot Find(Device d, string value)
        {
            return value == "" ? null : Rows.SelectMany(r => r.Slots).FirstOrDefault(s => s.Device == d && s.Value == value);
        }

        // Gives the slot a value and takes it away from whichever other action had it; that one is returned.
        public BindSlot Set(BindSlot slot, string value)
        {
            var other = Find(slot.Device, value);
            if (other == slot) other = null;
            if (other != null) Store(other, "");
            Store(slot, value);
            return other;
        }

        void Store(BindSlot s, string value)
        {
            s.Value = value;
            var key = s.Row.Id + "." + s.Device;
            if (value == s.Default) saved.Remove(key);
            else saved[key] = value;
            s.Row.Refresh();
        }

        public void ResetAll()
        {
            saved.Clear();
            foreach (var r in Rows)
            {
                foreach (var s in r.Slots) s.Value = s.Default;
                r.Message = null;
            }
        }

        // ---------- names ----------

        public static bool IsModifier(Key k)
        {
            return k == System.Windows.Input.Key.LeftCtrl || k == System.Windows.Input.Key.RightCtrl || k == System.Windows.Input.Key.LeftShift || k == System.Windows.Input.Key.RightShift
                || k == System.Windows.Input.Key.LeftAlt || k == System.Windows.Input.Key.RightAlt || k == System.Windows.Input.Key.LWin || k == System.Windows.Input.Key.RWin;
        }

        public static string Gesture(Key k, ModifierKeys m)
        {
            var name = k == System.Windows.Input.Key.Return ? "Enter" : k == System.Windows.Input.Key.Back ? "Backspace" : k.ToString();
            return ((m & ModifierKeys.Control) != 0 ? "Ctrl+" : "") + ((m & ModifierKeys.Alt) != 0 ? "Alt+" : "") + ((m & ModifierKeys.Shift) != 0 ? "Shift+" : "") + name;
        }

        static readonly Dictionary<string, string> KeyNames = new Dictionary<string, string>
        {
            { "Up", "\u2191" }, { "Down", "\u2193" }, { "Left", "\u2190" }, { "Right", "\u2192" }, { "Next", "Page Down" }, { "PageUp", "Page Up" }, { "Capital", "Caps Lock" },
            { "OemMinus", "-" }, { "OemPlus", "=" }, { "OemComma", "," }, { "OemPeriod", "." }, { "OemQuestion", "/" }, { "Oem1", ";" }, { "OemQuotes", "'" },
            { "OemOpenBrackets", "[" }, { "Oem6", "]" }, { "Oem5", "\\" }, { "Oem3", "`" }
        };

        public static string Show(Device d, string value)
        {
            if (d == Device.Mouse) return L.T(value == "Middle" ? "Wheel click" : value == "X1" ? "Side button 1" : "Side button 2");
            if (d == Device.Pad) return ShowPad(value);
            int plus = value.LastIndexOf('+');
            string start = value.Substring(0, plus + 1), key = value.Substring(plus + 1), name;
            if (KeyNames.TryGetValue(key, out name)) key = name;
            else if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) key = key.Substring(1);
            else if (key.StartsWith("NumPad")) key = "Num " + key.Substring(6);
            return start.Replace("+", " + ") + key;
        }

        static string ShowPad(string value)
        {
            // Sony, Xbox, Nintendo
            int n = EmuLauncher.Pad.Style == "xbox" ? 1 : EmuLauncher.Pad.Style == "nintendo" ? 2 : 0;
            switch (value)
            {
                case "South": return new[] { "Cross", "A", "B" }[n];
                case "East": return new[] { "Circle", "B", "A" }[n];
                case "West": return new[] { "Square", "X", "Y" }[n];
                case "North": return new[] { "Triangle", "Y", "X" }[n];
                case "L1": return new[] { "L1", "LB", "L" }[n];
                case "R1": return new[] { "R1", "RB", "R" }[n];
                case "L2": return new[] { "L2", "LT", "ZL" }[n];
                case "R2": return new[] { "R2", "RT", "ZR" }[n];
                case "Select": return new[] { "Create", "View", "-" }[n];
                case "Start": return new[] { "Options", "Menu", "+" }[n];
                case "Up": case "Down": case "Left": case "Right": return "D-pad " + KeyNames[value];
                default: return value;
            }
        }
    }
}
