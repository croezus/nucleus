using Nucleus.Pure.Dev;
using Xunit;

namespace Nucleus.Tests
{
    public class DevArgsTests
    {
        [Fact]
        public void NoArgumentsMeansNoDevMode()
        {
            DevArgs d = DevArgs.Parse(new[] { "NuclearOption.exe", "-batchmode", "-autoHost", "-mission", "NUC_Intercept" });
            Assert.False(d.Any);
            Assert.Empty(d.Errors);
        }

        [Fact]
        public void ParsesAllArguments()
        {
            DevArgs d = DevArgs.Parse(new[]
            {
                "x.exe", "-nucleusSet", "Knowledge.C2.Enabled=false", "-NUCLEUSSET", "Tactics.Enabled = true",
                "-nucleusTimeScale", "4", "-nucleusQuitAfter", "300", "-nucleusQuitWhenDecided", "20", "-nucleusAiLimit", "16",
            });
            Assert.Empty(d.Errors);
            Assert.Equal(2, d.Sets.Count);
            Assert.Equal("Knowledge.C2", d.Sets[0].Section);
            Assert.Equal("Enabled", d.Sets[0].Key);
            Assert.Equal("false", d.Sets[0].Value);
            Assert.Equal("Tactics", d.Sets[1].Section);
            Assert.Equal("true", d.Sets[1].Value);
            Assert.Equal(4f, d.TimeScale);
            Assert.Equal(300f, d.QuitAfter);
            Assert.Equal(20f, d.QuitWhenDecided);
            Assert.Equal(16, d.AiLimit);
        }

        [Fact]
        public void ParsesDamage()
        {
            DevArgs d = DevArgs.Parse(new[] { "-nucleusDamage", "B_Damaged_1@10", "-nucleusDamage", "B@x" });
            Assert.True(d.Any);
            Assert.Equal("B_Damaged_1", Assert.Single(d.Damages).Key);
            Assert.Equal(10f, d.Damages[0].Value);
            Assert.Empty(d.Ejects);
            Assert.Contains("-nucleusDamage", Assert.Single(d.Errors));
        }

        [Theory]
        [InlineData("NoDot=1")]
        [InlineData("Section.=1")]
        [InlineData("Section.Key")]
        [InlineData("=1")]
        public void RejectsMalformedOverrides(string text)
        {
            DevArgs d = DevArgs.Parse(new[] { "-nucleusSet", text });
            Assert.Empty(d.Sets);
            Assert.Single(d.Errors);
        }

        [Fact]
        public void RejectsOutOfRangeNumbersAndUnknownNames()
        {
            DevArgs d = DevArgs.Parse(new[] { "-nucleusTimeScale", "100", "-nucleusQuitAfter", "abc", "-nucleusFoo" });
            Assert.False(d.Any);
            Assert.Equal(3, d.Errors.Count);
        }

        [Fact]
        public void QuitAfterFixedTime()
        {
            var q = new QuitRule(300f, 0f);
            Assert.False(q.Update(299f, 2));
            Assert.True(q.Update(300f, 2));
        }

        [Fact]
        public void QuitWhenDone()
        {
            DevArgs d = DevArgs.Parse(new[] { "-nucleusQuitWhenDone", "30" });
            Assert.Equal(30f, d.QuitWhenDone);
            var q = new QuitRule(900f, 0f, 30f);
            Assert.False(q.Update(100f, 2));
            q.Done(120f, "captured X");
            q.Done(125f, "later");
            Assert.False(q.Update(149f, 2));
            Assert.True(q.Update(150f, 2));
            Assert.Contains("captured X", q.Reason);
            var off = new QuitRule(900f, 0f);
            off.Done(10f, "ignored");
            Assert.False(off.Update(500f, 2));
        }

        [Fact]
        public void QuitWhenDecidedNeedsAContestFirst()
        {
            var q = new QuitRule(0f, 20f);
            Assert.False(q.Update(1f, 1));   // only one side spawned so far
            Assert.False(q.Update(100f, 1));
            Assert.False(q.Update(101f, 2)); // both sides up
            Assert.False(q.Update(150f, 1)); // decided at 150
            Assert.False(q.Update(160f, 2)); // a respawn: contested again
            Assert.False(q.Update(170f, 1)); // decided at 170
            Assert.False(q.Update(189f, 1));
            Assert.True(q.Update(190f, 0));
            Assert.Contains("no bots left", q.Reason);
        }
    }
}
