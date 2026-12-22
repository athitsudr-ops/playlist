using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EmuLauncher
{
    public enum PadButton { None, South, East, West, North, L1, R1, L2, R2, Select, Start, L3, R3, Up, Down, Left, Right }

    // Game controllers for the launcher itself. DualSense and DualShock 4 are read as raw HID reports (this also works
    // after Steam has switched the pad to its extended mode), everything XInput-compatible through XInput, the rest by GenericPad.
    // It listens only while the app is in front.
    public static class Pad
    {
        public static event Action<PadButton, bool> Changed; // on the app's own thread
        public static event Action KindChanged;
        public static string Kind { get; private set; }      // name of the controller in use, or null
        public static string Style { get; private set; }     // whose names its buttons have: "sony", "xbox" or "nintendo"

        static Dispatcher app, worker;
        static HwndSource sink;
        static DispatcherTimer poll;
        static bool listening;

        class Source { public uint State; public bool Known, StickX, StickY; }
        static readonly Dictionary<IntPtr, Source> sources = new Dictionary<IntPtr, Source>();
        static readonly Dictionary<IntPtr, int> products = new Dictionary<IntPtr, int>();
        static readonly Dictionary<IntPtr, GenericPad> others = new Dictionary<IntPtr, GenericPad>();
        static int since; // when listening began
        static Source lead;
        static int leadAt;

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
                poll.Tick += (s, e) => PollXInput();
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true, Name = "controller" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.WaitOne();
        }

        public static void Listen(bool on)
        {
            if (worker == null) return;
            worker.BeginInvoke(new Action(() =>
            {
                if (listening == on) return;
                listening = on;
                sources.Clear(); // a button that is still held when the app comes back must not count as a new press
                lead = null;
                since = Environment.TickCount;
                // handles of unplugged devices can come back as another device
                products.Clear();
                foreach (var g in others.Values) if (g != null) g.Close();
                others.Clear();
                var list = new[] { new RawDevice(5, on, sink.Handle), new RawDevice(4, on, sink.Handle) };
                RegisterRawInputDevices(list, 2, Marshal.SizeOf(typeof(RawDevice)));
                poll.IsEnabled = on;
            }));
        }

        static void SetKind(string kind, string style)
        {
            if (Kind == kind) return;
            Kind = kind;
            Style = style;
            app.BeginInvoke(new Action(() => { if (KindChanged != null) KindChanged(); }));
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
                if (Kind == null) SetKind(kind, style);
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
            leadAt = now;
            SetKind(kind, style);
            for (int b = 1; b <= (int)PadButton.Right; b++)
                if ((diff & (1u << b)) != 0) Raise((PadButton)b, (buttons & (1u << b)) != 0);
        }

        static void Raise(PadButton b, bool down)
        {
            app.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (Changed != null) Changed(b, down); }));
        }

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
            if (length <= buttons + 1) return;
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
            Report(device, five ? "DualSense" : "DualShock 4", "sony", s, (r[o + stick] - 127.5) / 127.5, (r[o + stick + 1] - 127.5) / 127.5);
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

        static readonly int[] retryAt = new int[4];
        static bool noXInput;
        static readonly PadButton[] XMap =
        {
            PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right, PadButton.Start, PadButton.Select, PadButton.L3, PadButton.R3,
            PadButton.L1, PadButton.R1, PadButton.None, PadButton.None, PadButton.South, PadButton.East, PadButton.West, PadButton.North
        };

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
                    if (XInputGetState(i, out x) != 0) { retryAt[i] = now + 2500; sources.Remove(new IntPtr(-1 - i)); continue; }
                }
                catch (DllNotFoundException) { noXInput = true; return; }
                retryAt[i] = 0;
                uint s = 0;
                for (int b = 0; b < 16; b++) if ((x.Buttons & (1 << b)) != 0 && XMap[b] != PadButton.None) s |= Bit(XMap[b]);
                if (x.L2 > 100) s |= Bit(PadButton.L2);
                if (x.R2 > 100) s |= Bit(PadButton.R2);
                Report(new IntPtr(-1 - i), "Xbox / XInput", "xbox", s, x.LX / 32767.0, -x.LY / 32767.0);
            }
        }
    }
}
