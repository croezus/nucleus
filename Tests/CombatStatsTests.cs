using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nucleus.Pure.Statistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>ST1: the books of the combat statistics.</summary>
    public class CombatStatsTests
    {
        private readonly Dictionary<StatsTable, List<string>> _out = new Dictionary<StatsTable, List<string>>();
        private readonly CombatStats _stats;
        private long _serial;

        public CombatStatsTests()
        {
            foreach (StatsTable t in Enum.GetValues(typeof(StatsTable)))
            {
                _out[t] = new List<string>();
            }
            _stats = new CombatStats((t, line) => _out[t].Add(line));
        }

        private static StatsUnit U(uint id, string type, string cls, string side, float value = 1f) =>
            new StatsUnit { Id = id, Type = type, Class = cls, Faction = side, Crew = cls == StatsClass.Aircraft ? "bot" : "ai", Value = value };

        private static readonly StatsUnit Jet = U(1, "FS-12", StatsClass.Aircraft, "Blue", 40f);
        private static readonly StatsUnit Tank = U(50, "MBT", StatsClass.Vehicle, "Red", 5f);
        private static readonly StatsUnit Truck = U(51, "Truck", StatsClass.Vehicle, "Red", 2f);
        private static readonly StatsUnit Spaag = U(60, "SPAAG", StatsClass.AaGun, "Red", 8f);

        private static MunitionRow Shot(uint id, StatsUnit target, double t = 0, string weapon = "AGM-48", StatsUnit? by = null) =>
            new MunitionRow { Time = t, Id = id, Shooter = by ?? Jet, Weapon = weapon, Target = target, Range = 7000f, Cost = 0.1f };

        private static DamageSource By(uint id) => new DamageSource { Kind = DamageKind.Munition, Id = id };

        private DamageSource GunOf(StatsUnit u, string weapon = "30mm") => new DamageSource { Kind = DamageKind.Gun, Id = u.Id, Weapon = weapon, Serial = ++_serial };

        private static Dictionary<string, string> Read(string[] columns, string line)
        {
            string[] f = line.Split(';');
            Assert.Equal(columns.Length, f.Length);
            return columns.Select((c, i) => (c, f[i])).ToDictionary(p => p.c, p => p.Item2);
        }

        private Dictionary<string, string> Munition(uint id) =>
            _out[StatsTable.Munitions].Select(l => Read(MunitionRow.Columns, l)).Single(r => r["id"] == id.ToString());

        [Fact]
        public void Damage_goes_to_the_munition_that_did_it()
        {
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnLaunch(Shot(11, Truck));
            _stats.OnDamage(By(11), Jet, Truck, 30f, 100f, 20);
            _stats.OnEnd(10, 20, 80f, true);
            _stats.OnEnd(11, 20, 1f, true);
            _stats.Tick(31);
            Assert.Equal("missed", Munition(10)["outcome"]);
            Assert.Equal("80", Munition(10)["end_dist_m"]);
            Assert.Equal("hit", Munition(11)["outcome"]);
            Assert.Equal("30", Munition(11)["dmg_target"]);
            Assert.Equal("20", Munition(11)["flight_s"]);
        }

        [Fact]
        public void Submunitions_count_for_the_bomb_and_keep_it_open()
        {
            _stats.OnLaunch(Shot(10, Tank, 0, "GBM-500LR"));
            _stats.OnLaunch(Shot(20, Tank, 30, "sub"), 10);
            _stats.OnLaunch(Shot(21, Truck, 30, "sub"), 10);
            _stats.OnEnd(10, 31, 900f, true);
            _stats.Tick(60);
            Assert.Empty(_out[StatsTable.Munitions]);
            _stats.OnDamage(By(20), Jet, Tank, 12f, 0f, 61);
            _stats.OnKilled(Tank, false, 0f, 61);
            _stats.OnEnd(20, 61, 0f, false);
            _stats.OnEnd(21, 62, 0f, true);
            _stats.OnEnd(21, 62, 0f, true);
            _stats.Tick(72);
            Dictionary<string, string> bomb = Munition(10);
            Assert.Single(_out[StatsTable.Munitions]);
            Assert.Equal("hit", bomb["outcome"]);
            Assert.Equal("2", bomb["subs"]);
            Assert.Equal("1", bomb["kills"]);
            Assert.Equal("GBM-500LR", Read(KillRow.Columns, _out[StatsTable.Kills].Single())["weapon"]);
        }

        [Fact]
        public void A_munition_shot_down_names_the_weapon_and_the_shooter()
        {
            _stats.OnLaunch(Shot(10, Tank));
            StatsUnit bomb = U(10, "PAB-80LR", StatsClass.Missile, "Blue", 0.05f);
            _stats.OnDamage(GunOf(Spaag, "35mm"), Spaag, bomb, 1000f, 1500f, 9);
            _stats.OnIntercepted(bomb, 9);
            _stats.OnEnd(10, 9, 1500f, true);
            _stats.Tick(20);
            _stats.CloseAll(20);
            Dictionary<string, string> row = Munition(10);
            Assert.Equal("intercepted", row["outcome"]);
            Assert.Equal("SPAAG", row["by"]);
            Assert.Equal("35mm", row["by_weapon"]);
            Dictionary<string, string> gun = Read(GunRow.Columns, _out[StatsTable.Guns].Single());
            Assert.Equal("1", gun["kills"]);
            Assert.Equal("missile", gun["target_class"]);
            Assert.Empty(_out[StatsTable.Kills]);
        }

        [Fact]
        public void A_sortie_counts_the_missiles_it_shot_down_apart_from_kills()
        {
            StatsUnit bomb = U(90, "TBM", StatsClass.Missile, "Red");
            _stats.OnSortie(new SortieRow { Time = 0, Unit = Jet });
            _stats.OnDamage(new DamageSource { Kind = DamageKind.Laser, Id = 1, Weapon = "LASER" }, Jet, bomb, 1000f, 9000f, 5);
            _stats.OnIntercepted(bomb, 5);
            _stats.CloseAll(6);
            Dictionary<string, string> s = Read(SortieRow.Columns, _out[StatsTable.Sorties].Single());
            Assert.Equal("1", s["shot_down"]);
            Assert.Equal("0", s["kills"]);
        }

        [Fact]
        public void An_interceptor_missile_that_downs_a_missile_is_a_hit()
        {
            StatsUnit bomb = U(10, "AGM-48", StatsClass.Missile, "Blue");
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnLaunch(Shot(12, bomb, 3, "SAM", Spaag));
            _stats.OnDamage(By(12), Spaag, bomb, 1000f, 0f, 9);
            _stats.OnIntercepted(bomb, 9);
            _stats.OnEnd(10, 9, 1500f, true);
            _stats.OnEnd(12, 9, 2f, false);
            _stats.Tick(20);
            Assert.Equal("hit", Munition(12)["outcome"]);
            Assert.Equal("SAM", Munition(10)["by_weapon"]);
        }

        [Fact]
        public void A_kill_seconds_after_the_blast_still_counts()
        {
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnDamage(By(10), Jet, Tank, 40f, 0f, 20);
            _stats.OnEnd(10, 20, 0f, true);
            _stats.Tick(25);
            Assert.Empty(_out[StatsTable.Munitions]);
            _stats.OnKilled(Tank, false, 0f, 27);
            _stats.OnKilled(Tank, false, 0f, 27.1);
            _stats.Tick(31);
            Assert.Equal("1", Munition(10)["kills"]);
            Assert.Equal("5", Munition(10)["kill_value_m"]);
            Assert.Single(_out[StatsTable.Kills]);
        }

        [Fact]
        public void Outcomes_without_damage_to_the_target()
        {
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnLaunch(Shot(11, Tank));
            _stats.OnLaunch(Shot(12, Tank));
            _stats.OnDamage(By(11), Jet, Truck, 5f, 0f, 20);
            _stats.OnEnd(10, 20, 0f, false);
            _stats.OnEnd(11, 20, 0f, true);
            _stats.CloseAll(25);
            Assert.Equal("target_gone", Munition(10)["outcome"]);
            Assert.Equal("hit_other", Munition(11)["outcome"]);
            Assert.Equal("flying", Munition(12)["outcome"]);
            Assert.Equal("", Munition(12)["flight_s"]);
            Assert.Equal("2", Munition(12)["in_flight_before"]);
        }

        [Theory]
        [InlineData(3000f, true, "lost_lock")]
        [InlineData(3000f, false, "target_gone")]
        public void A_missile_that_lost_its_target_is_not_one_whose_target_was_destroyed(float endDist, bool alive, string outcome)
        {
            StatsUnit bandit = U(70, "KR-67", StatsClass.Aircraft, "Red", 126f);
            _stats.OnLaunch(Shot(10, bandit, 184, "AAM-29"));
            Assert.Equal(70u, _stats.TargetOf(10));
            Assert.Equal(0u, _stats.TargetOf(11));
            _stats.OnEnd(10, 186, endDist, alive, lockLost: true);
            _stats.CloseAll(200);
            Assert.Equal(outcome, Munition(10)["outcome"]);
        }

        [Fact]
        public void The_summary_keeps_lost_locks_and_flights_that_never_left_apart()
        {
            _stats.OnSortie(new SortieRow { Time = 0, Unit = Jet });
            _stats.OnSortie(new SortieRow { Time = 0, Unit = U(2, "FS-12", StatsClass.Aircraft, "Blue", 40f), AirSeconds = 60 });
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnEnd(10, 5, 900f, true, lockLost: true);
            _stats.OnSortieEnd(1, SortieRow.Returned, 12);
            _stats.OnSortieEnd(2, SortieRow.Returned, 90);
            _stats.CloseAll(120);
            List<Dictionary<string, string>> rows = _out[StatsTable.Sorties].Select(l => Read(SortieRow.Columns, l)).ToList();
            Assert.Equal("not_flown", rows.Single(r => r["id"] == "1")["outcome"]);
            Assert.Equal("returned", rows.Single(r => r["id"] == "2")["outcome"]);
            string[] text = _stats.Summary.Format("t").Split('\n');
            string[] line = text.Single(l => l.Contains("FS-12")).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(new[] { "FS-12", "bot", "1", "1", "0" }, line.Take(5)); // flown, not flown, lost
            Assert.Contains(text, l => l.Contains("lost lock"));
        }

        [Theory]
        [InlineData(14f, "no_damage")]
        [InlineData(16f, "missed")]
        [InlineData(float.NaN, "missed")]
        public void Reaching_a_shelter_without_effect_is_no_miss(float endDist, string outcome)
        {
            MunitionRow shot = Shot(10, U(90, "Shelter", StatsClass.Building, "Red"));
            shot.TargetRadius = 10f;
            _stats.OnLaunch(shot);
            _stats.OnEnd(10, 100, endDist, true);
            _stats.CloseAll(101);
            Assert.Equal(outcome, Munition(10)["outcome"]);
        }

        [Fact]
        public void Lock_markers_are_no_damage_but_explain_a_crash()
        {
            StatsUnit bandit = U(70, "KR-67", StatsClass.Aircraft, "Red", 60f);
            _stats.OnLaunch(Shot(10, bandit, 0, "AAM-29"));
            _stats.OnDamage(default, Jet, bandit, 0.001f, 0f, 5);
            _stats.OnKilled(bandit, true, 40f, 8);
            _stats.OnEnd(10, 9, 300f, false);
            _stats.Tick(30);
            Assert.Equal(0, _stats.TotalDamage);
            Dictionary<string, string> kill = Read(KillRow.Columns, _out[StatsTable.Kills].Single());
            Assert.Equal("evading", kill["cause"]);
            Assert.Equal("AAM-29", kill["weapon"]);
            Assert.Equal("target_gone", Munition(10)["outcome"]);
        }

        [Fact]
        public void The_weapon_with_the_most_damage_gets_the_kill()
        {
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnDamage(GunOf(Jet), Jet, Tank, 10f, 900f, 5);
            _stats.OnDamage(GunOf(Jet), Jet, Tank, 10f, 700f, 6);
            _stats.OnDamage(By(10), Jet, Tank, 60f, 0f, 7);
            _stats.OnKilled(Tank, false, 0f, 7);
            Dictionary<string, string> kill = Read(KillRow.Columns, _out[StatsTable.Kills].Single());
            Assert.Equal("AGM-48", kill["weapon"]);
            Assert.Equal("0.75", kill["share"]);
        }

        [Fact]
        public void One_shell_on_three_parts_is_one_hit()
        {
            _stats.OnShots(Jet, "30mm", 50, 1);
            DamageSource shell = GunOf(Jet);
            _stats.OnDamage(shell, Jet, Tank, 1f, 800f, 2);
            _stats.OnDamage(shell, Jet, Tank, 1f, 800f, 2);
            _stats.OnDamage(GunOf(Jet), Jet, Tank, 1f, 600f, 3);
            _stats.CloseAll(5);
            List<Dictionary<string, string>> guns = _out[StatsTable.Guns].Select(l => Read(GunRow.Columns, l)).ToList();
            Assert.Equal("50", guns.Single(g => g["target"] == "")["rounds"]);
            Dictionary<string, string> hits = guns.Single(g => g["target"] == "MBT");
            Assert.Equal("2", hits["hits"]);
            Assert.Equal("700", hits["range_avg_m"]);
        }

        [Fact]
        public void A_sortie_waits_for_its_munitions_and_sums_them()
        {
            _stats.OnSortie(new SortieRow { Time = 0, Unit = Jet, Loadout = "AGM-48 x2", WeaponsValue = 0.2f });
            _stats.OnLaunch(Shot(10, Tank, 100));
            _stats.OnLaunch(Shot(11, Truck, 101));
            _stats.OnKilled(Jet, true, 900f, 110);
            _stats.OnSortieEnd(1, SortieRow.Out, 110);
            _stats.Tick(125);
            Assert.Empty(_out[StatsTable.Sorties]);
            _stats.OnDamage(By(10), Jet, Tank, 9f, 0f, 126);
            _stats.OnKilled(Tank, false, 0f, 126);
            _stats.OnEnd(10, 126, 0f, false);
            _stats.OnEnd(11, 126, 90f, true);
            _stats.Tick(137);
            Dictionary<string, string> s = Read(SortieRow.Columns, _out[StatsTable.Sorties].Single());
            Assert.Equal("killed", s["outcome"]);
            Assert.Equal("crash", s["cause"]);
            Assert.Equal("AGM-48 2/1/0", s["weapons"]);
            Assert.Equal("1", s["kills"]);
            Assert.Equal("40.2", s["lost_value_m"]);
        }

        [Fact]
        public void Damage_to_the_own_side_is_kept_apart()
        {
            StatsUnit own = U(80, "Truck", StatsClass.Vehicle, "Blue");
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnDamage(By(10), Jet, own, 9f, 0f, 5);
            _stats.OnKilled(own, false, 0f, 5);
            _stats.OnEnd(10, 5, 60f, true);
            _stats.Tick(16);
            Dictionary<string, string> row = Munition(10);
            Assert.Equal("missed", row["outcome"]);
            Assert.Equal("9", row["dmg_friend"]);
            Assert.Equal("0", row["kills"]);
            Assert.Equal("1", row["kills_friend"]);
        }

        [Fact]
        public void Unnamed_damage_is_counted_as_other()
        {
            _stats.OnDamage(default, Jet, Tank, 10f, 0f, 1);
            _stats.OnDamage(GunOf(Jet), Jet, Tank, 30f, 0f, 1);
            Assert.Equal(10, _stats.UnknownDamage, 3);
            Assert.Equal(40, _stats.TotalDamage, 3);
        }

        [Fact]
        public void Csv_quotes_separators_and_writes_empty_for_NaN()
        {
            var csv = new StatsCsv();
            Assert.Equal("\"a;b\";\"say \"\"x\"\"\";;1.5;", csv.Add("a;b").Add("say \"x\"").Add(double.NaN).Add(1.5).Add((string)null).Take());
            Assert.Equal("7", csv.Add(7).Take());
        }

        [Fact]
        public void The_writer_appends_and_replaces()
        {
            string dir = Path.Combine(Path.GetTempPath(), "nucleus_stats_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var w = new StatsWriter(dir))
                {
                    w.Append("a.csv", "1");
                    w.Append("a.csv", "2");
                    w.Replace("m.csv", "old");
                    w.Replace("m.csv", "new");
                }
                Assert.Equal("1\n2\n", File.ReadAllText(Path.Combine(dir, "a.csv")));
                Assert.Equal("new", File.ReadAllText(Path.Combine(dir, "m.csv")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void The_summary_lists_weapon_and_side()
        {
            _stats.OnLaunch(Shot(10, Tank));
            _stats.OnDamage(By(10), Jet, Tank, 40f, 0f, 20);
            _stats.OnKilled(Tank, false, 0f, 20);
            _stats.OnEnd(10, 20, 0f, false);
            _stats.CloseAll(40);
            Assert.Equal("Blue=1/5/0/0|Red=0/0/1/5", _stats.Summary.Factions());
            string line = _stats.Summary.Format("t").Split('\n').Single(l => l.Contains("AGM-48"));
            Assert.Contains("100", line);
        }
    }
}
