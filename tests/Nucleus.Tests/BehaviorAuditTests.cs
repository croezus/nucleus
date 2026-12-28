using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    public class BehaviorAuditTests
    {
        [Fact]
        public void Vortex_VerticalZoomStall_And_NonCombatEject_AreDetected()
        {
            var state = new BehaviorAuditState();
            var card = new SortieScorecard
            {
                UnitId = 2000,
                UnitType = "FS-20 Vortex",
                Faction = "Boscali",
                IsPlane = true,
                SpawnRole = MissionType.Strike,
                AgInit = 8,
                AgLast = 8,
            };
            var alerts = new AuditAlert[4];

            // Climb for 65 s, decelerating steeply at 75 deg pitch down to 35 m/s at 8 km alt.
            var s0 = new RecorderSample { Time = 780, Y = 4000, RadarAlt = 3500, Speed = 110, Pitch = 70, BrainMode = (int)BrainMode.Stratobomb, DirRole = (byte)MissionType.Strike, AgAmmo = 8 };
            card.OnSample(in s0, true);
            Assert.Equal(0, BehaviorAudit.CheckSample(state, in s0, true, true, true, alerts));

            var s1 = new RecorderSample { Time = 845, Y = 8000, RadarAlt = 7500, Speed = 35, Pitch = 82, BrainMode = (int)BrainMode.Stratobomb, DirRole = (byte)MissionType.Strike, AgAmmo = 8 };
            card.AirborneSeconds = 90f;
            card.OnSample(in s1, true);
            int n = BehaviorAudit.CheckSample(state, in s1, true, true, true, alerts);
            Assert.Equal(2, n);
            Assert.Equal("stall_climb", alerts[0].Check);
            Assert.Equal(AuditSeverity.Critical, alerts[0].Severity);
            Assert.Equal("stratobomb_stuck", alerts[1].Check);

            // Ejects without any combat hit and with 8/8 bombs unfired.
            int dn = BehaviorAudit.CheckDeath(state, card, 902.3, "ejected", in s1, true, alerts);
            Assert.Equal(2, dn);
            Assert.Equal("non_combat_eject", alerts[0].Check);
            Assert.Equal("ordnance_wasted", alerts[1].Check);
            Assert.Equal("stall_eject", card.DeathCause);
        }

        [Fact]
        public void Revoker_WeaponEvalMismatch_And_MissionAbandon_AreDetected()
        {
            var state = new BehaviorAuditState();
            Assert.True(BehaviorAudit.CheckWeaponEvalMismatch(state, 918.9, "Gun20mm_Rotary", 1800f, 2, 60000f, 1289, out AuditAlert wepAlert));
            Assert.Equal("weapon_eval_mismatch", wepAlert.Check);
            Assert.Equal(AuditSeverity.High, wepAlert.Severity);

            // Chases unassigned Cricket #1896 for 22 s while holding 2 ARMs on a SEAD sortie.
            var alerts = new AuditAlert[4];
            var s0 = new RecorderSample { Time = 955, Y = 500, RadarAlt = 400, Speed = 280, BrainMode = (int)BrainMode.Bvr, TargetId = 1896, DirRole = (byte)MissionType.Sead, DirTargetId = 1289, AgAmmo = 2 };
            Assert.Equal(0, BehaviorAudit.CheckSample(state, in s0, true, true, false, alerts));

            var s1 = new RecorderSample { Time = 977, Y = 400, RadarAlt = 300, Speed = 310, BrainMode = (int)BrainMode.Wvr, TargetId = 1896, DirRole = (byte)MissionType.Sead, DirTargetId = 1457, AgAmmo = 2 };
            int n = BehaviorAudit.CheckSample(state, in s1, true, true, false, alerts);
            Assert.Equal(1, n);
            Assert.Equal("mission_abandon", alerts[0].Check);
        }

        [Fact]
        public void StallOfADamagedAircraftIsNotCritical()
        {
            var alerts = new AuditAlert[4];
            var s = new RecorderSample { Time = 356.8, Y = 1919, RadarAlt = 261, Speed = 44, Pitch = 9, BrainMode = (int)BrainMode.MissileDefeat };
            Assert.Equal(1, BehaviorAudit.CheckSample(new BehaviorAuditState { Damaged = true }, in s, true, true, false, alerts));
            Assert.Equal(AuditSeverity.Medium, alerts[0].Severity);
            Assert.Contains("damaged", alerts[0].Detail);
            Assert.Equal(1, BehaviorAudit.CheckSample(new BehaviorAuditState(), in s, true, true, false, alerts));
            Assert.Equal(AuditSeverity.Critical, alerts[0].Severity);
        }

        [Fact]
        public void Medusa_SupportAirframe_FighterSpawn_And_Merge_AreDetected()
        {
            var state = new BehaviorAuditState();
            Assert.True(BehaviorAudit.CheckSpawn(state, 931.1, isSupportAirframe: true, loadoutRole: "fighter",
                spawnRole: MissionType.Cap, agStores: 0, aaStores: 4, weaponsManifest: "4xIRM-S2", out AuditAlert spawnAlert));
            Assert.Equal("role_loadout_mismatch", spawnAlert.Check);
            Assert.Equal(AuditSeverity.Critical, spawnAlert.Severity);

            Assert.True(BehaviorAudit.CheckModeSwitch(state, 1136.5, isSupportAirframe: true,
                fromMode: (int)BrainMode.Wvr, toMode: (int)BrainMode.Merge, targetId: 1896, out AuditAlert dogfightAlert));
            Assert.Equal("support_dogfight", dogfightAlert.Check);
            Assert.Equal(AuditSeverity.Critical, dogfightAlert.Severity);
        }

        [Fact]
        public void Ifrit_HotZonePvp_DuringSead_IsDetected()
        {
            var state = new BehaviorAuditState();
            var alerts = new AuditAlert[4];
            var s = new RecorderSample
            {
                Time = 1155,
                Y = 1750,
                RadarAlt = 600,
                Speed = 290,
                BrainMode = (int)BrainMode.Wvr,
                TargetId = 2277,
                DirRole = (byte)MissionType.Sead,
                DirTargetId = 1437,
                AgAmmo = 4,
                LocalRisk = 2.6f,
                Alr = 0.65f,
            };
            int n = BehaviorAudit.CheckSample(state, in s, true, true, false, alerts);
            Assert.Equal(1, n);
            Assert.Equal("hot_zone_pvp", alerts[0].Check);
            Assert.Equal(AuditSeverity.High, alerts[0].Severity);
        }

        [Fact]
        public void GroundImpact_Vs_CombatDeath_Classification()
        {
            var state = new BehaviorAuditState();
            var card = new SortieScorecard { AirborneSeconds = 45f };
            var alerts = new AuditAlert[4];
            var lowSample = new RecorderSample { Time = 300, RadarAlt = 12f, Speed = 95f, BrainMode = (int)BrainMode.Separate };

            // No recent hit -> CFIT ground_impact.
            int n = BehaviorAudit.CheckDeath(state, card, 300.5, "pilot dead", in lowSample, true, alerts);
            Assert.Equal(1, n);
            Assert.Equal("ground_impact", alerts[0].Check);

            // With recent hit -> normal combat death, no false CFIT or non_combat_eject.
            var state2 = new BehaviorAuditState { LastHitOrDamageAt = 295.0 };
            var card2 = new SortieScorecard { AirborneSeconds = 45f };
            int n2 = BehaviorAudit.CheckDeath(state2, card2, 300.5, "ejected", in lowSample, true, alerts);
            Assert.Equal(0, n2);
            Assert.Equal("combat", card2.DeathCause);
        }

        [Fact]
        public void TraceEventFilter_Profiles_FilterExpectedNoise()
        {
            Assert.False(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.See));
            Assert.False(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.GroundAvoid));
            Assert.True(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.BrainFight)); // V8: fights against players must be readable
            Assert.True(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.FlightAssist));
            Assert.True(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.BrainMode));
            Assert.True(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.Anomaly));
            Assert.True(TraceEventFilter.Allows(TraceProfile.Audit, TraceKind.SortieSummary));

            Assert.True(TraceEventFilter.Allows(TraceProfile.Dogfight, TraceKind.See));
            Assert.True(TraceEventFilter.Allows(TraceProfile.Dogfight, TraceKind.BrainFight));
            Assert.False(TraceEventFilter.Allows(TraceProfile.Dogfight, TraceKind.BrainAim));

            Assert.True(TraceEventFilter.Allows(TraceProfile.Full, TraceKind.BrainAim));
        }

        [Fact]
        public void AuditReportFormatter_ProducesCompactMarkdownWithBookmarksAndIncidents()
        {
            var sorties = new List<SortieScorecard>
            {
                new SortieScorecard
                {
                    UnitId = 2000, UnitType = "FS-20 Vortex", Faction = "Boscali",
                    SpawnRole = MissionType.Strike, WeaponsManifest = "8xGPO-500",
                    AirborneSeconds = 130f, MinAirborneSpeed = 2f, MaxPitch = 88f,
                    AgInit = 8, AgLast = 8, Outcome = "dead", DeathCause = "stall_eject", AnomalyCount = 2
                }
            };
            var incidents = new List<AuditIncident>
            {
                new AuditIncident
                {
                    Time = 845, UnitId = 2000, UnitType = "FS-20 Vortex", Faction = "Boscali",
                    Severity = AuditSeverity.Critical, Check = "stall_climb", Detail = "stalled at 8 km",
                    Weapons = "8xGPO-500", Roles = "strike", RecentEvents = new List<string> { "`t=774.6` stratobomb climb" }
                }
            };
            var bookmarks = new List<BookmarkDossier>
            {
                new BookmarkDossier
                {
                    Number = 1, Time = 913.1, UnitId = 2000, UnitType = "FS-20 Vortex", Faction = "Boscali",
                    LoadoutRole = "striker", Weapons = "8xGPO-500", Assignment = "Strike (pkg #20, tgt #1262)"
                }
            };

            string md = AuditReportFormatter.Format("Cold Front", "0.22.9", "0.35", 12345, 1182.0, sorties, incidents, bookmarks);
            Assert.Contains("# Nucleus Match Audit: Cold Front", md);
            Assert.Contains("`stall_climb`", md);
            Assert.Contains("Bookmark #1", md);
            Assert.Contains("8xGPO-500", md);
            Assert.Contains("Top Airframes", md);
            Assert.Contains("FS-20 Vortex (1)", md);
        }

        [Fact]
        public void AuditReportFormatter_DiversifiesIncidentsAndRendersBookmarkLiveAndPostEvents()
        {
            var incidents = new List<AuditIncident>();
            for (int i = 0; i < 6; i++)
            {
                incidents.Add(new AuditIncident
                {
                    Time = 100 + i * 5, UnitId = (uint)(2000 + i), UnitType = "UH-90 Ibis", Faction = "Primeva",
                    Severity = AuditSeverity.Critical, Check = "non_combat_eject", Detail = "stuck on pad"
                });
            }
            incidents.Add(new AuditIncident
            {
                Time = 300, UnitId = 3001, UnitType = "KR-67 Ifrit", Faction = "Boscali",
                Severity = AuditSeverity.High, Check = "flipflop", Detail = "delegate <-> wvr"
            });

            var bm = new BookmarkDossier
            {
                Number = 6, Time = 6380.1, UnitId = 9857, UnitType = "UH-90 Ibis", Faction = "Primeva",
                LoadoutRole = "unarmed", Weapons = "1xCargo[Munitions Pallet]",
                Assignment = "Logistics: LandSupply (need #51310, dist=11520 m, dropped=0)",
                LiveState = "state=`AIHeloTransportState`, fuel=98%, GroundAvoid=ON",
                PostEvents = new List<string> { "`t=6393.6` state AIHeloTransportState -> none" },
                Samples = new List<RecorderSample>
                {
                    new RecorderSample
                    {
                        Time = 6379.0, Y = 1087f, RadarAlt = 0f, Speed = 2.3f, Pitch = -6.5f,
                        Roll = 12.0f, AoA = 4.2f, ClimbRate = -1.2f, PitchCmd = -0.35f, ControlFlags = 3,
                        BrainMode = -1, LocalRisk = float.NaN, Alr = float.NaN
                    }
                }
            };

            string md = AuditReportFormatter.Format("Cold Front", "0.22.9", "0.35", 1, 6500.0,
                new List<SortieScorecard>(), incidents, new List<BookmarkDossier> { bm });

            Assert.Contains("UH-90 Ibis (6)", md);
            Assert.Contains("showing 3 of 6", md);
            Assert.Contains("`flipflop`", md);
            Assert.Contains("Live State", md);
            Assert.Contains("Post-Bookmark (+15 s)", md);
            Assert.Contains("GA+AO", md);
            Assert.Contains("-0.35", md);
        }
    }
}
