using System.Collections.Generic;

namespace Nucleus.Pure.Statistics
{
    /// <summary>The files of one match (<c>statistics/&lt;match&gt;/</c>).</summary>
    public enum StatsTable : byte
    {
        Munitions,
        Guns,
        Kills,
        Sorties,
    }

    /// <summary>What did the damage: a missile or bomb (<see cref="Id"/> = its own unit id), or a gun or laser (<see cref="Id"/> = the shooter's).</summary>
    public enum DamageKind : byte
    {
        Unknown,
        Munition,
        Gun,
        Laser,
    }

    public struct DamageSource
    {
        public DamageKind Kind;
        public uint Id;
        public string Weapon;
        /// <summary>One number per hit: a shell that damages three parts of a unit is one hit.</summary>
        public long Serial;
    }

    /// <summary>A unit as the statistics know it. <see cref="Crew"/>: bot, player or ai (ground units, ships, buildings).</summary>
    public struct StatsUnit
    {
        public uint Id;
        public string Type;
        public string Class;
        public string Faction;
        public string Crew;
        public float Value;
    }

    /// <summary>How a missile or bomb ended.</summary>
    public enum MunitionOutcome : byte
    {
        /// <summary>In the air when the match ended.</summary>
        Flying,
        /// <summary>It damaged its target.</summary>
        Hit,
        /// <summary>It damaged other enemies only.</summary>
        HitOther,
        Intercepted,
        /// <summary>No damage, and the target was destroyed before the munition arrived.</summary>
        TargetGone,
        /// <summary>No damage, the target lives, but the munition no longer followed it: flares, a notch, terrain.</summary>
        LostLock,
        /// <summary>It reached the target and did nothing to it: armour, a shelter, a blast too weak.</summary>
        NoDamage,
        Missed,
    }

    /// <summary>One missile or bomb from launch to end. Submunitions are booked to the one that carried them.</summary>
    public sealed class MunitionRow
    {
        public static readonly string[] Columns =
        {
            "t", "id", "shooter_id", "shooter", "shooter_class", "faction", "crew", "skill", "role", "weapon", "seeker", "cost_m",
            "target_id", "target", "target_class", "target_value_m", "range_m", "shooter_alt_m", "shooter_speed", "target_alt_m",
            "target_speed", "off_axis_deg", "in_flight_before", "ad_gun", "ad_ir", "ad_radar", "ad_other", "outcome", "flight_s",
            "end_dist_m", "by", "by_weapon", "dmg_target", "dmg_other", "dmg_friend", "units_hit", "kills", "kill_value_m", "kills_friend",
            "subs", "subs_lost",
        };

        private const float ReachMeters = 5f;

        public double Time;
        public uint Id;
        public StatsUnit Shooter;
        public float Skill = float.NaN;
        public string Role;
        public string Weapon;
        public string Seeker;
        public float Cost;
        public StatsUnit Target;
        public float TargetRadius;
        public float Range = float.NaN;
        public float ShooterAlt = float.NaN;
        public float ShooterSpeed = float.NaN;
        public float TargetAlt = float.NaN;
        public float TargetSpeed = float.NaN;
        public float OffAxis = float.NaN;
        /// <summary>Munitions of the same side already on the way to this target.</summary>
        public int InFlightBefore;
        /// <summary>Enemy air defence that reaches the target, by class.</summary>
        public int AdGun;
        public int AdIr;
        public int AdRadar;
        public int AdOther;

        public double EndTime = double.NaN;
        public float EndDist = float.NaN;
        public bool TargetAliveAtEnd = true;
        /// <summary>At its end the munition followed another target than the one it was fired at, or none.</summary>
        public bool LockLost;
        public bool Intercepted;
        public string By;
        public string ByWeapon;
        public double DamageTarget;
        public double DamageOther;
        public double DamageFriend;
        public readonly HashSet<uint> UnitsHit = new HashSet<uint>();
        public int Kills;
        public double KillValue;
        public int KillsFriend;
        public int Subs;
        public int SubsLost;
        public int SubsOpen;
        public double LastEvent;

        public bool Ended => !double.IsNaN(EndTime);

        public MunitionOutcome Outcome
        {
            get
            {
                if (DamageTarget > 0)
                {
                    return MunitionOutcome.Hit;
                }
                if (Intercepted)
                {
                    return MunitionOutcome.Intercepted;
                }
                if (DamageOther > 0)
                {
                    return MunitionOutcome.HitOther;
                }
                if (!Ended)
                {
                    return MunitionOutcome.Flying;
                }
                if (Target.Id != 0 && !TargetAliveAtEnd)
                {
                    return MunitionOutcome.TargetGone;
                }
                // The distance is to the middle of the target.
                if (Target.Id != 0 && EndDist <= TargetRadius + ReachMeters)
                {
                    return MunitionOutcome.NoDamage;
                }
                return Target.Id != 0 && LockLost ? MunitionOutcome.LostLock : MunitionOutcome.Missed;
            }
        }

        public static string NameOf(MunitionOutcome o)
        {
            switch (o)
            {
                case MunitionOutcome.Hit: return "hit";
                case MunitionOutcome.HitOther: return "hit_other";
                case MunitionOutcome.Intercepted: return "intercepted";
                case MunitionOutcome.TargetGone: return "target_gone";
                case MunitionOutcome.LostLock: return "lost_lock";
                case MunitionOutcome.NoDamage: return "no_damage";
                case MunitionOutcome.Missed: return "missed";
                default: return "flying";
            }
        }

        public string ToCsv(StatsCsv csv)
        {
            return csv.Add(Time).Add(Id).Add(Shooter.Id).Add(Shooter.Type).Add(Shooter.Class).Add(Shooter.Faction).Add(Shooter.Crew)
                .Add(Skill, "0.##").Add(Role).Add(Weapon).Add(Seeker).Add(Cost, "0.####")
                .Add(Target.Id).Add(Target.Type).Add(Target.Class).Add(Target.Id != 0 ? Target.Value : double.NaN, "0.###")
                .Add(Range, "0").Add(ShooterAlt, "0").Add(ShooterSpeed, "0").Add(TargetAlt, "0").Add(TargetSpeed, "0").Add(OffAxis, "0")
                .Add(InFlightBefore).Add(AdGun).Add(AdIr).Add(AdRadar).Add(AdOther)
                .Add(NameOf(Outcome)).Add(EndTime - Time).Add(EndDist, "0").Add(By).Add(ByWeapon)
                .Add(DamageTarget, "0.##").Add(DamageOther, "0.##").Add(DamageFriend, "0.##").Add(UnitsHit.Count)
                .Add(Kills).Add(KillValue, "0.###").Add(KillsFriend).Add(Subs).Add(SubsLost).Take();
        }
    }

    /// <summary>One gun or laser of one shooter against one type of target. The line without a target carries the rounds fired.</summary>
    public sealed class GunRow
    {
        public static readonly string[] Columns =
        {
            "t", "shooter_id", "shooter", "shooter_class", "faction", "crew", "weapon", "kind", "target", "target_class", "rounds", "hits",
            "damage", "range_avg_m", "kills", "kill_value_m", "kills_friend",
        };

        public double Time;
        public StatsUnit Shooter;
        public string Weapon;
        public DamageKind Kind;
        public string Target;
        public string TargetClass;
        public long Rounds;
        public int Hits;
        public double Damage;
        public double RangeSum;
        public int Kills;
        public double KillValue;
        public int KillsFriend;
        public long LastSerial = -1;

        public string ToCsv(StatsCsv csv)
        {
            return csv.Add(Time).Add(Shooter.Id).Add(Shooter.Type).Add(Shooter.Class).Add(Shooter.Faction).Add(Shooter.Crew).Add(Weapon)
                .Add(Kind == DamageKind.Laser ? "laser" : "gun").Add(Target).Add(TargetClass).Add(Rounds).Add(Hits).Add(Damage, "0.##")
                .Add(Hits > 0 ? RangeSum / Hits : double.NaN, "0").Add(Kills).Add(KillValue, "0.###").Add(KillsFriend).Take();
        }
    }

    /// <summary>One destroyed unit (missiles are in the munitions table).</summary>
    public sealed class KillRow
    {
        public static readonly string[] Columns =
        {
            "t", "victim_id", "victim", "victim_class", "faction", "crew", "value_m", "in_air", "alt_m", "cause", "killer_id", "killer",
            "killer_class", "killer_faction", "killer_crew", "weapon", "range_m", "share", "since_hit_s", "friendly",
        };

        /// <summary>Destroyed by damage from someone.</summary>
        public const string CauseWeapon = "weapon";
        /// <summary>No damage by anyone, but a missile was after it: flown into the ground while evading.</summary>
        public const string CauseEvading = "evading";
        public const string CauseCrash = "crash";

        public double Time;
        public StatsUnit Victim;
        public bool InAir;
        public float Alt = float.NaN;
        public string Cause = CauseCrash;
        public StatsUnit Killer;
        public string Weapon;
        public float Range = float.NaN;
        public double Share = double.NaN;
        public double SinceHit = double.NaN;
        public bool Friendly;

        public string ToCsv(StatsCsv csv)
        {
            return csv.Add(Time).Add(Victim.Id).Add(Victim.Type).Add(Victim.Class).Add(Victim.Faction).Add(Victim.Crew).Add(Victim.Value, "0.###")
                .Add(InAir ? 1 : 0).Add(Alt, "0").Add(Cause).Add(Killer.Id).Add(Killer.Type).Add(Killer.Class).Add(Killer.Faction)
                .Add(Killer.Crew).Add(Weapon).Add(Range, "0").Add(Share, "0.##").Add(SinceHit).Add(Friendly ? 1 : 0).Take();
        }
    }

    /// <summary>One aircraft from its appearance to its end. <c>weapons</c>: launched / hit / intercepted for each weapon.</summary>
    public sealed class SortieRow
    {
        public static readonly string[] Columns =
        {
            "t", "id", "aircraft", "faction", "crew", "skill", "role", "loadout", "hull_m", "weapons_m", "duration_s", "air_s", "launched",
            "hit", "intercepted", "weapons", "rounds", "gun_hits", "kills", "kill_value_m", "kills_friend", "outcome", "lost_value_m", "cause",
            "killer", "killer_weapon", "shot_down",
        };

        public const string Killed = "killed";
        public const string Returned = "returned";
        /// <summary>Back in the hangar without having left the ground: a load dropped on the own pad, a taxi given up.</summary>
        public const string NotFlown = "not_flown";
        /// <summary>Out of action without a kill report: ejected or abandoned on an own airfield.</summary>
        public const string Out = "out";
        public const string Removed = "removed";
        /// <summary>Still there at the end of the match.</summary>
        public const string Survived = "survived";

        public struct WeaponUse
        {
            public string Weapon;
            public int Launched;
            public int Hit;
            public int Intercepted;
        }

        public double Time;
        public StatsUnit Unit;
        public float Skill = float.NaN;
        public string Role;
        public string Loadout;
        public float WeaponsValue;
        public double EndTime = double.NaN;
        public double AirSeconds;
        public readonly List<WeaponUse> Weapons = new List<WeaponUse>(4);
        public long Rounds;
        public int GunHits;
        public int Kills;
        public double KillValue;
        public int KillsFriend;
        /// <summary>Enemy missiles and bombs it shot down.</summary>
        public int ShotDown;
        public string Outcome = Survived;
        public string Cause;
        public string KillerType;
        public string KillerWeapon;
        /// <summary>Munitions of this aircraft whose end is still open.</summary>
        public int OpenMunitions;

        public bool Lost => Outcome == Killed || Outcome == Out;

        public int Launched => Sum(w => w.Launched);

        public int Hit => Sum(w => w.Hit);

        public int InterceptedCount => Sum(w => w.Intercepted);

        public void Use(string weapon, int launched, int hit, int intercepted)
        {
            for (int i = 0; i < Weapons.Count; i++)
            {
                WeaponUse w = Weapons[i];
                if (w.Weapon == weapon)
                {
                    w.Launched += launched;
                    w.Hit += hit;
                    w.Intercepted += intercepted;
                    Weapons[i] = w;
                    return;
                }
            }
            Weapons.Add(new WeaponUse { Weapon = weapon, Launched = launched, Hit = hit, Intercepted = intercepted });
        }

        public string ToCsv(StatsCsv csv)
        {
            var use = new List<string>(Weapons.Count);
            foreach (WeaponUse w in Weapons)
            {
                use.Add(w.Weapon + " " + w.Launched + "/" + w.Hit + "/" + w.Intercepted);
            }
            return csv.Add(Time).Add(Unit.Id).Add(Unit.Type).Add(Unit.Faction).Add(Unit.Crew).Add(Skill, "0.##").Add(Role).Add(Loadout)
                .Add(Unit.Value, "0.###").Add(WeaponsValue, "0.###").Add(EndTime - Time, "0").Add(AirSeconds, "0")
                .Add(Launched).Add(Hit).Add(InterceptedCount).Add(string.Join(", ", use)).Add(Rounds).Add(GunHits)
                .Add(Kills).Add(KillValue, "0.###").Add(KillsFriend).Add(Outcome).Add(Lost ? Unit.Value + WeaponsValue : 0f, "0.###")
                .Add(Cause).Add(KillerType).Add(KillerWeapon).Add(ShotDown).Take();
        }

        private int Sum(System.Func<WeaponUse, int> of)
        {
            int n = 0;
            foreach (WeaponUse w in Weapons)
            {
                n += of(w);
            }
            return n;
        }
    }
}
