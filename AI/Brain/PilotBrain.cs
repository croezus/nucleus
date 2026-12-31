using System.Globalization;
using System.Text;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>An enemy aircraft as one pilot perceives it (ROADMAP 3b.2). Kinematics are true only while <see cref="SeenByMe"/>.</summary>
    internal struct ContactView
    {
        public Aircraft Unit;
        public uint Id;

        /// <summary>Last position this pilot may know, global.</summary>
        public GlobalPosition Pos;
        public Vector3 Vel;
        public Vector3 Fwd;

        /// <summary>Mission time of the state in <see cref="Pos"/> / <see cref="Vel"/> (for extrapolation).</summary>
        public float StateAt;

        /// <summary>V34: the last position that gave (or will give) the velocity of a datalink contact, and its time (0 = none).</summary>
        public GlobalPosition TrackPos;
        public float TrackAt;

        public bool SeenByMe;
        public bool Spiked;
        /// <summary>Phase 10 (7a): his radar shows a lock on our RWR (his weapons target us), within the spike memory.</summary>
        public bool Locked;
        public bool Hot;
        public bool InHisRange;
        public bool Fighter;

        public float Range;
        public float Closure;
        public float HisBest;
        public float HisIr;
        public float HisSpeed;
        public float Threat;

        /// <summary>Since when spiked (locked, with 7a) + hot + in his range without a break (assumed shot), NaN = not now.</summary>
        public float DangerSince;

        /// <summary>Extrapolated position at <paramref name="now"/> from the last known state.</summary>
        public GlobalPosition PosAt(float now) => SeenByMe ? Pos : Pos + Vel * Mathf.Min(10f, Mathf.Max(0f, now - StateAt));
    }

    /// <summary>Per-target geometry, refreshed at the skill rate (every frame in defensive and guns modes).</summary>
    internal struct TargetGeometry
    {
        public bool Valid;
        public GlobalPosition Pos;
        public Vector3 Vel;
        public Vector3 Fwd;
        public float Range;
        /// <summary>Our nose to him, deg.</summary>
        public float Ata;
        /// <summary>His nose to us, deg.</summary>
        public float HisAta;
        public float Closure;
        public bool BehindHim;
        public bool Seen;
        public float At;
    }

    /// <summary>Lets a <c>target_hold</c> event through when the verdict or the pair of targets changes, else every 5 s.</summary>
    internal struct HoldTraceGate
    {
        private const float RepeatSeconds = 5f;
        private string _mode;
        private uint _target;
        private uint _other;
        private float _nextAt;

        public bool Pass(string mode, uint target, uint other, float now)
        {
            if (mode == _mode && target == _target && other == _other && now < _nextAt)
            {
                return false;
            }
            _mode = mode;
            _target = target;
            _other = other;
            _nextAt = now + RepeatSeconds;
            return true;
        }
    }

    /// <summary>
    /// The pilot brain of one bot (ROADMAP phase 3b), kept in <c>BotState.Brain</c>. Plain state; the logic is in <see cref="BrainLoop"/>
    /// and the mode classes. Cleared with the bot.
    /// </summary>
    internal sealed class PilotBrain
    {
        public const int MaxContacts = 12;

        public readonly ModeArbiter Arbiter = new ModeArbiter();

        /// <summary>The brain flies this bot now (config on, not faulted, in the combat state).</summary>
        public bool Active;

        public int Faults;
        public bool Disabled;

        public BrainMode Mode => Arbiter.Current;

        /// <summary>Why the current mode won (cached string).</summary>
        public string Reason = "";

        public int LastCandidates;

        /// <summary>Why each mode proposed itself at the last decision (cached strings, by <see cref="BrainMode"/>).</summary>
        public readonly string[] Reasons = new string[BrainModes.Count];

        public Maneuver Last;

        /// <summary>0.35: parallel look-ahead tactical intent (next-step plan, secondary threat, SAM-boundary side).</summary>
        public TacticalIntent Intent;
        public float NextDecideAt;
        public readonly NavigateState Nav = new NavigateState();
        public readonly MaskSteerState Mask = new MaskSteerState();
        public bool LowSpeedPullReported;

        /// <summary>Reused per-frame view (no allocation per tick).</summary>
        public readonly BrainContext Context = new BrainContext();
        public float NextPerceiveAt;
        public float NextGeometryAt;
        /// <summary>The pilot's skill 0…4 (<c>PilotSkill.Resolve</c>), kept live by <c>PilotProfile.SyncSkill</c>.</summary>
        public float Skill = 1f;

        // Perception.
        public readonly ContactView[] Contacts = new ContactView[MaxContacts];
        public int ContactCount;

        /// <summary>Own sightings per sensor (0.16.2, R4): the eyes (<see cref="VisionTick"/>), the own radar, the RWR.</summary>
        public readonly ContactMemory Memory = new ContactMemory();

        // Own eyes and lookout (0.16.2, R2 / R3).
        public LookoutState Lookout;
        /// <summary>Where the eyes point now, body axes.</summary>
        public Vec3 GazeBody = new Vec3(0f, 0f, 1f);
        public float NextVisionAt;

        // Target.
        public Unit Target;
        public TargetGeometry Geo;

        /// <summary>Since when the brain keeps a target vanilla dropped (NaN: vanilla's target is current).</summary>
        public float TargetKeptSince = float.NaN;

        /// <summary>When <see cref="Target"/> last changed, and when a held target was last traced (<see cref="Pure.Brain.TargetHold"/>).</summary>
        public float TargetSince = float.NegativeInfinity;
        public HoldTraceGate HoldTrace;
        /// <summary>The unarmed enemy close by that is shot before the bot turns to a far armed one (<see cref="Pure.Brain.FinishNear"/>).</summary>
        public FinishNearState Finish;
        public HoldTraceGate FinishTrace;

        // Spikes from aircraft radars (RWR).
        public Unit LastSpiker;
        public float LastSpikeAt = float.NegativeInfinity;
        public uint SpikeEmitterId;
        public int SpikeCount;
        /// <summary>Phase 10 (7a): last emitter that showed a lock on our RWR, and when.</summary>
        public uint LockEmitterId;
        public float LastLockAt = float.NegativeInfinity;

        // Pre-warning reaction (Threat mode).
        public ThreatReaction Reaction;
        public float ReactionUntil;
        public uint ReactionId;
        public GlobalPosition ReactionRef;
        public float ReactionSide = 1f;
        public float ReactionCooldownUntil;
        public float ReactionQuietSince = float.NaN;
        /// <summary>Spike beam: always false (the doctrine that chose drag is shelved). Crank-drag: the cold phase has started.</summary>
        public bool ReactionDrag;

        /// <summary>Crank-drag: when his missile is assumed in the air, from how far, how fast, and his missile range.</summary>
        public float ReactionStartAt;
        public float ReactionHisSpeed;
        public float ReactionHisRange;

        /// <summary>Heading of the running defensive turn, chosen with the risk map (<see cref="DefenceMap"/>).</summary>
        public readonly DefenceMapState DefenceMap = new DefenceMapState();

        // Missile defeat.
        public float DefeatHoldUntil;
        public float DefeatAltitude = float.NaN;
        /// <summary>0.17.3: cached terrain-masking cover point while defending against a missile.</summary>
        public Vec3 MaskPoint;
        public float MaskUntil;
        public float MaskCheckAt;
        public bool MaskActive;
        /// <summary>The running cover search (<see cref="TerrainMask"/>).</summary>
        public readonly CoverJob Cover = new CoverJob();
        /// <summary>Terrain hides the bot from the missile (or its guiding radar) <see cref="MaskedFor"/>, as of <see cref="MaskedAt"/>.</summary>
        public bool Masked;
        public uint MaskedFor;
        public float MaskedAt = float.NegativeInfinity;
        public bool JamOwned;
        public bool FlareOwned;
        public float NextFlareAt;
        public float LastFlareAt = float.NegativeInfinity;
        public float FlareOffAt;
        public float LastOwnRadarLaunchAt = float.NegativeInfinity;
        public float PostLaunchHoldUntil = float.NegativeInfinity;
        public float LastReportAt = float.NegativeInfinity;

        // Executor.
        public float ThrottleOut = 0.8f;
        public BfmStickState StickState;
        /// <summary>V38: the pitch stick given to the fly-by-wire (before it, game sign) and which law gave it, for <c>brain_aim</c>.</summary>
        public float StickOut;
        public string StickBy;

        /// <summary>Rotation rate of the direction to the gun aim point (<c>Maneuver.LeadRate</c>).</summary>
        public DirectionRate TrackRate;
        public ThrottleState Throttle;
        public TvcState Tvc;
        /// <summary>V59: the FS-12's missile over the shoulder.</summary>
        public OverShoulder Flip;
        /// <summary>V60: does the aircraft still obey.</summary>
        public EjectWatch Eject;
        public float PrevSpeed;
        public float VtDot;
        public bool HasPrevSpeed;
        /// <summary>Previous vertical velocity and the smoothed vertical acceleration (GroundAvoid prediction), m/s and m/s².</summary>
        public float PrevVelY;
        public float AccelY;
        /// <summary>GroundAvoid override active last frame (trace on transitions, flight-assist ground rule held off).</summary>
        public bool GroundAvoidOn;
        public float GroundAvoidSince;
        /// <summary>V42: too low to roll inverted in the dogfight core (<see cref="GroundAvoid.Upright"/>).</summary>
        public bool Upright;
        /// <summary>V50: <see cref="LowRoom.Sink"/> of the terrain map ahead, when it was read, and whether there is a map.</summary>
        public float MapSink;
        public float MapSinkAt = float.NegativeInfinity;
        public bool MapKnown;
        /// <summary>V42: time under the ground override and flown since the last <c>brain_fight</c> sample, s.</summary>
        public float GroundSeconds;
        public float FlownSeconds;
        /// <summary>Terrain look-ahead (TerrainProbe): distance to a hit along the velocity (+∞ = none), facing 0.25–1, last probe time.</summary>
        public float ObstacleDist = float.PositiveInfinity;
        public float ObstacleFacing;
        public float ProbeAt = float.NegativeInfinity;
        /// <summary>Smoothed angle of the nose above the flight path, deg: <c>TerrainFollower</c> aims the nose, not the path, when vanilla does.</summary>
        public float FollowAoa;
        /// <summary>LT1: <see cref="LowTurn"/> flies the aircraft; the path over the terrain it follows, deg, and when that was computed.</summary>
        public bool LowTurnOn;
        public float LowPathDeg;
        public float LowPathAt = float.NegativeInfinity;
        public LowTurnMeter TurnMeter;
        /// <summary>V52: the turns of a low guns defence, and when it was last flown.</summary>
        public LowEvadeState Evade;
        public float EvadeAt = float.NegativeInfinity;
        public BrainMode TurnMode;
        public float LowSampleAt = float.NegativeInfinity;
        /// <summary>TF7: <see cref="LowFlight.TryFlyHome"/> has the stick in the landing state; distance to the pattern, m; throttle of the
        /// ground override this frame, NaN = none.</summary>
        public bool HomeOn;
        public float HomeDist;
        public float HomeThrottle = float.NaN;

        // Flight assist and G-LOC budget (0.14.0).
        /// <summary>GL1: stepped by <see cref="GlocControl"/> in the combat state.</summary>
        public readonly GlocModel Gloc = new GlocModel();
        public float GlocAt = float.NegativeInfinity;
        public bool AssistOff;
        /// <summary>V14: the alpha ceiling last flown with assist off, and out of controlled flight now.</summary>
        public float AssistAlphaMax;
        public bool Departed;
        public float AssistSwitchAt = float.NegativeInfinity;
        /// <summary>The type has no flight-assist switch (the game forces it on): never try again for this bot.</summary>
        public bool AssistUnsupported;

        /// <summary>Last time a manoeuvre asked for assist off (the request is held a few seconds, so assist does not flap).</summary>
        public float AssistRequestAt = float.NegativeInfinity;

        /// <summary>The type's fly-by-wire limits, read once (<see cref="FlightAssistControl"/>); the assist-off limiter uses them.</summary>
        public FbwLimits Fbw;

        /// <summary>Measured over one assist-off period: speed at the switch, summed turn (deg), largest alpha (deg).</summary>
        public float AssistOffSpeed;
        public float AssistTurnDeg;
        public float AssistMaxAlpha;
        public int AssistFrames;
        public int AssistLimited;
        public UnityEngine.Vector3 AssistPrevVel;

        /// <summary>Last output of the pitch guard and its time (<c>FlightAssistControl.GuardPitch</c>).</summary>
        public float GuardStick;
        public float GuardAt = float.NegativeInfinity;
        /// <summary>YW1: wing sweep the game wants (0–1) and when it was last set, only for a type whose rudders fold with the wings;
        /// rudders held out; slip since the wings were swept.</summary>
        public float SweepAxis;
        public float SweepAt = float.NegativeInfinity;
        public Pure.Brain.RudderLatch Rudders;
        public Pure.Brain.YawSlipMeter Slip;
        /// <summary>Last <c>helo_pitch_guard</c> trace event (HP1), at most one per 10 s.</summary>
        public float HeloGuardLoggedAt = float.NegativeInfinity;
        /// <summary>Speed first and away from the slope (<see cref="Pure.Brain.SlowClimbPolicy"/>).</summary>
        public Pure.Brain.SlowClimbState SlowClimb = Pure.Brain.SlowClimbState.New;

        /// <summary>The executor capped the throttle at MIL this frame (overlay).</summary>
        public bool AtMil;

        /// <summary>Time in afterburner / dry, in transit and in fights (0.14.0 power trace).</summary>
        public PowerLog Power = new PowerLog();


        public LaunchState Launch = new LaunchState();
        public BvrState Bvr = new BvrState();
        public SeparateState Separate = new SeparateState();
        public EgressState Egress = new EgressState();
        public readonly RaidState Raid = new RaidState();
        public FuelState Fuel = new FuelState();
        public DamageState Damage = new DamageState();
        public WvrState Wvr = new WvrState();
        /// <summary>Continuous time a Strike/SEAD/SOJ bot with primary AG stores has spent in WVR/Merge/Guns (NaN when on-mission).</summary>
        public float AgOffMissionSince = float.NaN;
        /// <summary>Short cooldown after SelfDefencePolicy rejects WVR so boundary jitter (LocalRisk/Range) cannot flip-flop at 4 Hz.</summary>
        public float SelfDefRejectUntil = float.NegativeInfinity;
        public GunsState Guns = new GunsState();
        /// <summary>High-altitude stealth stratobombing state (<see cref="StratobombMode"/>).</summary>
        public StratobombState Stratobomb = new StratobombState();
        /// <summary>Parallel auxiliary weapon channels (jamming pods, point-defense laser).</summary>
        public AuxState Aux = new AuxState();
        /// <summary>True while an own ARH/SARH missile needs our radar track (no target switch).</summary>
        public bool TargetLocked;
        /// <summary>The fighter this bot cannot get away from, and until when that holds (<see cref="FightWorthGate"/>).</summary>
        public uint CorneredBy;
        public float CorneredUntil = float.NegativeInfinity;
        /// <summary>Armed own fighters near, this one included, and when they were counted (<see cref="FightWorthGate"/>).</summary>
        public int FriendsNear = 1;
        public float FriendsNearAt = float.NegativeInfinity;
        /// <summary>True when a combatant has no useful work left (no weapon but a standard gun, or too few A-A missiles for its airframe) and should RTB.</summary>
        public bool WinchesterRtb;
        public LowFlareState LowFlares = new LowFlareState();
        /// <summary>True when the bot goes home because its flares run out (<see cref="Brain.LowFlares"/>); off while it finishes a close fight.</summary>
        public bool FlaresRtb => LowFlares.Action == LowFlareAction.Leave;

        /// <summary>True when Bingo fuel, battle damage, Winchester (gun-only / empty) or a low flare stock requires breaking off and returning to base.</summary>
        public bool ShouldRtb => Fuel.Rtb || Damage.Rtb || WinchesterRtb || FlaresRtb;

        /// <summary>An aircraft radar painted us (RWR, <c>AICombat_OnRadarWarning</c>).</summary>
        public void OnSpike(Unit emitter, float now)
        {
            uint id = emitter.persistentID.Id;
            if (id != SpikeEmitterId || now - LastSpikeAt > 10f)
            {
                SpikeCount++;
            }
            LastSpiker = emitter;
            SpikeEmitterId = id;
            LastSpikeAt = now;
            Memory.Mark(id, SenseLane.Rwr, now, Perception.SeenMemory, emitter, out float _);
        }

        /// <summary>The RWR shows a lock from <paramref name="emitter"/> (vanilla <c>isTarget</c>; aircraft emitters only with 7a).</summary>
        public void OnLock(Unit emitter, float now)
        {
            LockEmitterId = emitter.persistentID.Id;
            LastLockAt = now;
        }

        /// <summary>One of our own missiles left the rail (<c>AICombat_OnRegisterMissile</c>).</summary>
        public void OnOwnLaunch(Missile missile, float now)
        {
            string seeker = missile.GetSeekerType();
            if (seeker != null && seeker != "IR")
            {
                LastOwnRadarLaunchAt = now;
                PostLaunchHoldUntil = now + DefeatPlanner.PostLaunchHold(Skill, Rng.Main.NextDouble());
            }
            Launch.LastLaunchAt = now;
            EgressMode.OnLaunch(this, missile, now);
        }

        /// <summary>
        /// An own sensor sighting of <paramref name="id"/> by <paramref name="lane"/>. Returns true when it is fresh: the first, or the first
        /// after more than <paramref name="memory"/> s without an own sighting; <paramref name="gap"/> is the seconds since the last one (+∞ for the first).
        /// </summary>
        public bool MarkSeen(uint id, float now, SenseLane lane, float memory, Unit unit, out float gap)
        {
            return Memory.Mark(id, lane, now, memory, unit, out gap);
        }

        /// <summary>Start of the current run of own sightings of <paramref name="id"/> (the last fresh sighting), NaN when never seen.</summary>
        public float SeenSince(uint id) => Memory.Since(id);

        /// <summary>Mission time of the last own (eyes or radar) sighting of <paramref name="id"/>, −∞ when never.</summary>
        public float SeenAt(uint id) => Memory.LastOwn(id);

        public int FindContact(uint id)
        {
            for (int i = 0; i < ContactCount; i++)
            {
                if (Contacts[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Overlay lines for the selected bot.</summary>
        public static void Describe(StringBuilder sb, BotState bot)
        {
            PilotBrain b = bot.Brain;
            sb.Append("Brain: ");
            if (!BrainConfig.On)
            {
                sb.Append("off\n");
                return;
            }
            if (b.Disabled)
            {
                sb.Append("disabled after ").Append(b.Faults).Append(" faults\n");
                return;
            }
            if (!b.Active)
            {
                sb.Append("idle (not in combat state)\n");
                return;
            }
            float now = Time.timeSinceLevelLoad;
            sb.Append(BrainModes.Name(b.Mode)).Append(" (").Append(b.Reason).Append(", ").Append(F(now - (float)b.Arbiter.EnteredAt, "0.0")).Append(" s)");
            int losers = b.LastCandidates & ~BrainModes.Bit(b.Mode);
            if (losers != 0)
            {
                sb.Append("  also: ").Append(BrainModes.MaskNames(losers));
            }
            sb.Append('\n');
            Aircraft a = bot.Aircraft;
            AircraftParameters p = a.GetAircraftParameters();
            Maneuver m = b.Last;
            var self = a.GlobalPosition();
            var tp = new GlobalPosition(m.TrackPoint.X, m.TrackPoint.Y, m.TrackPoint.Z);
            Vector3 toPoint = tp - self;
            sb.Append("  steer ").Append(m.Steer == SteerMode.BfmStick ? "bfm" : m.Steer == SteerMode.Stick ? "stick" : "autoaim").Append(" point ").Append(F(toPoint.magnitude / 1000f, "0.0"))
              .Append(" km ").Append(F(Vector3.Angle(a.transform.forward, toPoint), "0")).Append(" deg off, effort ").Append(F(m.Effort, "0.0"))
              .Append(", speed ").Append(F(a.speed, "0")).Append(m.SpeedTarget > 0f ? "→" + F(m.SpeedTarget, "0") : " thr " + F(m.Throttle, "0.0"))
              .Append(" (corner ").Append(F(p.cornerSpeed, "0")).Append(")\n");
            sb.Append("  skill ").Append(F(b.Skill, "0.00")).Append(", contacts ").Append(b.ContactCount);
            int seen = 0;
            int spiked = 0;
            for (int i = 0; i < b.ContactCount; i++)
            {
                if (b.Contacts[i].SeenByMe)
                {
                    seen++;
                }
                if (b.Contacts[i].Spiked)
                {
                    spiked++;
                }
            }
            sb.Append(" (seen ").Append(seen).Append(", spiking ").Append(spiked).Append(")");
            if (b.Reaction != ThreatReaction.None && now < b.ReactionUntil)
            {
                sb.Append(", reaction ").Append(b.Reaction).Append(' ').Append(F(b.ReactionUntil - now, "0")).Append(" s");
            }
            sb.Append('\n');
            if (b.Geo.Valid && (object)b.Target != null)
            {
                sb.Append("  target #").Append(b.Target.persistentID.Id).Append(' ').Append(F(b.Geo.Range / 1000f, "0.0")).Append(" km ata ")
                  .Append(F(b.Geo.Ata, "0")).Append(" his ").Append(F(b.Geo.HisAta, "0")).Append(" closure ").Append(F(b.Geo.Closure, "0"))
                  .Append(b.Geo.Seen ? " seen" : " picture").Append('\n');
            }
            if (b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage)
            {
                sb.Append("  bvr ").Append(b.Bvr.ProfileName).Append('/').Append(b.Bvr.StepName)
                  .Append(", mar ").Append(F(b.Bvr.Mar / 1000f, "0.0")).Append(" dor ").Append(F(b.Bvr.Dor / 1000f, "0.0"))
                  .Append(" km, launch ").Append(b.Launch.LastCheck).Append(" (").Append(b.Launch.LastWeapon)
                  .Append(" pk ").Append(F(b.Launch.LastPk, "0.00")).Append('/').Append(F(b.Launch.LastMinPk, "0.00"))
                  .Append("), in flight ").Append(b.Launch.InFlight)
                  .Append('\n');
            }
            if (b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Merge || b.Mode == BrainMode.Guns || b.Mode == BrainMode.GunsDefence)
            {
                sb.Append("  wvr ").Append(b.Wvr.BranchName).Append(", G ").Append(F(bot.Pilot.gForce, "0.0")).Append(", min speed ")
                  .Append(F(b.Wvr.MinSpeed, "0")).Append(", launch ").Append(b.Launch.LastCheck)
                  .Append(" (pk ").Append(F(b.Launch.LastPk, "0.00")).Append('/').Append(F(b.Launch.LastMinPk, "0.00"))
                  .Append("), in flight ").Append(b.Launch.InFlight)
                  .Append('\n');
            }
            if (b.Mode == BrainMode.Separate)
            {
                sb.Append("  separate ").Append(b.Separate.Reason).Append(", fuel ").Append(F(a.GetFuelLevel() * 100f, "0"))
                  .Append("%, bingo ").Append(F(b.Fuel.Bingo * 100f, "0")).Append("%");
                if (b.Damage.Rtb)
                {
                    sb.Append(" [DMG RTB: ").Append(b.Damage.Reason).Append(']');
                }
                sb.Append('\n');
            }
            else if (b.Damage.Rtb)
            {
                sb.Append("  [DMG RTB: ").Append(b.Damage.Reason).Append("]\n");
            }
            if (b.Mode == BrainMode.Stratobomb || b.Stratobomb.Phase != StratobombPhase.None)
            {
                sb.Append("  strato ").Append(StratobombLogic.PhaseName(b.Stratobomb.Phase))
                  .Append(", ceiling ").Append(F(b.Stratobomb.CruiseAlt, "0")).Append(" m, alt ")
                  .Append(F(self.y, "0")).Append(" m\n");
            }
            sb.Append("  assist ").Append(b.AssistUnsupported ? "n/a" : b.AssistOff ? "OFF" : "on").Append(", blood ")
              .Append(F(b.Gloc.BloodPressure, "0.00")).Append(b.Gloc.Conscious ? "" : " G-LOC").Append(", power ").Append(b.AtMil ? "MIL (capped)" : "free").Append('\n');
        }

        private static string F(float v, string format) => float.IsNaN(v) ? "-" : v.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>Own launches (<see cref="MissileLaunch"/>).</summary>
    internal sealed class LaunchState
    {
        /// <summary>CE1: shots that the launch doctrine of CNO-EVIL refused.</summary>
        public Pure.Compat.DoctrineHold Doctrine;

        public int InFlight;
        public float NextShotAt;
        public float LastLaunchAt = float.NegativeInfinity;
        public float NextLaunchCheckAt;

        /// <summary>Next look for an incoming missile to shoot at in passing (<see cref="MissileLaunch.TickPassingShot"/>).</summary>
        public float NextPassingAt;

        /// <summary>V4: the last shot was a long one: at whom and from how far (0 = no follow-up due).</summary>
        public uint LongShotTargetId;

        /// <summary>Tracker #71, for the trace: the target's flares (guessed, −1 = no estimate) and engine heat behind the last hit estimate.</summary>
        public int PkFlares = -1;
        public float PkIrHeat = float.NaN;
        public float PkIrIdle = float.NaN;
        public float LongShotRange;

        /// <summary>Next <c>brain_launch_hold</c> trace.</summary>
        public float NextHoldTraceAt;

        /// <summary>Why the last launch check said no (a cached <see cref="LaunchRules"/> string), for the overlay.</summary>
        public string LastCheck = "";

        /// <summary>The last look at the line of fire (<see cref="LaunchRules.NeedsPath"/>): for whom, with which seeker, the next one, what it found.</summary>
        public uint PathTargetId;
        public bool PathRadar;
        public float PathLoft;
        public float NextPathAt = float.NegativeInfinity;
        public bool PathTerrain;
        /// <summary>Altitude (m ASL) from which the path is clear: to the target where it is, and to the target ducked to the ground.</summary>
        public float PathRequiredY;
        public float PathPreferredY;
        /// <summary>Verdict of the launch rules without the line of fire, and the minimum range of the chosen missile.</summary>
        public string WithoutPath = "";
        public float MinRange;
        public bool PathFriendly;

        /// <summary>Short name of the last weapon considered / fired, for the overlay.</summary>
        public string LastWeapon = "-";
        /// <summary>V15: the last IR shot taken only to make him defend (<see cref="ShotPk.Pressure"/>).</summary>
        public float PressureAt = float.NegativeInfinity;

        /// <summary>Last evaluated ShotPk and required MinPk (for DebugOverlay).</summary>
        public float LastPk;
        public float LastMinPk;

        /// <summary>Sticky fog-of-war belief offsets for target countermeasure estimation (refreshed every ~8 s per target).</summary>
        public uint BeliefTargetId;
        public float BeliefUntil;
        public float CapNoise;

        /// <summary>M9: sticky flare-hold roll (2 s window) and IR repeat-shot spacing per target.</summary>
        public uint FlareRollTargetId;
        public float FlareRollUntil;
        public double FlareRollValue;
        public uint LastIrTargetId;
        public float LastIrShotAt = float.NegativeInfinity;
        public float FlareNoise;

        /// <summary>Last verdict on a vanilla IR shot (<see cref="MissileLaunch.VanillaIrShotOk"/>): for whom, from which station, until when.</summary>
        public uint VanillaIrTargetId;
        public WeaponStation VanillaIrStation;
        public float VanillaIrUntil = float.NegativeInfinity;
        public bool VanillaIrOk;

        /// <summary>Previous target beam distance for computing rate of turn toward 90° notch.</summary>
        public uint PrevBeamTargetId;
        public float PrevBeamDist;
        public float PrevBeamAt = float.NegativeInfinity;
    }

    /// <summary>BVR profile machine state (0.17.0).</summary>
    internal sealed class BvrState
    {
        public BvrProfileKind Profile = BvrProfileKind.None;
        public uint ProfileTarget;
        public BvrStep Step = BvrStep.Commit;
        public float StepUntil;
        public float StepStartRange;
        public float Side = 1f;
        public float Rdyn;
        public float Rlaunch;
        public float Mar;
        public float Dor;
        public float Commit;
        public bool Outranged;
        public bool Supporting;
        /// <summary>Climb for a shot that terrain blocks (<see cref="ShotClimb"/>), stepped at 4 Hz.</summary>
        public ShotClimbState Climb;
        public float NextClimbAt;
        /// <summary>The last radar missile left during such a climb: at whom, from which altitude (m ASL).</summary>
        public uint ClimbShotTarget;
        public float ClimbShotY;
        /// <summary>Keep that altitude while the missile needs the track (checked at 1 Hz).</summary>
        public bool ClimbShotHold;
        public float NextClimbShotCheckAt;
        /// <summary>AWACS hunt: the climb is too dangerous now (air defence, inbound missile), so shoot from here (checked at 1 Hz).</summary>
        public bool HuntClimbBlocked;
        public float NextHuntClimbCheckAt;

        // Stage 3 (0.18.0): two-ship element overrides.
        public bool ElementControlled;
        public Pure.Element.PairProfile ElementProfile;
        public float OffsetMeters;
        public float SplitDeg;
        public Pure.Element.Tactic Tactic;
        public bool CoverMayShoot;
        /// <summary>True once BVR profile has been re-evaluated after crossing into low A-A ammo (&lt;= 2 missiles).</summary>
        public bool LowAmmoProfiled;
        /// <summary>V32: the skill roll of the profile and the next look at whether the defensive profile still fits.</summary>
        public double ProfileRoll;
        public float NextProfileCheckAt;

        public string ProfileName => ElementControlled
            ? Pure.Element.ElementNames.PairName(ElementProfile)
            : BvrNames.Profile(Profile);
        public string StepName => BvrNames.Step(Step);
    }

    /// <summary>Separation state (0.17.0: Winchester / Bingo / Lost fight).</summary>
    internal sealed class SeparateState
    {
        public bool Active;
        public string Reason = "";
        public uint From;
        public float StartedAt;
        public float Until;
        public float OutRange;
        public float DefensiveSince = float.NaN;
    }

    /// <summary>What the bot decided about its low flare stock (<see cref="LowFlares"/>).</summary>
    internal sealed class LowFlareState
    {
        public LowFlareAction Action;
        public float ChangedAt = float.NegativeInfinity;
        public float LastFightAt = float.NegativeInfinity;
        /// <summary>The enemy it goes on fighting (0 = none).</summary>
        public uint FightId;
    }

    /// <summary>Fuel model state (0.17.0: Joker / Bingo to nearest own airbase).</summary>
    internal sealed class FuelState
    {
        /// <summary>0 normal, 1 joker, 2 bingo.</summary>
        public int State;
        public float Bingo = 0.15f;
        public float Joker = 0.25f;
        public float BaseDist;
        public float BurnPerSecond = 0.0005f;
        public float LastFuel = float.NaN;
        public float LastSampleAt = float.NaN;
        public bool Rtb;
        /// <summary>Go home whatever the fuel (after a stratobomb run). Never cleared: an AI pilot leaves the aircraft after landing.</summary>
        public bool ForcedRtb;
    }

    /// <summary>0.22.4: battle-damage RTB state (<see cref="DamageCheck"/>).</summary>
    internal sealed class DamageState
    {
        public bool Rtb;
        public string Reason = "";
        public float TriggeredAt = float.NaN;
        public float LastCheckAt = float.NegativeInfinity;
    }

    /// <summary>WVR state (3b.4).</summary>
    internal sealed class WvrState
    {
        public Hysteresis InWvr;
        public BfmBranch Branch = BfmBranch.None;
        /// <summary>V13: the fight against a hanging target, and which target.</summary>
        public SlowPhase Slow;
        /// <summary>V18: unloading to get corner speed back (<see cref="Bfm.RegainSpeed"/>).</summary>
        public bool Regaining;
        /// <summary>The pursuit curve of the last turning frame (trace, V21).</summary>
        public PursuitMode Pursuit;
        /// <summary>Lowest height the last track point was allowed, m (trace, V28).</summary>
        public float FloorY = float.NaN;
        public uint SlowTargetId;
        /// <summary>V54: the target's speed change.</summary>
        public BrakeWatch Brake;
        public MergeChoice Merge = MergeChoice.None;
        public float MergeUntil;
        public float MergeSide = 1f;
        public DefenceMove Defence = DefenceMove.None;
        public float DefenceUntil;
        public float DefenceSide = 1f;
        public float BlindUntil;
        public float VisualUntil;
        /// <summary>Focus trace: the bandit was in sight at the last visual check / its sight is lost and retained since <see cref="LostSightAt"/>.</summary>
        public bool SightHeld;
        public bool Retaining;
        public float LostSightAt;
        public float MinSpeed;
        /// <summary>V36: ready for a new merge (<see cref="Bfm.MergeRearmed"/>), the last one and with whom.</summary>
        public bool MergeRearmed = true;
        public float LastMergeAt = float.NegativeInfinity;
        public uint MergeTargetId;
        /// <summary>V36: the vertical move in the aim point (yo-yo and out-of-plane), m, for the trace.</summary>
        public float Vertical;
        /// <summary>V38: the dogfight core: its memory and the last plan.</summary>
        public DogfightState Core;
        public DogfightPlan Plan;
        public uint CoreTargetId;
        public bool CoreFlew;
        /// <summary>V6: why WVR did not propose itself this tick ("" = it did) and the bandit it last proposed for.</summary>
        public string DropReason = "";
        public uint FightTargetId;
        /// <summary>No new fight until <see cref="ReEntryAt"/>, with <see cref="ReEntryTargetId"/> only (V35; 0 = with nobody). Read it through <see cref="WvrMode.Banned"/>.</summary>
        public bool ReEntryBlocked;
        public uint ReEntryTargetId;
        /// <summary>When the re-entry block ends (0.16.0: moved here from the shelved separation state).</summary>
        public float ReEntryAt;
        /// <summary>0.15.7 tail chase: since when the chase has not closed (NaN = closing or not a chase).</summary>
        public float NoClosureSince = float.NaN;

        /// <summary>The merge pass happened (for the hit-and-run doctrine).</summary>
        public bool MergeDone;

        /// <summary>Smoothed horizontal turn rates and own pitch rate (rad/s) for 1C/2C and vertical egg (FreeFalcon randp.cpp).</summary>
        public Vec3 PrevOwnVelFlat;
        public Vec3 PrevHisVelFlat;
        public float PrevOwnPitchRad;
        public float PrevRatesAt = float.NaN;
        public float OwnYawRate;
        public float HisYawRate;
        public float OwnPitchRate;

        /// <summary>Lufbery stalemate detector / out-of-plane breaker (FreeFalcon WvrRollOutOfPlane / WvrOverBank).</summary>
        public float StalemateSince = float.NaN;
        public float StalemateAtaRef;
        public float OutOfPlaneUntil;
        public float OutOfPlaneSign;

        public string BranchName => CoreFlew ? DogfightNames.Intent(Plan.Intent) + "/" + DogfightNames.Move(Plan.Move) : BfmNames.Branch(Branch) + (Defence != DefenceMove.None ? "/" + BfmNames.Defence(Defence)
            : Pursuit == PursuitMode.Lead ? "/lead" : Pursuit == PursuitMode.Lag ? "/lag" : "");
    }

    /// <summary>Guns state (3b.5).</summary>
    internal sealed class GunsState
    {
        /// <summary>V38: the gun stays behind the lead point.</summary>
        public GunLag Lag;
        public bool Attacking;
        public uint AttackTarget;
        /// <summary>V41: start of the last jink.</summary>
        public float LastJinkAt = float.NegativeInfinity;
        public float YawErr;
        public float PitchErr;
        public float Sigma;
        public GunTrigger Trigger;
        /// <summary>V11: since when the attack is far off aim (NaN = it is not), and no new attack on this target until then.</summary>
        public float OffAimSince = float.NaN;
        public uint RepositionTarget;
        public float RepositionUntil = float.NegativeInfinity;
        public int AmmoAtStart;
        /// <summary>The gun station of this attack: the rounds used are read from it even after the loadout cache dropped an empty gun.</summary>
        public WeaponStation Station;
        /// <summary>Most rounds seen in the gun (its load), for the reserve rule (0.15.7).</summary>
        public int AmmoMax;
        /// <summary>His acceleration sampled every 0.5 s, for the jink-hold rule (0.15.7).</summary>
        public Nucleus.Pure.Brain.Vec3 AccRef;
        public Nucleus.Pure.Brain.Vec3 AccPrev;
        public float AccRefAt = float.NegativeInfinity;
        public float JinkUntil;
        public float JinkPushUntil;
        public float JinkRoll;
        public uint JinkFrom;
        /// <summary>TU1: the running defence is against a turret.</summary>
        public bool AgainstTurret;
        /// <summary>TU1: until then it flies out of the reach of the turret; earlier than <see cref="JinkUntil"/> = the leg after this jink is still to come.</summary>
        public float TurretLegUntil;
        /// <summary>V10: leaving his gun line in a head-on pass until then, with this bank (as <see cref="JinkRoll"/>).</summary>
        public float HeadOnUntil = float.NegativeInfinity;
        public float HeadOnRoll;
        /// <summary>V20: the plane of the running break or jink.</summary>
        public Nucleus.Pure.Brain.PullPlane Pull;
        /// <summary>Since when the gun threat has been seen (or the last jink ended) with no jink yet: the skill reaction clock.</summary>
        public float ThreatSince = float.NaN;
        /// <summary>Smallest aim error since the last <c>aim</c> trace, deg (diagnostics, 0.12.0).</summary>
        public float MinAimOff = float.MaxValue;
        public float NextAimTraceAt;
        /// <summary>Target acceleration estimate for the gun lead (0.12.0), from his velocity change between frames, smoothed.</summary>
        public Nucleus.Pure.Brain.Vec3 TgtAcc;
        public Nucleus.Pure.Brain.Vec3 PrevTgtVel;
        public float PrevTgtAt = float.NaN;
        /// <summary>Aim error from the gun axis on the previous frame and its rate, for the fire look-ahead (0.15.4).</summary>
        public float LastAimOff;
        public float LastAimAt = float.NaN;
        public float AimRate;
        /// <summary>Angle between the gun axis and the nose at the attack's start, deg (diagnostics, 0.15.4).</summary>
        public float Bore;
        public float NextAimDetailAt;
        /// <summary>Fine gun tracking on the stick (0.15.4).</summary>
        public Nucleus.Pure.Brain.FineTrack Fine;
        public float FineAt;
    }

    /// <summary>Seconds of afterburner and dry power since spawn (0.14.0).</summary>
    internal sealed class PowerLog
    {
        /// <summary>Fight seconds, summed turn (deg) and summed speed change (m/s) with assist on [0] / off [1].</summary>
        public readonly float[] FightTime = new float[2];
        public readonly float[] FightTurn = new float[2];
        public readonly float[] FightDv = new float[2];
        public UnityEngine.Vector3 FightPrevVel;

        public float TransitDry;
        public float TransitAb;
        public float FightDry;
        public float FightAb;
        public float NextTraceAt;

        /// <summary>Vanilla-flown (brain not flying): afterburner allowed now, re-checked at 1 Hz.</summary>
        public bool VanillaAb = true;
        public float NextVanillaCheckAt;

        /// <summary>Tracker #61: a climb worth the afterburner is under way, and the seconds of afterburner it took.</summary>
        public bool Climbing;
        public float ClimbAb;
        /// <summary>Tracker #61: a returning stratobomber keeps the afterburner now (checked at 1 Hz), and its seconds.</summary>
        public bool ReturnAb;
        public float NextReturnCheckAt;
        public float StratoReturnAb;
    }
}
