using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>A known enemy ground unit, priced (ROADMAP phase 5 "worthy target").</summary>
    public struct GroundContact
    {
        public uint Id;
        public XZ Pos;
        public float Priority;

        public GroundContact(uint id, XZ pos, float priority)
        {
            Id = id;
            Pos = pos;
            Priority = priority;
        }
    }

    public sealed class Cluster
    {
        /// <summary>The highest-priority member: the strike's aim unit.</summary>
        public uint SeedId;
        public XZ SeedPos;
        public XZ Centroid;
        public float Value;
        public int Count;
        public readonly List<uint> Members = new List<uint>(8);
    }

    /// <summary>
    /// Greedy clustering of known enemy ground units by distance: the highest-priority unknown-to-a-cluster contact seeds a cluster
    /// and takes every free contact within <c>radius</c> of the seed. Value = Σ priorities. Deterministic (ties by id).
    /// </summary>
    public sealed class Clusterer
    {
        private readonly List<GroundContact> _sorted = new List<GroundContact>(64);
        private readonly List<bool> _used = new List<bool>(64);
        private readonly List<Cluster> _pool = new List<Cluster>(16);

        /// <summary>Clusters <paramref name="contacts"/>; the result list is reused between calls.</summary>
        public void Build(IReadOnlyList<GroundContact> contacts, float radius, List<Cluster> result)
        {
            result.Clear();
            _sorted.Clear();
            _used.Clear();
            for (int i = 0; i < contacts.Count; i++)
            {
                if (contacts[i].Priority > 0f)
                {
                    _sorted.Add(contacts[i]);
                    _used.Add(false);
                }
            }
            _sorted.Sort((a, b) =>
            {
                int c = b.Priority.CompareTo(a.Priority);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < _sorted.Count; i++)
            {
                if (_used[i])
                {
                    continue;
                }
                Cluster cl = Take(result.Count);
                GroundContact seed = _sorted[i];
                cl.SeedId = seed.Id;
                cl.SeedPos = seed.Pos;
                double sx = 0, sz = 0;
                for (int j = i; j < _sorted.Count; j++)
                {
                    if (_used[j] || XZ.Distance(_sorted[j].Pos, seed.Pos) > radius)
                    {
                        continue;
                    }
                    _used[j] = true;
                    cl.Members.Add(_sorted[j].Id);
                    cl.Value += _sorted[j].Priority;
                    cl.Count++;
                    sx += _sorted[j].Pos.X;
                    sz += _sorted[j].Pos.Z;
                }
                cl.Centroid = new XZ(sx / Math.Max(1, cl.Count), sz / Math.Max(1, cl.Count));
                result.Add(cl);
            }
        }

        private Cluster Take(int index)
        {
            while (_pool.Count <= index)
            {
                _pool.Add(new Cluster());
            }
            Cluster c = _pool[index];
            c.Members.Clear();
            c.Value = 0f;
            c.Count = 0;
            return c;
        }
    }
}
