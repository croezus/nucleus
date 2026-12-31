using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;

namespace Nucleus.AI.Tactics
{
    /// <summary>One missile flying at a bot, as the bot perceives it (phase 2.2).</summary>
    internal sealed class MissileThreat
    {
        public Missile Missile;
        public uint Id;
        public string Seeker;

        /// <summary>
        /// Any seeker except IR, so also optical and laser: noticed and out-flown like a radar missile (full power, across its path).
        /// Which countermeasure works is <see cref="Counter"/>.
        /// </summary>
        public bool Radar;

        /// <summary>The countermeasure this seeker reacts to; none for optical, laser and ARAD.</summary>
        public MissileCounter Counter;

        public float AlertAt;

        /// <summary>When the pilot reacts to it; NaN while an IR missile has not been seen.</summary>
        public float NoticeAt = float.NaN;

        /// <summary>The pilot has reacted to this missile (manoeuvre chosen).</summary>
        public bool Defending;

        public DefenceManeuver Maneuver;
        public bool Error;

        /// <summary>Latched beam side (+1 right / -1 left of radar bearing, 0 unset) so head-on threats never cause left/right flip-flop.</summary>
        public float BeamSide;

        /// <summary>Radar altitude when the pilot reacted: held against a missile below us.</summary>
        public float HoldAltitude = float.NaN;

        /// <summary>Radar altitude ordered last (diagnostics).</summary>
        public float EvadeAltitude = float.NaN;

        /// <summary>The last-ditch break has started.</summary>
        public bool LastDitch;

        /// <summary>Seconds in a row that terrain should have hidden the bot while the seeker kept its lock.</summary>
        public float MaskedLockSeconds;

        /// <summary>The cover did not break the lock: no terrain cover against this missile any more, only the beam.</summary>
        public bool CoverFailed;

        /// <summary>Terrain cover is part of the manoeuvre now (debug UI).</summary>
        public bool InCover;

        /// <summary>The first cover against this missile is in the trace.</summary>
        public bool CoverTraced;

        // Outcome bookkeeping for the msl_end trace.
        public float MinDistance = float.PositiveInfinity;
        public int FlaresAtStart = -1;
        public float JamSeconds;

        /// <summary>The part of <see cref="JamSeconds"/> flown in the notch of this missile's radar.</summary>
        public float JamNotchSeconds;

        /// <summary>The course is in the notch box that the HUD draws for this missile.</summary>
        public bool InNotch;

        /// <summary>0.17.1: mission time when range to this missile started opening (closure &lt; -15 m/s), NaN while closing.</summary>
        public float OpeningSince = float.NaN;
    }

    /// <summary>What a bot carries, re-read every few seconds (phase 2.4).</summary>
    internal struct LoadoutInfo
    {
        public int AgStores;
        public int AaStores;
        public float AaRange;
        public float GunRange;
        public bool HasWeapons;
        public bool HasRadome;

        /// <summary>Countermeasure stations (<c>CountermeasureAccess.None</c> = none): flares against IR, the jammer against ARH / SARH.</summary>
        public byte FlareStation;
        public byte JammerStation;

        /// <summary>CE2: chaff and active decoys, found only with CNO-EVIL installed.</summary>
        public byte ChaffStation;
        public byte DecoyStation;

        public bool IsStriker => AgStores > 0;
        /// <summary>
        /// 0.22.9 follow-up: a radar mount with no ground-attack stores. An EW-25 Medusa carrying a radar pod plus 4–9 strike stores
        /// flies strike / SEAD sorties; as an "AWACS" it had no air targets, no BVR and no element (MP run 20261218_084320:
        /// 35 of 45 Medusas, one real AWACS sortie). Real AWACS loadouts carry 0 ag (C-75 0/0, Medusa 0/2–3).
        /// <see cref="RadomeStriker"/> is latched for the sortie, so a Medusa that has dropped its stores stays a striker.
        /// </summary>
        public bool IsAwacs => HasRadome && !RadomeStriker;

        /// <summary>0.22.9 follow-up: a radar mount was seen together with ground-attack stores at some read this sortie.</summary>
        public bool RadomeStriker;
    }

    /// <summary>Phase 2 state of one bot, kept in <c>BotState.Tactics</c>. Cleared with the bot.</summary>
    internal sealed class TacticsState
    {
        public const int PainterSlots = 8;

        /// <summary>Skill 0…4 (<c>PilotSkill.Resolve</c>), kept live by <c>PilotProfile.SyncSkill</c>.</summary>
        public float Skill = 1f;

        /// <summary>This pilot's own place in the skill spread, [-1, 1], rolled once at spawn.</summary>
        public float SkillRoll;

        // Radars that painted us: id and last time.
        public readonly uint[] PainterIds = new uint[PainterSlots];
        public readonly float[] PainterTimes = new float[PainterSlots];

        /// <summary>Our missiles in flight (to tell "someone else's missile" on a target).</summary>
        public readonly List<Missile> OwnMissiles = new List<Missile>(4);

        // Missile defence.
        public readonly List<MissileThreat> Threats = new List<MissileThreat>(4);
        public float ReactAt = float.PositiveInfinity;
        public bool Reacted;
        public bool FlareOn;
        public float NextPreemptiveAt;

        /// <summary>A pre-emptive flare pulse is on until this time (0 = none).</summary>
        public float PreFlareOffAt;

        /// <summary>The jammer is on because of us.</summary>
        public bool JamOn;

        public LoadoutInfo Loadout;

        /// <summary>BDA holds of this shooter (target id → until).</summary>
        public readonly BdaBook Bda = new BdaBook();
        /// <summary>SP3: how long the bot has held its ARADs to close in on each radar.</summary>
        public readonly AradRangeHold AradHold = new AradRangeHold();

        /// <summary>V15: the last hold: its target, when it started and how much of the airframe was gone then.</summary>
        public uint BdaLookId;
        public float BdaLookAt;
        public float BdaLookDetached;

        /// <summary>Last target vetoed by the BDA guard, so a veto is traced once per target, not per frame.</summary>
        public uint LastBdaVeto;
        /// <summary>When <c>ag_hold</c> was last written (trace only).</summary>
        public float LastAgHoldTrace = float.NegativeInfinity;

        /// <summary>ST2: the short climb before cruise missiles are released.</summary>
        public CruiseLaunch CruiseLaunch;

        /// <summary>Flares at spawn (for the reserve kept by pre-emptive flares); -1 = unknown.</summary>
        public int FlaresMax = -1;
        public float NextLoadoutAt = float.NegativeInfinity;

        /// <summary>0.22.9 follow-up: latch behind <see cref="LoadoutInfo.RadomeStriker"/> (radar mount plus ground-attack stores seen once).</summary>
        public bool RadomeStriker;

        public void MarkPainter(uint id, float now)
        {
            int oldest = 0;
            for (int i = 0; i < PainterSlots; i++)
            {
                if (PainterIds[i] == id)
                {
                    PainterTimes[i] = now;
                    return;
                }
                if (PainterTimes[i] < PainterTimes[oldest])
                {
                    oldest = i;
                }
            }
            PainterIds[oldest] = id;
            PainterTimes[oldest] = now;
        }

        public bool IsPainter(uint id, float now, float memory)
        {
            if (id == 0)
            {
                return false;
            }
            for (int i = 0; i < PainterSlots; i++)
            {
                if (PainterIds[i] == id)
                {
                    return now - PainterTimes[i] <= memory;
                }
            }
            return false;
        }

        public int CountPainters(float now, float memory)
        {
            int n = 0;
            for (int i = 0; i < PainterSlots; i++)
            {
                if (PainterIds[i] != 0 && now - PainterTimes[i] <= memory)
                {
                    n++;
                }
            }
            return n;
        }

        public MissileThreat FindThreat(Missile missile)
        {
            for (int i = 0; i < Threats.Count; i++)
            {
                if (ReferenceEquals(Threats[i].Missile, missile))
                {
                    return Threats[i];
                }
            }
            return null;
        }

        public void ResetDefence()
        {
            Threats.Clear();
            ReactAt = float.PositiveInfinity;
            Reacted = false;
            FlareOn = false;
            JamOn = false;
        }
    }
}
