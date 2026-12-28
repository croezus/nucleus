using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Element
{
    /// <summary>One slot as the element sees it at a tick (from the slot's pilot brain).</summary>
    public struct SlotInput
    {
        public bool Alive;
        public bool Engaged;
        public float Range;
        public float Mar;
        public float Dor;
        public float Rlaunch;
        public float OwnBest;
        public int InFlight;
        public bool Supporting;
        public bool Launched;
        public bool Hot;
        public bool SpikedHot;
        public bool Defending;
        public bool Winchester;
        public float HisBest;
        /// <summary>Dynamic range of his best missile, m (0 = unarmed).</summary>
        public float HisRdyn;
        public float Speed;
        public float Skill;
        public float Bravery;
        public float Lateral;
    }

    public struct MachineTuning
    {
        public float PincerSplitDeg;
        public float PincerSplitSeconds;
        public float NotchSeconds;
        public float WingOffsetExtra;
        public float DefensivePursuitSeconds;
        public bool LatchOrders;

        public static MachineTuning Default => new MachineTuning
        {
            PincerSplitDeg = 50f,
            PincerSplitSeconds = 25f,
            NotchSeconds = 10f,
            WingOffsetExtra = 1500f,
            DefensivePursuitSeconds = 15f,
            LatchOrders = true,
        };
    }

    public struct MachineEvents
    {
        public bool Swapped;
        public bool Latched0;
        public bool Latched1;
        public bool Applied0;
        public bool Applied1;
        public bool PhaseChanged;
    }

    public sealed class PairPlan
    {
        public PairProfile Profile;
        public uint GroupKey;
        public int Shooter;
        public bool Split;
        public float SplitUntil;
        public float Side = 1f;
        public float PursuitUntil;

        public readonly BvrStep[] Steps = new BvrStep[2];
        public readonly float[] Until = new float[2];
        public readonly float[] StartRange = new float[2];
        public readonly bool[] WasSupporting = new bool[2];
        public readonly bool[] WasDefending = new bool[2];

        public readonly bool[] Pending = new bool[2];
        public readonly BvrStep[] PendingStep = new BvrStep[2];
        public readonly float[] PendingUntil = new float[2];
        public readonly float[] PendingStart = new float[2];

        public readonly uint[] Targets = new uint[2];
        public int Swaps;

        public void Reset()
        {
            Profile = PairProfile.None;
            GroupKey = 0;
            Shooter = 0;
            Split = false;
            SplitUntil = 0f;
            Side = 1f;
            PursuitUntil = 0f;
            for (int i = 0; i < 2; i++)
            {
                Steps[i] = BvrStep.Commit;
                Until[i] = 0f;
                StartRange[i] = 0f;
                WasSupporting[i] = false;
                WasDefending[i] = false;
                Pending[i] = false;
                Targets[i] = 0;
            }
            Swaps = 0;
        }
    }

    /// <summary>
    /// Two-ship BVR profile machine (0.18.0 on PilotSkill 0…4): moves each slot through the BVR steps of the pair profile,
    /// keeps the shooter / cover split, and latches orders to a defending slot.
    /// </summary>
    public static class PairMachine
    {
        private static readonly BvrStep[] Desired = new BvrStep[2];
        private static readonly float[] UntilScratch = new float[2];
        private static readonly float[] StartScratch = new float[2];

        public static void Start(PairPlan p, PairProfile profile, uint groupKey, SlotInput[] s, float now, in MachineTuning t)
        {
            bool keepShooter = p.Profile != PairProfile.None;
            int shooter = keepShooter ? p.Shooter : 0;
            p.Reset();
            p.Profile = profile;
            p.GroupKey = groupKey;
            p.Shooter = CanShoot(in s[shooter]) || !CanShoot(in s[1 - shooter]) ? shooter : 1 - shooter;
            p.Side = s[1].Lateral >= s[0].Lateral ? 1f : -1f;
            for (int i = 0; i < 2; i++)
            {
                p.StartRange[i] = s[i].Range;
                p.WasSupporting[i] = s[i].Supporting;
                p.WasDefending[i] = s[i].Defending;
            }
            switch (profile)
            {
                case PairProfile.Offset:
                case PairProfile.Pincer:
                    p.Split = true;
                    p.SplitUntil = now + t.PincerSplitSeconds;
                    p.Steps[0] = p.Steps[1] = BvrStep.Offset;
                    break;
                case PairProfile.Defensive:
                    p.PursuitUntil = now + t.DefensivePursuitSeconds;
                    p.Steps[p.Shooter] = BvrStep.Commit;
                    p.Steps[1 - p.Shooter] = BvrStep.Crank;
                    break;
                case PairProfile.Wall:
                    p.Steps[0] = p.Steps[1] = BvrStep.Commit;
                    break;
                default:
                    p.Steps[p.Shooter] = BvrStep.Commit;
                    p.Steps[1 - p.Shooter] = BvrStep.Crank;
                    break;
            }
        }

        public static bool CanShoot(in SlotInput s) => s.Alive && s.Engaged && !s.Winchester && !s.Defending;

        public static MachineEvents Step(PairPlan p, SlotInput[] s, float now, in MachineTuning t)
        {
            var ev = default(MachineEvents);
            if (p.Profile == PairProfile.None)
            {
                return ev;
            }
            int sh = p.Shooter;
            if (!CanShoot(in s[sh]) && CanShoot(in s[1 - sh]))
            {
                p.Shooter = 1 - sh;
                p.Swaps++;
                ev.Swapped = true;
            }

            BvrStep[] desired = Desired;
            float[] until = UntilScratch;
            float[] start = StartScratch;
            for (int i = 0; i < 2; i++)
            {
                desired[i] = p.Steps[i];
                until[i] = p.Until[i];
                start[i] = p.StartRange[i];
            }
            bool supportEnded = p.WasSupporting[p.Shooter] && !s[p.Shooter].Supporting;

            switch (p.Profile)
            {
                case PairProfile.Wall:
                    for (int i = 0; i < 2; i++)
                    {
                        Generic(i, s, now, desired, until, start);
                    }
                    break;
                case PairProfile.Skate:
                    Skate(p, s, now, supportEnded, desired, until, start);
                    break;
                case PairProfile.Offset:
                    if (p.Split && SplitOver(p, s, now, offset: true))
                    {
                        p.Split = false;
                        ev.PhaseChanged = true;
                        desired[p.Shooter] = BvrStep.Commit;
                        desired[1 - p.Shooter] = BvrStep.Crank;
                        until[0] = until[1] = 0f;
                    }
                    if (!p.Split)
                    {
                        ShooterCover(p, s, now, desired, until, start);
                    }
                    break;
                case PairProfile.Pincer:
                    if (p.Split && SplitOver(p, s, now, offset: false))
                    {
                        p.Split = false;
                        ev.PhaseChanged = true;
                        desired[0] = desired[1] = BvrStep.Commit;
                        until[0] = until[1] = 0f;
                    }
                    if (!p.Split)
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            if (desired[i] == BvrStep.Commit && s[i].SpikedHot && s[i].Range > s[i].Mar && s[i].InFlight == 0)
                            {
                                desired[i] = BvrStep.Notch;
                                until[i] = now + t.NotchSeconds;
                                start[i] = s[i].Range;
                                continue;
                            }
                            Generic(i, s, now, desired, until, start);
                        }
                    }
                    break;
                case PairProfile.Grinder:
                    Grinder(p, s, now, supportEnded, desired, until, start, ref ev);
                    break;
                case PairProfile.Defensive:
                    Defensive(p, s, now, in t, desired, until, start);
                    break;
            }

            for (int i = 0; i < 2; i++)
            {
                bool changed = desired[i] != p.Steps[i] || until[i] != p.Until[i];
                if (s[i].Defending && t.LatchOrders)
                {
                    if (changed)
                    {
                        if (!p.Pending[i])
                        {
                            if (i == 0)
                            {
                                ev.Latched0 = true;
                            }
                            else
                            {
                                ev.Latched1 = true;
                            }
                        }
                        p.Pending[i] = true;
                        p.PendingStep[i] = desired[i];
                        p.PendingUntil[i] = until[i];
                        p.PendingStart[i] = start[i];
                    }
                }
                else
                {
                    if (p.Pending[i])
                    {
                        p.Pending[i] = false;
                        if (p.PendingUntil[i] <= 0f || now < p.PendingUntil[i])
                        {
                            desired[i] = p.PendingStep[i];
                            until[i] = p.PendingUntil[i];
                            start[i] = p.PendingStart[i];
                        }
                        if (i == 0)
                        {
                            ev.Applied0 = true;
                        }
                        else
                        {
                            ev.Applied1 = true;
                        }
                    }
                    p.Steps[i] = desired[i];
                    p.Until[i] = until[i];
                    p.StartRange[i] = start[i];
                }
                p.WasSupporting[i] = s[i].Supporting;
                p.WasDefending[i] = s[i].Defending;
            }
            return ev;
        }

        private static void Generic(int i, SlotInput[] s, float now, BvrStep[] step, float[] until, float[] start)
        {
            SlotInput x = s[i];
            switch (step[i])
            {
                case BvrStep.Commit:
                case BvrStep.Crank:
                case BvrStep.Offset:
                    if (x.Range < x.Mar && x.Hot && x.InFlight == 0 && x.Launched)
                    {
                        if (BvrProfile.PressInsideMar(x.Skill, x.Bravery))
                        {
                            step[i] = BvrStep.Press;
                            until[i] = 0f;
                        }
                        else
                        {
                            Pump(i, s, now, step, until, start);
                        }
                    }
                    else if (step[i] != BvrStep.Commit)
                    {
                        step[i] = BvrStep.Commit;
                        until[i] = 0f;
                    }
                    break;
                case BvrStep.Pump:
                    if (PumpOver(in x, now, until[i], start[i]))
                    {
                        step[i] = BvrStep.Commit;
                        until[i] = 0f;
                    }
                    break;
                case BvrStep.Notch:
                    if (now >= until[i] || x.Range < x.Mar)
                    {
                        if (x.Range < x.Mar && x.Hot)
                        {
                            Pump(i, s, now, step, until, start);
                        }
                        else
                        {
                            step[i] = BvrStep.Commit;
                            until[i] = 0f;
                        }
                    }
                    break;
            }
        }

        private static void ShooterCover(PairPlan p, SlotInput[] s, float now, BvrStep[] step, float[] until, float[] start)
        {
            int sh = p.Shooter;
            int cv = 1 - sh;
            Generic(sh, s, now, step, until, start);
            CoverStep(cv, s, now, step, until, start);
        }

        /// <remarks>V33: inside MAR a brave cover presses like the shooter instead of leaving him alone; the defensive pair turns away.</remarks>
        private static void CoverStep(int cv, SlotInput[] s, float now, BvrStep[] step, float[] until, float[] start, bool mayPress = true)
        {
            SlotInput x = s[cv];
            if (step[cv] == BvrStep.Pump)
            {
                if (PumpOver(in x, now, until[cv], start[cv]))
                {
                    step[cv] = BvrStep.Crank;
                    until[cv] = 0f;
                }
                return;
            }
            if (x.Range < x.Mar && x.Hot)
            {
                if (mayPress && BvrProfile.PressInsideMar(x.Skill, x.Bravery))
                {
                    step[cv] = BvrStep.Press;
                    until[cv] = 0f;
                    return;
                }
                Pump(cv, s, now, step, until, start);
                return;
            }
            step[cv] = BvrStep.Crank;
            until[cv] = 0f;
        }

        private static void Skate(PairPlan p, SlotInput[] s, float now, bool supportEnded, BvrStep[] step, float[] until, float[] start)
        {
            int sh = p.Shooter;
            int cv = 1 - sh;
            bool pumping = step[sh] == BvrStep.Pump;
            if (!pumping && supportEnded && BvrProfile.SkatePump(s[sh].Range, s[sh].Dor, s[sh].HisRdyn))
            {
                Pump(sh, s, now, step, until, start);
            }
            else
            {
                Generic(sh, s, now, step, until, start);
            }
            if (step[sh] == BvrStep.Pump)
            {
                step[cv] = BvrStep.Pump;
                until[cv] = until[sh];
                if (!pumping)
                {
                    start[cv] = s[cv].Range;
                }
            }
            else if (step[cv] == BvrStep.Pump && pumping)
            {
                step[cv] = BvrStep.Crank;
                until[cv] = 0f;
            }
            else
            {
                CoverStep(cv, s, now, step, until, start);
            }
        }

        private static void Grinder(PairPlan p, SlotInput[] s, float now, bool supportEnded, BvrStep[] step, float[] until, float[] start,
            ref MachineEvents ev)
        {
            int sh = p.Shooter;
            int cv = 1 - sh;
            if (supportEnded && step[sh] != BvrStep.Pump)
            {
                Pump(sh, s, now, step, until, start);
                if (CanShoot(in s[cv]))
                {
                    p.Shooter = cv;
                    p.Swaps++;
                    ev.Swapped = true;
                    step[cv] = BvrStep.Commit;
                    until[cv] = 0f;
                    return;
                }
            }
            Generic(sh, s, now, step, until, start);
            CoverStep(cv, s, now, step, until, start);
        }

        private static void Defensive(PairPlan p, SlotInput[] s, float now, in MachineTuning t, BvrStep[] step, float[] until, float[] start)
        {
            int sh = p.Shooter;
            int cv = 1 - sh;
            // V32: the pair turns cold together, so a missile either of them still guides holds both (inside MAR the skin comes first).
            bool threatened = (MustPump(in s[0]) || MustPump(in s[1])) && !Guiding(in s[0]) && !Guiding(in s[1]);
            if (step[sh] == BvrStep.Pump)
            {
                if (PumpOver(in s[sh], now, until[sh], start[sh]))
                {
                    step[sh] = BvrStep.Commit;
                    until[sh] = 0f;
                    step[cv] = BvrStep.Crank;
                    until[cv] = 0f;
                    p.PursuitUntil = now + t.DefensivePursuitSeconds;
                }
                return;
            }
            if (now >= p.PursuitUntil && threatened)
            {
                Pump(sh, s, now, step, until, start);
                step[cv] = BvrStep.Pump;
                until[cv] = until[sh];
                start[cv] = s[cv].Range;
                return;
            }
            Generic(sh, s, now, step, until, start);
            CoverStep(cv, s, now, step, until, start, mayPress: false);
        }

        private static bool MustPump(in SlotInput x) => x.Engaged && x.Hot && BvrProfile.DefensivePump(x.Range, x.Dor, x.HisBest, x.Supporting, x.Mar);

        private static bool Guiding(in SlotInput x) => x.Supporting && x.Range >= x.Mar;

        private static bool SplitOver(PairPlan p, SlotInput[] s, float now, bool offset)
        {
            for (int i = 0; i < 2; i++)
            {
                if (!s[i].Engaged)
                {
                    continue;
                }
                if (s[i].InFlight > 0)
                {
                    return true;
                }
                if (offset ? s[i].Range <= s[i].Rlaunch * PairChoice.OffsetRangeFactor : s[i].Range <= s[i].Dor)
                {
                    return true;
                }
            }
            return now >= p.SplitUntil;
        }

        private static void Pump(int i, SlotInput[] s, float now, BvrStep[] step, float[] until, float[] start)
        {
            float openBy = Ranges.PumpOpen(s[i].HisBest);
            step[i] = BvrStep.Pump;
            until[i] = now + Ranges.PumpSeconds(openBy, Math.Max(50f, s[i].Speed));
            start[i] = s[i].Range;
        }

        private static bool PumpOver(in SlotInput x, float now, float until, float startRange)
        {
            return now >= until || x.Range >= startRange + Ranges.PumpOpen(x.HisBest);
        }

        public static void Tasks(PairPlan p, SlotInput[] s, uint target0, uint target1, float now, in MachineTuning t, ElementTask[] tasks)
        {
            for (int i = 0; i < 2; i++)
            {
                uint target = i == 0 ? target0 : target1;
                if (s[i].Defending && t.LatchOrders && p.Targets[i] != 0)
                {
                    target = p.Targets[i];
                }
                p.Targets[i] = target;
                ref ElementTask k = ref tasks[i];
                k.Valid = p.Profile != PairProfile.None && s[i].Alive && s[i].Engaged && target != 0;
                k.Profile = p.Profile;
                k.Step = p.Steps[i];
                k.Until = p.Until[i];
                k.TargetId = target;
                k.IssuedAt = now;
                bool both = p.Profile == PairProfile.Wall || p.Profile == PairProfile.Pincer || (p.Split && p.Profile == PairProfile.Offset);
                k.Tactic = both || i == p.Shooter ? Tactic.Shooter : Tactic.Cover;
                k.CoverMayShoot = k.Tactic == Tactic.Cover && (k.Step == BvrStep.Press || !CanShoot(in s[p.Shooter]));
                float ownSide = s[i].Lateral >= s[1 - i].Lateral ? 1f : -1f;
                if (s[i].Lateral == s[1 - i].Lateral)
                {
                    ownSide = i == 0 ? -1f : 1f;
                }
                k.SplitDeg = 0f;
                k.OffsetMeters = 0f;
                if (k.Step == BvrStep.Offset && p.Profile == PairProfile.Pincer)
                {
                    k.Side = ownSide;
                    k.SplitDeg = t.PincerSplitDeg;
                }
                else if (k.Step == BvrStep.Offset)
                {
                    k.Side = p.Side;
                    k.OffsetMeters = BvrProfile.OffsetDistance(s[i].OwnBest) + (i == 0 ? 0f : t.WingOffsetExtra);
                }
                else
                {
                    k.Side = ownSide;
                }
            }
        }
    }
}
