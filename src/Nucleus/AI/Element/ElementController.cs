using System;
using System.Collections.Generic;
using System.Text;
using Nucleus.AI.Brain;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Element;
using XZ = Nucleus.Pure.Risk.XZ;
using UnityEngine;

namespace Nucleus.AI.Element
{
    /// <summary>A bot's place in its pair (<c>BotState.Element</c>); null while the bot flies single.</summary>
    internal sealed class ElementSlot
    {
        public ElementPair Element;

        /// <summary>0 = lead, 1 = wing.</summary>
        public int Slot;

        public ElementTask Task;

        public BotState Partner => Element.Bots[1 - Slot];
    }

    /// <summary>One two-ship element (Stage 3 / 0.18.0). Slot 0 is the lead.</summary>
    internal sealed class ElementPair
    {
        public int Id;
        public string Faction;
        public readonly uint[] ProfileGroup = new uint[8];
        public int ProfileGroupN;
        /// <summary>V32: what the running profile was chosen for: the defensive role and radar missiles of the lead.</summary>
        public bool ProfileDefensive;
        public bool ProfileRadar;
        public float ProfileAt;
        public readonly BotState[] Bots = new BotState[2];
        public readonly PairPlan Plan = new PairPlan();
        public readonly SlotInput[] Inputs = new SlotInput[2];
        public readonly ElementTask[] Tasks = new ElementTask[2];

        public float NextTick;
        public float FarSince = float.NaN;
        public float StateLostSince = float.NaN;
        public float FormedAt;
        public PairState State;
        public uint SortT0;
        public uint SortT1;
        public int GroupSize;

        public readonly bool[] LastValid = new bool[2];
        public readonly BvrStep[] LastStep = new BvrStep[2];
        public readonly Tactic[] LastTactic = new Tactic[2];
        public readonly uint[] LastTarget = new uint[2];
    }

    /// <summary>
    /// Stage 3 (0.18.0): selective two-ship coordination (Auto = compatible nearby A-A fighters + packages; PackageOnly = packages only)
    /// plus universal Clear-Six ally protection for both pair partners and nearby friendly strikers/bombers. Server only.
    /// </summary>
    internal static class ElementController
    {
        private const string ReasonPackage = "package";
        private const string ReasonProximity = "proximity";
        private const string ReasonDead = "dead";
        private const string ReasonState = "state";
        private const string ReasonRtb = "rtb";
        private const string ReasonRole = "role";
        private const string ReasonFar = "far";
        private const string ReasonOff = "off";
        private const string Formed = "formed";
        private const string Broken = "broken";
        private const string Latched = "latched";
        private const string Applied = "applied";
        private const string Swap = "swap";

        /// <summary>A task older than this is ignored by the brain, s.</summary>
        public const float TaskMaxAge = 3f;

        private static readonly List<ElementPair> Elements = new List<ElementPair>(16);
        private static readonly List<ElementCandidate> Candidates = new List<ElementCandidate>(32);
        private static readonly Dictionary<uint, BotState> CandidateBots = new Dictionary<uint, BotState>(32);
        private static readonly List<PairResult> Pairs = new List<PairResult>(16);
        private static readonly Bandit[] Bandits = new Bandit[2 * PilotBrain.MaxContacts];
        private static readonly uint[] GroupIds = new uint[16];

        private static float _nextRegroup;
        private static bool _wasOn;
        private static int _nextId = 1;

        public static IReadOnlyList<ElementPair> All => Elements;

        // ---------------------------------------------------------------- tick

        public static void Tick()
        {
            if (!ElementConfig.On || !Session.Started || !Net.NetRole.IsServer)
            {
                if (_wasOn)
                {
                    _wasOn = false;
                    ReleaseAll(ReasonOff);
                    ModLog.Info(Subsystem.Element, "Elements off: every brain flies solo.");
                }
                return;
            }
            _wasOn = true;
            float now = Time.timeSinceLevelLoad;
            long perf = Perf.Begin(Subsystem.Element);
            try
            {
                if (now >= _nextRegroup)
                {
                    _nextRegroup = now + ElementConfig.RegroupSeconds.Value;
                    Regroup(now);
                }
                for (int i = Elements.Count - 1; i >= 0; i--)
                {
                    ElementPair e = Elements[i];
                    string why = Lost(e, now);
                    if (why != null)
                    {
                        Break(e, why);
                        continue;
                    }
                    if (now < e.NextTick)
                    {
                        continue;
                    }
                    e.NextTick = now + ElementConfig.TickSeconds.Value;
                    try
                    {
                        Run(e, now);
                    }
                    catch (Exception ex)
                    {
                        PatchGuard.Report("ElementController.Run", ex, e.Bots[0] != null ? e.Bots[0].Aircraft : null);
                        Break(e, "fault");
                    }
                }
            }
            finally
            {
                Perf.End(Subsystem.Element, perf);
            }
        }

        public static void Reset()
        {
            for (int i = 0; i < Elements.Count; i++)
            {
                ElementPair e = Elements[i];
                for (int k = 0; k < 2; k++)
                {
                    if (e.Bots[k] != null)
                    {
                        e.Bots[k].Element = null;
                    }
                }
            }
            Elements.Clear();
            Candidates.Clear();
            CandidateBots.Clear();
            Pairs.Clear();
            Array.Clear(Bandits, 0, Bandits.Length);
            _nextRegroup = 0f;
            _wasOn = false;
            _nextId = 1;
        }

        private static void ReleaseAll(string reason)
        {
            for (int i = Elements.Count - 1; i >= 0; i--)
            {
                Break(Elements[i], reason);
            }
            Reset();
        }

        public static void OnBotOut(BotState bot, string reason)
        {
            if (bot?.Element != null)
            {
                Break(bot.Element.Element, reason.StartsWith("death", StringComparison.Ordinal) ? ReasonDead : reason);
            }
        }

        /// <summary>True while this bot is in an active fighting two-ship element (do not divert to another task).</summary>
        public static bool Busy(BotState bot)
        {
            if (bot?.Element == null)
            {
                return false;
            }
            PairState st = bot.Element.Element.State;
            return st == PairState.Engaged || st == PairState.Defending;
        }

        // ---------------------------------------------------------------- pairing

        public static bool Usable(BotState bot)
        {
            if (bot == null || bot.DeathReported || !bot.IsPlane || (object)bot.Aircraft == null || bot.Aircraft == null || bot.Aircraft.disabled)
            {
                return false;
            }
            if (PilotProfile.Loadout(bot).IsAwacs
                || (bot.Assignment != null && (bot.Assignment.Role == Pure.Director.MissionType.Awacs || bot.Assignment.Role == Pure.Director.MissionType.Soj)))
            {
                return false;
            }
            Pilot pilot = bot.Pilot;
            return bot.Hosted != null && !bot.Brain.Disabled && pilot != null && pilot.AICombatState != null
                && ReferenceEquals(pilot.currentState, pilot.AICombatState);
        }

        private static string Lost(ElementPair e, float now)
        {
            bool anyNullState = false;
            for (int k = 0; k < 2; k++)
            {
                BotState b = e.Bots[k];
                if (b == null || b.DeathReported || (object)b.Aircraft == null || b.Aircraft == null || b.Aircraft.disabled
                    || (b.Pilot != null && b.Pilot.ejected))
                {
                    return ReasonDead;
                }
                if (b.Brain.ShouldRtb || b.UpgradeRtb
                    || (b.Pilot != null && b.Pilot.AILandingState != null && ReferenceEquals(b.Pilot.currentState, b.Pilot.AILandingState)))
                {
                    return ReasonRtb;
                }
                if (PilotProfile.Loadout(b).IsAwacs
                    || (b.Assignment != null && (b.Assignment.Role == Pure.Director.MissionType.Awacs || b.Assignment.Role == Pure.Director.MissionType.Soj)))
                {
                    return ReasonRole;
                }
                if (!Usable(b))
                {
                    // M8: vanilla clears pilot.currentState = null 0.3-1.0 s before DeathReported/ejected fires;
                    // hold briefly so deaths are reported as "dead" instead of spurious "state" breaks.
                    if (b.Pilot != null && b.Pilot.currentState == null)
                    {
                        anyNullState = true;
                        continue;
                    }
                    return ReasonState;
                }
            }
            if (anyNullState)
            {
                if (float.IsNaN(e.StateLostSince))
                {
                    e.StateLostSince = now;
                    return null;
                }
                return now - e.StateLostSince >= 1.5f ? ReasonState : null;
            }
            e.StateLostSince = float.NaN;
            return null;
        }

        private static ElementCandidate CandidateOf(BotState bot, float now)
        {
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            LoadoutInfo lo = PilotProfile.Loadout(bot);
            AirLoadout air = AirLoadouts.Get(bot.Aircraft, now);
            AircraftParameters ap = bot.Aircraft.GetAircraftParameters();
            Assignment job = bot.Assignment;
            bool airTask = job != null && !job.AwacsHunt && (job.Role == MissionType.Intercept || job.Role == MissionType.Cap && job.HasAnchor);
            XZ task = !airTask ? default : job.Role == MissionType.Cap ? job.Anchor : job.TargetPos;
            return new ElementCandidate
            {
                Id = bot.Id,
                Faction = bot.Faction,
                PackageId = bot.Assignment != null ? bot.Assignment.PackageId : 0,
                RoleKey = bot.Assignment != null ? 100 + (int)bot.Assignment.Role : (lo.IsStriker ? 1 : 0),
                HasAa = air.Armed,
                AirTask = airTask,
                TaskX = (float)task.X,
                TaskZ = (float)task.Z,
                MaxSpeed = ap.maxSpeed > 50f ? ap.maxSpeed : 300f,
                X = p.x,
                Y = p.y,
                Z = p.z,
                Skill = bot.Brain.Skill,
            };
        }

        private static void Regroup(float now)
        {
            float breakRadius = ElementConfig.BreakRadius.Value;
            for (int i = Elements.Count - 1; i >= 0; i--)
            {
                ElementPair e = Elements[i];
                if (Lost(e, now) != null)
                {
                    continue;
                }
                ElementCandidate a = CandidateOf(e.Bots[0], now);
                ElementCandidate b = CandidateOf(e.Bots[1], now);
                if (a.RoleKey != b.RoleKey || a.Faction != b.Faction)
                {
                    Break(e, ReasonRole);
                    continue;
                }
                if (Grouping.Keep(in a, in b, breakRadius))
                {
                    e.FarSince = float.NaN;
                }
                else if (float.IsNaN(e.FarSince))
                {
                    e.FarSince = now;
                }
                else if (now - e.FarSince > ElementConfig.BreakSeconds.Value)
                {
                    Break(e, ReasonFar);
                }
            }

            Candidates.Clear();
            CandidateBots.Clear();
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                if (bot.Element != null || !Usable(bot) || bot.Brain.ShouldRtb || bot.UpgradeRtb)
                {
                    continue;
                }
                // M8: do not pair winchester non-strikers right before vanilla NoTarget switches them to landing.
                if (!AirLoadouts.Get(bot.Aircraft, now).Armed && !PilotProfile.Loadout(bot).IsStriker)
                {
                    continue;
                }
                Candidates.Add(CandidateOf(bot, now));
                CandidateBots[bot.Id] = bot;
            }
            if (Candidates.Count < 2)
            {
                return;
            }
            Grouping.Form(
                Candidates,
                ElementConfig.Pairing.Value,
                ElementConfig.PairRadius.Value,
                breakRadius,
                ElementConfig.MaxSpeedDiff.Value,
                Pairs);
            for (int i = 0; i < Pairs.Count; i++)
            {
                PairResult r = Pairs[i];
                if (CandidateBots.TryGetValue(r.Lead, out BotState lead) && CandidateBots.TryGetValue(r.Wing, out BotState wing))
                {
                    Form(lead, wing, r.Distance, r.ByPackage, now);
                }
            }
        }

        private static void Form(BotState lead, BotState wing, float dist, bool byPackage, float now)
        {
            var e = new ElementPair
            {
                Id = _nextId++,
                Faction = lead.Faction,
                FormedAt = now,
                NextTick = now + Rng.Main.Range(0f, ElementConfig.TickSeconds.Value),
            };
            e.Bots[0] = lead;
            e.Bots[1] = wing;
            lead.Element = new ElementSlot { Element = e, Slot = 0 };
            wing.Element = new ElementSlot { Element = e, Slot = 1 };
            Elements.Add(e);

            var t = TraceEvent.Of(Subsystem.Element, TraceKind.ElemForm);
            t.A = Formed;
            t.B = byPackage ? ReasonPackage : ReasonProximity;
            t.I0 = e.Id;
            t.I1 = wing.Id;
            t.F0 = dist;
            t.F1 = lead.Brain.Skill;
            t.F2 = wing.Brain.Skill;
            TraceLog.Emit(ref t, lead);
            ModLog.Info(Subsystem.Element, "Pair " + e.Id + ": lead " + lead.Label + ", wing " + wing.Label + " (" + t.B + ", " + Mathf.RoundToInt(dist) + " m).");
        }

        private static void Break(ElementPair e, string reason)
        {
            Elements.Remove(e);
            BotState lead = e.Bots[0];
            BotState wing = e.Bots[1];
            if (lead != null && lead.Element != null && ReferenceEquals(lead.Element.Element, e))
            {
                lead.Element = null;
            }
            if (wing != null && wing.Element != null && ReferenceEquals(wing.Element.Element, e))
            {
                wing.Element = null;
            }
            var t = TraceEvent.Of(Subsystem.Element, TraceKind.ElemForm);
            t.A = Broken;
            t.B = reason;
            t.I0 = e.Id;
            t.I1 = wing != null ? wing.Id : 0u;
            TraceLog.Emit(ref t, lead);
        }

        // ---------------------------------------------------------------- pair tick

        private static void Run(ElementPair e, float now)
        {
            int nBandits = CollectBandits(e, now);
            uint primary = PickPrimary(e, nBandits);
            GlobalPosition p0 = e.Bots[0].Aircraft.GlobalPosition();
            GlobalPosition p1 = e.Bots[1].Aircraft.GlobalPosition();
            float mx = 0.5f * (p0.x + p1.x);
            float mz = 0.5f * (p0.z + p1.z);

            int groupN = 0;
            uint t0 = 0, t1 = 0;
            float hx = 0f, hz = 1f;
            if (primary != 0 && FindBandit(nBandits, primary, out Bandit pb))
            {
                Sort.Look(mx, mz, pb.X, pb.Z, out hx, out hz);
                groupN = Sort.Group(Bandits, nBandits, primary, ElementConfig.GroupRadius.Value, hx, hz, GroupIds);
                float lat0 = Sort.LateralOf(p0.x, p0.z, mx, mz, hx, hz);
                float lat1 = Sort.LateralOf(p1.x, p1.z, mx, mz, hx, hz);
                Sort.Assign(GroupIds, groupN, lat0, lat1, out t0, out t1);
            }
            if (groupN != e.GroupSize || t0 != e.SortT0 || t1 != e.SortT1)
            {
                e.GroupSize = groupN;
                e.SortT0 = t0;
                e.SortT1 = t1;
                if (groupN > 0)
                {
                    var s = TraceEvent.Of(Subsystem.Element, TraceKind.ElemSort);
                    s.I0 = e.Id;
                    s.I1 = groupN;
                    s.F0 = t0;
                    s.F1 = t1;
                    TraceLog.Emit(ref s, e.Bots[0]);
                }
            }

            if (groupN == 0)
            {
                e.Plan.Reset();
                for (int i = 0; i < 2; i++)
                {
                    e.Tasks[i] = default;
                    e.Bots[i].Element.Task = default;
                    e.LastValid[i] = false;
                }
                e.State = PairState.Idle;
                return;
            }

            for (int i = 0; i < 2; i++)
            {
                uint slotTgt = i == 0 ? t0 : t1;
                GlobalPosition pi = i == 0 ? p0 : p1;
                float lat = Sort.LateralOf(pi.x, pi.z, mx, mz, hx, hz);
                e.Inputs[i] = BuildSlotInput(e.Bots[i], slotTgt, lat, now);
            }

            uint groupKey = GroupIds[0];
            if (e.Plan.Profile == PairProfile.None || !SameGroup(e, groupN) || RoleChanged(e, now))
            {
                StartProfile(e, groupN, groupKey, now);
            }

            MachineTuning tuning = ElementConfig.Tuning;
            MachineEvents ev = PairMachine.Step(e.Plan, e.Inputs, now, in tuning);
            TraceMachineEvents(e, in ev);

            PairMachine.Tasks(e.Plan, e.Inputs, t0, t1, now, in tuning, e.Tasks);

            // 0.18.0: check WVR Clear-Six between pair partners.
            for (int i = 0; i < 2; i++)
            {
                Unit help = FindPartnerAttacker(e.Bots[i], e.Bots[1 - i], now);
                e.Tasks[i].HelpTargetId = help != null ? help.persistentID.Id : 0u;
                e.Bots[i].Element.Task = e.Tasks[i];
                TraceTask(e, i);
            }

            e.State = ElementMath.StateOf(
                e.Inputs[0].Winchester, e.Inputs[1].Winchester,
                e.Bots[0].Brain.Mode == BrainMode.Separate, e.Bots[1].Brain.Mode == BrainMode.Separate,
                e.Inputs[0].Defending, e.Inputs[1].Defending,
                InFight(in e.Inputs[0]), InFight(in e.Inputs[1]));
        }

        private static bool InFight(in SlotInput x) => ElementMath.InFight(x.Engaged, x.Range, x.OwnBest, x.HisRdyn, x.InFlight > 0 || x.Supporting);

        private static int CollectBandits(ElementPair e, float now)
        {
            int n = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                PilotBrain b = e.Bots[slot].Brain;
                for (int i = 0; i < b.ContactCount && n < Bandits.Length; i++)
                {
                    ContactView v = b.Contacts[i];
                    if (v.Unit == null || v.Unit.disabled || BdaGuard.OutFor(v.Unit))
                    {
                        continue;
                    }
                    bool dup = false;
                    for (int k = 0; k < n; k++)
                    {
                        if (Bandits[k].Id == v.Id)
                        {
                            dup = true;
                            break;
                        }
                    }
                    if (dup)
                    {
                        continue;
                    }
                    GlobalPosition pos = v.PosAt(now);
                    Bandits[n++] = new Bandit { Id = v.Id, X = pos.x, Z = pos.z };
                }
            }
            return n;
        }

        private static uint PickPrimary(ElementPair e, int nBandits)
        {
            if (nBandits <= 0)
            {
                return 0;
            }
            for (int slot = 0; slot < 2; slot++)
            {
                Unit t = e.Bots[slot].Brain.Target;
                if (t is Aircraft && !t.disabled && FindBandit(nBandits, t.persistentID.Id, out _))
                {
                    return t.persistentID.Id;
                }
            }
            GlobalPosition p0 = e.Bots[0].Aircraft.GlobalPosition();
            uint best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < nBandits; i++)
            {
                float dx = Bandits[i].X - p0.x;
                float dz = Bandits[i].Z - p0.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = Bandits[i].Id;
                }
            }
            return best;
        }

        private static bool FindBandit(int n, uint id, out Bandit b)
        {
            for (int i = 0; i < n; i++)
            {
                if (Bandits[i].Id == id)
                {
                    b = Bandits[i];
                    return true;
                }
            }
            b = default;
            return false;
        }

        private static SlotInput BuildSlotInput(BotState bot, uint targetId, float lateral, float now)
        {
            PilotBrain b = bot.Brain;
            AirLoadout own = AirLoadouts.Get(bot.Aircraft, now);
            int ci = targetId != 0 ? b.FindContact(targetId) : -1;
            float range = ci >= 0 ? b.Contacts[ci].Range : (b.Geo.Valid ? b.Geo.Range : 99999f);
            float closure = ci >= 0 ? b.Contacts[ci].Closure : (b.Geo.Valid ? b.Geo.Closure : 0f);
            float hisBest = ci >= 0 ? b.Contacts[ci].HisBest : 0f;
            float hisIr = ci >= 0 ? b.Contacts[ci].HisIr : 0f;
            bool hot = ci >= 0 && b.Contacts[ci].Hot;
            bool spiked = ci >= 0 && b.Contacts[ci].Spiked;
            bool inHisRange = ci >= 0 && b.Contacts[ci].InHisRange;
            bool nonFighter = ci >= 0 && !b.Contacts[ci].Fighter;

            float rdyn = Ranges.Rdyn(own.BestRange, closure, own.BestSpeed);
            float rlaunch = Ranges.Rlaunch(rdyn, own.BestRange, b.Skill, nonFighter, hot && inHisRange,
                bot.Aircraft.GlobalPosition().y, MissileLaunch.MapSizeKm, false, own.HasRadarMissile);
            float mar = Ranges.Mar(hisBest, hisIr, b.Skill);
            float dor = Ranges.Dor(mar, closure);
            float hisSpeed = ci >= 0 && b.Contacts[ci].Unit is Aircraft bandit ? AirLoadouts.Get(bandit, now).BestSpeed : 0f;

            return new SlotInput
            {
                Alive = !bot.Aircraft.disabled,
                Engaged = own.Armed && (b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage || range > Ranges.WvrEntry(bot.Aircraft.GetAircraftParameters().turningRadius, hisIr)),
                Range = range,
                Mar = mar,
                Dor = dor,
                Rlaunch = rlaunch,
                OwnBest = own.BestRange,
                InFlight = b.Launch.InFlight,
                Supporting = b.Bvr.Supporting,
                Launched = !float.IsNegativeInfinity(b.Launch.LastLaunchAt),
                Hot = hot,
                SpikedHot = spiked && hot && inHisRange,
                Defending = BrainModes.IsDefensive(b.Mode),
                Winchester = !own.Armed,
                HisBest = hisBest,
                HisRdyn = Ranges.Rdyn(hisBest, closure, hisSpeed),
                Speed = bot.Aircraft.speed,
                Skill = b.Skill,
                Bravery = Mathf.Clamp01(bot.Aircraft.bravery),
                Lateral = lateral,
            };
        }

        private static bool SameGroup(ElementPair e, int groupN)
        {
            if (e.ProfileGroupN == 0)
            {
                return false;
            }
            for (int i = 0; i < groupN; i++)
            {
                for (int j = 0; j < e.ProfileGroupN; j++)
                {
                    if (GroupIds[i] == e.ProfileGroup[j])
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>V32: does the lead fly defensively because of the job (<see cref="BvrProfile.DefensiveRole"/>)?</summary>
        private static bool DefensiveLead(ElementPair e, AirLoadout own) =>
            BvrProfile.DefensiveRole(PilotProfile.Loadout(e.Bots[0]).IsStriker, e.Bots[0].Assignment?.Role ?? MissionType.None,
                own.HasRadarMissile, BvrProfile.Outranged(own.BestRange, e.Inputs[0].HisBest));

        /// <summary>V32: the lead's role or missiles changed: choose again, but not over a missile in the air or a pair that is turning away.</summary>
        private static bool RoleChanged(ElementPair e, float now)
        {
            // Without a contact his reach is unknown (0): no reason to change.
            if (now - e.ProfileAt < 10f || e.Inputs[0].HisBest <= 0f || e.Inputs[0].Supporting || e.Inputs[1].Supporting || e.Plan.Steps[0] == BvrStep.Pump || e.Plan.Steps[1] == BvrStep.Pump)
            {
                return false;
            }
            AirLoadout own = AirLoadouts.Get(e.Bots[0].Aircraft, now);
            return own.HasRadarMissile != e.ProfileRadar || DefensiveLead(e, own) != e.ProfileDefensive;
        }

        private static void StartProfile(ElementPair e, int groupN, uint groupKey, float now)
        {
            BotState lead = e.Bots[0];
            PilotBrain b = lead.Brain;
            AirLoadout own = AirLoadouts.Get(lead.Aircraft, now);
            bool defensive = DefensiveLead(e, own);
            e.ProfileDefensive = defensive;
            e.ProfileRadar = own.HasRadarMissile;
            e.ProfileAt = now;
            SlotInput s0 = e.Inputs[0];
            int ci = b.FindContact(groupKey);
            bool targetNonFighter = ci >= 0 && !b.Contacts[ci].Fighter;
            bool ownNonFighter = defensive || (!own.HasRadarMissile && lead.Aircraft.GetAircraftParameters().aircraftGLimit < 7.5f);

            var solo = new ProfileInputs
            {
                Skill = b.Skill,
                OwnBestRange = own.BestRange,
                HisBestRange = s0.HisBest,
                Outnumbered = groupN >= 3,
                TargetOutsideOwnRange = s0.Range > own.BestRange,
                OwnNonFighter = ownNonFighter,
                DefensiveRole = defensive,
                TargetNonFighter = targetNonFighter,
            };
            int score = BvrProfile.Score(in solo);
            var pi = new PairInputs
            {
                LeadSkill = b.Skill,
                OwnBestRange = own.BestRange,
                HisBestRange = s0.HisBest,
                Score = score,
                DefensiveRole = defensive,
                AirTask = BvrProfile.AirTask(lead.Assignment?.Role ?? MissionType.None),
                OwnNonFighter = ownNonFighter,
                TargetNonFighter = targetNonFighter,
                Range = s0.Range,
                Dor = s0.Dor,
                Rlaunch = s0.Rlaunch,
                OffsetOn = ElementConfig.Offset.Value,
                PincerOn = ElementConfig.Pincer.Value,
                GrinderOn = ElementConfig.Grinder.Value,
            };
            PairProfile chosen = PairChoice.Choose(in pi, Rng.Main.NextDouble());
            PairMachine.Start(e.Plan, chosen, groupKey, e.Inputs, now, ElementConfig.Tuning);
            e.ProfileGroupN = Math.Min(groupN, e.ProfileGroup.Length);
            for (int i = 0; i < e.ProfileGroupN; i++)
            {
                e.ProfileGroup[i] = GroupIds[i];
            }

            var t = TraceEvent.Of(Subsystem.Element, TraceKind.ElemProfile);
            t.A = ElementNames.Profile(chosen);
            t.B = defensive ? "striker" : "fighter";
            t.I0 = e.Id;
            t.I1 = groupKey;
            t.F0 = score;
            t.F1 = s0.Range;
            t.F2 = b.Skill;
            TraceLog.Emit(ref t, lead);
        }

        // ---------------------------------------------------------------- WVR Clear-Six (partner + nearby friendly strikers)

        /// <summary>
        /// 0.18.0: returns an enemy fighter chasing our pair partner OR a nearby friendly striker/bomber dead-six within
        /// <see cref="ElementConfig.ClearSixRange"/>, so a free A-A fighter breaks off to save the friendly.
        /// </summary>
        public static Unit FindClearSixTarget(BotState bot, float now)
        {
            if (bot == null || !ElementConfig.On || !ElementConfig.WvrClearSix.Value)
            {
                return null;
            }
            PilotBrain b = bot.Brain;
            if (BrainModes.IsDefensive(b.Mode) || !AirLoadouts.Get(bot.Aircraft, now).Armed)
            {
                return null;
            }
            // 1. Pair partner first.
            if (bot.Element != null)
            {
                Unit partnerAttacker = FindPartnerAttacker(bot, bot.Element.Partner, now);
                if (partnerAttacker != null)
                {
                    return partnerAttacker;
                }
            }
            // 2. Nearby friendly striker / bomber under attack (even for solo fighters!).
            float maxDist = ElementConfig.ClearSixRange.Value;
            IReadOnlyList<BotState> all = BotRegistry.All;
            Vector3 selfPos = bot.Aircraft.transform.position;
            Unit best = null;
            float bestDist = maxDist;
            for (int i = 0; i < all.Count; i++)
            {
                BotState ally = all[i];
                if (ReferenceEquals(ally, bot) || ally.Faction != bot.Faction || !Usable(ally))
                {
                    continue;
                }
                if (!PilotProfile.Loadout(ally).IsStriker)
                {
                    continue;
                }
                float d = Vector3.Distance(selfPos, ally.Aircraft.transform.position);
                if (d > bestDist)
                {
                    continue;
                }
                Unit attacker = FindPartnerAttacker(bot, ally, now);
                if (attacker != null)
                {
                    bestDist = d;
                    best = attacker;
                }
            }
            return best;
        }

        /// <summary>V33: how far from the partner a shooter is still answered (m); farther away the partner turns out of his missile's reach.</summary>
        private const float RadarHelpRange = 20000f;

        private static Unit FindPartnerAttacker(BotState helper, BotState ally, float now)
        {
            if (helper == null || ally == null || !Usable(ally))
            {
                return null;
            }
            PilotBrain ab = ally.Brain;
            bool inTrouble = ab.Mode == BrainMode.GunsDefence
                || (ab.Mode == BrainMode.Wvr && ab.Wvr.Branch == BfmBranch.Defensive)
                || ab.Mode == BrainMode.Separate
                || ab.Mode == BrainMode.MissileDefeat;
            if (!inTrouble)
            {
                return null;
            }
            int top = Perception.TopThreat(ab);
            if (top < 0)
            {
                return null;
            }
            ContactView v = ab.Contacts[top];
            if (v.Unit == null || v.Unit.disabled || BdaGuard.OutFor(v.Unit))
            {
                return null;
            }
            float distToAlly = Vector3.Distance(helper.Aircraft.transform.position, ally.Aircraft.transform.position);
            Vec3 allyPos = BrainContext.V(ally.Aircraft.GlobalPosition());
            Vec3 attPos = BrainContext.V(v.PosAt(now));
            float hisAta = Geometry.HisNoseOnUs(attPos, BrainContext.V(v.Fwd), allyPos);
            bool selfDef = BrainModes.IsDefensive(helper.Brain.Mode);
            bool selfArmed = AirLoadouts.Get(helper.Aircraft, now).Armed;
            // V33: he shoots from his missile's reach, not only from the six. Against a radar shooter only if the helper reaches him too.
            float reach = v.HisIr;
            if (ab.Mode == BrainMode.MissileDefeat && v.InHisRange
                && Vector3.Distance(helper.Aircraft.transform.position, v.PosAt(now).ToLocalPosition()) <= AirLoadouts.Get(helper.Aircraft, now).BestRange)
            {
                reach = RadarHelpRange;
            }
            return WvrSupport.ShouldClearSix(distToAlly, ElementConfig.ClearSixRange.Value, v.Range, hisAta, selfArmed, selfDef, reach)
                ? v.Unit
                : null;
        }

        // ---------------------------------------------------------------- overlay & trace helpers

        public static void Describe(StringBuilder sb, BotState bot)
        {
            if (bot?.Element == null)
            {
                return;
            }
            ElementSlot sl = bot.Element;
            ElementPair e = sl.Element;
            BotState partner = sl.Partner;
            sb.Append("Element #").Append(e.Id).Append(sl.Slot == 0 ? " lead" : " wing");
            if (partner != null)
            {
                sb.Append(" (with #").Append(partner.Id).Append(')');
            }
            sb.Append(' ').Append(ElementNames.PairName(e.Plan.Profile))
              .Append(' ').Append(ElementNames.Name(sl.Task.Tactic));
            if (sl.Task.TargetId != 0)
            {
                sb.Append(" sort=#").Append(sl.Task.TargetId);
            }
            if (sl.Task.HelpTargetId != 0)
            {
                sb.Append(" HELP=#").Append(sl.Task.HelpTargetId);
            }
            sb.Append('\n');
        }

        private static void TraceMachineEvents(ElementPair e, in MachineEvents ev)
        {
            if (ev.Swapped)
            {
                EmitLatch(e, e.Bots[e.Plan.Shooter], Swap, e.Plan.Steps[e.Plan.Shooter], e.Plan.Shooter);
            }
            if (ev.Latched0)
            {
                EmitLatch(e, e.Bots[0], Latched, e.Plan.PendingStep[0], 0);
            }
            if (ev.Latched1)
            {
                EmitLatch(e, e.Bots[1], Latched, e.Plan.PendingStep[1], 1);
            }
            if (ev.Applied0)
            {
                EmitLatch(e, e.Bots[0], Applied, e.Plan.Steps[0], 0);
            }
            if (ev.Applied1)
            {
                EmitLatch(e, e.Bots[1], Applied, e.Plan.Steps[1], 1);
            }
        }

        private static void EmitLatch(ElementPair e, BotState bot, string action, BvrStep step, int slot)
        {
            var t = TraceEvent.Of(Subsystem.Element, TraceKind.ElemLatch);
            t.A = action;
            t.B = BvrNames.Step(step);
            t.I0 = e.Id;
            t.I1 = e.Plan.Targets[slot];
            t.F0 = slot;
            t.F1 = e.Plan.Shooter;
            TraceLog.Emit(ref t, bot);
        }

        private static void TraceTask(ElementPair e, int i)
        {
            ElementTask k = e.Tasks[i];
            if (k.Valid == e.LastValid[i] && k.Step == e.LastStep[i] && k.Tactic == e.LastTactic[i] && k.TargetId == e.LastTarget[i])
            {
                return;
            }
            e.LastValid[i] = k.Valid;
            e.LastStep[i] = k.Step;
            e.LastTactic[i] = k.Tactic;
            e.LastTarget[i] = k.TargetId;
            if (!k.Valid)
            {
                return;
            }
            var t = TraceEvent.Of(Subsystem.Element, TraceKind.ElemTask);
            t.A = BvrNames.Step(k.Step);
            t.B = ElementNames.Name(k.Tactic);
            t.I0 = e.Id;
            t.I1 = k.TargetId;
            t.F0 = i;
            t.F1 = k.Side;
            t.F2 = k.HelpTargetId;
            TraceLog.Emit(ref t, e.Bots[i]);
        }
    }
}
