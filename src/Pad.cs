using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EmuLauncher
{
    public enum PadButton { None, South, East, West, North, L1, R1, L2, R2, Select, Start, L3, R3, Up, Down, Left, Right, Home }

    // Game controllers for the launcher itself. DualSense and DualShock 4 are read as raw HID reports (this also works
    // after Steam has switched the pad to its extended mode), everything XInput-compatible through XInput, the rest by GenericPad.
    // It listens only while the app is in front, and for the touchpad alone while a DS game is: there it is the stylus.
    public static class Pad
    {
        public static event Action<PadButton, bool> Changed; // on the app's own thread
        public static event Action KindChanged;
        public static string Kind { get; private set; }      // name of the controller in use, or null
        public static string Style { get { return forced ?? found ?? "sony"; } } // whose names its buttons have: "sony", "xbox" or "nintendo"
        static volatile string forced, found;

        static Dispatcher app, worker;
        static HwndSource sink;
        static DispatcherTimer poll;
        static bool listening;
        static int pen; // the program the touchpad points in, or 0; the buttons are then left to that program

        class Source { public uint State; public bool Known, StickX, StickY; }
        static readonly Dictionary<IntPtr, Source> sources = new Dictionary<IntPtr, Source>();
        static readonly Dictionary<IntPtr, int> products = new Dictionary<IntPtr, int>();
        static readonly Dictionary<IntPtr, GenericPad> others = new Dictionary<IntPtr, GenericPad>();
        static int since; // when listening began
        static Source lead;
        static int leadAt;

        // How full the controller in use is; null when it runs on a cable, does not say, or there is none
        public class Charge { public int Percent = -1, Level; public bool Charging; internal int Seen; } // Level, 0 to 3, counts where Percent is -1
        public static Charge Power { get { return power; } }
        static volatile Charge power;
        static readonly Dictionary<IntPtr, Charge> charges = new Dictionary<IntPtr, Charge>();
        static readonly HashSet<IntPtr> asked = new HashSet<IntPtr>();
        static IntPtr leadId;
        static int powerAt;

        public static void Start(Dispatcher ui)
        {
            app = ui;
            var ready = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                worker = Dispatcher.CurrentDispatcher;
                sink = new HwndSource(new HwndSourceParameters("pad") { ParentWindow = new IntPtr(-3), WindowStyle = 0 }); // message-only window
                sink.AddHook(Hook);
                poll = new DispatcherTimer(DispatcherPriority.Normal, worker) { Interval = TimeSpan.FromMilliseconds(12) };
                poll.Tick += (s, e) => { PollXInput(); PickPower(); };
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true, Name = "controller" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.WaitOne();
        }

        public static void Listen(bool on, int program = 0)
        {
            if (worker == null) return;
            worker.BeginInvoke(new Action(() =>
            {
                if (listening == on && pen == program) return;
                listening = on;
                pen = program;
                sources.Clear(); // a button that is still held when the app comes back must not count as a new press
                lead = null;
                Touchpad.Release();
                Rumble.Release();
                since = Environment.TickCount;
                // handles of unplugged devices can come back as another device
                products.Clear();
                asked.Clear();
                foreach (var c in charges.Values) c.Seen = since;
                foreach (var g in others.Values) if (g != null) g.Close();
                others.Clear();
                var list = new[] { new RawDevice(5, on, sink.Handle), new RawDevice(4, on, sink.Handle) };
                RegisterRawInputDevices(list, 2, Marshal.SizeOf(typeof(RawDevice)));
                poll.IsEnabled = on && program == 0;
            }));
        }

        static void SetKind(string kind, string style)
        {
            if (Kind == kind && found == style) return;
            Kind = kind;
            found = style;
            app.BeginInvoke(new Action(() => { if (KindChanged != null) KindChanged(); }));
        }

        // Shows the buttons of one maker whatever is connected; anything else than the three styles follows the controller. On the app's own thread.
        public static void Force(string style)
        {
            forced = style == "sony" || style == "xbox" || style == "nintendo" ? style : null;
            if (KindChanged != null) KindChanged();
        }

        // ---------- turning reports into presses ----------

        static uint Bit(PadButton b) { return 1u << (int)b; }

        static void Report(IntPtr id, string kind, string style, uint buttons, double x, double y)
        {
            Source s;
            if (!sources.TryGetValue(id, out s)) sources[id] = s = new Source();
            // the left stick works like the direction buttons; it lets go a little later than it takes hold
            s.StickX = Math.Abs(x) > (s.StickX ? 0.4 : 0.6);
            s.StickY = Math.Abs(y) > (s.StickY ? 0.4 : 0.6);
            if (s.StickX && Math.Abs(x) >= Math.Abs(y)) buttons |= Bit(x < 0 ? PadButton.Left : PadButton.Right);
            else if (s.StickY) buttons |= Bit(y < 0 ? PadButton.Up : PadButton.Down);

            if (!s.Known)
            {
                s.Known = true;
                if (Kind == null) { SetKind(kind, style); leadId = id; }
                // many pads stay silent until something changes, so later on the first report is already a press
                if (style == "sony" || Environment.TickCount - since < 400) { s.State = buttons; return; }
            }
            if (s.State == buttons) return;
            uint diff = s.State ^ buttons;
            s.State = buttons;

            // tools such as DSX show one pad twice (as itself and as an Xbox pad): follow only the one that spoke first
            int now = Environment.TickCount;
            if (lead != null && lead != s && now - leadAt < 500) return;
            lead = s;
            leadId = id;
            leadAt = now;
            SetKind(kind, style);
            for (int b = 1; b <= (int)PadButton.Home; b++)
                if ((diff & (1u << b)) != 0) Raise((PadButton)b, (buttons & (1u << b)) != 0);
        }

        static void Raise(PadButton b, bool down)
        {
            app.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (Changed != null) Changed(b, down); }));
        }

        // ---------- battery ----------

        static void SetPower(IntPtr id, int percent, int level, bool charging)
        {
            Charge c;
            if (!charges.TryGetValue(id, out c) || c.Percent != percent || c.Level != level || c.Charging != charging)
                charges[id] = c = new Charge { Percent = percent, Level = level, Charging = charging };
            c.Seen = Environment.TickCount;
        }

        // once a second: the pad in use, or any other that tells; one that has gone silent is switched off
        static void PickPower()
        {
            int now = Environment.TickCount;
            if (now - powerAt < 1000) return;
            powerAt = now;
            Charge best = null;
            foreach (var id in new List<IntPtr>(charges.Keys))
            {
                if (now - charges[id].Seen > 15000) charges.Remove(id);
                else if (best == null || id == leadId) best = charges[id];
            }
            power = best;
        }

        // The last part of the long reports: how full in tenths, and whether it is being charged
        static void ReadSonyPower(IntPtr device, bool five, byte[] r, int o, int length)
        {
            int at = five ? (r[o] == 0x31 ? 54 : 53) : r[o] == 0x11 ? 32 : 30;
            if (length <= at) return;
            int tenths = r[o + at] & 15, state = r[o + at] >> 4;
            if (five)
            {
                if (state > 2) return; // too hot, too cold or not known
                SetPower(device, state == 2 ? 100 : Math.Min(100, tenths * 10 + 5), 0, state != 0);
                return;
            }
            bool cable = (state & 1) != 0;
            if (cable && tenths > 11) return; // a fault
            SetPower(device, tenths >= 10 ? 100 : tenths * 10 + 5, 0, cable);
        }

        // Over Bluetooth a Sony pad begins with short reports without battery and touchpad. Reading its calibration makes it send the long ones.
        static void AskForLongReports(IntPtr device, bool five)
        {
            if (!asked.Add(device)) return;
            var path = DevicePath(device);
            if (path == null) return;
            ThreadPool.QueueUserWorkItem(x =>
            {
                int read, write, feature;
                using (var file = OpenDevice(path, out read, out write, out feature))
                {
                    if (file == null || feature == 0) return;
                    var report = new byte[feature];
                    report[0] = (byte)(five ? 5 : 2);
                    HidD_GetFeature(file, report, report.Length);
                }
            });
        }

        static string DevicePath(IntPtr device)
        {
            var name = new byte[1024];
            int size = 512; // letters
            return GetRawInputDeviceInfo(device, 0x20000007, name, ref size) <= 0 ? null : System.Text.Encoding.Unicode.GetString(name).TrimEnd('\0');
        }

        // Opens a pad for reading and writing, next to whatever else uses it, and tells the lengths of its three kinds of reports. Null when it cannot.
        internal static Microsoft.Win32.SafeHandles.SafeFileHandle OpenDevice(string path, out int read, out int write, out int feature)
        {
            read = write = feature = 0;
            var file = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            IntPtr about;
            if (file.IsInvalid || !HidD_GetPreparsedData(file, out about)) { file.Dispose(); return null; }
            var caps = new ushort[32];
            int got = HidP_GetCaps(about, caps);
            HidD_FreePreparsedData(about);
            if (got != 0x110000) { file.Dispose(); return null; }
            read = caps[2];
            write = caps[3];
            feature = caps[4];
            return file;
        }

        // A pulse in the controller in use, if it is one that can
        public static void Shake(bool strong)
        {
            if (worker == null || !Rumble.On) return;
            worker.BeginInvoke(new Action(() =>
            {
                if (!listening || pen != 0 || leadId == IntPtr.Zero) return;
                long id = leadId.ToInt64();
                if (id < 0 && id >= -4) { Rumble.Send(leadId, null, false, strong); return; }
                int product = Product(leadId);
                if (product == 0) return;
                var path = DevicePath(leadId);
                if (path != null) Rumble.Send(leadId, path, product == 0x0CE6 || product == 0x0DF2, strong);
            }));
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetPreparsedData(Microsoft.Win32.SafeHandles.SafeFileHandle file, out IntPtr about);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_FreePreparsedData(IntPtr about);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetFeature(Microsoft.Win32.SafeHandles.SafeFileHandle file, byte[] report, int length);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr about, [Out] ushort[] caps);

        // ---------- Sony pads ----------

        static IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0xFF || !listening) return IntPtr.Zero;
            int size = 0;
            GetRawInputData(l, 0x10000003, null, ref size, 24);
            if (size <= 32) return IntPtr.Zero;
            var raw = new byte[size];
            if (GetRawInputData(l, 0x10000003, raw, ref size, 24) != raw.Length || BitConverter.ToInt32(raw, 0) != 2) return IntPtr.Zero;
            var device = new IntPtr(BitConverter.ToInt64(raw, 8));
            int product = Product(device), length = BitConverter.ToInt32(raw, 24), count = BitConverter.ToInt32(raw, 28);
            if (count < 1 || 32 + count * length > raw.Length) return IntPtr.Zero;
            if (product != 0) { ReadSony(device, product, raw, 32 + (count - 1) * length, length); return IntPtr.Zero; }
            if (pen != 0) return IntPtr.Zero;
            GenericPad pad;
            if (!others.TryGetValue(device, out pad)) others[device] = pad = OpenGeneric(device);
            if (pad == null) return IntPtr.Zero;
            for (int i = 0; i < count; i++)
            {
                var report = new byte[length];
                Array.Copy(raw, 32 + i * length, report, 0, length);
                ReadGeneric(device, pad, report);
            }
            return IntPtr.Zero;
        }

        static GenericPad OpenGeneric(IntPtr device)
        {
            var info = new byte[32];
            BitConverter.GetBytes(32).CopyTo(info, 0);
            int size = 32;
            if (GetRawInputDeviceInfo(device, 0x2000000b, info, ref size) <= 0) return null;
            return GenericPad.Open(device, BitConverter.ToInt32(info, 8), BitConverter.ToInt32(info, 12));
        }

        static void ReadGeneric(IntPtr device, GenericPad pad, byte[] report)
        {
            uint buttons;
            double x, y;
            if (!pad.Read(report, out buttons, out x, out y)) return;
            Report(device, pad.Name ?? "USB / Bluetooth", pad.Vendor == 0x057E ? "nintendo" : pad.Vendor == 0x054C ? "sony" : "xbox", buttons, x, y);
        }

        static void ReadSony(IntPtr device, int product, byte[] r, int o, int length)
        {
            bool five = product == 0x0CE6 || product == 0x0DF2;
            int stick, buttons;
            if (five && r[o] == 0x31) { stick = 2; buttons = 9; }                        // Bluetooth, extended
            else if (!five && r[o] == 0x11) { stick = 3; buttons = 7; }
            else if (r[o] == 0x01 && five && length == 64) { stick = 1; buttons = 8; }   // USB
            else if (r[o] == 0x01) { stick = 1; buttons = 5; }                           // Bluetooth, simple; DualShock 4 over USB
            else return;
            if (length <= buttons + 2) return;
            if (pen != 0) { ReadPen(device, five, r, o, length, (r[o + buttons + 2] & 2) != 0); return; }
            if (r[o] != 0x01 || length == 64) ReadSonyPower(device, five, r, o, length);
            else AskForLongReports(device, five);
            int a = r[o + buttons], b = r[o + buttons + 1], hat = a & 15;
            uint s = 0;
            if (hat == 7 || hat == 0 || hat == 1) s |= Bit(PadButton.Up);
            if (hat >= 1 && hat <= 3) s |= Bit(PadButton.Right);
            if (hat >= 3 && hat <= 5) s |= Bit(PadButton.Down);
            if (hat >= 5 && hat <= 7) s |= Bit(PadButton.Left);
            var high = new[] { PadButton.West, PadButton.South, PadButton.East, PadButton.North };
            for (int i = 0; i < 4; i++) if ((a & (16 << i)) != 0) s |= Bit(high[i]);
            var rest = new[] { PadButton.L1, PadButton.R1, PadButton.L2, PadButton.R2, PadButton.Select, PadButton.Start, PadButton.L3, PadButton.R3 };
            for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) s |= Bit(rest[i]);
            int more = r[o + buttons + 2];
            if ((more & 1) != 0) s |= Bit(PadButton.Home);
            Touchpad.Read(device, r, TouchAt(five, r, o, length), (more & 2) != 0);
            Report(device, five ? "DualSense" : "DualShock 4", "sony", s, (r[o + stick] - 127.5) / 127.5, (r[o + stick + 1] - 127.5) / 127.5);
        }

        // where the touch points begin, or -1: the simple Bluetooth reports have no room for them
        static int TouchAt(bool five, byte[] r, int o, int length)
        {
            int touch = five ? (r[o] == 0x31 ? 34 : length == 64 ? 33 : -1) : r[o] == 0x11 ? 37 : length == 64 ? 35 : -1;
            return touch < 0 || length < touch + 8 ? -1 : o + touch;
        }

        // Only the touchpad, and only while that program is in front
        static void ReadPen(IntPtr device, bool five, byte[] r, int o, int length, bool press)
        {
            int at = TouchAt(five, r, o, length);
            bool used = press || at >= 0 && ((r[at] & 0x80) == 0 || (r[at + 4] & 0x80) == 0);
            if (used && Win32.ProgramOf(Win32.GetForegroundWindow()) != pen) Touchpad.Release();
            else Touchpad.Read(device, r, at, press);
        }

        // the product number of a supported Sony pad, otherwise 0
        static int Product(IntPtr device)
        {
            int id;
            if (products.TryGetValue(device, out id)) return id;
            var info = new byte[32];
            BitConverter.GetBytes(32).CopyTo(info, 0);
            int size = 32;
            if (GetRawInputDeviceInfo(device, 0x2000000b, info, ref size) > 0 && BitConverter.ToInt32(info, 4) == 2 && BitConverter.ToInt32(info, 8) == 0x054C)
            {
                int p = BitConverter.ToInt32(info, 12);
                if (p == 0x0CE6 || p == 0x0DF2 || p == 0x05C4 || p == 0x09CC) id = p;
            }
            return products[device] = id;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice
        {
            ushort page, usage; uint flags; IntPtr target;
            public RawDevice(ushort usage, bool on, IntPtr hwnd) { page = 1; this.usage = usage; flags = on ? 0x100u : 1u; target = on ? hwnd : IntPtr.Zero; }
        }

        [DllImport("user32.dll")]
        static extern bool RegisterRawInputDevices(RawDevice[] list, int count, int size);
        [DllImport("user32.dll")]
        static extern int GetRawInputData(IntPtr input, uint command, byte[] data, ref int size, int header);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        static extern int GetRawInputDeviceInfo(IntPtr device, uint command, byte[] data, ref int size);

        // ---------- XInput ----------

        [StructLayout(LayoutKind.Sequential)]
        struct XState { public uint Packet; public ushort Buttons; public byte L2, R2; public short LX, LY, RX, RY; }
        [DllImport("xinput1_4.dll")]
        static extern int XInputGetState(int index, out XState state);
        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        static extern int XInputGetStateEx(int index, out XState state); // the same with the middle button, which the documented one leaves out
        static bool noMiddle;

        static int GetXState(int index, out XState state)
        {
            if (!noMiddle)
                try { return XInputGetStateEx(index, out state); }
                catch (EntryPointNotFoundException) { noMiddle = true; }
            return XInputGetState(index, out state);
        }

        static readonly int[] retryAt = new int[4];
        static bool noXInput;
        static readonly PadButton[] XMap =
        {
            PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right, PadButton.Start, PadButton.Select, PadButton.L3, PadButton.R3,
            PadButton.L1, PadButton.R1, PadButton.Home, PadButton.None, PadButton.South, PadButton.East, PadButton.West, PadButton.North
        };

        struct XBattery { public byte Type, Level; }
        [DllImport("xinput1_4.dll")]
        static extern int XInputGetBatteryInformation(int index, byte part, out XBattery battery);
        static readonly int[] chargeAt = new int[4];

        static void ReadXPower(int index, int now)
        {
            var id = new IntPtr(-1 - index);
            Charge c;
            if (charges.TryGetValue(id, out c)) c.Seen = now; // the pad itself has just answered
            if (chargeAt[index] != 0 && now - chargeAt[index] < 5000) return;
            chargeAt[index] = now;
            XBattery b;
            // 2 and 3 are the two kinds of battery; the others are a cable or an unknown source
            if (XInputGetBatteryInformation(index, 0, out b) == 0 && (b.Type == 2 || b.Type == 3) && b.Level <= 3) SetPower(id, -1, b.Level, false);
            else charges.Remove(id);
        }

        static void PollXInput()
        {
            if (noXInput) return;
            for (int i = 0; i < 4; i++)
            {
                int now = Environment.TickCount;
                if (retryAt[i] != 0 && now - retryAt[i] < 0) continue; // asking for an empty slot is slow, so do it rarely
                XState x;
                try
                {
                    if (GetXState(i, out x) != 0) { retryAt[i] = now + 2500; chargeAt[i] = 0; sources.Remove(new IntPtr(-1 - i)); charges.Remove(new IntPtr(-1 - i)); continue; }
                }
                catch (DllNotFoundException) { noXInput = true; return; }
                retryAt[i] = 0;
                uint s = 0;
                for (int b = 0; b < 16; b++) if ((x.Buttons & (1 << b)) != 0 && XMap[b] != PadButton.None) s |= Bit(XMap[b]);
                if (x.L2 > 100) s |= Bit(PadButton.L2);
                if (x.R2 > 100) s |= Bit(PadButton.R2);
                Report(new IntPtr(-1 - i), "Xbox / XInput", "xbox", s, x.LX / 32767.0, -x.LY / 32767.0);
                ReadXPower(i, now);
            }
        }
    }
}
