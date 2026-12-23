using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace EmuLauncher
{
    // Any other game controller (Nintendo, 8BitDo, Logitech in D mode, no-name USB pads...), read through its own HID description.
    // Which button is which comes from pads.txt, an extract of the community SDL_GameControllerDB.
    class GenericPad
    {
        public string Name;
        public int Vendor;
        PadButton[] map;
        IntPtr about;              // the device's parsed HID description
        Axis x, y, hat;
        bool centredX, centredY;   // pedals and broken axes rest at one end and must not count as a held direction

        class Axis { public int Min, Max, Bits; }

        // the order most pads without an entry use
        static readonly PadButton[] Common =
        {
            PadButton.West, PadButton.South, PadButton.East, PadButton.North, PadButton.L1, PadButton.R1, PadButton.L2, PadButton.R2,
            PadButton.Select, PadButton.Start, PadButton.L3, PadButton.R3
        };

        // null when this is not a controller that has to be read this way
        public static GenericPad Open(IntPtr device, int vendor, int product)
        {
            int size = 0;
            GetRawInputDeviceInfo(device, 0x20000007, IntPtr.Zero, ref size);
            var text = Marshal.AllocHGlobal(size * 2 + 2);
            GetRawInputDeviceInfo(device, 0x20000007, text, ref size);
            var path = Marshal.PtrToStringUni(text) ?? "";
            Marshal.FreeHGlobal(text);
            if (path.IndexOf("IG_", StringComparison.OrdinalIgnoreCase) >= 0) return null; // XInput already covers it

            size = 0;
            GetRawInputDeviceInfo(device, 0x20000005, IntPtr.Zero, ref size);
            if (size <= 0) return null;
            var p = new GenericPad { Vendor = vendor, about = Marshal.AllocHGlobal(size) };
            GetRawInputDeviceInfo(device, 0x20000005, p.about, ref size);
            p.x = p.Find(0x30);
            p.y = p.Find(0x31);
            p.hat = p.Find(0x39);
            p.Load(vendor, product);
            return p;
        }

        public void Close() { Marshal.FreeHGlobal(about); about = IntPtr.Zero; }

        Axis Find(ushort usage)
        {
            var caps = new byte[72 * 4];
            ushort count = 4;
            if (HidP_GetSpecificValueCaps(0, 1, 0, usage, caps, ref count, about) != Ok || count == 0) return null;
            var a = new Axis { Bits = BitConverter.ToUInt16(caps, 18), Min = BitConverter.ToInt32(caps, 40), Max = BitConverter.ToInt32(caps, 44) };
            if (a.Max <= a.Min) a.Max = a.Bits >= 31 ? int.MaxValue : (1 << a.Bits) - 1; // some pads describe 0..65535 as 0..-1
            return a;
        }

        bool Value(Axis a, ushort usage, byte[] report, out int value)
        {
            uint raw;
            value = 0;
            if (a == null || HidP_GetUsageValue(0, 1, 0, usage, out raw, about, report, report.Length) != Ok) return false;
            value = (int)raw;
            if (a.Min < 0 && a.Bits < 32 && (raw >> (a.Bits - 1)) != 0) value = (int)(raw | (uint.MaxValue << a.Bits));
            return true;
        }

        double Stick(Axis a, ushort usage, byte[] report, ref bool centred)
        {
            int v;
            if (!Value(a, usage, report, out v)) return 0;
            double at = ((double)v - a.Min) / ((double)a.Max - a.Min) * 2 - 1;
            if (Math.Abs(at) < 0.4) centred = true;
            return centred ? at : 0;
        }

        public bool Read(byte[] report, out uint buttons, out double sx, out double sy)
        {
            buttons = 0;
            sx = sy = 0;
            var pressed = new ushort[64];
            uint count = 64;
            if (HidP_GetUsages(0, 9, 0, pressed, ref count, about, report, report.Length) != Ok) return false; // another kind of report
            for (int i = 0; i < count; i++)
                if (pressed[i] >= 1 && pressed[i] <= map.Length && map[pressed[i] - 1] != PadButton.None) buttons |= 1u << (int)map[pressed[i] - 1];
            int h;
            if (Value(hat, 0x39, report, out h) && h >= hat.Min && h <= hat.Max)
            {
                h -= hat.Min;
                if (hat.Max - hat.Min == 3) h *= 2;
                if (h == 7 || h == 0 || h == 1) buttons |= 1u << (int)PadButton.Up;
                if (h >= 1 && h <= 3) buttons |= 1u << (int)PadButton.Right;
                if (h >= 3 && h <= 5) buttons |= 1u << (int)PadButton.Down;
                if (h >= 5 && h <= 7) buttons |= 1u << (int)PadButton.Left;
            }
            sx = Stick(x, 0x30, report, ref centredX);
            sy = Stick(y, 0x31, report, ref centredY);
            return true;
        }

        static readonly Dictionary<string, PadButton> Words = new Dictionary<string, PadButton>
        {
            { "a", PadButton.South }, { "b", PadButton.East }, { "x", PadButton.West }, { "y", PadButton.North },
            { "leftshoulder", PadButton.L1 }, { "rightshoulder", PadButton.R1 }, { "lefttrigger", PadButton.L2 }, { "righttrigger", PadButton.R2 },
            { "back", PadButton.Select }, { "start", PadButton.Start }, { "leftstick", PadButton.L3 }, { "rightstick", PadButton.R3 },
            { "dpup", PadButton.Up }, { "dpdown", PadButton.Down }, { "dpleft", PadButton.Left }, { "dpright", PadButton.Right }
        };

        void Load(int vendor, int product)
        {
            map = Common;
            string key = vendor.ToString("x4") + product.ToString("x4"), line;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("pads.txt"))
            using (var r = new StreamReader(s))
                while ((line = r.ReadLine()) != null)
                {
                    if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
                    var parts = line.Split(',');
                    var found = new PadButton[64];
                    for (int i = 2; i < parts.Length; i++)
                    {
                        var pair = parts[i].Split(':');
                        PadButton b;
                        int n;
                        if (pair.Length == 2 && Words.TryGetValue(pair[0], out b) && int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out n) && n < 64) found[n] = b;
                    }
                    // analogue triggers are listed as axes; pads that also report them as buttons use the usual two
                    if (Array.IndexOf(found, PadButton.L2) < 0 && found[6] == PadButton.None) found[6] = PadButton.L2;
                    if (Array.IndexOf(found, PadButton.R2) < 0 && found[7] == PadButton.None) found[7] = PadButton.R2;
                    if (vendor == 0x057E && found[12] == PadButton.None) found[12] = PadButton.Home;
                    Name = parts[1];
                    map = found;
                    return;
                }
        }

        const int Ok = 0x110000;
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        static extern int GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref int size);
        [DllImport("hid.dll")]
        static extern int HidP_GetSpecificValueCaps(int kind, ushort page, ushort collection, ushort usage, byte[] caps, ref ushort count, IntPtr about);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsageValue(int kind, ushort page, ushort collection, ushort usage, out uint value, IntPtr about, byte[] report, int length);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsages(int kind, ushort page, ushort collection, ushort[] usages, ref uint count, IntPtr about, byte[] report, int length);
    }
}
