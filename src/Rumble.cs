using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace EmuLauncher
{
    // Short, light pulses in the controller that is being used: XInput pads, DualSense and DualShock 4.
    // A thread of its own does the sending, because a pad on Bluetooth may keep the sender waiting.
    static class Rumble
    {
        public static volatile bool On;
        public static volatile float Strength = 0.6f;
        public static float StrengthOf(string level) { return level == "faint" ? 0.35f : level == "normal" ? 1 : 0.6f; }

        class Pulse { public IntPtr Pad; public string Path; public bool Five; public byte Low, High; public int Time; } // Low is the heavy motor, High the light one

        static readonly object gate = new object();
        static readonly AutoResetEvent news = new AutoResetEvent(false);
        static Pulse next;
        static bool leave;
        static Thread sender;

        // path is null for XInput, where pad is -1 to -4
        public static void Send(IntPtr pad, string path, bool five, bool strong)
        {
            if (!On) return;
            var p = strong ? new Pulse { Low = 70, High = 110, Time = 55 } : new Pulse { Low = 0, High = 75, Time = 28 };
            p.Low = (byte)(p.Low * Strength);
            p.High = (byte)(p.High * Strength);
            p.Pad = pad;
            p.Path = path;
            p.Five = five;
            lock (gate)
            {
                next = p;
                leave = false;
                if (sender == null)
                {
                    sender = new Thread(Work) { IsBackground = true, Name = "rumble" };
                    sender.Start();
                }
            }
            news.Set();
        }

        // Ends what is going on and lets go of the pads, so that a game has them to itself.
        public static void Release()
        {
            lock (gate) { next = null; leave = true; }
            news.Set();
        }

        static void Work()
        {
            Pulse now = null;
            while (true)
            {
                bool told = news.WaitOne(now == null ? Timeout.Infinite : now.Time);
                Pulse then;
                bool close;
                lock (gate) { then = told ? next : null; next = null; close = leave; }
                if (now != null && (then == null || then.Pad != now.Pad)) Set(now, 0, 0);
                if (then != null) Set(then, then.Low, then.High);
                now = then;
                if (!close || now != null) continue;
                foreach (var s in open.Values) if (s != null) LetGo(s);
                open.Clear();
            }
        }

        static void Set(Pulse p, byte low, byte high)
        {
            try
            {
                if (p.Path == null)
                {
                    var v = new Motors { Low = (ushort)(low * 257), High = (ushort)(high * 257) };
                    XInputSetState(-1 - (int)p.Pad, ref v);
                    return;
                }
                Sony s;
                if (!open.TryGetValue(p.Pad, out s)) open[p.Pad] = s = Open(p.Path, p.Five);
                if (s == null) return;
                var report = Report(p.Five, s.Wireless, s.Length, low, high, s.Turn++);
                int sent;
                if (!WriteFile(s.File, report, report.Length, out sent, IntPtr.Zero)) { s.File.Dispose(); open[p.Pad] = null; } // unplugged; tried again when the app comes back to the front
            }
            catch (DllNotFoundException) { On = false; }
            catch (EntryPointNotFoundException) { On = false; }
        }

        // ---------- Sony pads ----------

        class Sony { public SafeFileHandle File; public bool Wireless, Five; public int Length, Turn; }
        static readonly Dictionary<IntPtr, Sony> open = new Dictionary<IntPtr, Sony>(); // null: does not take reports. Only used by the sender

        static Sony Open(string path, bool five)
        {
            int read, write, feature;
            var file = Pad.OpenDevice(path, out read, out write, out feature);
            if (file == null) return null;
            bool wireless = read != 64; // the size of its reports on a cable
            if (write >= (wireless ? 78 : 32)) return new Sony { File = file, Wireless = wireless, Five = five, Length = write };
            file.Dispose();
            return null;
        }

        static void LetGo(Sony s)
        {
            int sent;
            if (s.Five) // games may play sound through the grips of a DualSense, which the plain motors switch off
            {
                var report = Report(true, s.Wireless, s.Length, 0, 0, s.Turn++, false);
                WriteFile(s.File, report, report.Length, out sent, IntPtr.Zero);
            }
            s.File.Dispose();
        }

        // Only the motors are marked as changed, so the light and everything else stay as they are.
        // The layout is the one of the Linux driver made by Sony, hid-playstation.
        internal static byte[] Report(bool five, bool wireless, int length, byte low, byte high, int turn, bool motors = true)
        {
            var r = new byte[length];
            int at = wireless ? 3 : 1; // where the part starts that both kinds of connection share
            if (five)
            {
                r[0] = (byte)(wireless ? 0x31 : 0x02);
                if (wireless) { r[1] = (byte)((turn & 15) << 4); r[2] = 0x10; }
                r[at] = (byte)(motors ? 0x03 : 0); // plain motors instead of sound
                r[at + 2] = high;
                r[at + 3] = low;
            }
            else
            {
                r[0] = (byte)(wireless ? 0x11 : 0x05);
                if (wireless) r[1] = 0xC0;
                r[at] = 0x01;
                r[at + 3] = high;
                r[at + 4] = low;
            }
            if (wireless) BitConverter.GetBytes(Sum(r, 74)).CopyTo(r, 74);
            return r;
        }

        // CRC-32 with the byte 0xA2, which stands for an output report, in front
        static uint Sum(byte[] data, int count)
        {
            uint c = 0xFFFFFFFF;
            for (int i = -1; i < count; i++)
            {
                c ^= i < 0 ? (byte)0xA2 : data[i];
                for (int b = 0; b < 8; b++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1;
            }
            return ~c;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle file, byte[] data, int count, out int sent, IntPtr overlapped);

        // ---------- XInput ----------

        struct Motors { public ushort Low, High; }
        [DllImport("xinput1_4.dll")]
        static extern int XInputSetState(int index, ref Motors motors);
    }
}
