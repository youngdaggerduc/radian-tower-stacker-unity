using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// Automated smoke test for a built player: run the exe with "-autocheck FOLDER". A bot plays a run in
    /// Standard and Condemned, screenshots go to FOLDER, and the exit code is non-zero if anything logged an error.
    /// </summary>
    public sealed class AutoCheck : MonoBehaviour
    {
        GameManager game;
        string folder;
        int errors, shot;
        bool pictures = true;

        public static void AttachIfRequested(GameManager game)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-autocheck");
            if (i < 0 || i + 1 >= args.Length) return;
            var c = game.gameObject.AddComponent<AutoCheck>();
            c.game = game;
            c.folder = args[i + 1];
        }

        void OnEnable() => Application.logMessageReceived += OnLog;
        void OnDisable() => Application.logMessageReceived -= OnLog;
        void OnLog(string message, string stack, LogType type) { if (type != LogType.Log && type != LogType.Warning) errors++; }

        IEnumerator Shot(string name)
        {
            if (!pictures) yield break;
            yield return new WaitForEndOfFrame();
            skip = 12;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{shot++:00}-{name}.png"));
            yield return null;
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;   // measure what the hardware can do
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            Directory.CreateDirectory(folder);
            yield return new WaitForSeconds(4);
            // "-smoothness window|full|fast|empty": one plain run at normal speed with no pictures, to look for stutter.
            var args = Environment.GetCommandLineArgs();
            int only = Array.IndexOf(args, "-smoothness");
            if (only >= 0)
            {
                QualitySettings.vSyncCount = 1;
                if (args[only + 1] == "full") Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
                if (args[only + 1] == "fast") { var q = Camera.main.GetComponent<QualityGovernor>(); q.Automatic = false; q.Apply(QualityGovernor.Names.Length - 1); }
                if (args[only + 1] == "empty") Camera.main.cullingMask = 0;
                yield return new WaitForSeconds(1);
                pictures = false;
                Debug.Log($"AUTOCHECK smoothness {args[only + 1]}, {Screen.currentResolution.refreshRateRatio.value:0} Hz");
                yield return Play(GameMode.Wide, 2.5f, 1f, new int[0], 40);
                Application.Quit(errors == 0 ? 0 : 1);
                yield break;
            }
            yield return Shot("title");
            yield return CloseUps();
            yield return Play(GameMode.Standard, 2.5f, 2f, new[] { 1, 4, 9, 14, 24, 36 });
            yield return Play(GameMode.Condemned, 1.5f, 1f, new[] { 1, 5, 12 });
            // Once more the way people play it: normal speed, in step with the screen.
            QualitySettings.vSyncCount = 1;
            Debug.Log($"AUTOCHECK next run is in step with a {Screen.currentResolution.refreshRateRatio.value:0} Hz screen");
            yield return Play(GameMode.Wide, 2.5f, 1f, new int[0], 40);
            Debug.Log($"AUTOCHECK done, errors={errors}, avgFps={Time.frameCount / Time.realtimeSinceStartup:0}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        /// <summary>Fixed viewpoints, so material and lighting changes can be compared like for like.</summary>
        IEnumerator CloseUps()
        {
            var rig = Camera.main.GetComponent<CameraRig>();
            var views = new (string, Vector3, Vector3)[]
            {
                ("close-tower", new Vector3(-6, 3.4f, -9), new Vector3(0, 2.6f, 0)),
                ("close-truck", new Vector3(-9, 2.2f, -3), new Vector3(-15.5f, 1.6f, 8)),
                ("close-yard", new Vector3(5.5f, 1.7f, -7.5f), new Vector3(11, 1.2f, 4)),
                ("close-ground", new Vector3(-3, 1.1f, -14), new Vector3(1, 1.6f, 8)),
            };
            Camera.main.GetComponent<QualityGovernor>().Automatic = false;
            var ui = GameObject.Find("Canvas");
            ui.SetActive(false);
            foreach (var (name, from, to) in views)
            {
                rig.Override = (from, to);
                rig.Cut();
                yield return new WaitForSeconds(0.8f);   // let temporal effects settle
                yield return Shot(name);
            }
            foreach (float height in new[] { 85f, 200f })
            {
                WorldBuilder.PreviewHeight = height;
                rig.Override = (new Vector3(0, 13, -30), new Vector3(0, 9, 0));
                rig.Cut();
                yield return new WaitForSeconds(1.5f);
                yield return Shot($"sky-{height}m");
            }
            WorldBuilder.PreviewHeight = null;
            var weather = FindFirstObjectByType<Weather>();
            rig.Override = (new Vector3(-7, 5.5f, -19), new Vector3(1, 5.5f, 0));
            rig.Cut();
            foreach (var kind in new[] { Sky.Mist, Sky.Rain, Sky.Storm, Sky.Snow })
            {
                Weather.Force = kind;
                yield return new WaitForSeconds(kind == Sky.Snow ? 3.5f : 1.8f);
                if (kind == Sky.Storm) { yield return Shot("weather-Storm-dark"); weather.Strike(8); yield return null; yield return null; }
                yield return Shot("weather-" + kind);
            }
            Weather.Force = Sky.Rain;
            rig.Override = (new Vector3(-3, 1.1f, -14), new Vector3(1, 1.6f, 8));
            rig.Cut();
            yield return new WaitForSeconds(1);
            yield return Shot("weather-puddles");
            Weather.Force = null;
            GameManager.PreviewDanger = 1;
            float top = game.Sim.TowerHeight - 5;
            rig.Override = (new Vector3(-3, top + 1, -15), new Vector3(0, top, 0));
            rig.Cut();
            for (int i = 0; i < 3; i++) { yield return new WaitForSeconds(0.9f); yield return Shot("danger"); }
            GameManager.PreviewDanger = null;
            var quality = rig.GetComponent<QualityGovernor>();
            quality.Apply(QualityGovernor.Names.Length - 1);
            yield return new WaitForSeconds(1);
            yield return Shot("quality-fast");
            quality.Apply(0);
            rig.Override = null;
            ui.SetActive(true);
            yield return new WaitForSeconds(0.3f);
        }

        readonly List<double> gpu = new List<double>(), cpu = new List<double>(), whole = new List<double>(), capture = new List<double>();
        readonly FrameTiming[] timing = new FrameTiming[1];
        readonly FrameTiming[] history = new FrameTiming[8];
        readonly List<(int frame, double ms, string what)> waiting = new List<(int, double, string)>();
        bool measuring, hadActive;
        int sinceSpawn, sinceLand, lastFloors, lastGc;
        /// <summary>The slowest frames and what was going on in them, for finding stutter.</summary>
        readonly List<(double ms, string what)> slow = new List<(double, string)>();
        int skip;

        void Update()
        {
            FrameTimingManager.CaptureFrameTimings();
            var sim = game.Sim;
            sinceSpawn = sim.HasActive && !hadActive ? 0 : sinceSpawn + 1;
            sinceLand = sim.Floors != lastFloors ? 0 : sinceLand + 1;
            hadActive = sim.HasActive; lastFloors = sim.Floors;
            int gc = GC.CollectionCount(0);
            bool collected = gc != lastGc;
            lastGc = gc;
            if (skip > 0) { skip--; return; }   // saving a screenshot is slow and isn't part of the game
            if (!measuring || FrameTimingManager.GetLatestTimings(1, timing) == 0) return;
            if (timing[0].gpuFrameTime > 0) gpu.Add(timing[0].gpuFrameTime);
            cpu.Add(timing[0].cpuMainThreadFrameTime);
            double ms = Time.unscaledDeltaTime * 1000;
            (SkyLighting.Capturing ? capture : whole).Add(ms);
            if (ms > 22) waiting.Add((Time.frameCount, ms, $"{ms:0}ms floor {sim.Floors} spawn+{sinceSpawn} land+{sinceLand}{(collected ? " GC" : "")}{(SkyLighting.Capturing ? " capture" : "")}"));
            // Timings arrive a few frames late, so look a slow frame up once its own have come in.
            for (int k = waiting.Count - 1; k >= 0; k--)
            {
                if (Time.frameCount - waiting[k].frame < 5) continue;
                uint n = FrameTimingManager.GetLatestTimings((uint)history.Length, history);
                FrameTiming worst = default;
                for (int q = 0; q < n; q++) if (history[q].cpuFrameTime > worst.cpuFrameTime) worst = history[q];
                slow.Add((waiting[k].ms, $"{waiting[k].what} [total {worst.cpuFrameTime:0} main {worst.cpuMainThreadFrameTime:0} wait {worst.cpuMainThreadPresentWaitTime:0} render {worst.cpuRenderThreadFrameTime:0} gpu {worst.gpuFrameTime:0}]"));
                waiting.RemoveAt(k);
            }
        }

        static string Stats(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            return $"median {v[v.Count / 2]:0.00} p95 {v[(int)(v.Count * 0.95)]:0.00} p99 {v[(int)(v.Count * 0.99)]:0.00} ms";
        }

        IEnumerator Play(GameMode mode, float error, float speed, int[] floors, float seconds = 65)
        {
            game.AutoPilot = new BotPlayer(error, 11);
            game.StartRun(mode);
            game.BaseSpeed = speed;
            int next = 0;
            gpu.Clear(); cpu.Clear(); whole.Clear(); capture.Clear(); slow.Clear(); waiting.Clear();
            bool impact = false, settled = false, trouble = false;
            measuring = true;
            float limit = Time.realtimeSinceStartup + seconds;
            while (!game.Sim.GameOver && Time.realtimeSinceStartup < limit)
            {
                if (next < floors.Length && game.Sim.Floors >= floors[next] && game.Sim.HasActive && game.Sim.TicksSinceLand > 24) yield return Shot($"{mode}-floor{floors[next++]}");
                if (!impact && game.Sim.Floors >= 6 && sinceLand == 5) { impact = true; yield return Shot(mode + "-impact"); }
                if (!settled && game.Sim.Floors >= 7 && sinceLand == 26) { settled = true; yield return Shot(mode + "-dust"); }
                if (!trouble && game.Danger > 0.55f) { trouble = true; yield return Shot(mode + "-danger"); }
                yield return null;
            }
            measuring = false;
            slow.Sort((a, b) => b.ms.CompareTo(a.ms));
            Debug.Log($"AUTOCHECK {mode}: {slow.Count} frames over 22 ms, worst: " + string.Join(" | ", slow.GetRange(0, Mathf.Min(14, slow.Count)).ConvertAll(s => s.what)));
            game.BaseSpeed = 1;
            Debug.Log($"AUTOCHECK {mode} {Screen.width}x{Screen.height}: GPU {Stats(gpu)} | CPU main {Stats(cpu)} | frame {Stats(whole)} | {capture.Count} capture frames {Stats(capture)}");
            Debug.Log($"AUTOCHECK {mode}: floors={game.Sim.Floors} score={game.Sim.Score} over={game.Sim.GameOver}");
            foreach (float wait in new[] { 0.5f, 0.7f, 0.8f, 0.9f })
            {
                yield return new WaitForSecondsRealtime(wait);
                yield return Shot(mode + "-collapse");
            }
            yield return new WaitForSeconds(2f);
            yield return Shot(mode + "-results");
        }
    }
}
