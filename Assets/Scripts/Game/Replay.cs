using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// Records where every falling thing was, frame by frame, and plays it back at any speed. Physics is frozen while a
    /// replay runs and carries on from the same moment afterwards.
    /// </summary>
    public sealed class Replay
    {
        const int Followed = 5;

        sealed class Track
        {
            public Transform T;
            public Renderer[] Drawn;
            public int Start, End = int.MaxValue;
            public bool Shown = true;
            public readonly List<Vector3> P = new List<Vector3>(160);
            public readonly List<Quaternion> R = new List<Quaternion>(160);
        }

        readonly List<Track> tracks = new List<Track>();
        readonly Dictionary<Transform, Track> byObject = new Dictionary<Transform, Track>();
        readonly List<float> times = new List<float>(160);
        readonly List<(float time, Vector3 at, float strength, Stuff stuff)> hits = new List<(float, Vector3, float, Stuff)>();
        readonly List<Track> bays = new List<Track>();
        float clock;
        int nextHit;

        public bool Recording { get; private set; }
        public bool Playing { get; private set; }
        public float Duration => times.Count > 0 ? times[times.Count - 1] : 0;

        public void Record() { Clear(); Recording = true; }

        /// <param name="bay">A whole bay, which the camera may follow.</param>
        public void Add(GameObject go, bool bay = false)
        {
            if (!Recording || byObject.ContainsKey(go.transform)) return;
            var t = new Track { T = go.transform, Drawn = go.GetComponentsInChildren<Renderer>(), Start = times.Count };
            tracks.Add(t);
            if (bay) bays.Add(t);
            byObject[go.transform] = t;
        }

        /// <summary>The object broke up or was cleared away. It stays, hidden, so the replay can show it again.</summary>
        public bool Retire(GameObject go)
        {
            if (!Recording || !byObject.TryGetValue(go.transform, out var t)) return false;
            t.End = times.Count;
            Show(t, false);
            foreach (var c in go.GetComponents<Collider>()) c.enabled = false;
            foreach (var j in go.GetComponents<Joint>()) Object.Destroy(j);
            if (go.TryGetComponent<Rigidbody>(out var rb)) rb.isKinematic = true;
            return true;
        }

        public void Hit(Vector3 at, float strength, Stuff stuff) { if (Recording) hits.Add((clock, at, strength, stuff)); }

        public void Capture(float dt)
        {
            if (!Recording || dt <= 0) return;
            clock += dt;
            times.Add(clock);
            foreach (var t in tracks)
            {
                if (t.End != int.MaxValue) continue;
                t.T.GetPositionAndRotation(out var p, out var r);
                t.P.Add(p); t.R.Add(r);
            }
        }

        /// <summary>The middle of the highest bays still in one piece at some moment, wherever they had got to.</summary>
        public Vector3 Focus(float time)
        {
            int f = times.BinarySearch(time), n = 0;
            if (f < 0) f = ~f;
            Vector3 sum = Vector3.zero, last = Vector3.zero;
            foreach (var t in bays)
            {
                if (n == Followed) break;
                if (t.P.Count == 0) continue;
                last = t.P[Mathf.Clamp(f - t.Start, 0, t.P.Count - 1)];
                if (f >= t.End) continue;
                sum += last;
                n++;
            }
            return n == 0 ? last : sum / n;
        }

        /// <param name="from">Seconds into the recording.</param>
        public void Play(float from)
        {
            Recording = false;
            Playing = true;
            bays.Sort((a, b) => (b.P.Count > 0 ? b.P[0].y : 0).CompareTo(a.P.Count > 0 ? a.P[0].y : 0));
            for (nextHit = 0; nextHit < hits.Count && hits[nextHit].time < from; nextHit++) { }
            Physics.simulationMode = SimulationMode.Script;
        }

        /// <summary>Shows one moment. Calls back for each impact passed since the last one.</summary>
        public void Seek(float time, System.Action<Vector3, float, Stuff> impact)
        {
            if (times.Count < 2) return;
            int f = times.BinarySearch(time);
            if (f < 0) f = ~f;
            f = Mathf.Clamp(f, 1, times.Count - 1);
            float k = Mathf.InverseLerp(times[f - 1], times[f], time);
            foreach (var t in tracks)
            {
                int i = f - t.Start;
                Show(t, i >= 0 && f < t.End && t.P.Count > 0);
                if (!t.Shown) continue;
                int b = Mathf.Min(i, t.P.Count - 1), a = Mathf.Max(0, b - 1);
                t.T.SetPositionAndRotation(Vector3.Lerp(t.P[a], t.P[b], k), Quaternion.Slerp(t.R[a], t.R[b], k));
            }
            for (; nextHit < hits.Count && hits[nextHit].time <= time; nextHit++) impact(hits[nextHit].at, hits[nextHit].strength, hits[nextHit].stuff);
        }

        public void Stop()
        {
            if (!Playing) return;
            Seek(Duration, (at, strength, stuff) => { });
            Playing = false;
            Physics.simulationMode = SimulationMode.FixedUpdate;
        }

        static void Show(Track t, bool on)
        {
            if (t.Shown == on) return;
            t.Shown = on;
            foreach (var r in t.Drawn) if (r) r.enabled = on;
        }

        public void Clear()
        {
            if (Playing) { Playing = false; Physics.simulationMode = SimulationMode.FixedUpdate; }
            Recording = false;
            tracks.Clear(); bays.Clear(); byObject.Clear(); times.Clear(); hits.Clear();
            clock = 0;
        }
    }
}
