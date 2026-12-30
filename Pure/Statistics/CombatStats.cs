using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Statistics
{
    /// <summary>
    /// The books of one match: which munition, gun or laser did which damage, how each munition ended, what each aircraft achieved.
    /// The game side reports launches, damage, kills and ends; finished rows leave through the sink as CSV lines.
    /// Vanilla credits damage to the shooter only, so the weapon comes with each report (<see cref="DamageSource"/>).
    /// </summary>
    public sealed class CombatStats
    {
        /// <summary>A munition's row waits this long after its end: units it damaged may still go down.</summary>
        public const double CloseSeconds = 10;

        /// <summary>Vanilla marks a lock (0.001) and jamming (0.01) as "damage" to pay the shooter for a crash: not damage.</summary>
        public const float MarkerDamage = 0.0101f;

        public const string OtherWeapon = "other";

        private struct Share
        {
            public DamageSource Source;
            public StatsUnit Dealer;
            public double Amount;
            public float Range;
        }

        private sealed class Ledger
        {
            public readonly List<Share> Shares = new List<Share>(4);
            public double Total;
            public double LastAt;
            public StatsUnit Hunter;
            public double HuntedAt = double.NegativeInfinity;
        }

        private struct GunKey : IEquatable<GunKey>
        {
            public uint Shooter;
            public string Weapon;
            public string Target;

            public bool Equals(GunKey o) => Shooter == o.Shooter && Weapon == o.Weapon && Target == o.Target;

            public override bool Equals(object o) => o is GunKey k && Equals(k);

            public override int GetHashCode() => ((int)Shooter * 397) ^ (Weapon ?? "").GetHashCode() ^ ((Target ?? "").GetHashCode() * 31);
        }

        private readonly Action<StatsTable, string> _sink;
        private readonly StatsCsv _csv = new StatsCsv();
        private readonly Dictionary<uint, MunitionRow> _munitions = new Dictionary<uint, MunitionRow>();
        private readonly List<MunitionRow> _open = new List<MunitionRow>();
        /// <summary>Submunition id → the munition that carried it.</summary>
        private readonly Dictionary<uint, uint> _parents = new Dictionary<uint, uint>();
        private readonly HashSet<uint> _subsEnded = new HashSet<uint>();
        private readonly Dictionary<GunKey, GunRow> _guns = new Dictionary<GunKey, GunRow>();
        private readonly Dictionary<uint, Ledger> _damage = new Dictionary<uint, Ledger>();
        private readonly HashSet<uint> _killed = new HashSet<uint>();
        private readonly Dictionary<uint, SortieRow> _sorties = new Dictionary<uint, SortieRow>();
        private readonly List<uint> _done = new List<uint>();

        public CombatStats(Action<StatsTable, string> sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        public readonly StatsSummary Summary = new StatsSummary();

        public int OpenMunitions => _open.Count;

        /// <summary>Damage from a source the mod could not name, and all damage: how complete the books are.</summary>
        public double UnknownDamage { get; private set; }

        public double TotalDamage { get; private set; }

        /// <summary>A missile or bomb appears. <paramref name="parentId"/> = the munition that released it, 0 = none.</summary>
        public void OnLaunch(MunitionRow row, uint parentId = 0)
        {
            if (row == null || _munitions.ContainsKey(row.Id) || _parents.ContainsKey(row.Id))
            {
                return;
            }
            MunitionRow root = parentId != 0 ? Root(parentId) : null;
            if (root != null)
            {
                _parents[row.Id] = root.Id;
                root.Subs++;
                root.SubsOpen++;
                root.LastEvent = row.Time;
                return;
            }
            if (row.Target.Id != 0)
            {
                foreach (MunitionRow other in _open)
                {
                    if (!other.Ended && other.Target.Id == row.Target.Id && other.Shooter.Faction == row.Shooter.Faction)
                    {
                        row.InFlightBefore++;
                    }
                }
            }
            row.LastEvent = row.Time;
            _munitions[row.Id] = row;
            _open.Add(row);
            if (_sorties.TryGetValue(row.Shooter.Id, out SortieRow sortie))
            {
                sortie.Use(row.Weapon, 1, 0, 0);
                sortie.OpenMunitions++;
            }
        }

        /// <summary>The unit an open munition was fired at; 0 = none or unknown.</summary>
        public uint TargetOf(uint id) => _munitions.TryGetValue(id, out MunitionRow row) ? row.Target.Id : 0;

        /// <summary>
        /// The munition detonated or is gone. Only the first report counts. Distance and <paramref name="targetAlive"/> are those of the unit it
        /// was fired at, also when it follows that one no longer (<paramref name="lockLost"/>).
        /// </summary>
        public void OnEnd(uint id, double now, float distToTarget, bool targetAlive, bool lockLost = false)
        {
            if (_parents.TryGetValue(id, out uint parent))
            {
                if (_subsEnded.Add(id) && _munitions.TryGetValue(parent, out MunitionRow root))
                {
                    root.SubsOpen--;
                    root.LastEvent = now;
                }
                return;
            }
            if (!_munitions.TryGetValue(id, out MunitionRow row) || row.Ended)
            {
                return;
            }
            row.EndTime = now;
            row.LastEvent = now;
            row.EndDist = distToTarget;
            row.TargetAliveAtEnd = targetAlive;
            row.LockLost = lockLost;
        }

        public void OnShots(in StatsUnit shooter, string weapon, int rounds, double now)
        {
            Gun(shooter, weapon, DamageKind.Gun, null, null, now).Rounds += rounds;
            if (_sorties.TryGetValue(shooter.Id, out SortieRow sortie))
            {
                sortie.Rounds += rounds;
            }
        }

        /// <summary>Damage to a unit (a munition counts as one). <paramref name="range"/> = shooter to victim now.</summary>
        public void OnDamage(in DamageSource source, in StatsUnit dealer, in StatsUnit victim, float amount, float range, double now)
        {
            if (dealer.Id == 0 || dealer.Id == victim.Id || !(amount > 0f))
            {
                return;
            }
            Ledger ledger = LedgerOf(victim.Id);
            if (amount <= MarkerDamage)
            {
                ledger.Hunter = dealer;
                ledger.HuntedAt = now;
                return;
            }
            DamageSource src = source;
            MunitionRow row = src.Kind == DamageKind.Munition ? Root(src.Id) : null;
            if (row != null)
            {
                src.Id = row.Id; // submunitions count for the bomb
                src.Weapon = row.Weapon;
                range = row.Range;
            }
            bool friendly = Friendly(dealer, victim);
            TotalDamage += amount;
            if (src.Kind == DamageKind.Unknown)
            {
                src.Weapon = OtherWeapon;
                UnknownDamage += amount;
            }
            Book(ledger, src, dealer, amount, range, now);
            if (row != null)
            {
                row.UnitsHit.Add(victim.Id);
                row.LastEvent = now;
                if (friendly)
                {
                    row.DamageFriend += amount;
                }
                else if (victim.Id == row.Target.Id)
                {
                    row.DamageTarget += amount;
                }
                else
                {
                    row.DamageOther += amount;
                }
                return;
            }
            if (src.Kind != DamageKind.Gun && src.Kind != DamageKind.Laser)
            {
                return;
            }
            GunRow gun = Gun(dealer, src.Weapon, src.Kind, victim.Type, victim.Class, now);
            gun.Damage += amount;
            if (gun.LastSerial != src.Serial)
            {
                gun.LastSerial = src.Serial;
                gun.Hits++;
                gun.RangeSum += float.IsNaN(range) ? 0f : range;
                if (src.Kind == DamageKind.Gun && _sorties.TryGetValue(dealer.Id, out SortieRow sortie))
                {
                    sortie.GunHits++;
                }
            }
        }

        /// <summary>A missile or bomb was shot down. The damage report came first, so the books know by what.</summary>
        public void OnIntercepted(in StatsUnit munition, double now)
        {
            if (!_killed.Add(munition.Id))
            {
                return;
            }
            bool sub = _parents.ContainsKey(munition.Id);
            MunitionRow row = Root(munition.Id);
            bool known = TopShare(munition.Id, out Share top, out _);
            if (row != null)
            {
                row.LastEvent = now;
                if (sub)
                {
                    row.SubsLost++;
                }
                else
                {
                    row.Intercepted = true;
                    row.By = known ? top.Dealer.Type : null;
                    row.ByWeapon = known ? top.Source.Weapon : null;
                }
            }
            if (known)
            {
                Credit(top, munition, false);
                if (!sub)
                {
                    Summary.OnIntercept(top.Source.Weapon, munition.Type);
                }
            }
            _damage.Remove(munition.Id);
        }

        /// <summary>A unit other than a munition was destroyed. Vanilla may report it twice; the first one counts.</summary>
        public void OnKilled(in StatsUnit victim, bool inAir, float alt, double now)
        {
            if (!_killed.Add(victim.Id))
            {
                return;
            }
            var kill = new KillRow { Time = now, Victim = victim, InAir = inAir, Alt = alt };
            if (TopShare(victim.Id, out Share top, out double total))
            {
                kill.Cause = KillRow.CauseWeapon;
                kill.Killer = top.Dealer;
                kill.Weapon = top.Source.Weapon;
                kill.Range = top.Range;
                kill.Share = top.Amount / total;
                kill.SinceHit = now - _damage[victim.Id].LastAt;
                kill.Friendly = Friendly(top.Dealer, victim);
                Credit(top, victim, kill.Friendly);
            }
            else if (_damage.TryGetValue(victim.Id, out Ledger ledger) && !double.IsNegativeInfinity(ledger.HuntedAt))
            {
                kill.Cause = KillRow.CauseEvading;
                kill.Killer = ledger.Hunter;
                kill.SinceHit = now - ledger.HuntedAt;
                kill.Friendly = Friendly(ledger.Hunter, victim);
                MunitionRow chaser = LatestAt(ledger.Hunter.Id, victim.Id);
                if (chaser != null)
                {
                    kill.Weapon = chaser.Weapon;
                    kill.Range = chaser.Range;
                }
            }
            _damage.Remove(victim.Id);
            if (_sorties.TryGetValue(victim.Id, out SortieRow sortie))
            {
                sortie.Outcome = SortieRow.Killed;
                sortie.Cause = kill.Cause;
                sortie.KillerType = kill.Killer.Type;
                sortie.KillerWeapon = kill.Weapon;
            }
            Summary.OnKill(kill);
            _sink(StatsTable.Kills, kill.ToCsv(_csv));
        }

        public void OnSortie(SortieRow row)
        {
            if (row != null && !_sorties.ContainsKey(row.Unit.Id))
            {
                _sorties[row.Unit.Id] = row;
            }
        }

        public SortieRow SortieOf(uint id) => _sorties.TryGetValue(id, out SortieRow row) ? row : null;

        /// <summary>The aircraft is out. A kill reported before keeps its outcome.</summary>
        public void OnSortieEnd(uint id, string outcome, double now)
        {
            if (!_sorties.TryGetValue(id, out SortieRow row) || !double.IsNaN(row.EndTime))
            {
                return;
            }
            row.EndTime = now;
            if (row.Outcome != SortieRow.Killed)
            {
                row.Outcome = outcome == SortieRow.Returned && row.AirSeconds <= 0 ? SortieRow.NotFlown : outcome;
            }
        }

        /// <summary>Writes the rows whose story is over. Call about once a second.</summary>
        public void Tick(double now)
        {
            for (int i = _open.Count - 1; i >= 0; i--)
            {
                MunitionRow row = _open[i];
                if (row.Ended && row.SubsOpen <= 0 && now - row.LastEvent >= CloseSeconds)
                {
                    _open.RemoveAt(i);
                    Close(row);
                }
            }
            _done.Clear();
            foreach (KeyValuePair<uint, SortieRow> pair in _sorties)
            {
                SortieRow s = pair.Value;
                if (!double.IsNaN(s.EndTime) && s.OpenMunitions <= 0 && now - s.EndTime >= CloseSeconds)
                {
                    _done.Add(pair.Key);
                }
            }
            foreach (uint id in _done)
            {
                Close(_sorties[id]);
                _sorties.Remove(id);
            }
        }

        /// <summary>The match is over: everything still open is written as it stands.</summary>
        public void CloseAll(double now)
        {
            foreach (MunitionRow row in _open)
            {
                Close(row);
            }
            _open.Clear();
            foreach (GunRow gun in _guns.Values)
            {
                Summary.OnGun(gun);
                _sink(StatsTable.Guns, gun.ToCsv(_csv));
            }
            _guns.Clear();
            foreach (SortieRow s in _sorties.Values)
            {
                if (double.IsNaN(s.EndTime))
                {
                    s.EndTime = now;
                }
                Close(s);
            }
            _sorties.Clear();
        }

        private void Close(MunitionRow row)
        {
            _munitions.Remove(row.Id);
            _damage.Remove(row.Id);
            if (_sorties.TryGetValue(row.Shooter.Id, out SortieRow sortie))
            {
                MunitionOutcome o = row.Outcome;
                sortie.OpenMunitions--;
                sortie.Use(row.Weapon, 0, o == MunitionOutcome.Hit || o == MunitionOutcome.HitOther ? 1 : 0, o == MunitionOutcome.Intercepted ? 1 : 0);
            }
            Summary.OnMunition(row);
            _sink(StatsTable.Munitions, row.ToCsv(_csv));
        }

        private void Close(SortieRow row)
        {
            Summary.OnSortie(row);
            _sink(StatsTable.Sorties, row.ToCsv(_csv));
        }

        private void Credit(in Share top, in StatsUnit victim, bool friendly)
        {
            if (top.Source.Kind == DamageKind.Munition)
            {
                if (_munitions.TryGetValue(top.Source.Id, out MunitionRow row))
                {
                    if (friendly)
                    {
                        row.KillsFriend++;
                    }
                    else
                    {
                        row.Kills++;
                        row.KillValue += victim.Value;
                    }
                }
            }
            else if (top.Source.Kind != DamageKind.Unknown)
            {
                GunRow gun = Gun(top.Dealer, top.Source.Weapon, top.Source.Kind, victim.Type, victim.Class, 0);
                if (friendly)
                {
                    gun.KillsFriend++;
                }
                else
                {
                    gun.Kills++;
                    gun.KillValue += victim.Value;
                }
            }
            if (_sorties.TryGetValue(top.Dealer.Id, out SortieRow sortie))
            {
                if (victim.Class == StatsClass.Missile)
                {
                    sortie.ShotDown++;
                }
                else if (friendly)
                {
                    sortie.KillsFriend++;
                }
                else
                {
                    sortie.Kills++;
                    sortie.KillValue += victim.Value;
                }
            }
        }

        private static bool Friendly(in StatsUnit a, in StatsUnit b) => !string.IsNullOrEmpty(a.Faction) && a.Faction == b.Faction;

        private MunitionRow Root(uint id)
        {
            if (_parents.TryGetValue(id, out uint parent))
            {
                id = parent;
            }
            return _munitions.TryGetValue(id, out MunitionRow row) ? row : null;
        }

        private MunitionRow LatestAt(uint shooter, uint target)
        {
            for (int i = _open.Count - 1; i >= 0; i--)
            {
                if (_open[i].Shooter.Id == shooter && _open[i].Target.Id == target)
                {
                    return _open[i];
                }
            }
            return null;
        }

        private Ledger LedgerOf(uint victim)
        {
            if (!_damage.TryGetValue(victim, out Ledger ledger))
            {
                ledger = new Ledger();
                _damage[victim] = ledger;
            }
            return ledger;
        }

        private static void Book(Ledger ledger, in DamageSource src, in StatsUnit dealer, float amount, float range, double now)
        {
            ledger.Total += amount;
            ledger.LastAt = now;
            for (int i = 0; i < ledger.Shares.Count; i++)
            {
                Share s = ledger.Shares[i];
                if (s.Source.Kind == src.Kind && s.Source.Id == src.Id && s.Source.Weapon == src.Weapon && s.Dealer.Id == dealer.Id)
                {
                    s.Amount += amount;
                    s.Range = range;
                    ledger.Shares[i] = s;
                    return;
                }
            }
            ledger.Shares.Add(new Share { Source = src, Dealer = dealer, Amount = amount, Range = range });
        }

        private bool TopShare(uint victim, out Share top, out double total)
        {
            top = default;
            total = 0;
            if (!_damage.TryGetValue(victim, out Ledger ledger) || ledger.Shares.Count == 0)
            {
                return false;
            }
            total = ledger.Total;
            foreach (Share s in ledger.Shares)
            {
                if (s.Amount > top.Amount)
                {
                    top = s;
                }
            }
            return true;
        }

        private GunRow Gun(in StatsUnit shooter, string weapon, DamageKind kind, string target, string targetClass, double now)
        {
            var key = new GunKey { Shooter = shooter.Id, Weapon = weapon, Target = target };
            if (!_guns.TryGetValue(key, out GunRow row))
            {
                row = new GunRow { Time = now, Shooter = shooter, Weapon = weapon, Kind = kind, Target = target, TargetClass = targetClass };
                _guns[key] = row;
            }
            return row;
        }
    }

    /// <summary>Unit classes in the tables.</summary>
    public static class StatsClass
    {
        public const string Aircraft = "aircraft";
        public const string Ship = "ship";
        public const string Building = "building";
        public const string Vehicle = "vehicle";
        public const string Missile = "missile";
        public const string AaGun = "aa_gun";
        public const string Sam = "sam";
        public const string SamGun = "sam_gun";
        public const string Other = "other";
    }
}
