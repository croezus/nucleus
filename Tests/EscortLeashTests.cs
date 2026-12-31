using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>EL1: an escort fights what threatens its ward or itself, and does not run off.</summary>
    public class EscortLeashTests
    {
        private static EscortLeashInput Push(float toSelf, float toWard, float selfToWard) => new EscortLeashInput
        {
            ToSelf = toSelf,
            HasWard = true,
            ToWard = toWard,
            SelfToWard = selfToWard,
            SelfDefence = 15000f,
            Tether = 30000f,
            NewFightLeash = EscortLeash.DefaultNewFightLeash,
            FightLeash = EscortLeash.DefaultFightLeash,
        };

        [Fact]
        public void TheBanditOf225IsRefused()
        {
            // 20261231_193724: a bandit at 29 km, the escort 18.3 km from its anchor.
            EscortLeashInput inp = Push(29000f, 28000f, 18300f);
            inp.WardClosure = 150f;
            Assert.False(EscortLeash.Allows(in inp));
            // Already 22.2 km away, and the second one.
            inp = Push(12000f, 19000f, 22200f);
            inp.Hot = true;
            Assert.False(EscortLeash.Allows(in inp));
        }

        [Theory]
        [InlineData(19000f, 0f, true)] // close to the ward, whatever its course
        [InlineData(25000f, 100f, true)] // farther, but on its way to it
        [InlineData(25000f, 0f, false)] // passes by
        [InlineData(25000f, -200f, false)] // flies away
        [InlineData(31000f, 300f, false)] // beyond the tether
        public void ThreatToTheWard(float toWard, float closure, bool allowed)
        {
            EscortLeashInput inp = Push(28000f, toWard, 5000f);
            inp.WardClosure = closure;
            Assert.Equal(allowed, EscortLeash.Allows(in inp));
        }

        [Fact]
        public void SelfDefence()
        {
            EscortLeashInput inp = Push(14000f, 27000f, 13000f);
            Assert.False(EscortLeash.Allows(in inp)); // near, but it minds its own business
            inp.Hot = true;
            Assert.True(EscortLeash.Allows(in inp));
            inp.ToSelf = 18000f;
            Assert.False(EscortLeash.Allows(in inp));
            inp.Attacks = true;
            Assert.True(EscortLeash.Allows(in inp));
        }

        [Fact]
        public void AFightGoesOnLongerThanANewOneStarts()
        {
            EscortLeashInput inp = Push(12000f, 15000f, 17000f);
            Assert.False(EscortLeash.Allows(in inp));
            inp.InFight = true;
            Assert.True(EscortLeash.Allows(in inp));
            inp.SelfToWard = 20500f;
            Assert.False(EscortLeash.Allows(in inp));
            inp.SupportsMissile = true;
            Assert.True(EscortLeash.Allows(in inp));
        }

        [Fact]
        public void ACloseBanditIsFoughtAnywhere()
        {
            EscortLeashInput inp = Push(7000f, 35000f, 30000f);
            inp.InFight = true;
            Assert.True(EscortLeash.Allows(in inp));
            inp.InFight = false;
            Assert.True(EscortLeash.Allows(in inp));
        }

        [Fact]
        public void IngressAsBefore()
        {
            EscortLeashInput inp = Push(14000f, 60000f, 60000f);
            inp.Ingress = true;
            Assert.True(EscortLeash.Allows(in inp));
            inp.ToSelf = 16000f;
            Assert.False(EscortLeash.Allows(in inp));
            inp.ToWard = 19000f;
            Assert.True(EscortLeash.Allows(in inp));
            inp.HasWard = false;
            Assert.False(EscortLeash.Allows(in inp));
        }

        [Fact]
        public void WithoutAWardNothingIsHeldBack()
        {
            EscortLeashInput inp = Push(40000f, 0f, 0f);
            inp.HasWard = false;
            Assert.True(EscortLeash.Allows(in inp));
        }
    }
}
