using System;
using System.Collections.Generic;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>QT1 (tracker #133): takeoffs from taxiways and from the middle of a runway.</summary>
    public class QuickTakeoffTests
    {
        private static TaxiPoint P(float x, float z) => new TaxiPoint(x, 0f, z);

        private static List<TaxiPoint> Road(params float[] xz)
        {
            var r = new List<TaxiPoint>();
            for (int i = 0; i < xz.Length; i += 2)
            {
                r.Add(P(xz[i], xz[i + 1]));
            }
            return r;
        }

        private static QuickStrips Load(float[][] roads, float[][] runways)
        {
            var rs = new List<IReadOnlyList<TaxiPoint>>();
            foreach (float[] f in roads)
            {
                var r = new List<TaxiPoint>();
                for (int i = 0; i < f.Length; i += 3)
                {
                    r.Add(new TaxiPoint(f[i], f[i + 1], f[i + 2]));
                }
                rs.Add(r);
            }
            var ws = new List<StripRunway>();
            foreach (float[] w in runways)
            {
                ws.Add(new StripRunway(new TaxiPoint(w[0], w[1], w[2]), new TaxiPoint(w[3], w[4], w[5]), w[6], true, true));
            }
            return new QuickStrips(rs, ws);
        }

        /// <summary>A runway to the north along x = 0, a parallel taxiway at x = 200 of 1000 m, joined at both ends; the hangar in its middle.</summary>
        private static QuickStrips Parallel(bool reversable = true) => new QuickStrips(
            new List<IReadOnlyList<TaxiPoint>>
            {
                Road(200, 0, 200, 500), Road(200, 503, 200, 1000), Road(200, 0, 0, 0), Road(200, 1000, 0, 1000), Road(260, 500, 200, 500),
            },
            new List<StripRunway> { new StripRunway(P(0, 0), P(0, 1000), 40f, true, reversable) });

        [Fact]
        public void TaxiwayStraight_FromTheHangar()
        {
            List<QuickStrip> s = Parallel().Find(P(260, 500), -1f, 0f, P(0, 0), 400f, true, 15f, 8, out bool longEnough);
            Assert.True(longEnough);
            Assert.NotEmpty(s);
            Assert.Equal(-1, s[0].Runway);
            Assert.InRange(s[0].TaxiMeters, 50f, 110f);
            Assert.InRange(Math.Abs(s[0].DirZ), 0.999f, 1f);
            Assert.InRange(s[0].Length, 425f, 520f);
            Assert.InRange(s[0].Saving, 63f, 64f); // 760 m to the runway, 60 to the taxiway
        }

        [Fact]
        public void TooShort_OrTooLittleSaved_IsNoStrip()
        {
            Assert.Empty(Parallel().Find(P(260, 500), -1f, 0f, P(0, 0), 1100f, true, 15f, 8, out bool longEnough));
            Assert.False(longEnough);
            Assert.Empty(Parallel().Find(P(260, 500), -1f, 0f, P(0, 0), 400f, true, 80f, 8, out longEnough));
            Assert.True(longEnough);
        }

        [Fact]
        public void Runway_OnlyWhenAllowed_AndInItsDirection()
        {
            // 980 m fits on the runway only (and on the taxiway from its ends).
            QuickStrips strips = new QuickStrips(
                new List<IReadOnlyList<TaxiPoint>> { Road(200, 400, 0, 400), Road(200, 400, 200, 0, 0, 0) },
                new List<StripRunway> { new StripRunway(P(0, 0), P(0, 1000), 40f, true, false) });
            List<QuickStrip> s = strips.Find(P(220, 400), -1f, 0f, P(0, 0), 450f, true, 15f, 8, out _);
            Assert.NotEmpty(s);
            Assert.All(s, x => Assert.Equal(0, x.Runway));
            Assert.All(s, x => Assert.True(x.DirZ > 0.99f && !x.Reverse));
            Assert.InRange(s[0].Length, 599f, 601f);
            Assert.InRange(s[0].Start.X, -0.1f, 0.1f);
            Assert.Empty(strips.Find(P(220, 400), -1f, 0f, P(0, 0), 450f, false, 15f, 8, out _));
        }

        [Fact]
        public void Bend_EndsTheStraight()
        {
            // 300 m straight, then a curve of 5° per 20 m.
            var xz = new List<float> { 0f, 0f, 0f, 300f };
            float x = 0f, z = 300f, h = 0f;
            for (int i = 0; i < 15; i++)
            {
                h += 5f * (float)Math.PI / 180f;
                x += 20f * (float)Math.Sin(h);
                z += 20f * (float)Math.Cos(h);
                xz.Add(x);
                xz.Add(z);
            }
            var strips = new QuickStrips(new List<IReadOnlyList<TaxiPoint>> { Road(xz.ToArray()) }, new List<StripRunway>());
            Assert.InRange(strips.LongestTaxiway, 300f, 400f);
        }

        [Fact]
        public void RouteThatStartsBehindTheTail_IsRefused()
        {
            var strips = new QuickStrips(new List<IReadOnlyList<TaxiPoint>> { Road(0, 0, 0, 600) }, new List<StripRunway>());
            List<QuickStrip> s = strips.Find(P(0, 590), 0f, 1f, P(0, 5000), 500f, true, 0f, 8, out _);
            Assert.Empty(s); // it stands at the north end with the nose north
            s = strips.Find(P(0, 590), 0f, -1f, P(0, 5000), 500f, true, 0f, 8, out _);
            Assert.NotEmpty(s);
            Assert.True(s[0].DirZ < -0.99f);
        }

        public static IEnumerable<object[]> Fields()
        {
            yield return new object[] { AirfieldFixtures.Airport3Roads, AirfieldFixtures.Airport3Runways, AirfieldFixtures.Airport3Hangars, 6 };
            yield return new object[] { AirfieldFixtures.AirbaseSwRoads, AirfieldFixtures.AirbaseSwRunways, AirfieldFixtures.AirbaseSwHangars, 9 };
            yield return new object[] { AirfieldFixtures.Airbase8Roads, AirfieldFixtures.Airbase8Runways, AirfieldFixtures.Airbase8Hangars, 0 };
        }

        /// <summary>Real airbases (the small Airbase8 has nothing to offer): how many hangars gain with 430 m; whatever is offered is straight, long enough and starts where the route ends.</summary>
        [Theory]
        [MemberData(nameof(Fields))]
        public void RealAirbases_OfferUsableStrips(float[][] roads, float[][] runways, float[] hangars, int expected)
        {
            QuickStrips strips = Load(roads, runways);
            int gained = 0;
            for (int i = 0; i < hangars.Length; i += 3)
            {
                var self = new TaxiPoint(hangars[i], hangars[i + 1], hangars[i + 2]);
                TaxiPoint usual = default;
                float near = float.MaxValue;
                foreach (float[] w in runways)
                {
                    foreach (TaxiPoint e in new[] { new TaxiPoint(w[0], w[1], w[2]), new TaxiPoint(w[3], w[4], w[5]) })
                    {
                        float d = (e.X - self.X) * (e.X - self.X) + (e.Z - self.Z) * (e.Z - self.Z);
                        if (d < near)
                        {
                            near = d;
                            usual = e;
                        }
                    }
                }
                bool any = false;
                for (int k = 0; k < 8; k++)
                {
                    float nx = (float)Math.Sin(k * Math.PI / 4), nz = (float)Math.Cos(k * Math.PI / 4);
                    foreach (QuickStrip s in strips.Find(self, nx, nz, usual, 430f, true, 15f, 6, out _))
                    {
                        any = true;
                        Assert.True(s.Length >= 430f && s.Saving >= 15f);
                        Assert.InRange(s.DirX * s.DirX + s.DirZ * s.DirZ, 0.999f, 1.001f);
                        TaxiPoint last = s.Route[s.Route.Count - 1];
                        QuickStrips.Project(last.X, last.Z, s.Start.X, s.Start.Z, s.DirX, s.DirZ, out float along, out float side);
                        Assert.InRange(along, 79f, 81f);
                        Assert.InRange(side, -0.1f, 0.1f);
                    }
                }
                gained += any ? 1 : 0;
            }
            Assert.Equal(expected, gained);
        }

        private static QuickStrips Airbase1() => Load(AirfieldFixtures.Airbase1Roads, AirfieldFixtures.Airbase1Runways);
        private static readonly TaxiPoint Airbase1Start = new TaxiPoint(-11176.5f, 583.4f, -30620.4f);

        /// <summary>Bookmark 6 of tracker #133: 435 m of taxiway straight out of the shelter, over two junctions; the search saw 154 m.</summary>
        [Fact]
        public void Straight_GoesOnOverAJunctionOfSeveralRoadEnds()
        {
            List<QuickStrip> s = Airbase1().Find(new TaxiPoint(-11018f, 583f, -30128f), -0.09f, -1f, Airbase1Start, 367f, true, 15f, 8, out _);
            Assert.NotEmpty(s);
            Assert.Equal(-1, s[0].Runway);
            Assert.InRange(s[0].Length, 400f, 440f);
            Assert.InRange(s[0].TaxiMeters, 0f, 60f);
            Assert.True(s[0].Saving > 40f);
        }

        /// <summary>Bookmark 9: 250 m from the runway start, and no taxiway straight long enough on the way. A queue does not change that.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        public void ShelterNextToTheRunway_HasNoStrip(int ahead)
        {
            Assert.Empty(Airbase1().Find(new TaxiPoint(-11319f, 583f, -30801f), 0.78f, 0.63f, Airbase1Start, 423f, true, 5f, 8, out bool longEnough, ahead));
            Assert.True(longEnough);
        }

        /// <summary>The wait behind those already on the way counts as saved, but only on a straight that begins before the end of their line.</summary>
        [Fact]
        public void Queue_CountsAsSaved_WhereItsEndIsNotInTheWay()
        {
            QuickStrips strips = Airbase1();
            var hangar = new TaxiPoint(-10894f, 583f, -30262f);
            Assert.Empty(strips.Find(hangar, -0.99f, 0.1f, Airbase1Start, 400f, true, 30f, 8, out _));
            List<QuickStrip> s = strips.Find(hangar, -0.99f, 0.1f, Airbase1Start, 400f, true, 30f, 8, out _, 2);
            Assert.NotEmpty(s);
            Assert.All(s, x => Assert.Equal(-1, x.Runway));
            Assert.Equal(2 * QuickStrips.QueueSeconds, s[0].Wait);
            Assert.InRange(s[0].Saving - s[0].Wait, 10f, 20f);
            Assert.Empty(strips.Find(hangar, -0.99f, 0.1f, Airbase1Start, 400f, true, 30f, 8, out _, 12)); // the line reaches back past it
        }

        /// <summary>The longest quick takeoffs flown so far, run / need: what is asked for stays 10 to 20 % above it.</summary>
        [Theory]
        [InlineData("KR-67 Ifrit", 0.76f)]
        [InlineData("T/A-30 Compass", 0.73f)]
        [InlineData("EW-25 Medusa", 0.51f)]
        public void FlownRuns_ShortenTheNeed_WithAMargin(string type, float flown)
        {
            Assert.InRange(TakeoffRun.Flown(type), 1.1f * flown, 1.2f * flown);
        }

        [Fact]
        public void TypesWithoutRoomOrData_KeepTheirNeed()
        {
            Assert.Equal(1f, TakeoffRun.Flown("FS-20 Vortex")); // flown 0.93
            Assert.Equal(1f, TakeoffRun.Flown("FS-12 Revoker")); // four cases
            Assert.Equal(1f, TakeoffRun.Flown("new"));
            Assert.Equal(1f, TakeoffRun.Flown(null));
        }

        [Fact]
        public void Traffic_OnTheStrip_Blocks()
        {
            Assert.True(QuickStrips.Blocks(300, 5, 0, 0, 20, 600)); // parked on it
            Assert.False(QuickStrips.Blocks(300, 40, 0, 0, 20, 600)); // beside it
            Assert.True(QuickStrips.Blocks(300, 60, 0, -8, 20, 600)); // drives across in a few seconds
            Assert.False(QuickStrips.Blocks(300, 60, 0, 8, 20, 600)); // drives away
            Assert.True(QuickStrips.Blocks(-900, 5, 60, 0, 20, 600)); // takes off or lands from behind
            Assert.True(QuickStrips.Blocks(2500, -5, -70, 0, 20, 600)); // comes from the other end
            Assert.False(QuickStrips.Blocks(-60, 5, 8, 0, 20, 600)); // the next one in the queue
            Assert.False(QuickStrips.Blocks(-12, 3, 0, 0, 20, 600)); // stands right behind
            Assert.False(QuickStrips.Blocks(2500, 5, 60, 0, 20, 600)); // is leaving
        }

        [Fact]
        public void Taxiing_HoldsBeforeTheStripInUse()
        {
            Assert.True(QuickStrips.MustHold(400, 35, -8, -1, 100, 20, 600));
            Assert.False(QuickStrips.MustHold(400, 5, -8, -1, 100, 20, 600)); // on it already: get off
            Assert.False(QuickStrips.MustHold(50, 35, -8, -1, 100, 20, 600)); // the roller has passed
            Assert.False(QuickStrips.MustHold(400, 35, 8, 1, 100, 20, 600)); // drives away from it
            Assert.False(QuickStrips.MustHold(400, 200, -8, -1, 100, 20, 600));
        }

        [Fact]
        public void Gap_OfCrossingAndParallelStrips()
        {
            Assert.Equal(0f, QuickStrips.Gap(P(0, 0), 0, 1, 500, P(-200, 250), 1, 0, 400));
            Assert.Equal(100f, QuickStrips.Gap(P(0, 0), 0, 1, 500, P(100, 100), 0, -1, 400), 3);
            Assert.Equal(200f, QuickStrips.Gap(P(0, 0), 0, 1, 500, P(0, 700), 0, 1, 400), 3);
        }

        /// <summary>The measured runs (90th percentile) at a usual load fit into what the model asks for.</summary>
        [Theory]
        [InlineData("FS-12 Revoker", 610f)]
        [InlineData("KR-67 Ifrit", 376f)]
        [InlineData("A-19 Brawler", 996f)]
        [InlineData("EW-25 Medusa", 256f)]
        public void NeededRun_CoversTheMeasuredOnes(string type, float measured)
        {
            float usual = TakeoffRun.Needed(type, 0.9f, 1.225f, 100f, 0.9f, 1f);
            Assert.InRange(usual, 1.1f * measured, 1.2f * measured);
            Assert.True(TakeoffRun.Needed(type, 1f, 1.225f, 100f, 0.9f, 1f) > 1.2f * usual);
            Assert.True(TakeoffRun.Needed(type, 0.9f, 1.0f, 100f, 0.9f, 1f) > 1.4f * usual);
            Assert.InRange(TakeoffRun.Needed(type, 0.5f, 1.225f, 100f, 0.9f, 1f), 0.74f * usual, 0.76f * usual);
        }

        /// <summary>The formula for types that were not measured, against two that were (thrust / weight at full load, takeoff speed of the game).</summary>
        [Fact]
        public void NeededRun_OfAnUnknownType()
        {
            Assert.InRange(TakeoffRun.Needed("new", 1f, 1.225f, 75f, 0.93f, 1f), 376f, 700f); // Ifrit
            Assert.InRange(TakeoffRun.Needed("new", 1f, 1.225f, 80f, 0.49f, 1f), 880f, 1500f); // Alkyon
            Assert.True(float.IsNaN(TakeoffRun.Needed("new", 1f, 1.225f, 80f, float.NaN, 1f)));
        }

        /// <summary>The player's takeoffs of 20261226_120338 (FS-12 318 and 280 m, FS-20 150 m) fit into what a light jet is given.</summary>
        [Fact]
        public void EarlyPull_LikeThePlayer_ButNotForLongAirframes()
        {
            PullLaw fs12 = TakeoffRun.Pull(100f, false, 0.9f, 9f);
            Assert.InRange(fs12.Speed, 41f, 46f);
            Assert.InRange(fs12.Pitch, 18f, 24f);
            Assert.InRange(TakeoffRun.Needed("FS-12 Revoker", 0.9f, 1.225f, 100f, 0.9f, fs12.RunShare), 1.5f * 318f, 1.8f * 318f);
            PullLaw vortex = TakeoffRun.Pull(35f, true, 0.86f, 9f);
            Assert.InRange(vortex.Speed, 15f, 24.5f);
            Assert.InRange(TakeoffRun.Needed("FS-20 Vortex", 0.9f, 1.225f, 35f, 0.86f, vortex.RunShare), 1.5f * 150f, 2f * 150f);
            PullLaw heavy = TakeoffRun.Pull(80f, false, 0.6f, 25f);
            Assert.Equal(56f, heavy.Speed, 3);
            Assert.Equal(TakeoffRun.VanillaPitch, heavy.Pitch);
            Assert.Equal(1f, heavy.RunShare);
        }

        /// <summary>Three road ends in one place sent the search round in a circle for ever.</summary>
        [Fact]
        public void RoadEndsInOnePlace_DoNotLoop()
        {
            var strips = new QuickStrips(new List<IReadOnlyList<TaxiPoint>>
            {
                Road(0, 0, 0, 200), Road(0, 200, 0, 500), Road(0, 200, 100, 200), Road(0, 200, -100, 200), Road(0, 200, 0, 200),
            }, new List<StripRunway>());
            Assert.InRange(strips.LongestTaxiway, 499f, 501f);
        }
    }
}
