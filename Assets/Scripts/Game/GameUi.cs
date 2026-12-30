using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using static Radian.UiKit;

namespace Radian
{
    /// <summary>HUD, popups and every menu screen. Raises events; holds no game rules.</summary>
    public sealed class GameUi : MonoBehaviour
    {
        public event Action PlayPressed, ResumePressed, RestartPressed, NextPlayerPressed, PausePressed, ClickSound, MutePressed, QuitPressed;
        public event Action<GameMode> ModeChanged;
        public event Action<string> InitialsEntered;

        static readonly Color Dark = new Color(0.055f, 0.075f, 0.11f, 0.86f), Dim = new Color(0.03f, 0.045f, 0.075f, 0.8f), Soft = Brand.Hex(0xaeb9c9);

        Transform root;
        RectTransform hud, title, pause, over, board, help, popups;
        Text score, best, floors, zone, combo, comboTimes, hazard, prizeText, bannerTitle, bannerSub, hint, buffs, muteLabel;
        Text overScore, overHeadline, overStats, overMode, boardRows, boardNames, boardScores, boardFloors, boardModes;
        Image comboBar, comboGlow, prizeFill, prizeBack, heatLeft, heatRight, needle, bannerBack, balanceTrack, flash, warnArrowLeft, warnArrowRight, windChip;
        Text windLabel, modeBlurb, nextSize;
        RectTransform titleHead, titleMenu, titleSide, titleTop, titleBottom, prizeBox, brandMark;
        CanvasScaler scaler;
        InitialsPad pad;
        GameObject savedBoard, stillThere;
        CanvasGroup overGroup;
        Text savedTitle, stillText, nextPlayerLabel;
        Image nextPlayer;
        readonly Text[] savedCols = new Text[3];
        bool? portrait;
        const int Segments = 12;
        const float CountTime = 1.1f, StampAt = 1.25f, StampSize = 0.84f;
        readonly Image[] segments = new Image[Segments];
        RectTransform comboBox, scoreBox, floorsBox, nextBox, balanceBox, overCard, stamp;
        Text stampText, stampSub;
        GameObject film;
        Image filmDot;
        Wipe wipe;
        float comboShown, comboLost, heat;
        int comboWas, floorsWas, finalScore, countStep;
        bool stamped;
        /// <summary>A step of the score counting up (0 to 1), and the stamp coming down.</summary>
        public event Action<float> Counted;
        public event Action Stamped;
        /// <summary>True while the screen is changing; presses should be ignored.</summary>
        public bool Changing => wipe.Busy;
        public void ChangeScene(Action covered) => wipe.Run(covered);
        readonly Dictionary<GameMode, Image> modeCards = new Dictionary<GameMode, Image>();
        float bannerAge = 99, bannerTime = 1.8f, shownScore, scorePop, warnLeft, warnY, flashAmount;
        int warnDir;
        readonly List<(Text text, float age, Vector2 pos)> floats = new List<(Text, float, Vector2)>();
        readonly Queue<(string title, string sub, Color color)> banners = new Queue<(string, string, Color)>();

        public const char Erase = InitialsPad.Erase;
        public bool EnteringInitials => pad.Root.activeSelf;
        /// <summary>True once there is nothing left to enter on the results screen.</summary>
        public bool Saved => !EnteringInitials;
        public bool OverlayOpen => help.gameObject.activeSelf || board.gameObject.activeSelf;

        public void Init(Texture previewTexture, GameMode mode)
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            root = canvasGo.transform;
            if (!FindFirstObjectByType<EventSystem>())
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform, false);

            heatLeft = Edge(Left, false); heatRight = Edge(Right, true);
            flash = Fill("Flash", root).gameObject.AddComponent<Image>();
            flash.raycastTarget = false;
            flash.color = Color.clear;
            BuildHud(previewTexture);
            popups = Fill("Popups", root);
            BuildBanner();
            BuildTitle();
            BuildPause();
            BuildGameOver();
            BuildBoard();
            BuildHelp();
            BuildFilm();
            BuildStillThere();
            wipe = Wipe.Create(root);
            // These change every frame. On canvases of their own, they no longer make the rest redraw.
            foreach (var busy in new Component[] { comboBox, heatLeft, heatRight, balanceBox, popups }) busy.gameObject.AddComponent<Canvas>();
            SelectMode(mode);
            SetMuted(false);
            Arrange();
        }

        void Update() => Arrange();

        /// <summary>Lays the screens out for the shape of the display: side by side when wide, stacked when tall.</summary>
        void Arrange()
        {
            bool tall = UnityEngine.Screen.height > UnityEngine.Screen.width;
            if (portrait == tall) return;
            portrait = tall;
            scaler.referenceResolution = tall ? new Vector2(1080, 1920) : new Vector2(1920, 1080);
            titleSide.gameObject.SetActive(!tall);
            titleTop.gameObject.SetActive(tall);
            titleBottom.gameObject.SetActive(tall);
            Place(titleHead, tall ? Top : Left, tall ? new Vector2(0, -50) : new Vector2(90, 260), tall ? 1.15f : 1);
            Place(titleMenu, tall ? Bottom : Left, tall ? new Vector2(0, 20) : new Vector2(90, -220), tall ? 1.3f : 1);
            // Tall screens have no room beside the prize bar or the balance gauge, so their neighbours move out of the way.
            Place(scoreBox, TopLeft, new Vector2(32, -32)); Place(floorsBox, TopRight, new Vector2(-224, -32)); Place(nextBox, TopRight, new Vector2(-32, -32));
            Place(balanceBox, Bottom, new Vector2(0, 34)); Place(overCard, Center, Vector2.zero);
            Place(prizeBox, Top, new Vector2(0, tall ? -310 : -32));
            Place(hazard.rectTransform, Top, new Vector2(0, tall ? -390 : -108));
            Place(bannerBack.rectTransform, tall ? Top : TopLeft, tall ? new Vector2(0, -450) : new Vector2(32, -320));
            Place(brandMark, BottomRight, new Vector2(-32, tall ? 134 : 30));
            Place(buffs.rectTransform, BottomLeft, new Vector2(40, tall ? 210 : 40));
            Place(hint.rectTransform, Bottom, new Vector2(0, tall ? 262 : 190));
            Place((RectTransform)board.GetChild(0), Center, Vector2.zero, tall ? 0.95f : 1);
            Place((RectTransform)help.GetChild(0), Center, Vector2.zero, tall ? 0.85f : 1);

            heatLeft.rectTransform.sizeDelta = heatRight.rectTransform.sizeDelta = new Vector2(tall ? 170 : 380, 0);
            Vector2 up = new Vector2(0, 420), down = new Vector2(0, -420), left = new Vector2(-1000, 0), below = new Vector2(0, -760);
            SlideIn.Set(titleSide, left, 0);
            SlideIn.Set(titleTop, new Vector2(0, 700), 0); SlideIn.Set(titleBottom, below, 0);
            SlideIn.Set(titleHead, tall ? new Vector2(0, 700) : left, 0.06f); SlideIn.Set(titleMenu, tall ? below : left, 0.12f);
            // The game's own panels arrive with the camera.
            SlideIn.Set(scoreBox, up, 0.45f); SlideIn.Set(prizeBox, up, 0.53f); SlideIn.Set(floorsBox, up, 0.61f); SlideIn.Set(nextBox, up, 0.69f);
            SlideIn.Set(balanceBox, down, 0.6f); SlideIn.Set(brandMark, down, 0.7f);
            SlideIn.Set(overCard, new Vector2(0, -1300), 0);
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, float scale = 1)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.localScale = Vector3.one * scale;
        }

        Image Edge(Vector2 side, bool flip)
        {
            var e = Node("Edge light", root, side, Vector2.zero, new Vector2(420, 0)).gameObject.AddComponent<Image>();
            e.rectTransform.anchorMin = new Vector2(side.x, 0); e.rectTransform.anchorMax = new Vector2(side.x, 1);
            e.sprite = Brand.Side; e.raycastTarget = false; e.color = Color.clear;
            if (flip) { e.rectTransform.pivot = new Vector2(0, 0.5f); e.rectTransform.localScale = new Vector3(-1, 1, 1); }
            return e;
        }

        // ---- HUD --------------------------------------------------------------------------------------

        void BuildHud(Texture previewTexture)
        {
            hud = Fill("HUD", root);
            scoreBox = Panel("Score", hud, TopLeft, new Vector2(32, -32), new Vector2(330, 178), Dark).rectTransform;
            var p = scoreBox.transform;
            Label("SCORE", p, TopLeft, new Vector2(24, -14), new Vector2(200, 30), 24, Soft, TextAnchor.MiddleLeft);
            score = Label("0", p, TopLeft, new Vector2(24, -42), new Vector2(290, 80), 78, Brand.Hazard, TextAnchor.MiddleLeft);
            best = Label("", p, TopLeft, new Vector2(24, -132), new Vector2(290, 30), 24, Soft, TextAnchor.MiddleLeft);
            comboBox = Node("Combo", hud, TopLeft, new Vector2(32, -218), new Vector2(330, 84));
            comboGlow = Picture(Brand.Glow, comboBox, Center, new Vector2(-60, 0), new Vector2(560, 240));
            comboGlow.preserveAspect = false;
            Panel("Back", comboBox, Center, Vector2.zero, new Vector2(330, 84), Dark);
            combo = Label("", comboBox, TopLeft, new Vector2(18, -4), new Vector2(200, 46), 38, Brand.Orange, TextAnchor.MiddleLeft, true);
            comboTimes = Label("", comboBox, TopRight, new Vector2(-16, -4), new Vector2(120, 46), 36, Color.white, TextAnchor.MiddleRight);
            for (int i = 0; i < Segments; i++) segments[i] = Panel("Segment", comboBox, TopLeft, new Vector2(18 + i * 24.6f, -52), new Vector2(21, 14), Color.white, false);
            comboBar = Panel("Combo time", comboBox, TopLeft, new Vector2(18, -72), new Vector2(294, 5), Color.white, false);

            nextBox = Panel("Next", hud, TopRight, new Vector2(-32, -32), new Vector2(178, 244), Dark).rectTransform;
            var n = nextBox.transform;
            Label("NEXT", n, Top, new Vector2(0, -10), new Vector2(160, 30), 24, Soft);
            nextSize = Label("", n, Bottom, new Vector2(0, 10), new Vector2(170, 30), 25, Color.white);
            var raw = Node("Preview", n, Bottom, new Vector2(0, 44), new Vector2(154, 154)).gameObject.AddComponent<RawImage>();
            raw.texture = previewTexture;
            raw.raycastTarget = false;
            floorsBox = Panel("Floors", hud, TopRight, new Vector2(-224, -32), new Vector2(178, 210), Dark).rectTransform;
            var f = floorsBox.transform;
            Label("FLOOR", f, Top, new Vector2(0, -10), new Vector2(160, 30), 24, Soft);
            floors = Label("0", f, Center, new Vector2(0, 2), new Vector2(170, 100), 96, Color.white);
            zone = Label("", f, Bottom, new Vector2(0, 14), new Vector2(170, 28), 20, Brand.Amber);

            prizeBack = Panel("Prize", hud, Top, new Vector2(0, -32), new Vector2(480, 62), Dark);
            prizeBox = prizeBack.rectTransform;
            var z = prizeBox.transform;
            prizeText = Label("", z, Top, new Vector2(0, -7), new Vector2(460, 30), 24, Color.white);
            var track = Panel("Track", z, Bottom, new Vector2(0, 11), new Vector2(440, 10), new Color(1, 1, 1, 0.16f), false).transform;
            prizeFill = Panel("Fill", track, Left, Vector2.zero, new Vector2(440, 10), Brand.Hazard, false);
            hazard = Label("", hud, Top, new Vector2(0, -108), new Vector2(900, 50), 38, Brand.Danger, TextAnchor.MiddleCenter, true, true);

            balanceBox = Panel("Balance", hud, Bottom, new Vector2(0, 34), new Vector2(620, 84), Dark).rectTransform;
            var b = balanceBox.transform;
            Label("BALANCE", b, Top, new Vector2(0, -7), new Vector2(200, 26), 22, Soft);
            balanceTrack = Panel("Track", b, Bottom, new Vector2(0, 18), new Vector2(560, 18), new Color(1, 1, 1, 0.14f));
            Panel("Risk left", balanceTrack.transform, Left, Vector2.zero, new Vector2(84, 18), Brand.Danger.Alpha(0.75f));
            Panel("Risk right", balanceTrack.transform, Right, Vector2.zero, new Vector2(84, 18), Brand.Danger.Alpha(0.75f));
            Panel("Safe", balanceTrack.transform, Center, Vector2.zero, new Vector2(150, 18), Brand.Green.Alpha(0.7f), false);
            needle = Panel("Needle", balanceTrack.transform, Center, Vector2.zero, new Vector2(12, 38), Color.white);

            windChip = Panel("Wind", hud, Bottom, new Vector2(0, 130), new Vector2(230, 48), Brand.Cyan.Alpha(0.9f));
            windLabel = Label("", windChip.transform, Center, Vector2.zero, new Vector2(220, 48), 30, Brand.Ink);
            buffs = Label("", hud, BottomLeft, new Vector2(40, 40), new Vector2(600, 44), 36, Brand.Cyan, TextAnchor.MiddleLeft, false, true);
            hint = Label("TAP or press SPACE to drop   ·   aim for the centre", hud, Bottom, new Vector2(0, 190), new Vector2(900, 44), 36, Color.white, TextAnchor.MiddleCenter, false, true);

            var mark = brandMark = Node("Brand mark", hud, BottomRight, new Vector2(-32, 30), new Vector2(250, 80));
            Picture(Brand.Logo, mark, Left, Vector2.zero, new Vector2(76, 76));
            Label("RADIAN", mark, Left, new Vector2(86, 12), new Vector2(160, 40), 36, Color.white, TextAnchor.MiddleLeft, true, true);
            Label("SCAFFOLDING", mark, Left, new Vector2(87, -20), new Vector2(160, 26), 24, Brand.Hazard, TextAnchor.MiddleLeft, false, true);
            Button("II", hud, TopRight, new Vector2(-32, -290), new Vector2(64, 56), 30, Dark, Color.white, () => PausePressed?.Invoke());

            warnArrowLeft = Warning(-1);
            warnArrowRight = Warning(1);
        }

        Image Warning(int side)
        {
            var img = Panel("Incoming", hud, side < 0 ? Left : Right, new Vector2(-side * 20, 0), new Vector2(170, 64), Brand.Danger);
            Label(side < 0 ? "»  INCOMING" : "INCOMING  «", img.transform, Center, Vector2.zero, new Vector2(170, 64), 30, Color.white);
            img.gameObject.SetActive(false);
            return img;
        }

        void BuildBanner()
        {
            bannerBack = Panel("Banner", root, TopLeft, new Vector2(32, -320), new Vector2(470, 112), Brand.Ink.Alpha(0.72f));
            bannerTitle = Label("", bannerBack.transform, Center, new Vector2(0, 16), new Vector2(446, 60), 42, Brand.Hazard, TextAnchor.MiddleCenter, true);
            bannerSub = Label("", bannerBack.transform, Center, new Vector2(0, -32), new Vector2(446, 30), 24, Color.white);
            bannerBack.gameObject.SetActive(false);
        }

        // ---- Screens ----------------------------------------------------------------------------------

        RectTransform Screen(string name, bool dim)
        {
            var s = Fill(name, root);
            if (dim)
            {
                var bg = s.gameObject.AddComponent<Image>();
                bg.color = Dim;
            }
            return s;
        }

        void Click(Action a) { ClickSound?.Invoke(); a?.Invoke(); }

        void BuildTitle()
        {
            title = Screen("Title", false);
            var side = Panel("Side", title, Left, Vector2.zero, new Vector2(900, 0), new Color(0.04f, 0.06f, 0.1f, 0.82f), false);
            side.rectTransform.anchorMin = new Vector2(0, 0); side.rectTransform.anchorMax = new Vector2(0, 1);
            Panel("Edge", side.transform, Right, Vector2.zero, new Vector2(8, 2400), Brand.Hazard, false);
            titleSide = side.rectTransform;
            // On a tall screen the name goes above the game and the menu below it, within reach.
            RectTransform Strip(Vector2 edge, float height)
            {
                var s = Panel("Strip", title, edge, Vector2.zero, new Vector2(4000, height), side.color, false);
                Panel("Edge", s.transform, Vector2.one - edge, Vector2.zero, new Vector2(4000, 8), Brand.Hazard, false);
                return s.rectTransform;
            }
            titleTop = Strip(Top, 600);
            titleBottom = Strip(Bottom, 650);
            var t = titleHead = Node("Name", title, Left, Vector2.zero, new Vector2(740, 480));

            Picture(Brand.Logo, t, TopLeft, new Vector2(0, -20), new Vector2(110, 110));
            Label("RADIAN", t, TopLeft, new Vector2(130, -30), new Vector2(500, 60), 56, Color.white, TextAnchor.MiddleLeft, true);
            Label("SCAFFOLDING  ·  BUILT TO STAND", t, TopLeft, new Vector2(132, -90), new Vector2(500, 34), 28, Brand.Amber, TextAnchor.MiddleLeft);
            Label("TOWER", t, TopLeft, new Vector2(-4, -160), new Vector2(740, 130), 142, Color.white, TextAnchor.MiddleLeft, true);
            Label("STACKER", t, TopLeft, new Vector2(-4, -290), new Vector2(740, 130), 142, Brand.Hazard, TextAnchor.MiddleLeft, true);
            Label("How high can you go before it all goes sideways?", t, TopLeft, new Vector2(2, -434), new Vector2(740, 40), 34, Soft, TextAnchor.MiddleLeft);
            t = titleMenu = Node("Menu", title, Left, Vector2.zero, new Vector2(740, 480));
            Button("PLAY", t, TopLeft, new Vector2(0, -20), new Vector2(740, 120), 70, Brand.Hazard, Brand.Ink, () => Click(PlayPressed), true).GetComponent<Springy>().Breath = 0.014f;

            for (int i = 0; i < GameRules.Modes.Length; i++)
            {
                var m = GameRules.Modes[i];
                var b = Button(m.Label, t, TopLeft, new Vector2(i * 150, -170), new Vector2(140, 96), 26, Brand.Gunmetal, Color.white, () => { ClickSound?.Invoke(); SelectMode(m.Mode); });
                b.GetComponentInChildren<Text>().rectTransform.anchoredPosition = new Vector2(0, 16);
                Label("×" + m.ScoreMultiplier.ToString("0.#"), b.transform, Bottom, new Vector2(0, 10), new Vector2(140, 34), 30, Brand.Hazard);
                modeCards[m.Mode] = b.GetComponent<Image>();
            }
            modeBlurb = Label("", t, TopLeft, new Vector2(2, -282), new Vector2(740, 36), 30, Soft, TextAnchor.MiddleLeft);

            // Visitors at a booth get no way to close the game, and the other three share the space.
            float wide = Booth.On ? 236 : 173, step = wide + 16;
            Button("How to play", t, TopLeft, new Vector2(0, -346), new Vector2(wide, 66), 30, Brand.Gunmetal, Color.white, () => Click(ShowHelp));
            Button("Leaderboard", t, TopLeft, new Vector2(step, -346), new Vector2(wide, 66), 30, Brand.Gunmetal, Color.white, () => Click(() => ShowBoard()));
            var mute = Button("", t, TopLeft, new Vector2(step * 2, -346), new Vector2(wide, 66), 30, Brand.Gunmetal, Color.white, () => MutePressed?.Invoke());
            muteLabel = mute.GetComponentInChildren<Text>();
            if (!Booth.On) Button("Quit", t, TopLeft, new Vector2(step * 3, -346), new Vector2(wide, 66), 30, Brand.Gunmetal, Color.white, () => Click(QuitPressed));
            Label(Booth.On ? "Tap PLAY or press SPACE" : "SPACE to play   ·   F10 graphics   ·   F11 fullscreen", t, TopLeft, new Vector2(2, -428), new Vector2(740, 36), 26, Soft, TextAnchor.MiddleLeft);
        }

        public void SelectMode(GameMode mode)
        {
            foreach (var kv in modeCards)
            {
                bool on = kv.Key == mode;
                kv.Value.color = on ? Brand.Purple : Brand.Gunmetal;
                kv.Value.GetComponent<Springy>().Rest = on ? 1.05f : 1;
            }
            var m = GameRules.Mode(mode);
            modeBlurb.text = $"{m.Blurb}  ·  difficulty {m.Stars}/5  ·  prize at {m.PrizeScore:N0} points";
            ModeChanged?.Invoke(mode);
        }

        void BuildPause()
        {
            pause = Screen("Pause", true);
            Label("PAUSED", pause, Center, new Vector2(0, 250), new Vector2(900, 130), 120, Brand.Hazard, TextAnchor.MiddleCenter, true);
            Button("Resume", pause, Center, new Vector2(0, 100), new Vector2(440, 90), 42, Brand.Hazard, Brand.Ink, () => Click(ResumePressed));
            Button("Restart", pause, Center, new Vector2(0, -10), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(RestartPressed));
            Button("How to play", pause, Center, new Vector2(0, -120), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(ShowHelp));
            Button("Main menu", pause, Center, new Vector2(0, -230), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(NextPlayerPressed));
            if (!Booth.On) Button("Quit game", pause, Center, new Vector2(0, -340), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(QuitPressed));
        }

        void BuildGameOver()
        {
            over = Screen("Game over", false);
            overGroup = over.gameObject.AddComponent<CanvasGroup>();
            overCard = Panel("Card", over, Center, Vector2.zero, new Vector2(1000, 1000), new Color(0.045f, 0.065f, 0.1f, 0.94f)).rectTransform;
            var p = overCard.transform;
            overHeadline = Label("", p, Top, new Vector2(0, -26), new Vector2(940, 80), 66, Color.white, TextAnchor.MiddleCenter, true);
            overMode = Label("", p, Top, new Vector2(0, -108), new Vector2(940, 34), 30, Soft);
            overScore = Label("0", p, Top, new Vector2(0, -140), new Vector2(940, 140), 140, Brand.Hazard);
            overStats = Label("", p, Top, new Vector2(0, -286), new Vector2(940, 44), 36, Color.white);

            pad = new InitialsPad(p, new Vector2(0, -350), () => ClickSound?.Invoke(), name => InitialsEntered?.Invoke(name));
            var saved = Node("Saved", p, Top, new Vector2(0, -350), new Vector2(940, 436));
            savedBoard = saved.gameObject;
            savedTitle = Label("", saved, Top, new Vector2(0, 0), new Vector2(940, 90), 56, Brand.Green, TextAnchor.MiddleCenter, true);
            Text Col(float x, float w, TextAnchor a, Color c)
            {
                var t = Label("", saved, TopLeft, new Vector2(x, -104), new Vector2(w, 330), 42, c, a);
                t.lineSpacing = 1;
                return t;
            }
            savedCols[0] = Col(170, 120, TextAnchor.UpperLeft, Soft);
            savedCols[1] = Col(310, 220, TextAnchor.UpperLeft, Color.white);
            savedCols[2] = Col(530, 240, TextAnchor.UpperRight, Brand.Hazard);

            nextPlayer = Button("", p, TopLeft, new Vector2(30, -812), new Vector2(560, 110), 50, Brand.Hazard, Brand.Ink, () => Click(NextPlayerPressed), true).GetComponent<Image>();
            nextPlayerLabel = nextPlayer.GetComponentInChildren<Text>();
            Button("Build again", p, TopRight, new Vector2(-30, -812), new Vector2(360, 110), 46, Brand.Purple, Color.white, () => Click(RestartPressed));
            stamp = Node("Stamp", p, Top, new Vector2(338, -218), new Vector2(300, 128));
            stamp.pivot = Center;
            stamp.localRotation = Quaternion.Euler(0, 0, -11);
            Panel("Ink", stamp, Center, Vector2.zero, new Vector2(300, 128), Brand.Green);
            Panel("Paper", stamp, Center, Vector2.zero, new Vector2(286, 114), new Color(0.05f, 0.09f, 0.1f, 1));
            stampText = Label("", stamp, Center, new Vector2(0, 16), new Vector2(290, 70), 54, Brand.Green, TextAnchor.MiddleCenter, true);
            stampSub = Label("", stamp, Center, new Vector2(0, -34), new Vector2(290, 30), 24, Color.white);
            Label("Want a real tower that stays up?  Radian Scaffolding.", p, Bottom, new Vector2(0, 20), new Vector2(940, 40), 30, Brand.Amber);
        }

        public void TypeInitial(char c) { ClickSound?.Invoke(); pad.Type(c); }
        public void MoveLetter(Vector2Int step) => pad.Move(step);
        public void AcceptLetter() { ClickSound?.Invoke(); pad.Accept(); }
        /// <summary>Saves half-entered initials before the results screen goes away.</summary>
        public void FinishInitials() { if (EnteringInitials) pad.Finish(); }

        /// <summary>Swaps the letters for the player's place on the board, with the scores just above and below.</summary>
        public void ScoreSaved(string id)
        {
            int rank = Leaderboard.Rank(id);
            savedTitle.text = rank == 0 ? "SCORE SAVED" : rank == 1 ? "TOP OF THE BOARD!" : $"YOU'RE NUMBER {rank}!";
            ShowPlace(id, rank);
        }

        void ShowPlace(string id, int rank)
        {
            pad.Root.SetActive(false);
            savedBoard.SetActive(true);
            var all = Leaderboard.Top(int.MaxValue).ToList();
            int from = Mathf.Clamp(rank - 3, 0, Mathf.Max(0, all.Count - 5));
            string Join(Func<ScoreEntry, int, string> f) => string.Join("\n", all.Skip(from).Take(5).Select((r, i) => r.id == id ? $"<color=#5fe08a>{f(r, from + i + 1)}</color>" : f(r, from + i + 1)));
            savedCols[0].text = Join((r, n) => n.ToString());
            savedCols[1].text = Join((r, n) => Plain(r.name));
            savedCols[2].text = Join((r, n) => r.score.ToString("N0"));
        }

        /// <summary>Older boards hold typed names, so neutralise rich-text brackets.</summary>
        static string Plain(string name) => name.Replace('<', '(').Replace('>', ')');

        /// <param name="left">Seconds until the title comes back by itself.</param>
        /// <param name="unlocked">False just after the run, while stray presses are still arriving.</param>
        /// <param name="age">Seconds since the screen appeared.</param>
        public void TickGameOver(float left, bool unlocked, float age)
        {
            overGroup.blocksRaycasts = unlocked;
            float along = Mathf.Clamp01((age - 0.15f) / CountTime), eased = 1 - (1 - along) * (1 - along);
            overScore.text = Mathf.RoundToInt(finalScore * eased).ToString("N0");
            overScore.rectTransform.localScale = Vector3.one * (along < 1 ? 0.94f + 0.06f * along : 1 + 0.07f * Mathf.Exp(-(age - 0.15f - CountTime) * 9));
            int step = Mathf.FloorToInt(along * 22);
            if (step > countStep && finalScore > 0) { countStep = step; Counted?.Invoke(along); }
            if (stampText.text.Length > 0 && age > StampAt)
            {
                if (!stamped) { stamped = true; stamp.gameObject.SetActive(true); Springy.On(overCard.gameObject).Pop(0.975f); Stamped?.Invoke(); }
                stamp.localScale = Vector3.one * Mathf.Lerp(3.2f, StampSize, Mathf.Clamp01((age - StampAt) / 0.12f));
            }
            pad.Tick(Time.unscaledDeltaTime);
            nextPlayer.color = Saved ? Brand.Hazard : Brand.Gunmetal;
            nextPlayerLabel.color = Saved ? Brand.Ink : Color.white;
            nextPlayerLabel.text = (Saved ? "NEXT PLAYER  " : "SKIP  ·  NEXT PLAYER  ") + Mathf.Max(0, Mathf.CeilToInt(left));
            nextPlayerLabel.fontSize = Saved ? 50 : 34;
        }

        void BuildStillThere()
        {
            var p = Panel("Still there", root, Center, new Vector2(0, 275), new Vector2(820, 210), Brand.Ink);
            stillThere = p.gameObject;
            Label("STILL THERE?", p.transform, Top, new Vector2(0, -26), new Vector2(800, 90), 78, Brand.Hazard, TextAnchor.MiddleCenter, true);
            stillText = Label("", p.transform, Bottom, new Vector2(0, 28), new Vector2(800, 50), 38, Color.white);
            stillThere.SetActive(false);
        }

        /// <summary>Warns that an untouched game is about to reset; 0 hides the warning.</summary>
        public void StillThere(int seconds)
        {
            if (stillThere.activeSelf != seconds > 0) stillThere.SetActive(seconds > 0);
            if (seconds > 0) stillText.text = $"Press anything to keep playing   ·   new game in {seconds}";
        }

        void BuildBoard()
        {
            board = Screen("Leaderboard", true);
            var p = Panel("Card", board, Center, Vector2.zero, new Vector2(1100, 960), new Color(0.045f, 0.065f, 0.1f, 0.97f)).transform;
            Label("LEADERBOARD", p, Top, new Vector2(0, -34), new Vector2(1000, 90), 74, Brand.Hazard, TextAnchor.MiddleCenter, true);
            Text Col(float x, float w, TextAnchor a, Color c)
            {
                var t = Label("", p, TopLeft, new Vector2(x, -150), new Vector2(w, 660), 40, c, a);
                t.lineSpacing = 1.2f;
                return t;
            }
            boardRows = Col(70, 80, TextAnchor.UpperLeft, Soft);
            boardNames = Col(160, 330, TextAnchor.UpperLeft, Color.white);
            boardScores = Col(480, 190, TextAnchor.UpperRight, Brand.Hazard);
            boardFloors = Col(690, 130, TextAnchor.UpperRight, Color.white);
            boardModes = Col(840, 200, TextAnchor.UpperRight, Soft);
            Button("Close", p, Bottom, new Vector2(0, 34), new Vector2(360, 80), 38, Brand.Gunmetal, Color.white, () => Click(CloseOverlays));
        }

        void ShowBoard()
        {
            var rows = Leaderboard.Top(12).ToList();
            string Join(Func<ScoreEntry, int, string> f, string head) =>
                $"<size=26>{head}</size>\n" + string.Join("\n", rows.Select(f));
            boardRows.text = Join((r, i) => (i + 1).ToString(), "#");
            boardNames.text = rows.Count == 0 ? "\nNo scores yet. Be the first!" : Join((r, i) => Plain(r.name), "NAME");
            boardScores.text = Join((r, i) => r.score.ToString("N0"), "SCORE");
            boardFloors.text = Join((r, i) => r.floors.ToString(), "FLOORS");
            boardModes.text = Join((r, i) => r.mode, "MODE");
            board.gameObject.SetActive(true);
            Pop(board);
        }

        void BuildHelp()
        {
            help = Screen("Help", true);
            var p = Panel("Card", help, Center, Vector2.zero, new Vector2(1240, 970), new Color(0.045f, 0.065f, 0.1f, 0.97f)).transform;
            Label("HOW TO PLAY", p, Top, new Vector2(0, -34), new Vector2(1000, 90), 74, Brand.Hazard, TextAnchor.MiddleCenter, true);
            (string, string, Color)[] rows =
            {
                ("DROP", "Tap, click or press SPACE. The load keeps a little of its swing.", Color.white),
                ("CENTRE IT", "Clean drops score more and build a combo of up to ×5.", Color.white),
                ("SIZES", "Every piece is different. Slim ones pay more, heavy ones tip the tower.", Color.white),
                ("BALANCE", "The tower leans toward sloppy drops. Stack the other way to pull it back.", Color.white),
                ("FLYING LOGOS", "They knock the load. Dodge one for a bonus.", Color.white),
                ("THE CLIMB", $"Winds from floor {GameRules.LevelOf(Level.Winds).Start}, a storm at {GameRules.LevelOf(Level.Storm).Start}, slippery ice at {GameRules.LevelOf(Level.Ice).Start}, space at {GameRules.LevelOf(Level.Space).Start}.", Color.white),
                ("W   WIDE", "Your next piece is a long, wide one.", Brand.Hazard),
                ("S   SLOW-MO", "The swing slows down for five seconds.", Brand.Cyan),
                ("A   AUTO", "Your next drop lands dead centre.", Brand.Magenta),
                ("+   BONUS", "Instant points. Swing the load through any pickup to grab it.", Brand.Green),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                Label(rows[i].Item1, p, TopLeft, new Vector2(80, -146 - i * 68), new Vector2(300, 60), 38, rows[i].Item3, TextAnchor.MiddleLeft);
                Label(rows[i].Item2, p, TopLeft, new Vector2(370, -146 - i * 68), new Vector2(800, 60), 33, Soft, TextAnchor.MiddleLeft);
            }
            Button("Got it", p, Bottom, new Vector2(0, 34), new Vector2(360, 80), 38, Brand.Hazard, Brand.Ink, () => Click(CloseOverlays));
        }

        void ShowHelp() { help.gameObject.SetActive(true); Pop(help); }

        static void Pop(RectTransform screen)
        {
            var card = screen.GetChild(0);
            var s = Springy.On(card.gameObject);
            if (s.Rest == 1) s.Rest = card.localScale.x;
            s.Pop(s.Rest * 0.8f, 3);
        }

        void BuildFilm()
        {
            var f = Fill("Replay", root);
            film = f.gameObject;
            foreach (var edge in new[] { Top, Bottom }) Panel("Bar", f, edge, Vector2.zero, new Vector2(4000, 96), Color.black, false);
            filmDot = Picture(Brand.Disc, f, TopLeft, new Vector2(40, -31), new Vector2(34, 34));
            filmDot.color = Brand.Danger;
            Label("REPLAY", f, TopLeft, new Vector2(88, -22), new Vector2(500, 52), 40, Color.white, TextAnchor.MiddleLeft, true);
            Label("TAP TO SKIP", f, BottomRight, new Vector2(-40, 26), new Vector2(400, 44), 32, Soft, TextAnchor.MiddleRight);
            film.SetActive(false);
        }

        /// <summary>Clears the screen for the slow-motion replay.</summary>
        public void ShowFilm(bool on)
        {
            film.SetActive(on);
            heatLeft.color = heatRight.color = Color.clear;
            hud.gameObject.SetActive(!on);
            popups.gameObject.SetActive(!on);
            if (on) { banners.Clear(); bannerAge = 99; bannerBack.gameObject.SetActive(false); }
        }

        public void TickFilm() => filmDot.enabled = Time.unscaledTime % 0.8f < 0.5f;

        public void CloseOverlays()
        {
            help.gameObject.SetActive(false);
            board.gameObject.SetActive(false);
        }

        public void SetMuted(bool muted) => muteLabel.text = muted ? "Sound: off" : "Sound: on";

        public void Show(Phase phase)
        {
            title.gameObject.SetActive(phase == Phase.Title);
            hud.gameObject.SetActive(phase == Phase.Playing || phase == Phase.Paused);
            pause.gameObject.SetActive(phase == Phase.Paused);
            if (phase == Phase.Paused) hint.gameObject.SetActive(false);   // it would show behind the menu
            over.gameObject.SetActive(phase == Phase.Over);
            film.SetActive(false);
            popups.gameObject.SetActive(true);
            if (phase != Phase.Playing && phase != Phase.Paused) heatLeft.color = heatRight.color = Color.clear;
            CloseOverlays();
        }

        public void ResetRun()
        {
            banners.Clear();
            bannerAge = 99;
            bannerBack.gameObject.SetActive(false);
            foreach (var f in floats) Destroy(f.text.gameObject);
            floats.Clear();
            shownScore = warnLeft = scorePop = flashAmount = 0;
            comboShown = comboLost = heat = 0;
            comboWas = floorsWas = 0;
            comboBox.gameObject.SetActive(false);
            heatLeft.color = heatRight.color = Color.clear;
        }

        public void ShowGameOver(TowerSim sim, int previousBest)
        {
            bool record = sim.Score > previousBest && sim.Score > 0;
            overHeadline.text = record ? "NEW HIGH SCORE!" : sim.Floors >= 24 ? "WHAT A TOWER!" : sim.Floors >= 12 ? "SOLID BUILD!" : "TIMBER!";
            overHeadline.color = record ? Brand.Green : Color.white;
            overMode.text = sim.Mode.Label + "  ·  REACHED " + sim.Air.Name + (sim.PrizeWon ? "  ·  <color=#ffe94d>PRIZE TARGET HIT</color>" : "");
            finalScore = sim.Score;
            countStep = 0;
            stamped = false;
            stamp.gameObject.SetActive(false);
            stampText.text = sim.PrizeWon ? "PRIZE!" : record ? "NEW BEST" : "";
            stampSub.text = sim.PrizeWon ? "SHOW THE RADIAN TEAM" : "TOP OF THE BOARD";
            stampText.fontSize = sim.PrizeWon ? 60 : 46;
            overStats.text = $"{sim.Floors} floor{(sim.Floors == 1 ? "" : "s")}   ·   {sim.Perfects} perfect   ·   best combo {sim.MaxCombo}";
            pad.Clear();
            pad.Root.SetActive(sim.Score > 0);
            savedBoard.SetActive(false);
            if (sim.Score == 0) { savedTitle.text = "SCORES TO BEAT"; ShowPlace(null, 0); }
            TickGameOver(GameManager.IdleReset, false, 0);
            Show(Phase.Over);
        }

        // ---- Live updates -----------------------------------------------------------------------------

        public void Popup(string text, Vector3 world, Color color, int size, Camera cam)
        {
            var vp = cam.WorldToViewportPoint(world);
            var rect = ((RectTransform)root).rect;
            var pos = new Vector2((vp.x - 0.5f) * rect.width, (vp.y - 0.5f) * rect.height);
            var t = Label(text, popups, Center, pos, new Vector2(800, 80), size, color, TextAnchor.MiddleCenter, true, true);
            float room = Mathf.Max(0, (rect.width - t.preferredWidth) / 2 - 16);
            pos.x = Mathf.Clamp(pos.x, -room, room);
            t.rectTransform.anchoredPosition = pos;
            floats.Add((t, 0, pos));
        }

        public static Color LevelColor(Level l) => l == Level.Winds ? Brand.Cyan : l == Level.Storm ? Brand.Hex(0xb9a2ff) : l == Level.Ice ? Brand.Hex(0xc8f0ff) : l == Level.Space ? Brand.Hazard : Brand.Amber;

        /// <summary>A new level changes how the game plays, so its news goes ahead of any other.</summary>
        public void LevelBanner(string heading, string sub, Color color) { banners.Clear(); Banner(heading, sub, color); }

        public void Banner(string heading, string sub, Color color)
        {
            if (banners.Count < 3) banners.Enqueue((heading, sub, color));
        }

        public void Flash(float amount) => flashAmount = Mathf.Max(flashAmount, amount);

        public void WarnProjectile(int dir, float worldY) { warnDir = dir; warnY = worldY; warnLeft = 0.9f; }

        /// <param name="danger">0 calm to 1 about to topple.</param>
        public void Tick(TowerSim sim, int bestScore, Camera cam, float danger, float dt)
        {
            if (Mathf.RoundToInt(shownScore) < sim.Score)
            {
                if (scorePop <= 0) scorePop = 1;
                shownScore = Mathf.MoveTowards(shownScore, sim.Score, Mathf.Max(60, (sim.Score - shownScore) * 8) * dt);
            }
            scorePop = Mathf.Max(0, scorePop - dt * 4);
            score.text = Mathf.RoundToInt(shownScore).ToString("N0");
            score.rectTransform.localScale = Vector3.one * (1 + scorePop * 0.14f);
            best.text = "BEST  " + Mathf.Max(bestScore, Mathf.RoundToInt(shownScore)).ToString("N0");
            floors.text = sim.Floors.ToString();
            zone.text = sim.Air.Name;
            zone.color = LevelColor(sim.Level);

            nextSize.text = $"{sim.NextWidth:0.0} × {sim.NextSpec.Height:0.0} m";
            nextSize.color = sim.NextSpec.Difficulty == Difficulty.Easy ? Brand.Green : sim.NextSpec.Difficulty == Difficulty.Medium ? Brand.Hazard : Brand.Orange;
            if (sim.Floors != floorsWas) { floorsWas = sim.Floors; Springy.On(floors.gameObject).Pop(1.35f); }
            Heat(sim, danger, dt);

            prizeText.text = sim.PrizeWon ? "PRIZE TARGET REACHED!" : (sim.Mode.PrizeScore - sim.Score).ToString("N0") + " points to prize";
            prizeText.color = sim.PrizeWon ? Brand.Hazard : Color.white;
            // It starts to beat as the target gets close.
            float near = sim.PrizeWon ? 0 : Mathf.InverseLerp(0.7f, 1, (float)sim.Score / sim.Mode.PrizeScore);
            prizeBack.color = Color.Lerp(Dark, Brand.Purple.Alpha(0.95f), near * (0.5f + 0.5f * Mathf.Sin(Time.time * 9)));
            prizeFill.color = sim.PrizeWon ? Color.Lerp(Brand.Hazard, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.time * 10)) : Brand.Hazard;
            prizeFill.rectTransform.sizeDelta = new Vector2(440 * Mathf.Clamp01((float)sim.Score / sim.Mode.PrizeScore), 10);

            float bal = sim.Balance;
            needle.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(needle.rectTransform.anchoredPosition.x, bal * 270, 1 - Mathf.Exp(-10 * dt)), 0);
            needle.color = Mathf.Abs(bal) > 0.7f ? Brand.Danger : Mathf.Abs(bal) > 0.4f ? Brand.Amber : Color.white;

            hazard.text = sim.PendingChaos != ChaosEvent.None ? ChaosName(sim.PendingChaos) + " INCOMING"
                : sim.ActiveChaos == ChaosEvent.Surge ? "SPEED SURGE" : sim.ActiveChaos == ChaosEvent.GravitySpike ? "GRAVITY SPIKE" : "";
            bool wind = sim.WindActive || sim.WindIncoming;
            windChip.gameObject.SetActive(wind);
            if (wind) windLabel.text = sim.WindDirection > 0 ? "WIND  »»" : "««  WIND";
            buffs.text = sim.AutoReady ? "<color=#ff5ad0>AUTO-CENTRE READY</color>" : sim.WideReady ? "<color=#ffe94d>WIDE PIECE NEXT</color>"
                : sim.SlowMoTicks > 0 ? $"SLOW-MO  {sim.SlowMoTicks / 60f:0.0}s" : "";
            hint.gameObject.SetActive(sim.Floors < 2);

            warnLeft -= dt;
            float vy = cam.WorldToViewportPoint(new Vector3(0, warnY, 0)).y;
            foreach (var (img, side) in new[] { (warnArrowLeft, -1), (warnArrowRight, 1) })
            {
                bool on = warnLeft > 0 && warnDir == -side;
                img.gameObject.SetActive(on);
                if (!on) continue;
                img.rectTransform.anchoredPosition = new Vector2(-side * 20, (vy - 0.5f) * ((RectTransform)root).rect.height);
                img.color = Brand.Danger.Alpha(0.65f + 0.35f * Mathf.Sin(warnLeft * 30));
            }
            TickOverlays(dt);
        }

        static readonly Color[] HeatColors = { Brand.Hex(0xfff3a0), Brand.Hazard, Brand.Amber, Brand.Orange, Brand.Hex(0xff4a1c), Brand.Hex(0xff2a4a) };
        static Color HeatColor(float t)
        {
            t = Mathf.Clamp01(t) * (HeatColors.Length - 1);
            int i = Mathf.Min((int)t, HeatColors.Length - 2);
            return Color.Lerp(HeatColors[i], HeatColors[i + 1], t - i);
        }

        /// <summary>The combo meter: segments that fill and redden, rattling once it is running hot, with light at the screen's edges.</summary>
        void Heat(TowerSim sim, float danger, float dt)
        {
            bool on = sim.Combo >= 2;
            if (sim.Combo > comboWas && on) Springy.On(combo.gameObject).Pop(1.5f);
            if (!on && comboWas >= 2) comboLost = 0.45f;
            comboWas = sim.Combo;
            comboLost -= dt;
            comboBox.gameObject.SetActive(on || comboLost > 0);
            comboShown = Mathf.Lerp(comboShown, on ? sim.Combo : 0, 1 - Mathf.Exp(-12 * dt));
            float hot = on ? Mathf.Clamp01((sim.Combo - 1) / (float)(Segments - 1)) : 0, time = Time.time;
            heat = Mathf.Lerp(heat, hot, 1 - Mathf.Exp(-5 * dt));
            var color = HeatColor(hot);
            if (on)
            {
                combo.text = sim.Combo + " COMBO";
                combo.color = color;
                comboTimes.color = Color.white;
                comboTimes.text = "×" + Mathf.Min(5, 1 + sim.Combo * 0.4f).ToString("0.0");
            }
            else combo.color = comboTimes.color = Soft.Alpha(Mathf.Clamp01(comboLost * 3));
            for (int i = 0; i < Segments; i++)
            {
                float fill = Mathf.Clamp01(comboShown - i);
                var c = HeatColor(i / (float)(Segments - 1));
                segments[i].color = Color.Lerp(new Color(1, 1, 1, 0.12f), Color.Lerp(c, Color.white, 0.25f * hot * (0.5f + 0.5f * Mathf.Sin(time * 14 - i))), fill);
            }
            comboBar.rectTransform.sizeDelta = new Vector2(on ? 294 * Mathf.Clamp01(1 - (float)sim.TicksSinceLand / sim.ComboWindow) : 0, 5);
            comboGlow.color = color.Alpha(heat * (0.5f + 0.12f * Mathf.Sin(time * 11)));
            float rattle = Mathf.Max(0, hot - 0.3f) * 5;
            comboBox.anchoredPosition = new Vector2(32 + (Mathf.PerlinNoise(time * 22, 0) - 0.5f) * rattle, -218 + (Mathf.PerlinNoise(0, time * 22) - 0.5f) * rattle);
            // Red beats orange: trouble matters more than a streak.
            var edge = Color.Lerp(Brand.Orange.Alpha(heat * 0.28f), Brand.Danger.Alpha(danger * (0.42f + 0.16f * Mathf.Sin(time * 8))), danger);
            heatLeft.color = heatRight.color = edge;
        }

        public static string ChaosName(ChaosEvent e) => e switch
        {
            ChaosEvent.Surge => "SPEED SURGE", ChaosEvent.Flip => "SWING FLIP", ChaosEvent.Quake => "QUAKE",
            ChaosEvent.GravitySpike => "GRAVITY SPIKE", ChaosEvent.TiltStorm => "TILT STORM", ChaosEvent.WireSnap => "WIRE SNAP", _ => ""
        };

        public void TickOverlays(float dt)
        {
            for (int i = floats.Count - 1; i >= 0; i--)
            {
                var (t, age, pos) = floats[i];
                age += dt;
                if (age > 1.1f) { Destroy(t.gameObject); floats.RemoveAt(i); continue; }
                float pop = age < 0.12f ? Mathf.Lerp(0.4f, 1.15f, age / 0.12f) : Mathf.Lerp(1.15f, 1, (age - 0.12f) * 6);
                t.rectTransform.anchoredPosition = pos + Vector2.up * (age * 90);
                t.rectTransform.localScale = Vector3.one * pop;
                t.color = t.color.Alpha(Mathf.Clamp01((1.1f - age) * 3));
                floats[i] = (t, age, pos);
            }

            bannerAge += dt;
            if (bannerAge > bannerTime)
            {
                bannerBack.gameObject.SetActive(banners.Count > 0);
                if (banners.Count > 0)
                {
                    var b = banners.Dequeue();
                    bannerTitle.text = b.title; bannerTitle.color = b.color; bannerSub.text = b.sub;
                    bannerAge = 0;
                }
            }
            if (bannerBack.gameObject.activeSelf)
            {
                float a = Mathf.Clamp01(Mathf.Min(bannerAge * 7, (bannerTime - bannerAge) * 5));
                bannerBack.rectTransform.localScale = new Vector3(1, a, 1);
            }
            flashAmount = Mathf.Max(0, flashAmount - dt * 1.6f);
            flash.color = new Color(1, 0.95f, 0.8f, flashAmount * 0.5f);
        }
    }
}
