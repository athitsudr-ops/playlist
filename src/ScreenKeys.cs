using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace EmuLauncher
{
    // A Thai vowel or tone mark on a faint letter, in the typeface, size and height of the other keys. As plain text the mark
    // would come with a dotted circle instead, which is easily mistaken for part of it.
    class ThaiMark : FrameworkElement
    {
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(ThaiMark),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Foreground { get { return (Brush)GetValue(ForegroundProperty); } set { SetValue(ForegroundProperty, value); } }

        const char Letter = (char)0x0E2D;
        readonly Geometry letter, mark;
        readonly Size size;

        public ThaiMark(char sign, double fontSize)
        {
            var both = Write(Letter.ToString() + sign, fontSize);
            letter = Write(Letter.ToString(), fontSize).BuildGeometry(new Point());
            mark = Geometry.Combine(both.BuildGeometry(new Point()), letter, GeometryCombineMode.Exclude, null, 0.01, ToleranceType.Absolute);
            size = new Size(both.Width, both.Height);
            IsHitTestVisible = false;
        }

        static FormattedText Write(string text, double size)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(AppFont.Main, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, Brushes.Black, 1);
        }

        protected override Size MeasureOverride(Size available) { return size; }

        protected override void OnRender(DrawingContext dc)
        {
            dc.PushOpacity(0.3);
            dc.DrawGeometry(Foreground, null, letter);
            dc.Pop();
            dc.DrawGeometry(Foreground, null, mark);
        }
    }
    // The keyboard on the screen for the search box. It opens when a controller reaches the box and leaves as soon as a real key is pressed.
    // The box keeps the focus all along: the keys here cannot take it, and the one that is picked is only drawn that way.
    public partial class App
    {
        const int KeyColumns = 120; // fine enough for rows of ten and of twelve keys

        class ScreenKey
        {
            public int Row, Column, Span;
            public string Types, Act; // what it writes, or else what it does: shift, language, signs, space, erase or done
            public Button Face;
        }

        static readonly string[] EnglishKeys = { "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        // Kedmanee, as on a Thai keyboard but without its signs; written as numbers because most editors reorder or stack the vowels and tone marks
        static readonly string[] ThaiKeys =
        {
            "1234567890",
            "\u0E45\u0E20\u0E16\u0E38\u0E36\u0E04\u0E15\u0E08\u0E02\u0E0A",
            "\u0E46\u0E44\u0E33\u0E1E\u0E30\u0E31\u0E35\u0E23\u0E19\u0E22\u0E1A\u0E25",
            "\u0E1F\u0E2B\u0E01\u0E14\u0E40\u0E49\u0E48\u0E32\u0E2A\u0E27\u0E07\u0E03",
            "\u0E1C\u0E1B\u0E41\u0E2D\u0E34\u0E37\u0E17\u0E21\u0E43\u0E1D"
        };
        static readonly string[] ThaiShiftKeys =
        {
            "1234567890",
            "\u0E51\u0E52\u0E53\u0E54\u0E39\u0E55\u0E56\u0E57\u0E58\u0E59",
            "\u0E50\u0E0E\u0E11\u0E18\u0E4D\u0E4A\u0E13\u0E2F\u0E0D\u0E10",
            "\u0E24\u0E06\u0E0F\u0E42\u0E0C\u0E47\u0E4B\u0E29\u0E28\u0E0B\u0E05",
            "\u0E09\u0E2E\u0E3A\u0E4C\u0E12\u0E2C\u0E26"
        };
        // the signs are kept out of the way of the letters, behind a key of their own
        static readonly string[] SignKeys = { "1234567890", "-':.,!?&/\"", "+()#@*%=_~", ";[]{}$\u0E3F^" };
        readonly List<ScreenKey> keys = new List<ScreenKey>();
        ScreenKey keyAt;
        double keyAim; // the column that up and down keep to across wide keys
        bool keysOpen, keysThai, keysShift, keysSigns;

        void SetUpKeys()
        {
            // not when the window itself comes back to the front, where nothing had the focus before
            search.GotKeyboardFocus += (s, e) => { if (device == Device.Pad && e.OldFocus != null) OpenKeys(); };
            search.LostKeyboardFocus += (s, e) => CloseKeys();
        }

        void OpenKeys()
        {
            if (keysOpen || !search.IsKeyboardFocused) return;
            keysOpen = true;
            keysShift = keysSigns = false;
            StopRepeat(); // the direction that led here does not run on over the keys
            keyAt = null;
            FillKeys();
            Show("Keys", true);
            Motion.Enter(Get<FrameworkElement>("Keys"), 0, 34);
            // the games move up above the keys, unless too little would be left of them
            var page = Get<FrameworkElement>("LibraryView");
            double tall = KeysHeight + 28;
            if (page.ActualHeight - tall > 560) page.Margin = new Thickness(36, 16, 0, tall + 8);
            QueueHints();
        }

        void CloseKeys()
        {
            if (!keysOpen) return;
            keysOpen = false;
            StopRepeat();
            Show("Keys", false);
            Get<FrameworkElement>("LibraryView").Margin = new Thickness(36, 16, 0, 0);
            QueueHints();
        }

        // one row of the English keys with its gap
        double KeyHeight { get { return Math.Max(42, Math.Min(64, Math.Round(Get<FrameworkElement>("Content").ActualHeight * 0.054))); } }

        // Thai has a row more and shares the same height, so nothing jumps when the language changes
        double KeysHeight { get { return KeyHeight * (EnglishKeys.Length + 1); } }
        double KeyFont { get { return Math.Round(KeysHeight / (KeyRows.Length + 1) * (KeyRows.Length > EnglishKeys.Length ? 0.52 : 0.48)); } }
        string[] KeyRows { get { return keysSigns ? SignKeys : !keysThai ? EnglishKeys : keysShift ? ThaiShiftKeys : ThaiKeys; } }

        void FillKeys()
        {
            int row = keyAt == null ? 1 : keyAt.Row;
            bool bottom = keyAt != null && row == keys.Max(k => k.Row);
            double aim = keyAt == null ? 0.5 : keyAim;
            var grid = Get<Grid>("KeyGrid");
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            if (grid.ColumnDefinitions.Count == 0) for (int i = 0; i < KeyColumns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            // half as wide again as they are tall, as far as the page beside the menu has room
            double room = Get<FrameworkElement>("Content").ActualWidth - Get<ColumnDefinition>("MenuWidth").ActualWidth - 80;
            grid.Height = KeysHeight;
            grid.Width = Math.Max(300, Math.Min(room, KeyHeight * 1.5 * 12));
            keys.Clear();
            var rows = KeyRows;
            for (int r = 0; r < rows.Length; r++)
            {
                bool shift = keysThai && !keysSigns && r == rows.Length - 1;
                int from = shift ? 20 : 0;
                if (shift) AddKey(r, 0, from, null, "shift", "Shift");
                int wide = shift || rows[r].Length > 10 ? 10 : 12;
                int c = from + (KeyColumns - from - wide * rows[r].Length) / 2; // a shorter row stands in the middle
                foreach (char letter in rows[r])
                {
                    // vowels and tone marks that belong to a letter are shown on a faint one
                    bool mark = letter == '\u0E31' || letter == '\u0E33' || (letter >= '\u0E34' && letter <= '\u0E3A') || (letter >= '\u0E47' && letter <= '\u0E4E');
                    AddKey(r, c, wide, letter.ToString(), null, mark ? (object)new ThaiMark(letter, KeyFont) : letter.ToString());
                    c += wide;
                }
            }
            int last = rows.Length;
            AddKey(last, 0, 20, null, "language", keysThai ? "English" : "\u0E44\u0E17\u0E22");
            AddKey(last, 20, 16, null, "signs", !keysSigns ? "&?!" : keysThai ? "\u0E01\u0E02\u0E04" : "abc");
            AddKey(last, 36, 44, null, "space", L.T("Space"));
            AddKey(last, 80, 18, null, "erase", L.T("Erase"));
            AddKey(last, 98, 22, null, "done", L.T("OK"));
            if (bottom) row = last; // however many rows the other keys have
            for (int i = 0; i <= last; i++) grid.RowDefinitions.Add(new RowDefinition());
            PickKey(KeyNear(Math.Min(row, last), aim));
            keyAim = aim;
        }

        void AddKey(int row, int column, int span, string types, string act, object label)
        {
            var key = new ScreenKey { Row = row, Column = column, Span = span, Types = types, Act = act };
            key.Face = new Button { Style = (Style)win.FindResource("ScreenKey"), Content = label, FontSize = act == null ? KeyFont : 15 };
            AutomationProperties.SetName(key.Face, types ?? (string)label);
            if (act == "shift" && keysShift) key.Face.FontWeight = FontWeights.Black;
            key.Face.Click += (s, e) => { PickKey(key); PressKey(key); };
            Grid.SetRow(key.Face, row);
            Grid.SetColumn(key.Face, column);
            Grid.SetColumnSpan(key.Face, span);
            Get<Grid>("KeyGrid").Children.Add(key.Face);
            keys.Add(key);
        }

        ScreenKey KeyNear(int row, double aim) { var line = keys.Where(k => k.Row == row).ToList(); return line.FirstOrDefault(k => aim < k.Column + k.Span) ?? line.Last(); }

        void PickKey(ScreenKey key)
        {
            if (keyAt != null) Paint(keyAt.Face, false);
            keyAt = key;
            keyAim = key.Column + key.Span / 2.0;
            Paint(key.Face, true);
        }

        static void Paint(Button face, bool picked)
        {
            face.SetResourceReference(Control.BackgroundProperty, picked ? "Accent" : "Fill");
            face.SetResourceReference(Control.BorderBrushProperty, picked ? "Accent" : "Line");
            face.SetResourceReference(Control.ForegroundProperty, picked ? "OnAccent" : "Ink");
        }

        void PressKey(ScreenKey key)
        {
            if (key.Types != null) WriteKey(key.Types);
            else KeysDo(key.Act);
        }

        void WriteKey(string text)
        {
            int at = search.SelectionStart;
            search.Text = search.Text.Remove(at, search.SelectionLength).Insert(at, text);
            search.Select(at + text.Length, 0);
            if (!keysShift) return;
            keysShift = false; // for one letter, as on a phone
            FillKeys();
        }

        void EraseKey()
        {
            int at = search.SelectionStart, count = search.SelectionLength;
            if (count == 0) { if (at == 0) return; at--; count = 1; } // one sign at a time, so a wrong tone mark does not cost its letter
            search.Text = search.Text.Remove(at, count);
            search.Select(at, 0);
        }

        // The buttons for moving, selecting and going back are the ones set in the controls; the others are fixed while the keys are open.
        string KeysAct(PadButton b)
        {
            var slot = binds.Find(Device.Pad, b.ToString());
            var id = slot == null ? null : slot.Row.Id;
            if (id == "confirm" || id == "back" || Arrow(id) != System.Windows.Input.Key.None) return id;
            if (b == PadButton.West) return "erase";
            if (b == PadButton.North) return "space";
            if (b == PadButton.L1 || b == PadButton.R1) return "language";
            if (b == PadButton.Start) return "done";
            return id == "home" || id == "power" ? "leave" : null;
        }

        // the buttons that do this right now, for the hints
        string[] KeysBound(string act)
        {
            return new[] { PadButton.West, PadButton.North, PadButton.L1, PadButton.R1, PadButton.Start }.Where(b => KeysAct(b) == act).Select(b => b.ToString()).ToArray();
        }

        // True when the button was for the keys
        bool KeysPad(PadButton b)
        {
            StopRepeat();
            var act = KeysAct(b);
            if (act == "leave") { CloseKeys(); return false; }
            if (act == null) return true;
            if (act == "erase" || act == "space" || act == "language") Sounds.Play(Sfx.Click);
            else if (act == "done") Sounds.Play(Sfx.Confirm);
            KeysDo(act);
            if (keysOpen && (act == "erase" || Arrow(act) != System.Windows.Input.Key.None)) Hold(act, b);
            return true;
        }

        void KeysDo(string act)
        {
            switch (act)
            {
                case "up":
                case "down":
                    int rows = keys.Max(k => k.Row) + 1;
                    double aim = keyAim;
                    PickKey(KeyNear((keyAt.Row + (act == "up" ? rows - 1 : 1)) % rows, aim));
                    keyAim = aim;
                    Sounds.Play(Sfx.Hover);
                    break;
                case "left":
                case "right":
                    var line = keys.Where(k => k.Row == keyAt.Row).ToList();
                    PickKey(line[(line.IndexOf(keyAt) + (act == "left" ? line.Count - 1 : 1)) % line.Count]);
                    Sounds.Play(Sfx.Hover);
                    break;
                case "confirm": press.Invoke(keyAt.Face, null); break; // its click makes the sound
                case "back": Sounds.Play(Sfx.Back); CloseKeys(); break;
                case "shift": keysShift = !keysShift; FillKeys(); break;
                case "language": keysThai = !keysThai; keysShift = keysSigns = false; FillKeys(); break;
                case "signs": keysSigns = !keysSigns; keysShift = false; FillKeys(); break;
                case "space": WriteKey(" "); break;
                case "erase": EraseKey(); break;
                case "done":
                    CloseKeys();
                    if (tiles.Items.Count > 0) FocusSoon(); // after the games have their place back
                    break;
            }
        }
    }
}
