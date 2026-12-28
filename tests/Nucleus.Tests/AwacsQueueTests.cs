using System.Collections.Generic;
using System.Linq;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>AW3: an AWACS station nobody flies is the first request to get an aircraft; a relief waits its turn.</summary>
    public class AwacsQueueTests
    {
        private static MissionRequest Add(RequestQueue q, MissionType type, string task, float priority, RequestSource source)
            => q.Upsert(type, 0, task, new XZ(0, 0), priority, source, 0.0, out _, matchByTaskId: true);

        private static List<int> Order(RequestQueue q, double now)
        {
            var list = new List<MissionRequest>();
            q.Ordered(now, list);
            return list.Select(r => r.Id).ToList();
        }

        [Fact]
        public void EmptyStationGoesBeforeInterceptsObjectivesAndOldStrikes()
        {
            var q = new RequestQueue();
            Add(q, MissionType.Intercept, "intercept:1", 300f, RequestSource.Director);
            Add(q, MissionType.Strike, "objective", 300f, RequestSource.Editor);
            Add(q, MissionType.Strike, "strike:worthy", 900f, RequestSource.Director);
            MissionRequest awacs = Add(q, MissionType.Awacs, "support:awacs", 180f, RequestSource.Director);
            awacs.EmptyStation = true;
            Assert.Equal(awacs.Id, Order(q, 3000.0)[0]);
        }

        [Fact]
        public void ReliefOfAMannedStationWaitsBehindIntercepts()
        {
            var q = new RequestQueue();
            MissionRequest awacs = Add(q, MissionType.Awacs, "support:awacs2", 180f, RequestSource.Director);
            MissionRequest intercept = Add(q, MissionType.Intercept, "intercept:1", 50f, RequestSource.Director);
            Assert.Equal(new[] { intercept.Id, awacs.Id }, Order(q, 0.0));
        }
    }
}
