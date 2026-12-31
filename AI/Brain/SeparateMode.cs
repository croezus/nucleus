using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Lightweight separation and fuel model (0.17.0, restored from shelved OffenceModes without RiskMap/SamCover):
    /// disengages on Winchester (no A-A weapons left), Bingo fuel (estimated burn to nearest own airbase + reserve),
    /// a low flare stock (<see cref="LowFlares"/>), a lost / outnumbered fight when separation is kinematically feasible, or a fight that is not worth its risk (<see cref="FightWorthGate"/>).
    /// </summary>
    internal static class SeparateMode
    {
        private const float MaxSeconds = 60f;
        private const float ReEntryBlockSeconds = 20f;
        internal const float WinchesterRange = 15000f;
        private const float AwacsThreatRange = 28000f;
        private const float AwacsOutRange = 34000f;

        private const string Lost = "lost";
        private const string Winchester = "winchester";
        private const string Bingo = "bingo";
        private const string Damaged = "damaged";
        private const string NotWorth = "not_worth";
        private const string FlaresLow = "flares";
        private const string SamCoverReason = "sam_cover";
        private const string AwacsEvade = "awacs_evade";

        public static int Candidate(BrainContext c)
        {
            PilotBrain b = c.B;
            SeparateState s = b.Separate;
            if (!BrainConfig.OnFeature(BrainConfig.Separate) || StratobombMode.IsInDive(b) || StratobombMode.IsPullingOut(c))
            {
                return 0;
            }
            if (s.Active)
            {
                if ((s.Reason == NotWorth || s.Reason == Winchester) && FightWorthGate.IsCornered(c))
                {
                    Stop(c, block: false); // he caught up: fight with what is left
                    return 0;
                }
                if (s.Reason == FlaresLow && !b.FlaresRtb)
                {
                    Stop(c, block: false); // cornered, or rearmed
                    return 0;
                }
                if (Done(c))
                {
                    Stop(c);
                    return 0;
                }
                b.Reasons[(int)BrainMode.Separate] = s.Reason;
                return BrainModes.Bit(BrainMode.Separate);
            }
            TrackDefensive(c);
            string reason = Why(c);
            if (reason == null)
            {
                return 0;
            }
            int top = Perception.TopThreat(b);
            if (top < 0)
            {
                return 0;
            }
            bool unarmed = Unarmed(c);
            if (reason != SamCoverReason && reason != AwacsEvade && reason != Damaged && reason != NotWorth && reason != FlaresLow && !CanSeparateFromTop(c) && !(reason == Winchester && unarmed))
            {
                return 0;
            }
            if (reason == SamCoverReason && b.Target != null)
            {
                // V35: away from the bandit of this fight, not from the top threat, who may be 30 km off.
                int fought = b.FindContact(b.Target.persistentID.Id);
                top = fought >= 0 ? fought : top;
            }
            s.Active = true;
            s.Reason = reason;
            s.From = b.Contacts[top].Id;
            s.StartedAt = c.Now;
            s.Until = c.Now + (reason == Winchester && CarriesSurfaceStores(c) ? Separation.LoadedWinchesterSeconds
                : reason == Bingo || reason == Winchester || reason == Damaged || reason == FlaresLow ? MaxSeconds : 25f);
            s.OutRange = reason == AwacsEvade
                ? AwacsOutRange
                : Mathf.Clamp(1.1f * b.Contacts[top].HisBest, 15000f, 35000f);
            Trace(c, "start", b.Contacts[top].Range);
            b.Reasons[(int)BrainMode.Separate] = reason;
            return BrainModes.Bit(BrainMode.Separate);
        }

        public static Maneuver Fly(BrainContext c)
        {
            PilotBrain b = c.B;
            SeparateState s = b.Separate;
            int ti = b.FindContact(s.From);
            if (ti < 0)
            {
                ti = Perception.TopThreat(b);
            }
            // 0.22.5: an AWACS keeps its altitude (radar horizon) instead of the low defensive beam, and stays on its leash.
            // 0.22.9+: keyed on the airframe, not the reason: a damaged / bingo AWACS separation used the 350 m terrain-following
            // fighter profile and dived from 7.5 km into the SAM belt (Escalation run, EW-25 #3270, #1992).
            bool isAwacs = IsAwacs(c);
            if (ti >= 0 && !isAwacs)
            {
                ContactView v = b.Contacts[ti];
                Vec3 pos = BrainContext.V(v.PosAt(c.Now));
                float hisAta = Geometry.HisNoseOnUs(pos, BrainContext.V(v.Fwd), c.Self);
                if (Separation.NeedsDefensiveBreak(v.Range, hisAta, c.Speed, v.HisSpeed))
                {
                    // 0.17.2: bandit is hot on our six and we cannot outrun it -> defensive beam/weave low over terrain instead of flying straight.
                    Vec3 toBandit = (pos - c.Self).Flat.Normalized;
                    float side = ((int)(c.Now / 4.5f) & 1) == 0 ? 1f : -1f;
                    Vec3 beam = Vec3.RotateY(toBandit, side * 85f);
                    float lowAlt = Mathf.Max(c.MinAlt + 120f, 220f);
                    Maneuver ev = Maneuver.To(c.Along(beam, 3000f, c.HeightForRadarAlt(lowAlt)), 0f, 1.6f, lowAlt, true);
                    ev.Throttle = 1f;
                    Executor.Jam(c, false);
                    TryOpportunisticGunShot(c, ref ev);
                    return ev;
                }
            }
            Vec3 away = EscapeDirection(c, s);
            // The SAM-cover escape has scanned the map itself, the AWACS one is bound to its station.
            if (s.Reason != SamCoverReason && s.Reason != AwacsEvade
                && DefenceMap.TryAngle(c, DefenceTurn.Escape, s.From, away, 0f, float.PositiveInfinity, c.RadarAlt, out float mapAngle))
            {
                away = ApplyMapBorderBias(c, Vec3.RotateY(away, mapAngle));
            }
            float awacsMin = DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f;
            float awacsMax = DirectorConfig.AwacsMaxAltitude != null ? DirectorConfig.AwacsMaxAltitude.Value : 8000f;
            float low = isAwacs ? 0f : Risk.RiskRoutes.LowHold(c.Bot, c.Aircraft);
            float holdAgl = isAwacs ? Mathf.Max(c.MinAlt + 500f, 2500f) : low > 0f ? low : Mathf.Max(c.MinAlt + 180f, 350f);
            float floor = c.HeightForRadarAlt(holdAgl);
            float targetY = isAwacs
                ? Mathf.Max(floor, Mathf.Clamp(Mathf.Max(c.Self.Y, awacsMin), awacsMin, Mathf.Max(awacsMin, awacsMax)))
                : Mathf.Max(floor, c.Self.Y);
            Maneuver m = Maneuver.To(c.Along(away, 5000f, targetY), 0f, 0.9f, holdAgl, !isAwacs);
            m.Throttle = 1f;
            Executor.Jam(c, false);
            TryOpportunisticGunShot(c, ref m);
            return m;
        }

        /// <summary>
        /// Last-resort opportunistic gun burst while separating / RTB: if a hostile aircraft happens to cross
        /// directly in front of our gun bore inside snapshot range, squeeze the trigger without deviating from escape.
        /// </summary>
        private static void TryOpportunisticGunShot(BrainContext c, ref Maneuver m)
        {
            if (!c.Own.HasGunAmmo || !BrainConfig.OnFeature(BrainConfig.Guns) || c.Own.GunRange <= 0f)
            {
                return;
            }
            PilotBrain b = c.B;
            if (b.ContactCount <= 0)
            {
                return;
            }
            float maxRange = GunsLogic.FireRange(c.Own.GunRange, snapshot: true);
            float muzzle = Mathf.Max(300f, c.Own.GunMuzzle);
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView v = b.Contacts[i];
                if (v.Unit == null || v.Unit.disabled || !(v.Unit is Aircraft) || v.Range > maxRange || BdaGuard.OutFor(v.Unit))
                {
                    continue;
                }
                Vec3 tPos = BrainContext.V(v.PosAt(c.Now));
                Vec3 tVel = BrainContext.V(v.Vel);
                // Quick reject before ballistic solve.
                if (Geometry.OffNose(c.Self, c.Fwd, tPos) > 25f)
                {
                    continue;
                }
                Vec3 leadDir = GunBallistics.SolveRefined(c.Self, c.Vel, tPos, tVel, Vec3.Zero, muzzle, c.Own.GunDrag,
                    c.Own.GunGravMult, 1, out _, out _);
                float offDeg = Vec3.Angle(c.Fwd, leadDir);
                if (GunsLogic.CanOpportunisticGunShot(v.Range, c.Own.GunRange, offDeg, v.Unit.maxRadius))
                {
                    Executor.SelectGun(c);
                    m.FireGun = true;
                    return;
                }
            }
        }

        /// <summary>Updates Joker / Bingo fuel state against the nearest own airbase (called from the 1 s tick).</summary>
        /// <summary>Fuel fraction to fly <paramref name="distance"/> at cruise, reserve included.</summary>
        public static float FuelFor(BotState bot, float distance, float corner)
        {
            Aircraft aircraft = bot.Aircraft;
            float cruise = Mathf.Max(120f, corner * 1.1f);
            // 0.22.6: compute RTB burn from MIL engine data (RTB flies at MIL) so short afterburner spikes do not trigger false Bingo RTB.
            EngineData eng = EngineBook.Get(aircraft);
            float burn = bot.Brain.Fuel.BurnPerSecond;
            if (eng.Known && eng.FuelCapacity > 1f && eng.MilBurn > 0f)
            {
                float milKgPerSec = eng.EfficientAfterburner && eng.MaxBurn > 0f ? eng.MaxBurn : eng.MilBurn;
                burn = (milKgPerSec / eng.FuelCapacity) * 1.15f;
            }
            return Separation.FuelNeeded(distance, cruise, burn, BrainConfig.FuelBingoReserve.Value);
        }

        public static void TickFuel(BrainContext c)
        {
            if (!BrainConfig.OnFeature(BrainConfig.Separate) || !BrainConfig.SeparateBingo.Value)
            {
                c.B.Fuel.Rtb = c.B.Fuel.ForcedRtb;
                return;
            }
            FuelState f = c.B.Fuel;
            float fuel = c.Aircraft.GetFuelLevel();
            if (!float.IsNaN(f.LastSampleAt) && c.Now - f.LastSampleAt >= 4f)
            {
                float dt = c.Now - f.LastSampleAt;
                float burned = f.LastFuel - fuel;
                if (burned > 0f && dt > 0.5f)
                {
                    float rate = burned / dt;
                    f.BurnPerSecond = f.BurnPerSecond <= 0f ? rate : f.BurnPerSecond * 0.7f + rate * 0.3f;
                }
                f.LastFuel = fuel;
                f.LastSampleAt = c.Now;
            }
            else if (float.IsNaN(f.LastSampleAt))
            {
                f.LastFuel = fuel;
                f.LastSampleAt = c.Now;
            }

            Airbase home = NearestOwnAirbase(c);
            f.BaseDist = home != null ? Vector3.Distance(c.Aircraft.transform.position, home.center.position) : 20000f;
            float reserve = BrainConfig.FuelBingoReserve.Value;
            f.Bingo = Mathf.Clamp(FuelFor(c.Bot, f.BaseDist, c.Corner), reserve, 0.65f);
            f.Joker = Mathf.Clamp(f.Bingo + BrainConfig.FuelJokerMargin.Value, f.Bingo + 0.05f, 0.80f);
            int next = Separation.FuelState(fuel, f.Bingo, f.Joker, f.State);
            if (next != f.State)
            {
                f.State = next;
                f.Rtb = f.ForcedRtb || next >= 2;
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainFuel);
                e.A = next == 2 ? "bingo" : next == 1 ? "joker" : "normal";
                e.B = home != null ? home.SavedAirbase.UniqueName : "none";
                e.F0 = fuel;
                e.F1 = f.Bingo;
                e.F2 = f.Joker;
                e.F3 = f.BaseDist;
                e.F4 = f.BurnPerSecond;
                TraceLog.Emit(ref e, c.Bot);
            }
            else
            {
                f.Rtb = f.ForcedRtb || f.State >= 2;
            }
        }

        private static string Why(BrainContext c)
        {
            PilotBrain b = c.B;
            if (RaidControl.Pressing(c.Bot) || (RaidControl.OnAirRaid(c.Bot) && !b.ShouldRtb && RaidControl.IsRaidTarget(c.Bot, b.Target)))
            {
                return null; // BZ2: the final attack, damage and fuel end it before this
            }
            bool awacs = IsAwacs(c);
            if (awacs)
            {
                int top = Perception.TopThreat(b);
                if (top >= 0 && b.Contacts[top].Fighter && b.Contacts[top].Range <= AwacsThreatRange)
                {
                    bool offLeash = AnchorDistance(c, out _) > DirectorConfig.AwacsLeash.Value;
                    bool inCooldown = b.Wvr.ReEntryBlocked && c.Now < b.Wvr.ReEntryAt;
                    if (!offLeash || (b.Contacts[top].Range <= AwacsLeashExitRange && (!inCooldown || b.Contacts[top].Range <= 10000f)))
                    {
                        return AwacsEvade; // 0.22.5: off the leash, only a bandit inside 12 km starts another evade (10 km during cooldown)
                    }
                }
            }
            bool engaged = b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Bvr || b.Mode == BrainMode.Merge
                || b.Mode == BrainMode.Guns || b.Mode == BrainMode.MissileEngage;
            // 0.22.9+: an AWACS carries no A-A by design: "winchester" and "lost fight" do not apply to it.
            if (BrainConfig.SeparateWinchester.Value && (!c.Own.Armed || b.WinchesterRtb) && !awacs)
            {
                int top = Perception.TopThreat(b);
                if (top >= 0 && b.Contacts[top].Range <= WinchesterRange)
                {
                    // 0.22.6: a striker still carrying A-G / ARM ordnance must not abort its run for CAP 15 km away;
                    // only separate if a hostile fighter is actually pressing close.
                    if (!CarriesSurfaceStores(c))
                    {
                        return Winchester;
                    }
                    ContactView v = b.Contacts[top];
                    if (v.Fighter)
                    {
                        Vec3 vPos = BrainContext.V(v.PosAt(c.Now));
                        float hisAta = Geometry.HisNoseOnUs(vPos, BrainContext.V(v.Fwd), c.Self);
                        if (v.Range <= 5000f || (v.Range <= 7000f && hisAta <= 50f))
                        {
                            return Winchester;
                        }
                    }
                }
            }
            if (!awacs && b.FlaresRtb)
            {
                int top = Perception.TopThreat(b);
                if (top >= 0 && b.Contacts[top].Fighter && b.Contacts[top].Range <= WinchesterRange
                    && (engaged || b.Contacts[top].Range <= 8000f || b.Contacts[top].Hot || b.Contacts[top].Spiked || b.Contacts[top].Locked))
                {
                    return FlaresLow;
                }
            }
            if (!awacs && NotWorthFighting(c))
            {
                return NotWorth;
            }
            if (BrainConfig.SeparateDamaged != null && BrainConfig.SeparateDamaged.Value && b.Damage.Rtb)
            {
                int top = Perception.TopThreat(b);
                float dmgRange = awacs ? AwacsThreatRange : 18000f;
                if (engaged || (top >= 0 && b.Contacts[top].Range <= dmgRange))
                {
                    return Damaged;
                }
            }
            if (BrainConfig.SeparateBingo.Value && b.Fuel.Rtb && engaged)
            {
                return Bingo;
            }
            bool inCloseDogfight = (b.Mode == BrainMode.Merge || b.Mode == BrainMode.Guns || b.Mode == BrainMode.Wvr)
                && b.Geo.Valid && b.Geo.Range <= 5000f && b.Geo.HisAta <= 65f;
            // V35: air defence keeps a bot from starting a fight; a bandit within 5 km with his nose on is the nearer danger (before: 2 km).
            // IC2: not one without weapons, such as a transport.
            int fought = b.Target != null ? b.FindContact(b.Target.persistentID.Id) : -1;
            bool heldByFight = inCloseDogfight && Pure.Risk.CoverEscape.HeldByCloseFight(b.Geo.Range, b.Geo.HisAta, fought < 0 || b.Contacts[fought].Fighter);
            if (BrainConfig.SeparateSamCover.Value && engaged && !heldByFight)
            {
                CoverRisk(c, out float here, out float ahead);
                float limit = Risk.SamCover.Threshold(c.Bot);
                bool bvr = b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage;
                if (here > limit || (ahead > limit && b.Geo.Valid
                    && Pure.Risk.CoverEscape.LeavesEarly(bvr, b.Bvr.Supporting, b.Geo.Ata, b.Geo.HisAta)))
                {
                    return SamCoverReason;
                }
            }
            if (BrainConfig.SeparateLostFight.Value && engaged && !awacs && !inCloseDogfight)
            {
                float defSec = float.IsNaN(b.Separate.DefensiveSince) ? 0f : c.Now - b.Separate.DefensiveSince;
                float speedRatio = c.Corner > 1f ? c.Speed / c.Corner : 1f;
                bool outnumbered = Perception.CountWithin(b, 15000f) >= 3;
                if (Separation.ShouldSeparate(c.Skill, c.Bravery, defSec, speedRatio, outnumbered))
                {
                    return Lost;
                }
            }
            return null;
        }

        /// <summary>
        /// A fighter comes at us and the fight is refused (<see cref="FightWorthGate"/>). With surface ordnance or a jammer aboard only a
        /// close one counts, as for winchester: the run goes on.
        /// </summary>
        private static bool NotWorthFighting(BrainContext c)
        {
            PilotBrain b = c.B;
            int top = Perception.TopThreat(b);
            if (top < 0 || !c.Own.HasAaMissile || !b.Contacts[top].Fighter || b.Contacts[top].Range > WinchesterRange)
            {
                return false;
            }
            ContactView v = b.Contacts[top];
            Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
            bool otherWork = cap.AgStores > 0 || cap.ArmStores > 0 || cap.Jammer;
            bool pressing = otherWork ? v.Range <= 5000f || (v.Range <= 7000f && v.Hot) : v.Range <= 8000f || v.Hot || v.Spiked || v.Locked;
            return pressing && !FightWorthGate.Allows(c.Bot, v.Unit, v.Range, c.Now);
        }

        private static bool Done(BrainContext c)
        {
            PilotBrain b = c.B;
            SeparateState s = b.Separate;
            if (s.Reason == SamCoverReason)
            {
                CoverRisk(c, out float here, out float ahead);
                return Pure.Risk.CoverEscape.Done(c.Now - s.StartedAt, here, ahead, Risk.SamCover.Threshold(c.Bot));
            }
            if (c.Now >= s.Until)
            {
                return true;
            }
            int i = b.FindContact(s.From);
            if (i < 0)
            {
                return c.Now - s.StartedAt >= 6f;
            }
            // 0.22.5: off the leash with the bandit no longer close: stop evading, DirectorSteer flies back to the anchor.
            if (s.Reason == AwacsEvade && b.Contacts[i].Range > AwacsLeashExitRange && AnchorDistance(c, out _) > DirectorConfig.AwacsLeash.Value)
            {
                return true;
            }
            if (s.Reason == Winchester && Separation.LoadedWinchesterOver(c.Now - s.StartedAt, b.Contacts[i].Range, b.Contacts[i].Hot) && CarriesSurfaceStores(c))
            {
                return true; // PC2: back to its ground target
            }
            return b.Contacts[i].Range >= s.OutRange;
        }

        private static bool CarriesSurfaceStores(BrainContext c)
        {
            Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
            return cap.AgStores > 0 || cap.ArmStores > 0;
        }

        private static void CoverRisk(BrainContext c, out float here, out float ahead) =>
            Risk.SamCover.RiskHereAndAhead(c.Bot, Risk.RiskMap.GridOf(c.Hq), c.Aircraft.GlobalPosition(), c.Vel.X, c.Vel.Z, c.RadarAlt, out here, out ahead);

        private const float AwacsLeashExitRange = 12000f;

        /// <summary>Horizontal distance to the bot's assignment anchor (0.22.5), or 0 when it has none.</summary>
        private static float AnchorDistance(BrainContext c, out Vec3 anchor)
        {
            anchor = default;
            Pure.Director.Assignment a = c.Bot.Assignment;
            if (a == null || !a.HasAnchor)
            {
                return 0f;
            }
            // 0.22.9+: measure the leash to the hold point the bot actually flies to (safe hold), not the raw anchor.
            Pure.Risk.XZ hold = Risk.RiskRoutes.EffectiveAnchor(c.Bot, a.Anchor);
            anchor = new Vec3((float)hold.X, 0f, (float)hold.Z);
            return (anchor - c.Self).Flat.Length;
        }

        private static void Stop(BrainContext c, bool block = true)
        {
            PilotBrain b = c.B;
            SeparateState s = b.Separate;
            int i = b.FindContact(s.From);
            Trace(c, "end", i >= 0 ? b.Contacts[i].Range : 0f);
            s.Active = false;
            if (!block)
            {
                return;
            }
            // V35: a lost or worthless fight is over with that bandit; damage, fuel or air defence speak against any fight.
            WvrMode.Ban(c, s.Reason == Lost || s.Reason == NotWorth ? s.From : 0u, ReEntryBlockSeconds);
        }

        private static bool CanSeparateFromTop(BrainContext c)
        {
            PilotBrain b = c.B;
            int top = Perception.TopThreat(b);
            return top < 0 || CanSeparateFrom(c, top);
        }

        internal static bool CanSeparateFrom(BrainContext c, int contact)
        {
            ContactView v = c.B.Contacts[contact];
            Vec3 p = BrainContext.V(v.PosAt(c.Now));
            float hisAta = Geometry.HisNoseOnUs(p, BrainContext.V(v.Fwd), c.Self);
            float hisRadius = v.Unit != null ? v.Unit.GetAircraftParameters().turningRadius : c.TurnRadius;
            return Separation.CanSeparate(v.Range, hisRadius, c.Speed, v.HisSpeed, hisAta);
        }

        private static Vec3 EscapeDirection(BrainContext c, SeparateState s)
        {
            PilotBrain b = c.B;
            Airbase home = NearestOwnAirbase(c);
            int i = b.FindContact(s.From);
            if (i < 0)
            {
                i = Perception.TopThreat(b);
            }
            Vec3 awayThreat = i >= 0 ? (c.Self - BrainContext.V(b.Contacts[i].PosAt(c.Now))).Flat.Normalized : c.Vel.Flat.Normalized;
            if (s.Reason == SamCoverReason)
            {
                GlobalPosition sp = c.Aircraft.GlobalPosition();
                if (Risk.SamCover.Escape(c.Bot, Risk.RiskMap.GridOf(c.Hq), sp.x, sp.z, c.RadarAlt, awayThreat.X, awayThreat.Z, out float ex, out float ez))
                {
                    return new Vec3(ex, 0f, ez);
                }
            }
            if (s.Reason == AwacsEvade)
            {
                // Anchor retreat to the safe AWACS station anchor first so evading never pulls the AWACS 40-60 km away to another base;
                // fall back to nearest own airbase only when unassigned.
                Vec3 safeRef = default;
                bool hasRef = false;
                if (c.Bot.Assignment != null && c.Bot.Assignment.HasAnchor)
                {
                    AnchorDistance(c, out safeRef);
                    hasRef = true;
                }
                else if (home != null)
                {
                    safeRef = BrainContext.V(home.center.GlobalPosition());
                    hasRef = true;
                }
                if (hasRef)
                {
                    Vec3 toSafe = (safeRef - c.Self).Flat.Normalized;
                    if (toSafe.SqrLength > 0.25f)
                    {
                        bool offLeash = (safeRef - c.Self).Flat.Length > DirectorConfig.AwacsLeash.Value;
                        if (Vec3.Dot(toSafe, awayThreat) > -0.35f)
                        {
                            return (toSafe * (offLeash ? 1.6f : 1.2f) + awayThreat * 0.4f).Normalized;
                        }
                        // The bandit sits between us and the anchor: beam it on the side that closes the anchor instead of
                        // flying into it or away from the anchor without limit.
                        Vec3 left = Vec3.RotateY(awayThreat, 90f);
                        Vec3 right = Vec3.RotateY(awayThreat, -90f);
                        Vec3 beam = Vec3.Dot(left, toSafe) >= Vec3.Dot(right, toSafe) ? left : right;
                        return (beam + toSafe * (offLeash ? 0.7f : 0.25f)).Normalized;
                    }
                }
            }
            Vec3 dir;
            if (home != null && (s.Reason == Bingo || s.Reason == Winchester || s.Reason == Damaged || s.Reason == NotWorth || s.Reason == FlaresLow))
            {
                Vec3 toHome = (BrainContext.V(home.center.GlobalPosition()) - c.Self).Flat.Normalized;
                // Blend away-from-threat and toward-home if home is not straight through the bandit.
                dir = Vec3.Dot(toHome, awayThreat) > -0.2f
                    ? (toHome + awayThreat * 0.5f).Normalized
                    : (awayThreat.SqrLength > 0.25f ? awayThreat : c.Fwd.Flat.Normalized);
            }
            else
            {
                dir = awayThreat.SqrLength > 0.25f ? awayThreat : c.Fwd.Flat.Normalized;
            }
            return ApplyMapBorderBias(c, dir);
        }

        /// <summary>Steers evading/pumping aircraft back inside map borders when past the 4 km edge margin.</summary>
        private static Vec3 ApplyMapBorderBias(BrainContext c, Vec3 dir)
        {
            var selfXZ = new Pure.Risk.XZ(c.Self.X, c.Self.Z);
            if (!Pure.Risk.MapBounds.InwardBias(selfXZ, MapInfo.SizeX, MapInfo.SizeZ, Pure.Risk.MapBounds.DefaultMarginMeters, out double bx, out double bz))
            {
                return dir;
            }
            var inward = new Vec3((float)bx, 0f, (float)bz);
            if (Vec3.Dot(dir, inward) >= 0.15f)
            {
                return dir;
            }
            // Deflect parallel/inward along the border so evading aircraft stay inside the map without turning straight into a bandit.
            Vec3 blended = (dir + inward * 1.5f).Flat.Normalized;
            return blended.SqrLength > 0.25f ? blended : inward;
        }

        private static Airbase NearestOwnAirbase(BrainContext c)
        {
            Airbase ab = c.State != null ? c.State.NearestAirbase : null;
            return ab != null && ab.center != null ? ab : null;
        }

        private static void TrackDefensive(BrainContext c)
        {
            PilotBrain b = c.B;
            bool defensive = b.Mode == BrainMode.Wvr && b.Wvr.Branch == BfmBranch.Defensive;
            if (!defensive)
            {
                b.Separate.DefensiveSince = float.NaN;
            }
            else if (float.IsNaN(b.Separate.DefensiveSince))
            {
                b.Separate.DefensiveSince = c.Now;
            }
        }

        /// <summary>Radome airframe, pure-EW aircraft, or an AWACS/SOJ assignment (keeps high-altitude support evasion profile).</summary>
        private static bool IsAwacs(BrainContext c)
        {
            if (PilotProfile.Loadout(c.Bot).IsAwacs)
            {
                return true;
            }
            if (c.Bot.Assignment != null && (c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs
                || c.Bot.Assignment.Role == Pure.Director.MissionType.Soj))
            {
                return true;
            }
            Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
            return cap.Jammer && cap.AgStores == 0 && cap.ArmStores == 0 && cap.AaRange <= 15000f;
        }

        private static bool Unarmed(BrainContext c) => c.B.WinchesterRtb || (!c.Own.Armed && !PilotProfile.Loadout(c.Bot).HasWeapons);

        private static void Trace(BrainContext c, string phase, float range)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainSeparate);
            e.A = c.B.Separate.Reason;
            e.B = phase;
            e.I0 = c.B.Separate.From;
            e.F0 = range;
            e.F1 = c.Aircraft.GetFuelLevel();
            e.F2 = c.Speed;
            e.F3 = c.Now - c.B.Separate.StartedAt;
            if (c.B.Separate.Reason == SamCoverReason)
            {
                CoverRisk(c, out e.F5, out e.F6);
                e.F4 = Risk.SamCover.Threshold(c.Bot);
            }
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}
