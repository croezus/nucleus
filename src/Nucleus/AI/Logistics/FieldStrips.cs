using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Strips away from airbases where a C-75 can land with rockets (<c>FieldStolState</c>), found on demand around the place the cargo is for.
    /// One search at a time, a few rays per frame; the ground is looked at once, everything that moves again on every use.
    /// </summary>
    internal static class FieldStrips
    {
        /// <summary>Vehicles drive the rest.</summary>
        public const float FieldRadius = 3000f;
        /// <summary>A delivery to a place that is not on the top itself: vehicles do not get down everywhere.</summary>
        public const float HilltopRadius = 600f;
        private const int PlacesPerFrame = 400;
        private const int RaysPerFrame = 120;
        private const float SameTarget = 300f;
        private const double RetrySeconds = 600.0;
        private const double BlockedSeconds = 60.0;
        private const double ClosedSeconds = 300.0;
        private const double ForgetSeconds = 900.0;
        private const float EnemyMeters = 4000f;
        private const float HalfWidth = 45f;

        private sealed class Entry
        {
            public FactionHQ Hq;
            public XZ Target;
            public bool Height;
            public StolSearch Search;
            public double UsedAt;
            /// <summary>No new search before this time.</summary>
            public double RetryAt;
            public bool Found;
            public StolSite Site;
        }

        private static readonly List<Entry> Entries = new List<Entry>(16);
        private static readonly List<(XZ middle, double until)> Closed = new List<(XZ, double)>(8);
        private static readonly List<Unit> NearUnits = new List<Unit>(32);

        public static void Reset()
        {
            Entries.Clear();
            Closed.Clear();
            NearUnits.Clear();
        }

        /// <summary>A usable strip near <paramref name="target"/>. False while the search goes on or when there is none.</summary>
        /// <param name="wantHeight">The place may be moved to a hilltop anywhere in reach (an outpost), which comes before a field.</param>
        public static bool TryGet(FactionHQ hq, XZ target, bool wantHeight, out StolSite site, out bool pending)
        {
            site = default;
            pending = false;
            if (hq == null || !LogisticsConfig.FieldLandingOn || !TerrainMap.IsReady)
            {
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            Entry e = null;
            for (int i = 0; e == null && i < Entries.Count; i++)
            {
                Entry x = Entries[i];
                e = x.Hq == hq && x.Height == wantHeight && (XZ.Distance(x.Target, target) < SameTarget
                    || (x.Found && XZ.Distance(MiddleOf(in x.Site), target) < 1.0)) ? x : null;
            }
            if (e == null)
            {
                e = new Entry { Hq = hq, Target = target, Height = wantHeight };
                Entries.Add(e);
            }
            e.UsedAt = now;
            if (e.Search != null)
            {
                pending = true;
                return false;
            }
            if (e.Found)
            {
                if (IsFree(hq, e.Site, null))
                {
                    site = e.Site;
                    return true;
                }
                e.Found = false;
                e.RetryAt = now + BlockedSeconds;
            }
            if (now >= e.RetryAt)
            {
                e.Search = Begin(e);
                pending = true;
            }
            return false;
        }

        private static string _blocked;

        private static StolSearch Begin(Entry e)
        {
            float hills = LogisticsConfig.FieldLandingHilltops.Value ? e.Height ? FieldRadius : HilltopRadius : 0f;
            FactionHQ hq = e.Hq;
            return new StolSearch(e.Target.X, e.Target.Z, FieldRadius, hills, e.Height, TerrainMap.GroundAt, Ground, s => IsFree(hq, s, null));
        }

        /// <summary>The next step of the oldest search; every frame, server only.</summary>
        public static void Tick()
        {
            if (Entries.Count == 0)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (Entries[i].Hq == null || now - Entries[i].UsedAt > ForgetSeconds)
                {
                    Entries.RemoveAt(i);
                }
            }
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                if (e.Search == null)
                {
                    continue;
                }
                if (!TerrainMap.IsReady)
                {
                    return;
                }
                e.Search.Step(PlacesPerFrame, RaysPerFrame);
                if (e.Search.Done)
                {
                    e.Found = e.Search.Found;
                    e.Site = e.Search.Result;
                    e.RetryAt = now + RetrySeconds;
                    LogisticsDirector.TraceStrip(e.Hq, e.Found ? "strip_found" : "strip_none", in e.Site, e.Target, e.Search.Rays, e.Search.Candidates, _blocked);
                    _blocked = null;
                    e.Search = null;
                }
                return;
            }
        }

        /// <summary>A landing there failed: another strip for the next one.</summary>
        public static void Close(in StolSite site)
        {
            Closed.Add((MiddleOf(in site), Time.timeSinceLevelLoad + ClosedSeconds));
        }

        public static XZ MiddleOf(in StolSite s)
        {
            StolSites.Direction(s.Heading, out double dx, out double dz);
            return new XZ(s.X + dx * s.Length * 0.5, s.Z + dz * s.Length * 0.5);
        }

        /// <summary>No units, runways, enemies or known danger there, and no other plane on its way to it.</summary>
        public static bool IsFree(FactionHQ hq, StolSite s, Aircraft self)
        {
            string why = Blocker(hq, in s, self);
            _blocked = why ?? _blocked;
            return why == null;
        }

        private static string Blocker(FactionHQ hq, in StolSite s, Aircraft self)
        {
            XZ middle = MiddleOf(in s);
            double now = Time.timeSinceLevelLoad;
            for (int i = Closed.Count - 1; i >= 0; i--)
            {
                if (now > Closed[i].until)
                {
                    Closed.RemoveAt(i);
                }
                else if (XZ.Distance(Closed[i].middle, middle) < SameTarget)
                {
                    return "closed";
                }
            }
            StolSites.Direction(s.Heading, out double dx, out double dz);
            float alr = LogisticsDirector.TransportAlr(plane: true);
            for (float a = -3000f; a <= 3000f; a += 1500f)
            {
                if (RiskMap.RiskAt(hq, At(in s, dx, dz, a), RiskBands.Low) > alr)
                {
                    return "risk";
                }
            }
            for (float a = 0f; a <= StolSites.FieldRunMeters; a += 150f)
            {
                if (LogisticsDirector.IsNearAnyRunway(hq, At(in s, dx, dz, a), 90f))
                {
                    return "runway";
                }
            }
            return LogisticsDirector.IsEnemyGroundNear(hq, middle, EnemyMeters) ? "enemy"
                : LogisticsDirector.IsStripTaken(middle, SameTarget, self) ? "taken"
                : UnitsOn(in s, dx, dz, self) ? "units" : null;
        }

        private static GlobalPosition At(in StolSite s, double dx, double dz, float along)
        {
            return new GlobalPosition((float)(s.X + dx * along), s.Y, (float)(s.Z + dz * along));
        }

        private static bool UnitsOn(in StolSite s, double dx, double dz, Aircraft self)
        {
            float end = s.Hilltop ? s.Length : StolSites.FieldRunMeters;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(At(in s, dx, dz, end * 0.5f), end * 0.5f + 200f, NearUnits);
            bool taken = false;
            for (int i = 0; i < NearUnits.Count && !taken; i++)
            {
                Unit u = NearUnits[i];
                if (u == null || u.disabled || u == self || u is Missile || u is Building || (u is Aircraft && u.radarAlt > 15f))
                {
                    continue; // the rays have seen the buildings
                }
                GlobalPosition p = u.GlobalPosition();
                double x = p.x - s.X;
                double z = p.z - s.Z;
                double along = x * dx + z * dz;
                double side = x * dz - z * dx;
                taken = along > -100.0 && along < end + 50.0 && System.Math.Abs(side) < HalfWidth;
            }
            NearUnits.Clear();
            return taken;
        }

        /// <summary>The highest solid thing there, m; NaN = water.</summary>
        private static float Ground(double x, double z)
        {
            Vector3 local = new GlobalPosition((float)x, 0f, (float)z).ToLocalPosition();
            return Physics.Linecast(local + Vector3.up * 3000f, local - Vector3.up * 100f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                && hit.point.y > Datum.LocalSeaY + 1.5f ? hit.point.ToGlobalPosition().y : float.NaN;
        }
    }
}
