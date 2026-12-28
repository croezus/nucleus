using System;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Net;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Code audit group 8: network and debug UI.</summary>
    public class NetDebugUiFixesTests
    {
        [Theory]
        [InlineData(900f, 6f / 40f)] // the whole map at the highest zoom
        [InlineData(900f, 2f)]
        [InlineData(50f, 6f)]
        public void DashedLine_ReachesItsEnd_WithinTheDashLimit(float length, float wanted)
        {
            float dash = DashPattern.DashFor(length, wanted);
            float stride = dash * DashPattern.StrideFactor;
            int count = 0;
            float end = 0f;
            for (float d = 0f; d < length && count < DashPattern.MaxDashes; d += stride)
            {
                end = Math.Min(length, d + dash);
                count++;
            }
            Assert.True(length - end < stride, "ends at " + end + " of " + length);
        }

        [Fact]
        public void DashedLine_KeepsTheWantedDash_WhenItFits()
        {
            Assert.Equal(6f, DashPattern.DashFor(50f, 6f));
        }

        [Fact]
        public void Hello_IsSentOnce_UntilTheServerWelcomes()
        {
            Assert.True(PeerPolicy.HelloDue(sent: false, welcomed: false, now: 0f, nextRepeat: 0f));
            Assert.False(PeerPolicy.HelloDue(sent: true, welcomed: false, now: 1000f, nextRepeat: 4f));
        }

        [Fact]
        public void Hello_IsRepeated_ToAServerThatWelcomedUs()
        {
            Assert.False(PeerPolicy.HelloDue(sent: true, welcomed: true, now: 3.9f, nextRepeat: 4f));
            Assert.True(PeerPolicy.HelloDue(sent: true, welcomed: true, now: 4f, nextRepeat: 4f));
            Assert.True(PeerPolicy.HelloRepeatSeconds < 5f, "must stay below the lowest Net.HelloTimeoutSeconds");
        }

        [Fact]
        public void Commands_AreLimitedToABurst_ThenRefill()
        {
            var limit = new CommandLimiter();
            for (int i = 0; i < CommandLimiter.Burst; i++)
            {
                Assert.True(limit.TryTake(100f, out _));
            }
            Assert.False(limit.TryTake(100f, out float wait));
            Assert.Equal(CommandLimiter.RefillSeconds, wait, 3);
            Assert.False(limit.TryTake(105f, out wait));
            Assert.Equal(5f, wait, 3);
            Assert.True(limit.TryTake(110.1f, out _));
            Assert.False(limit.TryTake(110.2f, out _));
        }

        [Fact]
        public void CommandRefusal_IsReportedOncePerSecond()
        {
            var limit = new CommandLimiter();
            Assert.True(limit.TakeNotice(10f));
            Assert.False(limit.TakeNotice(10.5f));
            Assert.True(limit.TakeNotice(11f));
        }
    }
}
