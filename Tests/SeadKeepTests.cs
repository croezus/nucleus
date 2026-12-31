using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>SP3: a bot whose SEAD package ended with ARADs left goes to other SEAD work before an air task.</summary>
    public class SeadKeepTests
    {
        private static readonly Capability Multi = new Capability { AaStores = 4, MedAaStores = 4, AaRange = 40000f, ArmStores = 2, ArmRange = 60000f, AgRange = 60000f };

        private static bool Fill(MissionType role, bool keep, out uint id)
        {
            var needs = new List<SlotNeed> { new SlotNeed(role, 1, 1) };
            var free = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(0, 0), Speed = 250f, Cap = Multi, KeepForSead = keep },
                new PlanCandidate { Id = 2, Pos = new XZ(-60000, 0), Speed = 250f, Cap = Multi },
            };
            var picks = new List<SlotPick>();
            bool ok = PackagePlanner.Fill(needs, free, new XZ(5000, 0), 0f, 30000f, picks, new List<SlotNeed>());
            id = picks.Count > 0 ? picks[0].Id : 0;
            return ok;
        }

        [Theory]
        [InlineData(MissionType.Intercept)]
        [InlineData(MissionType.Escort)]
        [InlineData(MissionType.Cap)]
        public void KeptForSead_IsNotTakenForAnAirTask(MissionType role)
        {
            Assert.True(Fill(role, false, out uint id));
            Assert.Equal(1u, id);
            Assert.True(Fill(role, true, out id));
            Assert.Equal(2u, id);
        }

        [Fact]
        public void KeptForSead_TakesTheNextRadar()
        {
            Assert.True(Fill(MissionType.Sead, true, out uint id));
            Assert.Equal(1u, id);
        }
    }
}
