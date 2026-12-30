using System;
using System.Collections.Generic;

namespace Radian
{
    public enum PieceType
    {
        Flat, House, Ladder, Arch, Flag, Cabin, Double, CraneArm, Sign, WaterTank, RocketPad,
        Walkway, Hoist, Container, PipeRack, LoadingBay, Checkpoint
    }
    public enum Difficulty { Easy, Medium, Hard }
    public enum GameMode { Wide, Standard, Narrow, Chaos, Condemned }
    public enum PowerupType { Wide, SlowMo, Auto, Bonus }
    public enum ChaosEvent { None, Surge, Flip, Quake, GravitySpike, TiltStorm, WireSnap }
    public enum LandQuality { Perfect, Good, Sloppy }

    public enum Level { Yard, Winds, Storm, Ice, Space }

    public sealed class LevelSpec
    {
        public readonly Level Level;
        public readonly string Name, Notice;
        /// <summary>First floor, in the calm modes. The hard modes climb faster; see ModeSpec.Climb.</summary>
        public readonly int Start;
        /// <summary>How far a gust carries the load, and the typical ticks between gusts. No wind at 0.</summary>
        public readonly float Wind, WindGap;
        /// <summary>On ice a load keeps going: ticks of its sideways speed, plus this share of how far off-centre it is.</summary>
        public readonly float Glide, Slip;
        /// <summary>All relative to the ground: fall, how hard weight pulls the tower over, how far a landing shoves it, crane speed.</summary>
        public readonly float Gravity, Weight, Knock, Swing;
        public LevelSpec(Level level, string name, string notice, int start, float wind = 0, float windGap = 1000, float glide = 0, float slip = 0,
            float gravity = 1, float weight = 1, float knock = 1, float swing = 1)
        { Level = level; Name = name; Notice = notice; Start = start; Wind = wind; WindGap = windGap; Glide = glide; Slip = slip; Gravity = gravity; Weight = weight; Knock = knock; Swing = swing; }
    }

    public sealed class PieceSpec
    {
        public readonly PieceType Type;
        public readonly float Width, Height;
        public readonly Difficulty Difficulty;
        /// <summary>How hard this piece pushes the tower when it lands off-centre. A mid-sized bay is 1.</summary>
        public readonly float Weight;
        public PieceSpec(PieceType type, float width, float height, Difficulty difficulty)
        { Type = type; Width = width; Height = height; Difficulty = difficulty; Weight = Math.Max(0.65f, Math.Min(1.5f, 0.45f + width * height / 36f)); }
    }

    public sealed class ModeSpec
    {
        public readonly GameMode Mode;
        public readonly string Label, Blurb;
        /// <summary>Width of the foundation the tower starts on.</summary>
        public readonly float BaseScale;
        /// <summary>Width of every later piece. Gentler than BaseScale so the mode stays playable.</summary>
        public readonly float PieceScale;
        public readonly float ScoreMultiplier;
        public readonly int Stars, PrizeScore;
        /// <summary>Share of the swing's sideways speed that a load keeps when it is released.</summary>
        public readonly float Carry;
        /// <summary>How soon the levels come, as a share of the usual floors. Hard modes get there in fewer.</summary>
        public readonly float Climb;
        public ModeSpec(GameMode mode, string label, string blurb, float baseScale, float pieceScale, float mult, int stars, int prize, float carry, float climb = 1)
        { Mode = mode; Label = label; Blurb = blurb; BaseScale = baseScale; PieceScale = pieceScale; ScoreMultiplier = mult; Stars = stars; PrizeScore = prize; Carry = carry; Climb = climb; }
    }

    public static class GameRules
    {
        public const float TickRate = 60f;
        public const int FloorsPerTier = 15;

        /// <summary>Indexed by PieceType. Sizes are metres and must match the Blender models exactly.</summary>
        public static readonly PieceSpec[] Pieces =
        {
            new PieceSpec(PieceType.Flat,        5.2f, 2.0f, Difficulty.Easy),
            new PieceSpec(PieceType.House,       5.0f, 5.2f, Difficulty.Easy),
            new PieceSpec(PieceType.Ladder,      2.8f, 6.6f, Difficulty.Hard),
            new PieceSpec(PieceType.Arch,        7.2f, 4.6f, Difficulty.Medium),
            new PieceSpec(PieceType.Flag,        2.4f, 5.6f, Difficulty.Hard),
            new PieceSpec(PieceType.Cabin,       6.4f, 3.6f, Difficulty.Easy),
            new PieceSpec(PieceType.Double,      4.4f, 6.0f, Difficulty.Medium),
            new PieceSpec(PieceType.CraneArm,    3.6f, 7.0f, Difficulty.Hard),
            new PieceSpec(PieceType.Sign,        7.8f, 4.0f, Difficulty.Medium),
            new PieceSpec(PieceType.WaterTank,   3.4f, 4.8f, Difficulty.Medium),
            new PieceSpec(PieceType.RocketPad,   3.2f, 7.2f, Difficulty.Hard),
            new PieceSpec(PieceType.Walkway,     8.4f, 1.5f, Difficulty.Easy),
            new PieceSpec(PieceType.Hoist,       2.2f, 3.2f, Difficulty.Hard),
            new PieceSpec(PieceType.Container,   3.6f, 2.7f, Difficulty.Medium),
            new PieceSpec(PieceType.PipeRack,    6.0f, 2.8f, Difficulty.Easy),
            new PieceSpec(PieceType.LoadingBay,  5.8f, 6.4f, Difficulty.Medium),
            new PieceSpec(PieceType.Checkpoint,  10.56f, 2.5f, Difficulty.Easy),
        };

        /// <summary>Prize scores are set so about one average player in ten gets there; a test checks it.</summary>
        public static readonly ModeSpec[] Modes =
        {
            new ModeSpec(GameMode.Wide,      "WIDE",      "Friendly start",     1.35f, 1.15f, 0.7f, 1, 7000, 0.12f),
            new ModeSpec(GameMode.Standard,  "STANDARD",  "The classic build",  1.00f, 1.00f, 1.0f, 2, 7500, 0.18f),
            new ModeSpec(GameMode.Narrow,    "NARROW",    "Slim and unforgiving", 0.65f, 0.85f, 2.0f, 3, 11000, 0.22f),
            new ModeSpec(GameMode.Chaos,     "CHAOS",     "Quakes, flips, surges", 0.55f, 0.80f, 3.5f, 4, 5000, 0.26f, 0.5f),
            new ModeSpec(GameMode.Condemned, "CONDEMNED", "Gravity wants you",  0.45f, 0.72f, 5.0f, 5, 3000, 0.38f, 0.35f),
        };

        /// <summary>
        /// The climb. Each level has its own air, and the numbers here are all that makes it play differently.
        /// An average visitor sees the ice in Standard; space is for the good ones.
        /// </summary>
        public static readonly LevelSpec[] Levels =
        {
            new LevelSpec(Level.Yard,  "THE YARD",    "Steady as she goes",                       0),
            new LevelSpec(Level.Winds, "HIGH WINDS",  "Gusts push the load off line",             6,  wind: 2.2f, windGap: 1000),
            new LevelSpec(Level.Storm, "STORM FRONT", "Stronger gusts, and more of them",         12, wind: 3.3f, windGap: 560),
            new LevelSpec(Level.Ice,   "ICE LINE",    "Frozen decks: loads slide when they land", 17, wind: 2.4f, windGap: 1000, glide: 4f, slip: 0.12f),
            new LevelSpec(Level.Space, "SPACE",       "No wind, low gravity: everything floats",  24, gravity: 0.3f, weight: 0.5f, knock: 1.1f, swing: 0.75f),
        };

        public static readonly int[] ScoreMilestones = { 2500, 5000, 10000, 25000, 50000, 100000, 250000, 500000 };

        static readonly Dictionary<Difficulty, List<PieceSpec>> ByDifficulty = BuildBuckets();

        static Dictionary<Difficulty, List<PieceSpec>> BuildBuckets()
        {
            var d = new Dictionary<Difficulty, List<PieceSpec>>
            {
                { Difficulty.Easy, new List<PieceSpec>() }, { Difficulty.Medium, new List<PieceSpec>() }, { Difficulty.Hard, new List<PieceSpec>() }
            };
            foreach (var p in Pieces) if (p.Type != PieceType.Checkpoint) d[p.Difficulty].Add(p);
            return d;
        }

        /// <summary>What the width power-up can send.</summary>
        public static readonly List<PieceSpec> WidePieces = new List<PieceSpec>(Array.FindAll(Pieces, p => p.Width >= 6 && p.Type != PieceType.Checkpoint));

        public static PieceSpec Piece(PieceType t) => Pieces[(int)t];
        public static ModeSpec Mode(GameMode m) => Modes[(int)m];
        public static List<PieceSpec> Bucket(Difficulty d) => ByDifficulty[d];
        public static LevelSpec LevelOf(Level l) => Levels[(int)l];
    }
}
