using System;

namespace Radian
{
    /// <summary>
    /// The tune, written as code: eight bars of D minor at 126 beats a minute, split into six layers that loop
    /// together. Plain C# with no Unity calls, so it can be rendered on a background thread.
    /// </summary>
    public static class MusicScore
    {
        public const int Rate = 44100, Beats = 32, Bpm = 126;
        /// <summary>Samples per channel in the loop. Comes out whole at this tempo, so layers never drift apart.</summary>
        public const int Length = Beats * 60 * Rate / Bpm;
        public enum Layer { Pad, Drums, Bass, Site, Arp, Lead }
        public const int Layers = 6;

        const int Step = Length / (Beats * 4);   // a sixteenth note
        // One chord a bar, as MIDI notes: Dm Bb F C, then Dm Bb Gm A to pull back round to the start.
        static readonly int[][] Chords =
        {
            new[] { 62, 65, 69 }, new[] { 58, 62, 65 }, new[] { 60, 65, 69 }, new[] { 60, 64, 67 },
            new[] { 62, 65, 69 }, new[] { 58, 62, 65 }, new[] { 58, 62, 67 }, new[] { 57, 61, 64 }
        };
        static readonly int[] Roots = { 38, 34, 41, 36, 38, 34, 43, 33 };

        static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

        /// <summary>One layer as interleaved stereo, peaking a little under 1.</summary>
        public static float[] Render(Layer layer)
        {
            var b = new Buffer((int)layer + 11);
            switch (layer)
            {
                case Layer.Pad: Pad(b); break;
                case Layer.Drums: Drums(b); break;
                case Layer.Bass: Bass(b); break;
                case Layer.Site: Site(b); break;
                case Layer.Arp: Arp(b); break;
                case Layer.Lead: Lead(b); break;
            }
            return b.Finish();
        }

        sealed class Buffer
        {
            readonly float[] data = new float[Length * 2];
            readonly Random rng;
            public Buffer(int seed) { rng = new Random(seed); }
            public float Noise() => (float)rng.NextDouble() * 2 - 1;

            /// <summary>Adds a note. Whatever rings past the end wraps to the start, so the loop has no seam.</summary>
            public void Add(int start, double seconds, double pan, Func<double, double> wave)
            {
                int n = (int)(seconds * Rate);
                float left = (float)Math.Cos((pan + 1) * Math.PI / 4), right = (float)Math.Sin((pan + 1) * Math.PI / 4);
                for (int i = 0; i < n; i++)
                {
                    float edge = Math.Min(1, Math.Min(i / 40f, (n - i) / 300f));
                    float s = (float)wave((double)i / Rate) * edge;
                    int k = (start + i) % Length * 2;
                    data[k] += s * left;
                    data[k + 1] += s * right;
                }
            }

            /// <summary>Echoes that bounce from side to side, also wrapped.</summary>
            public void PingPong(int delay, float feedback, int times)
            {
                var dry = (float[])data.Clone();
                float gain = 1;
                for (int e = 1; e <= times; e++)
                {
                    gain *= feedback;
                    bool swap = e % 2 == 1;
                    for (int i = 0; i < Length; i++)
                    {
                        int k = (i + delay * e) % Length * 2;
                        data[k] += dry[i * 2 + (swap ? 1 : 0)] * gain;
                        data[k + 1] += dry[i * 2 + (swap ? 0 : 1)] * gain;
                    }
                }
            }

            /// <summary>Dips with every kick, which is what makes it pump.</summary>
            public void Duck(float depth)
            {
                for (int i = 0; i < Length; i++)
                {
                    float t = (float)(i % (Step * 4)) / Rate, g = 1 - depth * (float)Math.Exp(-t * 9) * Math.Min(1, t * 400);
                    data[i * 2] *= g; data[i * 2 + 1] *= g;
                }
            }

            public float[] Finish()
            {
                float peak = 0.001f;
                foreach (float s in data) peak = Math.Max(peak, Math.Abs(s));
                float gain = 0.89f / peak;
                for (int i = 0; i < data.Length; i++) data[i] *= gain;
                return data;
            }
        }

        static double Sin(double x) => Math.Sin(2 * Math.PI * x);
        static double Saw(double x) => 2 * (x - Math.Floor(x + 0.5));

        /// <summary>A low-pass filter whose cut-off can move while a note plays.</summary>
        sealed class Filter
        {
            double low, band;
            public double Low(double x, double hz, double ring)
            {
                double f = 2 * Math.Sin(Math.PI * Math.Min(hz, Rate / 6.0) / Rate);
                low += f * band;
                band += f * (x - low - ring * band);
                return low;
            }
            public double High(double x, double hz) => x - Low(x, hz, 1.2);
        }

        static void Pad(Buffer b)
        {
            double bar = 16.0 * Step / Rate;
            for (int c = 0; c < 8; c++)
                foreach (int note in Chords[c])
                    foreach (int side in new[] { -1, 1 })
                    {
                        double f = Hz(note) * (1 + side * 0.0035), seed = note * 0.37 + side * 0.21;
                        var filter = new Filter();
                        b.Add(c * 16 * Step, bar * 1.18, side * 0.7, t =>
                        {
                            double env = Math.Min(1, t / 0.18) * Math.Min(1, Math.Max(0, (bar * 1.18 - t) / (bar * 0.2)));
                            return filter.Low(Saw(f * t + seed) + 0.5 * Saw(f * 0.5 * t + seed), 620 + 420 * Math.Sin(t * 1.7), 1.3) * env;
                        });
                    }
            b.Duck(0.55f);
        }

        static void Kick(Buffer b, int at, double level) => b.Add(at, 0.34, 0, t =>
            (Sin(46 * t + 9.5 * (1 - Math.Exp(-t * 26)) * 0.42) * Math.Exp(-t * 8.5) + b.Noise() * 0.25 * Math.Exp(-t * 260)) * level);

        static void Hat(Buffer b, int at, double level, double decay, double pan)
        {
            var f = new Filter();
            b.Add(at, Math.Min(0.3, 6 / decay), pan, t => f.High(b.Noise(), 7000) * Math.Exp(-t * decay) * level);
        }

        static void Drums(Buffer b)
        {
            for (int beat = 0; beat < Beats; beat++)
            {
                int at = beat * 4 * Step;
                Kick(b, at, 1);
                Hat(b, at + 2 * Step, 0.42, 16, 0.25);
                for (int s = 0; s < 4; s++) if (s != 2) Hat(b, at + s * Step, s == 0 ? 0.13 : 0.2, 70, -0.25);
                if (beat % 2 == 1)
                {
                    var f = new Filter();
                    // A clap is several hands, not quite together.
                    b.Add(at, 0.26, 0, t =>
                    {
                        double hands = t < 0.012 ? 1 - t / 0.012 : t < 0.024 ? 1 - (t - 0.012) / 0.012 : Math.Exp(-(t - 0.024) * 19);
                        return (f.High(b.Noise(), 1100) * 0.75 + Sin(196 * t) * 0.3 * Math.Exp(-t * 30)) * hands * 0.8;
                    });
                }
            }
            Kick(b, (15 * 4 + 3) * Step, 0.6);
            for (int s = 0; s < 8; s++)   // a snare run into the turn
            {
                var f = new Filter();
                double level = 0.15 + s * 0.065;
                b.Add((30 * 4 + s) * Step, 0.12, s % 2 == 0 ? -0.2 : 0.2, t => (f.High(b.Noise(), 900) + Sin(210 * t)) * Math.Exp(-t * 34) * level);
            }
        }

        static void Bass(Buffer b)
        {
            // Off the beat, answering the kick, with an octave jump at the end of each bar.
            int[] hits = { 2, 3, 6, 7, 10, 11, 14, 15 };
            for (int bar = 0; bar < 8; bar++)
                foreach (int h in hits)
                {
                    double f = Hz(Roots[bar] + (h >= 14 ? 12 : 0));
                    var filter = new Filter();
                    b.Add((bar * 16 + h) * Step, 0.135, 0, t =>
                        filter.Low(Saw(f * t) + 0.6 * Saw(f * 1.006 * t + 0.3), 240 + 1500 * Math.Exp(-t * 20), 0.75) * 0.6 * Math.Min(1, (0.135 - t) * 40) + Sin(f * t) * 0.55 * Math.Exp(-t * 5));
                }
        }

        /// <summary>The building site joins in: struck tube, an anvil and a ratchet.</summary>
        static void Site(Buffer b)
        {
            void Clank(int step, double f, double level, double pan) => b.Add(step * Step, 0.5, pan, t =>
                (Sin(f * t) + 0.8 * Sin(f * 2.76 * t) * Math.Exp(-t * 6) + 0.5 * Sin(f * 5.4 * t) * Math.Exp(-t * 14) + b.Noise() * 0.5 * Math.Exp(-t * 200)) * Math.Exp(-t * 10) * level);
            int[] pattern = { 0, 3, 6, 10, 12 };
            for (int bar = 0; bar < 8; bar++)
            {
                for (int i = 0; i < pattern.Length; i++) Clank(bar * 16 + pattern[i], Hz(i % 2 == 0 ? 81 : 86), i == 0 ? 0.55 : 0.38, i % 2 == 0 ? -0.55 : 0.55);
                if (bar % 2 == 1)
                    for (int r = 0; r < 6; r++)
                    {
                        var f = new Filter();
                        b.Add((bar * 16 + 13) * Step + r * Step / 2, 0.03, 0.4, t => f.High(b.Noise(), 3000) * Math.Exp(-t * 160) * 0.7);
                    }
            }
        }

        static void Arp(Buffer b)
        {
            int[] order = { 0, 1, 2, 3, 2, 1, 4, 2 };
            for (int s = 0; s < Beats * 4; s++)
            {
                var c = Chords[s / 16];
                int o = order[s % 8];
                double f = Hz(o < 3 ? c[o] + 12 : c[o - 3] + 24), level = s % 4 == 0 ? 0.5 : 0.36;
                var filter = new Filter();
                b.Add(s * Step, 0.24, s % 2 == 0 ? -0.35 : 0.35, t =>
                    filter.Low((Sin(f * t) > 0 ? 1 : -1) * 0.5 + Saw(f * t) * 0.5, 900 + 3600 * Math.Exp(-t * 22), 0.9) * Math.Exp(-t * 11) * level);
            }
            b.PingPong(Step * 3, 0.42f, 4);
        }

        static void Lead(Buffer b)
        {
            // Step, note, length in steps.
            int[,] tune =
            {
                { 0, 74, 3 }, { 3, 77, 3 }, { 6, 81, 6 }, { 12, 79, 4 }, { 16, 77, 3 }, { 19, 74, 3 }, { 22, 77, 8 },
                { 32, 72, 3 }, { 35, 77, 3 }, { 38, 81, 6 }, { 44, 84, 4 }, { 48, 79, 10 }, { 60, 76, 2 }, { 62, 77, 2 },
                { 64, 74, 3 }, { 67, 77, 3 }, { 70, 81, 6 }, { 76, 82, 4 }, { 80, 86, 6 }, { 86, 84, 4 }, { 90, 82, 6 },
                { 96, 82, 3 }, { 99, 81, 3 }, { 102, 79, 6 }, { 108, 77, 4 }, { 112, 76, 6 }, { 118, 73, 4 }, { 122, 76, 6 }
            };
            for (int i = 0; i < tune.GetLength(0); i++)
            {
                double f = Hz(tune[i, 1]), hold = tune[i, 2] * Step / (double)Rate;
                foreach (int side in new[] { -1, 1 })
                {
                    var filter = new Filter();
                    b.Add(tune[i, 0] * Step, hold + 0.12, side * 0.3, t =>
                    {
                        double vibrato = 0.0022 * Sin(5.4 * t) * Math.Min(1, t * 3), env = Math.Min(1, t / 0.012) * (t < hold ? 1 - 0.35 * Math.Min(1, t * 4) : 0.65 * Math.Exp(-(t - hold) * 26));
                        return filter.Low(Saw(f * (1 + side * 0.003) * t + vibrato * f * 0.04 + side * 0.17), 1300 + 2600 * Math.Exp(-t * 7), 1) * env * 0.5;
                    });
                }
            }
            b.PingPong(Step * 6, 0.3f, 2);
            b.Duck(0.25f);
        }
    }
}
