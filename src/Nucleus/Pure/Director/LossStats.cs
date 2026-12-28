using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// How many of a faction's sorties were lost in this match, per role and per role and aircraft type. The estimate made from the
    /// target alone (8–40 %) was far below what happened (60–70 % for intercept and strike in the 2026-12-22 run), so the buying
    /// decision mixes both: the estimate counts as <see cref="PriorSorties"/> sorties, the observed ones count one each.
    /// Sorties still in the air count as not lost so far.
    /// </summary>
    public sealed class LossStats
    {
        public const float PriorSorties = 4f;

        private struct Count
        {
            public int Flown;
            public int Lost;
        }

        private readonly Dictionary<MissionType, Count> _byRole = new Dictionary<MissionType, Count>();
        private readonly Dictionary<(MissionType, string), Count> _byType = new Dictionary<(MissionType, string), Count>();

        /// <summary>An aircraft took up <paramref name="role"/>; <paramref name="previous"/> is the role it flew before (None = first task).</summary>
        public void OnRole(MissionType previous, MissionType role, string type)
        {
            Add(previous, type, -1, 0);
            Add(role, type, 1, 0);
        }

        /// <summary>An aircraft was lost while it flew <paramref name="role"/>.</summary>
        public void OnLost(MissionType role, string type) => Add(role, type, 0, 1);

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

        private void Add(MissionType role, string type, int flown, int lost)
        {
            if (role == MissionType.None)
            {
                return;
            }
            _byRole.TryGetValue(role, out Count r);
            r.Flown += flown;
            r.Lost += lost;
            _byRole[role] = r;
            if (type != null)
            {
                _byType.TryGetValue((role, type), out Count t);
                t.Flown += flown;
                t.Lost += lost;
                _byType[(role, type)] = t;
            }
        }
    }
}
