using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Risk;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>A place where a helicopter or VTOL jet can take on ammunition or fuel: a container, truck, depot or warship.</summary>
    internal sealed class FieldSupply
    {
        public uint Id;
        public Unit Unit;
        public string Name;
        /// <summary>Null at a pure fuel point.</summary>
        public Rearmer Rearmer;
        public Refueler Refueler;
        /// <summary>The deck of a warship without a hangar; null on land.</summary>
        public Airbase Ship;
        public GlobalPosition At;
        /// <summary>Until the landing place is known, what it may give at best.</summary>
        public FieldNeed Gives;
        public bool HasSite;
        public GlobalPosition Site;
        public float NoSiteUntil = float.NegativeInfinity;
        public float ClosedUntil = float.NegativeInfinity;
        public float Risk;
        public bool EnemyNear;
        public bool Seen;

        public bool Alive => Unit != null && !Unit.disabled;
        public GlobalPosition Ground => HasSite ? Site : At;
    }

    /// <summary>
    /// The supply points of each faction (tracker #99). Ammunition: the faction's own list of <see cref="global::Rearmer"/>s. Fuel: vanilla
    /// keeps no list, so every <see cref="global::Refueler"/> is registered when it starts (<c>RefuelerStartPatch</c>).
    /// Points inside an airbase with hangars are left out: there the bot lands as before and leaves with a new aircraft.
    /// </summary>
    internal static class FieldRearmPoints
    {
        private const float RefreshSeconds = 5f;
        private const float ClosedSeconds = 300f;
        private const float NoSiteSeconds = 60f;
        private const float MovedMeters = 15f;
        private const float EnemyMeters = 2500f;
        private const float BaseMarginMeters = 200f;
        /// <summary>Part of a supplier's range that is used, so that the edge does not decide.</summary>
        private const float RangeShare = 0.85f;
        /// <summary>Free of obstacles around the landing place, m.</summary>
        private const float ClearMeters = 18f;
        private const float ClearHeight = 2.5f;
        private const float MaxSlope = 8f;
        private const float NearestSite = 28f;
        private const float FurthestSite = 120f;
        private const float StillSpeed = 1f;

        private static readonly AccessTools.FieldRef<Refueler, Unit> RefuelerUnit = Ref<Unit>("attachedUnit");
        private static readonly AccessTools.FieldRef<Refueler, float> RefuelerRange = Ref<float>("range");

        private sealed class FactionPoints
        {
            public FactionHQ Hq;
            public float At = float.NegativeInfinity;
            public readonly Dictionary<uint, FieldSupply> ById = new Dictionary<uint, FieldSupply>();
            public readonly List<FieldSupply> List = new List<FieldSupply>();
        }

        private static readonly List<Refueler> Refuelers = new List<Refueler>(32);
        private static readonly List<FactionPoints> Factions = new List<FactionPoints>(2);
        private static readonly List<Unit> NearUnits = new List<Unit>(32);
        private static readonly List<uint> Gone = new List<uint>();

        private static AccessTools.FieldRef<Refueler, T> Ref<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<Refueler, T>(name);
            }
            catch
            {
                return null; // without fuel points
            }
        }

        public static void Reset()
        {
            Refuelers.Clear();
            Factions.Clear();
            NearUnits.Clear();
        }

        public static void Register(Refueler refueler)
        {
            if (refueler != null && RefuelerUnit != null && RefuelerRange != null && !Refuelers.Contains(refueler))
            {
                Refuelers.Add(refueler);
            }
        }

        public static IReadOnlyList<FieldSupply> Of(FactionHQ hq, float now)
        {
            FactionPoints f = null;
            for (int i = 0; i < Factions.Count; i++)
            {
                if (ReferenceEquals(Factions[i].Hq, hq))
                {
                    f = Factions[i];
                }
            }
            if (f == null)
            {
                f = new FactionPoints { Hq = hq };
                Factions.Add(f);
            }
            if (now - f.At >= RefreshSeconds)
            {
                f.At = now;
                Refresh(f, now);
            }
            return f.List;
        }

        /// <summary>Nobody uses the point for a while: a landing there failed.</summary>
        public static void Close(FieldSupply s, float now)
        {
            s.ClosedUntil = now + ClosedSeconds;
            s.HasSite = false;
        }

        private static void Refresh(FactionPoints f, float now)
        {
            foreach (FieldSupply s in f.List)
            {
                s.Seen = false;
            }
            RearmMissionController control = f.Hq.RearmMissionController;
            if (control != null)
            {
                foreach (Rearmer r in control.Rearmers)
                {
                    if (r != null && !r.Naval && r.Capacity > 0f && Usable(f.Hq, r.attachedUnit))
                    {
                        FieldSupply s = See(f, r.attachedUnit);
                        s.Rearmer = r;
                        s.At = r.GetPosition();
                    }
                }
            }
            for (int i = Refuelers.Count - 1; i >= 0; i--)
            {
                Refueler r = Refuelers[i];
                if (r == null)
                {
                    Refuelers.RemoveAt(i);
                    continue;
                }
                Unit u = RefuelerUnit(r);
                if (Usable(f.Hq, u))
                {
                    FieldSupply s = See(f, u);
                    if (s.Rearmer == null)
                    {
                        s.At = r.transform.GlobalPosition();
                    }
                    s.Refueler = r;
                }
            }
            f.List.Clear();
            Gone.Clear();
            foreach (KeyValuePair<uint, FieldSupply> kv in f.ById)
            {
                FieldSupply s = kv.Value;
                if (!s.Seen || !Locate(f.Hq, s))
                {
                    if (!s.Seen)
                    {
                        Gone.Add(kv.Key);
                    }
                    continue;
                }
                if (s.HasSite && s.Ship == null && FastMath.OutOfRange(s.Site, s.At, FurthestSite + MovedMeters))
                {
                    s.HasSite = false; // a truck drove on
                }
                s.Gives = GivesAt(f.Hq, s, s.Ground, s.HasSite ? 0f : FurthestSite);
                if (s.Gives == FieldNeed.None)
                {
                    s.HasSite = false;
                }
                s.Risk = RiskMap.RiskAt(f.Hq, s.Ground, RiskBands.Low);
                s.EnemyNear = LogisticsDirector.IsEnemyGroundNear(f.Hq, new XZ(s.At.x, s.At.z), EnemyMeters);
                f.List.Add(s);
            }
            foreach (uint id in Gone)
            {
                f.ById.Remove(id);
            }
        }

        private static bool Usable(FactionHQ hq, Unit u) => u != null && !u.disabled && u.NetworkHQ == hq && !(u is Aircraft);

        private static FieldSupply See(FactionPoints f, Unit u)
        {
            uint id = u.persistentID.Id;
            if (!f.ById.TryGetValue(id, out FieldSupply s))
            {
                s = new FieldSupply { Id = id, Name = u.definition != null ? u.definition.unitName : u.unitName };
                f.ById[id] = s;
            }
            if (!s.Seen)
            {
                s.Rearmer = null;
                s.Refueler = null;
            }
            s.Unit = u;
            s.Seen = true;
            return s;
        }

        /// <summary>False for points that belong to an airbase with hangars, and for ships without a landing deck.</summary>
        private static bool Locate(FactionHQ hq, FieldSupply s)
        {
            s.Ship = null;
            bool ship = s.Unit is Ship;
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.disabled || ab.center == null)
                {
                    continue;
                }
                bool hangars = ab.hangars != null && ab.hangars.Count > 0;
                if (ship)
                {
                    if (ab.TryGetAttachedUnit(out Unit owner) && owner == s.Unit)
                    {
                        s.Ship = hangars || ab.verticalLandingPoints == null || ab.verticalLandingPoints.Length == 0 ? null : ab;
                        return s.Ship != null;
                    }
                }
                else if (hangars && !ab.AttachedAirbase
                    && FastMath.InRange(s.At, ab.center.GlobalPosition(), ab.GetRadius() + BaseMarginMeters))
                {
                    return false;
                }
            }
            return !ship;
        }

        /// <param name="slack">How much nearer to a supplier the landing place may still turn out to be.</param>
        private static FieldNeed GivesAt(FactionHQ hq, FieldSupply s, GlobalPosition at, float slack)
        {
            FieldNeed gives = s.Rearmer != null && FastMath.InRange(at, s.Rearmer.GetPosition(), s.Rearmer.Range * RangeShare + slack)
                ? FieldNeed.Ammo : FieldNeed.None;
            for (int i = 0; i < Refuelers.Count; i++)
            {
                Refueler r = Refuelers[i];
                if (r != null && Usable(hq, RefuelerUnit(r))
                    && FastMath.InRange(at, r.transform.GlobalPosition(), RefuelerRange(r) * RangeShare + slack))
                {
                    return gives | FieldNeed.Fuel;
                }
            }
            return gives;
        }

        public static bool IsStill(FieldSupply s) => s.Unit.speed <= StillSpeed;

        /// <summary>A free deck that is large enough; null = none.</summary>
        public static Airbase.VerticalLandingPoint FreePad(FieldSupply s, Aircraft aircraft)
        {
            Airbase.VerticalLandingPoint best = null;
            foreach (Airbase.VerticalLandingPoint pad in s.Ship.verticalLandingPoints)
            {
                if (pad != null && pad.point != null && pad.size > aircraft.maxRadius && pad.IsAvailable() && !pad.IsOccupied(aircraft)
                    && (best == null || pad.size > best.size))
                {
                    best = pad;
                }
            }
            return best;
        }

        /// <summary>
        /// Finds flat, free ground near a supply point on land: first where both ammunition and fuel are in reach. Up to 36 places are looked at,
        /// so the caller asks for one point at a time.
        /// </summary>
        public static bool FindSite(FactionHQ hq, FieldSupply s, Aircraft self, float now)
        {
            if (s.HasSite)
            {
                return true;
            }
            if (now < s.NoSiteUntil)
            {
                return false;
            }
            float range = s.Rearmer != null ? s.Rearmer.Range : RefuelerRange(s.Refueler);
            float far = Mathf.Min(FurthestSite, range * RangeShare);
            int bestGives = -1;
            float bestSlope = MaxSlope;
            for (int ring = 0; ring < 3; ring++)
            {
                float r = Mathf.Lerp(Mathf.Min(NearestSite, far), far, ring / 2f);
                for (int k = 0; k < 12; k++)
                {
                    float ang = k / 12f * Mathf.PI * 2f;
                    var probe = new GlobalPosition(s.At.x + Mathf.Cos(ang) * r, s.At.y, s.At.z + Mathf.Sin(ang) * r);
                    if (!LogisticsDirector.TryFlatGround(hq, probe, MaxSlope, out GlobalPosition ground, out float slope, noBuildings: true))
                    {
                        continue;
                    }
                    int gives = (int)GivesAt(hq, s, ground, 0f);
                    if (gives == 0 || gives < bestGives || (gives == bestGives && slope >= bestSlope) || !IsClear(ground, self) || !IsLevelAround(ground))
                    {
                        continue;
                    }
                    bestGives = gives;
                    bestSlope = slope;
                    s.Site = ground;
                    s.HasSite = true;
                }
            }
            if (!s.HasSite)
            {
                s.NoSiteUntil = now + NoSiteSeconds;
                return false;
            }
            s.Gives = (FieldNeed)bestGives;
            return true;
        }

        /// <summary>No walls, roofs' edges or trees with a collider around the place.</summary>
        private static bool IsLevelAround(GlobalPosition site)
        {
            for (int k = 0; k < 8; k++)
            {
                float ang = k / 8f * Mathf.PI * 2f;
                float r = (k & 1) == 0 ? ClearMeters : ClearMeters * 0.6f;
                Vector3 local = new GlobalPosition(site.x + Mathf.Cos(ang) * r, site.y, site.z + Mathf.Sin(ang) * r).ToLocalPosition();
                if (!Physics.Linecast(local + Vector3.up * 200f, local - Vector3.up * 50f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                    || Mathf.Abs(hit.point.y - local.y) > ClearHeight)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>No other unit stands on the landing place.</summary>
        public static bool IsClear(GlobalPosition site, Aircraft self)
        {
            BattlefieldGrid.GetUnitsInRangeNonAlloc(site, 120f, NearUnits);
            bool clear = true;
            for (int i = 0; i < NearUnits.Count && clear; i++)
            {
                Unit u = NearUnits[i];
                if (u == null || u.disabled || u == self || u is Missile || (u is Aircraft && u.radarAlt > 15f))
                {
                    continue;
                }
                // Large buildings have a radius far beyond their walls; IsLevelAround has looked at those.
                float reach = u is Building ? 0f : ClearMeters + Mathf.Min(u.maxRadius, ClearMeters);
                clear = FastMath.OutOfRange(u.GlobalPosition(), site, reach);
            }
            NearUnits.Clear();
            return clear;
        }
    }
}
