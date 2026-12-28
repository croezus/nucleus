using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V42: from above and beside a low target: the turn to him and the push at him must not cancel (bank 57 deg, nose level for 20 s).</summary>
    public class LowApproachTests
    {
        [Theory]
        [InlineData(230f, -200f, 20f)]
        [InlineData(230f, 200f, -20f)]
        [InlineData(400f, -200f, 75f)]
        [InlineData(400f, 200f, -75f)]
        [InlineData(400f, 0f, 0f)]
        public void TheNoseComesDownToALowTarget(float higher, float side, float roll)
        {
            var d = LowChaseSim.Start(new Vec3(side, 60f + higher, -700f), new Vec3(0f, 0f, 235f), roll);
            d.Path = t => new Vec3(0f, 60f, 215f * t);
            d.Run(25f);
            Assert.True(d.NoseOn >= 0.4f * d.Seconds, $"nose within 5 deg {d.NoseOn:0.0} of {d.Seconds:0} s");
            Assert.True(d.LowestAgl > 25f, $"lowest {d.LowestAgl:0} m");
        }
    }
}
