using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V57: nozzles a little down in a slow hard turn of the Vortex and the Vagrant, and back before they cost the speed (V24).</summary>
    public sealed class NozzleFightTests
    {
        private static NozzleFightInput In(float speed = 120f, float pitch = -1f, float swivel = 90f) => new NozzleFightInput
        {
            SwivelLimitDeg = swivel, MaxSpeed = 139f, Speed = speed, CornerSpeed = 170f, RadarAlt = 1500f, MinAlt = 60f, PitchStick = pitch, AlphaDeg = 15f, Skill = 3f, Dt = 0.02f,
        };

        /// <summary>Largest and last angle after some seconds.</summary>
        private static (float most, float last, float open) Fly(NozzleFightInput i, float seconds, ref TvcState st)
        {
            float most = 0f, last = 0f, open = 0f;
            for (float t = 0f; t < seconds; t += i.Dt)
            {
                last = (1f - TvcController.StepFight(in i, ref st)) * i.SwivelLimitDeg;
                most = System.Math.Max(most, last);
                open += last > 5f ? i.Dt : 0f;
            }
            return (most, last, open);
        }

        [Theory]
        [InlineData(90f)]
        [InlineData(110f)]
        public void ALittleDownWithThePull(float swivel)
        {
            var st = new TvcState();
            Assert.InRange(Fly(In(swivel: swivel), 1.5f, ref st).most, 25f, 30.1f);
            st = new TvcState();
            NozzleFightInput weak = In(swivel: swivel);
            weak.Skill = 0f;
            Assert.InRange(Fly(weak, 1.5f, ref st).most, 8f, 16f);
            st = new TvcState();
            float half = Fly(In(pitch: -0.6f, swivel: swivel), 1.5f, ref st).most;
            Assert.InRange(half, 8f, 22f);
            st = new TvcState();
            NozzleFightInput shot = In(swivel: swivel);
            shot.Deep = true;
            Assert.InRange(Fly(shot, 1.5f, ref st).most, 40f, 45.1f);
        }

        [Fact]
        public void ShortAndWithAPause()
        {
            var st = new TvcState();
            var r = Fly(In(), 10f, ref st);
            Assert.InRange(r.open, 4f, 6.5f); // twice 2.5 s, not all the time
        }

        [Fact]
        public void ForwardWhenItWouldCostTheSpeed()
        {
            void Forward(NozzleFightInput i)
            {
                var st = new TvcState { Initialized = true, CustomAxis1 = 0.67f };
                Assert.True(Fly(i, 1f, ref st).last < 0.1f);
            }
            Forward(In(speed: 80f));                // under half of corner speed
            Forward(In(speed: 150f));               // the game turns them back there itself
            Forward(In(pitch: 0f));
            NozzleFightInput x = In();
            x.AlphaDeg = 28f;                       // 140524: 119 -> 26 m/s
            Forward(x);
            x = In();
            x.WantSpeed = true;
            Forward(x);
        }

        [Fact]
        public void ReverseOnlyWhereThereIsOneAndHeightForIt()
        {
            NozzleFightInput i = In(speed: 95f, swivel: 110f);
            i.Reverse = true;
            i.MaxReverseSpeed = 100f;
            var st = new TvcState();
            Assert.True(Fly(i, 1.5f, ref st).most > 100f);
            i.RadarAlt = 150f;
            st = new TvcState();
            Assert.True(Fly(i, 1.5f, ref st).most < 46f);
            i.RadarAlt = 1500f;
            i.MaxReverseSpeed = 0f; // Vortex
            st = new TvcState();
            Assert.True(Fly(i, 1.5f, ref st).most < 46f);
        }
    }
}
