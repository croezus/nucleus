using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>One side of a possible air fight.</summary>
    public struct FightSide
    {
        /// <summary>Close-combat quality of the airframe, 0…1 (<see cref="FightWorth.Agility"/>).</summary>
        public float Agility;
        /// <summary>Live A-A missiles of every kind.</summary>
        public int Missiles;
        /// <summary>Those of them that reach at least <see cref="FightWorth.BvrMinReach"/>.</summary>
        public int BvrMissiles;
        /// <summary>Longest A-A missile reach, m.</summary>
        public float Reach;
        public bool Gun;
        /// <summary>Those of the missiles with an IR seeker; they count only against a side low on flares.</summary>
        public int IrMissiles;
        /// <summary>Flares for about one more missile: his IR missiles hit more often.</summary>
        public bool LowFlares;
        /// <summary>Price of the aircraft; only the ratio of the two sides matters.</summary>
        public float Value;
    }

    public struct FightInput
    {
        public FightSide Own;
        public FightSide Enemy;
        /// <summary>The fight would be beyond visual range.</summary>
        public bool Bvr;
        /// <summary>Enemy fighters near, the target included (at least 1).</summary>
        public int Enemies;
        /// <summary>Armed own fighters near, this one included (at least 1).</summary>
        public int Friends;
        /// <summary>Worth of the task: 1 = none, above 1 = the assigned target, an escort.</summary>
        public float Task;
    }

    public struct FightEstimate
    {
        public float KillChance;
        public float LossChance;
        /// <summary>Gain / loss, 0…<see cref="FightWorth.MaxRatio"/>.</summary>
        public float Ratio;
    }

    /// <summary>
    /// Is an air fight worth its risk: <c>ratio = P(kill) × √(his price) × task / (P(killed) × √(own price))</c>. The root is the game's own
    /// scale (<c>ComputeKillReward</c>). The chances are estimates from missiles, reach, airframe and numbers, not measured values; only
    /// their order matters. The own side is taken to shoot first, because it is the one that chooses the fight.
    /// </summary>
    public static class FightWorth
    {
        public const float DefaultMinRatio = 1f;
        /// <summary>A fight that was accepted goes on down to this share of the minimum ratio.</summary>
        public const float KeepShare = 0.75f;
        public const float MaxRatio = 99f;
        /// <summary>A missile with less reach than this has to be carried into visual range.</summary>
        public const float BvrMinReach = 20000f;

        /// <summary>More short missiles than this are a full load, not leftovers.</summary>
        public const int FewShortMissiles = 3;

        /// <summary>Below this agility a gunless airframe is no dogfighter (Alkyon 0.1; Hammerhead 0.65, unknown 0.5).</summary>
        public const float OutclassedAgility = 0.3f;

        private const float MissChance = 0.6f;
        private const float MissChanceLowFlares = 0.35f;
        private const float GunChance = 0.2f;
        private const float MaxChance = 0.95f;

        /// <summary>
        /// 0…1 from the turn rate (rad/s), thrust-to-weight (0 = unknown, as for propellers), top speed (m/s) and an internal gun.
        /// Ifrit and Revoker about 1, Hammerhead 0.65, Alkyon 0.1.
        /// </summary>
        public static float Agility(float turnRate, float thrustWeight, float maxSpeed, bool gun)
        {
            if (turnRate <= 0f)
            {
                return 0.5f; // unknown airframe
            }
            float turn = Clamp01(turnRate / 0.12f);
            float x = thrustWeight > 0f ? 0.5f * turn + 0.5f * Clamp01(thrustWeight / 1.2f) : turn;
            float speed = maxSpeed > 0f ? Clamp01(maxSpeed / 300f) : 1f;
            return Clamp01((x - 0.5f) / 0.45f) * speed * (gun ? 1f : 0.85f);
        }

        public static FightEstimate Evaluate(in FightInput i)
        {
            // Short missiles only: the fight ends in visual range, after a flight through his reach.
            bool bvr = i.Bvr && i.Own.BvrMissiles > 0;
            float kill = ShotChance(in i.Own, in i.Enemy, bvr);
            if (i.Bvr && !bvr && i.Enemy.BvrMissiles > 0)
            {
                kill *= 0.85f;
            }
            float loss = ShotChance(in i.Enemy, in i.Own, bvr) * (1f - kill);
            float odds = Math.Max(1, i.Enemies) / (float)Math.Max(1, i.Friends);
            loss = 1f - (float)Math.Pow(1f - loss, Math.Max(0.5f, Math.Min(3f, odds)));
            float gain = kill * Root(i.Enemy.Value) * (i.Task > 0f ? i.Task : 1f);
            float cost = loss * Root(i.Own.Value);
            return new FightEstimate
            {
                KillChance = kill,
                LossChance = loss,
                Ratio = gain <= 0f ? 0f : cost <= gain / MaxRatio ? MaxRatio : gain / cost,
            };
        }

        /// <summary>Whether to fight, with hysteresis: a fight that was on goes on down to <see cref="KeepShare"/> of the minimum.</summary>
        public static bool Accept(float ratio, float minRatio, bool wasAccepted) => ratio >= (wasAccepted ? minRatio * KeepShare : minRatio);

        /// <summary>A modern fighter of the median price with four radar missiles and a gun.</summary>
        public static FightSide Typical(float medianValue) => new FightSide
        {
            Agility = 1f,
            Missiles = 4,
            BvrMissiles = 4,
            Reach = 40000f,
            Gun = true,
            Value = medianValue,
        };

        /// <summary>One against one with a <see cref="Typical"/> fighter.</summary>
        public static float AgainstTypical(in FightSide own, float medianValue, bool bvr)
        {
            var i = new FightInput { Own = own, Enemy = Typical(medianValue), Bvr = bvr, Enemies = 1, Friends = 1, Task = 1f };
            return Evaluate(in i).Ratio;
        }

        /// <summary>The better of the BVR and the WVR fight with a <see cref="Typical"/> fighter.</summary>
        public static float BestAgainstTypical(in FightSide own, float medianValue)
        {
            float wvr = AgainstTypical(in own, medianValue, false);
            return own.BvrMissiles > 0 ? Math.Max(wvr, AgainstTypical(in own, medianValue, true)) : wvr;
        }

        /// <summary>
        /// No gun and at most <see cref="FewShortMissiles"/> missiles, all below <see cref="BvrMinReach"/> (a Hammerhead after its radar
        /// missiles): it would have to fly through the reach of everybody else for a shot that seldom hits, so it goes home to rearm, however
        /// cheap it is (HR1).
        /// </summary>
        public static bool ShortMissilesOnly(in FightSide own)
            => !own.Gun && own.BvrMissiles <= 0 && own.Missiles > 0 && own.Missiles <= FewShortMissiles;

        /// <summary>
        /// No gun and an airframe that cannot turn with a fighter: turning into the fight only costs it speed, so it keeps running and
        /// weaving even when it cannot get away (FW5).
        /// </summary>
        public static bool Outclassed(in FightSide own) => !own.Gun && own.Agility < OutclassedAgility;

        /// <summary>Chance that <paramref name="a"/> hits <paramref name="b"/> in the fight, before counting who dies first.</summary>
        private static float ShotChance(in FightSide a, in FightSide b, bool bvr)
        {
            float edge = a.Agility - b.Agility;
            int missiles = bvr ? a.BvrMissiles : a.Missiles;
            float salvo = 1f - (float)Math.Pow(MissChance, Math.Max(0, missiles));
            if (bvr)
            {
                float longest = Math.Max(a.Reach, b.Reach);
                float reach = longest > 0f ? (a.Reach - b.Reach) / longest : 0f;
                return Math.Min(MaxChance, salvo * Math.Max(0.1f, 0.9f + 0.2f * edge + 0.3f * reach));
            }
            if (b.LowFlares && a.IrMissiles > 0)
            {
                int ir = Math.Min(a.IrMissiles, missiles);
                salvo = 1f - (float)(Math.Pow(MissChanceLowFlares, ir) * Math.Pow(MissChance, missiles - ir));
            }
            if (a.Gun)
            {
                salvo = 1f - (1f - salvo) * (1f - GunChance);
            }
            return Math.Min(MaxChance, salvo * (0.9f + 0.5f * edge));
        }

        private static float Root(float value) => (float)Math.Sqrt(Math.Max(1f, value));

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
