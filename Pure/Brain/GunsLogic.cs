using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V20: a hard pull that stays in one plane. The direction "out of his line of sight" was computed anew every frame, so it turned round
    /// as he passed, and with him abeam it could lie along the flight path: 0.4 G for a second in front of his gun (132651 t 75).
    /// </summary>
    public struct PullPlane
    {
        private Vec3 _axis;

        /// <summary>Starts a pull towards <paramref name="dir"/>, or straight up when that is mostly along the flight path.</summary>
        public void Begin(Vec3 vel, Vec3 dir, Vec3 up)
        {
            Vec3 v = vel.Normalized;
            Vec3 across = dir.Normalized - v * Vec3.Dot(dir.Normalized, v);
            if (across.Length < 0.5f)
            {
                across = up - v * Vec3.Dot(up, v);
            }
            if (across.Length < 0.05f)
            {
                across = Vec3.Cross(v, new Vec3(1f, 0f, 0f)); // straight up or down with nothing to choose from
            }
            _axis = Vec3.Cross(v, across).Normalized;
        }

        /// <summary>The direction to pull to now: 90° ahead of the velocity, the same way round.</summary>
        public Vec3 Dir(Vec3 vel) => Vec3.Cross(_axis, vel.Normalized).Normalized;
    }

    /// <summary>Guns attack and guns defence rules (ROADMAP 3b.5; FreeFalcon §5.5–5.6, BMS §5.3).</summary>
    public static class GunsLogic
    {

        /// <summary>Guns window as a fraction of the gun's effective range (FreeFalcon 3500 ft for a ~1 nm gun).</summary>
        public const float EntryFraction = 0.6f;

        /// <summary>Entry: inside the window and the target within 35° of the nose (15° with an unfinished air-to-ground task).</summary>
        public static bool Entry(float range, float gunRange, float ata, bool agTaskPending, float fraction = EntryFraction)
        {
            float limit = agTaskPending ? 15f : 35f;
            return gunRange > 0f && range <= fraction * gunRange && ata < limit;
        }

        /// <summary>Exit: beyond the gun range, or off the nose by more than 1.5 × the entry angle.</summary>
        public static bool Exit(float range, float gunRange, float ata, bool agTaskPending)
        {
            float limit = agTaskPending ? 15f : 35f;
            return range > gunRange || ata >= 1.5f * limit;
        }

        /// <summary>Snapshot when ahead of his 3/9 line, tracking with closure control behind it.</summary>
        public static bool Snapshot(bool behindHis39) => !behindHis39;

        /// <summary>"Wait for the shot": relax the stick once the aim error is within this many degrees and let the target fly in.</summary>
        public const float WaitForShotDeg = 2f;

        /// <summary>Firing tolerance (vanilla <c>UseFixedGuns</c> scaled for moving WVR targets): the angular size of the target, up to 3.5°. V12: floor
        /// 0.7° tracking, 1.1° snapshot (were 1.1° / 1.6°, wider than a fighter from 300 m on: 108 rounds with no kill in 130111).</summary>
        public static float FireTolerance(float targetRadius, float range, bool snapshot = false)
        {
            float floor = snapshot ? 1.1f : 0.7f;
            return Math.Max(floor, Math.Min(3.5f, 65f * Math.Max(1f, targetRadius) / Math.Max(1f, range)));
        }

        /// <summary>V11: an attack this far off aim for this long does not come on by pulling harder: leave it and set it up again.</summary>
        public const float HopelessDeg = 15f;
        public const float HopelessSeconds = 3f;

        /// <summary>V11: how long the bot then flies the turn (lag, climb) before the next attack on the same target, s.</summary>
        public const float RepositionSeconds = 4f;

        /// <summary>
        /// V11: the attack is not coming on aim. <paramref name="since"/> = when the error grew over the limit (NaN = it is not). V55:
        /// <paramref name="braking"/> = he sheds speed: his turn tightens now and ends slow, the pull goes on (195559 t 98.7: given up at 16°).
        /// </summary>
        public static bool Hopeless(ref float since, float aimOffDeg, float now, bool braking = false)
        {
            if (aimOffDeg <= HopelessDeg || braking)
            {
                since = float.NaN;
                return false;
            }
            if (float.IsNaN(since))
            {
                since = now;
            }
            return now - since > HopelessSeconds;
        }

        /// <summary>V12: inside this range a burst goes on while the pipper stays near him, up to <see cref="LongBurstSeconds"/>.</summary>
        public const float LongBurstRange = 500f;
        public const float LongBurstSeconds = 1.2f;

        /// <summary>V12: hold the trigger past the normal burst. <paramref name="firingFor"/> = seconds since the burst began.</summary>
        public static bool KeepFiring(float aimOffDeg, float toleranceDeg, float range, float firingFor, float closure = 0f) =>
            (range < LongBurstRange || closure > PassClosure) && firingFor < LongBurstSeconds && aimOffDeg < 1.5f * toleranceDeg;

        /// <summary>V12: too fast and too close behind him with no shot: go up and stay behind, do not fly past his nose.</summary>
        public static bool Overshooting(float range, float closure, float aimOffDeg, float toleranceDeg) =>
            range < 250f && closure > 60f && aimOffDeg > toleranceDeg;

        public static float AimSigma(float skill, float scale) => PilotSkill.AimSigmaDeg.At(skill) * scale;

        /// <summary>Look-ahead on a closing aim error, s (vanilla <c>UseFixedGuns</c>: 0.25 × the angle rate, clamped to −20 °/s).</summary>
        public const float FireLeadSeconds = 0.25f;

        /// <summary>
        /// The pipper is on him, or closing on him fast enough to be inside the tolerance within <see cref="FireLeadSeconds"/> (vanilla
        /// <c>UseFixedGuns</c>: <c>angle + min(rate · 0.25, 0) &lt; tolerance</c>). An opening error gives no credit. 0.15.4: without the
        /// look-ahead the aim error against a jinking target swept through the 0.5–0.9° tolerance between samples (median best error
        /// ~2.5°) and the ace fired no burst in a 2-minute tracking fight in NUC_Guns1v1.
        /// </summary>
        public static bool InFireWindow(float aimOffDeg, float aimRateDegPerSec, float toleranceDeg)
        {
            float closing = Math.Max(-20f, Math.Min(0f, aimRateDegPerSec));
            return aimOffDeg + closing * FireLeadSeconds < toleranceDeg;
        }

        /// <summary>
        /// Guns defence trigger (FreeFalcon <c>gunsjink</c>): he is within the range he would fire from, we are within ±15° of his nose, and his time to
        /// put the nose on us is not longer than ours on him. Not when our own gun is on him too (<paramref name="ourAta"/> inside the
        /// guns entry cone): a head-on pass is a shot for both, and two bots that jink at each other never fight (0.12.0, NUC_Guns1v1).
        /// </summary>
        public static bool JinkTrigger(float range, float hisGunRange, float hisAtaToUs, float hisTimeToPoint, float ourTimeToPoint,
            float ourAta, bool weHaveGun, bool heIsBehindUs = false)
        {
            // Within the range he would fire from, not the gun's 1800 m maximum: beyond it the BFM turn is the answer, and a defender who
            // jinks against a bandit 1–1.8 km back only bleeds energy. 0.15.7: from behind he takes a tracking shot (0.45 of the range at
            // most, 810 m for the 20 mm), not a snapshot (0.6, 1080 m): the author's 0.15.5 run jinked every 4 s from 1.1 km for 2 min.
            float reach = FireRange(hisGunRange > 0f ? hisGunRange : 1400f, !heIsBehindUs);
            if (weHaveGun && ourAta < HeadOnShotDeg)
            {
                return false;
            }
            return range <= reach && hisAtaToUs <= 15f && hisTimeToPoint <= ourTimeToPoint;
        }

        /// <summary>V10: his nose this close to us in a fast pass = his gun bears.</summary>
        public const float HotNoseDeg = 20f;

        /// <summary>V10: closing slower than this is a turning fight, not a head-on pass, m/s.</summary>
        public const float PassClosure = 250f;

        /// <summary>V10: with the aim still this far off at his fire range there will be no shot before the pass, deg.</summary>
        public const float NoShotDeg = 8f;

        /// <summary>
        /// V10: leave his gun line in a head-on pass. <see cref="JinkTrigger"/> stays out of it while our nose is on him, so the bot flew
        /// straight into the player's burst (2026-12-25 130051: hit at about 600 m, no round fired). Now it takes its own shot first and
        /// breaks <c>PilotSkill.HeadOnBreakSeconds</c> before the pass, or already at his fire range when it has no shot.
        /// </summary>
        public static bool BreakHeadOn(float range, float closure, float hisAta, float hisGunRange, float ownAimOff, bool ownGunReady, float skill)
        {
            float seconds = PilotSkill.HeadOnBreakSeconds.At(skill);
            if (hisGunRange <= 0f || seconds <= 0f || closure < PassClosure || hisAta > HotNoseDeg || range > FireRange(hisGunRange, true))
            {
                return false;
            }
            return range <= closure * seconds || !ownGunReady || ownAimOff > NoShotDeg;
        }

        /// <summary>Our nose within this of him: shoot back instead of jinking (the guns entry cone).</summary>
        public const float HeadOnShotDeg = 35f;

        /// <summary>
        /// Reaction before a jink (pilot-behaviour W7 "a weak pilot reacts late; a strong one jinks just in time"): <c>PilotSkill.JinkReactionSeconds</c>.
        /// Applies to the first jink and again after each one. 0.12.0: with no skill term a weak pilot chained jinks for 3 min under a
        /// strong one, and the strong one emptied its gun.
        /// </summary>
        public static float JinkReactionSeconds(float skill) => PilotSkill.JinkReactionSeconds.At(skill);

        /// <summary>Jink timing: pull max G out of the attacker's gun plane and re-evaluate. V5: shortest and longest pull. A fixed 3 s let an attacker time the next jink and wait for it.</summary>
        public const float JinkPullMinSeconds = 1.6f;
        public const float JinkPullMaxSeconds = 3.2f;

        /// <summary>V5: random spread of the jink bank, ± degrees.</summary>
        public const float JinkBankJitterDeg = 30f;

        /// <summary>V5: chance to jink to the side the geometry does not suggest.</summary>
        public const float JinkFlipChance = 0.2f;

        /// <summary>Length of one jink; <paramref name="roll"/> in [0, 1).</summary>
        public static float JinkSeconds(double roll) => JinkPullMinSeconds + (JinkPullMaxSeconds - JinkPullMinSeconds) * (float)roll;

        /// <summary>
        /// The jink actually flown: <see cref="OutOfPlaneJinkRoll"/> with a random bank and sometimes the other side. Both rolls are in [0, 1).
        /// </summary>
        public static float RandomJinkRoll(bool frontHemisphere, float attackerDrollDeg, float speed, float corner, double bankRoll, double flipRoll)
        {
            float jitter = (float)(bankRoll * 2.0 - 1.0) * JinkBankJitterDeg;
            float roll = OutOfPlaneJinkRoll(frontHemisphere, attackerDrollDeg, speed, corner, jitter);
            return flipRoll < JinkFlipChance ? -roll : roll;
        }

        /// <summary>
        /// FreeFalcon <c>GunsJink</c> (<c>gunsjink.cpp:215-281</c>): rolls out of the attacker's gun plane instead of picking a random side.
        /// Front hemisphere puts the wing plane onto the attacker (±90°); rear hemisphere rolls ±95° (level/slightly nose-low to avoid
        /// upward altitude drift) away from his body-frame roll side, with +20° downward bias when below 0.8 × corner speed.
        /// </summary>
        public static float OutOfPlaneJinkRoll(bool frontHemisphere, float attackerDrollDeg, float speed, float corner, float jitterDeg)
        {
            if (frontHemisphere)
            {
                return attackerDrollDeg >= 0f ? -(90f + jitterDeg) : 90f + jitterDeg;
            }
            float side = attackerDrollDeg >= 0f ? -1f : 1f;
            float bank = 95f + jitterDeg;
            if (corner > 1f && speed <= 0.8f * corner)
            {
                bank += 20f;
            }
            if (bank < 75f)
            {
                bank = 75f;
            }
            else if (bank > 135f)
            {
                bank = 135f;
            }
            return side * bank;
        }

        /// <summary>
        /// The range the brain opens fire from: a snapshot (ahead of his 3/9, high closure) from 0.6 of the gun's range, a tracking shot
        /// from 0.45 (vanilla <c>maxRange</c> is 1800 m for the 20 mm: in 0.12.0 a bot on the six emptied 750 rounds from 800–1200 m at a
        /// jinking target and missed). BMS / FreeFalcon fire inside ~2000–3000 ft.
        /// </summary>
        public static float FireRange(float gunRange, bool snapshot) => gunRange * (snapshot ? 0.6f : 0.45f);

        /// <summary>
        /// 0.15.7 fire discipline: the tracking range shrinks with skill (<c>PilotSkill.TrackingFireFraction</c>: 0.42 / 0.42 / 0.45 / 0.48 of the gun's
        /// range at skill 0 / 1 / 2 / 4; the curve now grows with skill); a snapshot stays at 0.6. The author's 0.15.5 run: a veteran bot fired 750 rounds from 595–804 m at a jinking
        /// target, emptied the gun and missed.
        /// </summary>
        public static float FireRange(float gunRange, bool snapshot, float skill) =>
            snapshot ? FireRange(gunRange, true) : gunRange * PilotSkill.TrackingFireFraction.At(skill);

        /// <summary>
        /// V27: in a head-on pass he flies into the bullets, so the same time of flight starts further out (1.2 km → 1.8 km at 540 m/s of
        /// closure). From 1.2 km there was time for one 0.4 s burst before the break; the player fired until 0.4 km.
        /// </summary>
        public static float ClosingFireRange(float fireRange, float gunRange, float closure, float muzzle) =>
            closure < PassClosure || muzzle <= 1f ? fireRange : Math.Max(fireRange, Math.Min(gunRange, fireRange * (1f + closure / muzzle)));

        /// <summary>V26: below this share of corner speed a jink also goes down, if there is this much height, m.</summary>
        public const float SlowJinkShare = 0.75f;
        public const float SlowJinkHeight = 800f;

        /// <summary>V26: at 0.6 of corner speed a level jink has 2 G and costs the rest of the speed (140524 t 56–60); downhill it gains some.</summary>
        public static Vec3 SlowJinkDir(Vec3 dir, float speed, float corner, float radarAlt) =>
            corner > 1f && speed < SlowJinkShare * corner && radarAlt > SlowJinkHeight
                ? new Vec3(dir.X, Math.Min(0f, dir.Y) - 1f, dir.Z).Normalized : dir;

        /// <summary>Below this share of the gun's load the bot keeps a reserve: it fires only inside <see cref="ReserveRange"/>.</summary>
        public const float ReserveShare = 0.2f;
        public const float ReserveRange = 400f;

        /// <summary>
        /// The reserve rule: true = hold fire (little ammo left, the shot is not close, and another enemy is near to keep the rounds for).
        /// 0.15.7: with no other enemy the reserve has nothing to wait for; a 1v1 ace held 44 bursts at 450–600 m on a dead-six target for
        /// 360 s and never closed inside 400 m (guns1v1 20261121_133911).
        /// </summary>
        public static bool ReserveHold(int ammo, int loaded, float range, bool otherEnemyNear) =>
            otherEnemyNear && loaded > 0 && ammo < ReserveShare * loaded && range > ReserveRange;

        /// <summary>
        /// The target is jinking: its acceleration is over 2 g now and half a second ago, and its direction turned more than 60° in between
        /// (a guns-defence jink re-rolls its plane every 2.6 s). Every pilot, whatever the skill, holds fire on a
        /// tracking shot beyond 450 m until the target is predictable again (snapshots and close shots are never held).
        /// </summary>
        public static bool Jinking(Vec3 accNow, Vec3 accBefore)
        {
            float g2 = 2f * Geometry.G;
            if (accNow.Length < g2 || accBefore.Length < g2)
            {
                return false;
            }
            return Vec3.Angle(accNow, accBefore) > 60f;
        }

        /// <summary>
        /// The aircraft was armed with a standard gun only: no other weapon station, not even an empty one, so spent missiles do not count.
        /// </summary>
        public static bool IsGunFighter(bool hasStandardGun, bool hasOtherStation) => hasStandardGun && !hasOtherStation;

        /// <summary>
        /// Armed for an air fight. With <paramref name="gunOnlyRtb"/> a gun counts only for a gun fighter (<see cref="IsGunFighter"/>);
        /// an aircraft that has spent its missiles goes home.
        /// </summary>
        public static bool ArmedForAir(bool gunOnlyRtb, bool hasMissile, bool hasGunAmmo, bool gunFighter)
        {
            return hasMissile || (hasGunAmmo && (!gunOnlyRtb || gunFighter));
        }

        /// <summary>
        /// Last-resort opportunistic gun shot while RTB / separating (gun-only Winchester): true only when a hostile
        /// aircraft crosses directly in front of our gun bore inside snapshot range — never turns toward the target.
        /// </summary>
        public static bool CanOpportunisticGunShot(float range, float gunRange, float leadOffDeg, float targetRadius)
        {
            if (gunRange <= 0f || range <= 0f)
            {
                return false;
            }
            float maxRange = FireRange(gunRange, snapshot: true);
            if (range > maxRange)
            {
                return false;
            }
            float tol = Math.Max(1.6f, FireTolerance(targetRadius, range, snapshot: true)) * 1.25f; // a passing shot nobody aims
            return leadOffDeg <= tol;
        }
    }
}
