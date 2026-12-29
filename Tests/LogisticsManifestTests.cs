using System.Collections.Generic;
using System.Linq;
using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Mixed loads, on the sizes and masses of the game's real vehicles and bays (0.35).</summary>
    public class LogisticsManifestTests
    {
        /// <summary>One bay packed in rows; enough for boxes of about the same length.</summary>
        private sealed class Bay : ICargoSpace
        {
            private readonly float _w, _h, _l, _mass;
            private List<(float length, float width)> _rows = new List<(float, float)>();
            private float _used;

            public Bay(float w, float h, float l, float mass)
            {
                _w = w;
                _h = h;
                _l = l;
                _mass = mass;
            }

            public float Capacity => _mass;

            public bool TryAdd(in CargoOption o, int index)
            {
                if (o.Height > _h || _used + o.Mass > _mass)
                {
                    return false;
                }
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (o.Length <= _rows[i].length && o.Width <= _w - _rows[i].width)
                    {
                        _rows[i] = (_rows[i].length, _rows[i].width + o.Width);
                        _used += o.Mass;
                        return true;
                    }
                }
                if (o.Width > _w || _rows.Sum(r => r.length) + o.Length > _l)
                {
                    return false;
                }
                _rows.Add((o.Length, o.Width));
                _used += o.Mass;
                return true;
            }

            public object Save() => (_rows.ToList(), _used);

            public void Restore(object saved)
            {
                (_rows, _used) = ((List<(float, float)>, float))saved;
            }
        }

        private static Bay Mercator() => new Bay(7f, 4.5f, 20.5f, 130000f);

        private static Bay Tarantula() => new Bay(3.5f, 4f, 12f, 20000f);

        private static CargoOption V(string name, CargoKind kind, AdRole roles, float l, float w, float h, float mass, float value,
            float air = 0f, float missile = 0f, bool chute = false, bool needsRadar = false, bool filler = false, float range = 0f,
            float capture = 0f, bool mobile = true)
        {
            return new CargoOption
            {
                Name = name, Kind = kind, Roles = roles, Length = l, Width = w, Height = h, Mass = mass, Value = value, AntiAir = air,
                AntiMissile = missile, Airdroppable = chute, NeedsRadar = needsRadar, SalvoFiller = filler, Range = range,
                CaptureStrength = capture, Mobile = mobile, Stock = 4,
            };
        }

        private static readonly List<CargoOption> Depot = new List<CargoOption>
        {
            V("AFV6 AA", CargoKind.AirDefence, AdRole.Mid, 7.2f, 3.1f, 2.5f, 20000f, 1.8f, 0.63f, 0.62f, chute: true, filler: true, capture: 3f),
            V("LCV25 AA", CargoKind.AirDefence, AdRole.Mid, 5.5f, 2.4f, 2.6f, 5100f, 0.4f, 0.5f, 0.25f, chute: true, filler: true, capture: 3f),
            V("Hexhound SAM", CargoKind.AirDefence, AdRole.Intercept, 2.7f, 1.6f, 1.2f, 3500f, 1.5f, 0.5f, 0.25f, chute: true, filler: true),
            V("MSV LADS", CargoKind.AirDefence, AdRole.Intercept, 10.1f, 2.7f, 4.1f, 15000f, 20f, 0f, 1f),
            V("MSV CRAM", CargoKind.AirDefence, AdRole.Intercept, 10.1f, 2.7f, 5f, 15000f, 20f, 1f, 1f),
            V("Boltstrike", CargoKind.AirDefence, AdRole.Mid | AdRole.Long, 8.6f, 3.8f, 4.2f, 40000f, 12.5f, 1f, 1f),
            V("MSV Stratolance", CargoKind.AirDefence, AdRole.Long, 10.1f, 2.7f, 3.4f, 18000f, 13.4f, 1f, 1f, needsRadar: true),
            V("HLT Stratolance", CargoKind.AirDefence, AdRole.Long, 10.1f, 2.7f, 7.9f, 18000f, 12.5f, 1f, 1f, needsRadar: true, mobile: false),
            V("MSV Radar", CargoKind.Radar, AdRole.Radar, 10.1f, 2.7f, 4.1f, 20000f, 20f),
            V("MSV MLRS", CargoKind.Artillery, AdRole.None, 10.1f, 2.7f, 3.4f, 22000f, 11f, range: 30000f),
            V("Mobile Artillery", CargoKind.Artillery, AdRole.None, 10.1f, 2.7f, 3f, 28000f, 14f, range: 40000f),
            V("Jackknife", CargoKind.Repair, AdRole.None, 4.2f, 1.7f, 1.6f, 6000f, 2f, chute: true),
            V("Munitions Container", CargoKind.LandSupply, AdRole.None, 6f, 2.4f, 2.4f, 10000f, 1f, chute: true, mobile: false),
            V("Small Pallet", CargoKind.LandSupply, AdRole.None, 1.5f, 1.5f, 1.2f, 1500f, 0.2f, chute: true, mobile: false),
            V("AFV6 APC", CargoKind.Armor, AdRole.None, 7.2f, 3.1f, 2.5f, 18000f, 1.2f, chute: true, capture: 12f),
            V("AFV6 IFV", CargoKind.Armor, AdRole.None, 7.2f, 3.1f, 2.5f, 20000f, 1.5f, chute: true, capture: 9f),
            V("LCV25 AT", CargoKind.Armor, AdRole.None, 5.5f, 2.4f, 2.6f, 5100f, 0.4f, chute: true, capture: 3f),
        };

        private static string[] Load(CargoRequest r, Bay bay, System.Func<CargoOption, bool> allowed = null)
        {
            var plan = new CargoPlan();
            return CargoManifest.Build(in r, Depot, bay, allowed, plan) ? plan.Items.Select(i => Depot[i].Name).ToArray() : new string[0];
        }

        [Fact]
        public void Scenario_BarrenBase_TarantulaBringsAfv6Aa()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.AirDefence, Count = 1, Extras = true, Missing = new AdCounts { Intercept = 1, Mid = 1 }, AmmoMissing = true,
            };
            Assert.Equal(new[] { "AFV6 AA" }, Load(r, Tarantula()));
        }

        [Fact]
        public void Scenario_NotableBase_MercatorBringsLaserBoltstrikeAndMlrs()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.AirDefence, Role = AdRole.Intercept, Count = 1, Extras = true,
                Missing = new AdCounts { Intercept = 2, Mid = 1, Long = 1 }, WantArtillery = true, MinRange = 20000f, SalvoFillers = 1,
            };
            string[] load = Load(r, Mercator());
            Assert.Equal(new[] { "MSV LADS", "Boltstrike", "MSV MLRS", "Hexhound SAM" }, load.Take(4).ToArray());
            Assert.DoesNotContain("MSV Radar", load);
        }

        /// <summary>Tracker #60: the airbase lacked two vehicles against aircraft and got two lasers that cannot fire at them.</summary>
        [Fact]
        public void MissingMid_IsNeverFilledWithLasers()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.Repair, Count = 2, Extras = true, Missing = new AdCounts { Mid = 2 }, AmmoMissing = true, SalvoFillers = 1,
            };
            string[] load = Load(r, Mercator());
            Assert.DoesNotContain("MSV LADS", load);
            Assert.Equal(2, load.Count(n => n == "AFV6 AA" || n == "Boltstrike" || n == "LCV25 AA"));
        }

        [Fact]
        public void SecondInterceptor_IsAnotherType_UnlessThereIsNone()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.AirDefence, Role = AdRole.Intercept, Count = 1, Extras = true, Missing = new AdCounts { Intercept = 2 },
            };
            Assert.Equal(new[] { "MSV LADS", "Hexhound SAM" }, Load(r, Mercator())); // the CRAM is too high for the bay
            Assert.Equal(new[] { "MSV LADS", "MSV CRAM" }, Load(r, new Bay(7f, 6f, 20.5f, 130000f)));
            Assert.Equal(new[] { "MSV LADS", "MSV LADS" }, Load(r, Mercator(), o => o.Name == "MSV LADS"));
        }

        [Fact]
        public void CheapLaunchers_MayRepeat()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.AirDefence, Role = AdRole.Mid, Count = 1, Extras = true, Missing = new AdCounts { Mid = 2 },
            };
            Assert.Equal(new[] { "AFV6 AA", "AFV6 AA" }, Load(r, Mercator(), o => o.Airdroppable));
        }

        [Fact]
        public void Airdrop_TakesOnlyCargoWithParachutes()
        {
            var r = new CargoRequest
            {
                Kind = CargoKind.AirDefence, Role = AdRole.Intercept, Count = 1, Extras = true, AmmoMissing = true, RepairMissing = true,
                Missing = new AdCounts { Intercept = 1, Mid = 1, Long = 1 },
            };
            string[] load = Load(r, Mercator(), o => o.Airdroppable);
            Assert.Equal(new[] { "Hexhound SAM", "Munitions Container", "AFV6 AA", "Jackknife" }, load);
        }

        [Fact]
        public void LauncherNeverFliesWithoutARadar()
        {
            var r = new CargoRequest { Kind = CargoKind.AirDefence, Role = AdRole.Long, Count = 1, Missing = new AdCounts { Long = 1 } };
            // The Tarantula takes a Stratolance (18 t) but not the radar with it, and the Boltstrike is too heavy.
            Assert.Empty(Load(r, Tarantula()));
            r.RadarPresent = true;
            Assert.Equal(new[] { "MSV Stratolance" }, Load(r, Tarantula()));
        }

        [Fact]
        public void Upgrade_AndMissingStock()
        {
            var r = new CargoRequest { Kind = CargoKind.AirDefence, Role = AdRole.Long, Upgrade = true, Count = 1 };
            Assert.Equal(new[] { "MSV Stratolance", "MSV Radar" }, Load(r, Mercator()));
            Assert.Empty(Load(r, Mercator(), o => o.Kind != CargoKind.Radar));
        }

        [Fact]
        public void Capture_NeedsEnoughStrength()
        {
            var r = new CargoRequest { Kind = CargoKind.Armor, Count = 4, MinCaptureStrength = 12f };
            Assert.Equal(new[] { "AFV6 APC" }, Load(r, Tarantula()));
            r.MinCaptureStrength = 24f;
            Assert.Empty(Load(r, Tarantula()));
        }

        /// <summary>Tracker #129: the lightest load that is strong enough, vehicles that defend themselves first.</summary>
        [Theory]
        [InlineData(1f, "LCV25 AA")]
        [InlineData(3f, "LCV25 AA")]
        [InlineData(6f, "LCV25 AA+LCV25 AT")]
        [InlineData(9f, "AFV6 IFV")]
        [InlineData(12f, "AFV6 APC")]
        public void Capture_TakesTheLightestLoadThatIsEnough(float strength, string expected)
        {
            var r = new CargoRequest { Kind = CargoKind.Armor, Count = 3, MinCaptureStrength = strength };
            Assert.Equal(expected, string.Join("+", Load(r, Tarantula())));
        }

        [Fact]
        public void Capture_TakesTheNextLoad_WhenTheStockIsEmpty()
        {
            var r = new CargoRequest { Kind = CargoKind.Armor, Count = 3, MinCaptureStrength = 6f };
            Assert.Equal(new[] { "AFV6 IFV" }, Load(r, Tarantula(), o => o.Name != "LCV25 AT" && o.Name != "LCV25 AA"));
            Assert.Equal(new[] { "AFV6 APC" }, Load(r, Tarantula(), o => o.Name == "AFV6 APC"));
            Assert.Empty(Load(r, Tarantula(), o => o.CaptureStrength <= 0f));
        }

        /// <summary>Tracker #79: a repair flight to an airbase without gaps; the bay is 20.5 m long and carries 130 t.</summary>
        private static CargoRequest RepairFlight() => new CargoRequest
        {
            Kind = CargoKind.Repair, Count = 1, Extras = true, FillBay = true, RadarPresent = false,
        };

        private static bool IsHeavy(string n) => n == "Boltstrike" || n == "MSV LADS" || n == "MSV Stratolance" || n == "MSV CRAM";

        [Fact]
        public void FullBay_TakesHeavyAirDefenceOfDifferentTypes_WithoutAnyGap()
        {
            string[] load = Load(RepairFlight(), Mercator());
            Assert.Equal("Jackknife", load[0]);
            Assert.Contains("Boltstrike", load);
            Assert.True(load.Where(IsHeavy).Distinct().Count() >= 2, string.Join("+", load));
        }

        [Fact]
        public void FullBay_ByParachute_IsFilledWithWhatCanBeDropped()
        {
            string[] load = Load(RepairFlight(), Mercator(), o => o.Airdroppable);
            Assert.True(load.Count(n => n == "AFV6 AA" || n == "Hexhound SAM" || n == "LCV25 AA") >= 4, string.Join("+", load));
            Assert.True(load.Length <= 8);
        }

        [Fact]
        public void FullBay_KeepsAnAirdropAnAirdrop()
        {
            CargoRequest r = RepairFlight();
            r.FillKeepsAirdrop = true;
            string[] load = Load(r, Mercator());
            Assert.True(load.Length >= 5);
            Assert.DoesNotContain(load, IsHeavy);

            r.Kind = CargoKind.Radar; // has to land anyway
            Assert.Contains(Load(r, Mercator()), IsHeavy);
        }

        [Fact]
        public void FullBay_NeverTakesALauncherWithoutARadar()
        {
            string[] load = Load(RepairFlight(), Mercator(), o => o.Name != "Boltstrike" && o.Name != "MSV LADS");
            Assert.Contains("MSV Stratolance", load);
            Assert.Contains("MSV Radar", load);
            Assert.DoesNotContain("MSV Stratolance", Load(RepairFlight(), Mercator(), o => o.Kind != CargoKind.Radar));
        }

        [Fact]
        public void FullBay_LeavesTwoOfEachTypeInStock()
        {
            string[] load = Load(RepairFlight(), new Bay(20f, 6f, 60f, 900000f), o => o.Name == "Jackknife" || o.Name == "Boltstrike");
            Assert.Equal(2, load.Count(n => n == "Boltstrike")); // four in stock
        }

        [Fact]
        public void FullBay_DoesNotChangeTheValueOfTheLoad()
        {
            var full = new CargoPlan();
            var bare = new CargoPlan();
            CargoRequest r = RepairFlight();
            Assert.True(CargoManifest.Build(in r, Depot, Mercator(), null, full));
            r.FillBay = false;
            Assert.True(CargoManifest.Build(in r, Depot, Mercator(), null, bare));
            Assert.Equal(new[] { "Jackknife" }, bare.Items.Select(i => Depot[i].Name).ToArray());
            Assert.Equal(bare.Value, full.Value);
        }
    }
}
