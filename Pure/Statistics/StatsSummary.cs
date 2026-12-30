using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Nucleus.Pure.Statistics
{
    /// <summary>The tables of one match for reading by eye (<c>summary.txt</c>). Tables over many matches: <c>Tools/stats.py</c>.</summary>
    public sealed class StatsSummary
    {
        public sealed class WeaponLine
        {
            public int Launched;
            public int Hit;
            public int HitOther;
            public int Intercepted;
            public int Missed;
            public int NoDamage;
            public int TargetGone;
            public int LostLock;
            public int Flying;
            public int Kills;
            public double KillValue;
            public double Cost;
        }

        public sealed class GunLine
        {
            public long Rounds;
            public int Hits;
            public int Kills;
            public double KillValue;
        }

        public sealed class AircraftLine
        {
            public int Sorties;
            public int NotFlown;
            public int Lost;
            public double LostValue;
            public int Kills;
            public double KillValue;
            public double AirSeconds;
        }

        public sealed class FactionLine
        {
            public int Kills;
            public double KillValue;
            public int Losses;
            public double LossValue;
        }

        private readonly Dictionary<(string Weapon, string Target), WeaponLine> _weapons = new Dictionary<(string, string), WeaponLine>();
        private readonly Dictionary<string, GunLine> _guns = new Dictionary<string, GunLine>();
        private readonly Dictionary<(string Weapon, string Victim), int> _intercepts = new Dictionary<(string, string), int>();
        private readonly Dictionary<(string Type, string Crew), AircraftLine> _aircraft = new Dictionary<(string, string), AircraftLine>();
        private readonly SortedDictionary<string, FactionLine> _factions = new SortedDictionary<string, FactionLine>(System.StringComparer.Ordinal);

        public void OnMunition(MunitionRow row)
        {
            WeaponLine w = Get(_weapons, (row.Weapon ?? "?", string.IsNullOrEmpty(row.Target.Class) ? "-" : row.Target.Class));
            w.Launched++;
            w.Kills += row.Kills;
            w.KillValue += row.KillValue;
            w.Cost += row.Cost;
            switch (row.Outcome)
            {
                case MunitionOutcome.Hit: w.Hit++; break;
                case MunitionOutcome.HitOther: w.HitOther++; break;
                case MunitionOutcome.Intercepted: w.Intercepted++; break;
                case MunitionOutcome.TargetGone: w.TargetGone++; break;
                case MunitionOutcome.LostLock: w.LostLock++; break;
                case MunitionOutcome.NoDamage: w.NoDamage++; break;
                case MunitionOutcome.Missed: w.Missed++; break;
                default: w.Flying++; break;
            }
        }

        public void OnGun(GunRow row)
        {
            GunLine g = Get(_guns, row.Weapon ?? "?");
            g.Rounds += row.Rounds;
            g.Hits += row.Hits;
            g.Kills += row.Kills;
            g.KillValue += row.KillValue;
        }

        public void OnIntercept(string by, string victim)
        {
            (string, string) key = (by ?? "?", victim ?? "?");
            _intercepts[key] = _intercepts.TryGetValue(key, out int n) ? n + 1 : 1;
        }

        public void OnSortie(SortieRow row)
        {
            AircraftLine a = Get(_aircraft, (row.Unit.Type ?? "?", row.Unit.Crew ?? "?"));
            if (row.Outcome == SortieRow.NotFlown)
            {
                a.NotFlown++;
            }
            else
            {
                a.Sorties++;
            }
            a.AirSeconds += row.AirSeconds;
            a.Kills += row.Kills;
            a.KillValue += row.KillValue;
            if (row.Lost)
            {
                a.Lost++;
                a.LostValue += row.Unit.Value + row.WeaponsValue;
            }
        }

        public void OnKill(KillRow kill)
        {
            if (!string.IsNullOrEmpty(kill.Victim.Faction))
            {
                FactionLine lost = Get(_factions, kill.Victim.Faction);
                lost.Losses++;
                lost.LossValue += kill.Victim.Value;
            }
            if (!string.IsNullOrEmpty(kill.Killer.Faction) && !kill.Friendly)
            {
                FactionLine won = Get(_factions, kill.Killer.Faction);
                won.Kills++;
                won.KillValue += kill.Victim.Value;
            }
        }

        /// <summary><c>faction=kills/kill value/losses/loss value</c>, joined by <c>|</c>: a field of <c>match.csv</c>.</summary>
        public string Factions()
        {
            return string.Join("|", _factions.Select(f => f.Key + "=" + f.Value.Kills + "/" + Money(f.Value.KillValue) + "/" + f.Value.Losses + "/"
                + Money(f.Value.LossValue)));
        }

        public string Format(string title)
        {
            var sb = new StringBuilder(4096);
            sb.Append(title).Append('\n');
            Table(sb, "Sides ($M)", new[] { "side", "kills", "value", "losses", "value" },
                _factions.Select(f => new[] { f.Key, N(f.Value.Kills), Money(f.Value.KillValue), N(f.Value.Losses), Money(f.Value.LossValue) }));
            Table(sb, "Missiles and bombs by target class (hit = its own target, other = other enemies only, gone = target destroyed before, lost lock = it no longer followed a living target, no dmg = reached it without effect)",
                new[] { "weapon", "target", "fired", "hit", "hit %", "other", "shot down", "shot down %", "gone", "lost lock", "no dmg", "missed", "flying", "kills", "killed $M", "cost $M" },
                _weapons.OrderBy(w => w.Key.Weapon, System.StringComparer.Ordinal).ThenByDescending(w => w.Value.Launched).Select(w => new[]
                {
                    w.Key.Weapon, w.Key.Target, N(w.Value.Launched), N(w.Value.Hit), Percent(w.Value.Hit, w.Value.Launched), N(w.Value.HitOther),
                    N(w.Value.Intercepted), Percent(w.Value.Intercepted, w.Value.Launched), N(w.Value.TargetGone), N(w.Value.LostLock), N(w.Value.NoDamage), N(w.Value.Missed),
                    N(w.Value.Flying), N(w.Value.Kills), Money(w.Value.KillValue), Money(w.Value.Cost),
                }));
            Table(sb, "Guns and lasers (a laser has no rounds; its hits are damage ticks)", new[] { "weapon", "rounds", "hits", "kills", "killed $M" },
                _guns.OrderByDescending(g => g.Value.KillValue).ThenBy(g => g.Key, System.StringComparer.Ordinal).Select(g => new[]
                {
                    g.Key, g.Value.Rounds.ToString(CultureInfo.InvariantCulture), N(g.Value.Hits), N(g.Value.Kills), Money(g.Value.KillValue),
                }));
            Table(sb, "Shot down by", new[] { "by", "munition", "count" },
                _intercepts.OrderByDescending(i => i.Value).ThenBy(i => i.Key.Weapon, System.StringComparer.Ordinal)
                    .Select(i => new[] { i.Key.Weapon, i.Key.Victim, N(i.Value) }));
            Table(sb, "Aircraft (not flown = back without leaving the ground)", new[] { "aircraft", "crew", "sorties", "not flown", "lost", "lost $M", "kills", "killed $M", "air min" },
                _aircraft.OrderByDescending(a => a.Value.Sorties).ThenBy(a => a.Key.Type, System.StringComparer.Ordinal).Select(a => new[]
                {
                    a.Key.Type, a.Key.Crew, N(a.Value.Sorties), N(a.Value.NotFlown), N(a.Value.Lost), Money(a.Value.LostValue), N(a.Value.Kills), Money(a.Value.KillValue),
                    N((int)(a.Value.AirSeconds / 60)),
                }));
            return sb.ToString();
        }

        private static void Table(StringBuilder sb, string name, string[] head, IEnumerable<string[]> rows)
        {
            List<string[]> all = rows.ToList();
            sb.Append('\n').Append(name).Append('\n');
            if (all.Count == 0)
            {
                sb.Append("  none\n");
                return;
            }
            all.Insert(0, head);
            var width = new int[head.Length];
            foreach (string[] row in all)
            {
                for (int i = 0; i < row.Length; i++)
                {
                    width[i] = System.Math.Max(width[i], row[i].Length);
                }
            }
            foreach (string[] row in all)
            {
                sb.Append(' ');
                for (int i = 0; i < row.Length; i++)
                {
                    // Text to the left, numbers to the right.
                    sb.Append(' ').Append(char.IsDigit(all[1][i].Length > 0 ? all[1][i][0] : ' ') && i > 0 ? row[i].PadLeft(width[i]) : row[i].PadRight(width[i]));
                }
                sb.Append('\n');
            }
        }

        private static TValue Get<TKey, TValue>(IDictionary<TKey, TValue> of, TKey key) where TValue : new()
        {
            if (!of.TryGetValue(key, out TValue v))
            {
                v = new TValue();
                of[key] = v;
            }
            return v;
        }

        private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static string Money(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Percent(int part, int of) => of > 0 ? (100.0 * part / of).ToString("0", CultureInfo.InvariantCulture) : "0";
    }
}
