using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>What a raid flies at: how it is flown and what it earns.</summary>
    public enum RaidKind : byte
    {
        None,
        /// <summary>Enemy AWACS.</summary>
        Awacs,
        /// <summary>Another high-value aircraft: jammer, bomber, transport.</summary>
        Air,
        /// <summary>Radar or air defence: in low, one pass, out low.</summary>
        AirDefence,
        /// <summary>Ship: from two sides at once.</summary>
        Ship,
        /// <summary>Factory, plant, other strategic building.</summary>
        Strategic,
    }

    /// <summary>What is known about one target when a raid on it is weighed.</summary>
    public struct RaidInput
    {
        public RaidKind Kind;
        /// <summary>Price of the target, with <see cref="RaidPolicy.TargetWorth"/> applied, $M.</summary>
        public float Worth;
        /// <summary>Probability to get to the release point (<see cref="PathSurvival"/>), before <see cref="ReachFactor"/>.</summary>
        public float Reach;
        /// <summary>Correction after failed raids on this target (<see cref="RaidMemory"/>), 1 = none.</summary>
        public float ReachFactor;
        /// <summary>Probability to be lost, the way out included.</summary>
        public float Loss;
        /// <summary>Price of the weapons it takes along, $M.</summary>
        public float Weapons;
        /// <summary>Seconds since the target was last seen.</summary>
        public float TrackAge;
        public bool Mobile;
        /// <summary>An ordinary sortie can still do it.</summary>
        public bool SaferWay;
        /// <summary>The target is weak just now: jammed, without fighters, or busy guiding its missiles.</summary>
        public bool Opening;
    }

    public struct RaidTuning
    {
        public float MinReach;
        public float MinReturn;
        public float MinReturnBought;

        public static RaidTuning Default => new RaidTuning { MinReach = 0.45f, MinReturn = 1.25f, MinReturnBought = 1.5f };
    }

    public struct RaidVerdict
    {
        public bool Go;
        /// <summary>Why not, null = go.</summary>
        public string Reason;
        public float Reach;
        public float Pk;
        /// <summary>What the raid earns on average, $M.</summary>
        public float Gain;
        /// <summary>The dearest aircraft the target is worth, $M: one that is there already, and one bought for it.</summary>
        public float MaxHull;
        public float MaxHullBought;
        /// <summary>The same for a second aircraft, which only helps when the first one fails; 0 = none is worth it.</summary>
        public float MaxHullSecond;
        public float Priority;
    }

    /// <summary>
    /// When a faction sends an aircraft that may well not come back: the target pays for the loss, and the aircraft has a fair chance to
    /// release its weapons first.
    /// </summary>
    public static class RaidPolicy
    {
        public const string Prefix = "raid:";

        /// <summary>A raid that has not begun its attack turns back when the chance to get there has fallen below this.</summary>
        public const float AbortReach = 0.25f;
        /// <summary>An ordinary request that found no aircraft for so long is no safer way any more, s.</summary>
        public const double SaferWaitSeconds = 60.0;
        public const float MaxAirTrackAge = 10f;
        public const float MaxGroundTrackAge = 60f;
        /// <summary>The attack begins at twice the release distance, within these limits, m.</summary>
        public const float MinCommitDistance = 25000f;
        public const float MaxCommitDistance = 45000f;
        /// <summary>The loss probability counts at least this much: no raid is free.</summary>
        public const float MinLoss = 0.15f;

        private const float AwacsWorth = 1.5f;
        private const float BlindedShare = 0.5f;

        public static bool IsRaid(string taskId) => taskId != null && taskId.StartsWith(Prefix, StringComparison.Ordinal);

        public static bool IsAir(RaidKind kind) => kind == RaidKind.Awacs || kind == RaidKind.Air;

        /// <summary>Targets a stealth bomber takes out from high above when it can; a raid is the second choice there.</summary>
        public static bool BomberFirst(RaidKind kind) => kind == RaidKind.Ship || kind == RaidKind.Strategic;

        /// <summary>What its loss costs the enemy, $M. <paramref name="blinded"/>: price of the launchers that see nothing without it.</summary>
        public static float TargetWorth(RaidKind kind, float value, float blinded)
        {
            float worth = Math.Max(0f, value) * (kind == RaidKind.Awacs ? AwacsWorth : 1f);
            return worth + BlindedShare * Math.Max(0f, blinded);
        }

        /// <summary>Chance that the salvo of one aircraft released close to the target destroys it.</summary>
        public static float HitChance(RaidKind kind)
        {
            switch (kind)
            {
                case RaidKind.Awacs:
                case RaidKind.Air:
                    return 0.7f;
                case RaidKind.AirDefence:
                    return 0.65f;
                case RaidKind.Strategic:
                    return 0.6f;
                case RaidKind.Ship:
                    return 0.35f;
                default:
                    return 0f;
            }
        }

        /// <summary>Distance the weapons are planned to be released at, m; the aircraft's own weapon may need it closer.</summary>
        public static float ReleaseDistance(RaidKind kind)
        {
            switch (kind)
            {
                case RaidKind.Awacs:
                case RaidKind.Air:
                    return 18000f;
                case RaidKind.Ship:
                    return 14000f;
                case RaidKind.AirDefence:
                    return 12000f;
                default:
                    return 8000f;
            }
        }

        /// <summary>Where the final attack begins: from here the aircraft does not turn back.</summary>
        public static float CommitDistance(float releaseDistance)
            => Math.Min(MaxCommitDistance, Math.Max(MinCommitDistance, 2f * Math.Max(0f, releaseDistance)));

        public static RaidVerdict Evaluate(in RaidInput x, in RaidTuning t)
        {
            var v = new RaidVerdict
            {
                Pk = HitChance(x.Kind),
                Reach = Math.Max(0f, Math.Min(1f, x.Reach * x.ReachFactor)),
            };
            v.Gain = v.Reach * v.Pk * x.Worth;
            float loss = Math.Max(MinLoss, Math.Min(1f, x.Loss));
            v.MaxHull = Hull(v.Gain, t.MinReturn, x.Weapons, loss);
            v.MaxHullBought = Hull(v.Gain, t.MinReturnBought, x.Weapons, loss);
            v.MaxHullSecond = Hull(v.Gain * (1f - v.Reach * v.Pk), t.MinReturn, x.Weapons, loss);
            v.Reason = x.Kind == RaidKind.None ? "not_a_target"
                : x.TrackAge > (IsAir(x.Kind) ? MaxAirTrackAge : x.Mobile ? MaxGroundTrackAge : float.PositiveInfinity) ? "stale_track"
                : x.SaferWay ? "safer_way"
                : v.Reach < t.MinReach ? "out_of_reach"
                : v.MaxHull <= 0f ? "not_worth"
                : null;
            v.Go = v.Reason == null;
            v.Priority = (IsAir(x.Kind) ? 110f : 100f) + Math.Min(60f, v.Gain * 0.25f) + (x.Opening ? 40f : 0f);
            return v;
        }

        /// <summary>Gain over average cost of a raid by an aircraft of price <paramref name="hull"/>.</summary>
        public static float Ratio(float gain, float hull, float loss, float weapons)
            => gain / Math.Max(0.1f, Math.Max(MinLoss, Math.Min(1f, loss)) * hull + weapons);

        private static float Hull(float gain, float minReturn, float weapons, float loss)
            => Math.Max(0f, (gain / Math.Max(0.01f, minReturn) - weapons) / loss);
    }

    /// <summary>
    /// Raids that were shot down before the release. There is no pause after one: the same way in just counts as more dangerous than the
    /// risk map says, until something about it has changed.
    /// </summary>
    public sealed class RaidMemory
    {
        public const float FirstFailure = 0.7f;
        public const float SecondFailure = 0.5f;
        /// <summary>The risk on the way fell by this share since the failure.</summary>
        public const float RiskDrop = 0.25f;
        public const double MovedMeters = 10000.0;
        public const float NewBearing = 60f;

        private struct Entry
        {
            public int Failures;
            /// <summary>Risk to be lost before the release, as it was estimated for the failed raid.</summary>
            public float Risk;
            public XZ Target;
            public XZ Origin;
        }

        private readonly Dictionary<uint, Entry> _failed = new Dictionary<uint, Entry>();

        public int Count => _failed.Count;

        public void OnFailed(uint target, float reach, XZ targetPos, XZ origin)
        {
            _failed.TryGetValue(target, out Entry e);
            _failed[target] = new Entry { Failures = e.Failures + 1, Risk = 1f - reach, Target = targetPos, Origin = origin };
        }

        /// <summary>A raid released its weapons at the target: the way in works.</summary>
        public void OnReleased(uint target) => _failed.Remove(target);

        public void Clear() => _failed.Clear();

        /// <summary>
        /// Factor for the chance to reach <paramref name="target"/>. Forgets the failures for good once the way has become much safer, the
        /// target has moved, or the approach is from another side.
        /// </summary>
        public float Factor(uint target, float reach, XZ targetPos, XZ origin)
        {
            if (!_failed.TryGetValue(target, out Entry e))
            {
                return 1f;
            }
            if (1f - reach <= e.Risk * (1f - RiskDrop) || XZ.Distance(targetPos, e.Target) > MovedMeters
                || AwacsCounterPolicy.BearingSeparationDeg(targetPos, e.Origin, origin) >= NewBearing)
            {
                _failed.Remove(target);
                return 1f;
            }
            return e.Failures > 1 ? SecondFailure : FirstFailure;
        }
    }
}
