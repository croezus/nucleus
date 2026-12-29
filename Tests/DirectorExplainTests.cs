using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class DirectorExplainTests
    {
        [Fact]
        public void OriginOf_CategorizesAllProducerTags()
        {
            Assert.Equal("OBJ", DirectorExplain.OriginOf(RequestSource.Editor, MissionType.Strike, "DestroySAMs"));
            Assert.Equal("CAPTURE", DirectorExplain.OriginOf(RequestSource.Editor, MissionType.Cap, "capture:Obj1/Base"));
            Assert.Equal("RECCE", DirectorExplain.OriginOf(RequestSource.Editor, MissionType.Cap, "recce:Obj2"));
            Assert.Equal("REPORT", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Strike, "report:42"));
            Assert.Equal("STAND", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Cap, "standing:sweep"));
            Assert.Equal("SUPP", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Awacs, "support:awacs"));
            Assert.Equal("SEAD", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Sead, "sead:99"));
            Assert.Equal("DEF", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Cap, "defend:Obj#0"));
            Assert.Equal("INT", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Intercept, null));
            Assert.Equal("WORTHY", DirectorExplain.OriginOf(RequestSource.Director, MissionType.Strike, null));
        }

        [Fact]
        public void ExplainRequest_FlyingWithSead_ShowsSuppressedResidual()
        {
            var r = new MissionRequest
            {
                Id = 7,
                PackageId = 3,
                State = RequestState.Flying,
                LastVerdict = CheckVerdict.NeedSead,
                CheckedAt = 10.0,
                LastRouteMax = 0.18f,
                LastRingRisk = 0.68f,
                LastResidual = 0.21f,
                LastAlr = 0.42f,
            };

            DirectorExplain.ExplainRequest(r, 20.0, 4, out string head, out string detail, out DecisionTone tone);

            Assert.Equal(DecisionTone.Good, tone);
            Assert.Contains("Pkg #3", head);
            Assert.Contains("SEAD", head);
            Assert.Contains("68%", detail);
            Assert.Contains("21%", detail);
            Assert.Contains("42%", detail);
        }

        [Fact]
        public void ExplainRequest_WaitingSead_ShowsCycleAndRisk()
        {
            var r = new MissionRequest
            {
                Id = 12,
                State = RequestState.Waiting,
                Reason = "waiting_sead",
                WaitCycles = 2,
                CheckedAt = 10.0,
                LastRingRisk = 0.72f,
                LastResidual = 0.20f,
                LastAlr = 0.42f,
                ThreatRange = 35000f,
            };

            DirectorExplain.ExplainRequest(r, 20.0, 4, out string head, out string detail, out DecisionTone tone);

            Assert.Equal(DecisionTone.Warn, tone);
            Assert.Contains("cycle 2/4", head);
            Assert.Contains("35km", detail);
            Assert.Contains("72%", detail);
        }

        [Fact]
        public void ExplainRequest_RejectedUnsuppressible_ShowsCooldownAndResidual()
        {
            var r = new MissionRequest
            {
                Id = 15,
                State = RequestState.Rejected,
                Reason = RequestCheck.ReasonUnsuppressible,
                CheckedAt = 10.0,
                CooldownUntil = 65.0,
                LastRouteMax = 0.25f,
                LastRingRisk = 0.78f,
                LastResidual = 0.58f,
                LastAlr = 0.42f,
            };

            DirectorExplain.ExplainRequest(r, 25.0, 4, out string head, out string detail, out DecisionTone tone);

            Assert.Equal(DecisionTone.Bad, tone);
            Assert.Contains("retry in 40s", head);
            Assert.Contains("58%", detail);
        }

        [Fact]
        public void ExplainRequest_WaitingAircraft_ShowsMissingRoles()
        {
            var r = new MissionRequest
            {
                Id = 5,
                State = RequestState.Waiting,
                Reason = "no_aircraft",
                WaitCycles = 3,
                LastUnfilledSummary = "missing 2xstrike, 1xescort",
            };

            DirectorExplain.ExplainRequest(r, 30.0, 4, out string head, out string detail, out DecisionTone tone);

            Assert.Equal(DecisionTone.Warn, tone);
            Assert.Contains("Waiting for aircraft", head);
            Assert.Contains("missing 2xstrike, 1xescort", detail);
        }

        [Fact]
        public void ExplainTargetProfile_FormatsThreatsAndCluster()
        {
            var p = new TargetProfile
            {
                RadarSamCount = 2,
                MaxRadarSamRange = 35000f,
                IrSamCount = 1,
                PointDefCount = 3,
                LaserAdCount = 1,
                ClusterSize = 5,
                SuppressedBySead = true,
            };

            string text = DirectorExplain.ExplainTargetProfile(in p);

            Assert.Contains("2x Radar SAM (35km)", text);
            Assert.Contains("1x IR SAM", text);
            Assert.Contains("3x AAA/CIWS", text);
            Assert.Contains("1x Laser", text);
            Assert.Contains("cluster 5", text);
            Assert.Contains("SEAD-suppressed", text);
        }

        [Fact]
        public void ExplainPoolFlex_HandlesSmallLimitAndFlexDirection()
        {
            var caps = new PoolCaps { Defence = 2, Offence = 4, Flex = 2, FlexTo = Pool.Offence };
            Assert.Contains("backing Offence", DirectorExplain.ExplainPoolFlex(in caps, false));
            Assert.Contains("Small-limit", DirectorExplain.ExplainPoolFlex(in caps, true));
        }

        [Fact]
        public void MissionTag_SeparatesPatrolSweepAndCapture()
        {
            Assert.Equal("SWEEP", DirectorExplain.MissionTag(MissionType.Cap, "standing:sweep"));
            Assert.Equal("DEF-PATROL", DirectorExplain.MissionTag(MissionType.Cap, "defend:base#0"));
            Assert.Equal("RECCE-PATROL", DirectorExplain.MissionTag(MissionType.Cap, "recce:factories"));
            Assert.Equal("PATROL", DirectorExplain.MissionTag(MissionType.Cap, "standing:cap"));
            Assert.Equal("CAPTURE", DirectorExplain.MissionTag(MissionType.Cap, "capture:airbase"));
            Assert.Equal("STRIKE", DirectorExplain.MissionTag(MissionType.Strike, "strike:1"));
        }
    }
}
