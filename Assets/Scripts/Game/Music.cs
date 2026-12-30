using System.Threading.Tasks;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// Plays the six layers of MusicScore in step and mixes them to the run: drums from the first drop, more parts
    /// with height and combo, muffled when the tower is about to go, and a dead stop when it falls.
    /// </summary>
    public sealed class Music : MonoBehaviour
    {
        const float Master = 0.5f, StopTime = 0.45f;
        static readonly float[] Loudness = { 0.42f, 0.95f, 0.55f, 0.5f, 0.36f, 0.42f };   // full level of each layer

        readonly AudioSource[] sources = new AudioSource[MusicScore.Layers];
        readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[MusicScore.Layers];
        readonly float[] level = new float[MusicScore.Layers], goal = new float[MusicScore.Layers];
        Task<float[]>[] rendering;
        int ready;
        bool playing;
        float stopping, muffle;

        public void Init()
        {
            rendering = new Task<float[]>[MusicScore.Layers];
            for (int i = 0; i < rendering.Length; i++)
            {
                var layer = (MusicScore.Layer)i;
                rendering[i] = Task.Run(() => MusicScore.Render(layer));
                var go = new GameObject(layer.ToString());
                go.transform.SetParent(transform, false);
                var s = sources[i] = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.loop = true; s.volume = 0; s.priority = 0;
                filters[i] = go.AddComponent<AudioLowPassFilter>();
                filters[i].enabled = false;
            }
        }

        /// <summary>The tape stops: everything winds down to silence in under half a second.</summary>
        public void Cut() { if (playing && stopping <= 0) stopping = StopTime; }

        void Begin()
        {
            // One start time for all, on the audio clock, keeps the layers locked together.
            double at = AudioSettings.dspTime + 0.08;
            foreach (var s in sources) { s.Stop(); s.pitch = 1; s.PlayScheduled(at); }
            for (int i = 0; i < level.Length; i++) level[i] = 0;
            playing = true;
        }

        /// <summary>Quiet and airy, for the title and the results.</summary>
        public void Calm(bool title) => Set(title ? 0.55f : 0.7f, 0, title ? 0 : 0.35f, 0, title ? 0.3f : 0.15f, 0, 0);

        /// <param name="danger">0 calm to 1 about to topple.</param>
        public void Run(int floors, int combo, float danger)
        {
            float height = Mathf.Clamp01(floors / 24f), heat = Mathf.Clamp01(combo / 6f), safe = 1 - 0.7f * danger;
            Set(0.75f, floors > 0 ? 1 : 0.45f, floors > 1 ? 1 : 0, Mathf.Clamp01((floors - 4) / 3f),
                Mathf.Clamp01(Mathf.Max(heat, (floors - 8) / 8f)) * safe, Mathf.Clamp01(Mathf.Max((combo - 3) / 3f, (height - 0.7f) * 3.3f)) * safe, danger);
        }

        void Set(float pad, float drums, float bass, float site, float arp, float lead, float danger)
        {
            goal[0] = pad; goal[1] = drums; goal[2] = bass; goal[3] = site; goal[4] = arp; goal[5] = lead;
            muffle = danger;
            if (!playing && stopping <= 0 && ready == sources.Length) Begin();
        }

        public void Tick(bool paused, float dt)
        {
            // Hand one finished layer a frame to the audio system.
            if (ready < sources.Length)
            {
                var task = rendering[ready];
                if (task.IsFaulted) { Debug.LogException(task.Exception); ready = sources.Length + 1; return; }
                if (!task.IsCompleted) return;
                var clip = AudioClip.Create("Music " + (MusicScore.Layer)ready, MusicScore.Length, 2, MusicScore.Rate, false);
                clip.SetData(task.Result, 0);
                sources[ready].clip = clip;
                rendering[ready++] = null;
                return;
            }
            if (!playing) return;
            if (stopping > 0)
            {
                stopping -= dt;
                float left = Mathf.Clamp01(stopping / StopTime);
                foreach (var s in sources) { s.pitch = Mathf.Max(0.02f, left); s.volume *= 0.2f + 0.8f * left; }
                if (stopping > 0) return;
                foreach (var s in sources) s.Stop();
                playing = false;
                return;
            }
            float cutoff = Mathf.Lerp(20000, 700, Mathf.Sqrt(muffle));
            for (int i = 0; i < sources.Length; i++)
            {
                level[i] = Mathf.MoveTowards(level[i], goal[i], dt * (goal[i] > level[i] ? 1.3f : 2.2f));
                sources[i].volume = level[i] * Loudness[i] * Master * (paused ? 0.25f : 1);
                bool dull = muffle > 0.03f && i != (int)MusicScore.Layer.Drums;
                filters[i].enabled = dull;
                if (dull) filters[i].cutoffFrequency = cutoff;
            }
        }
    }
}
