using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    /// <summary>What a bot on its way home lacks.</summary>
    [Flags]
    public enum FieldNeed : byte
    {
        None = 0,
        Ammo = 1,
        Fuel = 2,
    }

    /// <summary>Why a supply point, or field supply as a whole, is not used.</summary>
    public enum FieldReject : byte
    {
        None,
        /// <summary>The bot is damaged: only an airbase gives it a sound aircraft.</summary>
        Damaged,
        /// <summary>Its role, or an order to come home, does not allow a field landing.</summary>
        Role,
        /// <summary>It was resupplied in the field often enough in this sortie.</summary>
        Limit,
        /// <summary>It lacks nothing that a supply point has.</summary>
        NoNeed,
        /// <summary>The point does not have what the bot lacks.</summary>
        WrongSupply,
        /// <summary>The faction cannot pay for the ammunition.</summary>
        NoMoney,
        LowStock,
        Taken,
        Moving,
        Risk,
        Enemy,
        OutOfFuel,
        /// <summary>A jet that could not take off vertically with everything on board.</summary>
        TooHeavy,
        /// <summary>The airbase is as good in time.</summary>
        NotFaster,
        /// <summary>No supply point at all.</summary>
        NoPoint,
    }

    public struct FieldBot
    {
        public FieldNeed Need;
        public bool Damaged;
        public bool RoleAllowed;
        /// <summary>The faction cannot pay for the missing ammunition.</summary>
        public bool Broke;
        public int Resupplies;
        /// <summary>Weapons to replace, kg.</summary>
        public float MissingKg;
        /// <summary>Straight-line cruise speed, m/s.</summary>
        public float Cruise;
        /// <summary>To the nearest airbase that sends aircraft out again, m.</summary>
        public float BaseMeters;
        /// <summary>How far the fuel on board goes, reserve taken off, m.</summary>
        public float FuelMeters;
        public float MaxRisk;
        /// <summary>Lift / weight with full stores and fuel; NaN = a helicopter, not checked.</summary>
        public float LiftToWeight;
    }

    public struct FieldPoint
    {
        public uint Id;
        public FieldNeed Gives;
        public float StockKg;
        public float Meters;
        public float Risk;
        public bool Taken;
        public bool Moving;
        public bool EnemyNear;
    }

    public struct FieldChoice
    {
        /// <summary>Index into the list of points, -1 = go to the airbase.</summary>
        public int Index;
        public float SavedSeconds;
        /// <summary>For an airbase: what the point that came nearest to being chosen failed on.</summary>
        public FieldReject Reason;
    }

    /// <summary>
    /// Whether a helicopter or a VTOL jet on its way home lands at a supply point in the field instead (tracker #99). The airframe is not
    /// named anywhere: a slow aircraft saves more time with a near point than a fast one, so it uses them more often.
    /// </summary>
    public static class FieldRearmPolicy
    {
        /// <summary>Approach, standing and take-off at a supply point, s.</summary>
        public const float ServiceSeconds = 60f;
        /// <summary>A point must be this much better than the one already chosen, s.</summary>
        public const float SwitchSeconds = 45f;
        public const int MaxResupplies = 2;
        public const float MinStockShare = 0.5f;
        public const float MinLiftToWeight = 1.08f;

        /// <summary>Time saved against going to the airbase, both there and back, s.</summary>
        public static float SavedSeconds(float baseMeters, float pointMeters, float cruise)
        {
            return 2f * (baseMeters - pointMeters) / Math.Max(1f, cruise) - ServiceSeconds;
        }

        /// <summary>Why this bot does not use supply points at all, else <see cref="FieldReject.None"/>.</summary>
        public static FieldReject CheckBot(in FieldBot bot)
        {
            if (bot.Damaged)
            {
                return FieldReject.Damaged;
            }
            if (!bot.RoleAllowed)
            {
                return FieldReject.Role;
            }
            if (bot.Resupplies >= MaxResupplies)
            {
                return FieldReject.Limit;
            }
            if (bot.Need == FieldNeed.None)
            {
                return FieldReject.NoNeed;
            }
            if (bot.Broke && (bot.Need & FieldNeed.Ammo) != 0)
            {
                return FieldReject.NoMoney;
            }
            return bot.LiftToWeight < MinLiftToWeight ? FieldReject.TooHeavy : FieldReject.None; // NaN passes
        }

        public static FieldReject CheckPoint(in FieldBot bot, in FieldPoint p, float minSavedSeconds)
        {
            if ((p.Gives & bot.Need) != bot.Need)
            {
                return FieldReject.WrongSupply;
            }
            if ((bot.Need & FieldNeed.Ammo) != 0 && (p.StockKg <= 0f || p.StockKg < bot.MissingKg * MinStockShare))
            {
                return FieldReject.LowStock;
            }
            if (p.Moving)
            {
                return FieldReject.Moving;
            }
            if (p.Taken)
            {
                return FieldReject.Taken;
            }
            if (p.EnemyNear)
            {
                return FieldReject.Enemy;
            }
            if (p.Risk > bot.MaxRisk)
            {
                return FieldReject.Risk;
            }
            if (p.Meters > bot.FuelMeters)
            {
                return FieldReject.OutOfFuel;
            }
            return SavedSeconds(bot.BaseMeters, p.Meters, bot.Cruise) < minSavedSeconds ? FieldReject.NotFaster : FieldReject.None;
        }

        /// <param name="currentId">The point chosen before, 0 = none: kept while it is good and no other is clearly better.</param>
        public static FieldChoice Choose(in FieldBot bot, IReadOnlyList<FieldPoint> points, float minSavedSeconds, uint currentId)
        {
            var choice = new FieldChoice { Index = -1, Reason = CheckBot(in bot) };
            if (choice.Reason != FieldReject.None)
            {
                return choice;
            }
            choice.Reason = FieldReject.NoPoint;
            float best = float.NegativeInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                FieldPoint p = points[i];
                bool current = currentId != 0 && p.Id == currentId;
                // On the way there the airbase may come nearer than the point: the bot does not turn round for that.
                FieldReject reject = CheckPoint(in bot, in p, current ? minSavedSeconds - SwitchSeconds : minSavedSeconds);
                if (reject != FieldReject.None)
                {
                    if (choice.Index < 0 && (choice.Reason == FieldReject.NoPoint || reject > choice.Reason))
                    {
                        choice.Reason = reject;
                    }
                    continue;
                }
                float saved = SavedSeconds(bot.BaseMeters, p.Meters, bot.Cruise);
                float score = current ? saved + SwitchSeconds : saved;
                if (score > best)
                {
                    best = score;
                    choice.Index = i;
                    choice.SavedSeconds = saved;
                    choice.Reason = FieldReject.None;
                }
            }
            return choice;
        }

        /// <summary>A bot that goes home for lack of weapons also needs fuel if the rest would not carry it through another attack.</summary>
        /// <param name="missingKg">Ammunition a point could add: a bot with full stores and nothing to use them on goes to the airbase.</param>
        public static FieldNeed NeedOf(bool noWeapons, float missingKg, bool lowFuel, float fuel, float lowFuelLevel)
        {
            bool ammo = noWeapons && missingKg > 0f;
            FieldNeed need = ammo ? FieldNeed.Ammo : FieldNeed.None;
            if (lowFuel || (ammo && fuel < lowFuelLevel * FuelForAnotherAttack))
            {
                need |= FieldNeed.Fuel;
            }
            return need;
        }

        private const float FuelForAnotherAttack = 1.5f;

        /// <summary>What the bot does while it stands at the point.</summary>
        /// <param name="stillNeeds">What it lacks and has not been given yet.</param>
        /// <param name="lastSupplyAge">Seconds since something was given, or since it stands if nothing was.</param>
        public static bool ShouldLeave(FieldNeed stillNeeds, double standing, double lastSupplyAge, bool danger, out bool served)
        {
            served = stillNeeds == FieldNeed.None;
            if (danger)
            {
                return true;
            }
            return served ? standing >= MinStandSeconds : standing >= MaxStandSeconds || lastSupplyAge >= NoSupplySeconds;
        }

        public const double MinStandSeconds = 4.0;
        public const double MaxStandSeconds = 40.0;
        /// <summary>A refueller looks for customers every 5 s; after this time it does not serve us.</summary>
        public const double NoSupplySeconds = 20.0;
    }
}
