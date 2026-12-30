using System;
using System.Collections.Generic;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ logistics: the situation and the director's own requests

        private const double LaunchMemorySeconds = 600.0;
        private const float FreshGroundSeconds = 90f;

        private static readonly Dictionary<string, int> LaunchCounts = new Dictionary<string, int>(16, StringComparer.Ordinal);
        private static readonly List<XZ> FreshEnemyVehicles = new List<XZ>(64);
        private static readonly List<XZ> OwnArmor = new List<XZ>(64);

        /// <summary>The situation logistics weighs its needs by (<see cref="LogisticsPriorities"/>); null = no weights.</summary>
        public static LogisticsPicture LogisticsPictureOf(FactionHQ hq) => StateOf(hq)?.Logistics;

        /// <summary>A sortie of the director starts from <paramref name="airbase"/>.</summary>
        internal static void RecordLaunch(DirectorState s, Airbase airbase, double now)
        {
            s.Launches.Add(new KeyValuePair<string, double>(LogisticsDirector.AirbaseKey(airbase), now));
        }

        private static void UpdateLogisticsPicture(DirectorState s, double now)
        {
            if (!LogisticsConfig.On || !LogisticsConfig.SituationPriorities.Value)
            {
                s.Logistics = null;
                return;
            }
            var picture = new LogisticsPicture();
            ReadGroundForces(s.Hq);
            LaunchCounts.Clear();
            s.Launches.RemoveAll(l => now - l.Value > LaunchMemorySeconds);
            for (int i = 0; i < s.Launches.Count; i++)
            {
                LaunchCounts.TryGetValue(s.Launches[i].Key, out int n);
                LaunchCounts[s.Launches[i].Key] = n + 1;
            }
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab != null && ab.center != null && !ab.disabled && ab.CurrentHQ != null && ab.CurrentHQ != s.Hq)
                {
                    GlobalPosition p = ab.center.GlobalPosition();
                    picture.EnemyBases.Add(new XZ(p.x, p.z));
                }
            }
            foreach (Airbase ab in s.Hq.GetAirbases())
            {
                if (ab == null || ab.AttachedAirbase || ab.disabled)
                {
                    continue;
                }
                GlobalPosition p = ab.center != null ? ab.center.GlobalPosition() : ab.transform.GlobalPosition();
                var pos = new XZ(p.x, p.z);
                picture.Bases.Add(new BaseSituation
                {
                    Key = LogisticsDirector.AirbaseKey(ab),
                    Position = pos,
                    Falling = LogisticsPriorities.IsFalling(CountNear(FreshEnemyVehicles, pos), CountNear(OwnArmor, pos)),
                });
            }
            string main = LogisticsPriorities.MainBaseOf(LaunchCounts, s.Logistics?.MainBase);
            picture.MainBase = picture.TryGetBase(main, out _) ? main : null; // a lost one is none
            for (int i = 0; i < s.Operations.Count; i++)
            {
                if (s.Operations[i].Active)
                {
                    picture.Operations.Add(new OperationArea { Id = s.Operations[i].Id, Position = s.Operations[i].Pos });
                }
            }
            s.Logistics = picture;
        }

        /// <summary>Enemy vehicles seen lately and the own armour.</summary>
        private static void ReadGroundForces(FactionHQ hq)
        {
            FreshEnemyVehicles.Clear();
            OwnArmor.Clear();
            float now = Time.timeSinceLevelLoad;
            foreach (KeyValuePair<uint, Known> kv in KnownGround)
            {
                if (kv.Value.Unit is GroundVehicle v && hq.trackingDatabase.TryGetValue(v.persistentID, out TrackingInfo info) && info != null
                    && now - info.lastSpottedTime <= FreshGroundSeconds)
                {
                    FreshEnemyVehicles.Add(kv.Value.Pos);
                }
            }
            foreach (PersistentID id in hq.factionUnits)
            {
                if (UnitRegistry.TryGetUnit(id, out Unit u) && u is GroundVehicle own && !own.disabled
                    && LogisticsCatalog.RoleOf(own.definition) == GroundRole.Armor)
                {
                    GlobalPosition p = own.GlobalPosition();
                    OwnArmor.Add(new XZ(p.x, p.z));
                }
            }
        }

        private static int CountNear(List<XZ> places, XZ pos)
        {
            int n = 0;
            for (int i = 0; i < places.Count; i++)
            {
                n += XZ.Distance(places[i], pos) <= LogisticsPriorities.FallingMeters ? 1 : 0;
            }
            return n;
        }

        /// <summary>
        /// 0.35 (Phase L2): posts operational logistics deployment requests (<c>ForwardAd</c>, <c>BaseGarrison</c>,
        /// <c>AirbaseCapture</c>) to <see cref="LogisticsDirector"/> based on <c>RiskMap</c>, threatened
        /// owned airbases, and weakly held foreign airbases.
        /// </summary>
        private static void ProduceLogisticsDeployments(DirectorState s, double now)
        {
            if (!LogisticsConfig.On || (LogisticsConfig.DirectorDeployments != null && !LogisticsConfig.DirectorDeployments.Value)
                || s == null || s.Hq == null)
            {
                return;
            }
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            float transportAlr = LogisticsDirector.TransportAlr(plane: false);

            // 1. Threatened owned land airbases: BaseGarrison (enemy ground within 6 km) & ForwardAd (elevated air threat).
            foreach (Airbase ab in s.Hq.GetAirbases())
            {
                if (ab == null || ab.AttachedAirbase || ab.disabled)
                {
                    continue;
                }
                GlobalPosition abGp = ab.center != null ? ab.center.GlobalPosition() : ab.transform.GlobalPosition();
                XZ abPos = new XZ(abGp.x, abGp.z);
                string abKey = LogisticsDirector.AirbaseKey(ab);

                int nearEnemyGround = 0;
                foreach (KeyValuePair<uint, Known> kv in KnownGround)
                {
                    if (XZ.Distance(abPos, kv.Value.Pos) <= 6000.0)
                    {
                        nearEnemyGround++;
                    }
                }
                if (nearEnemyGround > 0)
                {
                    float prio = LogisticsPlanner.ComputePriority(LogisticsNeedKind.BaseGarrison, nearEnemyGround);
                    LogisticsDirector.PostDirectorNeed(
                        s.Hq, LogisticsNeedKind.BaseGarrison,
                        CargoKind.Armor, GroundRole.Armor,
                        abPos, prio, desiredCount: 2, holdOnDrop: true, // released by LogisticsDirector when this request stops
                        anchorKey: "garrison_" + abKey, now: now,
                        rallyPoint: abPos, hasRallyPoint: true, groundOnly: true);
                }

                if (grid != null)
                {
                    float airRisk = grid.RiskAt(abPos.X, abPos.Z, RiskBands.General);
                    if (airRisk >= 0.22f)
                    {
                        float prio = LogisticsPlanner.ComputePriority(LogisticsNeedKind.ForwardAd, 2);
                        LogisticsDirector.PostDirectorNeed(
                            s.Hq, LogisticsNeedKind.ForwardAd,
                            CargoKind.AirDefence, GroundRole.AirDefence,
                            abPos, prio, desiredCount: 2, holdOnDrop: true,
                            anchorKey: "fwdad_" + abKey, now: now);
                    }
                }
            }

            if (LogisticsConfig.AirbaseCapture.Value)
            {
                ProduceCapture(s, now, grid, transportAlr);
            }
        }

        private const float CaptureAirDefenceMeters = 6000f;

        /// <summary>
        /// 2. AirbaseCapture: the best enemy or neutral airbase that can be taken from the air. Strength and defence are counted from what the
        /// faction knows. LogisticsDirector decides by stance whether it is flown; off the offensive an easy one goes before a better one
        /// that would not be flown (tracker #162).
        /// </summary>
        private static void ProduceCapture(DirectorState s, double now, RiskGrid grid, float maxRisk)
        {
            Airbase best = null;
            XZ bestPos = default;
            float bestScore = float.MinValue;
            bool bestEasy = false;
            bool easyFirst = AirbaseSurvey.StanceOf(s.Hq) != LogisticsStance.Offensive;
            foreach (KeyValuePair<string, Airbase> kv in FactionRegistry.airbaseLookup)
            {
                Airbase ab = kv.Value;
                if (ab == null || ab.AttachedAirbase || ab.disabled || ab.center == null || ab.capture == null || ab.CurrentHQ == s.Hq
                    || ab.SavedAirbase == null || !ab.SavedAirbase.Capturable)
                {
                    continue;
                }
                GlobalPosition gp = ab.center.GlobalPosition();
                var pos = new XZ(gp.x, gp.z);
                XZ home = NearestAirbase(s.Hq, pos);
                double distance = XZ.Distance(home, pos);
                if (distance < 1.0)
                {
                    return; // NearestAirbase returns the target itself when the faction has no airbase
                }
                float risk = grid != null ? grid.RiskAt(pos.X, pos.Z, RiskBands.Low) : 0f;
                int airDefence = 0;
                foreach (KeyValuePair<uint, Known> known in KnownGround)
                {
                    if (known.Value.Unit != null && XZ.Distance(known.Value.Pos, pos) <= CaptureAirDefenceMeters
                        && LogisticsCatalog.AdRolesOf(known.Value.Unit.definition) != AdRole.None)
                    {
                        airDefence++;
                    }
                }
                bool objective = CaptureAirbases.Count > 0 && MinDistTo(pos, CaptureAirbases) <= 2000.0;
                float score = CaptureMath.TargetScore(objective, risk, maxRisk, (float)distance, airDefence);
                if (float.IsNaN(score))
                {
                    continue;
                }
                bool easy = CaptureMath.IsEasy(risk, maxRisk, (float)distance, airDefence);
                if (easyFirst && easy != bestEasy ? easy : score > bestScore)
                {
                    best = ab;
                    bestPos = pos;
                    bestScore = score;
                    bestEasy = easy;
                }
            }
            if (best == null)
            {
                return;
            }
            float strength = CaptureStrengthFor(s.Hq, best, bestPos);
            string key = best.SavedAirbase.UniqueName;
            LogisticsDirector.PostDirectorNeed(
                s.Hq, LogisticsNeedKind.AirbaseCapture,
                CargoKind.Troops, GroundRole.Other,
                bestPos, LogisticsPlanner.ComputePriority(LogisticsNeedKind.AirbaseCapture, 1),
                desiredCount: 1, holdOnDrop: true,
                anchorKey: LogisticsDirector.CapturePrefix + key, now: now, minStrength: strength, easyCapture: bestEasy);
        }

        private static float CaptureStrengthFor(FactionHQ hq, Airbase ab, XZ pos)
        {
            float others = 0f;
            float defence = ab.SavedAirbase.CaptureDefense;
            bool held = ab.CurrentHQ != null;
            for (int i = 0; ab.buildings != null && i < ab.buildings.Count; i++)
            {
                Building b = ab.buildings[i];
                if (b != null && !b.disabled)
                {
                    defence += Math.Max(0f, b.CaptureDefense);
                }
            }
            foreach (KeyValuePair<uint, Known> known in KnownGround)
            {
                Unit u = known.Value.Unit;
                if (u == null || u is Building || XZ.Distance(known.Value.Pos, pos) > ab.SavedAirbase.CaptureRange)
                {
                    continue;
                }
                others += Math.Max(0f, u.CaptureStrength);
                defence += held && u.NetworkHQ == ab.CurrentHQ ? Math.Max(0f, u.CaptureDefense) : 0f;
            }
            float toWin = CaptureMath.BalanceToWin(held, ab.capture.controlBalance, ab.capture.capturingHQ == hq);
            return CaptureMath.StrengthNeeded(toWin, CaptureMath.PlannedSeconds, others, defence);
        }
    }
}
