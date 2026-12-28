using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// What one pilot knows about enemy aircraft (ROADMAP 3b.2): the faction tracking database (vanilla team-wide spotting) plus,
    /// since 0.16.2, contacts only its own eyes / radar hold (<see cref="PilotBrain.Memory"/>, within the visual retention).
    /// Kinematics (velocity, nose) only for contacts the pilot's own sensors see, otherwise the last state extrapolated (honest memory,
    /// the default since 0.16.2; <c>Assist.TrueKinematics</c> gives the true state of every listed contact).
    /// Refreshed at the skill interval with a random stagger between bots.
    /// </summary>
    internal static class Perception
    {
        /// <summary>Contacts farther than this are ignored by the brain (map-scale cap; the target choice still sees them).</summary>
        private const float MaxRange = 200000f;

        /// <summary>An own sighting counts as "seen now" for this long (detector intervals are 0.5–2 s).</summary>
        public const float SeenMemory = 4f;

        /// <summary>A painter is "spiking" for this long after its last RWR warning.</summary>
        public const float SpikeMemory = 3f;

        private static readonly ContactView[] Scratch = new ContactView[PilotBrain.MaxContacts];

        public static float Interval(float skill)
        {
            return PilotSkill.PerceiveSeconds.At(skill);
        }

        public static float GeometryInterval(float skill)
        {
            return PilotSkill.GeometrySeconds.At(skill);
        }

        public static void Refresh(BrainContext c)
        {
            PilotBrain b = c.B;
            b.NextPerceiveAt = c.Now + Rng.Main.Jitter(Interval(c.Skill), 0.2f);
            FactionHQ hq = c.Hq;
            if (hq == null)
            {
                b.ContactCount = 0;
                return;
            }
            int n = 0;
            List<FactionPicture.Entry<Aircraft>> known = FactionPicture.Of(hq).Aircraft;
            for (int i = 0; i < known.Count; i++)
            {
                TrackingInfo info = known[i].Info;
                Aircraft enemy = known[i].Unit;
                if (enemy == null || enemy.disabled || enemy.NetworkHQ == null || enemy.NetworkHQ == hq)
                {
                    continue;
                }
                GlobalPosition dbPos = info.GetPosition();
                if (Vec3.Distance(BrainContext.V(dbPos), c.Self) > MaxRange)
                {
                    continue;
                }
                n = Add(n, Build(c, enemy, true, dbPos, info.lastSpottedTime));
            }
            // 0.16.2: contacts only the pilot's own eyes / radar hold (the faction does not track them), within the visual retention.
            float retain = PilotSkill.VisualRetentionSeconds.At(c.Skill);
            ContactMemory mem = b.Memory;
            for (int s = 0; s < ContactMemory.Slots; s++)
            {
                uint id = mem.IdAt(s);
                if (id == 0 || c.Now - mem.LastOwnAtSlot(s) > retain || !(mem.TagAt(s) is Aircraft enemy) || enemy == null || enemy.disabled
                    || enemy.NetworkHQ == null || enemy.NetworkHQ == hq || IndexIn(n, id) >= 0)
                {
                    continue;
                }
                bool seen = c.Now - mem.LastOwnAtSlot(s) <= SeenMemory;
                if (!seen && b.FindContact(id) < 0)
                {
                    continue; // nothing to extrapolate from
                }
                n = Add(n, Build(c, enemy, false, default, 0f));
            }
            for (int i = 0; i < n; i++)
            {
                b.Contacts[i] = Scratch[i];
                Scratch[i] = default;
            }
            for (int i = n; i < b.ContactCount; i++)
            {
                b.Contacts[i] = default;
            }
            b.ContactCount = n;
        }

        /// <summary>Adds <paramref name="v"/> to the scratch list; when full, it replaces the farthest if closer.</summary>
        private static int Add(int n, ContactView v)
        {
            if (n < Scratch.Length)
            {
                Scratch[n] = v;
                return n + 1;
            }
            int far = 0;
            for (int i = 1; i < n; i++)
            {
                if (Scratch[i].Range > Scratch[far].Range)
                {
                    far = i;
                }
            }
            if (v.Range < Scratch[far].Range)
            {
                Scratch[far] = v;
            }
            return n;
        }

        private static int IndexIn(int n, uint id)
        {
            for (int i = 0; i < n; i++)
            {
                if (Scratch[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Slower than this the flight path does not show where the nose points (helicopters, hover), m/s.</summary>
        private const float TrackNoseSpeed = 40f;

        /// <summary>
        /// One contact's view. Kinematics are true while the pilot's own eyes / radar see it (or with
        /// <c>Assist.TrueKinematics</c>, or on the live datalink of a bot flying radar-off); otherwise the faction's position (team spotting, when <paramref name="inDb"/>) with the
        /// velocity and nose read from the change of those positions (V34), or the last own state extrapolated.
        /// </summary>
        private static ContactView Build(BrainContext c, Aircraft enemy, bool inDb, GlobalPosition dbPos, float dbSpotted)
        {
            PilotBrain b = c.B;
            uint id = enemy.persistentID.Id;
            var v = default(ContactView);
            int old = b.FindContact(id);
            if (old >= 0)
            {
                v = b.Contacts[old];
            }
            v.Unit = enemy;
            v.Id = id;
            bool wasSeen = old >= 0 && v.SeenByMe;
            float lastSeen = b.SeenAt(id);
            v.SeenByMe = c.Now - lastSeen <= SeenMemory;
            if (v.SeenByMe || old < 0 && !inDb || AssistConfig.TrueKinematicsOn || RadarControl.DatalinkHolds(c, id))
            {
                v.Pos = enemy.GlobalPosition();
                v.Vel = enemy.rb != null ? enemy.rb.linearVelocity : enemy.transform.forward * enemy.speed;
                v.Fwd = enemy.transform.forward;
                v.StateAt = c.Now;
                v.TrackPos = v.Pos;
                v.TrackAt = c.Now;
            }
            else if (inDb)
            {
                v.Pos = dbPos;
                v.StateAt = dbSpotted > 0f ? ContactMemory.DatalinkStateAt(c.Now, dbSpotted) : v.StateAt;
                if (old < 0)
                {
                    // One position tells no direction: side-on (neither hot nor running) until the next one, at most a second later.
                    Vector3 to = v.Pos - c.Aircraft.GlobalPosition();
                    v.Fwd = Vector3.Cross(Vector3.up, to).normalized;
                    v.TrackPos = v.Pos;
                    v.TrackAt = v.StateAt;
                }
                else if (ContactMemory.TrackVelocity(BrainContext.V(v.TrackPos), v.TrackAt, BrainContext.V(v.Pos), v.StateAt, out Vec3 flown))
                {
                    v.Vel = BrainContext.U(flown);
                    if (flown.Length > TrackNoseSpeed)
                    {
                        v.Fwd = v.Vel.normalized;
                    }
                    v.TrackPos = v.Pos;
                    v.TrackAt = v.StateAt;
                }
            }
            Vec3 p = BrainContext.V(v.PosAt(c.Now));
            Vec3 vel = BrainContext.V(v.Vel);
            v.Range = Vec3.Distance(p, c.Self);
            v.Closure = Geometry.Closure(c.Self, c.Vel, p, vel);
            v.HisSpeed = vel.Length;
            v.Spiked = c.Bot.Tactics.IsPainter(id, c.Now, SpikeMemory);
            v.Locked = b.LockEmitterId == id && c.Now - b.LastLockAt <= SpikeMemory;
            v.Hot = Geometry.HisNoseOnUs(p, BrainContext.V(v.Fwd), c.Self) <= BrainConfig.HotAngle.Value;
            AirLoadout his = AirLoadouts.Get(enemy, c.Now);
            v.HisBest = his.BestRange;
            v.HisIr = his.IrRange;
            v.Fighter = his.HasAaMissile || his.GunStation != null;
            v.InHisRange = Ranges.InHisRange(v.Range, his.BestRange, v.Closure, his.BestSpeed);
            // Vanilla aircraft radars never set the RWR lock flag, so the assumed-shot rule uses RWR spikes.
            if (v.Spiked && v.Hot && v.InHisRange)
            {
                if (float.IsNaN(v.DangerSince) || old < 0)
                {
                    v.DangerSince = c.Now;
                }
            }
            else
            {
                v.DangerSince = float.NaN;
            }
            if (wasSeen && !v.SeenByMe)
            {
                FocusTrace.Lost(c, in v, lastSeen, b.SeenSince(id));
            }
            else if (!v.SeenByMe && old >= 0)
            {
                FocusTrace.Memory(c, in v, lastSeen);
            }
            // FreeFalcon-like threat score: closer, hot, painting and inside his range rank higher.
            v.Threat = (v.Hot ? 2f : 0f) + (v.Spiked ? 2f : 0f) + (v.InHisRange ? 3f : 0f) + Mathf.Clamp01(1f - v.Range / 100000f);
            return v;
        }

        /// <summary>Contacts are refreshed at the skill rate; between refreshes the extrapolated ranges are kept current (cheap).</summary>
        public static void Advance(BrainContext c)
        {
            PilotBrain b = c.B;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ref ContactView v = ref b.Contacts[i];
                if (v.Unit == null)
                {
                    continue;
                }
                if (((v.SeenByMe && c.Now - b.SeenAt(v.Id) <= SeenMemory) || AssistConfig.TrueKinematicsOn || RadarControl.DatalinkHolds(c, v.Id))
                    && !v.Unit.disabled)
                {
                    v.Pos = v.Unit.GlobalPosition();
                    v.Vel = v.Unit.rb != null ? v.Unit.rb.linearVelocity : v.Vel;
                    v.Fwd = v.Unit.transform.forward;
                    v.StateAt = c.Now;
                }
                Vec3 p = BrainContext.V(v.PosAt(c.Now));
                v.Range = Vec3.Distance(p, c.Self);
                v.Closure = Geometry.Closure(c.Self, c.Vel, p, BrainContext.V(v.Vel));
            }
        }

        /// <summary>Geometry of the current target (from the contact view, so the pilot sees no more than he knows).</summary>
        public static void UpdateGeometry(BrainContext c)
        {
            PilotBrain b = c.B;
            b.NextGeometryAt = c.Now + GeometryInterval(c.Skill);
            Unit t = b.Target;
            if (t == null || t.disabled)
            {
                b.Geo.Valid = false;
                return;
            }
            int i = b.FindContact(t.persistentID.Id);
            Vec3 p;
            Vec3 vel;
            Vec3 fwd;
            bool seen;
            if (i >= 0)
            {
                ContactView v = b.Contacts[i];
                p = BrainContext.V(v.PosAt(c.Now));
                vel = BrainContext.V(v.Vel);
                fwd = BrainContext.V(v.Fwd);
                seen = v.SeenByMe;
            }
            else if (c.Hq != null && c.Hq.TryGetKnownPosition(t, out GlobalPosition known))
            {
                p = BrainContext.V(known);
                vel = t.rb != null ? BrainContext.V(t.rb.linearVelocity) : Vec3.Zero;
                fwd = BrainContext.V(t.transform.forward);
                seen = (t is Missile && c.Hq.IsTargetPositionAccurate(t, 2000f))
                    || c.Now - b.SeenAt(t.persistentID.Id) <= SeenMemory;
            }
            else
            {
                b.Geo.Valid = false;
                return;
            }
            b.Geo.Valid = true;
            b.Geo.Pos = BrainContext.G(p);
            b.Geo.Vel = BrainContext.U(vel);
            b.Geo.Fwd = BrainContext.U(fwd);
            b.Geo.Range = Vec3.Distance(p, c.Self);
            b.Geo.Ata = Geometry.OffNose(c.Self, c.Fwd, p);
            b.Geo.HisAta = Geometry.HisNoseOnUs(p, fwd, c.Self);
            b.Geo.Closure = Geometry.Closure(c.Self, c.Vel, p, vel);
            b.Geo.BehindHim = Geometry.BehindHis39(c.Self, p, fwd);
            b.Geo.Seen = seen;
            b.Geo.At = c.Now;
        }

        /// <summary>The highest-threat contact, or −1.</summary>
        public static int TopThreat(PilotBrain b)
        {
            int best = -1;
            for (int i = 0; i < b.ContactCount; i++)
            {
                if (b.Contacts[i].Unit != null && (best < 0 || b.Contacts[i].Threat > b.Contacts[best].Threat))
                {
                    best = i;
                }
            }
            return best;
        }

        /// <summary>Known enemy aircraft within <paramref name="range"/>.</summary>
        public static int CountWithin(PilotBrain b, float range)
        {
            int n = 0;
            for (int i = 0; i < b.ContactCount; i++)
            {
                if (b.Contacts[i].Unit != null && b.Contacts[i].Range <= range)
                {
                    n++;
                }
            }
            return n;
        }
    }
}
