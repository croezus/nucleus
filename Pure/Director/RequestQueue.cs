using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>One mission request (ROADMAP phase 5 item 2): type, target, priority, age, TOT, plus the last check's numbers.</summary>
    public sealed class MissionRequest
    {
        public int Id;
        public MissionType Type;
        public RequestSource Source;

        /// <summary>The objective or task that created it (objective unique name), or null.</summary>
        public string TaskId;

        public uint TargetId;
        public XZ TargetPos;
        public string TargetType;
        /// <summary>0.22.0: tactical sub-kind for Strike requests (AntiShip, Fortified, AntiArmor, Standoff).</summary>
        public StrikeKind Kind;

        /// <summary>True when the director selected this high-value strike for a solo stealth stratobombing sortie.</summary>
        public bool Stratobomb;
        /// <summary>When the trace last said that no way to this target is hidden from radar.</summary>
        public double NoHiddenRouteAt = double.NegativeInfinity;

        /// <summary>True when this Intercept request is a coordinated high-altitude Scimitar hunt against an enemy AWACS.</summary>
        public bool AwacsHunt;

        /// <summary>A deliberately risky attack (<see cref="RaidPolicy"/>): none of the ordinary risk checks apply.</summary>
        public bool Raid => RaidPolicy.IsRaid(TaskId);
        public RaidKind RaidKind;
        /// <summary>The last evaluation of the raid, with the loss probability and weapon price it was made for.</summary>
        public RaidVerdict RaidVerdict;
        public float RaidLoss;
        public float RaidWeapons;

        /// <summary>Flight slot index (0 or 1) for multi-axis AWACS hunt coordination.</summary>
        public byte AwacsHuntSlot;

        /// <summary>True when this Intercept request is a high-priority laser BMD sortie against incoming Piledriver TBMs (e.g. C-75 Mercator).</summary>
        public bool LaserBmd;

        /// <summary>Intercept of an enemy close to an own airbase or HVT: may take a bot from a farther intercept.</summary>
        public bool UrgentIntercept;

        /// <summary>Asked for only because an interceptor in the air is close to this enemy: no aircraft is launched for it.</summary>
        public bool CloserIntercept;

        /// <summary>AWACS request for a station that nobody flies: goes before every other request. Set by the director every tick.</summary>
        public bool EmptyStation;

        /// <summary>AWACS request that needs a strong laser against Piledrivers. Set by the director every tick.</summary>
        public bool NeedLaser;

        /// <summary>With <see cref="NeedLaser"/>: a weaker AWACS holds the station until the strong one comes, so only an aircraft with the laser may take it.</summary>
        public bool LaserOnly;

        /// <summary>Missile intercept: the defended point the salvo flies at. The aircraft are chosen and wait for it here, not at the missile.</summary>
        public XZ DefendPoint;
        public bool HasDefendPoint;

        /// <summary>Missile intercept: the missiles of the salvo, the most urgent first.</summary>
        public readonly List<uint> SalvoIds = new List<uint>();

        /// <summary>The aircraft needs an A-A missile with at least this range, m (0 = any).</summary>
        public float MinAaRange;

        /// <summary>Fighters against a missile salvo (the laser aircraft has its own request).</summary>
        public bool IsSalvo => HasDefendPoint && !LaserBmd;

        /// <summary>The point the distance and fuel of its aircraft are counted to.</summary>
        public XZ PlanPos => IsSalvo ? DefendPoint : TargetPos;

        /// <summary>Base priority (objective / type table / cluster value).</summary>
        public float Priority;

        public double CreatedAt;

        /// <summary>Desired time on target (0 = as soon as possible).</summary>
        public double Tot;

        public RequestState State;
        public string Reason;
        public int Rejections;
        public double CooldownUntil;

        /// <summary>Director ticks spent waiting for aircraft.</summary>
        public int WaitCycles;

        /// <summary>Flying, with a slot a bot can still take: a sortie launched for it stays bound to it.</summary>
        public bool OpenSlots;

        /// <summary>The operation it is a step of (0 = none); set by <see cref="OperationPlanner"/> every tick.</summary>
        public int OperationId;

        /// <summary>Main air-defence threat over the target (0 = none) from the last check.</summary>
        public uint ThreatId;
        public float ThreatRange;

        /// <summary>The jammer station in use and the radar it was chosen for (0 = none).</summary>
        public uint JamHoldFor;
        public XZ JamHold;

        public CheckVerdict LastVerdict;
        public float LastRisk;
        public float LastResidual;

        /// <summary>Set by the producer every director tick while the reason for the request still exists.</summary>
        public bool Seen;

        /// <summary>Package flying it (0 = none).</summary>
        public int PackageId;

        /// <summary>CAP: station radius; strike: cluster radius, m.</summary>
        public float Radius;

        /// <summary>Strike: the cluster value (Σ priorities).</summary>
        public float Value;

        public double LastChangeAt;

        /// <summary>HVT escort: when a threat last asked for it.</summary>
        public double LastWantedAt = double.NegativeInfinity;
        /// <summary>HVT escort: the threat, or the HVT's destination; the escort flies on this side.</summary>
        public XZ EscortAxis;
        /// <summary>HVT escort: distance of the threat, m (infinite = none now).</summary>
        public float HvtThreatDistance = float.PositiveInfinity;

        /// <summary>When the risk check last ran (checks are rationed; a waiting request is re-checked every so often).</summary>
        public double CheckedAt = double.NegativeInfinity;

        /// <summary>Strike: the lowest-risk point of the last check's attack ring (with the suppressed threats left out when SEAD was needed).</summary>
        public XZ AttackPoint;
        public bool HasAttackPoint;

        // 0.22.4: read-only diagnostic fields for Debug UI ("how & why" explanations).
        public string OriginTag;
        public float LastRouteMax;
        public float LastRingRisk;
        public float LastRouteMaxSup;
        public float LastRingRiskSup;
        public float LastAlr;
        public int LastSuppressibleCount;
        public bool LastSuppressionAvail;
        public string LastNeedsSummary;
        public string LastUnfilledSummary;
        /// <summary>0.22.5: why the last deploy tick spawned nothing for this request (pool full / no fit), null after a spawn.</summary>
        public string SpawnBlock;
        public int LastEnemyAirNear;
    }

    /// <summary>
    /// The faction's mission request queue: requests keyed by (type, target / task), refreshed by their producers every tick,
    /// ordered by priority that grows with age (F4 ATM), dropped when their reason disappears.
    /// </summary>
    public sealed class RequestQueue
    {
        private readonly List<MissionRequest> _items = new List<MissionRequest>(16);
        private int _nextId = 1;

        public IReadOnlyList<MissionRequest> Items => _items;

        public int Count => _items.Count;

        /// <summary>Age (s) at which the priority has doubled.</summary>
        public float AgeDoubleSeconds = 600f;

        public void Clear()
        {
            _items.Clear();
            _nextId = 1;
        }

        public MissionRequest Find(int id)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Id == id)
                {
                    return _items[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The live request for (type, target, task), created if missing. <paramref name="created"/> tells which. A rejected
        /// request is reused only after its cooldown; until then it is returned as is (the caller sees its state). A finished one
        /// whose target is named again is reopened with its id and age (N-19); standing fillers and requests without a target stay
        /// finished until they are purged, which keeps them from flickering.
        /// When <paramref name="matchByTaskId"/> is true (and <paramref name="taskId"/> is non-empty), matches an existing
        /// live request by (type, taskId) and updates <see cref="MissionRequest.TargetId"/> in-place so singleton/salvo tasks
        /// (e.g. support:ew, tbm salvos) do not self-terminate as "gone" when their lead target rotates.
        /// </summary>
        public MissionRequest Upsert(MissionType type, uint targetId, string taskId, XZ pos, float priority, RequestSource source, double now,
            out bool created, bool matchByTaskId = false)
        {
            created = false;
            bool byTask = matchByTaskId && !string.IsNullOrEmpty(taskId);
            for (int i = 0; i < _items.Count; i++)
            {
                MissionRequest r = _items[i];
                if (r.Type != type || !string.Equals(r.TaskId, taskId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!byTask && r.TargetId != targetId)
                {
                    continue;
                }
                if (byTask && r.State == RequestState.Done)
                {
                    continue;
                }
                r.Seen = true;
                r.TargetId = targetId;
                r.TargetPos = pos;
                r.Priority = priority;
                if (r.State == RequestState.Rejected && now >= r.CooldownUntil)
                {
                    r.State = RequestState.Open;
                    r.Reason = "retry";
                    r.LastChangeAt = now;
                }
                else if (r.State == RequestState.Done && targetId != 0 && !RequestLife.IsStanding(taskId))
                {
                    r.State = RequestState.Open;
                    r.Reason = "again";
                    r.LastChangeAt = now;
                    r.PackageId = 0;
                    r.WaitCycles = 0;
                    r.Stratobomb = false;
                }
                return r;
            }
            var n = new MissionRequest
            {
                Id = _nextId++,
                Type = type,
                Source = source,
                TaskId = taskId,
                TargetId = targetId,
                TargetPos = pos,
                Priority = priority,
                CreatedAt = now,
                State = RequestState.Open,
                Seen = true,
                LastChangeAt = now,
            };
            _items.Add(n);
            created = true;
            return n;
        }

        /// <summary>The request still takes aircraft launched for it: not planned yet, or flying with a free slot.</summary>
        public bool TakesAircraft(int id)
        {
            MissionRequest r = Find(id);
            return r != null && (r.State == RequestState.Open || r.State == RequestState.Waiting || (r.State == RequestState.Flying && r.OpenSlots));
        }

        /// <summary>Marks every request unseen (call before the producers run).</summary>
        public void BeginRefresh()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Seen = false;
            }
        }

        /// <summary>Priority with ageing: <c>p · (1 + age / AgeDoubleSeconds)</c>, raised for a step of an operation.</summary>
        public float Effective(MissionRequest r, double now)
        {
            double age = Math.Max(0.0, now - r.CreatedAt);
            return (float)(r.Priority * (1.0 + age / Math.Max(1f, AgeDoubleSeconds)) * (r.OperationId != 0 ? OperationPlanner.PriorityBoost : 1f));
        }

        /// <summary>
        /// Planning tier, before priority: an AWACS station nobody flies, then intercepts (time-critical defence) first, then the mission's own objectives, then what the
        /// director found itself (worthy clusters, defence CAPs). A large worthy cluster (a whole airbase of buildings, aged) must
        /// not take the strikers from the objective. HVT escorts and hunts stand beside the objectives: a deep hunt is not home defence.
        /// </summary>
        public static int Tier(MissionRequest r)
        {
            if (r.EmptyStation)
            {
                return 3;
            }
            if (HvtPolicy.IsHvtTask(r.TaskId) || r.Raid)
            {
                return 1;
            }
            if (r.Type == MissionType.Intercept)
            {
                return 2;
            }
            return r.Source == RequestSource.Editor ? 1 : 0;
        }

        /// <summary>Open / waiting requests by tier, then effective priority, highest first (into <paramref name="output"/>).</summary>
        public void Ordered(double now, List<MissionRequest> output)
        {
            output.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                MissionRequest r = _items[i];
                if (r.State == RequestState.Open || r.State == RequestState.Waiting)
                {
                    output.Add(r);
                }
            }
            output.Sort((a, b) =>
            {
                int c = Tier(b).CompareTo(Tier(a));
                if (c == 0)
                {
                    c = Effective(b, now).CompareTo(Effective(a, now));
                }
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
        }

        /// <summary>Removes finished requests older than <paramref name="keepSeconds"/> (kept a while for the trace / overlay).</summary>
        public int Purge(double now, double keepSeconds)
        {
            int n = 0;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                MissionRequest r = _items[i];
                bool finished = r.State == RequestState.Done || (r.State == RequestState.Rejected && !r.Seen);
                if (finished && now - r.LastChangeAt > keepSeconds)
                {
                    _items.RemoveAt(i);
                    n++;
                }
            }
            return n;
        }
    }
}
