using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Element
{
    /// <summary>A bot that may be paired (0.18.0 selective pairing).</summary>
    public struct ElementCandidate
    {
        public uint Id;
        public string Faction;

        /// <summary>Director package (0 = none): members of one package and one role are paired first.</summary>
        public int PackageId;

        /// <summary>0 = A-A fighter, 1 = striker/bomber, 100+ = Director role. Only equal keys pair.</summary>
        public int RoleKey;

        /// <summary>Whether this aircraft is A-A armed (required for opportunistic non-package pairing).</summary>
        public bool HasAa;

        /// <summary>V33: on CAP or intercept, with the place of the task (target or station): pairs form across packages when the places are close.</summary>
        public bool AirTask;
        public float TaskX;
        public float TaskZ;

        /// <summary>Aircraft max speed (m/s): free fighters only pair with similar speed class.</summary>
        public float MaxSpeed;

        public float X;
        public float Y;
        public float Z;
        public float Skill;
    }

    public struct PairResult
    {
        public uint Lead;
        public uint Wing;
        public float Distance;
        public bool ByPackage;
    }

    /// <summary>
    /// Selective two-ship grouping (0.18.0):
    /// - <see cref="PairingMode.PackageOnly"/>: only Director package members pair; free sorties stay solo.
    /// - <see cref="PairingMode.Auto"/>: package pairs first, then compatible nearby A-A fighters (same role, within
    ///   <paramref name="pairRadius"/>, speed difference ≤ <paramref name="maxSpeedDiff"/>); pure strikers/bombers without a package stay solo;
    ///   CAP and intercept pair across packages when their targets or stations are close (V33).
    /// </summary>
    public static class Grouping
    {
        private struct Option
        {
            public int A;
            public int B;
            public float Cost;
            public float Distance;
            public bool Package;
        }

        private static readonly List<Option> Options = new List<Option>(64);
        private static bool[] _used = new bool[32];

        /// <summary>A formed pair stays while both are of one faction and role and within <paramref name="breakRadius"/>.</summary>
        public static bool Keep(in ElementCandidate a, in ElementCandidate b, float breakRadius)
        {
            return a.Faction == b.Faction && a.RoleKey == b.RoleKey && Distance(in a, in b) <= breakRadius
                && (!a.AirTask || !b.AirTask || a.PackageId != 0 && a.PackageId == b.PackageId || SameFight(in a, in b));
        }

        /// <summary>V33: two air tasks whose places are this close are one fight (the bandits of one group, <c>GroupRadiusMeters</c>).</summary>
        public const float SameFightMeters = 10000f;

        private static bool SameFight(in ElementCandidate a, in ElementCandidate b)
        {
            float dx = a.TaskX - b.TaskX;
            float dz = a.TaskZ - b.TaskZ;
            return a.AirTask && b.AirTask && dx * dx + dz * dz <= SameFightMeters * SameFightMeters;
        }

        /// <summary>Forms selective pairs into <paramref name="result"/>. Deterministic for equal inputs.</summary>
        public static void Form(
            IReadOnlyList<ElementCandidate> c,
            PairingMode mode,
            float pairRadius,
            float packageRadius,
            float maxSpeedDiff,
            List<PairResult> result)
        {
            result.Clear();
            int n = c.Count;
            if (n < 2)
            {
                return;
            }
            Options.Clear();
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    ElementCandidate a = c[i];
                    ElementCandidate b = c[j];
                    if (a.Faction != b.Faction || a.RoleKey != b.RoleKey)
                    {
                        continue;
                    }
                    bool package = a.PackageId != 0 && a.PackageId == b.PackageId;
                    if (!package)
                    {
                        if (mode == PairingMode.PackageOnly)
                        {
                            continue;
                        }
                        // Free pairing: compatible A-A fighters only, without a task or on air tasks of one fight (never glue pure A-G strikers or mismatched speed classes).
                        if (!a.HasAa || !b.HasAa || a.RoleKey != 0 && !SameFight(in a, in b))
                        {
                            continue;
                        }
                        if (maxSpeedDiff > 0f && Math.Abs(a.MaxSpeed - b.MaxSpeed) > maxSpeedDiff)
                        {
                            continue;
                        }
                    }
                    float d = Distance(in a, in b);
                    if (package ? d > packageRadius : d > pairRadius)
                    {
                        continue;
                    }
                    Options.Add(new Option { A = i, B = j, Distance = d, Package = package, Cost = package ? d - 1e7f : d });
                }
            }
            Options.Sort((x, y) =>
            {
                int k = x.Cost.CompareTo(y.Cost);
                if (k != 0)
                {
                    return k;
                }
                k = Math.Min(c[x.A].Id, c[x.B].Id).CompareTo(Math.Min(c[y.A].Id, c[y.B].Id));
                return k != 0 ? k : Math.Max(c[x.A].Id, c[x.B].Id).CompareTo(Math.Max(c[y.A].Id, c[y.B].Id));
            });
            if (_used.Length < n)
            {
                _used = new bool[n * 2];
            }
            Array.Clear(_used, 0, n);
            for (int k = 0; k < Options.Count; k++)
            {
                Option o = Options[k];
                if (_used[o.A] || _used[o.B])
                {
                    continue;
                }
                _used[o.A] = true;
                _used[o.B] = true;
                bool aLeads = LeadFirst(c[o.A], c[o.B]);
                result.Add(new PairResult
                {
                    Lead = aLeads ? c[o.A].Id : c[o.B].Id,
                    Wing = aLeads ? c[o.B].Id : c[o.A].Id,
                    Distance = o.Distance,
                    ByPackage = o.Package,
                });
            }
        }

        private static bool LeadFirst(in ElementCandidate a, in ElementCandidate b)
        {
            if (a.Skill != b.Skill)
            {
                return a.Skill > b.Skill;
            }
            return a.Id < b.Id;
        }

        private static float Distance(in ElementCandidate a, in ElementCandidate b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
