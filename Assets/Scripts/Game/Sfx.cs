using System;
using UnityEngine;

namespace Radian
{
    /// <summary>All sound is synthesised at startup, so the project ships no audio files.</summary>
    public sealed class Sfx : MonoBehaviour
    {
        const int Rate = 44100;
        AudioSource[] voices;
        int next;
        AudioClip thud, chime, whoosh, clang, pickup, alarm, rumble, click, fanfare, release, crack, crumble, creak, ping, thunder, tick, stamp, swish, bonk, skid;
        AudioSource rainLoop, windLoop, rotorLoop;
        /// <summary>Slows every new sound down, for the replay.</summary>
        public float Speed = 1;

        public bool Muted
        {
            get => AudioListener.volume == 0;
            // At a booth one visitor's choice must not outlast their turn, so it isn't stored.
            set { if (!Booth.On) PlayerPrefs.SetInt("muted", value ? 1 : 0); AudioListener.volume = value ? 0 : 1; }
        }

        public void Init()
        {
            voices = new AudioSource[16];
            for (int i = 0; i < voices.Length; i++) { voices[i] = gameObject.AddComponent<AudioSource>(); voices[i].playOnAwake = false; }
            AudioListener.volume = !Booth.On && PlayerPrefs.GetInt("muted", 0) == 1 ? 0 : 1;

            var rng = new System.Random(3);
            float Noise() => (float)rng.NextDouble() * 2 - 1;
            float Sin(float f, float t) => Mathf.Sin(2 * Mathf.PI * f * t);
            float low = 0;
            float LowNoise(float k) => low += (Noise() - low) * k;

            thud = Make("thud", 0.35f, t => (Sin(95 - 90 * t, t) * 0.9f + LowNoise(0.2f) * 0.8f) * Mathf.Exp(-t * 14) + (Sin(1240, t) + Sin(1870, t)) * 0.07f * Mathf.Exp(-t * 24));
            chime = Make("chime", 0.8f, t => (Sin(880, t) + 0.5f * Sin(1320, t) + 0.25f * Sin(2640, t)) * 0.33f * Mathf.Exp(-t * 6));
            whoosh = Make("whoosh", 1.1f, t => LowNoise(0.06f + 0.1f * Mathf.Sin(t * 2.8f)) * 1.6f * Mathf.Sin(Mathf.PI * t / 1.1f));
            clang = Make("clang", 0.7f, t => (Sin(523, t) + Sin(787, t) + Sin(1373, t) + 0.6f * Sin(2111, t)) * 0.24f * Mathf.Exp(-t * 7) + Noise() * 0.4f * Mathf.Exp(-t * 60));
            pickup = Make("pickup", 0.45f, t => Sin(t < 0.09f ? 660 : t < 0.18f ? 880 : 1320, t) * 0.4f * Mathf.Exp(-t * 5));
            alarm = Make("alarm", 0.5f, t => Mathf.Sign(Sin(t % 0.25f < 0.125f ? 620 : 470, t)) * 0.16f * Mathf.Clamp01((0.5f - t) * 12));
            rumble = Make("rumble", 2.8f, t => (LowNoise(0.03f) * 4.5f + Sin(42, t) * 0.3f) * Mathf.Clamp01(t * 14) * Mathf.Exp(-t * 1.3f) + (rng.NextDouble() < 0.002 ? Noise() * 0.6f : 0));
            click = Make("click", 0.07f, t => Sin(1100, t) * 0.35f * Mathf.Exp(-t * 60));
            release = Make("release", 0.16f, t => (Noise() * 0.25f + Sin(340 - 900 * t, t) * 0.4f) * Mathf.Exp(-t * 22));
            fanfare = Make("fanfare", 1.3f, t =>
            {
                float f = t < 0.13f ? 523 : t < 0.26f ? 659 : t < 0.39f ? 784 : 1047;
                return (Sin(f, t) + 0.4f * Sin(f * 2, t) + 0.3f * Sin(f * 1.5f, t)) * 0.28f * (t < 0.39f ? 1 : Mathf.Exp(-(t - 0.39f) * 4));
            });
            MakeMore(rng);
        }

        void MakeMore(System.Random rng)
        {
            float Noise() => (float)rng.NextDouble() * 2 - 1;
            float Sin(float f, float t) => Mathf.Sin(2 * Mathf.PI * f * t);
            float a = 0, b = 0, c = 0, grain = 0, phase = 0;
            float hiss = 0;
            float Hiss(float amount) => hiss += (Noise() - hiss) * amount;
            crack = Make("wood crack", 0.4f, t =>
            {
                // A few sharp splits close together, each ringing briefly like a snapped board.
                float s = 0;
                foreach (float at in new[] { 0f, 0.045f, 0.11f }) if (t >= at) s += (Noise() * 0.7f + Sin(410 + at * 2600, t - at) * 0.5f) * Mathf.Exp(-(t - at) * 70);
                return s * 0.7f;
            });
            crumble = Make("brick crumble", 0.6f, t =>
            {
                if (rng.NextDouble() < 0.012 * Mathf.Exp(-t * 4)) grain = Noise();
                grain *= 0.985f;
                a += (Noise() * 0.8f - a) * 0.18f;
                return a * 0.7f * Mathf.Exp(-t * 9) + grain * 0.6f * Mathf.Exp(-t * 3);
            });
            creak = Make("creak", 1.1f, t =>
            {
                // Stick and slip: the pitch climbs in small jerks as steel takes load.
                float f = 95 + 60 * t + 26 * Mathf.Sin(t * 31) + 14 * Mathf.Sin(t * 83);
                phase += f / Rate;
                float saw = phase % 1 * 2 - 1;
                b += (saw - b) * 0.22f;
                return (b * 0.4f + Sin(f * 7.1f, t) * 0.05f) * Mathf.Sin(Mathf.PI * t / 1.1f) * (0.6f + 0.4f * Mathf.Sin(t * 47));
            });
            ping = Make("bolt", 0.5f, t => (Sin(2350, t) + 0.6f * Sin(3710, t) + 0.3f * Sin(5230, t)) * 0.2f * Mathf.Exp(-t * 11) + Noise() * 0.3f * Mathf.Exp(-t * 160));
            thunder = Make("thunder", 4.2f, t =>
            {
                c += (Noise() - c) * (0.012f + 0.10f * Mathf.Exp(-t * 5));
                float roll = 0.55f + 0.45f * Mathf.Sin(t * 5.3f + Mathf.Sin(t * 2.1f) * 2);
                return c * 5.2f * Mathf.Clamp01(t * 30) * Mathf.Exp(-t * 0.95f) * roll;
            });
            // A soft bonk and a cross squawk; and a load skidding over ice.
            bonk = Make("bird", 0.75f, t => (Sin(190 - 260 * t, t) * 0.8f + Hiss(0.3f) * 0.5f) * Mathf.Exp(-t * 22)
                + (t < 0.13f ? 0 : Mathf.Sign(Sin(1150 - 700 * (t - 0.13f) + 90 * Mathf.Sin(t * 190), t)) * 0.11f * Mathf.Exp(-Mathf.Repeat(t - 0.13f, 0.2f) * 13) * Mathf.Exp(-(t - 0.13f) * 2.2f)));
            skid = Make("skid", 0.45f, t => (Hiss(0.5f) * 0.5f + Sin(2100 - 1500 * t, t) * 0.10f * (0.5f + 0.5f * Sin(47, t))) * Mathf.Clamp01(t * 40) * Mathf.Exp(-t * 6));
            tick = Make("tick", 0.05f, t => (Sin(1480, t) * 0.4f + Noise() * 0.2f * Mathf.Exp(-t * 300)) * Mathf.Exp(-t * 90));
            stamp = Make("stamp", 0.7f, t => (Sin(74 - 40 * t, t) * 0.9f + Noise() * 0.5f * Mathf.Exp(-t * 60)) * Mathf.Exp(-t * 13) + (Sin(698, t) + 0.7f * Sin(1397, t) + 0.5f * Sin(1905, t)) * 0.16f * Mathf.Exp(-t * 7));
            float gust = 0;
            swish = Make("swish", 0.5f, t => { gust += (Noise() - gust) * (0.08f + 0.35f * Mathf.Sin(Mathf.PI * t / 0.5f)); return gust * 0.9f * Mathf.Sin(Mathf.PI * t / 0.5f); });
            // Blades slapping the air, eleven times a second, over the engine's drone.
            rotorLoop = Loop("rotor", 2, (t, n) => n * (0.5f + 5f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2 * 11), 6)) + Mathf.Sin(t * Mathf.PI * 2 * 88) * 0.05f, 0.05f);
            rainLoop = Loop("rain", 4, (t, n) => n * 0.35f, 0.42f);
            windLoop = Loop("wind", 6, (t, n) => n * (2.6f + 1.1f * Mathf.Sin(t * Mathf.PI * 2 / 6) + 0.6f * Mathf.Sin(t * Mathf.PI * 6 / 6)), 0.022f);

            AudioSource Loop(string name, int seconds, Func<float, float, float> wave, float smooth)
            {
                int n = seconds * Rate, blend = Rate / 2;
                var raw = new float[n + blend];
                float low = 0;
                for (int i = 0; i < raw.Length; i++) { low += (Noise() - low) * smooth; raw[i] = low; }
                var data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    // Cross-fade the tail into the start so the join can't be heard.
                    float x = i < blend ? Mathf.Lerp(raw[n + i], raw[i], (float)i / blend) : raw[i];
                    data[i] = Mathf.Clamp(wave((float)i / Rate, x), -1, 1);
                }
                var clip = AudioClip.Create(name, n, 1, Rate, false);
                clip.SetData(data, 0);
                var s = gameObject.AddComponent<AudioSource>();
                s.clip = clip; s.loop = true; s.volume = 0; s.playOnAwake = false;
                return s;
            }
        }

        /// <summary>Sets the level of the steady rain and wind, 0 to 1. Silent ones are stopped, not just turned down.</summary>
        public void Ambience(float rain, float wind)
        {
            Level(rainLoop, rain * 0.45f);
            Level(windLoop, wind * 0.6f);
        }

        /// <summary>The helicopter, 0 to 1 by how near it is.</summary>
        public void Rotor(float near, float pan) { Level(rotorLoop, near * 0.4f); rotorLoop.panStereo = pan; }

        static void Level(AudioSource s, float volume)
        {
            s.volume = volume;
            if (volume > 0.01f && !s.isPlaying) s.Play();
            else if (volume <= 0.01f && s.isPlaying) s.Stop();
        }

        static AudioClip Make(string name, float seconds, Func<float, float> wave)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++)
                data[i] = Mathf.Clamp(wave((float)i / Rate), -1, 1) * Mathf.Clamp01((n - i) / 400f); // short tail avoids clicks
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void Play(AudioClip clip, float volume, float pitch = 1)
        {
            var v = voices[next++ % voices.Length];
            v.clip = clip; v.volume = volume; v.pitch = pitch * Speed;
            v.Play();
        }

        static readonly int[] Scale = { 0, 2, 4, 7, 9, 12, 14, 16, 19, 21, 24 };

        /// <param name="weight">Of the piece: heavy ones land deeper and louder.</param>
        public void Land(LandQuality q, int combo, float weight, Stuff stuff)
        {
            Play(thud, Mathf.Clamp01(0.55f + weight * 0.35f), Mathf.Lerp(1.25f, 0.72f, Mathf.InverseLerp(0.6f, 1.5f, weight)) * UnityEngine.Random.Range(0.96f, 1.05f));
            Material(stuff, 0.22f + weight * 0.12f);
            if (q == LandQuality.Perfect) Play(chime, 0.55f, Mathf.Pow(2, Scale[Mathf.Clamp(combo - 1, 0, Scale.Length - 1)] / 12f) * 0.7937f);   // in the key of the music
            else if (q == LandQuality.Sloppy) Play(clang, 0.35f, 0.7f);
        }
        public void Release() => Play(release, 0.5f);
        public void Hit() => Play(clang, 0.8f);
        public void Wind() => Play(whoosh, 0.9f);
        public void Pickup() => Play(pickup, 0.7f);
        public void Alarm() => Play(alarm, 0.55f);
        public void Collapse() => Play(rumble, 1f);
        public void Crash(float strength, Stuff stuff)
        {
            Material(stuff, 0.15f + strength * 0.55f);
            if (strength > 0.4f) Play(thud, strength, UnityEngine.Random.Range(0.5f, 0.7f));
        }

        void Material(Stuff stuff, float volume)
        {
            float pitch = UnityEngine.Random.Range(0.75f, 1.1f);
            if ((stuff & Stuff.Metal) != 0) Play(clang, volume * 0.8f, pitch * 0.8f);
            if ((stuff & Stuff.Brick) != 0) Play(crumble, volume, pitch);
            if ((stuff & Stuff.Wood) != 0) Play(crack, volume * 0.8f, pitch);
        }

        public void Creak(float danger) => Play(creak, 0.25f + danger * 0.5f, UnityEngine.Random.Range(0.7f, 1.2f));
        public void Ping() => Play(ping, 0.4f, UnityEngine.Random.Range(0.85f, 1.2f));
        public void Thunder(float volume) => Play(thunder, volume, UnityEngine.Random.Range(0.8f, 1.1f));
        /// <summary>One step of the score counting up, from 0 to 1.</summary>
        public void Tick(float along) => Play(tick, 0.35f, Mathf.Lerp(0.8f, 1.6f, along));
        public void Bonk() => Play(bonk, 0.55f, UnityEngine.Random.Range(0.9f, 1.15f));
        public void Skid() => Play(skid, 0.6f, UnityEngine.Random.Range(0.85f, 1.1f));
        public void Stamp() => Play(stamp, 1f);
        public void Swish() => Play(swish, 0.5f);
        public void Click() => Play(click, 0.6f);
        public void Fanfare() => Play(fanfare, 0.65f);
        public void Saved() => Play(fanfare, 0.5f, 1.25f);
    }
}
