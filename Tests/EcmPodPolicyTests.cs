using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #70: the pylon that gives way to the ECM pod.</summary>
    public class EcmPodPolicyTests
    {
        private static readonly object Irm = new object();
        private static readonly object Irm2 = new object();
        private static readonly object Agm = new object();
        private static readonly object Gunpod = new object();

        private static EcmPylon Aa(object weapon, bool pod = true) => new EcmPylon { TakesPod = pod, AirToAir = true, Weapon = weapon };
        private static EcmPylon Ag(object weapon, bool pod = true) => new EcmPylon { TakesPod = pod, Weapon = weapon };
        private static EcmPylon None(bool pod = true) => new EcmPylon { TakesPod = pod, Empty = true };
        private static EcmPylon Cargo(bool pod = false) => new EcmPylon { TakesPod = pod, Fixed = true, Weapon = new object() };

        [Fact]
        public void EmptyPylonIsTakenFirst()
        {
            Assert.Equal(1, EcmPodPolicy.PickPylon(new[] { Aa(Irm), None(), Aa(Irm) }));
        }

        [Fact]
        public void EmptyPylonThatCannotCarryThePodIsIgnored()
        {
            Assert.Equal(0, EcmPodPolicy.PickPylon(new[] { Aa(Irm), None(pod: false) }));
        }

        [Fact]
        public void TransportWithTwoMissilePylonsKeepsOne()
        {
            Assert.Equal(2, EcmPodPolicy.PickPylon(new[] { Cargo(), Aa(Irm), Aa(Irm) }));
        }

        [Fact]
        public void DuplicateGroundWeaponGoesBeforeTheOnlyAirToAir()
        {
            Assert.Equal(1, EcmPodPolicy.PickPylon(new[] { Ag(Agm, pod: false), Ag(Agm), Aa(Irm) }));
        }

        [Fact]
        public void AnotherAirToAirMissileCountsAsSpare()
        {
            Assert.Equal(1, EcmPodPolicy.PickPylon(new[] { Ag(Gunpod), Aa(Irm), Aa(Irm2, pod: false) }));
        }

        [Fact]
        public void SingleGunpodGoesBeforeTheLastAirToAir()
        {
            Assert.Equal(0, EcmPodPolicy.PickPylon(new[] { Ag(Gunpod), Aa(Irm) }));
        }

        [Fact]
        public void LastAirToAirGoesWhenNothingElseCan()
        {
            Assert.Equal(1, EcmPodPolicy.PickPylon(new[] { Ag(Agm, pod: false), Aa(Irm) }));
        }

        [Fact]
        public void CargoIsNeverReplaced()
        {
            Assert.Equal(-1, EcmPodPolicy.PickPylon(new[] { Cargo(pod: true), Aa(Irm, pod: false) }));
            Assert.Equal(-1, EcmPodPolicy.PickPylon(new EcmPylon[0]));
        }
    }
}
