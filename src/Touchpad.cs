using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace EmuLauncher
{
    // The touchpad of a Sony controller as a mouse: one finger moves the pointer, pressing the pad is the left button, two
    // fingers roll the wheel. On the covers a swipe to the side turns them instead, without a press. Pad.cs feeds it, only while the app or a DS game is in front, and always from the same thread.
    static class Touchpad
    {
        public static volatile bool On = true;
        public static volatile bool Swipes;     // the covers are showing and nothing lies over them
        public static event Action<int> Swiped; // so many covers further, on the thread of the controller

        const int Width = 1920;           // steps across the pad
        const int Slop = 8, Firm = 40;    // a finger that rests, or presses the pad down, is not a movement yet
        const double Notch = 110;         // steps for one notch of the wheel
        const int Aim = 24;               // it takes this far to tell a swipe from a way of the pointer
        const double Cover = 150;         // steps for one cover, fewer when the finger is quick
        internal static Func<double> Clock = () => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        internal static Action<uint, int, int, int> Send = Inject; // what happens, x, y, wheel
        const uint Move = 1, LeftDown = 2, LeftUp = 4, Wheel = 0x800;

        // whether it moved or pressed the pointer just now, so that it was not a mouse
        static int steered;
        public static bool Steering { get { int s = Thread.VolatileRead(ref steered); return s != 0 && Environment.TickCount - s < 300; } }

        static IntPtr owner;
        static int spoke;
        static bool known, pressed, moving, swiping;
        static double pointed = -10000, clock, speed;
        static int fingers, finger, slop, x, y;
        static double restX, restY, roll;

        // at: where the two touch points of four bytes begin, or -1 when this kind of report has none
        public static void Read(IntPtr device, byte[] r, int at, bool press)
        {
            if (!On) { Release(); return; }
            bool a = at >= 0 && (r[at] & 0x80) == 0, b = at >= 0 && (r[at + 4] & 0x80) == 0;

            // tools such as DSX show one pad twice: follow only the one that spoke first
            int now = Environment.TickCount;
            if (owner != device)
            {
                if (owner != IntPtr.Zero && now - spoke < 500) return;
                if (!a && !b && !press) return;
                Release();
                owner = device;
                known = true;
            }
            if (a || b || press) spoke = now;

            if (press != pressed && known)
            {
                pressed = press;
                pointed = Clock();
                Thread.VolatileWrite(ref steered, now | 1);
                Send(press ? LeftDown : LeftUp, 0, 0, 0);
                Rest(Firm);
            }

            int count = (a ? 1 : 0) + (b ? 1 : 0);
            if (count == 0) { fingers = 0; return; }
            int p = a ? at : at + 4, id = r[p] & 0x7F, nx = X(r, p), ny = Y(r, p);
            if (count == 2) { nx = (nx + X(r, at + 4)) / 2; ny = (ny + Y(r, at + 4)) / 2; }
            if (count != fingers || id != finger)
            {
                // a finger came or went: the middle jumps, so begin again from here
                fingers = count;
                finger = id;
                x = nx;
                y = ny;
                roll = 0;
                Rest(pressed ? Firm : Swipes ? Aim : Slop);
                return;
            }
            int dx = nx - x, dy = ny - y;
            if (!moving)
            {
                if (dx * dx + dy * dy < slop * slop) return;
                moving = true; // from here on, without a leap over the slop
                // the first stretch decides for as long as the finger stays down; who has just steered the pointer goes on doing so
                clock = Clock();
                speed = 0;
                swiping = Swipes && !pressed && Math.Abs(dx) > 1.4 * Math.Abs(dy) && (count == 2 || clock - pointed > 700);
                x = nx;
                y = ny;
                return;
            }
            x = nx;
            y = ny;
            if (swiping && !pressed)
            {
                double t = Clock();
                speed += (Math.Abs(dx) / Math.Max(1, t - clock) - speed) * 0.2;
                clock = t;
                roll -= dx * Math.Max(1, Math.Min(2.5, speed / 2)); // the covers follow the finger
                int far = (int)(roll / Cover);
                roll -= far * Cover;
                if (far != 0 && Swiped != null) Swiped(far);
                return;
            }
            if (count == 2)
            {
                roll += dy; // the page follows the fingers
                int n = (int)(roll / Notch);
                roll -= n * Notch;
                for (int i = 0; i < Math.Abs(n); i++) Send(Wheel, 0, 0, Math.Sign(n) * 120);
                return;
            }
            double scale = GetSystemMetrics(0) * 0.7 / Width;
            restX += dx * scale;
            restY += dy * scale;
            int mx = (int)restX, my = (int)restY;
            restX -= mx;
            restY -= my;
            if (mx == 0 && my == 0) return;
            pointed = Clock();
            Thread.VolatileWrite(ref steered, now | 1);
            Send(Move, mx, my, 0);
        }

        static int X(byte[] r, int p) { return r[p + 1] | (r[p + 2] & 15) << 8; }
        static int Y(byte[] r, int p) { return r[p + 2] >> 4 | r[p + 3] << 4; }

        static void Rest(int needed) { slop = needed; moving = false; restX = restY = 0; }

        // Never leaves the button held down, for example when the click brought another window to the front.
        public static void Release()
        {
            if (pressed) Send(LeftUp, 0, 0, 0);
            pressed = known = false;
            owner = IntPtr.Zero;
            fingers = 0;
        }

        static void Inject(uint what, int dx, int dy, int wheel)
        {
            var list = new[] { new Input { X = dx, Y = dy, Data = wheel, Flags = what } };
            SendInput(1, list, Marshal.SizeOf(typeof(Input)));
        }

        // INPUT with a MOUSEINPUT inside, 64 bit
        [StructLayout(LayoutKind.Sequential)]
        struct Input { public uint Type, Pad; public int X, Y, Data; public uint Flags, Time, Pad2; public IntPtr Extra; }
        [DllImport("user32.dll")]
        static extern uint SendInput(uint count, Input[] list, int size);
        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);
    }
}
