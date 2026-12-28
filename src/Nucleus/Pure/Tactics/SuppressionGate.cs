namespace Nucleus.Pure.Tactics
{
    /// <summary>Inputs to <see cref="SuppressionGate.ShouldHoldForJam"/> (pure, Unity-free).</summary>
    public struct SuppressionGateInput
    {
        public bool IsArad;
        public bool IsOverHorizon;
        public bool IsGravityBomb;
        public bool IsNuclear;
        public float WeaponMaxRange;
        /// <summary>Number of active enemy radar SAMs covering the target or flight corridor.</summary>
        public int CoveringRadarSams;
        /// <summary>True when the covering radar SAM(s) are currently being actively jammed.</summary>
        public bool CoveringSamJammed;
        /// <summary>True when the faction has an airborne or in-package EW/jammer asset that can service a jam request.</summary>
        public bool EwAssetAvailable;
        /// <summary>Current local risk at the shooter's position.</summary>
        public float RiskHere;
        /// <summary>Shooter's acceptable level of risk.</summary>
        public float Alr;
        /// <summary>Seconds this shooter has already held fire on this target waiting for jamming.</summary>
        public float HoldElapsedSeconds;
        /// <summary>Maximum seconds to hold fire waiting for jamming before failing open.</summary>
        public float MaxHoldSeconds;
        /// <summary>Distance to the target, m.</summary>
        public float Range;
        /// <summary>Over-horizon missiles aboard: a large volley overwhelms the SAMs by itself (<see cref="SuppressionGate.Saturates"/>).</summary>
        public int SalvoRounds;
        /// <summary>
        /// Closer than this (m) the shooter does not wait: vanilla flies straight at the target while a shot is held. The launch distance of a
        /// heavy SEAD aircraft (tracker #52); 0 = no limit.
        /// </summary>
        public float NoHoldInside;
    }

    /// <summary>
    /// Fire-time suppression gate for ARADs and long-range AGMs (&gt;= 20 km / cruise missiles):
    /// prevents AI aircraft from wasting ARADs or long-range standoff AGMs into an active, unjammed radar SAM
    /// while an EW/SOJ asset is available to blind it. Fails open when no EW asset exists, when the shooter is
    /// in immediate danger (<c>RiskHere &gt; Alr</c>), or after <c>MaxHoldSeconds</c> to prevent deadlocks, and closer than <c>NoHoldInside</c>.
    /// </summary>
    public static class SuppressionGate
    {
        public const float LongRangeAgmMinMeters = 20000f;
        public const float DefaultMaxHoldSeconds = 25f;

        public static bool IsGatedWeapon(bool isArad, bool isOverHorizon, bool isGravityBomb, bool isNuclear, float weaponMaxRange)
        {
            if (isNuclear)
            {
                return false;
            }
            if (isArad || isOverHorizon)
            {
                return true;
            }
            return !isGravityBomb && weaponMaxRange >= LongRangeAgmMinMeters;
        }

        public const int SaturatingRounds = 8;
        public const int SaturatingRoundsPerSam = 4;

        /// <summary>The volley needs no jammer: at least 8 missiles and 4 for each covering radar SAM (tracker #108).</summary>
        public static bool Saturates(int salvoRounds, int coveringRadarSams)
            => salvoRounds >= SaturatingRounds && salvoRounds >= SaturatingRoundsPerSam * coveringRadarSams;

        public static bool ShouldHoldForJam(in SuppressionGateInput inp)
        {
            if (!IsGatedWeapon(inp.IsArad, inp.IsOverHorizon, inp.IsGravityBomb, inp.IsNuclear, inp.WeaponMaxRange))
            {
                return false;
            }
            if (inp.CoveringRadarSams <= 0 || inp.CoveringSamJammed)
            {
                return false;
            }
            if (inp.IsOverHorizon && !inp.IsArad && Saturates(inp.SalvoRounds, inp.CoveringRadarSams))
            {
                return false;
            }
            if (inp.NoHoldInside > 0f && inp.Range < inp.NoHoldInside)
            {
                return false;
            }
            if (!inp.EwAssetAvailable)
            {
                return false;
            }
            if (inp.Alr > 0f && inp.RiskHere > inp.Alr)
            {
                return false;
            }
            float maxHold = inp.MaxHoldSeconds > 0f ? inp.MaxHoldSeconds : DefaultMaxHoldSeconds;
            if (inp.HoldElapsedSeconds >= maxHold)
            {
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// How long one shooter has held fire waiting for jamming, per target. Every fire-time hold rule reads the same timer, so an
    /// expired hold stays expired: it starts again only after nobody asked about the target for <see cref="ForgetSeconds"/>
    /// (a new attack run). A few slots, because vanilla may switch between targets every few seconds.
    /// </summary>
    public sealed class JamHoldTimer
    {
        public const int Slots = 4;
        public const float ForgetSeconds = 60f;

        private readonly uint[] _ids = new uint[Slots];
        private readonly float[] _since = new float[Slots];
        private readonly float[] _askedAt = new float[Slots];

        /// <summary>Seconds since the hold on this target started; 0 with no hold. An unknown target (id 0) never holds.</summary>
        public float Elapsed(uint targetId, float now)
        {
            if (targetId == 0)
            {
                return float.PositiveInfinity;
            }
            int i = Find(targetId, now);
            if (i < 0)
            {
                return 0f;
            }
            _askedAt[i] = now;
            return now - _since[i];
        }

        /// <summary>Starts the hold on this target; a hold that already runs or has expired is left as it is.</summary>
        public void Start(uint targetId, float now)
        {
            if (targetId == 0 || Find(targetId, now) >= 0)
            {
                return;
            }
            int slot = 0;
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == 0)
                {
                    slot = i;
                    break;
                }
                if (_askedAt[i] < _askedAt[slot])
                {
                    slot = i;
                }
            }
            _ids[slot] = targetId;
            _since[slot] = now;
            _askedAt[slot] = now;
        }

        /// <summary>True while the hold on this target lasts; starts it on the first call.</summary>
        public bool ShouldHold(uint targetId, float now, float maxHoldSeconds)
        {
            if (Elapsed(targetId, now) >= maxHoldSeconds)
            {
                return false;
            }
            Start(targetId, now);
            return true;
        }

        private int Find(uint targetId, float now)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] != targetId)
                {
                    continue;
                }
                if (now - _askedAt[i] <= ForgetSeconds)
                {
                    return i;
                }
                _ids[i] = 0;
                return -1;
            }
            return -1;
        }
    }
}
