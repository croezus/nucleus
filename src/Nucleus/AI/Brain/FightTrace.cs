using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.15.7: a 1 Hz <c>brain_fight</c> sample while an enemy aircraft is within 10 km, so a fight can be read from the trace
    /// (altitude drift, speed, closure, throttle, ammo) instead of only from mode switches. The author's 0.15.5 guns run climbed
    /// 3.9 → 7.4 km and ended in a 157 s chase with no closure, and neither showed in the trace except as altitude at mode changes.
    /// V8: in the <c>Audit</c> profile only dogfight modes and fights against a player, to keep the traces of full matches small.
    /// </summary>
    internal static class FightTrace
    {
        private const float Window = 10000f;

        public static void Tick1s(BrainContext c)
        {
            if (!BrainConfig.FightTrace.Value)
            {
                return;
            }
            PilotBrain b = c.B;
            float groundShare = b.FlownSeconds > 0f ? b.GroundSeconds / b.FlownSeconds : 0f;
            b.GroundSeconds = 0f;
            b.FlownSeconds = 0f;
            int near = -1;
            for (int i = 0; i < b.ContactCount; i++)
            {
                if (b.Contacts[i].Unit != null && b.Contacts[i].Range <= Window && (near < 0 || b.Contacts[i].Range < b.Contacts[near].Range))
                {
                    near = i;
                }
            }
            bool geo = b.Geo.Valid && (object)b.Target != null && b.Geo.Range <= Window;
            if (!geo && near < 0)
            {
                return;
            }
            Unit enemy = geo ? b.Target : b.Contacts[near].Unit;
            if (NucleusConfig.TraceProfile != null && NucleusConfig.TraceProfile.Value == TraceProfile.Audit && !IsDogfight(b.Mode)
                && !(enemy is Aircraft his && his.Player != null))
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainFight);
            e.A = BrainModes.Name(b.Mode);
            e.B = b.Mode == BrainMode.Wvr
                ? b.Wvr.BranchName
                : (string.IsNullOrEmpty(b.Launch.LastCheck) ? "-" : b.Launch.LastCheck);
            int gunAmmo = c.Own.GunStation != null ? c.Own.GunStation.Ammo : 0;
            e.I1 = gunAmmo > 0 ? gunAmmo : c.Own.LiveAaMissileCount();
            e.F0 = c.Self.Y;
            e.F1 = c.Speed;
            e.F4 = b.ThrottleOut;
            e.F5 = c.Pilot != null ? c.Pilot.gForce : 0f;
            e.F10 = FlightAssistControl.AngleOfAttack(c.Aircraft);
            e.F11 = c.Corner;
            e.F12 = c.RadarAlt;
            e.F13 = b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Merge ? b.Wvr.FloorY : float.NaN;
            e.F14 = b.Mode == BrainMode.Wvr ? b.Wvr.Vertical : float.NaN;
            e.F15 = c.TurnRadiusNow;
            UnityEngine.Transform t = c.Aircraft.transform;
            e.F16 = UnityEngine.Mathf.Atan2(-t.right.y, t.up.y) * UnityEngine.Mathf.Rad2Deg;
            e.F17 = groundShare;
            EngineData eng = EngineBook.Get(c.Aircraft);
            e.F18 = eng.HasNozzles && b.Tvc.Initialized ? (1f - b.Tvc.CustomAxis1) * eng.SwivelLimit : float.NaN;
            e.F19 = c.Bot.IsMechanical ? float.NaN : b.Gloc.BloodPressure;
            if (geo)
            {
                e.I0 = b.Target.persistentID.Id;
                e.F2 = b.Geo.Range;
                e.F3 = b.Geo.Closure;
                e.F6 = b.Geo.Ata;
                e.F7 = b.Geo.HisAta;
                e.F8 = b.Geo.Pos.y - c.Self.Y;
                e.F9 = b.Geo.Seen ? 1f : 0f;
                Vec3 lead = Dogfight.LeadTo(c.Self, c.Vel, BrainContext.V(b.Geo.Pos), BrainContext.V(b.Geo.Vel), c.Own.HasGunAmmo ? c.Own.GunRange : 0f, c.Own.GunMuzzle);
                e.F20 = Geometry.OffNose(c.Self, c.Fwd, lead);
            }
            else
            {
                ContactView v = b.Contacts[near];
                Vec3 p = BrainContext.V(v.PosAt(c.Now));
                e.I0 = v.Id;
                e.F2 = v.Range;
                e.F3 = v.Closure;
                e.F6 = Geometry.OffNose(c.Self, c.Fwd, p);
                e.F7 = Geometry.HisNoseOnUs(p, BrainContext.V(v.Fwd), c.Self);
                e.F8 = p.Y - c.Self.Y;
                e.F9 = v.SeenByMe ? 1f : 0f;
            }
            TraceLog.Emit(ref e, c.Bot);
        }

        private static bool IsDogfight(BrainMode m) =>
            m == BrainMode.Merge || m == BrainMode.Wvr || m == BrainMode.Guns || m == BrainMode.GunsDefence;
    }
}
