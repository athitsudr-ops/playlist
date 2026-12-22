using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace EmuLauncher
{
    // One soft instrument, tuned to the key of the music. Higher means on or yes, lower means off or back.
    public enum Sfx { Hover, Click, Launch, Success, On, Off, Confirm, Back, Warn }

    // The audio manager: one output that mixes background music and interface sounds, each with its own switch and level.
    // Everything is computed here, so there are no sound files to ship.
    // The output stays open while the app is in use: many USB headphones and DACs sleep between sounds and need
    // a moment to wake up, which would swallow anything this short.
    public static class Sounds
    {
        public static volatile bool Enabled = true;
        static volatile int volume = 35, musicVolume = 40;
        static volatile bool musicEnabled;

        const int Rate = 44100, Frames = 441, Buffers = 8; // eight buffers of 10 ms
        const int StayOpen = 45000;                        // an open output keeps the PC from sleeping, so not forever
        const int MusicRest = 600000;                      // music pauses after ten minutes without any input
        const float FadeOut = 0.8f, FadeIn = 2.2f;         // seconds

        class Voice { public float[] Data; public double At; public double Step; }
        static readonly object gate = new object();
        static readonly List<Voice> voices = new List<Voice>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly Random random = new Random();
        static volatile Dictionary<Sfx, float[]> ready;
        static bool started;
        static int lastHover, quietUntil;
        static volatile int lastUse;
        static volatile bool active, playing, leaving;
        internal static volatile int Late, Opened; // for tests

        static volatile short[] music;
        static bool composing;
        static double musicAt;
        static float musicLevel;
        static volatile float musicGain;
        internal static float MusicGain { get { return musicGain; } }

        public static int Volume
        {
            get { return volume; }
            set { volume = Math.Max(0, Math.Min(100, value)); }
        }

        public static int MusicVolume
        {
            get { return musicVolume; }
            set { musicVolume = Math.Max(0, Math.Min(100, value)); Touch(); }
        }

        public static bool MusicEnabled
        {
            get { return musicEnabled; }
            set { musicEnabled = value; Touch(); }
        }

        // A web page inside the app is playing sound: the music makes way for it.
        static volatile bool hush;
        public static bool Hush { set { hush = value; if (!value) Touch(); } }

        internal static event Action<Sfx> Played;

        // The app came to the front (true) or went to the back (false).
        public static void Active(bool on)
        {
            active = on;
            if (on) Touch();
        }

        // Audio focus: a game is starting or running (true), or has closed (false).
        public static void Game(bool on)
        {
            if (playing == on) return;
            playing = on;
            if (!on) Active(true); // the launcher returns to the front together with its music
        }

        // Something is being used: have the output ready before the first sound is needed.
        public static void Touch()
        {
            lastUse = Environment.TickCount;
            if (!active || (!Enabled && !musicEnabled)) return;
            if (!started)
            {
                started = true;
                new Thread(Run) { IsBackground = true, Name = "audio", Priority = ThreadPriority.Highest }.Start();
            }
            if (musicEnabled && !composing)
            {
                composing = true;
                new Thread(() => { music = Music.Render(); wake.Set(); }) { IsBackground = true, Name = "music", Priority = ThreadPriority.BelowNormal }.Start();
            }
            wake.Set();
        }

        public static void Play(Sfx s)
        {
            if (!Enabled || !active || volume == 0) return;
            int now = Environment.TickCount;
            if (s == Sfx.Hover)
            {
                // sweeping over many items gives a few ticks, not a rattle, and never covers a real answer
                if (now - lastHover < 110 || now - quietUntil < 0) return;
                lastHover = now;
            }
            else quietUntil = now + 160;
            Touch();
            if (Played != null) Played(s);
            var sounds = ready;
            if (sounds == null) return; // still warming up, in the first moments after the start
            // a slightly different pitch each time keeps quick sweeps from sounding mechanical
            double step = s == Sfx.Hover ? 0.97 + 0.06 * random.NextDouble() : 1;
            lock (gate)
            {
                if (voices.Count > 7) voices.RemoveAt(0);
                voices.Add(new Voice { Data = sounds[s], Step = step });
            }
        }

        // The app is closing: a short fade instead of a cut. Waits for it.
        public static void Leave()
        {
            leaving = true;
            for (int i = 0; i < 30 && musicGain > 0; i++) Thread.Sleep(10);
        }

        // ---------- output ----------

        static void Run()
        {
            var sounds = new Dictionary<Sfx, float[]>();
            foreach (Sfx s in Enum.GetValues(typeof(Sfx))) sounds[s] = Samples(s);
            ready = sounds;
            while (true)
            {
                wake.WaitOne();
                if (!Wanted) continue;
                try { Stream(); }
                catch (Exception) { Thread.Sleep(500); } // no sound device: try again on the next use
                musicGain = 0;
                lock (gate) voices.Clear();
            }
        }

        static bool MusicWanted
        {
            get { return !hush && (musicEnabled && musicVolume > 0 && music != null && active && !playing && !leaving && Environment.TickCount - lastUse < MusicRest); }
        }

        static bool Wanted
        {
            get
            {
                if (MusicWanted || musicGain > 0) return true;
                lock (gate) if (voices.Count > 0) return true;
                return Enabled && active && Environment.TickCount - lastUse < StayOpen;
            }
        }

        static void Stream()
        {
            var format = new Format { Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, Align = 4, Bits = 16 };
            var done = new AutoResetEvent(false);
            IntPtr output;
            if (waveOutOpen(out output, -1, ref format, done.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000) != 0) return;
            Opened++;
            int head = Marshal.SizeOf(typeof(Header)), bytes = Frames * 4, turn = 0;
            var memory = Marshal.AllocHGlobal(Buffers * (head + bytes));
            var pcm = new short[Frames * 2];
            try
            {
                for (int i = 0; i < Buffers; i++)
                {
                    var h = memory + i * (head + bytes);
                    Marshal.StructureToPtr(new Header { Data = h + head, Length = bytes }, h, false);
                    waveOutPrepareHeader(output, h, head);
                    Fill(pcm, h + head);
                    if (waveOutWrite(output, h, head) != 0) return;
                }
                while (Wanted)
                {
                    if (!done.WaitOne(400)) return; // the device is gone; the next use opens the new one
                    for (int n = 0; n < Buffers; n++)
                    {
                        var h = memory + turn * (head + bytes);
                        if ((((Header)Marshal.PtrToStructure(h, typeof(Header))).Flags & 1) == 0) break;
                        if (n == Buffers - 1) Late++;
                        Fill(pcm, h + head);
                        if (waveOutWrite(output, h, head) != 0) return;
                        turn = (turn + 1) % Buffers;
                    }
                }
            }
            finally
            {
                waveOutReset(output);
                for (int i = 0; i < Buffers; i++) waveOutUnprepareHeader(output, memory + i * (head + bytes), head);
                waveOutClose(output);
                Marshal.FreeHGlobal(memory);
                done.Close();
            }
        }

        static int flip = 1;

        static void Fill(short[] pcm, IntPtr target)
        {
            float level = volume / 100f, goal = musicVolume / 100f, gain = musicGain;
            var song = music;
            float step = MusicWanted ? 1 / (FadeIn * Rate) : -1 / ((leaving ? 0.15f : FadeOut) * Rate);
            lock (gate)
            {
                for (int i = 0; i < Frames; i++)
                {
                    float sum = 0, left = 0, right = 0;
                    foreach (var v in voices)
                    {
                        int at = (int)v.At;
                        if (at + 1 >= v.Data.Length) continue;
                        sum += v.Data[at] + (v.Data[at + 1] - v.Data[at]) * (float)(v.At - at);
                        v.At += v.Step;
                    }
                    sum *= level;
                    gain = Math.Max(0, Math.Min(1, gain + step));
                    musicLevel += (goal - musicLevel) * 0.0008f; // moving the slider glides
                    if (gain > 0 && song != null)
                    {
                        int turns = song.Length / 2, at = (int)musicAt, next = at + 1 == turns ? 0 : at + 1;
                        float part = (float)(musicAt - at), loud = gain * gain * (3 - 2 * gain) * musicLevel / 32768f;
                        left = (song[at * 2] + (song[next * 2] - song[at * 2]) * part) * loud;
                        right = (song[at * 2 + 1] + (song[next * 2 + 1] - song[at * 2 + 1]) * part) * loud;
                        musicAt += (double)Music.Rate / Rate;
                        if (musicAt >= turns) musicAt -= turns;
                    }
                    // the last bit keeps moving: some devices also sleep during complete silence
                    if (i % 63 == 0) flip = -flip;
                    pcm[i * 2] = Out(sum + left);
                    pcm[i * 2 + 1] = Out(sum + right);
                }
                voices.RemoveAll(v => (int)v.At + 1 >= v.Data.Length);
            }
            musicGain = gain;
            Marshal.Copy(pcm, 0, target, pcm.Length);
        }

        static short Out(float v)
        {
            float size = Math.Abs(v);
            if (size > 0.8f) v = Math.Sign(v) * (0.8f + 0.2f * (float)Math.Tanh((size - 0.8f) / 0.2f)); // rounds off peaks instead of clipping
            return (short)(v * 32000 + flip);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct Format { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm.dll")]
        static extern int waveOutOpen(out IntPtr output, int device, ref Format format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")]
        static extern int waveOutPrepareHeader(IntPtr output, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveOutUnprepareHeader(IntPtr output, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveOutWrite(IntPtr output, IntPtr header, int size);
        [DllImport("winmm.dll")]
        static extern int waveOutReset(IntPtr output);
        [DllImport("winmm.dll")]
        static extern int waveOutClose(IntPtr output);

        // ---------- the sounds ----------

        const double Db3 = 138.59, Ab3 = 207.65, Db4 = 277.18, Ab4 = 415.30, Db5 = 554.37, Ab5 = 830.61;

        // The only instrument: a round, felt-soft note with a faint octave that is gone first.
        static void Note(float[] mix, double start, double f, double ring, double loud, double attack = 0.004)
        {
            int first = (int)(start * Rate);
            for (int i = 0; first + i < mix.Length; i++)
            {
                double t = (double)i / Rate, left = (double)(mix.Length - first - i) / Rate, turn = 2 * Math.PI * f * t;
                double rise = t < attack ? 0.5 - 0.5 * Math.Cos(Math.PI * t / attack) : 1;
                mix[first + i] += (float)((Math.Sin(turn) * Math.Exp(-t / ring) + 0.18 * Math.Sin(2 * turn) * Math.Exp(-t / (ring * 0.4))) * rise * Math.Min(1, left / 0.03) * loud);
            }
        }

        internal static float[] Samples(Sfx sound)
        {
            double seconds = sound == Sfx.Launch ? 1.8 : sound == Sfx.Success ? 0.7 : sound == Sfx.Hover ? 0.10 : 0.30;
            var mix = new float[(int)(seconds * Rate)];
            switch (sound)
            {
                case Sfx.Hover:
                    Note(mix, 0, Ab5, 0.016, 0.07);
                    break;
                case Sfx.Click:
                    Note(mix, 0, Db4, 0.036, 0.34);
                    break;
                case Sfx.On:
                case Sfx.Confirm:
                    Note(mix, 0, Ab4, 0.045, 0.27);
                    break;
                case Sfx.Off:
                case Sfx.Back:
                    Note(mix, 0, Ab3, 0.045, 0.38);
                    break;
                case Sfx.Success:
                    Note(mix, 0, Db5, 0.08, 0.20);
                    Note(mix, 0.11, Ab5, 0.13, 0.17);
                    break;
                case Sfx.Launch: // one open chord that swells and fades together with the music
                    Note(mix, 0, Db3, 0.50, 0.26, 0.05);
                    Note(mix, 0, Ab3, 0.46, 0.17, 0.07);
                    Note(mix, 0, Db4, 0.42, 0.13, 0.09);
                    Note(mix, 0, Ab4, 0.34, 0.06, 0.12);
                    break;
                default: // Warn
                    Note(mix, 0, Ab3, 0.035, 0.34);
                    Note(mix, 0.12, Ab3, 0.035, 0.34);
                    break;
            }
            return mix;
        }
    }
}