using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    /// <summary>A vehicle or container that a transport could carry.</summary>
    public struct CargoOption
    {
        public string Name;
        public CargoKind Kind;
        public AdRole Roles;
        public bool NeedsRadar;
        public bool SalvoFiller;
        /// <summary>Drives by itself. Containers and trailers stay where they are unloaded.</summary>
        public bool Mobile;
        public bool Airdroppable;
        public float Mass;
        public float Width;
        public float Length;
        public float Height;
        public float AntiAir;
        public float AntiMissile;
        public float Value;
        public float Range;
        public float CaptureStrength;
        public int Stock;
    }

    /// <summary>What a flight should bring: the need itself and, with <see cref="Extras"/>, what else the airbase lacks.</summary>
    public struct CargoRequest
    {
        public CargoKind Kind;
        /// <summary>Air-defence role wanted; none = the best all-round vehicle (an airbase without any).</summary>
        public AdRole Role;
        public int Count;
        public bool Upgrade;
        public bool Extras;
        public AdCounts Missing;
        /// <summary>A radar that serves launchers already stands at the target.</summary>
        public bool RadarPresent;
        public bool AmmoMissing;
        public bool RepairMissing;
        public bool WantArtillery;
        public float MinRange;
        public int SalvoFillers;
        public float MinCaptureStrength;
        /// <summary>Fill the space that is left with air defence, whether the airbase lacks any or not.</summary>
        public bool FillBay;
        /// <summary>A load that can be dropped so far stays one: the filling has parachutes too.</summary>
        public bool FillKeepsAirdrop;
    }

    /// <summary>Cargo space of one aircraft.</summary>
    public interface ICargoSpace
    {
        /// <summary>Mass the largest bay may carry, kg.</summary>
        float Capacity { get; }

        bool TryAdd(in CargoOption option, int index);

        /// <summary>State that <see cref="Restore"/> takes back.</summary>
        object Save();

        void Restore(object saved);
    }

    public sealed class CargoPlan
    {
        /// <summary>Loaded options, in loading order.</summary>
        public readonly List<int> Items = new List<int>(8);
        /// <summary>Units that serve the need itself.</summary>
        public int Primary;
        /// <summary>Usefulness of the whole load; 1 per unit of the need.</summary>
        public float Value;

        public void Clear()
        {
            Items.Clear();
            Primary = 0;
            Value = 0f;
        }
    }

    /// <summary>
    /// Fills a transport greedily: the need, ammunition when the airbase has none, one vehicle per missing role, artillery, the other
    /// missing vehicles, one repair vehicle, cheap launchers against salvos, then air defence for the space that is left.
    /// </summary>
    public static class CargoManifest
    {
        private const int MaxItems = 6;
        private const float HeavyBayKg = 40000f;
        /// <summary>Costs a second heavy system of the same type its place: more than any quality difference, less than a gap.</summary>
        private const float RepeatPenalty = 2f;
        /// <summary>A full bay is still out within the time the ramp has (<see cref="RampDelivery"/>: 180 s, at most 20 s a vehicle).</summary>
        private const int MaxItemsFull = 8;
        private const float FillHeavyBonus = 1f;
        private const float FillRepeatPenalty = 0.3f;
        /// <summary>Vehicles of each type that filling leaves in stock for airbases that lack them.</summary>
        private const int FillStockReserve = 2;

        private enum Pick : byte
        {
            Kind,
            AllRound,
            Role,
            Upgrade,
            Ammo,
            Artillery,
            Salvo,
            Capture,
            Fill,
        }

        /// <param name="allowed">Extra filter (parachute, mobility); null = everything.</param>
        public static bool Build(in CargoRequest r, IReadOnlyList<CargoOption> options, ICargoSpace space, Func<CargoOption, bool> allowed,
            CargoPlan plan)
        {
            plan.Clear();
            var ctx = new Context
            {
                Request = r,
                Options = options,
                Space = space,
                Allowed = allowed,
                Plan = plan,
                Missing = r.Missing,
                Radar = r.RadarPresent,
                EmptySpace = space.Save(),
            };

            if (r.MinCaptureStrength > 0f)
            {
                return ctx.LoadCapture(Math.Max(1, r.Count));
            }
            Pick primary = r.Kind == CargoKind.Artillery ? Pick.Artillery
                : r.Kind != CargoKind.AirDefence ? Pick.Kind
                : r.Upgrade ? Pick.Upgrade
                : r.Role == AdRole.None ? Pick.AllRound : Pick.Role;
            int count = Math.Max(1, r.Count);
            while (plan.Primary < count && plan.Items.Count < MaxItems)
            {
                if (!ctx.TryLoad(primary, r.Role, out _))
                {
                    break;
                }
                plan.Primary++;
                plan.Value += 1f;
            }
            if (plan.Primary == 0)
            {
                plan.Clear();
                return false;
            }
            if (r.Extras)
            {
                ctx.LoadExtras();
            }
            if (r.FillBay)
            {
                ctx.Fill();
            }
            return true;
        }

        private sealed class Context
        {
            public CargoRequest Request;
            public IReadOnlyList<CargoOption> Options;
            public ICargoSpace Space;
            public Func<CargoOption, bool> Allowed;
            public CargoPlan Plan;
            public AdCounts Missing;
            public bool Radar;
            public object EmptySpace;
            private int _maxItems = MaxItems;
            private int _reserve;
            private bool _repack;
            /// <summary>Set while filling: what did not fit once does not fit later either.</summary>
            private bool[] _noRoom;

            private float _tier;

            /// <summary>
            /// The weakest class of vehicles of which enough fit to take the airbase (tracker #129): a lighter load leaves a bay for missiles, and
            /// light vehicles bring air defence. False = nothing in stock is strong enough.
            /// </summary>
            public bool LoadCapture(int count)
            {
                _tier = 0f;
                while (NextTier())
                {
                    float strength = 0f;
                    object empty = Space.Save();
                    while (Plan.Primary < count && TryLoad(Pick.Capture, AdRole.None, out int index))
                    {
                        Plan.Primary++;
                        Plan.Value += 1f;
                        strength += Options[index].CaptureStrength;
                        if (strength >= Request.MinCaptureStrength)
                        {
                            return true;
                        }
                    }
                    Plan.Clear();
                    Space.Restore(empty);
                }
                return false;
            }

            private bool NextTier()
            {
                float next = float.MaxValue;
                for (int i = 0; i < Options.Count; i++)
                {
                    float strength = Options[i].CaptureStrength;
                    next = strength > _tier && strength < next ? strength : next;
                }
                _tier = next;
                return next < float.MaxValue;
            }

            public void LoadExtras()
            {
                if (Request.AmmoMissing && Request.Kind != CargoKind.LandSupply && TryLoad(Pick.Ammo, AdRole.None, out _))
                {
                    Plan.Value += 0.4f;
                }
                LoadMissing(onlyOnce: true);
                if (Request.WantArtillery && Request.Kind != CargoKind.Artillery && TryLoad(Pick.Artillery, AdRole.None, out _))
                {
                    Plan.Value += 0.3f;
                }
                LoadMissing(onlyOnce: false);
                if (Request.RepairMissing && Request.Kind != CargoKind.Repair && TryLoad(Pick.Kind, AdRole.None, out _, CargoKind.Repair))
                {
                    Plan.Value += 0.2f;
                }
                for (int i = 0; i < Request.SalvoFillers; i++)
                {
                    if (!TryLoad(Pick.Salvo, AdRole.None, out _))
                    {
                        break;
                    }
                    Plan.Value += 0.15f;
                }
            }

            /// <summary>Worth nothing in <see cref="CargoPlan.Value"/>: the need decides where a transport flies, not what fills it up.</summary>
            public void Fill()
            {
                _maxItems = MaxItemsFull;
                _reserve = FillStockReserve;
                if (Request.FillKeepsAirdrop && AllAirdroppable())
                {
                    Func<CargoOption, bool> allowed = Allowed;
                    Allowed = o => o.Airdroppable && (allowed == null || allowed(o));
                }
                // Away from an airbase the need itself has to come out first, so its place in the bay stays.
                _repack = !Request.FillKeepsAirdrop;
                _noRoom = new bool[Options.Count];
                while (TryLoad(Pick.Fill, AdRole.None, out _))
                {
                }
            }

            private bool AllAirdroppable()
            {
                for (int i = 0; i < Plan.Items.Count; i++)
                {
                    if (!Options[Plan.Items[i]].Airdroppable)
                    {
                        return false;
                    }
                }
                return true;
            }

            private void LoadMissing(bool onlyOnce)
            {
                for (int i = 0; i < 3; i++)
                {
                    AdRole role = i == 0 ? AdRole.Intercept : i == 1 ? AdRole.Mid : AdRole.Long;
                    // "Once" means one vehicle per role in the whole load: the need itself may have brought it already.
                    while (Missing.Of(role) > 0 && !(onlyOnce && Loaded(role)) && TryLoad(Pick.Role, role, out _))
                    {
                        Plan.Value += 0.6f;
                    }
                }
            }

            private bool Loaded(AdRole role)
            {
                for (int i = 0; i < Plan.Items.Count; i++)
                {
                    if ((Options[Plan.Items[i]].Roles & role) != 0)
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool TryLoad(Pick pick, AdRole role, out int index, CargoKind kind = CargoKind.None)
            {
                index = -1;
                if (Plan.Items.Count >= _maxItems)
                {
                    return false;
                }
                CargoKind wantedKind = kind != CargoKind.None ? kind : Request.Kind;
                bool[] tried = _noRoom ?? new bool[Options.Count];
                while (true)
                {
                    int best = -1;
                    float bestScore = float.MinValue;
                    for (int i = 0; i < Options.Count; i++)
                    {
                        CargoOption o = Options[i];
                        if (tried[i] || o.Stock - _reserve <= CountOf(i) || (Allowed != null && !Allowed(o))
                            || !Matches(in o, pick, role, wantedKind))
                        {
                            continue;
                        }
                        float score = Score(in o, pick, role, CountOf(i));
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = i;
                        }
                    }
                    if (best < 0)
                    {
                        return false;
                    }
                    tried[best] = true;
                    if (LoadWithRadar(best))
                    {
                        tried[best] = false;
                        index = best;
                        return true;
                    }
                }
            }

            /// <summary>Loads the option, and a radar with a launcher that has none to work with. Both or neither.</summary>
            private bool LoadWithRadar(int index)
            {
                CargoOption o = Options[index];
                if (!o.NeedsRadar || Radar)
                {
                    if (!Add(index))
                    {
                        return false;
                    }
                    Record(index);
                    return true;
                }
                if (Plan.Items.Count + 2 > _maxItems)
                {
                    return false;
                }
                object saved = Space.Save();
                if (Add(index))
                {
                    for (int i = 0; i < Options.Count; i++)
                    {
                        CargoOption radar = Options[i];
                        if (radar.Kind == CargoKind.Radar && radar.Stock - _reserve > CountOf(i) && (Allowed == null || Allowed(radar))
                            && Add(i, index))
                        {
                            Record(index);
                            Record(i);
                            return true;
                        }
                    }
                }
                Space.Restore(saved);
                return false;
            }

            /// <summary>
            /// Finds room for an option, when filling also by loading everything again with the longest first.
            /// <paramref name="launcher"/> = option already in the bay but not yet in the plan.
            /// </summary>
            private bool Add(int index, int launcher = -1)
            {
                CargoOption option = Options[index];
                if (Space.TryAdd(in option, index))
                {
                    return true;
                }
                if (!_repack)
                {
                    return false;
                }
                var order = new List<int>(Plan.Items) { index };
                if (launcher >= 0)
                {
                    order.Add(launcher);
                }
                order.Sort((a, b) => Options[a].Length != Options[b].Length ? Options[b].Length.CompareTo(Options[a].Length) : a.CompareTo(b));
                object saved = Space.Save();
                Space.Restore(EmptySpace);
                for (int i = 0; i < order.Count; i++)
                {
                    CargoOption o = Options[order[i]];
                    if (!Space.TryAdd(in o, order[i]))
                    {
                        Space.Restore(saved);
                        return false;
                    }
                }
                return true;
            }

            private void Record(int index)
            {
                CargoOption o = Options[index];
                Plan.Items.Add(index);
                Radar |= (o.Roles & AdRole.Radar) != 0;
                Missing.Intercept -= (o.Roles & AdRole.Intercept) != 0 ? 1 : 0;
                Missing.Mid -= (o.Roles & AdRole.Mid) != 0 ? 1 : 0;
                Missing.Long -= (o.Roles & AdRole.Long) != 0 ? 1 : 0;
            }

            private int CountOf(int index)
            {
                int n = 0;
                for (int i = 0; i < Plan.Items.Count; i++)
                {
                    n += Plan.Items[i] == index ? 1 : 0;
                }
                return n;
            }

            private bool Matches(in CargoOption o, Pick pick, AdRole role, CargoKind kind)
            {
                switch (pick)
                {
                    case Pick.AllRound: return o.Kind == CargoKind.AirDefence && !o.NeedsRadar;
                    case Pick.Role: return o.Kind == CargoKind.AirDefence && (o.Roles & role) != 0;
                    case Pick.Upgrade: return o.Kind == CargoKind.AirDefence && o.NeedsRadar && (o.Roles & AdRole.Long) != 0;
                    case Pick.Ammo: return o.Kind == CargoKind.LandSupply;
                    case Pick.Artillery: return o.Kind == CargoKind.Artillery && o.Range >= Request.MinRange;
                    case Pick.Salvo: return o.Kind == CargoKind.AirDefence && o.SalvoFiller;
                    case Pick.Capture:
                        return o.CaptureStrength == _tier && (o.Kind == CargoKind.Armor || (o.Kind == CargoKind.AirDefence && !o.NeedsRadar));
                    case Pick.Fill: return o.Kind == CargoKind.AirDefence && o.Mobile;
                    default: return o.Kind == kind;
                }
            }

            private float Score(in CargoOption o, Pick pick, AdRole role, int loaded)
            {
                switch (pick)
                {
                    case Pick.AllRound:
                    case Pick.Salvo:
                        return o.AntiAir + o.AntiMissile - o.Mass * 1e-7f;
                    case Pick.Fill:
                        // Heavy systems of different types first, then cheap launchers in turn.
                        return o.AntiAir + o.AntiMissile + (o.SalvoFiller ? 0f : FillHeavyBonus)
                            - loaded * (o.SalvoFiller ? FillRepeatPenalty : RepeatPenalty) - o.Mass * 1e-7f;
                    case Pick.Role:
                        // A vehicle that closes two gaps first, then the best one for this role; a Stratolance before a Boltstrike.
                        // Heavy systems of different types complement each other; cheap launchers may repeat.
                        float quality = role == AdRole.Intercept ? o.AntiMissile : o.AntiAir;
                        return Gaps(o.Roles) * 10f + quality + (role == AdRole.Long && o.NeedsRadar ? 0.5f : 0f)
                            - (o.SalvoFiller ? 0f : loaded * RepeatPenalty) - o.Mass * 1e-7f;
                    case Pick.Ammo:
                        // A light helicopter takes what still fits beside its vehicle, a heavy transport a full container.
                        return Math.Min(o.Mass, 10000f) * (Space.Capacity >= HeavyBayKg ? 1f : -1f) - o.Width * o.Length;
                    case Pick.Artillery:
                        return -o.Value;
                    case Pick.Capture:
                        // One that shoots at aircraft first, then another type; the lighter one.
                        return (o.Kind == CargoKind.AirDefence ? 0.1f : 0f) - loaded * 0.5f - o.Mass * 1e-5f;
                    default:
                        // Containers for ships, vehicles that can move on for everybody else.
                        return o.Kind == CargoKind.NavalSupply
                            ? (o.Mobile ? 0f : 20f) + o.Mass * 0.001f
                            : (o.Mobile ? 10f : 0f) + (o.Airdroppable ? 5f : 0f) + o.Value * 0.01f;
                }
            }

            private int Gaps(AdRole roles)
            {
                return ((roles & AdRole.Intercept) != 0 && Missing.Intercept > 0 ? 1 : 0)
                    + ((roles & AdRole.Mid) != 0 && Missing.Mid > 0 ? 1 : 0)
                    + ((roles & AdRole.Long) != 0 && Missing.Long > 0 ? 1 : 0);
            }
        }
    }
}
