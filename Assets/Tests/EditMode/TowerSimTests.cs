using System;
using System.Linq;
using NUnit.Framework;

namespace Radian.Tests
{
    public class TowerSimTests
    {
        static void Run(TowerSim sim, BotPlayer bot, int maxTicks, Action<SimEvent> onEvent = null)
        {
            for (int i = 0; i < maxTicks && !sim.GameOver; i++)
            {
                bot?.Think(sim);
                sim.Step();
                if (onEvent != null) foreach (var e in sim.Events) onEvent(e);
                sim.Events.Clear();
            }
        }

        static int MedianFloors(GameMode mode, float error)
        {
            var floors = Enumerable.Range(0, 60).Select(i =>
            {
                var sim = new TowerSim(mode, i);
                Run(sim, new BotPlayer(error, i + 500), 60 * 300);
                return sim.Floors;
            }).OrderBy(f => f).ToArray();
            return floors[floors.Length / 2];
        }

        [Test]
        public void Overhang_is_zero_when_centred_whatever_the_widths()
        {
            Assert.AreEqual(0f, TowerSim.Overhang(0, 4.4f, 4.4f), 1e-5f);
            Assert.AreEqual(0f, TowerSim.Overhang(0, 4.6f, 3.8f), 1e-5f, "wider piece on a narrower one can still be perfect");
            Assert.AreEqual(0f, TowerSim.Overhang(0, 2.2f, 8.4f), 1e-5f);
            Assert.AreEqual(0.5f, TowerSim.Overhang(2.2f, 4.4f, 4.4f), 1e-5f);
            Assert.Greater(TowerSim.Overhang(2.5f, 2.2f, 8.4f), 0.3f, "well off-centre on a wide deck is not a clean drop");
            Assert.AreEqual(1f, TowerSim.Overhang(9f, 4.4f, 4.4f), 1e-5f);
        }

        [Test]
        public void Wide_piece_tips_off_a_narrow_one_before_contact_is_lost()
        {
            float limit = TowerSim.MaxOffset(8.4f, 2.2f);
            Assert.Less(limit, (8.4f + 2.2f) / 2 - 1);
            Assert.Greater(limit, 1.1f, "its weight may pass the edge a little");
        }

        [Test]
        public void Every_piece_type_has_its_own_size()
        {
            var pieces = GameRules.Pieces;
            for (int i = 0; i < pieces.Length; i++) Assert.AreEqual((PieceType)i, pieces[i].Type, "table order");
            foreach (var a in pieces) foreach (var b in pieces)
                if (a != b) Assert.Greater(Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height), 0.5f, a.Type + " and " + b.Type + " are too alike");
            Assert.Greater(pieces.Max(p => p.Width) / pieces.Min(p => p.Width), 3f);
            Assert.Greater(pieces.Max(p => p.Height) / pieces.Min(p => p.Height), 3f);
        }

        [Test]
        public void A_run_shows_real_variety()
        {
            var sim = new TowerSim(GameMode.Standard, 8);
            Run(sim, new BotPlayer(1.5f, 8), 60 * 60);
            Assert.GreaterOrEqual(sim.Pieces.Select(p => p.Spec.Type).Distinct().Count(), 9);
            for (int i = 2; i < sim.Pieces.Count; i++)
                if (sim.Pieces[i].Spec.Type != PieceType.Checkpoint && sim.Pieces[i].Spec == sim.Pieces[i - 1].Spec) Assert.Fail("same piece twice in a row");
        }

        [Test]
        public void Width_powerup_sends_a_naturally_wide_piece()
        {
            int sent = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var sim = new TowerSim(GameMode.Standard, seed);
                bool ready = false;
                Run(sim, new BotPlayer(1.5f, seed), 60 * 60, e =>
                {
                    if (e.Type == SimEventType.PieceSpawned)
                    {
                        Assert.LessOrEqual(sim.ActiveScale, 1.101f, "no piece is stretched out of shape");
                        if (ready && !sim.WideReady) { sent++; Assert.GreaterOrEqual(sim.ActiveSpec.Width, 6f); }
                    }
                    ready = sim.WideReady;
                });
            }
            Assert.Greater(sent, 0, "the bots never collected one, so nothing was tested");
        }

        [Test]
        public void Same_seed_gives_the_same_game()
        {
            var a = new TowerSim(GameMode.Chaos, 42); var b = new TowerSim(GameMode.Chaos, 42);
            Run(a, new BotPlayer(2, 1), 3000); Run(b, new BotPlayer(2, 1), 3000);
            Assert.AreEqual(a.Score, b.Score);
            Assert.AreEqual(a.Tick, b.Tick);
            Assert.AreEqual(a.TowerAngle, b.TowerAngle);
        }

        [Test]
        public void Idle_tower_never_falls_in_calm_modes([Values(GameMode.Wide, GameMode.Standard, GameMode.Narrow)] GameMode mode)
        {
            var sim = new TowerSim(mode, 5);
            Run(sim, null, 60 * 120);
            Assert.IsFalse(sim.GameOver);
        }

        [Test]
        public void Dropping_at_random_moments_never_builds_a_tall_tower()
        {
            // "Hold the button down" must not be a winning strategy.
            var floors = Enumerable.Range(0, 60).Select(seed =>
            {
                var sim = new TowerSim(GameMode.Standard, seed);
                for (int i = 0; i < 60 * 60 && !sim.GameOver; i++) { sim.Drop(); sim.Step(); sim.Events.Clear(); }
                return sim.Floors;
            }).OrderBy(f => f).ToArray();
            Assert.Less(floors[30], 6);
        }

        [Test]
        public void Better_timing_builds_higher([Values] GameMode mode) =>
            Assert.Greater(MedianFloors(mode, 1.5f), MedianFloors(mode, 8f));

        [Test]
        public void Casual_player_gets_a_real_game_in_standard() =>
            Assert.That(MedianFloors(GameMode.Standard, 8f), Is.InRange(12, 40));

        [Test]
        public void About_one_average_player_in_ten_wins_a_prize([Values] GameMode mode)
        {
            const int runs = 600;
            int won = Enumerable.Range(1, runs).Count(i =>
            {
                var sim = new TowerSim(mode, i);
                Run(sim, new BotPlayer(8, i + 500), 60 * 300);
                return sim.PrizeWon;
            });
            Assert.That(won * 100f / runs, Is.InRange(5f, 16f), "percent of runs that reach the prize score");
        }

        [Test]
        public void Every_floor_sits_exactly_on_the_one_below()
        {
            var sim = new TowerSim(GameMode.Standard, 3);
            Run(sim, new BotPlayer(2, 3), 60 * 60);
            for (int i = 1; i < sim.Pieces.Count; i++)
            {
                var lower = sim.Pieces[i - 1]; var upper = sim.Pieces[i];
                Assert.AreEqual(lower.BaseY + lower.Height, upper.BaseY, 1e-2f);
                Assert.Less(Math.Abs(upper.X - lower.X), (upper.Width + lower.Width) / 2, "no stacking on air");
            }
            Assert.AreEqual(sim.Pieces.Count - 1, sim.Floors);
        }

        [Test]
        public void One_shot_events_fire_at_most_once_per_run([Values] GameMode mode)
        {
            for (int seed = 0; seed < 25; seed++)
            {
                int over = 0, prize = 0, saves = 0;
                var sim = new TowerSim(mode, seed);
                Run(sim, new BotPlayer(3, seed), 60 * 300, e =>
                {
                    if (e.Type == SimEventType.GameOver) over++;
                    if (e.Type == SimEventType.Prize) prize++;
                    if (e.Type == SimEventType.ScaffoldSave) saves++;
                });
                Assert.AreEqual(sim.GameOver ? 1 : 0, over);
                Assert.LessOrEqual(prize, 1);
                Assert.LessOrEqual(saves, mode == GameMode.Condemned ? 0 : 1);
            }
        }

        /// <summary>Waits for the swing to pass a point, then drops, and reports where the load was predicted to land.</summary>
        static float DropNear(TowerSim sim, float offset)
        {
            float last = float.NaN;
            for (int i = 0; i < 3000; i++)
            {
                float gap = sim.HasActive && !sim.Dropping ? sim.LandingX - sim.TargetX - offset : float.NaN;
                if (!float.IsNaN(last) && !float.IsNaN(gap) && last * gap <= 0 && Math.Abs(gap) < 0.3f) break;
                last = gap;
                sim.Step(); sim.Events.Clear();
            }
            float predicted = sim.LandingX;
            int floors = sim.Floors;
            Assert.IsTrue(sim.Drop());
            for (int i = 0; i < 120 && sim.Floors == floors && !sim.GameOver; i++) { sim.Step(); }
            sim.Events.Clear();
            return predicted;
        }

        [Test]
        public void Load_lands_exactly_where_the_guide_says([Values] GameMode mode)
        {
            for (int seed = 0; seed < 12; seed++)
            {
                var sim = new TowerSim(mode, seed);
                float predicted = DropNear(sim, 0);
                Assert.AreEqual(1, sim.Floors);
                Assert.AreEqual(predicted, sim.Pieces[1].X, 0.05f, "seed " + seed);
            }
        }

        /// <summary>A run taken straight to one level, on a few floors that are already built.</summary>
        static TowerSim At(Level level, int seed, GameMode mode = GameMode.Standard)
        {
            var sim = new TowerSim(mode, seed);
            sim.SkipTo(level);
            return sim;
        }

        [Test]
        public void Levels_come_in_order_at_their_floors([Values] GameMode mode)
        {
            bool space = false;
            for (int seed = 0; seed < 60; seed++)
            {
                var sim = new TowerSim(mode, seed);
                var last = Level.Yard;
                Run(sim, new BotPlayer(1, seed), 60 * 300, e =>
                {
                    if (e.Type != SimEventType.LevelUp) return;
                    Assert.AreEqual(last + 1, (Level)e.Value, "a level was skipped");
                    last = (Level)e.Value;
                    Assert.AreEqual(sim.StartOf(last), sim.Floors);
                    Assert.AreEqual((float)last, sim.Climb, 0.01f);
                });
                Assert.AreEqual(last, sim.Level);
                space |= last == Level.Space;
            }
            Assert.IsTrue(space || mode == GameMode.Condemned, "nobody got to space, even with perfect timing");
        }

        [Test]
        public void Average_players_see_the_ice_and_some_reach_space()
        {
            var reached = Enumerable.Range(0, 300).Select(seed => { var sim = new TowerSim(GameMode.Standard, seed); Run(sim, new BotPlayer(8, seed + 500), 60 * 300); return sim.Level; }).ToArray();
            Assert.Greater(reached.Count(l => l >= Level.Ice), 150);
            Assert.That(reached.Count(l => l == Level.Space), Is.InRange(30, 100));
        }

        [Test]
        public void Each_level_up_to_the_ice_blows_as_hard_as_it_says([Values] Level level)
        {
            var sim = At(level, 3);
            float most = 0;
            for (int i = 0; i < 60 * 60; i++) { sim.Step(); sim.Events.Clear(); most = Math.Max(most, Math.Abs(sim.WindOffset)); }
            Assert.AreEqual(GameRules.LevelOf(level).Wind, most, 0.1f);
        }

        [Test]
        public void Storm_is_the_windiest_and_only_ice_is_slippery()
        {
            foreach (var l in GameRules.Levels)
            {
                Assert.AreEqual(l.Level == Level.Ice, l.Glide > 0 && l.Slip > 0);
                if (l.Level != Level.Storm) Assert.Less(l.Wind, GameRules.LevelOf(Level.Storm).Wind);
            }
        }

        [Test]
        public void Ice_makes_a_load_slide_to_where_the_guide_said()
        {
            int slides = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                var sim = At(Level.Ice, seed);
                float predicted = DropNear(sim, 0.8f);
                Assert.AreEqual(1, sim.Floors);
                Assert.AreEqual(predicted, sim.Pieces[1].X, 0.08f, "seed " + seed);

                sim = At(Level.Ice, seed);
                for (int i = 0; i < 40; i++) sim.Step();
                sim.Events.Clear();
                sim.Drop();
                for (int i = 0; i < 90 && sim.Floors == 0 && !sim.GameOver; i++)
                {
                    sim.Step();
                    foreach (var e in sim.Events) if (e.Type == SimEventType.Slid) { slides++; Assert.IsTrue(sim.Sliding); }
                    if (sim.Sliding) Assert.AreEqual(sim.TowerHeight, sim.ActiveY, 1e-4f, "it stays on the deck");
                    sim.Events.Clear();
                }
                Assert.IsFalse(sim.Sliding);
            }
            Assert.Greater(slides, 5);
        }

        [Test]
        public void Loads_fall_slowly_in_space()
        {
            int Ticks(Level level)
            {
                var sim = At(level, 6);
                for (int i = 0; i < 20; i++) sim.Step();
                sim.Drop();
                int n = 0;
                while (sim.Dropping && n < 300) { sim.Step(); n++; }
                return n;
            }
            Assert.Greater(Ticks(Level.Space), Ticks(Level.Yard) * 1.6f);
        }

        [Test]
        public void Released_load_keeps_some_of_its_swing()
        {
            var sim = new TowerSim(GameMode.Standard, 4);
            for (int i = 0; i < 600 && Math.Abs(sim.ActiveVx) < 0.12f; i++) sim.Step();
            float from = sim.ActiveX, speed = sim.ActiveVx;
            sim.Drop();
            for (int i = 0; i < 10; i++) sim.Step();
            Assert.Greater((sim.ActiveX - from) * Math.Sign(speed), 0.05f);
        }

        [Test]
        public void Overhang_pulls_its_own_way_and_stacking_back_eases_it()
        {
            for (int seed = 0; seed < 10; seed++)
            {
                var sim = new TowerSim(GameMode.Wide, seed);
                DropNear(sim, 0); DropNear(sim, 1.1f);
                float leaning = sim.Load;
                Assert.Greater(leaning, 0, "seed " + seed);
                DropNear(sim, -1.1f);
                Assert.Less(sim.Load, leaning, "seed " + seed);
            }
        }

        [Test]
        public void Swing_stays_inside_the_screen([Values] GameMode mode)
        {
            for (int seed = 0; seed < 8; seed++)
            {
                var sim = new TowerSim(mode, seed) { SwingLimit = 9 };
                Run(sim, new BotPlayer(3, seed), 60 * 60, null);
                sim = new TowerSim(mode, seed) { SwingLimit = 9 };
                for (int i = 0; i < 3600 && !sim.GameOver; i++)
                {
                    sim.Step(); sim.Events.Clear();
                    Assert.LessOrEqual(Math.Abs(sim.ActiveX) + sim.ActiveWidth / 2, 9.01f);
                }
            }
        }

        [Test]
        public void Crane_never_stalls([Values] GameMode mode)
        {
            var sim = new TowerSim(mode, 2);
            int crossings = 0; float last = sim.ActiveX;
            for (int i = 0; i < 3600 && !sim.GameOver; i++)
            {
                sim.Step(); sim.Events.Clear();
                if ((sim.ActiveX - sim.WindOffset) * last < 0) crossings++;
                last = sim.ActiveX - sim.WindOffset;
            }
            Assert.Greater(crossings, 20);
        }

        [Test]
        public void Both_misses_and_topples_end_runs()
        {
            int misses = 0, runs = 150;
            for (int seed = 0; seed < runs; seed++)
            {
                bool missed = false;
                Run(new TowerSim(GameMode.Standard, seed), new BotPlayer(4, seed), 60 * 300, e => missed |= e.Type == SimEventType.Missed);
                if (missed) misses++;
            }
            Assert.That(misses, Is.InRange(runs * 25 / 100, runs * 80 / 100));
        }

        [Test]
        public void Finished_run_is_frozen()
        {
            var sim = new TowerSim(GameMode.Condemned, 1);
            Run(sim, new BotPlayer(12, 1), 60 * 300);
            Assert.IsTrue(sim.GameOver);
            int tick = sim.Tick, score = sim.Score;
            sim.Drop(); sim.Step();
            Assert.AreEqual(tick, sim.Tick);
            Assert.AreEqual(score, sim.Score);
        }
    }
}
