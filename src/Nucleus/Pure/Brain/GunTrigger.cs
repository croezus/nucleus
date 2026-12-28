using System;

namespace Nucleus.Pure.Brain
{
    public struct GunTriggerInput
    {
        public float Now;
        /// <summary>Aim error from the gun axis, deg, and its rate, deg/s.</summary>
        public float AimOff;
        public float AimRate;
        public float TargetRadius;
        public float Range;
        public float FireRange;
        public float Closure;
        public bool Snapshot;
        /// <summary>He changes his turn (<see cref="GunsLogic.Jinking"/>).</summary>
        public bool Jinking;
        /// <summary>The last rounds are kept (<see cref="GunsLogic.ReserveHold"/>).</summary>
        public bool Reserve;
        public float BurstSeconds;
        /// <summary>Share of the gun's load left.</summary>
        public float AmmoShare;
        public float Skill;
        /// <summary>Two rolls in [0, 1) for the length of a harassing burst and the pause after it.</summary>
        public float RollA;
        public float RollB;
    }

    /// <summary>When the trigger is held in a gun attack: one place for <c>GunsMode</c> and the duel simulator.</summary>
    public struct GunTrigger
    {
        public const float BurstGap = 0.4f;

        /// <summary>V49: beyond this only an aim within his size at a target that holds its turn counts as a shot, m. On the path of 192316 a perfect
        /// lead is within 7 m of him 91 % of the time from 500 m, 42 % from 700 m, 15 % from 900 m.</summary>
        public const float FarRange = 600f;
        /// <summary>V49: an aimed burst stops when the error is over this many tolerances, after <see cref="MinBurst"/> s.</summary>
        public const float BreakShare = 1.5f;
        /// <summary>V49: share of the look-ahead of <see cref="GunsLogic.InFireWindow"/> in a tracking shot: with all of it the first rounds left up to 5 deg off him.</summary>
        private const float TrackingCredit = 0.25f;
        private const float MinBurst = 0.1f;
        /// <summary>V49: harassing bursts: nose within this of the lead point, deg, this share of the load left, shortest burst, s.</summary>
        public const float HarassDeg = 2.5f;
        public const float HarassAmmo = 0.4f;
        private const float HarassMin = 0.2f;

        private float _harassAt;
        /// <summary>Harassing bursts since the caller last took the count.</summary>
        public int Harasses;

        public float BurstUntil;
        public float BurstStart;
        public float NextBurstAt;
        /// <summary>V49: the running burst is a harassing one: seen by him, not expected to hit.</summary>
        public bool Harassing;
        /// <summary>Bursts of the attack held by the discipline rules.</summary>
        public int HeldJink;
        public int HeldReserve;
        /// <summary>Bursts since the caller last took the count.</summary>
        public int Bursts;

        public void Begin(float now)
        {
            this = new GunTrigger { NextBurstAt = now, BurstStart = float.NegativeInfinity };
        }

        /// <summary>The aim error that counts as on him, deg: beyond <see cref="FarRange"/> his size without the floor of <see cref="GunsLogic.FireTolerance"/>.</summary>
        public static float Tolerance(float radius, float range, bool snapshot) => !snapshot && range > FarRange
            ? Math.Min(0.7f, 57.3f * Math.Max(3f, radius) / range) : GunsLogic.FireTolerance(radius, range, snapshot);

        /// <summary>One frame: true = fire.</summary>
        public bool Step(in GunTriggerInput inp)
        {
            bool far = !inp.Snapshot && inp.Range > FarRange;
            float tolerance = Tolerance(inp.TargetRadius, inp.Range, inp.Snapshot);
            bool firing = inp.Now < BurstUntil;
            if (firing && !Harassing && inp.Now - BurstStart >= MinBurst && inp.AimOff > BreakShare * tolerance)
            {
                BurstUntil = inp.Now;
                NextBurstAt = inp.Now + BurstGap;
                firing = false;
            }
            if (inp.Range <= inp.FireRange && GunsLogic.InFireWindow(inp.AimOff, inp.Snapshot ? inp.AimRate : inp.AimRate * TrackingCredit, tolerance) && inp.Now >= NextBurstAt)
            {
                if (inp.Reserve || (far && inp.Jinking))
                {
                    if (inp.Reserve)
                    {
                        HeldReserve++;
                    }
                    else
                    {
                        HeldJink++;
                    }
                    NextBurstAt = inp.Now + BurstGap;
                }
                else
                {
                    BurstStart = inp.Now;
                    BurstUntil = inp.Now + inp.BurstSeconds;
                    NextBurstAt = BurstUntil + BurstGap;
                    Harassing = false;
                    firing = true;
                    Bursts++;
                }
            }
            if (!firing && far && inp.Range <= inp.FireRange && inp.AimOff < HarassDeg && inp.AmmoShare > HarassAmmo && !inp.Reserve && inp.Now >= _harassAt)
            {
                BurstStart = inp.Now;
                BurstUntil = inp.Now + HarassMin + (PilotSkill.HarassSeconds.At(inp.Skill) - HarassMin) * inp.RollA;
                float pause = PilotSkill.HarassPause.At(inp.Skill);
                _harassAt = BurstUntil + pause * (0.65f + 0.7f * inp.RollB);
                Harassing = true;
                Harasses++;
                firing = true;
            }
            if (firing && !Harassing && BurstUntil - inp.Now < 0.1f
                && GunsLogic.KeepFiring(inp.AimOff, tolerance, inp.Range, inp.Now - BurstStart, inp.Closure))
            {
                BurstUntil = inp.Now + 0.1f;
                NextBurstAt = BurstUntil + BurstGap;
            }
            return inp.Now < BurstUntil;
        }
    }
}
