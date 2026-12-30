using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Radian
{
    public enum Phase { Title, Playing, Paused, Over }

    /// <summary>Runs the fixed-rate simulation and passes what happened to the view, sound and UI.</summary>
    public sealed class GameManager : MonoBehaviour
    {
        const float Step = 1f / GameRules.TickRate;
        /// <summary>Seconds without a press before the game goes back to the title for the next visitor.</summary>
        public static float IdleReset = 20f;
        /// <summary>Runs shorter than this go straight to the results: a quick failure deserves a quick retry.</summary>
        const int ReplayFloors = 6;
        const float ReplayTime = 3.1f;
        /// <summary>Presses right after a run are usually meant for a drop, so the results screen ignores them.</summary>
        const float ResultsLock = 1f;

        public Phase Phase { get; private set; }
        public TowerSim Sim { get; private set; }
        /// <summary>Lets a bot play real runs; used by the automated check.</summary>
        public BotPlayer AutoPilot;

        Camera cam;
        CameraRig rig;
        WorldBuilder world;
        TowerView view;
        Effects fx;
        Weather weather;
        Sfx sfx;
        Music music;
        Crew crew;
        SkyLife sky;
        GameUi ui;
        BotPlayer attractBot;
        GameMode mode = GameMode.Standard;
        Vector3 earthGravity;
        float accumulator, collapseTimer, idle, windTimer, resultsAge, sinceFall, filmAge = -1, fallSide = 1;
        int bestBefore;
        Vector3 lastPos;
        float filmFrom;
        Vector3 filmFocus;
        float lastTilt, slowMotion, freeze, danger, creakIn, boltIn;
        /// <summary>Normal game speed; the automated check raises it to finish sooner.</summary>
        public float BaseSpeed = 1;
        /// <summary>0 calm to 1 about to topple.</summary>
        public float Danger => danger;
        /// <summary>Holds the danger effects at one level; used by the automated check.</summary>
        public static float? PreviewDanger;

        void Awake()
        {
            QualitySettings.vSyncCount = 1;
            Booth.FillScreen();
            cam = Camera.main;
            rig = cam.gameObject.AddComponent<CameraRig>();
            var quality = cam.gameObject.AddComponent<QualityGovernor>();
            foreach (PieceType t in System.Enum.GetValues(typeof(PieceType))) ModelLibrary.Preload(new[] { "Bays/" + t });
            foreach (PowerupType t in System.Enum.GetValues(typeof(PowerupType))) ModelLibrary.Preload(new[] { "Props/Pickup_" + t });
            ModelLibrary.Preload(CollapseDirector.DebrisModels);
            ModelLibrary.Preload(Crew.Models);
            ModelLibrary.Preload(SkyLife.Models);
            ModelLibrary.Preload(Seascape.Models);
            ModelLibrary.Preload(new[] { "Levels/IceFringe" });
            earthGravity = Physics.gravity;
            world = Child<WorldBuilder>("World"); world.Build();
            view = Child<TowerView>("Tower"); view.Init(); view.Rubble.Impact = OnRubble;
            fx = Child<Effects>("Effects"); fx.Init();
            sfx = Child<Sfx>("Sound"); sfx.Init();
            music = Child<Music>("Music"); music.Init();
            crew = Child<Crew>("Crew"); crew.Init();
            sky = Child<SkyLife>("Sky life"); sky.Init();
            sky.Aim = side => view.SideSpot(side);
            sky.Bonked = (at, way) =>
            {
                fx.Feathers(at, way);
                view.Rattle();
                if (Phase != Phase.Playing) return;
                sfx.Bonk();
                ui.Popup("BONK!", at + new Vector3(way * 1.5f, 1.6f, 0), Color.white, 40, cam);
            };
            weather = Child<Weather>("Weather"); weather.Init(fx);
            weather.Struck = delay => { if (Phase != Phase.Title) StartCoroutine(Thunder(delay)); };
            ui = Child<GameUi>("UI");
            ui.ModeChanged += m => mode = m;
            ui.Init(view.PreviewTexture, mode);
            ui.PlayPressed += () => Change(StartRun);
            ui.RestartPressed += () => Change(StartRun);
            ui.ResumePressed += () => SetPaused(false);
            ui.PausePressed += () => SetPaused(true);
            ui.NextPlayerPressed += () => Change(NextPlayer);
            ui.ClickSound += sfx.Click;
            ui.Counted += sfx.Tick;
            ui.Stamped += () => { sfx.Stamp(); rig.Shake(0.8f); };
            ui.MutePressed += ToggleMute;
            ui.QuitPressed += () => Booth.Quit(0);
            ui.InitialsEntered += name => ui.ScoreSaved(Leaderboard.Add(name, Sim.Score, Sim.Floors, Sim.Mode));
            ui.SetMuted(sfx.Muted);
            quality.Chosen += name => ui.Banner("GRAPHICS", name, Brand.Cyan);
            ShowTitle();
            AutoCheck.AttachIfRequested(this);
        }

        T Child<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            return go.AddComponent<T>();
        }

        System.Collections.IEnumerator Thunder(float delay)
        {
            yield return new WaitForSeconds(delay);
            sfx.Thunder(Mathf.Lerp(0.9f, 0.35f, delay));
            rig.Shake(0.25f);
        }

        /// <summary>Goes to another scene behind a sweep of hazard stripes.</summary>
        void Change(System.Action to) { if (ui.Changing) return; sfx.Swish(); ui.ChangeScene(to); }

        void ToggleMute() { sfx.Muted = !sfx.Muted; ui.SetMuted(sfx.Muted); }

        // ---- Flow -------------------------------------------------------------------------------------

        void NewSim(GameMode m)
        {
            Sim = new TowerSim(m, System.Environment.TickCount ^ Random.Range(0, int.MaxValue));
            fx.Clear();
            ui.ResetRun();
            EndFilm();
            view.Bind(Sim);
            crew.Begin(Sim.TowerHeight);
            sky.Begin(Sim.TowerHeight);
            weather.Begin();
            accumulator = collapseTimer = slowMotion = freeze = danger = sinceFall = 0;
            rig.Snap(Sim.TowerHeight);
            HandleEvents();
            lastPos = new Vector3(Sim.ActiveX, Sim.ActiveY, 0);
        }

        /// <summary>Back to the title with nothing left over from the last visitor.</summary>
        public void NextPlayer()
        {
            ui.FinishInitials();
            ResetChoices();
            ShowTitle();
        }

        void ResetChoices()
        {
            ui.SelectMode(GameMode.Standard);
            if (Booth.On && sfx.Muted) ToggleMute();
        }

        void ShowTitle()
        {
            attractBot = new BotPlayer(3.5f, Random.Range(0, 99999));
            Phase = Phase.Title;
            NewSim(GameMode.Standard);
            ui.Show(Phase);
        }

        public void StartRun() => StartRun(mode);
        public void StartRun(GameMode m)
        {
            ui.FinishInitials();
            idle = 0;
            mode = m;
            bestBefore = Leaderboard.Best;
            Phase = Phase.Playing;
            NewSim(m);
            rig.SwoopToSite();
            ui.Show(Phase);
        }

        public void SetPaused(bool paused)
        {
            if (Phase != Phase.Playing && Phase != Phase.Paused || Sim.GameOver) return;
            Phase = paused ? Phase.Paused : Phase.Playing;
            ui.Show(Phase);
        }

        void OnApplicationFocus(bool focused) { if (!focused && Phase == Phase.Playing && AutoPilot == null) SetPaused(true); }

        // ---- Loop -------------------------------------------------------------------------------------

        void Update()
        {
            Booth.Tick();
            ReadInput();
            TickIdle();
            // Slow motion as the tower lets go, easing back to full speed, and a split-second freeze on a perfect drop.
            if (Phase != Phase.Paused)
            {
                slowMotion = Mathf.Max(0, slowMotion - Time.unscaledDeltaTime);
                freeze = Mathf.Max(0, freeze - Time.unscaledDeltaTime);
            }
            Time.timeScale = Phase == Phase.Paused ? 0 : freeze > 0 ? 0.03f : BaseSpeed * Mathf.Lerp(1, 0.22f, Mathf.Clamp01(slowMotion * 1.6f));
            float dt = Mathf.Min(Time.deltaTime, 0.05f * Mathf.Max(1, Time.timeScale));
            if (Phase == Phase.Paused) { sfx.Ambience(0, 0); sfx.Rotor(0, 0); music.Tick(true, Time.unscaledDeltaTime); rig.Tick(Sim.TowerHeight, false, 0, 0, 0, 0, 0); return; }

            Sim.SwingLimit = Phase == Phase.Title ? 12 : rig.HalfWidth;
            accumulator += dt;
            while (accumulator >= Step)
            {
                accumulator -= Step;
                lastPos = new Vector3(Sim.ActiveX, Sim.ActiveY, 0);
                lastTilt = Sim.ActiveTilt;
                if (Phase == Phase.Title) attractBot.Think(Sim); else AutoPilot?.Think(Sim);
                Sim.Step();
                HandleEvents();
            }

            float a = accumulator / Step;
            var now = new Vector3(Sim.ActiveX, Sim.ActiveY, 0);
            if ((now - lastPos).sqrMagnitude > 16) lastPos = now;   // new piece: don't sweep across the screen
            float gust = Sim.WindOffset / 3.4f;
            view.Wind = gust + 0.08f * Mathf.Sin(Time.time * 0.7f) * (1 - world.Space) + weather.Overcast * 0.12f;
            view.Danger = danger;
            view.Render(Vector3.Lerp(lastPos, now, a), Mathf.Lerp(lastTilt, Sim.ActiveTilt, a), dt);
            rig.Tick(Sim.TowerHeight, Sim.GameOver, view.Rubble.FocusY(Sim.TowerHeight - 10), Phase == Phase.Title && cam.aspect > 1 ? -9.5f : 0, danger, Phase == Phase.Title || Phase == Phase.Over ? 1 : 0, dt);
            view.Rubble.Replay.Capture(dt);
            Trouble(dt);
            Company(dt);
            // Rubble and sparks fall as slowly as the load does.
            Physics.gravity = earthGravity * Mathf.Lerp(1, GameRules.LevelOf(Level.Space).Gravity, world.Space);
            weather.Tick(Sim.Level, cam.transform.position.y - 4.8f, Sim.WindOffset, new Vector3(Sim.TargetX, Sim.TowerHeight, 0), Sim.Pieces[Sim.Pieces.Count - 1].Width, dt);
            sfx.Ambience(Phase == Phase.Title ? 0 : weather.Rain, Phase == Phase.Title ? 0 : Mathf.Clamp01(Mathf.Abs(gust) * 0.8f + weather.Overcast * 0.25f + Sim.TowerHeight / 500) * (1 - world.Space));
            world.Tick(Sim.TowerHeight, Sim.Climb, weather, Time.time, dt);
            fx.Tick(dt);
            if (Sim.WindActive && (windTimer -= dt) <= 0) { windTimer = 0.03f; fx.WindStreak(Sim.ActiveY + 1, Sim.WindDirection); }

            if (Phase == Phase.Playing && filmAge < 0) ui.Tick(Sim, bestBefore, cam, danger, dt); else ui.TickOverlays(dt);

            if (Sim.GameOver && Phase != Phase.Over) Ending(dt);
        }

        /// <summary>The fall, a slow-motion look at it from close by, then the results.</summary>
        void Ending(float dt)
        {
            sinceFall += Time.unscaledDeltaTime;
            collapseTimer += dt;
            if (Phase == Phase.Title) { if (collapseTimer > 2.7f) ShowTitle(); return; }
            var replay = view.Rubble.Replay;
            if (filmAge < 0)
            {
                // Tall towers take longer to get going.
                if (collapseTimer < Mathf.Clamp(1.8f + Sim.Floors * 0.025f, 2, 2.7f)) return;
                if (!replay.Recording || replay.Duration < 1) { ShowResults(); return; }
                filmAge = 0;
                filmFrom = Mathf.Max(0, replay.Duration - 2);
                filmFocus = replay.Focus(filmFrom);
                fx.Clear();
                replay.Play(filmFrom);
                sfx.Speed = 0.55f;
                sfx.Swish();
                ui.ShowFilm(true);
            }
            else filmAge += Time.unscaledDeltaTime;
            float along = filmAge / ReplayTime;
            if (along >= 1) { ShowResults(); return; }
            // Quick in, slowest while it breaks up, quick out.
            float at = Mathf.Lerp(filmFrom, replay.Duration, along + 0.09f * Mathf.Sin(along * Mathf.PI * 2));
            replay.Seek(at, OnRubble);
            filmFocus = Vector3.Lerp(filmFocus, replay.Focus(at), 1 - Mathf.Exp(-5 * Time.unscaledDeltaTime));
            float far = Mathf.Sqrt(rig.AspectScale);
            var target = new Vector3(filmFocus.x, Mathf.Max(3, filmFocus.y), 0);
            rig.Shoot(new Vector3(target.x - fallSide * Mathf.Lerp(11, 3, along) * far, Mathf.Max(1.6f, target.y - Mathf.Lerp(8, 3, along)), -Mathf.Lerp(26, 20, along) * far), target, filmAge == 0);
            ui.TickFilm();
        }

        void EndFilm()
        {
            view.Rubble.Replay.Stop();
            rig.Film = null;
            sfx.Speed = 1;
            filmAge = -1;
        }

        void ShowResults()
        {
            bool filmed = filmAge >= 0;
            EndFilm();
            if (filmed) rig.Glide(1.1f);
            Phase = Phase.Over;
            idle = resultsAge = 0;
            ui.ShowGameOver(Sim, bestBefore);
        }

        /// <summary>Music, crew and everything in the sky.</summary>
        void Company(float dt)
        {
            if (Phase == Phase.Playing) { if (!Sim.GameOver) music.Run(Sim.Floors, Sim.Combo, danger); }
            else music.Calm(Phase == Phase.Title);
            music.Tick(false, Time.unscaledDeltaTime);
            crew.Tick(Sim.TowerHeight, Sim.TargetX, danger, Sim.GameOver, dt);
            sky.Tick(Sim.Level, Sim.TowerHeight, cam.transform.position.y - 4.8f, Sim.TargetX, rig.HalfWidth, Sim.GameOver, dt);
            sfx.Rotor(Phase == Phase.Title ? sky.HeliNear * 0.35f : sky.HeliNear, sky.HeliSide);
        }

        /// <summary>Whatever screen a visitor walks away from, the next one finds the title.</summary>
        void TickIdle()
        {
            idle += Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            resultsAge += Time.unscaledDeltaTime;
            if (AutoPilot != null && Phase == Phase.Playing || Sim.GameOver && Phase != Phase.Over) idle = 0;
            float left = (Phase == Phase.Over && ui.Saved ? IdleReset * 0.6f : IdleReset) - idle;
            if (Phase == Phase.Over) { ui.TickGameOver(left, resultsAge > ResultsLock, resultsAge); ui.StillThere(0); }
            else ui.StillThere(Phase != Phase.Title && left < IdleReset * 0.4f ? Mathf.CeilToInt(left) : 0);
            if (left > 0) return;
            idle = 0;
            if (Phase == Phase.Title) { ui.CloseOverlays(); ResetChoices(); } else Change(NextPlayer);
        }

        /// <summary>The tower complains before it falls: steel creaks, bolts pop, grit falls, lamps falter.</summary>
        void Trouble(float dt)
        {
            float goal = PreviewDanger ?? (Sim.GameOver ? 0 : Mathf.InverseLerp(0.55f, 0.95f, Mathf.Abs(Sim.Balance)));
            danger = Mathf.MoveTowards(danger, goal, dt * (goal > danger ? 2.5f : 1.2f));
            if (danger < 0.05f) { creakIn = Mathf.Min(creakIn, 0.1f); return; }
            bool live = Phase == Phase.Playing;
            if ((creakIn -= dt) <= 0) { creakIn = Mathf.Lerp(1.5f, 0.55f, danger) * Random.Range(0.8f, 1.2f); if (live) sfx.Creak(danger); fx.Trickle(view.WeakSpot()); }
            if (danger > 0.35f && (boltIn -= dt) <= 0) { boltIn = Mathf.Lerp(0.9f, 0.22f, danger) * Random.Range(0.6f, 1.4f); if (live) sfx.Ping(); fx.PopBolt(view.WeakSpot()); }
        }

        void ReadInput()
        {
            var kb = Keyboard.current;
            var pointer = Pointer.current;
            var pad = Gamepad.current;
            bool click = pointer != null && pointer.press.wasPressedThisFrame;
            bool padA = pad != null && pad.buttonSouth.wasPressedThisFrame;
            bool key = kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame);
            var stick = pad == null ? Vector2Int.zero : Step2(pad.dpad) + Step2(pad.leftStick);
            if (click || padA || stick != Vector2Int.zero || (kb != null && kb.anyKey.wasPressedThisFrame)) idle = 0;

            if (!Booth.On && kb != null && kb.f11Key.wasPressedThisFrame) ToggleFullscreen();
            if (ui.Changing) return;
            if (Phase == Phase.Over && !ui.OverlayOpen) { ReadResults(kb, key || padA, stick); return; }
            if (kb != null && kb.mKey.wasPressedThisFrame) ToggleMute();
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.startButton.wasPressedThisFrame))
            {
                if (ui.OverlayOpen) ui.CloseOverlays();
                else if (Phase == Phase.Playing) SetPaused(true);
                else if (Phase == Phase.Paused) SetPaused(false);
                return;
            }
            if (ui.OverlayOpen) return;

            switch (Phase)
            {
                case Phase.Playing:
                    if (Sim.GameOver) { if (filmAge > 0.35f && (key || padA || click)) ShowResults(); break; }
                    if (key || padA || (click && !OverUi(pointer.position.ReadValue()))) Sim.Drop();
                    break;
                case Phase.Title: if (key || padA) { sfx.Click(); Change(StartRun); } break;
            }
        }

        /// <summary>Initials from a keyboard or gamepad, then one press for the next player.</summary>
        void ReadResults(Keyboard kb, bool accept, Vector2Int stick)
        {
            if (resultsAge < ResultsLock) return;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { Change(NextPlayer); return; }
            if (!ui.EnteringInitials) { if (accept) { sfx.Click(); Change(NextPlayer); } return; }
            if (kb != null)
            {
                for (var k = Key.A; k <= Key.Z; k++)
                    if (kb[k].wasPressedThisFrame && kb[k].displayName is { Length: 1 } name) ui.TypeInitial(char.ToUpperInvariant(name[0]));
                if (kb.backspaceKey.wasPressedThisFrame) ui.TypeInitial(GameUi.Erase);
                stick += new Vector2Int(Pressed(kb.rightArrowKey) - Pressed(kb.leftArrowKey), Pressed(kb.upArrowKey) - Pressed(kb.downArrowKey));
            }
            if (stick != Vector2Int.zero) ui.MoveLetter(stick);
            if (accept) ui.AcceptLetter();
        }

        static int Pressed(ButtonControl b) => b.wasPressedThisFrame ? 1 : 0;
        static Vector2Int Step2(DpadControl d) => new Vector2Int(Pressed(d.right) - Pressed(d.left), Pressed(d.up) - Pressed(d.down));
        static Vector2Int Step2(StickControl d) => new Vector2Int(Pressed(d.right) - Pressed(d.left), Pressed(d.up) - Pressed(d.down));

        readonly System.Collections.Generic.List<RaycastResult> under = new System.Collections.Generic.List<RaycastResult>();
        /// <summary>Asks at the moment of the press: the event system only learns where a finger is a frame later.</summary>
        bool OverUi(Vector2 at)
        {
            if (!EventSystem.current) return false;
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, under);
            return under.Count > 0;
        }

        static void ToggleFullscreen()
        {
            if (Screen.fullScreen) Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            else Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
        }

        // ---- Events -----------------------------------------------------------------------------------

        void HandleEvents()
        {
            // The title demo shows the action without sound or popups.
            bool live = Phase == Phase.Playing;
            for (int i = 0; i < Sim.Events.Count; i++)
            {
                var e = Sim.Events[i];
                var at = new Vector3(e.X, e.Y, 0);
                switch (e.Type)
                {
                    case SimEventType.PieceSpawned: view.OnSpawn(); break;
                    case SimEventType.Dropped: if (live) sfx.Release(); break;
                    case SimEventType.Slid:
                        fx.Skid(at, Sim.ActiveWidth, e.Value);
                        if (live) sfx.Skid();
                        break;
                    case SimEventType.LevelUp:
                        if ((Level)e.Value == Level.Ice) view.Freeze();
                        if (live) OnAnnouncement(e, at);
                        break;
                    case SimEventType.Landed: OnLanded(e, at, live); break;
                    case SimEventType.Missed:
                        view.OnMissed(e.Value);
                        if (live) ui.Popup("MISSED!", at + Vector3.up * 3, Brand.Danger, 70, cam);
                        break;
                    case SimEventType.GameOver:
                        // Only the title's own tower and very short runs go unrecorded.
                        view.Collapse(e.Value, live && Sim.Floors >= ReplayFloors);
                        fallSide = e.Value < 0 ? -1 : 1;
                        sky.Startle();
                        if (live) music.Cut();
                        fx.Impact(new Vector3(Sim.TargetX, Sim.TowerHeight - 3, 0), 6, 1.4f, Stuff.Metal | Stuff.Wood);
                        rig.Shake(live ? 1.8f : 0.6f);
                        freeze = 0;
                        slowMotion = live ? 0.6f : 0.9f;
                        if (live) sfx.Collapse();
                        break;
                    case SimEventType.PowerupCollected:
                        var type = (PowerupType)e.Value;
                        fx.Sparks(at, 26, 9, TowerView.PickupColor(type), Color.white);
                        fx.Ring(at, TowerView.PickupColor(type), 7);
                        if (!live) break;
                        sfx.Pickup();
                        ui.Popup(type == PowerupType.Wide ? "WIDE PIECE!" : type == PowerupType.SlowMo ? "SLOW-MO!" : type == PowerupType.Auto ? "AUTO-CENTRE!" : $"+{Mathf.RoundToInt(250 * Sim.Mode.ScoreMultiplier)}",
                            at + Vector3.up * 2, TowerView.PickupColor(type), 56, cam);
                        break;
                    case SimEventType.ProjectileHit:
                        fx.Sparks(at, 34, 11, Brand.Orange, Brand.Hazard, Color.white);
                        fx.Impact(at, 1.5f, 0.7f, PieceFactory.StuffOf(Sim.ActiveSpec.Type));
                        fx.Ring(at, Brand.Hazard, 9);
                        rig.Shake(0.9f);
                        view.KickLoad(at.x < Sim.ActiveX ? 1 : -1);
                        if (live) sfx.Hit();
                        break;
                    default: if (live) OnAnnouncement(e, at); break;
                }
            }
            Sim.Events.Clear();
        }

        void OnRubble(Vector3 at, float strength, Stuff stuff)
        {
            fx.Impact(at, 2.6f, 0.35f + strength * 1.3f, stuff);
            bool audible = Phase == Phase.Playing || Phase == Phase.Over;
            rig.Shake(strength * (audible ? 1.1f : 0.3f));
            if (audible) sfx.Crash(strength, stuff);
        }

        void OnLanded(SimEvent e, Vector3 at, bool live)
        {
            view.OnLanded();
            StackedPiece piece = Sim.Pieces[Sim.Pieces.Count - 1], under = Sim.Pieces[Sim.Pieces.Count - 2];
            float weight = piece.Mass, contact = Mathf.Min(piece.Width, under.Width);
            bool perfect = e.Quality == LandQuality.Perfect, sloppy = e.Quality == LandQuality.Sloppy;
            var stuff = PieceFactory.StuffOf(piece.Spec.Type) | PieceFactory.StuffOf(under.Spec.Type);
            // Speed matters as well as weight: Condemned's heavy gravity really does hit harder.
            fx.Impact(at, contact, (weight * 0.62f + (sloppy ? 0.2f : 0)) * Mathf.Lerp(0.85f, 1.35f, Mathf.InverseLerp(0.8f, 1.7f, Sim.ImpactSpeed)), stuff);
            if (perfect)
            {
                int run = Mathf.Min(Sim.Combo, 12);
                foreach (int side in new[] { -1, 1 }) fx.Sparks(at + Vector3.right * (side * contact / 2), 10 + run * 2, 8 + run * 0.4f);
                if (Sim.Combo >= 3) fx.Embers(at, contact, 6 + run * 5);
                fx.Ring(at, Brand.Hazard.Alpha(0.8f), 7 + run * 0.4f);
                view.Pulse(run);
                rig.Punch(0.5f + run * 0.04f);
                if (live) freeze = 0.045f + run * 0.004f;
            }
            if (perfect) crew.Cheer(0.9f + Mathf.Min(1.6f, Sim.Combo * 0.2f)); else if (sloppy) crew.Wince();
            if (sloppy) view.Rubble.Shed(at + new Vector3(Mathf.Sign(at.x - Sim.TargetX) * piece.Width / 2, 0, 0), 4, Vector3.zero, 0.5f);
            rig.Shake((perfect ? 0.12f : sloppy ? 0.45f : 0.2f) + weight * 0.16f + Mathf.Min(0.2f, Sim.Combo * 0.02f));
            if (!live) return;
            sfx.Land(e.Quality, Sim.Combo, weight, stuff);
            if (perfect && Sim.Combo >= 5) ui.Flash(0.25f);
            string word = perfect ? (Sim.Combo >= 8 ? "MASTER BUILDER" : Sim.Combo >= 5 ? "FLAWLESS" : "PERFECT") : sloppy ? "WOBBLY" : "GOOD";
            int size = perfect ? Mathf.Min(78, 54 + Sim.Combo * 3) : 44;
            ui.Popup($"{word}  +{e.Value:N0}", at + Vector3.up * 3.4f, perfect ? Brand.Hazard : sloppy ? Brand.Orange : Color.white, size, cam);
        }

        void OnAnnouncement(SimEvent e, Vector3 at)
        {
            var top = new Vector3(Sim.TargetX, Sim.TowerHeight + 2, 0);
            switch (e.Type)
            {
                case SimEventType.ScaffoldSave:
                    ui.Banner("SCAFFOLD SAVE!", "The crew caught it. That only happens once.", Brand.Green); sfx.Saved(); break;
                case SimEventType.LevelUp:
                    var level = GameRules.LevelOf((Level)e.Value);
                    crew.Cheer(1.5f);
                    ui.LevelBanner(level.Name, level.Notice, GameUi.LevelColor(level.Level)); ui.Flash(0.5f); sfx.Fanfare(); break;
                case SimEventType.Checkpoint:
                    ui.Banner("CHECKPOINT", "Extra-wide platform incoming", Brand.Green); break;
                case SimEventType.Milestone:
                    ui.Banner(e.Value.ToString("N0") + " POINTS", "", Brand.Cyan); sfx.Fanfare(); break;
                case SimEventType.Prize:
                    crew.Cheer(4);
                    ui.Banner("PRIZE TARGET!", "Show your result to the Radian team", Brand.Hazard); ui.Flash(0.6f); sfx.Fanfare(); break;
                case SimEventType.WindWarning: sfx.Wind(); break;
                case SimEventType.ChaosWarning: sfx.Alarm(); break;
                case SimEventType.ChaosFired:
                    rig.Shake(1.6f); ui.Flash(0.3f); sfx.Hit();
                    ui.Popup(GameUi.ChaosName((ChaosEvent)e.Value) + "!", top + Vector3.up * 5, Brand.Danger, 84, cam); break;
                case SimEventType.ProjectileWarning: ui.WarnProjectile(e.Value, e.Y); sfx.Alarm(); break;
                case SimEventType.ProjectileDodged:
                    ui.Popup("DODGED  +" + e.Value, new Vector3(Mathf.Sign(e.X) * rig.HalfWidth * 0.7f, e.Y, 0), Brand.Cyan, 44, cam); break;
                case SimEventType.BiasWarning:
                    ui.Popup(e.Value > 0 ? "« STACK LEFT" : "STACK RIGHT »", top + new Vector3(-e.Value * 7, 1, 0), Brand.Danger, 48, cam); break;
                case SimEventType.Recovered: crew.Cheer(1.5f); ui.Popup("SAVED IT!", top + Vector3.up * 4, Brand.Green, 66, cam); break;
            }
        }
    }
}
