using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Physical and tactical inputs for estimating air-to-air missile hit certainty (<see cref="ShotPk"/>).
    /// Pure: no Unity or game types.
    /// </summary>
    public struct ShotPkInput
    {
        public float Range;
        /// <summary>Closing speed, m/s (+ closing, - opening).</summary>
        public float Closure;
        /// <summary>Off-boresight angle from own nose to target, deg (0..180).</summary>
        public float Ata;
        /// <summary>Target nose angle to us, deg (0 = hot head-on, 90 = beam/notch, 180 = cold rear aspect).</summary>
        public float HisAta;

        public float OwnSpeed;
        public float OwnAlt;

        public float TargetSpeed;
        public float TargetCornerSpeed;
        public float TargetGLimit;
        public float TargetAlt;
        public float TargetRadarAlt;
        /// <summary>Live target radar cross-section (m² equivalent; &lt;= 0 = unknown).</summary>
        public float TargetRcs;
        /// <summary>Live non-flare engine IR intensity (&lt;= 0 = unknown).</summary>
        public float TargetIrIntensity;
        /// <summary>IR intensity of the same engine at idle throttle (&lt;= 0 = unknown): a target that defends cuts its throttle (tracker #71).</summary>
        public float TargetIrIdle;
        public bool TargetAfterburner;
        public bool TargetFlaring;
        /// <summary>Target horizontal turn rate toward 90° beam, deg/s (&gt; 0 = turning toward notch).</summary>
        public float TargetYawRateTowardBeam;

        /// <summary>Estimated target ECM capacitor charge in [0, 1] (with fog-of-war noise), or NaN when estimation is disabled.</summary>
        public float EstCapacitor;
        /// <summary>Estimated target flare ammo (&gt;= 0, with fog-of-war noise), or -1 when estimation is disabled.</summary>
        public int EstFlares;

        /// <summary>Target is already under attack by another allied missile from a different azimuth (&gt;= 35° off).</summary>
        public bool TargetBracketed;
        /// <summary>Target is merged / dogfighting with a friendly aircraft (&lt;= 4 km).</summary>
        public bool TargetDogfightingAlly;

        public bool NonFighter;
        public bool Threatened;
        public bool InWvr;
        public bool LowAmmo;
        public int TotalAaAmmo;
        public float Skill;
    }

    /// <summary>Result of <see cref="ShotPk.Evaluate"/>.</summary>
    public struct ShotPkResult
    {
        /// <summary>Estimated hit certainty in [0.02, 0.98].</summary>
        public float Pk;
        /// <summary>Required minimum Pk threshold for this pilot and tactical situation.</summary>
        public float MinPk;
        /// <summary>Estimated missile time of flight (seconds).</summary>
        public float Eta;
        /// <summary>Estimated seconds for the target to reach the 90° Doppler notch (radar missiles; 0 for IR).</summary>
        public float TimeToNotch;

        public bool Pass => Pk >= MinPk;
    }

    /// <summary>
    /// Air-to-air missile hit-certainty (Pk) evaluator: estimates whether a candidate missile has a realistic chance
    /// to hit given target aspect (beam / flanking / cold), maneuverability vs. missile ETA, altitude clutter,
    /// RCS / IR signature, noisy countermeasure estimates, and target task saturation.
    /// Zero allocation; pure logic.
    /// </summary>
    public static class ShotPk
    {
        /// <summary>
        /// Evaluates <paramref name="w"/> against <paramref name="inp"/> and compares the resulting <see cref="ShotPkResult.Pk"/>
        /// to <see cref="MinThreshold"/>.
        /// </summary>
        public static ShotPkResult Evaluate(in AaWeaponSpec w, float rlaunch, in ShotPkInput inp, float thresholdScale = 1f)
        {
            bool headOnThreat = (inp.Threatened || inp.Closure > 80f) && inp.HisAta <= 45f && !inp.NonFighter;
            float minPk = MinThreshold(inp.Skill, inp.InWvr, inp.Threatened, inp.LowAmmo, inp.TotalAaAmmo, thresholdScale, w.Seeker, inp.NonFighter,
                w.IsRadar ? StealthStrength(inp.TargetRcs) : 0f, Ranges.IsLongMissile(w.MaxRange));
            if (headOnThreat && w.Seeker != AaSeekerKind.Ir)
            {
                minPk = Math.Min(minPk, Clamp(minPk - 0.10f, 0.14f, 0.85f));
            }
            if (w.MaxRange <= 0f || inp.Range <= 0f)
            {
                return new ShotPkResult { Pk = 0.02f, MinPk = minPk, Eta = 99f, TimeToNotch = 0f };
            }

            float pk;
            float eta;
            float timeToNotch = 0f;
            if (w.IsRadar)
            {
                pk = EvaluateRadar(in w, rlaunch, in inp, out eta, out timeToNotch);
            }
            else if (w.Seeker == AaSeekerKind.Ir)
            {
                pk = EvaluateIr(in w, rlaunch, in inp, out eta);
            }
            else
            {
                pk = EvaluateGeneric(in w, rlaunch, in inp, out eta);
            }

            // Task saturation: a target already defending an allied missile from another azimuth or merged in a dogfight
            // cannot freely notch without exposing itself to the other threat. Flares cost it nothing, so an IR shot gains nothing (tracker #71).
            bool saturates = w.Seeker != AaSeekerKind.Ir;
            if (saturates && inp.TargetBracketed)
            {
                pk = Lerp(pk, 0.88f, 0.42f);
            }
            else if (saturates && inp.TargetDogfightingAlly)
            {
                pk = Lerp(pk, 0.82f, 0.35f);
            }

            pk = Clamp(pk, 0.02f, 0.98f);
            return new ShotPkResult
            {
                Pk = pk,
                MinPk = minPk,
                Eta = eta,
                TimeToNotch = timeToNotch,
            };
        }

        public const float PressureMinRange = 1500f;
        public const float PressureMaxRange = 5000f;
        public const float PressureMinPk = 0.08f;
        public const float PressureGapSeconds = 30f;

        /// <summary>
        /// V15: one IR missile at an enemy who points his nose at us from 1.5–5 km, although its hit chance is under the bar: he has to break
        /// or drop flares and gives up his own shot. One in the air, one per pass (<paramref name="sinceLast"/>), never the last one. The bar
        /// itself stays: it comes from real hits.
        /// </summary>
        public static bool Pressure(float range, float hisAta, float pk, int inFlight, int irLeft, float sinceLast)
        {
            return range >= PressureMinRange && range <= PressureMaxRange && hisAta <= 30f && pk >= PressureMinPk
                && inFlight == 0 && irLeft >= 2 && sinceLast >= PressureGapSeconds;
        }

        /// <summary>
        /// Dynamic minimum Pk required to fire: scales with pilot skill, tightens on low ammo,
        /// and relaxes slightly in WVR or when under immediate threat (pressure/counter-shot). Radar and IR missiles have
        /// their own bars (V3, V4, tracker #71).
        /// </summary>
        public static float MinThreshold(float skill, bool inWvr, bool threatened, bool lowAmmo, int totalAaAmmo, float thresholdScale = 1f,
            AaSeekerKind seeker = AaSeekerKind.Other, bool nonFighter = false, float stealth = 0f, bool longReach = false)
        {
            bool radar = seeker == AaSeekerKind.Arh || seeker == AaSeekerKind.Sarh;
            bool ir = seeker == AaSeekerKind.Ir;
            float t = (radar ? PilotSkill.MinShotPkArh : ir ? PilotSkill.MinShotPkIr : PilotSkill.MinShotPk).At(skill);
            if (radar && longReach)
            {
                // V31: for a Scimitar the estimate does tell shots apart (0.3 → 13 %, 0.5 → 32 % of 163), so its bar stays.
                t = Math.Max(t, PilotSkill.MinShotPkLongArh.At(skill));
            }
            if (radar && stealth > 0f)
            {
                // The low radar bar comes from ordinary fighters; against a stealth target the seeker limits are real, so the old bar returns.
                t = Lerp(t, Math.Max(t, PilotSkill.MinShotPk.At(skill)), stealth);
            }
            float ammoBias = totalAaAmmo > 0 ? AmmoRiskPolicy.AaShotPkBias(totalAaAmmo) : lowAmmo ? 0.13f : 0f;
            // V31: no ammunition margin on an ordinary radar shot: the estimate does not tell good ones from bad ones.
            t += radar ? 0.5f * ammoBias * (longReach ? 1f : stealth) : ir ? 0.3f * ammoBias : ammoBias;
            if (inWvr && !ir) // the IR bar is a real hit chance: just below it most shots are flared off, in a dogfight too
            {
                t -= 0.06f;
            }
            if (threatened)
            {
                t -= ir ? 0.02f : 0.12f;
            }
            float scale = Clamp(thresholdScale, 0.3f, 2.0f);
            return Clamp(t * scale, 0.12f, 0.85f);
        }

        /// <summary>0 = an ordinary radar target … 1 = the stealthiest (4th-root law; unknown RCS ≤ 0 counts as 0.6 m²).</summary>
        private static float StealthStrength(float rcs)
        {
            float f = ThreatModel.RcsRangeFactor(rcs > 0f ? rcs : 0.6f, 1.0f, 0.18f);
            return Clamp((0.75f - f) / 0.57f, 0f, 1f);
        }

        /// <summary>
        /// Applies a fog-of-war belief offset to a true target countermeasure value so the AI predicts
        /// rather than reading exact enemy capacitor or flare counts.
        /// <paramref name="signedNoise"/> should be in [-1, 1] and held sticky per target for several seconds.
        /// </summary>
        public static float ApplyFogNoise(float trueValue, float min, float max, float signedNoise, float amplitude)
        {
            float offset = Clamp(signedNoise, -1f, 1f) * Math.Max(0f, amplitude);
            return Clamp(trueValue + offset, min, max);
        }

        /// <summary>Applies proportional fog-of-war noise to an integer flare count (returns &gt;= 0).</summary>
        public static int ApplyFlareFogNoise(int trueFlares, float signedNoise, float amplitude)
        {
            if (trueFlares < 0)
            {
                return -1;
            }
            float scale = 1f + Clamp(signedNoise, -1f, 1f) * Math.Max(0f, amplitude);
            // Also add a small additive ±2 bias when near zero so empty isn't 100% omniscient.
            float est = trueFlares * scale + Clamp(signedNoise, -1f, 1f) * (amplitude * 5f);
            return est <= 0.5f ? 0 : (int)Math.Round(est);
        }

        // ---------------------------------------------------------------- Radar (ARH / SARH)

        private static float EvaluateRadar(in AaWeaponSpec w, float rlaunch, in ShotPkInput inp, out float eta, out float timeToNotch)
        {
            float mslTop = w.MaxSpeed > 50f ? w.MaxSpeed : 1100f;
            float altSpeedBonus = 1f + Clamp((inp.OwnAlt - 2000f) / 16000f, 0f, 0.25f);
            float vAvg = Math.Max(250f, (0.72f * mslTop + 0.35f * Math.Max(0f, inp.OwnSpeed)) * altSpeedBonus);
            eta = inp.Range / Math.Max(150f, vAvg + 0.5f * inp.Closure);

            // Range & kinematics envelope: a share of the missile's own reach, not of the pilot's launch range (V4: a pilot who may
            // shoot only close would otherwise rate the same shot worse).
            float reach = Math.Min(Ranges.Rdyn(w.MaxRange, inp.Closure, w.MaxSpeed), w.MaxRange);
            float frac = Clamp(inp.Range / Math.Max(1f, reach), 0f, 1.25f);
            float launchFrac = rlaunch > 1f ? Clamp(inp.Range / rlaunch, 0f, 1.25f) : 1f;
            float kRange = Lerp(0.96f, Ranges.IsLongMissile(w.MaxRange) ? 0.60f : 0.50f, Clamp((frac - 0.22f) / 0.78f, 0f, 1f));
            float altAdv = Clamp((inp.OwnAlt - inp.TargetAlt) / 8000f, -0.08f, 0.12f);
            kRange = Clamp(kRange + altAdv, 0.18f, 1.0f);

            // Cold / flanking oblique drag (~110..180 deg) with low or negative closure bleeds missile energy.
            if (inp.HisAta > 110f && inp.Closure < 60f)
            {
                float coldFrac = Clamp((inp.HisAta - 110f) / 70f, 0f, 1f);
                float dragFrac = Clamp((60f - inp.Closure) / 280f, 0f, 1f);
                kRange *= 1f - 0.44f * coldFrac * dragFrac * Clamp(frac, 0.30f, 1f);
            }

            // Heavy ramjet (AAM-36 Scimitar, > 65 km) needs ramp-up distance; poor turning inside 10 km.
            float ramjetFactor = 1f;
            if (Ranges.IsLongMissile(w.MaxRange) && inp.Range < 10000f)
            {
                ramjetFactor = Clamp(inp.Range / 10000f, 0.22f, 1f);
                if (inp.HisAta > 60f)
                {
                    ramjetFactor *= 0.65f;
                }
            }

            // Own off-boresight energy loss.
            float ataFactor = inp.Ata > 18f ? Clamp(1f - (inp.Ata - 18f) * 0.008f, 0.65f, 1f) : 1f;

            // Target maneuverability at live speed -> TimeToNotch.
            float beamDist = Math.Abs(inp.HisAta - 90f); // 0 = exact beam, 90 = hot or cold
            float corner = inp.TargetCornerSpeed > 30f ? inp.TargetCornerSpeed : 180f;
            float gLimit = inp.TargetGLimit > 1.5f ? inp.TargetGLimit : (inp.NonFighter ? 4f : 9f);
            float tgtSpd = Math.Max(40f, inp.TargetSpeed);
            float spdRatio = Clamp(tgtSpd / corner, 0.30f, 1.25f);
            float gAvail = gLimit * Clamp(spdRatio * spdRatio, 0.20f, 1.0f);
            float turnRateDeg = Clamp((gAvail * 9.81f / Math.Max(60f, tgtSpd)) * 57.29578f, 3.5f, 35f);

            float react = inp.NonFighter ? 4.0f : 1.8f;
            if (inp.TargetYawRateTowardBeam > 0f)
            {
                turnRateDeg = Math.Min(38f, turnRateDeg + 0.35f * inp.TargetYawRateTowardBeam);
                react = Math.Max(0.7f, react - Clamp(inp.TargetYawRateTowardBeam / 18f, 0f, 1.0f));
            }
            timeToNotch = beamDist / turnRateDeg + react;

            // Notch feasibility: compare missile ETA against target's time to reach 90° beam.
            float notchMargin = eta - timeToNotch;
            float clutter = Clamp(1f - (inp.TargetRadarAlt - 300f) / 2700f, 0.15f, 1.0f);
            float ecmPower;
            if (w.HomeOnJam && inp.Range > 6000f)
            {
                // Home-on-Jam ignores defensive ECM outside terminal 6 km; pure Doppler clutter notch only.
                ecmPower = 0.12f;
            }
            else
            {
                ecmPower = float.IsNaN(inp.EstCapacitor) ? 0.55f : Clamp(inp.EstCapacitor, 0.12f, 1.0f);
            }
            float rcs = inp.TargetRcs > 0f ? inp.TargetRcs : 0.6f;
            // 4th-root radar physics: low-RCS targets shrink ARH/SARH seeker acquisition range and amplify clutter/ECM lock-breaks.
            float rcsFactor = ThreatModel.RcsRangeFactor(rcs, 1.0f, 0.18f);
            float stealthEase = Clamp(1.0f / Math.Max(0.68f, rcsFactor), 0.75f, 1.45f);
            float pilotEvasion = inp.NonFighter ? 0.35f : 1.0f;

            // V4: only a target already near the beam defeats most shots (Scythe from 12 km: 6 % hits at the beam, 25–33 % at other aspects).
            // Compressed above 0.5 (0.9 → 0.66), not capped, so clutter and the target's jammer charge still count.
            float defeatEase = Clamp((0.28f + 0.58f * clutter * (0.35f + 0.65f * ecmPower) * stealthEase) * pilotEvasion, 0.10f, 0.90f);
            if (beamDist >= 22f && defeatEase > 0.5f)
            {
                defeatEase = 0.5f + (defeatEase - 0.5f) * 0.4f;
            }
            float marginFrac = Clamp((notchMargin + 1.5f) / 11.5f, 0f, 1f);
            float notchSurvive = 1f - defeatEase * marginFrac;

            // Extra immediate penalty if the target is already in or right next to the beam at medium/long ETA.
            if (beamDist < 22f && eta > 3.5f)
            {
                float alreadyBeam = Clamp((22f - beamDist) / 22f, 0f, 1f) * Clamp((eta - 3.5f) / 5.0f, 0f, 1f);
                notchSurvive *= 1f - 0.42f * alreadyBeam * clutter * pilotEvasion;
            }

            // Stalled / energy-depleted target cannot easily defeat kinematically.
            if (spdRatio < 0.65f)
            {
                float stallBonus = Clamp((0.65f - spdRatio) / 0.35f, 0f, 0.50f);
                notchSurvive = Lerp(notchSurvive, 1f, stallBonus);
            }

            // Hot head-on / threatened pressure shot: firing forces a closing opponent defensive instead of letting them shoot for free.
            bool headOnPress = !inp.NonFighter && inp.HisAta <= 45f && (inp.Threatened || inp.Closure > 80f);
            if (headOnPress)
            {
                notchSurvive = Lerp(notchSurvive, 0.85f, 0.45f);
            }

            // Direct seeker acquisition & lock-maintenance penalty against stealth targets (even at high alt or vs non-fighters like Alkyon/Darkreach).
            float rcsLockFactor = 1f;
            if (rcsFactor < 0.75f)
            {
                float stealthStrength = StealthStrength(rcs);
                float outerRange = Clamp((launchFrac - 0.25f) / 0.75f, 0f, 1f);
                rcsLockFactor = 1f - stealthStrength * (0.14f + 0.40f * outerRange);
            }

            float pk = kRange * ataFactor * notchSurvive * ramjetFactor * rcsLockFactor;

            // 0.22.5: long flight-time penalty — missiles flying > 14 s (or > 22 s for heavy ramjet Scimitar) give targets
            // ample time to duck behind terrain or for enemy air defence to intercept them.
            // Relaxed on hot head-on BVR pressure shots so fighters engage in BVR instead of holding fire until WVR.
            float etaSoft = Ranges.IsLongMissile(w.MaxRange) ? 22f : 14f;
            float etaHard = Ranges.IsLongMissile(w.MaxRange) ? 38f : 26f;
            if (eta > etaSoft)
            {
                float etaFrac = Clamp((eta - etaSoft) / (etaHard - etaSoft), 0f, 1f);
                float floor = (inp.NonFighter || headOnPress) ? 0.72f : 0.45f;
                pk *= Lerp(1f, floor, etaFrac);
            }

            // Truly hovering helicopter on the deck (< 18 m AGL, < 20 m/s): hopeless for radar (V4: 0.25 was above the lower radar bar).
            // Moving helicopters / low turboprops still present a valid radar return -> mild penalty only so jets fire from standoff instead of flying into gun range.
            if (inp.TargetRadarAlt < 18f && inp.TargetSpeed < 20f)
            {
                pk *= 0.10f;
            }
            else if (inp.TargetRadarAlt < 35f && inp.TargetSpeed <= 75f)
            {
                pk *= 0.75f;
            }
            else if (inp.TargetRadarAlt < 45f && inp.TargetSpeed < 100f)
            {
                pk *= 0.82f;
            }
            return pk;
        }

        // ---------------------------------------------------------------- IR

        private static float EvaluateIr(in AaWeaponSpec w, float rlaunch, in ShotPkInput inp, out float eta)
        {
            float mslTop = w.MaxSpeed > 50f ? w.MaxSpeed : 850f;
            float vAvg = Math.Max(220f, 0.68f * mslTop + 0.35f * Math.Max(0f, inp.OwnSpeed));
            eta = inp.Range / Math.Max(140f, vAvg + 0.5f * inp.Closure);

            float frac = rlaunch > 1f ? Clamp(inp.Range / rlaunch, 0f, 1.25f) : 1f;
            float kRange = Lerp(0.95f, 0.20f, Clamp((frac - 0.18f) / 0.82f, 0f, 1f));

            // Cold fleeing target at outer IR range.
            if (inp.HisAta > 125f && inp.Closure < -25f)
            {
                float coldFrac = Clamp((inp.HisAta - 125f) / 55f, 0f, 1f);
                float dragFrac = Clamp((-25f - inp.Closure) / 220f, 0f, 1f);
                kRange *= 1f - 0.45f * coldFrac * dragFrac * Clamp(frac, 0.35f, 1f);
            }

            // Off-boresight penalty (especially close to minRange where missile fins cannot pull).
            float ataFactor = inp.Ata > 18f ? Clamp(1f - (inp.Ata - 18f) * 0.011f, 0.55f, 1f) : 1f;
            if (inp.Range < Math.Max(w.MinRange * 1.55f, 1200f) && inp.Ata > 22f)
            {
                ataFactor *= Clamp(1f - (inp.Ata - 22f) * 0.025f, 0.35f, 1f);
            }

            // Just outside the minimum range the missile has no room left to turn onto the target (tracker #71).
            float minRangeFactor = Clamp((inp.Range - w.MinRange) / MinRangeRoom, 0.1f, 1f);

            // Live IR signature + rear/front aspect exposure.
            float irBase = inp.TargetIrIntensity > 0f
                ? inp.TargetIrIntensity
                : (inp.TargetAfterburner ? 2.6f : 1.3f);
            float aspectMult = inp.HisAta > 120f ? 1.25f : inp.HisAta < 60f ? 0.72f : 1.0f;
            float irEff = irBase * aspectMult * (inp.TargetAfterburner ? 1.25f : 1.0f);
            float heatStrength = Clamp((irEff - 0.35f) / 2.65f, 0.08f, 1.0f);

            float flareBreak = FlareBreakChance(irBase, inp.TargetIrIdle, inp.HisAta, inp.EstFlares, eta, inp.Range / w.MaxRange);

            // Active flares right now: severe penalty unless dead-six close afterburner punch-through.
            float activeFlareFactor = 1f;
            if (inp.TargetFlaring)
            {
                bool punchThrough = inp.TargetAfterburner && inp.HisAta > 135f && eta < 2.5f;
                activeFlareFactor = punchThrough ? 0.80f : (0.28f + 0.25f * heatStrength);
            }

            // Agile target at medium/long IR ETA can break-turn across seeker FOV.
            float manFactor = 1f;
            if (!inp.NonFighter && eta > 3.5f)
            {
                float corner = inp.TargetCornerSpeed > 30f ? inp.TargetCornerSpeed : 180f;
                float spdRatio = Clamp(inp.TargetSpeed / corner, 0.30f, 1.20f);
                manFactor = 1f - 0.18f * Clamp((eta - 3.5f) / 6.5f, 0f, 1f) * Clamp(spdRatio, 0.3f, 1f);
            }

            float heatFactor = 0.70f + 0.30f * heatStrength; // without flares the seeker holds a cold engine as well as a hot one
            return kRange * minRangeFactor * ataFactor * heatFactor * (1f - flareBreak) * activeFlareFactor * manFactor;
        }

        /// <summary>
        /// Flares a target drops per second once it reacts. This, the delay, the longest break chance and <see cref="MinRangeRoom"/> are fitted
        /// together to 446 recorded shots with a known flare stock and checked on 152 others (third pass of tracker #71).
        /// </summary>
        private const float FlaresPerSecond = 5f;

        /// <summary>Seconds from the launch to the first flare: a close shot arrives before enough of them are out.</summary>
        private const float FlareDelay = 0.45f;

        /// <summary>Chance that enough flares break the lock.</summary>
        private const float FlareBreakMax = 0.90f;

        /// <summary>Distance beyond the minimum range at which an IR missile has full room to turn, m.</summary>
        private const float MinRangeRoom = 400f;

        /// <summary>Flares that break the lock per unit of engine heat (flare rejection of about 2).</summary>
        private const float FlaresPerHeat = 2f;

        /// <summary>Share of the heat above idle that is left while the target defends: it cuts its throttle.</summary>
        private const float DefendingHeatShare = 0.25f;

        /// <summary>Idle heat as a share of the live heat when the idle heat is unknown.</summary>
        private const float UnknownIdleShare = 0.4f;

        /// <summary>
        /// Chance that flares break the lock, by the rule of the game's <c>IRSeeker</c> (tracker #71): every flare adds up and nothing decays, the
        /// lock goes above heat × (1 + aspect), aspect = 2 from behind, 0.5 head-on, 0 on the beam. A flare seen from the side counts up to twice.
        /// The heat is that of a target that has cut its throttle, not the one at launch. What kind of aircraft it is does not matter.
        /// <paramref name="rangeFrac"/> = launch range / the missile's maximum range; the lock is taken halfway in (<see cref="SeekerRangeFactor"/>).
        /// </summary>
        private static float FlareBreakChance(float irIntensity, float irIdle, float hisAta, int estFlares, float eta, float rangeFrac)
        {
            int stock = estFlares < 0 ? 16 : estFlares; // no estimate: an average load
            if (stock == 0)
            {
                return 0f;
            }
            float cos = (float)Math.Cos(hisAta * Math.PI / 180.0);
            float aspect = cos > 0f ? 0.5f * cos : -2f * cos;
            float idle = Math.Min(irIntensity, irIdle > 0f ? irIdle : UnknownIdleShare * irIntensity);
            float heat = idle + DefendingHeatShare * (irIntensity - idle);
            float sideOn = 2f - Math.Abs(cos);
            float needed = Math.Max(1f, FlaresPerHeat * heat * (1f + aspect) / (sideOn * SeekerRangeFactor(0.5f * rangeFrac)));
            float dropped = Math.Min(stock, FlaresPerSecond * Math.Max(0f, eta - FlareDelay));
            return FlareBreakMax * Clamp(dropped / needed, 0f, 1f);
        }

        /// <summary>
        /// The game's <c>IRSeeker.rangeFactor</c> of IRM-S2 and MMR-S3 over distance / maximum range: the lock breaks above heat / factor, so close to
        /// the target it takes 1.5 times the flares, at 37 % of the maximum range two thirds of them.
        /// </summary>
        private static float SeekerRangeFactor(float x)
        {
            if (x < 0.3f)
            {
                return Lerp(0.67f, 1f, x / 0.3f);
            }
            if (x < 0.375f)
            {
                return Lerp(1f, 1.5f, (x - 0.3f) / 0.075f);
            }
            return x < 0.45f ? Lerp(1.5f, 1f, (x - 0.375f) / 0.075f) : Lerp(1f, 0.33f, (x - 0.45f) / 0.55f);
        }

        private static float EvaluateGeneric(in AaWeaponSpec w, float rlaunch, in ShotPkInput inp, out float eta)
        {
            float mslTop = w.MaxSpeed > 50f ? w.MaxSpeed : 900f;
            eta = inp.Range / Math.Max(150f, 0.7f * mslTop + 0.5f * inp.Closure);
            float frac = rlaunch > 1f ? Clamp(inp.Range / rlaunch, 0f, 1.2f) : 1f;
            return Lerp(0.85f, 0.35f, frac);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
    }
}
