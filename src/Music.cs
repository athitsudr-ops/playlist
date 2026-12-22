using System;

namespace EmuLauncher
{
    // The background music: slow, wide chords with sparse glass notes and a long echo. It is composed here, so there is
    // no recording to ship or license. Everything is written onto a circle (the end runs into the start, echo included),
    // which is what makes the loop seamless.
    static class Music
    {
        public const int Rate = 22050;
        const int Seconds = 64, N = Rate * Seconds;

        // Four chords of 16 seconds, as MIDI notes, lowest first
        static readonly int[][] Chords =
        {
            new[] { 37, 49, 56, 60, 63, 65 }, // D flat major 9
            new[] { 34, 46, 53, 61, 63, 68 }, // B flat minor 11
            new[] { 42, 49, 58, 61, 65, 68 }, // G flat major 9
            new[] { 32, 44, 51, 58, 60, 63 }, // A flat 9
        };
        static readonly int[] Glass = { 73, 75, 77, 80, 82, 85, 87, 89 };

        static readonly float[] table = MakeTable();
        static float[] MakeTable()
        {
            var t = new float[4097];
            for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / 4096);
            return t;
        }

        static double Pitch(double midi) { return 440 * Math.Pow(2, (midi - 69) / 12); }

        // Interleaved left and right samples of one full turn. Takes a moment; run it in the background.
        public static short[] Render()
        {
            float[] left = new float[N], right = new float[N], send = new float[N];
            var random = new Random(7);

            for (int c = 0; c < Chords.Length; c++)
                for (int k = 0; k < Chords[c].Length; k++)
                {
                    double f = Pitch(Chords[c][k]), level = k == 0 ? 0.20 : 0.105 - k * 0.008;
                    for (int side = -1; side <= 1; side += 2) // two slightly detuned voices, one to each side
                        Pad(left, right, send, c * 16 + k * 0.35, 22, f * (1 + side * 0.0013), level, k == 0 ? 0 : side * 0.55, random.NextDouble());
                }

            double at = 2.5;
            int last = -1;
            while (at < Seconds - 1)
            {
                int note = random.Next(Glass.Length);
                if (note == last) note = (note + 3) % Glass.Length;
                last = note;
                Bell(left, right, send, at, Pitch(Glass[note]), 0.030 + 0.030 * random.NextDouble(), random.NextDouble() * 1.4 - 0.7);
                if (random.Next(3) == 0) Bell(left, right, send, at + 0.42, Pitch(Glass[(note + 2) % Glass.Length]), 0.026, random.NextDouble() - 0.5);
                at += 2.2 + random.NextDouble() * 3.2;
            }

            Echo(send, left, 0);
            Echo(send, right, 23);

            float peak = 0.0001f;
            for (int i = 0; i < N; i++) peak = Math.Max(peak, Math.Max(Math.Abs(left[i]), Math.Abs(right[i])));
            var pcm = new short[N * 2];
            float gain = 0.6f * 32767 / peak;
            for (int i = 0; i < N; i++) { pcm[i * 2] = (short)(left[i] * gain); pcm[i * 2 + 1] = (short)(right[i] * gain); }
            return pcm;
        }

        static float Sine(double turns)
        {
            turns -= Math.Floor(turns);
            double p = turns * 4096;
            int i = (int)p;
            return table[i] + (table[i + 1] - table[i]) * (float)(p - i);
        }

        static void Pad(float[] left, float[] right, float[] send, double start, double length, double f, double level, double pan, double phase)
        {
            int from = (int)(start * Rate), count = (int)(length * Rate);
            float l = (float)(level * Math.Sqrt((1 - pan) / 2)), r = (float)(level * Math.Sqrt((1 + pan) / 2)), swell = 0;
            // higher partials get quieter for high notes, which keeps the pad warm
            float second = (float)(0.34 * Math.Min(1, 220 / f)), third = (float)(0.16 * Math.Min(1, 160 / f));
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, turns = f * t + phase;
                if ((i & 31) == 0)
                {
                    double rise = Math.Min(1, t / 5.5), fall = Math.Min(1, (length - t) / 6.5), shape = Math.Sin(rise * Math.PI / 2) * Math.Sin(fall * Math.PI / 2);
                    swell = (float)(shape * (0.86 + 0.14 * Math.Sin(2 * Math.PI * (0.11 * t + phase))));
                }
                float v = (Sine(turns) + second * Sine(2 * turns) + third * Sine(3 * turns)) * swell;
                int at = (from + i) % N;
                left[at] += v * l;
                right[at] += v * r;
                send[at] += v * (float)level * 0.22f;
            }
        }

        static void Bell(float[] left, float[] right, float[] send, double start, double f, double level, double pan)
        {
            int from = (int)(start * Rate), count = (int)(5 * Rate);
            float l = (float)(level * Math.Sqrt((1 - pan) / 2)), r = (float)(level * Math.Sqrt((1 + pan) / 2));
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, soft = Math.Min(1, t / 0.012) * Math.Min(1, (5 - t) / 0.5);
                float v = (float)(soft * (Math.Exp(-t / 1.1) * Sine(f * t) + 0.30 * Math.Exp(-t / 0.45) * Sine(2.003 * f * t) + 0.10 * Math.Exp(-t / 0.15) * Sine(3.9 * f * t)));
                int at = (from + i) % N;
                left[at] += v * l;
                right[at] += v * r;
                send[at] += v * (float)level * 0.75f;
            }
        }

        // A hall made of four damped loops and two diffusers. The first turn only fills it, the second is kept.
        static void Echo(float[] input, float[] output, int spread)
        {
            int[] sizes = { 1117, 1187, 1277, 1361 };
            var loops = new float[4][];
            var at = new int[4];
            var damp = new float[4];
            for (int k = 0; k < 4; k++) loops[k] = new float[sizes[k] + spread];
            float[] a = new float[225 + spread], b = new float[556 + spread];
            int ai = 0, bi = 0;
            for (int turn = 0; turn < 2; turn++)
                for (int i = 0; i < N; i++)
                {
                    float x = input[i] * 0.30f, sum = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        float y = loops[k][at[k]];
                        damp[k] = y * 0.72f + damp[k] * 0.28f;
                        loops[k][at[k]] = x + damp[k] * 0.89f;
                        if (++at[k] == loops[k].Length) at[k] = 0;
                        sum += y;
                    }
                    float d = a[ai], o = d - 0.5f * sum;
                    a[ai] = sum + 0.5f * o;
                    if (++ai == a.Length) ai = 0;
                    d = b[bi];
                    float o2 = d - 0.5f * o;
                    b[bi] = o + 0.5f * o2;
                    if (++bi == b.Length) bi = 0;
                    if (turn == 1) output[i] += o2;
                }
        }
    }
}
