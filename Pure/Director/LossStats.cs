using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// How many of a faction's sorties were lost in this match, per role and per role and aircraft type. The estimate made from the
    /// target alone (8–40 %) was far below what happened (60–70 % for intercept and strike in the 2026-12-22 run), so the buying
    /// decision mixes both: the estimate counts as <see cref="PriorSorties"/> sorties, the observed ones count one each.
    /// Sorties still in the air count as not lost so far. It also keeps what a type destroyed and lost in a role, by value (<see cref="ExchangeFactor"/>).
    /// </summary>
    public sealed class LossStats
    {
        public const float PriorSorties = 4f;
        /// <summary>Sorties of the type in the role before <see cref="ExchangeFactor"/> judges it.</summary>
        public const int MinExchangeSorties = 4;
        /// <summary>Added to both sides of the exchange, $M: one lost cheap aircraft proves nothing.</summary>
        public const float ExchangePrior = 100f;
        public const float MinExchangeFactor = 0.5f;
        public const float MaxExchangeFactor = 1.15f;

        private struct Count
        {
            public int Flown;
            public int Lost;
            public float KilledValue;
            public float LostValue;
        }

        private readonly Dictionary<MissionType, Count> _byRole = new Dictionary<MissionType, Count>();
        private readonly Dictionary<(MissionType, string), Count> _byType = new Dictionary<(MissionType, string), Count>();

        /// <summary>An aircraft took up <paramref name="role"/>; <paramref name="previous"/> is the role it flew before (None = first task).</summary>
        public void OnRole(MissionType previous, MissionType role, string type)
        {
            Add(previous, type, new Count { Flown = -1 });
            Add(role, type, new Count { Flown = 1 });
        }

        /// <summary>An aircraft was lost while it flew <paramref name="role"/>; <paramref name="value"/> = price of a new one, $M.</summary>
        public void OnLost(MissionType role, string type, float value = 0f) => Add(role, type, new Count { Lost = 1, LostValue = value });

        /// <summary>It destroyed something worth <paramref name="value"/> $M (its share of the kill).</summary>
        public void OnKill(MissionType role, string type, float value) => Add(role, type, new Count { KilledValue = value });

        /// <summary>
        /// Value destroyed over value lost of this type in this role, as a multiplier of its suitability (BL3, tracker #171: Medusas on SEAD
        /// destroyed $345M and lost $1990M). 1 = too few sorties to tell.
        /// </summary>
        public float ExchangeFactor(MissionType role, string type)
        {
            if (type == null || !_byType.TryGetValue((role, type), out Count c) || c.Flown < MinExchangeSorties)
            {
                return 1f;
            }
            float ratio = (c.KilledValue + ExchangePrior) / (c.LostValue + ExchangePrior);
            return Math.Max(MinExchangeFactor, Math.Min(MaxExchangeFactor, ratio));
        }

        public int Flown(MissionType role) => _byRole.TryGetValue(role, out Count c) ? c.Flown : 0;

        /// <summary>The loss probability for the role and type: <paramref name="estimate"/> corrected by the role's record, then by the type's.</summary>
        public float Blend(MissionType role, string type, float estimate)
        {
            _byRole.TryGetValue(role, out Count r);
            float p = Mix(estimate, r);
            if (type != null && _byType.TryGetValue((role, type), out Count t))
            {
                p = Mix(p, t);
            }
            return p;
        }

        private static float Mix(float prior, Count c) => (prior * PriorSorties + c.Lost) / (PriorSorties + c.Flown);

        private void Add(MissionType role, string type, Count change)
        {
            if (role == MissionType.None)
            {
                return;
            }
            _byRole.TryGetValue(role, out Count r);
            _byRole[role] = Sum(r, change);
            if (type != null)
            {
                _byType.TryGetValue((role, type), out Count t);
                _byType[(role, type)] = Sum(t, change);
            }
        }

        private static Count Sum(Count a, Count b) => new Count
        {
            Flown = a.Flown + b.Flown,
            Lost = a.Lost + b.Lost,
            KilledValue = a.KilledValue + b.KilledValue,
            LostValue = a.LostValue + b.LostValue,
        };
    }
}
