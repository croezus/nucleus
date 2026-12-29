using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Seeker category of an air-to-air missile station (0.17.0).</summary>
    public enum AaSeekerKind : byte
    {
        Other,
        Ir,
        Arh,
        Sarh,
    }

    /// <summary>Pure-logic descriptor of one live air-to-air missile station on an aircraft.</summary>
    public struct AaWeaponSpec
    {
        public int StationIndex;
        public AaSeekerKind Seeker;
        public float MinRange;
        public float MaxRange;
        public float MaxSpeed;
        /// <summary>Launch cone half-angle (degrees; WeaponInfo.targetRequirements.minAlignment, fallback 30°).</summary>
        public float BoresightDeg;
        /// <summary>0.35: maximum target speed accepted by this weapon (WeaponInfo.targetRequirements.maxSpeed; 0 = unrestricted).</summary>
        public float TargetMaxSpeed;
        /// <summary>0.35: minimum target IR requirement (WeaponInfo.targetRequirements.minIR; &gt; 0 requires target IR signature).</summary>
        public float MinIr;
        /// <summary>0.35: true when WeaponInfo.effectiveness.antiMissile &lt;= 0 (cannot engage missiles).</summary>
        public bool DisallowMissileTarget;
        public bool HomeOnJam;
        /// <summary>How far the radar missile climbs on the way (vanilla <c>ARHSeeker.loftAmount</c>: Scythe 0.7, Scimitar 0.1; 0 = straight).</summary>
        public float LoftAmount;
        public int Ammo;
        public bool Ready;

        public bool IsRadar => Seeker == AaSeekerKind.Arh || Seeker == AaSeekerKind.Sarh;
    }

    /// <summary>Tactical context for picking which air-to-air missile to fire.</summary>
    public struct WeaponSelectionInput
    {
        public float Range;
        public float Closure;
        /// <summary>Off-boresight angle from own nose to target, deg.</summary>
        public float Ata;
        /// <summary>Target nose angle to us (0 = hot head-on, 90 = beam, 180 = cold rear aspect), deg.</summary>
        public float HisAta;
        public bool InWvr;
        public bool TargetFlaring;
        public bool TargetAfterburner;
        /// <summary>0.35: true when engaging a missile target (enforces TargetMaxSpeed, MinIr, and AntiMissile gates).</summary>
        public bool TargetIsMissile;
        /// <summary>0.35: true when the missile target is a Piledriver TBM (exempts from TargetMaxSpeed so TBMs remain interceptable).</summary>
        public bool TargetIsPiledriver;
        /// <summary>0.35: live target speed (m/s) for targetRequirements.maxSpeed checks.</summary>
        public float TargetSpeed;
        /// <summary>0.35: live target IR signature (Unit.HasIRSignature) for targetRequirements.minIR checks.</summary>
        public bool TargetHasIr;
        public bool OwnTrack;
        public bool FactionTrack;
        public bool NonFighter;
        public bool Threatened;
        public float Skill;
        /// <summary>Allow flare-hold discipline (Brain.Launch.FlareHold).</summary>
        public bool FlareHoldEnabled;
        /// <summary>Random roll in [0, 1) for skill-based flare discipline.</summary>
        public double FlareRoll;
        /// <summary>Enable hit-certainty (Pk) evaluation per candidate station.</summary>
        public bool UseShotPk;
        /// <summary>Multiplier on minimum Pk threshold (1 = default).</summary>
        public float PkThresholdScale;
        /// <summary>Own altitude (m ASL) for contextual long-range ramjet launch cap.</summary>
        public float OwnAlt;
        /// <summary>Active map span (km) for contextual long-range launch cap (0 = legacy uncapped).</summary>
        public float MapSizeKm;
        /// <summary>True when executing a high-altitude AWACS hunt: prefers Scimitars (&gt; 65 km) and unlocks high-alt reach.</summary>
        public bool PreferLongAa;
        /// <summary>True when the long-range radar missiles (&gt; 65 km) are kept for another target (an AWACS hunt).</summary>
        public bool ReserveLongAa;
        /// <summary>True when the aircraft has no IR missile left, or never had one (<see cref="WeaponChoice.IsFreeRadarShot"/>).</summary>
        public bool NoIrLeft;
        /// <summary>Physical &amp; tactical context for <see cref="ShotPk.Evaluate"/> (used when <see cref="UseShotPk"/> is true).</summary>
        public ShotPkInput PkInput;
    }

    /// <summary>Result of <see cref="WeaponChoice.Pick"/>.</summary>
    public struct WeaponPick
    {
        public int SpecIndex;
        public float Rdyn;
        public float Rlaunch;
        public bool FlareHold;
        public bool BadGeometry;
        public bool LowPk;
        public float Pk;
        public float MinPk;
        public float Eta;
        public string RejectReason;

        public bool Found => SpecIndex >= 0;
    }

    /// <summary>
    /// Full-spectrum air-to-air weapon selection (0.17.0): scores every live A-A missile station against range, aspect, WVR/BVR regime,
    /// active target flares and launch geometry so mixed loadouts (e.g. IRM-S2 + MMR-S3, AAM-29 + NL-98/AAM-36) use the right missile.
    /// </summary>
    public static class WeaponChoice
    {
        /// <summary>
        /// Picks the best air-to-air missile from <paramref name="specs"/>[0..<paramref name="count"/>).
        /// Returns <see cref="WeaponPick.SpecIndex"/> = -1 when no missile is in range / ready.
        /// </summary>
        public static WeaponPick Pick(AaWeaponSpec[] specs, int count, in WeaponSelectionInput inp)
        {
            var best = new WeaponPick { SpecIndex = -1, RejectReason = LaunchRules.TooFar };
            if (specs == null || count <= 0)
            {
                return best;
            }

            float bestScore = float.NegativeInfinity;
            bool sawAnyInRange = false;
            float longestRlaunch = 0f;
            bool sawTooClose = false;
            bool sawNoTrack = false;
            bool sawNotReady = false;
            bool sawReserved = false;

            for (int i = 0; i < count; i++)
            {
                AaWeaponSpec w = specs[i];
                if (w.Ammo <= 0 || w.MaxRange <= 0f)
                {
                    continue;
                }
                if (inp.ReserveLongAa && w.IsRadar && Ranges.IsLongMissile(w.MaxRange))
                {
                    sawReserved = true;
                    continue;
                }
                if (inp.TargetIsMissile)
                {
                    if (w.DisallowMissileTarget)
                    {
                        continue;
                    }
                    if (w.TargetMaxSpeed > 0f && !inp.TargetIsPiledriver && inp.TargetSpeed > w.TargetMaxSpeed)
                    {
                        continue;
                    }
                    if (w.MinIr > 0f && !inp.TargetHasIr)
                    {
                        continue;
                    }
                }
                float rdyn = Ranges.Rdyn(w.MaxRange, inp.Closure, w.MaxSpeed);
                float rlaunch = inp.MapSizeKm > 0f
                    ? Ranges.Rlaunch(rdyn, w.MaxRange, inp.Skill, inp.NonFighter, inp.Threatened, inp.OwnAlt, inp.MapSizeKm, inp.PreferLongAa, w.IsRadar)
                    : Ranges.Rlaunch(rdyn, w.MaxRange, inp.Skill, inp.NonFighter, inp.Threatened);
                if (w.IsRadar && !inp.TargetIsMissile)
                {
                    rlaunch *= Ranges.FleeingScale(w.MaxRange, inp.HisAta, inp.NonFighter);
                }
                if (rlaunch <= 0f)
                {
                    continue;
                }
                longestRlaunch = Math.Max(longestRlaunch, rlaunch);
                if (inp.Range < w.MinRange)
                {
                    sawTooClose = true;
                    continue;
                }
                if (inp.Range > rlaunch)
                {
                    continue;
                }
                sawAnyInRange = true;
                bool trackOk = w.Seeker == AaSeekerKind.Ir ? inp.OwnTrack : (inp.OwnTrack || inp.FactionTrack);
                if (!trackOk)
                {
                    sawNoTrack = true;
                    continue;
                }
                if (!w.Ready)
                {
                    sawNotReady = true;
                    continue;
                }

                bool flareHold = ShouldHoldForFlares(in w, in inp);
                bool free = inp.NoIrLeft && IsFreeRadarShot(in w, in inp);
                bool badGeo = !free && IsBadLaunchGeometry(in w, in inp, rlaunch);
                ShotPkResult pkRes = default;
                bool lowPk = false;
                if (inp.UseShotPk)
                {
                    float scale = inp.PkThresholdScale > 0f ? inp.PkThresholdScale : 1f;
                    pkRes = ShotPk.Evaluate(in w, rlaunch, in inp.PkInput, scale);
                    if (free)
                    {
                        pkRes.MinPk = Math.Min(pkRes.MinPk, FreeRadarMinPk);
                    }
                    lowPk = !pkRes.Pass;
                }

                float score = ScoreStation(in w, in inp, rlaunch, flareHold, badGeo, inp.UseShotPk, in pkRes);
                if (score > bestScore)
                {
                    bestScore = score;
                    best.SpecIndex = i;
                    best.Rdyn = rdyn;
                    best.Rlaunch = rlaunch;
                    best.FlareHold = flareHold;
                    best.BadGeometry = badGeo;
                    best.LowPk = lowPk;
                    best.Pk = pkRes.Pk;
                    best.MinPk = pkRes.MinPk;
                    best.Eta = pkRes.Eta;
                    best.RejectReason = LaunchRules.Ok;
                }
            }

            if (!best.Found)
            {
                best.Rlaunch = longestRlaunch; // for the trace: how far the bot could have shot
                if (!sawAnyInRange)
                {
                    best.RejectReason = sawTooClose ? LaunchRules.TooClose : sawReserved ? LaunchRules.Reserved : LaunchRules.TooFar;
                }
                else if (sawNoTrack)
                {
                    best.RejectReason = LaunchRules.NoTrack;
                }
                else if (sawNotReady)
                {
                    best.RejectReason = LaunchRules.NotReady;
                }
            }
            return best;
        }

        /// <summary>NI2: closest shot of a pilot without IR missiles, with a long (&gt; 65 km) and with any other radar missile.</summary>
        public const float FreeLongMinRange = 5000f;
        public const float FreeRadarMinRange = 2000f;
        public const float FreeRadarMaxRange = 15000f;
        /// <summary>NI2: only a hopeless shot is held.</summary>
        public const float FreeRadarMinPk = 0.05f;

        /// <summary>
        /// NI2: a radar shot at a close aircraft that a pilot without IR missiles takes whatever the aspect and at almost any hit chance:
        /// he has nothing better for this range. The missile's own limits (minimum range, launch cone) still count.
        /// </summary>
        public static bool IsFreeRadarShot(in AaWeaponSpec w, in WeaponSelectionInput inp)
        {
            return w.IsRadar && !inp.TargetIsMissile && inp.Range <= FreeRadarMaxRange
                && inp.Range >= (Ranges.IsLongMissile(w.MaxRange) ? FreeLongMinRange : FreeRadarMinRange);
        }

        /// <summary>
        /// Skilled pilots hold an IR shot while the target is actively dumping flares (unless very close in rear-aspect with afterburner).
        /// </summary>
        public static bool ShouldHoldForFlares(in AaWeaponSpec w, in WeaponSelectionInput inp)
        {
            if (w.Seeker != AaSeekerKind.Ir || !inp.TargetFlaring || !inp.FlareHoldEnabled)
            {
                return false;
            }
            // Dead-six close shot into an afterburning engine can still punch through flares.
            if (inp.TargetAfterburner && inp.HisAta > 135f && inp.Range < 2000f)
            {
                return false;
            }
            float p = PilotSkill.FlareHoldChance.At(inp.Skill);
            return p > 0f && inp.FlareRoll < p;
        }

        /// <summary>
        /// Rejects hopeless WVR shots: extreme off-boresight very close to minRange where the missile cannot make the turn,
        /// or a cold/beaming target at the very edge of launch range.
        /// </summary>
        public static bool IsBadLaunchGeometry(in AaWeaponSpec w, in WeaponSelectionInput inp, float rlaunch)
        {
            float bore = w.BoresightDeg > 0f ? w.BoresightDeg : 30f;
            if (inp.Ata > bore)
            {
                return false; // LaunchRules.Check reports OffNose cleanly
            }
            // Very close + high off-boresight: missile flies past before seeker/fins can pull onto target.
            if (inp.InWvr && inp.Range < Math.Max(w.MinRange * 1.35f, 1100f) && inp.Ata > 32f)
            {
                return true;
            }
            // Heavy long-range ramjet (AAM-36 Scimitar, > 65 km): poor turning authority inside 12 km against beaming/cold targets.
            if (w.IsRadar && Ranges.IsLongMissile(w.MaxRange) && inp.Range < 12000f && inp.HisAta > 75f)
            {
                return true;
            }
            // Cold fleeing target at the outer edge (> 90 % Rlaunch) with negative closure: missile runs out of energy.
            if (inp.HisAta > 125f && inp.Closure < -40f && inp.Range > 0.88f * rlaunch && inp.Skill >= 0.8f)
            {
                return true;
            }
            return false;
        }

        private static float ScoreStation(in AaWeaponSpec w, in WeaponSelectionInput inp, float rlaunch, bool flareHold, bool badGeo, bool useShotPk, in ShotPkResult pkRes)
        {
            float score = 0f;
            float bore = w.BoresightDeg > 0f ? w.BoresightDeg : 30f;
            // 0.22.0: heavy long-range ramjet missiles (AAM-36 Scimitar, > 65 km) need ramp-up distance; strongly prefer Scythe / IR under 10 km.
            if (w.IsRadar && Ranges.IsLongMissile(w.MaxRange) && inp.Range < 10000f)
            {
                score -= 60f;
            }
            else if (inp.PreferLongAa && w.IsRadar && Ranges.IsLongMissile(w.MaxRange) && inp.Range >= 15000f)
            {
                score += 35f;
            }

            // Strongly prefer a weapon that can actually fire right now (no flare hold, no bad geometry, inside boresight, passes Pk).
            if (inp.Ata <= bore)
            {
                score += 40f;
            }
            if (!flareHold)
            {
                score += 35f;
            }
            if (!badGeo)
            {
                score += 25f;
            }
            if (useShotPk)
            {
                score += pkRes.Pk * 45f;
                if (pkRes.Pass)
                {
                    score += 30f;
                }
            }

            if (inp.InWvr)
            {
                if (w.Seeker == AaSeekerKind.Ir)
                {
                    score += 30f;
                    // Prefer the tighter-envelope IR missile (e.g. IRM-S2 over MMR-S3) at close range (< 5 km),
                    // and longer IR (MMR-S3) at WVR outer edge (5–12 km).
                    if (inp.Range < 5000f)
                    {
                        score += Math.Max(0f, 15f - w.MaxRange * 0.001f);
                    }
                    else
                    {
                        score += Math.Min(15f, w.MaxRange * 0.001f);
                    }
                    if (inp.TargetAfterburner || inp.HisAta > 110f)
                    {
                        score += 8f; // hot rear-aspect IR shot
                    }
                }
                else if (w.IsRadar)
                {
                    // ARH in WVR: great when target is flaring, head-on at 4–12 km, or no IR available.
                    score += 15f;
                    if (inp.TargetFlaring)
                    {
                        score += 20f;
                    }
                    if (inp.HisAta < 60f && inp.Range >= 3500f)
                    {
                        score += 10f; // head-on / pre-merge ARH shot
                    }
                    // Prefer shorter/more agile ARH (AAM-29 over AAM-36) in WVR.
                    score += Math.Max(0f, 12f - w.MaxRange * 0.00015f);
                }
            }
            else
            {
                // BVR: prefer radar missiles; use longest range when far, save ultra-long (AAM-36) when well inside medium ARH range.
                if (w.IsRadar)
                {
                    score += 40f;
                    if (inp.Range > 25000f)
                    {
                        score += Math.Min(25f, w.MaxRange * 0.0003f); // favour NL-98 / AAM-36 at long range
                    }
                    else
                    {
                        // Inside 25 km: AAM-29 is ideal; save AAM-36 if AAM-29 is well inside its envelope.
                        score += Math.Max(0f, 15f - Math.Abs(w.MaxRange - 35000f) * 0.00025f);
                    }
                    if (w.HomeOnJam)
                    {
                        score += 3f;
                    }
                }
                else if (w.Seeker == AaSeekerKind.Ir)
                {
                    score += 10f; // IR fallback at BVR/WVR boundary (e.g. MMR-S3 at 13 km or IR-only fighter)
                }
            }

            // Slight preference for deeper-in-envelope shots (better Pk).
            float frac = rlaunch > 1f ? inp.Range / rlaunch : 1f;
            score += (1f - Math.Min(1f, frac)) * 8f;
            return score;
        }
    }
}
