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
        public event Action PlayPressed, ResumePressed, RestartPressed, QuitPressed, PausePressed, ClickSound, MutePressed;
        public event Action<GameMode> ModeChanged;
        public event Action<string> NameSubmitted;

        static readonly Color Dark = new Color(0.055f, 0.075f, 0.11f, 0.86f), Dim = new Color(0.03f, 0.045f, 0.075f, 0.8f), Soft = Brand.Hex(0xaeb9c9);

        Transform root;
        RectTransform hud, title, pause, over, board, help, popups;
        Text score, best, floors, zone, combo, hazard, prizeText, bannerTitle, bannerSub, hint, buffs, muteLabel;
        Text overScore, overHeadline, overStats, overMode, boardRows, boardNames, boardScores, boardFloors, boardModes, saveNote;
        Image comboBar, prizeFill, needle, bannerBack, balanceTrack, flash, warnArrowLeft, warnArrowRight, windChip;
        Text windLabel, modeBlurb, nextSize;
        InputField nameField;
        GameObject nameRow;
        readonly Dictionary<GameMode, Image> modeCards = new Dictionary<GameMode, Image>();
        float bannerAge = 99, bannerTime = 1.8f, shownScore, scorePop, warnLeft, warnY, flashAmount;
        int warnDir;
        Action boardClosed;
        readonly List<(Text text, float age, Vector2 pos)> floats = new List<(Text, float, Vector2)>();
        readonly Queue<(string title, string sub, Color color)> banners = new Queue<(string, string, Color)>();

        public bool TypingName => nameField && nameField.isFocused;
        public bool OverlayOpen => help.gameObject.activeSelf || board.gameObject.activeSelf;

        public void Init(Texture previewTexture, GameMode mode)
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            root = canvasGo.transform;
            if (!FindFirstObjectByType<EventSystem>())
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform, false);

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
            SelectMode(mode);
            SetMuted(false);
        }

        // ---- HUD --------------------------------------------------------------------------------------

        void BuildHud(Texture previewTexture)
        {
            hud = Fill("HUD", root);
            var p = Panel("Score", hud, TopLeft, new Vector2(32, -32), new Vector2(330, 178), Dark).transform;
            Label("SCORE", p, TopLeft, new Vector2(24, -14), new Vector2(200, 30), 24, Soft, TextAnchor.MiddleLeft);
            score = Label("0", p, TopLeft, new Vector2(24, -42), new Vector2(290, 80), 78, Brand.Hazard, TextAnchor.MiddleLeft);
            best = Label("", p, TopLeft, new Vector2(24, -132), new Vector2(290, 30), 24, Soft, TextAnchor.MiddleLeft);
            combo = Label("", hud, TopLeft, new Vector2(38, -226), new Vector2(400, 56), 46, Brand.Orange, TextAnchor.MiddleLeft, true, true);
            comboBar = Panel("Combo time", hud, TopLeft, new Vector2(40, -290), new Vector2(240, 8), Brand.Orange, false);
            comboBar.rectTransform.pivot = new Vector2(0, 1);

            var n = Panel("Next", hud, TopRight, new Vector2(-32, -32), new Vector2(178, 244), Dark).transform;
            Label("NEXT", n, Top, new Vector2(0, -10), new Vector2(160, 30), 24, Soft);
            nextSize = Label("", n, Bottom, new Vector2(0, 10), new Vector2(170, 30), 25, Color.white);
            var raw = Node("Preview", n, Bottom, new Vector2(0, 44), new Vector2(154, 154)).gameObject.AddComponent<RawImage>();
            raw.texture = previewTexture;
            raw.raycastTarget = false;
            var f = Panel("Floors", hud, TopRight, new Vector2(-224, -32), new Vector2(178, 210), Dark).transform;
            Label("FLOOR", f, Top, new Vector2(0, -10), new Vector2(160, 30), 24, Soft);
            floors = Label("0", f, Center, new Vector2(0, 2), new Vector2(170, 100), 96, Color.white);
            zone = Label("", f, Bottom, new Vector2(0, 14), new Vector2(170, 28), 20, Brand.Amber);

            var z = Panel("Prize", hud, Top, new Vector2(0, -32), new Vector2(480, 62), Dark).transform;
            prizeText = Label("", z, Top, new Vector2(0, -7), new Vector2(460, 30), 24, Color.white);
            var track = Panel("Track", z, Bottom, new Vector2(0, 11), new Vector2(440, 10), new Color(1, 1, 1, 0.16f), false).transform;
            prizeFill = Panel("Fill", track, Left, Vector2.zero, new Vector2(440, 10), Brand.Hazard, false);
            hazard = Label("", hud, Top, new Vector2(0, -108), new Vector2(900, 50), 38, Brand.Danger, TextAnchor.MiddleCenter, true, true);

            var b = Panel("Balance", hud, Bottom, new Vector2(0, 34), new Vector2(620, 84), Dark).transform;
            Label("BALANCE", b, Top, new Vector2(0, -7), new Vector2(200, 26), 22, Soft);
            balanceTrack = Panel("Track", b, Bottom, new Vector2(0, 18), new Vector2(560, 18), new Color(1, 1, 1, 0.14f));
            Panel("Risk left", balanceTrack.transform, Left, Vector2.zero, new Vector2(84, 18), Brand.Danger.Alpha(0.75f));
            Panel("Risk right", balanceTrack.transform, Right, Vector2.zero, new Vector2(84, 18), Brand.Danger.Alpha(0.75f));
            Panel("Safe", balanceTrack.transform, Center, Vector2.zero, new Vector2(150, 18), Brand.Green.Alpha(0.7f), false);
            needle = Panel("Needle", balanceTrack.transform, Center, Vector2.zero, new Vector2(12, 38), Color.white);

            windChip = Panel("Wind", hud, Bottom, new Vector2(0, 130), new Vector2(230, 48), Brand.Cyan.Alpha(0.9f));
            windLabel = Label("", windChip.transform, Center, Vector2.zero, new Vector2(220, 48), 30, Brand.Ink);
            buffs = Label("", hud, BottomLeft, new Vector2(40, 40), new Vector2(600, 44), 36, Brand.Cyan, TextAnchor.MiddleLeft, false, true);
            hint = Label("SPACE or CLICK to drop   ·   aim for the centre", hud, Bottom, new Vector2(0, 190), new Vector2(900, 44), 36, Color.white, TextAnchor.MiddleCenter, false, true);

            var mark = Node("Brand mark", hud, BottomRight, new Vector2(-32, 30), new Vector2(250, 80));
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
            var t = Node("Column", title, Left, new Vector2(90, 0), new Vector2(740, 1000));

            Picture(Brand.Logo, t, TopLeft, new Vector2(0, -20), new Vector2(110, 110));
            Label("RADIAN", t, TopLeft, new Vector2(130, -30), new Vector2(500, 60), 56, Color.white, TextAnchor.MiddleLeft, true);
            Label("SCAFFOLDING  ·  BUILT TO STAND", t, TopLeft, new Vector2(132, -90), new Vector2(500, 34), 28, Brand.Amber, TextAnchor.MiddleLeft);
            Label("TOWER", t, TopLeft, new Vector2(-4, -160), new Vector2(740, 130), 142, Color.white, TextAnchor.MiddleLeft, true);
            Label("STACKER", t, TopLeft, new Vector2(-4, -290), new Vector2(740, 130), 142, Brand.Hazard, TextAnchor.MiddleLeft, true);
            Label("How high can you go before it all goes sideways?", t, TopLeft, new Vector2(2, -434), new Vector2(740, 40), 34, Soft, TextAnchor.MiddleLeft);
            Button("PLAY", t, TopLeft, new Vector2(0, -500), new Vector2(740, 120), 70, Brand.Hazard, Brand.Ink, () => Click(PlayPressed), true);

            for (int i = 0; i < GameRules.Modes.Length; i++)
            {
                var m = GameRules.Modes[i];
                var b = Button(m.Label, t, TopLeft, new Vector2(i * 150, -650), new Vector2(140, 96), 26, Brand.Gunmetal, Color.white, () => { ClickSound?.Invoke(); SelectMode(m.Mode); });
                b.GetComponentInChildren<Text>().rectTransform.anchoredPosition = new Vector2(0, 16);
                Label("×" + m.ScoreMultiplier.ToString("0.#"), b.transform, Bottom, new Vector2(0, 10), new Vector2(140, 34), 30, Brand.Hazard);
                modeCards[m.Mode] = b.GetComponent<Image>();
            }
            modeBlurb = Label("", t, TopLeft, new Vector2(2, -762), new Vector2(740, 36), 30, Soft, TextAnchor.MiddleLeft);

            Button("How to play", t, TopLeft, new Vector2(0, -826), new Vector2(236, 66), 30, Brand.Gunmetal, Color.white, () => Click(() => help.gameObject.SetActive(true)));
            Button("Leaderboard", t, TopLeft, new Vector2(252, -826), new Vector2(236, 66), 30, Brand.Gunmetal, Color.white, () => Click(() => ShowBoard(null, null)));
            var mute = Button("", t, TopLeft, new Vector2(504, -826), new Vector2(236, 66), 30, Brand.Gunmetal, Color.white, () => MutePressed?.Invoke());
            muteLabel = mute.GetComponentInChildren<Text>();
            Label("SPACE to play   ·   F10 graphics   ·   F11 fullscreen", t, TopLeft, new Vector2(2, -912), new Vector2(740, 36), 26, Soft, TextAnchor.MiddleLeft);
        }

        void SelectMode(GameMode mode)
        {
            foreach (var kv in modeCards)
            {
                bool on = kv.Key == mode;
                kv.Value.color = on ? Brand.Purple : Brand.Gunmetal;
                kv.Value.rectTransform.localScale = Vector3.one * (on ? 1.05f : 1);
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
            Button("How to play", pause, Center, new Vector2(0, -120), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(() => help.gameObject.SetActive(true)));
            Button("Quit to menu", pause, Center, new Vector2(0, -230), new Vector2(440, 90), 42, Brand.Gunmetal, Color.white, () => Click(QuitPressed));
        }

        void BuildGameOver()
        {
            over = Screen("Game over", false);
            var p = Panel("Card", over, Center, Vector2.zero, new Vector2(1000, 880), new Color(0.045f, 0.065f, 0.1f, 0.94f)).transform;
            overHeadline = Label("", p, Top, new Vector2(0, -40), new Vector2(940, 90), 74, Color.white, TextAnchor.MiddleCenter, true);
            overMode = Label("", p, Top, new Vector2(0, -132), new Vector2(940, 36), 30, Soft);
            overScore = Label("0", p, Top, new Vector2(0, -180), new Vector2(940, 170), 170, Brand.Hazard);
            overStats = Label("", p, Top, new Vector2(0, -370), new Vector2(940, 50), 38, Color.white);

            nameRow = Node("Name row", p, Top, new Vector2(0, -452), new Vector2(820, 90)).gameObject;
            var box = Panel("Name", nameRow.transform, Left, Vector2.zero, new Vector2(500, 86), Color.white);
            box.raycastTarget = true;
            nameField = box.gameObject.AddComponent<InputField>();
            var text = Label("", box.transform, Center, Vector2.zero, new Vector2(450, 70), 42, Brand.Ink, TextAnchor.MiddleLeft);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            nameField.textComponent = text;
            nameField.placeholder = Label("Your name", box.transform, Center, Vector2.zero, new Vector2(450, 70), 42, new Color(0, 0, 0, 0.45f), TextAnchor.MiddleLeft);
            nameField.characterLimit = 14;
            nameField.onSubmit.AddListener(_ => SubmitName());
            Button("Save score", nameRow.transform, Right, Vector2.zero, new Vector2(300, 86), 38, Brand.Purple, Color.white, SubmitName);
            saveNote = Label("", p, Top, new Vector2(0, -470), new Vector2(940, 50), 36, Brand.Green);

            Button("BUILD AGAIN", p, Top, new Vector2(0, -574), new Vector2(820, 110), 56, Brand.Hazard, Brand.Ink, () => Click(RestartPressed), true);
            Button("Leaderboard", p, Top, new Vector2(-210, -706), new Vector2(400, 76), 34, Brand.Gunmetal, Color.white, () => Click(() => ShowBoard(null, null)));
            Button("Main menu", p, Top, new Vector2(210, -706), new Vector2(400, 76), 34, Brand.Gunmetal, Color.white, () => Click(QuitPressed));
            Label("Want a real tower that stays up?  Radian Scaffolding.", p, Bottom, new Vector2(0, 28), new Vector2(940, 40), 30, Brand.Amber);
        }

        void SubmitName()
        {
            string n = nameField.text.Trim().ToUpperInvariant();
            if (n.Length == 0) { nameField.ActivateInputField(); return; }
            nameRow.SetActive(false);
            NameSubmitted?.Invoke(n);
        }

        public void ScoreSaved(string id, string name)
        {
            saveNote.text = "Saved — nice work, " + name + "!";
            ShowBoard(id, null);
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

        void ShowBoard(string highlight, Action onClose)
        {
            boardClosed = onClose;
            var rows = Leaderboard.Top(12).ToList();
            string Join(Func<ScoreEntry, int, string> f, string head) =>
                $"<size=26>{head}</size>\n" + string.Join("\n", rows.Select((r, i) => r.id == highlight ? $"<color=#5fe08a>{f(r, i)}</color>" : f(r, i)));
            boardRows.text = Join((r, i) => (i + 1).ToString(), "#");
            // Names are typed by players, so neutralise rich-text brackets.
            boardNames.text = rows.Count == 0 ? "\nNo scores yet. Be the first!" : Join((r, i) => r.name.Replace('<', '(').Replace('>', ')'), "NAME");
            boardScores.text = Join((r, i) => r.score.ToString("N0"), "SCORE");
            boardFloors.text = Join((r, i) => r.floors.ToString(), "FLOORS");
            boardModes.text = Join((r, i) => r.mode, "MODE");
            board.gameObject.SetActive(true);
        }

        void BuildHelp()
        {
            help = Screen("Help", true);
            var p = Panel("Card", help, Center, Vector2.zero, new Vector2(1240, 970), new Color(0.045f, 0.065f, 0.1f, 0.97f)).transform;
            Label("HOW TO PLAY", p, Top, new Vector2(0, -34), new Vector2(1000, 90), 74, Brand.Hazard, TextAnchor.MiddleCenter, true);
            (string, string, Color)[] rows =
            {
                ("DROP", "Press SPACE, click or tap. The load falls straight down.", Color.white),
                ("CENTRE IT", "Clean drops score more and build a combo of up to ×5.", Color.white),
                ("SIZES", "Every piece is different. Slim ones pay more, heavy ones tip the tower harder.", Color.white),
                ("BALANCE", "The tower leans toward sloppy drops. Stack the other way to pull it back.", Color.white),
                ("WIND & LOGOS", "Wind drags the load. Flying logos knock it. Dodge one for a bonus.", Color.white),
                ("W   WIDE", "Your next piece is a long, wide one.", Brand.Hazard),
                ("S   SLOW-MO", "The swing slows down for five seconds.", Brand.Cyan),
                ("A   AUTO", "Your next drop lands dead centre.", Brand.Magenta),
                ("+   BONUS", "Instant points. Swing the load through any pickup to grab it.", Brand.Green),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                Label(rows[i].Item1, p, TopLeft, new Vector2(80, -154 - i * 74), new Vector2(300, 60), 38, rows[i].Item3, TextAnchor.MiddleLeft);
                Label(rows[i].Item2, p, TopLeft, new Vector2(370, -154 - i * 74), new Vector2(800, 60), 33, Soft, TextAnchor.MiddleLeft);
            }
            Button("Got it", p, Bottom, new Vector2(0, 34), new Vector2(360, 80), 38, Brand.Hazard, Brand.Ink, () => Click(CloseOverlays));
        }

        public void CloseOverlays()
        {
            help.gameObject.SetActive(false);
            board.gameObject.SetActive(false);
            boardClosed?.Invoke();
            boardClosed = null;
        }

        public void SetMuted(bool muted) => muteLabel.text = muted ? "Sound: off" : "Sound: on";

        public void Show(Phase phase)
        {
            title.gameObject.SetActive(phase == Phase.Title);
            hud.gameObject.SetActive(phase == Phase.Playing || phase == Phase.Paused);
            pause.gameObject.SetActive(phase == Phase.Paused);
            over.gameObject.SetActive(phase == Phase.Over);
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
        }

        public void ShowGameOver(TowerSim sim, int previousBest)
        {
            bool record = sim.Score > previousBest && sim.Score > 0;
            overHeadline.text = record ? "NEW HIGH SCORE!" : sim.Floors >= 30 ? "WHAT A TOWER!" : sim.Floors >= 12 ? "SOLID BUILD!" : "TIMBER!";
            overHeadline.color = record ? Brand.Green : Color.white;
            overMode.text = sim.Mode.Label + "  ·  REACHED " + GameRules.TierName(sim.Tier) + (sim.PrizeWon ? "  ·  <color=#ffe94d>PRIZE TARGET HIT</color>" : "");
            overScore.text = sim.Score.ToString("N0");
            overStats.text = $"{sim.Floors} floors   ·   {sim.Perfects} perfect   ·   best combo {sim.MaxCombo}";
            saveNote.text = "";
            nameRow.SetActive(sim.Score > 0);
            nameField.text = "";
            Show(Phase.Over);
        }

        // ---- Live updates -----------------------------------------------------------------------------

        public void Popup(string text, Vector3 world, Color color, int size, Camera cam)
        {
            var vp = cam.WorldToViewportPoint(world);
            var rect = ((RectTransform)root).rect;
            var pos = new Vector2((vp.x - 0.5f) * rect.width, (vp.y - 0.5f) * rect.height);
            var t = Label(text, popups, Center, pos, new Vector2(800, 80), size, color, TextAnchor.MiddleCenter, true, true);
            floats.Add((t, 0, pos));
        }

        public void Banner(string heading, string sub, Color color)
        {
            if (banners.Count < 3) banners.Enqueue((heading, sub, color));
        }

        public void Flash(float amount) => flashAmount = Mathf.Max(flashAmount, amount);

        public void WarnProjectile(int dir, float worldY) { warnDir = dir; warnY = worldY; warnLeft = 0.9f; }

        public void Tick(TowerSim sim, int bestScore, Camera cam, float dt)
        {
            if (Mathf.RoundToInt(shownScore) < sim.Score)
            {
                if (scorePop <= 0) scorePop = 1;
                shownScore = Mathf.MoveTowards(shownScore, sim.Score, Mathf.Max(60, (sim.Score - shownScore) * 8) * dt);
            }
            scorePop = Mathf.Max(0, scorePop - dt * 4);
            score.text = Mathf.RoundToInt(shownScore).ToString("N0");
            score.rectTransform.localScale = Vector3.one * (1 + scorePop * 0.08f);
            best.text = "BEST  " + Mathf.Max(bestScore, Mathf.RoundToInt(shownScore)).ToString("N0");
            floors.text = sim.Floors.ToString();
            zone.text = GameRules.ZoneName(sim.Floors);

            nextSize.text = $"{sim.NextWidth:0.0} × {sim.NextSpec.Height:0.0} m";
            nextSize.color = sim.NextSpec.Difficulty == Difficulty.Easy ? Brand.Green : sim.NextSpec.Difficulty == Difficulty.Medium ? Brand.Hazard : Brand.Orange;
            combo.text = sim.Combo >= 2 ? sim.Combo + "× COMBO" : "";
            comboBar.gameObject.SetActive(sim.Combo >= 2);
            comboBar.rectTransform.sizeDelta = new Vector2(240 * Mathf.Clamp01(1 - (float)sim.TicksSinceLand / sim.ComboWindow), 8);

            prizeText.text = sim.PrizeWon ? "PRIZE TARGET REACHED!" : (sim.Mode.PrizeScore - sim.Score).ToString("N0") + " points to prize";
            prizeText.color = sim.PrizeWon ? Brand.Hazard : Color.white;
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
