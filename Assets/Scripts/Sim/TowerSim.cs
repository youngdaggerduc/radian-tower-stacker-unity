using System;
using System.Collections.Generic;

namespace Radian
{
    public enum SimEventType
    {
        PieceSpawned, Dropped, Landed, Missed, ScaffoldSave, GameOver, Slid, LevelUp, Checkpoint, Milestone, Prize,
        WindWarning, ChaosWarning, ChaosFired, ProjectileWarning, ProjectileSpawned, ProjectileHit, ProjectileDodged,
        PowerupSpawned, PowerupCollected, BiasWarning, Recovered, ComboLost
    }

    public struct SimEvent
    {
        public SimEventType Type;
        public int Value;        // points, floor, tier, enum index or direction, depending on Type
        public float X, Y;
        public LandQuality Quality;
    }

    public sealed class StackedPiece
    {
        public PieceSpec Spec;
        public float X;          // tower-local centre
        public float BaseY;
        public float Scale;
        public float Tilt;       // degrees, cosmetic
        public float Mass => Spec.Weight * Scale;
        public float Width => Spec.Width * Scale;
        public float Height => Spec.Height;
    }

    public sealed class Projectile { public float X, Y, Vx, Phase; public int Id, Age; }
    public sealed class Pickup { public float X, Y, BaseY, Vx, Phase; public int Id, Life; public PowerupType Type; }

    /// <summary>
    /// The complete rules of Tower Stacker, with no Unity dependency so it can be unit-tested and
    /// batch-simulated. Advance it with exactly one Step() per 1/60 s; every timer is a tick count, so
    /// pausing is simply not stepping. Lengths are world units, angles are degrees.
    /// </summary>
    public sealed class TowerSim
    {
        public const float SwingClearance = 7f;
        const float MinOverlap = 0.15f;
        const float MaxBend = 30f;
        const float LoadPull = 0.009f, StrainPull = 0.015f;
        const float Deg = (float)(Math.PI / 180.0);

        readonly Random rng;
        public readonly ModeSpec Mode;
        public readonly bool Chaos, Condemned;
        public readonly List<SimEvent> Events = new List<SimEvent>();

        // Tower
        public readonly List<StackedPiece> Pieces = new List<StackedPiece>();
        public float TowerHeight { get; private set; }
        public float TowerAngle { get; private set; }   // positive leans right
        /// <summary>
        /// How far the tower's own weight pulls it over: positive to the right. Worked out from where every floor
        /// really sits, so a heavy overhang pulls its way and stacking against it brings the tower back.
        /// </summary>
        public float Load { get; private set; }
        /// <summary>The worst joint: how far the weight above it sits off its support. Past 1 it would tip by itself.</summary>
        public float Strain { get; private set; }
        float towerVelocity, swayPhase, bendHeight;

        // Active piece
        public PieceSpec ActiveSpec { get; private set; }
        public PieceSpec NextSpec { get; private set; }
        public float ActiveScale { get; private set; } = 1f;
        /// <summary>Width of the coming piece relative to its model, before any power-up.</summary>
        public float NextScale { get; private set; } = 1f;
        public float NextWidth => NextSpec.Width * NextScale;
        public float ActiveX { get; private set; }
        public float ActiveY { get; private set; }      // bottom of the piece
        public float ActiveTilt { get; private set; }
        public bool HasActive => ActiveSpec != null;
        public bool Dropping { get; private set; }
        public float ActiveWidth => ActiveSpec == null ? 0 : ActiveSpec.Width * ActiveScale;
        public float SwingSpeed { get; private set; }
        public float SwingAmplitude { get; private set; }
        /// <summary>Half-width the swing must stay within; the view sets this from the screen shape.</summary>
        public float SwingLimit = 20f;
        /// <summary>Sideways speed of the hanging load, per tick.</summary>
        public float ActiveVx { get; private set; }
        /// <summary>Speed at which the load hit the tower last time, per tick; for effects.</summary>
        public float ImpactSpeed { get; private set; }
        float swingVelocity, swingPhase, dropTime, dropGravity, dropX, dropY, dropVx;
        // On ice the load skids from where it touches down to where it stops, measured from the middle of the deck.
        float slideFrom, slideTo, slideTime;
        bool autoDrop;
        /// <summary>Touched down on an icy deck and still moving.</summary>
        public bool Sliding { get; private set; }
        int spawnDelay, timeSlow;
        bool checkpointReady;

        // Score
        public int Score { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int Perfects { get; private set; }
        public int Tier { get; private set; }
        public int TicksSinceLand { get; private set; }
        public int ComboWindow => Chaos ? 120 : 240;
        public bool PrizeWon { get; private set; }
        public bool SaveUsed { get; private set; }
        public bool GameOver { get; private set; }
        /// <summary>Floors the player has built; the foundation does not count.</summary>
        public int Floors => Pieces.Count - 1;
        int milestoneIndex;

        // The climb
        public Level Level { get; private set; }
        public LevelSpec Air => GameRules.LevelOf(Level);
        /// <summary>First floor of a level in this mode.</summary>
        public int StartOf(Level level) => (int)Math.Ceiling(GameRules.LevelOf(level).Start * Mode.Climb);
        /// <summary>The level as a smooth number, for the scenery: 1.5 is halfway through High Winds.</summary>
        public float Climb
        {
            get
            {
                if (Level == Level.Space) return (int)Level;
                float from = StartOf(Level), to = StartOf(Level + 1);
                return (int)Level + Clamp((Floors - from) / (to - from), 0, 0.99f);
            }
        }
        /// <summary>Goes straight to a level; for tests and the automated check.</summary>
        public void SkipTo(Level level) { Level = level; }

        // Hazards and pickups
        public readonly List<Projectile> Projectiles = new List<Projectile>();
        public readonly List<Pickup> Pickups = new List<Pickup>();
        public float WindOffset { get; private set; }
        public int WindDirection { get; private set; }
        public bool WindActive { get; private set; }
        public bool WindIncoming => windTelegraph > 0;
        public ChaosEvent PendingChaos { get; private set; }
        public ChaosEvent ActiveChaos { get; private set; }
        public bool WideReady { get; private set; }
        public bool AutoReady { get; private set; }
        public int SlowMoTicks { get; private set; }
        readonly List<ChaosEvent> chaosBag = new List<ChaosEvent>();
        int windTelegraph, windTicks, chaosTicks, chaosWarning, hazardRest, nextId;
        float windTimer, chaosTimer, projectileTimer, pickupTimer;
        int warnTicks, warnDirection, biasCooldown;
        float warnY;
        bool nearTopple;

        public int Tick { get; private set; }

        public TowerSim(GameMode mode, int seed)
        {
            rng = new Random(seed);
            Mode = GameRules.Mode(mode);
            Condemned = mode == GameMode.Condemned;
            Chaos = mode == GameMode.Chaos || Condemned;

            var baseSpec = GameRules.Piece(PieceType.Flat);
            Pieces.Add(new StackedPiece { Spec = baseSpec, Scale = Mode.BaseScale });
            TowerHeight = bendHeight = baseSpec.Height;
            swingPhase = Rand(0, 6.283f);
            UpdateSwingCurve();

            windTimer = Condemned ? Rand(90, 180) : Chaos ? Rand(180, 360) : 0;
            chaosTimer = Condemned ? Rand(240, 360) : Rand(360, 480);
            projectileTimer = Condemned ? Rand(30, 60) : Chaos ? Rand(60, 120) : Rand(240, 420);
            pickupTimer = Rand(300, 540);

            QueueNext();
            Spawn();
        }

        // ---- Derived values shared by the rules and the HUD -------------------------------------------

        float HeightFactor => Math.Min(1f, Floors / 45f);
        public float ToppleBias => Math.Max(0.35f, 2.6f - HeightFactor * 2.0f - Tier * 0.08f);
        public float WarnBias => ToppleBias * 0.55f;
        public float ToppleAngle =>
            Math.Max(14f, (Condemned ? 18f : Chaos ? 24f : 32f) - Tier * 2.5f) + (Floors < 5 ? 6f : 0f);
        /// <summary>-1 (falling left) to 1 (falling right).</summary>
        public float Balance => Clamp(TowerAngle / ToppleAngle * 0.7f + Load / ToppleBias * 0.45f, -1f, 1f);

        /// <summary>
        /// The tower bends like a cantilever over its top section, so its foot stays planted and the player
        /// aims at exactly the spot they can see. Returns the sideways shift at a given height.
        /// </summary>
        public float BendOffset(float y)
        {
            float len = Math.Max(1f, Math.Min(bendHeight, MaxBend));
            float t = Clamp((y - (bendHeight - len)) / len, 0f, 1.3f);
            return (float)Math.Tan(TowerAngle * Deg) * len * t * t * 0.5f;
        }

        /// <summary>Lean in degrees (positive right) of the tower at a given height.</summary>
        public float BendAngle(float y)
        {
            float len = Math.Max(1f, Math.Min(bendHeight, MaxBend));
            float t = Clamp((y - (bendHeight - len)) / len, 0f, 1.3f);
            return (float)Math.Atan(Math.Tan(TowerAngle * Deg) * t) / Deg;
        }

        /// <summary>World X a piece must land on to be perfectly centred right now.</summary>
        public float TargetX => Pieces[Pieces.Count - 1].X + BendOffset(TowerHeight);

        /// <summary>
        /// How badly a piece is placed: 0 is perfect, 1 is no contact. It is the unsupported fraction of the
        /// narrower piece, but being off-centre counts too, so a wide deck is easier to hit yet still rewards aim.
        /// </summary>
        public static float Overhang(float relX, float newWidth, float prevWidth)
        {
            float narrow = Math.Min(newWidth, prevWidth), offset = Math.Abs(relX);
            float unsupported = (offset - Math.Abs(newWidth - prevWidth) / 2) / narrow;
            float offCentre = Math.Min(0.45f, 0.55f * offset / narrow);
            return Clamp(Math.Max(unsupported, offCentre), 0f, 1f);
        }

        /// <summary>
        /// Furthest a piece can land from centre and stay up. A wide piece on a narrow one tips once its weight
        /// is well past the edge, even though the two still touch.
        /// </summary>
        public static float MaxOffset(float newWidth, float prevWidth) =>
            Math.Min((newWidth + prevWidth) / 2 - MinOverlap, prevWidth / 2 + 0.45f * Math.Min(newWidth, prevWidth));

        // ---- Input ------------------------------------------------------------------------------------

        public bool Drop()
        {
            if (GameOver || !HasActive || Dropping) return false;
            float landing = LandingX;
            swingPhase = Phase();
            Dropping = true;
            dropTime = 0;
            dropGravity = Gravity;
            dropX = ActiveX;
            dropY = ActiveY;
            dropVx = ActiveVx * Mode.Carry;
            ActiveTilt = 0;
            autoDrop = AutoReady;
            if (AutoReady)
            {
                AutoReady = false;
                dropVx = (TargetX - ActiveX) / FallTime(dropGravity);
            }
            else if (!Condemned)
            {
                float overhang = Overhang(landing - TargetX, ActiveWidth, Pieces[Pieces.Count - 1].Width);
                if (overhang > 0.40f && overhang < 0.55f) timeSlow = 36;
            }
            Emit(SimEventType.Dropped, 0, ActiveX, ActiveY);
            return true;
        }

        // ---- Tick -------------------------------------------------------------------------------------

        public void Step()
        {
            if (GameOver) return;
            Tick++;
            TicksSinceLand++;
            if (hazardRest > 0) hazardRest--;
            if (nearTopple) hazardRest = Math.Max(hazardRest, 90);

            if (spawnDelay > 0 && --spawnDelay == 0) Spawn();
            if (Combo > 0 && TicksSinceLand > ComboWindow) { Combo = 0; Emit(SimEventType.ComboLost); }

            StepChaos();
            StepWind();
            StepProjectiles();
            StepPickups();
            if (HasActive && !Dropping) StepSwing();
            StepTower();
            if (!GameOver && Dropping) StepDrop();
        }

        bool HazardReady => hazardRest == 0 && !WindActive && windTelegraph == 0 && Projectiles.Count == 0 &&
                            warnTicks == 0 && PendingChaos == ChaosEvent.None && ActiveChaos == ChaosEvent.None;

        void StepSwing()
        {
            float rate = 1;
            if (ActiveChaos == ChaosEvent.Surge) rate *= 2.2f;
            if (SlowMoTicks > 0) { SlowMoTicks--; rate *= 0.3f; }
            // Quietly hurry along anyone who stalls for more than eight seconds.
            if (TicksSinceLand > 480) rate *= Math.Min(1.6f, 1f + (TicksSinceLand - 480) * 0.0006f);
            // A pendulum that the wind can push off centre. The crane feeds it just enough to keep its reach, so
            // a knock or a gust shows up as real extra swing that then dies away.
            float w = SwingRate, limit = Limit, reach = Math.Min(SwingAmplitude, limit);
            float off = ActiveX - WindOffset, energy = (off * off + swingVelocity * swingVelocity / (w * w)) / (reach * reach);
            swingVelocity *= 1 + Clamp((1 - energy) * 0.02f, -0.03f, 0.03f) * rate;
            swingVelocity -= off * w * w * rate;
            ActiveX += swingVelocity * rate;
            if (Math.Abs(ActiveX) > limit)
            {
                ActiveX = Clamp(ActiveX, -limit, limit);
                if (ActiveX * swingVelocity > 0) swingVelocity *= -0.3f;
            }
            ActiveVx = swingVelocity * rate;
            PlaceSwing();
        }

        /// <summary>Heavy loads swing slower than light ones.</summary>
        float SwingRate => SwingSpeed * (1.16f - 0.17f * ActiveSpec.Weight) * Air.Swing;
        float Limit => Math.Max(1f, SwingLimit - ActiveWidth / 2);
        float Phase() => (float)Math.Atan2((ActiveX - WindOffset) / SwingAmplitude, swingVelocity / (SwingRate * SwingAmplitude));

        void PlaceSwing()
        {
            ActiveY = TowerHeight + SwingClearance;
            ActiveTilt = Clamp((ActiveX - WindOffset) / SwingAmplitude * 9f, -13f, 13f);
        }

        float Gravity => 0.055f * Air.Gravity * (Condemned ? (ActiveChaos == ChaosEvent.GravitySpike ? 3.5f : 2.2f) : 1f);
        static float FallTime(float gravity) => (float)Math.Sqrt(2 * SwingClearance / gravity);

        /// <summary>Where the load comes down if it is released now, or where it will if it already has been.</summary>
        public float LandingX => Sliding ? TargetX + slideTo
            : Dropping ? RestX(dropX + dropVx * FallTime(dropGravity), autoDrop ? 0 : dropVx)
            : AutoReady ? TargetX : RestX(ActiveX + ActiveVx * Mode.Carry * FallTime(Gravity), ActiveVx * Mode.Carry);

        /// <summary>Where a load that touches down here comes to a stop. Only ice makes a difference.</summary>
        float RestX(float touch, float vx) => touch + vx * Air.Glide + (touch - TargetX) * Air.Slip;

        void StepDrop()
        {
            if (Sliding) { StepSlide(); return; }
            float slow = 1f;
            if (timeSlow > 0) { timeSlow--; slow = 0.42f; }
            dropTime += slow;
            float fall = FallTime(dropGravity), t = Math.Min(dropTime, fall);
            ActiveX = dropX + dropVx * t;
            ActiveY = dropY - 0.5f * dropGravity * t * t;
            if (dropTime < fall) return;
            ActiveY = TowerHeight;
            ImpactSpeed = dropGravity * fall;
            slideFrom = ActiveX - TargetX;
            slideTo = RestX(ActiveX, autoDrop ? 0 : dropVx) - TargetX;
            // Nothing to skid on if it has already missed.
            if (Math.Abs(slideTo - slideFrom) < 0.06f || Math.Abs(slideFrom) > MaxOffset(ActiveWidth, Pieces[Pieces.Count - 1].Width)) { Land(); return; }
            Sliding = true;
            slideTime = 0;
            Emit(SimEventType.Slid, slideTo < slideFrom ? -1 : 1, ActiveX, ActiveY);
        }

        void StepSlide()
        {
            slideTime++;
            float ticks = Math.Min(20, 9 + Math.Abs(slideTo - slideFrom) * 9), left = 1 - Math.Min(1, slideTime / ticks);
            ActiveX = TargetX + slideTo + (slideFrom - slideTo) * left * left;
            ActiveY = TowerHeight;
            if (left <= 0) Land();
        }

        void StepTower()
        {
            float tierFactor = 1f + Tier * 0.15f;
            // Its own weight bends the tower one way, its stiffness pulls it back, and wind leans on it.
            towerVelocity += Load * LoadPull * Air.Weight;
            towerVelocity += WindOffset * 0.0012f;
            // The taller it is, the more a lean feeds itself, so tall towers sway slower and further.
            towerVelocity -= TowerAngle * (0.0035f - Math.Min(0.0012f, Tier * 0.0002f) - 0.0006f * HeightFactor);
            towerVelocity *= 0.965f;

            if (Floors > 4)
            {
                float ramp = Math.Min(1f, (Floors - 4) / 40f);
                float amp = ramp * (0.018f + Tier * 0.003f);
                swayPhase += 0.016f + ramp * 0.010f;
                towerVelocity += (float)(Math.Sin(swayPhase) + Math.Sin(swayPhase * 0.43 + 1.7) * 0.45) * amp;
            }

            float bias = Math.Abs(Load);
            int dir = Load < 0 ? -1 : 1;
            if (bias > WarnBias)
            {
                if (--biasCooldown <= 0)
                {
                    float urgency = Math.Min(1f, (bias - WarnBias) / Math.Max(0.01f, ToppleBias - WarnBias));
                    biasCooldown = (int)Math.Max(45, 110 - urgency * 60);
                    Emit(SimEventType.BiasWarning, dir);
                }
            }
            else biasCooldown = 0;

            float excess = bias - ToppleBias;
            if (excess > 0)
                towerVelocity += dir * excess * (0.014f + Tier * 0.003f) * tierFactor * (0.4f + HeightFactor * 1.6f);

            float past = Math.Abs(Strain) - 0.8f;   // weight about to pass the edge of what holds it up
            if (past > 0) towerVelocity += Math.Sign(Strain) * past * StrainPull;

            TowerAngle += towerVelocity;
            bendHeight += (TowerHeight - bendHeight) * 0.12f;

            float abs = Math.Abs(TowerAngle);
            if (abs > ToppleAngle) { EndRun(); return; }
            if (abs > ToppleAngle * 0.7f) nearTopple = true;
            else if (nearTopple && abs < ToppleAngle * 0.35f)
            {
                nearTopple = false;
                hazardRest = Math.Max(hazardRest, 180);
                Emit(SimEventType.Recovered);
            }
        }

        // ---- Landing ----------------------------------------------------------------------------------

        void Land()
        {
            var prev = Pieces[Pieces.Count - 1];
            Sliding = false;
            float bend = BendOffset(TowerHeight);
            float rel = ActiveX - bend - prev.X;
            float width = ActiveWidth;
            int side = rel < 0 ? -1 : 1;
            float beyond = Math.Abs(rel) - MaxOffset(width, prev.Width);
            float leanRel = rel;
            bool saved = false;

            if (beyond > 0)
            {
                // One rescue per run for a near miss, so a first-timer's game doesn't end in seconds.
                if (!SaveUsed && !Condemned && beyond < 0.75f)
                {
                    SaveUsed = saved = true;
                    rel = side * MaxOffset(width, prev.Width) * 0.6f;
                    leanRel = side * 1.0f;
                }
                else
                {
                    Emit(SimEventType.Missed, side, ActiveX, ActiveY);
                    TowerAngle += side * 2f;
                    EndRun();
                    return;
                }
            }

            float overhang = Overhang(rel, width, prev.Width);
            var quality = saved ? LandQuality.Sloppy
                : overhang < 0.08f ? LandQuality.Perfect
                : overhang < 0.30f ? LandQuality.Good : LandQuality.Sloppy;

            leanRel *= ActiveSpec.Weight;
            float tierFactor = 1f + Tier * 0.15f;
            // The knock of landing off-centre; the lasting pull comes from WeighTower.
            towerVelocity += leanRel * (0.085f + Tier * 0.006f) * tierFactor * Air.Knock;

            var piece = new StackedPiece
            {
                Spec = ActiveSpec, Scale = ActiveScale, X = prev.X + rel, BaseY = TowerHeight,
                // Left hanging over an edge, a piece settles a little crooked.
                Tilt = Condemned ? Clamp(-rel * 3f, -7f, 7f) : -side * Math.Min(2.2f, Math.Max(0f, overhang - 0.06f) * 6f)
            };
            Pieces.Add(piece);
            TowerHeight += piece.Height;
            WeighTower();

            int points = saved ? 5 : ScoreLanding(quality, overhang, piece);
            if (saved) { Combo = 0; AddScore(points); }

            float worldX = piece.X + bend;
            Emit(SimEventType.Landed, points, worldX, piece.BaseY, quality);
            if (saved) Emit(SimEventType.ScaffoldSave, 0, worldX, piece.BaseY);

            ActiveSpec = null;
            Dropping = false;
            timeSlow = 0;
            TicksSinceLand = 0;
            spawnDelay = 12;

            Tier = Floors / GameRules.FloorsPerTier;
            while (Level < Level.Space && Floors >= StartOf(Level + 1)) Enter(Level + 1);
            if (!Chaos && (Floors == 30 || Floors == 60 || Floors == 100))
            {
                checkpointReady = true;
                Emit(SimEventType.Checkpoint, Floors);
            }
            UpdateSwingCurve();
        }

        void Enter(Level level)
        {
            Level = level;
            // A moment to look round, then the first gust comes soon, so the new air makes itself felt.
            hazardRest = Math.Max(hazardRest, 100);
            windTimer = Math.Min(windTimer, 60);
            if (Air.Wind == 0) { WindActive = false; windTelegraph = 0; }
            Emit(SimEventType.LevelUp, (int)level);
        }

        /// <summary>
        /// Works down from the top, comparing at every joint where the weight above sits with the middle of what
        /// holds it up. Joints lower down are better braced, so they give less.
        /// </summary>
        void WeighTower()
        {
            float mass = 0, moment = 0, load = 0, worst = 0;
            for (int i = Pieces.Count - 1, depth = 0; i >= 1 && depth < 24; i--, depth++)
            {
                StackedPiece p = Pieces[i], under = Pieces[i - 1];
                mass += p.Mass;
                moment += p.Mass * p.X;
                float left = Math.Max(p.X - p.Width / 2, under.X - under.Width / 2), right = Math.Min(p.X + p.Width / 2, under.X + under.Width / 2);
                float arm = moment / mass - (left + right) / 2, strain = arm / Math.Max(0.1f, (right - left) / 2);
                load += mass * arm * (float)Math.Exp(-depth / 5f);
                if (Math.Abs(strain) > Math.Abs(worst)) worst = strain;
            }
            Load = load * 0.045f;
            Strain = worst;
        }

        int ScoreLanding(LandQuality quality, float overhang, StackedPiece piece)
        {
            float points = Math.Max(5f, (float)Math.Round((1f - overhang) * 130f) + 10f);
            if (quality == LandQuality.Perfect) { points += 70; Combo++; Perfects++; }
            else if (quality == LandQuality.Good) points += 20;       // holds the combo
            else { Combo = 0; points = Math.Max(5f, points - 20); }
            points += Floors * 2;
            if (piece.Spec.Difficulty == Difficulty.Hard) points *= 1.35f;
            if (Combo >= 2) points *= Math.Min(5f, 1f + Combo * 0.4f);
            MaxCombo = Math.Max(MaxCombo, Combo);
            int total = Math.Max(1, (int)Math.Round(points * Mode.ScoreMultiplier));
            AddScore(total);
            return total;
        }

        void AddScore(int points)
        {
            Score += points;
            while (milestoneIndex < GameRules.ScoreMilestones.Length && Score >= GameRules.ScoreMilestones[milestoneIndex])
                Emit(SimEventType.Milestone, GameRules.ScoreMilestones[milestoneIndex++]);
            if (!PrizeWon && Score >= Mode.PrizeScore)
            {
                PrizeWon = true;
                hazardRest = Math.Max(hazardRest, 210);
                Emit(SimEventType.Prize, Mode.PrizeScore);
            }
        }

        void EndRun()
        {
            GameOver = true;
            PendingChaos = ActiveChaos = ChaosEvent.None;
            WindActive = false;
            windTelegraph = 0;
            Emit(SimEventType.GameOver, TowerAngle < 0 ? -1 : 1);
        }

        // ---- Spawning ---------------------------------------------------------------------------------

        PieceSpec PickPiece()
        {
            if (Floors < 2 && !Chaos) return Pick(GameRules.Bucket(Difficulty.Easy));
            int easy, med, hard;
            if (Chaos) { easy = 2; med = 4; hard = 4; }
            else if (Tier == 0) { easy = 5; med = 3; hard = 1; }
            else if (Tier == 1) { easy = 3; med = 4; hard = 3; }
            else { easy = 1; med = 3; hard = 5; }
            int r = rng.Next(easy + med + hard);
            return Pick(GameRules.Bucket(r < easy ? Difficulty.Easy : r < easy + med ? Difficulty.Medium : Difficulty.Hard));
        }

        void QueueNext()
        {
            var last = NextSpec;
            for (int tries = 0; tries < 6; tries++) { NextSpec = PickPiece(); if (NextSpec != last) break; }
            // No two builds alike: every piece is cut to one of five widths around its standard size.
            NextScale = Mode.PieceScale * (0.90f + rng.Next(5) * 0.05f);
        }

        void Spawn()
        {
            var spec = NextSpec;
            float scale = NextScale;
            if (checkpointReady)
            {
                // Slips in ahead of the piece already shown as next.
                checkpointReady = false;
                spec = GameRules.Piece(PieceType.Checkpoint);
                scale = Mode.PieceScale;
            }
            else if (WideReady)
            {
                // Also slips in ahead: a naturally wide piece at its largest cut.
                WideReady = false;
                var last = Pieces.Count > 0 ? Pieces[Pieces.Count - 1].Spec : null;
                do spec = Pick(GameRules.WidePieces); while (spec == NextSpec || spec == last);
                scale = Mode.PieceScale * 1.1f;
            }
            else QueueNext();
            ActiveSpec = spec;
            ActiveScale = scale;
            // Keep the phase running and kick it, so holding the button can never be a winning strategy.
            swingPhase += 0.7f + Rand(0, 3.1416f);
            float swingReach = Math.Min(SwingAmplitude, Limit);
            ActiveX = Clamp((float)Math.Sin(swingPhase) * swingReach + WindOffset, -Limit, Limit);
            swingVelocity = (float)Math.Cos(swingPhase) * swingReach * SwingRate;
            ActiveVx = swingVelocity;
            PlaceSwing();
            Emit(SimEventType.PieceSpawned, (int)spec.Type, ActiveX, ActiveY);
        }

        void UpdateSwingCurve()
        {
            int f = Floors;
            if (Condemned) { SwingSpeed = Math.Min(0.130f, 0.050f + f * 0.0018f); SwingAmplitude = Math.Min(10f, 7f + f * 0.070f); }
            else if (Chaos) { SwingSpeed = Math.Min(0.115f, 0.045f + f * 0.0016f); SwingAmplitude = Math.Min(9.5f, 6.6f + f * 0.055f); }
            else { SwingSpeed = Math.Min(0.095f, 0.034f + f * 0.0014f); SwingAmplitude = Math.Min(8.2f, 5f + f * 0.055f); }
        }

        // ---- Hazards ----------------------------------------------------------------------------------

        /// <summary>The hard modes are windy from the ground up. There is nothing to blow in space.</summary>
        float GustStrength => Level == Level.Space ? 0 : Chaos ? Math.Max(2.2f, Air.Wind) : Air.Wind;

        void StepWind()
        {
            if (windTelegraph > 0)
            {
                if (--windTelegraph == 0) { WindActive = true; windTicks = rng.Next(220, 320); }
            }
            else if (WindActive)
            {
                if (--windTicks <= 0) WindActive = false;
            }
            else if (GustStrength > 0 && --windTimer <= 0 && HazardReady)
            {
                hazardRest = 510;
                WindDirection = rng.Next(2) == 0 ? -1 : 1;
                windTelegraph = 50;
                windTimer = (Chaos ? 0.4f : 1) * Air.WindGap * Rand(0.75f, 1.25f);
                Emit(SimEventType.WindWarning, WindDirection);
            }
            float target = WindActive ? WindDirection * GustStrength : 0f;
            WindOffset += (target - WindOffset) * 0.04f;
        }

        void StepChaos()
        {
            if (!Chaos) return;
            if (chaosTicks > 0)
            {
                if (--chaosTicks == 0) ActiveChaos = ChaosEvent.None;
            }
            else if (PendingChaos != ChaosEvent.None)
            {
                if (!nearTopple && --chaosWarning <= 0) FireChaos();
            }
            else if (HazardReady && --chaosTimer <= 0)
            {
                PendingChaos = DrawChaos();
                chaosWarning = 90;
                chaosTimer = Condemned ? Rand(240, 360) : Rand(300, 480);
                Emit(SimEventType.ChaosWarning, (int)PendingChaos);
            }
        }

        /// <summary>Shuffled bag: every event appears once before any repeats.</summary>
        ChaosEvent DrawChaos()
        {
            if (chaosBag.Count == 0)
            {
                chaosBag.AddRange(new[] { ChaosEvent.Surge, ChaosEvent.Flip, ChaosEvent.Quake });
                if (Condemned) chaosBag.AddRange(new[] { ChaosEvent.GravitySpike, ChaosEvent.TiltStorm, ChaosEvent.WireSnap });
            }
            int i = rng.Next(chaosBag.Count);
            var e = chaosBag[i];
            chaosBag.RemoveAt(i);
            return e;
        }

        void FireChaos()
        {
            ActiveChaos = PendingChaos;
            PendingChaos = ChaosEvent.None;
            chaosTicks = ActiveChaos == ChaosEvent.Surge ? 240 : ActiveChaos == ChaosEvent.GravitySpike ? 180 : 60;
            hazardRest = chaosTicks + 150;
            switch (ActiveChaos)
            {
                case ChaosEvent.Flip: swingVelocity = -Math.Sign(swingVelocity) * Math.Max(Math.Abs(swingVelocity) * 1.2f, SwingAmplitude * SwingSpeed * 0.8f); break;
                case ChaosEvent.Quake:
                    towerVelocity += (rng.Next(2) == 0 ? -1 : 1) * Rand(0.25f, 0.55f);
                    break;
                case ChaosEvent.TiltStorm:
                    for (int i = Math.Max(1, Pieces.Count - 20); i < Pieces.Count; i++)
                        Pieces[i].Tilt = Clamp(Pieces[i].Tilt + Rand(-6f, 6f), -9f, 9f);
                    break;
                case ChaosEvent.WireSnap:
                    SwingAmplitude = Math.Min(13f, SwingAmplitude + Rand(2.5f, 4.5f));
                    swingVelocity += Rand(-0.9f, 0.9f) * SwingAmplitude * SwingSpeed;
                    break;
            }
            Emit(SimEventType.ChaosFired, (int)ActiveChaos);
        }

        void StepProjectiles()
        {
            if (--projectileTimer <= 0 && HazardReady && HasActive && (Chaos || Floors >= 6))
            {
                hazardRest = 210;
                warnDirection = rng.Next(2) == 0 ? -1 : 1;
                // Commit to a height now so the warning arrow always tells the truth.
                warnY = TowerHeight + SwingClearance + Rand(0.5f, 4f);
                warnTicks = 50;
                projectileTimer = Chaos ? Math.Max(60, 120 - Tier * 10) + Rand(0, 90) : Math.Max(180, 320 - Tier * 25) + Rand(0, 360);
                Emit(SimEventType.ProjectileWarning, warnDirection, 0, warnY);
            }
            if (warnTicks > 0 && --warnTicks == 0)
            {
                var p = new Projectile { Id = ++nextId, X = -warnDirection * 27f, Y = warnY, Vx = warnDirection * (0.20f + Math.Min(0.1f, Tier * 0.02f)), Phase = Rand(0, 6.28f) };
                Projectiles.Add(p);
                Emit(SimEventType.ProjectileSpawned, p.Id, p.X, p.Y);
            }
            for (int i = Projectiles.Count - 1; i >= 0; i--)
            {
                var p = Projectiles[i];
                p.Age++;
                p.X += p.Vx;
                p.Y += (float)Math.Sin(p.Age * 0.06 + p.Phase) * 0.025f;
                if (Math.Abs(p.X) > 28f)
                {
                    Projectiles.RemoveAt(i);
                    int bonus = Math.Max(1, (int)Math.Round(25 * Mode.ScoreMultiplier));
                    AddScore(bonus);
                    Emit(SimEventType.ProjectileDodged, bonus, p.X, p.Y);
                }
                else if (HasActive && !Dropping && HitsActive(p.X, p.Y, 0.7f))
                {
                    Projectiles.RemoveAt(i);
                    // Knocked the way it was travelling: a light load goes a lot further than a heavy one.
                    swingVelocity += Math.Sign(p.Vx) * SwingAmplitude * SwingSpeed * Rand(0.35f, 0.65f) / ActiveSpec.Weight;
                    Emit(SimEventType.ProjectileHit, p.Id, p.X, p.Y);
                }
            }
        }

        void StepPickups()
        {
            if (--pickupTimer <= 0 && Pickups.Count == 0 && HasActive)
            {
                int dir = rng.Next(2) == 0 ? -1 : 1;
                float y = TowerHeight + SwingClearance + Rand(0.5f, 3.5f);
                var p = new Pickup { Id = ++nextId, Type = (PowerupType)rng.Next(4), X = -dir * 24.5f, Y = y, BaseY = y, Vx = dir * 0.10f, Phase = Rand(0, 6.28f), Life = 720 };
                Pickups.Add(p);
                pickupTimer = Rand(600, 1080);
                Emit(SimEventType.PowerupSpawned, p.Id, p.X, p.Y);
            }
            for (int i = Pickups.Count - 1; i >= 0; i--)
            {
                var p = Pickups[i];
                p.X += p.Vx;
                // Rise with the tower so a quick builder can still reach it.
                float goal = Math.Max(p.BaseY, TowerHeight + SwingClearance + 1f);
                p.BaseY += (goal - p.BaseY) * 0.05f;
                p.Y = p.BaseY + (float)Math.Sin(p.Life * 0.05 + p.Phase) * 0.35f;
                if (--p.Life <= 0 || Math.Abs(p.X) > 26f) { Pickups.RemoveAt(i); continue; }
                if (HasActive && !Dropping && HitsActive(p.X, p.Y, 0.5f)) { Pickups.RemoveAt(i); Collect(p); }
            }
        }

        void Collect(Pickup p)
        {
            switch (p.Type)
            {
                case PowerupType.Wide: WideReady = true; break;
                case PowerupType.SlowMo: SlowMoTicks = 300; break;
                case PowerupType.Auto: AutoReady = true; break;
                case PowerupType.Bonus: AddScore((int)Math.Round(250 * Mode.ScoreMultiplier)); break;
            }
            Emit(SimEventType.PowerupCollected, (int)p.Type, p.X, p.Y);
        }

        /// <summary>Tests in the piece's own rotated frame, because it swings up to 9 degrees either way.</summary>
        bool HitsActive(float x, float y, float radius)
        {
            float halfH = ActiveSpec.Height / 2;
            float dx = x - ActiveX, dy = y - (ActiveY + halfH);
            double a = -ActiveTilt * Deg;
            float lx = (float)(dx * Math.Cos(a) - dy * Math.Sin(a)), ly = (float)(dx * Math.Sin(a) + dy * Math.Cos(a));
            return Math.Abs(lx) < ActiveWidth / 2 + radius && Math.Abs(ly) < halfH + radius;
        }

        // ---- Helpers ----------------------------------------------------------------------------------

        void Emit(SimEventType type, int value = 0, float x = 0, float y = 0, LandQuality quality = LandQuality.Good) =>
            Events.Add(new SimEvent { Type = type, Value = value, X = x, Y = y, Quality = quality });

        float Rand(float min, float max) => min + (float)rng.NextDouble() * (max - min);
        T Pick<T>(List<T> list) => list[rng.Next(list.Count)];
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>Plays the game with human-like timing error: the attract mode, and the balance tests.</summary>
    public sealed class BotPlayer
    {
        readonly Random rng;
        readonly float errorTicks;
        float aim;
        int fuse = -1, wait;
        float lastDx;

        /// <param name="errorTicks">Standard deviation of reaction timing, in 1/60 s ticks.</param>
        public BotPlayer(float errorTicks, int seed) { this.errorTicks = errorTicks; rng = new Random(seed); }

        public void Think(TowerSim sim)
        {
            if (!sim.HasActive || sim.Dropping || sim.GameOver) { fuse = -1; wait = 0; lastDx = 0; return; }
            if (fuse >= 0) { if (fuse-- == 0) sim.Drop(); return; }
            if (sim.AutoReady) { if (wait++ > 20) sim.Drop(); return; }   // it will fly to the centre by itself
            // Stack back against the lean, as a sensible player does.
            aim = sim.TargetX - Math.Max(-0.5f, Math.Min(0.5f, sim.Load * 0.8f));
            float dx = sim.LandingX - aim;
            float speed = Math.Abs(dx - lastDx);
            bool closing = wait++ > 12 && Math.Abs(dx) < Math.Abs(lastDx);
            lastDx = dx;
            if (!closing || speed < 0.01f) return;
            float ticksAway = Math.Abs(dx) / speed;
            if (ticksAway > 14) return;
            double gauss = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            fuse = Math.Max(0, (int)Math.Round(ticksAway - 1 + gauss * errorTicks));
        }
    }
}
