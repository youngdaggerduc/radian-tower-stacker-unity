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
            c.folder = Leaderboard.Folder = args[i + 1];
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
            // Somebody may be using the PC meanwhile: a stray key or click must not play the game for us.
            foreach (var device in UnityEngine.InputSystem.InputSystem.devices) UnityEngine.InputSystem.InputSystem.DisableDevice(device);
            QualitySettings.vSyncCount = 0;   // measure what the hardware can do
            Directory.CreateDirectory(folder);
            // "-size 540x960" checks another shape of screen; "-flow" checks only the screens around a run.
            var args = Environment.GetCommandLineArgs();
            int size = Array.IndexOf(args, "-size");
            var wh = (size >= 0 ? args[size + 1] : "1600x900").Split('x');
            Screen.SetResolution(int.Parse(wh[0]), int.Parse(wh[1]), FullScreenMode.Windowed);
            yield return new WaitForSeconds(4);
            // "-smoothness window|full|fast|empty": one plain run at normal speed with no pictures, to look for stutter.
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
                Booth.Quit(errors == 0 ? 0 : 1);
                yield break;
            }
            yield return Shot("title");
            // "-levels" climbs all the way to space, with a look at the sea and the bird on the way.
            if (Array.IndexOf(args, "-levels") >= 0)
            {
                yield return Levels();
                Debug.Log($"AUTOCHECK levels done, errors={errors}");
                Booth.Quit(errors == 0 ? 0 : 1);
                yield break;
            }
            // "-life" looks at the crew, the sky and the camera moves.
            if (Array.IndexOf(args, "-life") >= 0)
            {
                yield return Life();
                yield return Play(GameMode.Standard, 2.5f, 1.6f, new[] { 1, 5, 9, 14, 20 }, 45);
                Debug.Log($"AUTOCHECK life done, errors={errors}");
                Booth.Quit(errors == 0 ? 0 : 1);
                yield break;
            }
            if (Array.IndexOf(args, "-flow") >= 0)
            {
                yield return Flow();
                bool quit = false;
                foreach (var b in FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    quit |= b.GetComponentInChildren<UnityEngine.UI.Text>(true).text.StartsWith("Quit");
                if (quit == Booth.On) Debug.LogError("AUTOCHECK quit buttons belong in the ordinary game and not in booth mode");
                Debug.Log($"AUTOCHECK flow done, errors={errors}");
                // Leave the way a player does; still being here afterwards is a failure.
                if (errors == 0 && !Booth.On) { yield return new WaitForSecondsRealtime(0.6f); Press("Quit"); yield return new WaitForSecondsRealtime(3); Debug.LogError("AUTOCHECK Quit did nothing"); }
                Booth.Quit(errors == 0 ? 0 : 1);
                yield break;
            }
            yield return CloseUps();
            yield return Play(GameMode.Standard, 2.5f, 2f, new[] { 1, 4, 9, 14, 24, 36 });
            yield return Play(GameMode.Condemned, 1.5f, 1f, new[] { 1, 5, 12 });
            // Once more the way people play it: normal speed, in step with the screen.
            QualitySettings.vSyncCount = 1;
            Debug.Log($"AUTOCHECK next run is in step with a {Screen.currentResolution.refreshRateRatio.value:0} Hz screen");
            yield return Play(GameMode.Wide, 2.5f, 1f, new int[0], 40);
            Debug.Log($"AUTOCHECK done, errors={errors}, avgFps={Time.frameCount / Time.realtimeSinceStartup:0}");
            Booth.Quit(errors == 0 ? 0 : 1);
        }

        IEnumerator Levels()
        {
            var rig = Camera.main.GetComponent<CameraRig>();
            var sky = FindFirstObjectByType<SkyLife>();
            var ui = GameObject.Find("Canvas");
            ui.SetActive(false);
            foreach (var (name, from, to) in new[] { ("sea", new Vector3(0, 9, -30), new Vector3(0, 4.2f, 0)), ("sea-rig", new Vector3(-20, 10, 20), new Vector3(-42, 11, 88)), ("sea-ships", new Vector3(4, 7, 22), new Vector3(8, 1, 60)) })
            {
                rig.Override = (from, to); rig.Cut();
                yield return new WaitForSeconds(1);
                yield return Shot(name);
            }
            rig.Override = null;
            ui.SetActive(true);
            // Each floor once, however many runs it takes to get there.
            var want = new Queue<int>(new[] { 2, 4, 6, 8, 12, 14, 17, 19, 22, 24, 26, 30 });
            for (int run = 0; run < 6 && want.Count > 0; run++)
            {
                game.StartRun(GameMode.Standard);
                game.AutoPilot = new BotPlayer(0.6f, 40 + run);
                game.BaseSpeed = 1.6f;
                bool slid = false;
                while (!game.Sim.GameOver && want.Count > 0)
                {
                    if (game.Sim.Sliding && !slid) { slid = true; yield return Shot("sliding"); }
                    if (game.Sim.Floors < want.Peek()) { yield return null; continue; }
                    int floor = want.Dequeue();
                    if (floor == 4)
                    {
                        bool hit = false;
                        var was = sky.Bonked;
                        sky.Bonked = (at, way) => { hit = true; was(at, way); };
                        sky.SendBird();
                        for (float t = 0; t < 6 && !hit && !game.Sim.GameOver; t += Time.deltaTime) yield return null;
                        sky.Bonked = was;
                        if (!hit) Debug.LogError("AUTOCHECK the bird never reached the tower");
                        for (int i = 0; i < 4; i++) { yield return Shot("bird"); yield return new WaitForSeconds(0.12f); }
                        continue;
                    }
                    bool arriving = game.Sim.StartOf(game.Sim.Level) == floor;
                    yield return new WaitForSeconds(arriving ? 0.9f : 0.35f);
                    yield return Shot($"floor{floor}-{game.Sim.Level}");
                }
                if (want.Count == 0) { while (!game.Sim.GameOver) { game.Sim.Drop(); yield return null; } }
                for (int i = 0; i < 2 && want.Count == 0; i++) { yield return new WaitForSeconds(0.7f); yield return Shot("collapse-in-space"); }
            }
            game.BaseSpeed = 1;
            if (want.Count > 0) Debug.LogError("AUTOCHECK the bot never got to floor " + want.Peek());
            Debug.Log("AUTOCHECK reached " + game.Sim.Level);
        }

        IEnumerator Life()
        {
            var rig = Camera.main.GetComponent<CameraRig>();
            var crew = FindFirstObjectByType<Crew>();
            var sky = FindFirstObjectByType<SkyLife>();
            sky.Summon();
            for (int i = 0; i < 3; i++) { yield return new WaitForSeconds(2.2f); yield return Shot("title-sky"); }
            Press("PLAY");
            for (int i = 0; i < 7; i++) { yield return new WaitForSecondsRealtime(0.13f); yield return Shot("swoop"); }
            yield return new WaitForSeconds(0.6f);
            var ui = GameObject.Find("Canvas");
            ui.SetActive(false);
            foreach (string mood in new[] { "watch", "cheer", "panic" })
            {
                if (mood == "cheer") crew.Cheer(3);
                if (mood == "panic") GameManager.PreviewDanger = 1;
                rig.Override = (new Vector3(-9.6f, 3, -7), new Vector3(-10.2f, 2.7f, 3));
                yield return new WaitForSeconds(0.5f); yield return Shot("crew-platform-" + mood);
                rig.Override = (new Vector3(4.5f, 2.4f, -11), new Vector3(8.6f, 1, -2));
                yield return new WaitForSeconds(0.45f); yield return Shot("crew-yard-" + mood);
            }
            GameManager.PreviewDanger = null;
            rig.Override = (new Vector3(4, 3.2f, -4), new Vector3(11, 3.4f, 6));
            yield return new WaitForSeconds(0.6f); yield return Shot("drone");
            rig.Override = null;
            ui.SetActive(true);
        }

        static void Press(string label)
        {
            foreach (var b in FindObjectsByType<UnityEngine.UI.Button>(FindObjectsSortMode.None))
                if (b.GetComponentInChildren<UnityEngine.UI.Text>().text.Contains(label)) { b.onClick.Invoke(); return; }
            Debug.LogError("AUTOCHECK no button " + label);
        }

        IEnumerator Expect(string what, float seconds, Func<bool> met)
        {
            float start = Time.realtimeSinceStartup;
            while (!met() && Time.realtimeSinceStartup - start < seconds) yield return null;
            if (met()) Debug.Log($"AUTOCHECK ok: {what} ({Time.realtimeSinceStartup - start:0.0}s)");
            else Debug.LogError("AUTOCHECK failed: " + what);
        }

        /// <summary>One visitor after another: saving, moving on, and walking away from every screen.</summary>
        IEnumerator Flow()
        {
            var ui = FindFirstObjectByType<GameUi>();
            foreach (int score in new[] { 90000, 60000, 200, 150, 100, 50 }) Leaderboard.Add("BOT", score, score / 1000, GameRules.Modes[1]);
            foreach (string screen in new[] { "How to play", "Leaderboard" }) { Press(screen); yield return new WaitForSecondsRealtime(0.6f); yield return Shot(screen); ui.CloseOverlays(); }
            yield return Play(GameMode.Standard, 2.5f, 2f, new[] { 1, 9, 14 }, 60);
            yield return Expect("results are shown", 8, () => game.Phase == Phase.Over);
            foreach (char c in "RAD") ui.TypeInitial(c);
            yield return Shot("initials");
            yield return Expect("third letter saves the score", 3, () => ui.Saved);
            yield return Shot("saved");
            int board = 0;
            foreach (var e in Leaderboard.Top(99)) { board++; if (e.name == "RAD" && e.score != game.Sim.Score) Debug.LogError("AUTOCHECK wrong score saved"); }
            if (board != 7) Debug.LogError($"AUTOCHECK expected 7 scores, found {board}");
            Press("NEXT PLAYER");
            yield return Expect("next player goes to the title", 1, () => game.Phase == Phase.Title);

            game.AutoPilot = null;   // from here on nobody is playing
            GameManager.IdleReset = 6;
            game.StartRun(GameMode.Chaos);
            yield return new WaitForSecondsRealtime(4.5f);
            yield return Shot("still-there");
            yield return Expect("abandoned run resets", 4, () => game.Phase == Phase.Title);
            yield return new WaitForSecondsRealtime(0.6f);
            Press("PLAY");
            yield return Expect("play starts a run", 1, () => game.Phase == Phase.Playing);
            if (game.Sim.Mode.Mode != GameMode.Standard) Debug.LogError("AUTOCHECK the last visitor's mode was kept");
            game.SetPaused(true);
            yield return new WaitForSecondsRealtime(4.5f);
            yield return Shot("paused");
            yield return Expect("abandoned pause resets", 4, () => game.Phase == Phase.Title);
            yield return new WaitForSecondsRealtime(0.6f);
            game.StartRun(GameMode.Condemned);
            while (!game.Sim.GameOver) { game.Sim.Drop(); yield return null; }
            yield return Expect("results are shown again", 8, () => game.Phase == Phase.Over);
            yield return new WaitForSecondsRealtime(1.7f);
            yield return Shot("results-unsaved");
            yield return Expect("abandoned results reset", 8, () => game.Phase == Phase.Title);
            yield return new WaitForSecondsRealtime(0.6f);
            Press("Leaderboard");
            yield return Expect("abandoned leaderboard closes", 8, () => !ui.OverlayOpen);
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
            foreach (float climb in new[] { 2f, 3f, 4f })
            {
                WorldBuilder.PreviewClimb = climb;
                rig.Override = (new Vector3(0, 13, -30), new Vector3(0, 9, 0));
                rig.Cut();
                yield return new WaitForSeconds(1.5f);
                yield return Shot("sky-" + (Level)(int)climb);
            }
            WorldBuilder.PreviewClimb = null;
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
            foreach (float wait in new[] { 0.5f, 0.7f, 0.7f })
            {
                yield return new WaitForSecondsRealtime(wait);
                yield return Shot(mode + "-collapse");
            }
            var film = Camera.main.GetComponent<CameraRig>();
            float start = Time.realtimeSinceStartup, last = 0;
            while (game.Sim.GameOver && game.Phase == Phase.Playing && Time.realtimeSinceStartup - start < 10)
            {
                if (film.Film != null && Time.realtimeSinceStartup - last > 0.6f) { last = Time.realtimeSinceStartup; yield return Shot(mode + "-replay"); }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot(mode + "-counting");
            yield return new WaitForSecondsRealtime(1.3f);
            yield return Shot(mode + "-results");
        }
    }
}
