using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Where an assigned bot flies when it has nothing to shoot (phase 5 consumer of <see cref="Assignment.Anchor"/>): the vanilla
    /// <c>NoTarget</c> path (<c>NoTargetPatch</c>, from the first 1 s check, whatever <c>Tactics.IdlePatrol</c> says) and the brain's
    /// task mode. Far from the anchor: transit along the safest route (phase 4); near it: orbit.
    /// </summary>
    internal static class DirectorSteer
    {
        public const string AnchorKind = "assigned";

        private const float LeadDegrees = 40f;
        private const float CaptureFactor = 1.5f;
        private const float LaserTurnAhead = 8000f;

        public static bool Active(BotState bot)
        {
            return DirectorConfig.On && bot != null && bot.Assignment != null && bot.Assignment.HasAnchor;
        }

        public static GlobalPosition AnchorOf(BotState bot, float y)
        {
            Assignment a = bot.Assignment;
            return new GlobalPosition((float)a.Anchor.X, y, (float)a.Anchor.Z);
        }

        public static float OrbitRadius(Aircraft aircraft)
        {
            return Orbit.Radius(aircraft.GetAircraftParameters().turningRadius, 6f, 2500f, 6000f);
        }

        /// <summary>
        /// An escort that has pushed sweeps ahead of its strike/SEAD lead along the target axis (refreshed every 1 s check,
        /// not only every director tick). Returns true with <paramref name="leadPos"/> when a live lead exists.
        /// </summary>
        public static bool FollowLead(Assignment a, uint botId, out Pure.Risk.XZ leadPos)
        {
            leadPos = default;
            if (a.Role != MissionType.Escort || a.Phase != AssignmentPhase.Push || a.LeadId == 0)
            {
                return false;
            }
            // From the unit registry: an escorted HVT may be a player's aircraft, which BotRegistry does not know.
            BotState lead = BotRegistry.FindById(a.LeadId);
            if ((lead == null || !lead.DeathReported)
                && UnitRegistry.TryGetUnit(new PersistentID { Id = a.LeadId }, out Unit leadUnit) && leadUnit != null && !leadUnit.disabled)
            {
                GlobalPosition p = leadUnit.GlobalPosition();
                leadPos = new Pure.Risk.XZ(p.x, p.z);
                float leadAhead = DirectorConfig.EscortLeadAhead != null
                    ? DirectorConfig.EscortLeadAhead.Value : PackageFormUp.DefaultLeadAhead;
                float lat = (botId & 1) == 0 ? PackageFormUp.DefaultLateralOffset : -PackageFormUp.DefaultLateralOffset;
                a.Anchor = PackageFormUp.ForwardEscortPoint(leadPos, a.TargetPos, leadAhead, lat);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Turns towards the target the laser cannot reach from here (<c>LaserSteerPolicy</c>), unless the way there is too hot or
        /// leaves the map.
        /// </summary>
        private static bool LaserTurn(BotState bot, Aircraft aircraft, GlobalPosition self, float y, in GlobalPosition station, bool onStation, ref GlobalPosition destination)
        {
            if (!AI.Brain.AuxSystems.TryGetLaserSteer(bot, !onStation, out Unit target))
            {
                return false;
            }
            GlobalPosition t = target.GlobalPosition();
            var course = new UnityEngine.Vector2(t.x - self.x, t.z - self.z);
            if (course.sqrMagnitude < 1f
                // A missile defence sortie (LaserBmd) has no station to keep.
                || !(bot.Assignment.LaserBmd || AI.Brain.AuxSystems.LaserCourseAllowed(bot, onStation, false, CosTo(self, station, course.normalized)))
                || !LaserCourse(bot, aircraft, self, y, course.normalized, ref destination))
            {
                return false;
            }
            AI.Brain.AuxSystems.OnLaserSteerFlown(bot, FastMath.Distance(t, self));
            return true;
        }

        /// <summary>Flies straight on while the turret laser works on missiles (<c>LaserSteerPolicy.WantsSteady</c>), with the same limits.</summary>
        private static bool LaserSteady(BotState bot, Aircraft aircraft, GlobalPosition self, float y, in GlobalPosition station, bool onStation, ref GlobalPosition destination)
        {
            if (!AI.Brain.AuxSystems.TryGetLaserSteady(bot, aircraft, out UnityEngine.Vector2 course)
                || !AI.Brain.AuxSystems.LaserCourseAllowed(bot, onStation, true, CosTo(self, station, course))
                || !LaserCourse(bot, aircraft, self, Pure.Brain.LaserSteerPolicy.SteadyHeight(self.y, y), course, ref destination))
            {
                AI.Brain.AuxSystems.EndLaserSteady(bot);
                return false;
            }
            AI.Brain.AuxSystems.OnLaserSteadyFlown(bot, course);
            return true;
        }

        /// <summary>Cosine of the angle between <paramref name="course"/> (unit vector x, z) and the direction to the station.</summary>
        private static float CosTo(GlobalPosition self, GlobalPosition station, UnityEngine.Vector2 course)
        {
            return UnityEngine.Vector2.Dot(course, new UnityEngine.Vector2(station.x - self.x, station.z - self.z).normalized);
        }

        /// <summary>A point ahead on <paramref name="course"/> (unit vector x, z), unless the way there is too hot or leaves the map.</summary>
        private static bool LaserCourse(BotState bot, Aircraft aircraft, GlobalPosition self, float y, UnityEngine.Vector2 course, ref GlobalPosition destination)
        {
            var from = new Pure.Risk.XZ(self.x, self.z);
            var to = new Pure.Risk.XZ(self.x + course.x * LaserTurnAhead, self.z + course.y * LaserTurnAhead);
            if (!Pure.Risk.MapBounds.Contains(to, MapInfo.SizeX, MapInfo.SizeZ)
                || RiskRoutes.CorridorHot(bot, RiskMap.GridOf(aircraft.NetworkHQ), from, to, aircraft.radarAlt))
            {
                return false;
            }
            if (bot.Route.Active && bot.Route.User == RiskRoutes.UserTransit)
            {
                RiskRoutes.Release(bot, "laser");
            }
            destination = new GlobalPosition((float)to.X, y, (float)to.Z);
            return true;
        }

        /// <summary>After vanilla <c>NoTarget</c> (1 s check) for an assigned bot with no target.</summary>
        public static void Steer(BotState bot, ref GlobalPosition destination)
        {
            if (bot.Assignment == null)
            {
                return; // NavigateMode decides once a second, the director may take the task away before the next frame
            }
            Aircraft aircraft = bot.Aircraft;
            GlobalPosition self = aircraft.GlobalPosition();
            bool hasEscortLead = FollowLead(bot.Assignment, bot.Id, out Pure.Risk.XZ escortLeadPos);
            bool isAwacs = bot.Assignment.Role == MissionType.Awacs;
            bool isAwacsHunt = bot.Assignment.AwacsHunt;
            bool isLaserBmd = bot.Assignment.LaserBmd;
            bool isHighSupport = isAwacs || bot.Assignment.Role == MissionType.Soj || isAwacsHunt || isLaserBmd;
            float awacsMin = DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f;
            float awacsMax = DirectorConfig.AwacsMaxAltitude != null ? DirectorConfig.AwacsMaxAltitude.Value : 8000f;
            float awacsPref = DirectorConfig.AwacsAltitude != null ? DirectorConfig.AwacsAltitude.Value : 7620f;
            float orbitY;
            if (isAwacsHunt)
            {
                float prefAlt = BrainConfig.AwacsHuntAltitudeMeters != null
                    ? BrainConfig.AwacsHuntAltitudeMeters.Value
                    : AwacsCounterPolicy.DefaultHuntAltitudeMeters;
                float flameout = aircraft.definition != null ? AI.Brain.EngineBook.Get(aircraft.definition).FlameoutAltitude : 0f;
                orbitY = AwacsCounterPolicy.DesiredHuntAltitude(awacsPref, prefAlt, flameout);
            }
            else
            {
                orbitY = isHighSupport ? UnityEngine.Mathf.Clamp(awacsPref, awacsMin, UnityEngine.Mathf.Max(awacsMin, awacsMax)) : self.y;
            }
            GlobalPosition anchor = AnchorOf(bot, orbitY);
            bool isIntercept = bot.Assignment.Role == MissionType.Intercept;
            // 0.20.4: hold short of known air defence if the assigned anchor became hotter than the bot's ALR (e.g. TargetGate rejected TooHot).
            // Skip SafeAnchor for air-to-air Intercept (except LaserBmd AWACS hulls) so interceptors are not clamped at map borders or held short of moving bandits.
            if ((!isIntercept || isLaserBmd) && RiskRoutes.SafeAnchor(bot, aircraft, anchor, AnchorKind, out GlobalPosition safe))
            {
                anchor = new GlobalPosition(safe.x, orbitY, safe.z);
            }
            float radius = isAwacs ? 6000f : OrbitRadius(aircraft);
            float dist = FastMath.Distance(new GlobalPosition(self.x, 0f, self.z), new GlobalPosition(anchor.x, 0f, anchor.z));
            // 0.22.5: an AWACS heads straight back before it reaches its leash (or 3 orbit radii, whichever is shorter).
            // 0.22.9+: an Intercept flies straight toward its moving target's anchor instead of orbiting 15 km short.
            float transit = isAwacs
                ? UnityEngine.Mathf.Min(radius * 3f, DirectorConfig.AwacsLeash.Value * Pure.Brain.NavigatePolicy.LeashReturnFraction)
                : isIntercept
                    ? radius
                    : radius * 3f;
            // On its way to a duty point an AWACS turns to Piledrivers only, on station to any missile.
            bool onStation = isAwacs && dist <= transit && !bot.Brain.Nav.ToStation;
            AI.Brain.AuxSystems.UpdateLaserReturn(bot, dist, DirectorConfig.AwacsLeash.Value);
            if (LaserTurn(bot, aircraft, self, orbitY, anchor, onStation, ref destination))
            {
                return;
            }
            if (LaserSteady(bot, aircraft, self, orbitY, anchor, onStation, ref destination))
            {
                return;
            }
            if (dist > transit)
            {
                destination = anchor;
                GlobalPosition waypoint = anchor;
                bool steered = RiskConfig.RouteTransit.Value
                    && (bot.IsPlane
                        ? RiskRoutes.Follow(bot, aircraft, anchor, Pure.Risk.CheckpointKind.Rendezvous, transit, RiskRoutes.UserTransit, out waypoint)
                        : RiskRoutes.Steer(bot, aircraft, anchor, transit, RiskRoutes.UserTransit, out waypoint));
                if (steered)
                {
                    // Preserve RiskRoutes' AGL-computed waypoint.y (ground + cruise, including ForceLowAlt terrain-masking)
                    // for combat/transit aircraft; only enforce barometric orbitY for high-altitude AWACS/SOJ orbits.
                    destination = isHighSupport ? new GlobalPosition(waypoint.x, orbitY, waypoint.z) : waypoint;
                }
                return;
            }
            if (bot.Route.Active && bot.Route.User == RiskRoutes.UserTransit)
            {
                RiskRoutes.Release(bot, "orbit");
            }
            // 0.22.9: Escort during Push flies directly to its forward sweep point ahead of Lead instead of orbiting behind it;
            // only weave gently if Escort has pulled well ahead of a slower striker.
            if (hasEscortLead)
            {
                float leadAhead = DirectorConfig.EscortLeadAhead != null
                    ? DirectorConfig.EscortLeadAhead.Value : PackageFormUp.DefaultLeadAhead;
                var selfXZ = new Pure.Risk.XZ(self.x, self.z);
                if (!PackageFormUp.ShouldEscortWeave(selfXZ, escortLeadPos, bot.Assignment.TargetPos, leadAhead))
                {
                    destination = anchor;
                    return;
                }
                radius = UnityEngine.Mathf.Min(radius, 2500f);
            }
            Orbit.Point(self.x, self.z, anchor.x, anchor.z, radius, LeadDegrees, (bot.Id & 1) == 0, CaptureFactor, out double x, out double z);
            destination = new GlobalPosition((float)x, orbitY, (float)z);
        }
    }
}
