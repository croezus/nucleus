using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.Core;
using Nucleus.Net;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Dedicated AI Director Economy Inspector tab: shows slot-aware posture &amp; thresholds, active spending caps,
    /// FactionFunds treasury status, cashflow &amp; 5-minute burn/earn rate, last sortie affordability/ROI audit,
    /// per-airframe spend breakdown, and a filterable economic ledger.
    /// </summary>
    internal sealed class EconomyTab
    {
        private enum LedgerFilter : byte
        {
            All,
            Sorties,
            Hulls,
            Kills,
            Blocks,
            Posture,
            Income,
        }

        private enum SortieFilter : byte
        {
            All,
            Active,
            Done,
            Combat,
        }

        private enum SortieSort : byte
        {
            Recent,
            NetDesc,
            RevDesc,
            CostDesc,
            RateDesc,
            DurDesc,
        }

        private string _selectedFaction;
        private Vector2 _scroll;
        private bool _showSorties = true;
        private bool _showRoleRollup = true;
        private bool _showAirframes = true;
        private bool _showLedger = true;
        private LedgerFilter _filter = LedgerFilter.All;
        private SortieFilter _sortieFilter = SortieFilter.All;
        private SortieSort _sortieSort = SortieSort.Recent;

        private readonly List<DirectorEconomy.SortieEconSnapshot> _sortiesScratch = new List<DirectorEconomy.SortieEconSnapshot>(64);
        private readonly List<DirectorEconomy.RoleEconRow> _rolesScratch = new List<DirectorEconomy.RoleEconRow>(12);
        private readonly List<DirectorEconomy.AirframeEconRow> _airframesScratch = new List<DirectorEconomy.AirframeEconRow>(16);
        private readonly List<DirectorEconomy.EconomyEvent> _eventsScratch = new List<DirectorEconomy.EconomyEvent>(128);

        public string ActiveFactionName => _selectedFaction;

        public void SelectFaction(string factionName)
        {
            if (!string.IsNullOrEmpty(factionName))
            {
                _selectedFaction = factionName;
            }
        }

        public void Draw(Action<uint> onSelectBot = null)
        {
            if (NetRole.IsPureClient)
            {
                DrawRemote(onSelectBot);
                return;
            }
            if (!DirectorConfig.On)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label(DebugTheme.Colored("AI Director is OFF", DebugTheme.Warn), DebugTheme.Title);
                Ui.Label("Enable [Director] Enabled = true and [Director.Economy] Enabled = true to inspect AI Director economy.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }
            if (!EconomyConfig.Enabled)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label(DebugTheme.Colored("Director Economy is OFF", DebugTheme.Warn), DebugTheme.Title);
                Ui.Label("Enable [Director.Economy] Enabled = true in BepInEx/config to activate virtual wallets, hull purchasing, and ROI/frugality rules.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            IReadOnlyList<FactionDirector.DirectorState> states = FactionDirector.All;
            if (states.Count == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No active faction directors yet (waiting for mission start).", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            FactionDirector.DirectorState s = DrawFactionBar(states);
            if (s == null || s.Hq == null)
            {
                return;
            }

            DirectorEconomy.WalletSnapshot eco = DirectorEconomy.Snapshot(s.Hq);
            EconomyContext ctx = DirectorEconomy.GetContext(s.Hq);

            _scroll = Ui.BeginScrollView(_scroll);
            DrawWalletAndRulesCard(in eco, in ctx);
            DrawCashflowAndMixCard(in eco);
            DrawLastDecisionCard(in eco);
            DrawSortiesCard(s.Hq, onSelectBot);
            DrawAirframesCard(s.Hq);
            DrawLedgerCard(s.Hq);
            Ui.EndScrollView();
        }

        private void DrawRemote(Action<uint> onSelectBot)
        {
            DebugEconomySnap snap = ClientDebugState.Economy;
            if (!ClientDebugState.Allowed || snap == null)
            {
                DebugTheme.DrawClientStatusCard("Director Economy");
                return;
            }
            if (!snap.DirectorOn || !snap.EconomyOn)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label(DebugTheme.Colored("Director Economy is OFF on server", DebugTheme.Warn), DebugTheme.Title);
                Ui.EndVertical();
                return;
            }
            if (snap.Factions.Count == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No active faction directors on server yet.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }
            if (string.IsNullOrEmpty(_selectedFaction) || !snap.Factions.Contains(_selectedFaction))
            {
                _selectedFaction = string.IsNullOrEmpty(snap.ActiveFaction) ? snap.Factions[0] : snap.ActiveFaction;
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("Faction:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
            for (int i = 0; i < snap.Factions.Count; i++)
            {
                string fname = snap.Factions[i];
                bool act = string.Equals(fname, _selectedFaction, StringComparison.Ordinal);
                if (Ui.Button(fname, act ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _selectedFaction = fname;
                }
            }
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge("REMOTE", DebugTheme.Good);
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("TREASURY & POSTURE — " + snap.ActiveFaction, DebugTheme.Section);
            Ui.Label("Posture: " + DebugTheme.Colored(snap.Posture, DebugTheme.TextPrimary)
                + "  |  Wallet: $" + DebugTheme.F(snap.Balance, "0.0") + "M"
                + "  |  FactionFunds: $" + DebugTheme.F(snap.Treasury, "0.0") + "M", DebugTheme.LabelSmall);
            Ui.Label(snap.PostureDetail, DebugTheme.LabelSmall);
            Ui.Label(snap.CapsSummary, DebugTheme.LabelSmall);
            Ui.Label("5m Net: $" + DebugTheme.F(snap.Net5m, "+0.0;-0.0;0.0") + "M/m  |  Total Earned: $"
                + DebugTheme.F(snap.TotalEarned, "0.0") + "M  |  Total Spent: $" + DebugTheme.F(snap.TotalSpent, "0.0")
                + "M  |  Sortie Kills: $" + DebugTheme.F(snap.SortieKillsRev, "0.0") + "M  |  Surface Kills: $"
                + DebugTheme.F(snap.SurfaceKillsRev, "0.0") + "M", DebugTheme.LabelSmall);
            if (!string.IsNullOrEmpty(snap.LastAudit))
            {
                Ui.Label("Last Audit: " + snap.LastAudit, DebugTheme.LabelSmall);
            }
            Ui.EndVertical();

            if (snap.Roles.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("BY-ROLE ROLLUP (" + snap.Roles.Count + ")", DebugTheme.Section);
                for (int i = 0; i < snap.Roles.Count; i++)
                {
                    DebugRoleEconRow r = snap.Roles[i];
                    Ui.Label("  " + r.Role + " (" + r.Count + ")  Cost $" + DebugTheme.F(r.Cost, "0.0")
                        + "M  Rev $" + DebugTheme.F(r.Revenue, "0.0") + "M  Net "
                        + DebugTheme.Colored("$" + DebugTheme.F(r.Net, "+0.0;-0.0;0.0") + "M", r.Net >= 0f ? DebugTheme.Good : DebugTheme.Bad)
                        + "  AvgDur " + DebugTheme.F(r.AvgDuration, "0") + "s", DebugTheme.LabelSmall);
                }
                Ui.EndVertical();
            }

            if (snap.Sorties.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("SORTIE PROFITABILITY (" + snap.Sorties.Count + ")", DebugTheme.Section);
                for (int i = 0; i < snap.Sorties.Count; i++)
                {
                    DebugSortieEconRow s = snap.Sorties[i];
                    Ui.BeginHorizontal();
                    if (s.Active && s.BotId != 0)
                    {
                        if (Ui.Button(s.Label, DebugTheme.ChipButton, GUILayout.Width(145f)))
                        {
                            onSelectBot?.Invoke(s.BotId);
                        }
                    }
                    else
                    {
                        Ui.Label(s.Label, DebugTheme.LabelSmall, GUILayout.Width(145f));
                    }
                    string tags = s.Role + (s.IsNewHull ? " NEW" : "") + (s.IsSupport ? " SUP" : "") + (s.Active ? " *" : "");
                    Ui.Label(tags + "  Cost $" + DebugTheme.F(s.Cost, "0.0") + "M  Rev $" + DebugTheme.F(s.Revenue, "0.0")
                        + "M  Net " + DebugTheme.Colored("$" + DebugTheme.F(s.Net, "+0.0;-0.0;0.0") + "M", s.Net >= 0f ? DebugTheme.Good : DebugTheme.Bad)
                        + "  K:" + s.Kills + "  " + DebugTheme.F(s.Duration, "0") + "s", DebugTheme.LabelSmall);
                    Ui.EndHorizontal();
                }
                Ui.EndVertical();
            }

            if (snap.Airframes.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("AIRFRAMES (" + snap.Airframes.Count + ")", DebugTheme.Section);
                for (int i = 0; i < snap.Airframes.Count; i++)
                {
                    DebugAirframeEconRow a = snap.Airframes[i];
                    Ui.Label("  " + a.Airframe + " (" + a.Count + ")  Cost $" + DebugTheme.F(a.Cost, "0.0")
                        + "M  Rev $" + DebugTheme.F(a.Revenue, "0.0") + "M  Net "
                        + DebugTheme.Colored("$" + DebugTheme.F(a.Net, "+0.0;-0.0;0.0") + "M", a.Net >= 0f ? DebugTheme.Good : DebugTheme.Bad)
                        + "  AvgDur " + DebugTheme.F(a.AvgDuration, "0") + "s", DebugTheme.LabelSmall);
                }
                Ui.EndVertical();
            }

            if (snap.Ledger.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("LEDGER (" + snap.Ledger.Count + ")", DebugTheme.Section);
                for (int i = 0; i < snap.Ledger.Count; i++)
                {
                    DebugEconEventRow ev = snap.Ledger[i];
                    Ui.Label("[" + DebugTheme.F(ev.Time, "0.0") + "s] [" + ev.Category + "] "
                        + DebugTheme.Colored("$" + DebugTheme.F(ev.Amount, "+0.0;-0.0;0.0") + "M", ev.Amount >= 0f ? DebugTheme.Good : DebugTheme.Bad)
                        + "  " + ev.Detail, DebugTheme.LabelSmall);
                }
                Ui.EndVertical();
            }

            Ui.EndScrollView();
        }

        private FactionDirector.DirectorState DrawFactionBar(IReadOnlyList<FactionDirector.DirectorState> states)
        {
            FactionDirector.DirectorState current = null;
            if (!string.IsNullOrEmpty(_selectedFaction))
            {
                for (int i = 0; i < states.Count; i++)
                {
                    if (string.Equals(states[i].Name, _selectedFaction, StringComparison.Ordinal))
                    {
                        current = states[i];
                        break;
                    }
                }
            }
            if (current == null)
            {
                current = states[0];
                _selectedFaction = current.Name;
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("Faction:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
            for (int i = 0; i < states.Count; i++)
            {
                FactionDirector.DirectorState st = states[i];
                DirectorEconomy.WalletSnapshot snap = DirectorEconomy.Snapshot(st.Hq);
                string shortPost = ShortPosture(snap.Posture);
                string label = st.Name + " ($" + DebugTheme.F(snap.Balance, "0") + "M " + shortPost + ")";
                bool active = ReferenceEquals(st, current);
                if (Ui.Button(label, active ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    current = st;
                    _selectedFaction = st.Name;
                }
            }
            GUILayout.FlexibleSpace();
            Ui.EndHorizontal();
            return current;
        }

        private void DrawWalletAndRulesCard(in DirectorEconomy.WalletSnapshot eco, in EconomyContext ctx)
        {
            Ui.BeginVertical(DebugTheme.Card);

            float slots = eco.AiSlots > 1f ? eco.AiSlots : 1f;
            float perSlot = eco.Balance / slots;
            EconomyEvaluator.PostureThresholds(eco.AvgSortieCost, out float refCost,
                out float austEnter, out float austExit,
                out float frugalEnter, out float frugalExit,
                out float flushExit, out float flushEnter, eco.PhaseScale);
            float ratio = eco.EffectivePostureRatio > 0f ? eco.EffectivePostureRatio : (perSlot / refCost / Mathf.Max(1f, eco.PhaseScale));
            float cashRatio = perSlot / refCost;
            Color pCol = PostureColor(eco.Posture);

            // Header row: posture badge + balance + per-slot
            Ui.BeginHorizontal();
            Ui.Label("WALLET, POSTURE & ACTIVE RULES", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge(EconomyEvaluator.PostureName(eco.Posture), pCol, 76f);
            Ui.Label("Balance: " + DebugTheme.Colored("$" + DebugTheme.F(eco.Balance, "0.0") + "M", DebugTheme.TextPrimary)
                + "  (" + DebugTheme.Colored("$" + DebugTheme.F(perSlot, "0.0") + "M/slot", pCol)
                + " x " + DebugTheme.F(slots, "0") + " combat slots, eff r=" + DebugTheme.F(ratio, "0.00") + "x / cash " + DebugTheme.F(cashRatio, "0.00") + "x)",
                DebugTheme.LabelSmall, GUILayout.ExpandWidth(false));
            Ui.EndHorizontal();

            // Visual posture ratio gauge (0.0x .. 3.0x)
            DebugTheme.DrawBar("Posture r", ratio / 3.0f, pCol,
                DebugTheme.F(perSlot, "0.0") + " / " + DebugTheme.F(refCost, "0") + "M", 72f);

            Ui.Label("Per-slot thresholds (ref $" + DebugTheme.F(refCost, "0.0") + "M, x" + DebugTheme.F(eco.PhaseScale, "0.00") + " by escalation):  "
                + DebugTheme.Colored("AUST <$" + DebugTheme.F(austEnter, "0") + "M (exit $" + DebugTheme.F(austExit, "0") + "M)", DebugTheme.Bad)
                + "  |  " + DebugTheme.Colored("FRUG <$" + DebugTheme.F(frugalEnter, "0") + "M (exit $" + DebugTheme.F(frugalExit, "0") + "M)", DebugTheme.Warn)
                + "  |  " + DebugTheme.Colored("FLUSH >$" + DebugTheme.F(flushEnter, "0") + "M (exit $" + DebugTheme.F(flushExit, "0") + "M)", DebugTheme.Good),
                DebugTheme.LabelSmall);

            // Active spending rules computed live from EconomyContext
            EconomyEvaluator.PostureTuning(eco.Posture, out float roiK, out float freshBuyMult, out float mountK, out float reuseBonus);
            if (eco.Posture == BudgetPosture.Flush && !EconomyConfig.PreferPurchaseWhenFlush)
            {
                freshBuyMult = 1.00f;
            }
            float hullCap = EconomyEvaluator.MaxHullPurchaseCap(in ctx);
            string hullCapText = eco.Posture == BudgetPosture.Austerity
                    ? DebugTheme.Colored("Urgent only <= $25M", DebugTheme.Bad)
                    : DebugTheme.Colored("<= $" + DebugTheme.F(hullCap, "0.0") + "M", pCol);
            string savingsText = eco.SavingsTarget > 0f
                ? DebugTheme.Colored("$" + DebugTheme.F(eco.SavingsTarget, "0.0") + "M (" + DebugTheme.F(eco.SavingsExpiresIn, "0") + "s left)", DebugTheme.Warn)
                : "None";
            string flushPriorityText = eco.Posture == BudgetPosture.Flush && EconomyConfig.AllowAirframePurchase && EconomyConfig.PreferPurchaseWhenFlush
                ? "  |  " + DebugTheme.Colored("Flush: Buy > Reserve", DebugTheme.Good)
                : "";

            Ui.Label("Operating Reserve: " + DebugTheme.Colored("$" + DebugTheme.F(eco.OperatingReserve, "0.0") + "M", DebugTheme.TextAccent)
                + " (urgent floor $" + DebugTheme.F(eco.OperatingReserve * 0.35f, "0.0") + "M; free-surplus weapons exempt)"
                + "   |   Single-Hull Cap: " + hullCapText,
                DebugTheme.LabelSmall);

            Ui.Label("Scoring Rules:  ROI slope k=" + DebugTheme.F(roiK, "0.00")
                + "  |  Fresh-Buy mult=" + DebugTheme.F(freshBuyMult, "0.00") + "x"
                + "  |  Mount cost k=" + DebugTheme.F(mountK, "0.000")
                + "  |  Owned Reuse=" + DebugTheme.F(reuseBonus, "0.00") + "x"
                + "  |  Frugality=" + DebugTheme.F(EconomyConfig.FrugalityStrength, "0.0") + "x"
                + "  |  SavingFor: " + savingsText
                + flushPriorityText,
                DebugTheme.LabelSmall);

            // Airframe currency & mission economy profile
            AirframeInventory inv = eco.Inventory;
            MissionEconomyProfile mp = eco.Mission;
            Color scarCol = eco.HullScarcity >= 0.80f ? DebugTheme.Bad : (eco.HullScarcity >= 0.35f ? DebugTheme.Warn : DebugTheme.Good);
            Color genCol = mp.MissionGenerosity >= 1.15f ? DebugTheme.Good : (mp.MissionGenerosity <= 0.70f ? DebugTheme.Bad : DebugTheme.TextPrimary);
            Ui.Label("Airframe Currency:  Free Surplus " + DebugTheme.Colored(inv.FreeSurplusCount + " ($" + DebugTheme.F(inv.FreeSurplusValue, "0") + "M)", inv.FreeSurplusCount > 0 ? DebugTheme.Good : DebugTheme.Warn)
                + "  |  Owned Ready " + DebugTheme.Colored(inv.OwnedReadyCount + " ($" + DebugTheme.F(inv.OwnedReadyValue, "0") + "M)", DebugTheme.TextAccent)
                + "  |  Hull Scarcity: " + DebugTheme.Colored(DebugTheme.F(eco.HullScarcity * 100f, "0") + "%", scarCol)
                + "  (w=" + DebugTheme.F(EconomyConfig.AirframeCurrencyWeight, "0.00") + ")",
                DebugTheme.LabelSmall);

            string riskModText = EconomyConfig.EconomyRiskScaling
                ? "Strat ALR " + DebugTheme.F(eco.StrategicAlrMult, "0.00") + "x  |  Def Shift +" + DebugTheme.F(eco.PoolDefenceShift * 100f, "0") + "%"
                : "Risk Scaling OFF";
            Ui.Label("Mission Econ:  KillReward " + DebugTheme.F(mp.KillReward, "0.0") + "x (net " + DebugTheme.F(mp.EffectiveKillRate, "0.00") + "x @ " + DebugTheme.F(mp.PlayerTaxRate * 100f, "0") + "% tax)"
                + "  |  RegInc $" + DebugTheme.F(mp.RegularIncome, "0.0") + "M"
                + "  |  Generosity: " + DebugTheme.Colored(DebugTheme.F(mp.MissionGenerosity, "0.00") + "x", genCol)
                + "  |  " + riskModText,
                DebugTheme.LabelSmall);

            // Faction treasury & DistributeFunds parity line
            float virtualSlots = eco.TotalAiSlots * Math.Max(0f, EconomyConfig.AiSlotShareWeight);
            string slotBreakdown = eco.LogisticsAiSlots > 0
                ? DebugTheme.F(eco.CombatAiSlots, "0.0") + " combat + " + eco.LogisticsAiSlots + " logi"
                : DebugTheme.F(eco.CombatAiSlots, "0.0") + " AI";
            float humanFloor = EconomyConfig.ProtectPlayerRegularIncome && eco.HumanCount > 0
                ? eco.HumanCount * Math.Max(0f, eco.RegularIncome) * 5f
                : 0f;
            Color ffCol = eco.FactionFunds > humanFloor + 100f ? DebugTheme.Good
                : eco.FactionFunds > humanFloor ? DebugTheme.Warn
                : DebugTheme.Bad;
            Ui.Label("Faction Treasury:  FactionFunds " + DebugTheme.Colored("$" + DebugTheme.F(eco.FactionFunds, "0.0") + "M", ffCol)
                + "  |  Humans: " + DebugTheme.F(eco.HumanCount, "0")
                + "  |  Virtual AI Slots: " + DebugTheme.F(virtualSlots, "0.0")
                + " (" + slotBreakdown + " x " + DebugTheme.F(EconomyConfig.AiSlotShareWeight, "0.00") + ")"
                + "  |  Human Floor: $" + DebugTheme.F(humanFloor, "0.0") + "M"
                + "  |  Last Dist: +$" + DebugTheme.F(eco.LastDistributeShare, "0.0") + "M (" + eco.DistributeTicks + " ticks)",
                DebugTheme.LabelSmall);

            Ui.EndVertical();
        }

        private void DrawCashflowAndMixCard(in DirectorEconomy.WalletSnapshot eco)
        {
            Ui.BeginVertical(DebugTheme.Card);

            float rate = eco.RollingNetPerMin;
            Color rateCol = rate > 2f ? DebugTheme.Good : (rate < -2f ? DebugTheme.Bad : DebugTheme.TextMuted);
            string rateSign = rate >= 0f ? "+" : "";

            Ui.BeginHorizontal();
            Ui.Label("CASHFLOW & SORTIE MIX", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            Ui.Label("5m Net Rate: " + DebugTheme.Colored(rateSign + "$" + DebugTheme.F(rate, "0.0") + "M/min", rateCol)
                + "   |   Posture Changes: " + eco.PostureTransitions
                + "   |   Unfunded Blocks: " + DebugTheme.Colored(eco.UnfundedBlocks.ToString(), eco.UnfundedBlocks > 10 ? DebugTheme.Warn : DebugTheme.TextPrimary),
                DebugTheme.LabelSmall);
            Ui.EndHorizontal();

            float totalIncome = eco.StartingBalance + eco.TotalIncomeDistribute + eco.TotalIncomeKills + eco.TotalIncomeRefunds;
            float totalSpent = eco.TotalSpentHulls + eco.TotalSpentWeapons;
            float avgKill = eco.KillRewardCount > 0 ? eco.TotalIncomeKills / eco.KillRewardCount : 0f;
            float avgHull = eco.PurchasedHullsCount > 0 ? eco.TotalSpentHulls / eco.PurchasedHullsCount : 0f;
            int totalSorties = eco.FreeSurplusSorties + eco.OwnedReuseSorties + eco.PurchasedHullsCount;
            float avgWpn = totalSorties > 0 ? eco.TotalSpentWeapons / totalSorties : 0f;

            Ui.Label("Income ($" + DebugTheme.F(totalIncome, "0.0") + "M):  Start $" + DebugTheme.F(eco.StartingBalance, "0.0") + "M"
                + "  |  Dist $" + DebugTheme.F(eco.TotalIncomeDistribute, "0.0") + "M"
                + "  |  Kills $" + DebugTheme.F(eco.TotalIncomeKills, "0.0") + "M (" + eco.KillRewardCount + ", avg $" + DebugTheme.F(avgKill, "0.0") + "M)"
                + "  |  Refunds $" + DebugTheme.F(eco.TotalIncomeRefunds, "0.0") + "M (" + eco.RefundCount + " RTBs)",
                DebugTheme.LabelSmall);

            if (eco.KillRewardCount > 0)
            {
                Ui.Label("Kill Breakdown:  "
                    + "Air $" + DebugTheme.F(eco.IncomeKillsAir, "0.0") + "M (" + eco.CountKillsAir + ")"
                    + "  |  Gnd $" + DebugTheme.F(eco.IncomeKillsGround, "0.0") + "M (" + eco.CountKillsGround + ")"
                    + "  |  Ship $" + DebugTheme.F(eco.IncomeKillsShip, "0.0") + "M (" + eco.CountKillsShip + ")"
                    + "  |  Msl $" + DebugTheme.F(eco.IncomeKillsMissile, "0.0") + "M (" + eco.CountKillsMissile + ")"
                    + "   " + DebugTheme.Colored("[Sorties $" + DebugTheme.F(eco.IncomeKillsFromSorties, "0.0") + "M | Surface $" + DebugTheme.F(eco.IncomeKillsFromSurface, "0.0") + "M]", DebugTheme.TextMuted),
                    DebugTheme.LabelSmall);
            }

            Ui.Label("Spent ($" + DebugTheme.F(totalSpent, "0.0") + "M):  Hulls $" + DebugTheme.F(eco.TotalSpentHulls, "0.0") + "M"
                + " (" + eco.PurchasedHullsCount + ", avg $" + DebugTheme.F(avgHull, "0.0") + "M)"
                + "  |  Weapons $" + DebugTheme.F(eco.TotalSpentWeapons, "0.0") + "M"
                + " (" + totalSorties + " sorties, avg $" + DebugTheme.F(avgWpn, "0.0") + "M)",
                DebugTheme.LabelSmall);

            if (totalSorties > 0)
            {
                float freePct = 100f * eco.FreeSurplusSorties / totalSorties;
                float reusePct = 100f * eco.OwnedReuseSorties / totalSorties;
                float buyPct = 100f * eco.PurchasedHullsCount / totalSorties;
                float survivalPct = eco.PurchasedHullsCount > 0
                    ? 100f * Math.Max(0, eco.PurchasedHullsCount - eco.LostOwnedHullsCount) / eco.PurchasedHullsCount
                    : 100f;
                DebugTheme.DrawBar("Free/Owned", (eco.FreeSurplusSorties + eco.OwnedReuseSorties) / (float)totalSorties, DebugTheme.Good,
                    DebugTheme.F(freePct + reusePct, "0") + "% non-buy", 72f);
                Ui.Label("Sortie Sources (" + totalSorties + "):  "
                    + DebugTheme.Colored("Free Surplus " + eco.FreeSurplusSorties + " (" + DebugTheme.F(freePct, "0") + "%)", DebugTheme.Good)
                    + "  |  " + DebugTheme.Colored("Owned Reuse " + eco.OwnedReuseSorties + " (" + DebugTheme.F(reusePct, "0") + "%)", DebugTheme.TextAccent)
                    + "  |  " + DebugTheme.Colored("Fresh Buy " + eco.PurchasedHullsCount + " (" + DebugTheme.F(buyPct, "0") + "%)", DebugTheme.Warn)
                    + "   |   Owned Hangar: " + eco.OwnedAvailableTotal + " rdy / " + eco.OwnedAirborneTotal + " air (lost " + eco.LostOwnedHullsCount + ", surv " + DebugTheme.F(survivalPct, "0") + "%)",
                    DebugTheme.LabelSmall);
            }

            Ui.EndVertical();
        }

        private void DrawLastDecisionCard(in DirectorEconomy.WalletSnapshot eco)
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("LAST SORTIE ECONOMIC DECISION", DebugTheme.Section);

            DirectorEconomy.LastDecisionSnapshot d = eco.LastDecision;
            if (!d.Valid)
            {
                Ui.Label("No economic sortie decisions evaluated yet.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            string roleName = d.Role != MissionType.None ? MissionTypes.Name(d.Role) : "SORTIE";
            Ui.BeginHorizontal();
            DebugTheme.DrawBadge(d.Blocked ? "BLOCKED" : d.SourceTag,
                d.Blocked ? DebugTheme.Bad : (d.SourceTag == "BUY" ? DebugTheme.Warn : (d.SourceTag == "OWNED" ? DebugTheme.TextAccent : DebugTheme.Good)),
                62f);
            if (d.Blocked)
            {
                Ui.Label("t=" + DebugTheme.F(d.Time, "0.0") + "s  "
                    + DebugTheme.Colored(roleName + " #" + d.RequestId, DebugTheme.ColorOf(d.Role))
                    + "  —  cheapest needed $" + DebugTheme.F(d.CheapestBlockedCost, "0.0") + "M"
                    + "  (tgtVal $" + DebugTheme.F(d.TargetValue, "0") + "M, lossP " + DebugTheme.F(d.EstimatedLossProb * 100f, "0") + "%)",
                    DebugTheme.Label);
            }
            else
            {
                Ui.Label("t=" + DebugTheme.F(d.Time, "0.0") + "s  "
                    + DebugTheme.Colored(roleName + " #" + d.RequestId, DebugTheme.ColorOf(d.Role))
                    + " -> " + DebugTheme.Colored(d.UnitName, DebugTheme.TextPrimary)
                    + "  (hull $" + DebugTheme.F(d.HullCost, "0.0") + "M + wpn $" + DebugTheme.F(d.WeaponCost, "0.0") + "M"
                    + ", ROI " + DebugTheme.F(d.Audit.WinningRoiFactor, "0.00") + "x"
                    + ", tgtVal $" + DebugTheme.F(d.TargetValue, "0") + "M, lossP " + DebugTheme.F(d.EstimatedLossProb * 100f, "0") + "%)",
                    DebugTheme.Label);
            }
            Ui.EndHorizontal();

            Ui.Label("Option Filter Audit:  "
                + DebugTheme.Colored("Affordable " + d.Audit.AffordableOptions, DebugTheme.Good)
                + "  |  Blocked by: Cash " + d.Audit.BlockedCash
                + ", Reserve " + d.Audit.BlockedReserve
                + ", HullCap " + d.Audit.BlockedHullCap
                + ", Savings " + d.Audit.BlockedSavings,
                DebugTheme.LabelSmall);

            Ui.EndVertical();
        }

        private void DrawSortiesCard(FactionHQ hq, Action<uint> onSelectBot)
        {
            DirectorEconomy.CopySorties(hq, _sortiesScratch);
            DirectorEconomy.CopyRoleRollups(hq, _rolesScratch);

            int activeCount = 0;
            int doneCount = 0;
            for (int i = 0; i < _sortiesScratch.Count; i++)
            {
                if (_sortiesScratch[i].Outcome == SortieEconOutcome.Active) activeCount++;
                else doneCount++;
            }

            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            if (Ui.Button((_showSorties ? "v " : "> ") + "SORTIE PROFITABILITY (" + activeCount + " air / " + doneCount + " done)", DebugTheme.Section, GUILayout.ExpandWidth(false)))
            {
                _showSorties = !_showSorties;
            }
            GUILayout.FlexibleSpace();
            if (_showSorties)
            {
                DrawSortieFilterButton("All", SortieFilter.All);
                DrawSortieFilterButton("Active", SortieFilter.Active);
                DrawSortieFilterButton("Done", SortieFilter.Done);
                DrawSortieFilterButton("Combat", SortieFilter.Combat);
            }
            Ui.EndHorizontal();

            if (_showSorties)
            {
                if (_sortiesScratch.Count == 0)
                {
                    Ui.Label("No tracked AI sorties yet.", DebugTheme.LabelMuted);
                }
                else
                {
                    // Compact By-Role Rollup strip
                    if (_rolesScratch.Count > 0)
                    {
                        Ui.BeginHorizontal();
                        if (Ui.Button((_showRoleRollup ? "v " : "> ") + "By Role (" + _rolesScratch.Count + ")", DebugTheme.LabelBold, GUILayout.ExpandWidth(false)))
                        {
                            _showRoleRollup = !_showRoleRollup;
                        }
                        GUILayout.FlexibleSpace();
                        Ui.Label("Sort:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
                        DrawSortieSortButton("Recent", SortieSort.Recent);
                        DrawSortieSortButton("Net$", SortieSort.NetDesc);
                        DrawSortieSortButton("Rev$", SortieSort.RevDesc);
                        DrawSortieSortButton("Cost$", SortieSort.CostDesc);
                        DrawSortieSortButton("$/m", SortieSort.RateDesc);
                        DrawSortieSortButton("Dur", SortieSort.DurDesc);
                        Ui.EndHorizontal();

                        if (_showRoleRollup)
                        {
                            Ui.BeginHorizontal();
                            Ui.Label("Role", DebugTheme.LabelSmall, GUILayout.Width(96f));
                            Ui.Label("Air/Done/Lost", DebugTheme.LabelSmall, GUILayout.Width(82f));
                            Ui.Label("Avg Dur", DebugTheme.LabelSmall, GUILayout.Width(56f));
                            Ui.Label("Bought $", DebugTheme.LabelSmall, GUILayout.Width(64f));
                            Ui.Label("Used $", DebugTheme.LabelSmall, GUILayout.Width(64f));
                            Ui.Label("Rev $", DebugTheme.LabelSmall, GUILayout.Width(64f));
                            Ui.Label("Net $", DebugTheme.LabelSmall, GUILayout.Width(72f));
                            Ui.Label("ROI", DebugTheme.LabelSmall, GUILayout.Width(64f));
                            Ui.Label("Kills", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                            Ui.EndHorizontal();

                            for (int i = 0; i < _rolesScratch.Count; i++)
                            {
                                DirectorEconomy.RoleEconRow r = _rolesScratch[i];
                                string roleLabel = r.IsPlayer ? "Player" : r.NeverAssigned ? "No task" : r.Role != MissionType.None ? MissionTypes.Name(r.Role) : r.IsSupport ? "Transport" : "Mission";
                                if (r.IsSupport) roleLabel += " [SUP]";
                                Color netCol = r.IsSupport
                                    ? DebugTheme.TextMuted
                                    : (r.NetProfit >= 0.05f ? DebugTheme.Good : (r.NetProfit <= -0.05f ? DebugTheme.Bad : DebugTheme.TextPrimary));
                                string netSign = r.NetProfit >= 0f ? "+" : "";
                                // Support earns no kills: its price per minute in the air instead of a return.
                                string roiStr = r.IsSupport ? (float.IsNaN(r.CostPerMin) ? "-" : "$" + DebugTheme.F(r.CostPerMin, "0.0") + "/m")
                                    : float.IsPositiveInfinity(r.Roi) ? "INF"
                                    : (r.Roi > 0.001f ? DebugTheme.F(r.Roi, "0.00") + "x" : "-");
                                Ui.BeginHorizontal();
                                Ui.Label(DebugTheme.Colored(roleLabel, DebugTheme.ColorOf(r.Role)), DebugTheme.LabelSmall, GUILayout.Width(96f));
                                Ui.Label(r.ActiveCount + "/" + r.CompletedCount + "/" + r.LostCount, DebugTheme.LabelSmall, GUILayout.Width(82f));
                                Ui.Label(SortieEconMetrics.FormatDuration(r.AvgDurationSec), DebugTheme.LabelSmall, GUILayout.Width(56f));
                                Ui.Label("$" + DebugTheme.F(r.HullInvestment, "0.0") + "M", DebugTheme.LabelSmall, GUILayout.Width(64f));
                                Ui.Label("$" + DebugTheme.F(r.OperatingCost, "0.0") + "M", DebugTheme.LabelSmall, GUILayout.Width(64f));
                                Ui.Label("$" + DebugTheme.F(r.TotalRevenue, "0.0") + "M", DebugTheme.LabelSmall, GUILayout.Width(64f));
                                Ui.Label(DebugTheme.Colored(netSign + "$" + DebugTheme.F(r.NetProfit, "0.0") + "M", netCol), DebugTheme.LabelSmall, GUILayout.Width(72f));
                                Ui.Label(roiStr, DebugTheme.LabelSmall, GUILayout.Width(64f));
                                Ui.Label(r.TotalKills.ToString(), DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                                Ui.EndHorizontal();
                            }
                            GUILayout.Space(4);
                        }
                    }

                    SortSortieList(_sortiesScratch, _sortieSort);

                    Ui.BeginHorizontal();
                    Ui.Label("St", DebugTheme.LabelSmall, GUILayout.Width(48f));
                    Ui.Label("Unit", DebugTheme.LabelSmall, GUILayout.Width(132f));
                    Ui.Label("Role / Src", DebugTheme.LabelSmall, GUILayout.Width(96f));
                    Ui.Label("Dur", DebugTheme.LabelSmall, GUILayout.Width(44f));
                    Ui.Label("Cost", DebugTheme.LabelSmall, GUILayout.Width(72f));
                    Ui.Label("Rev (Kills)", DebugTheme.LabelSmall, GUILayout.Width(118f));
                    Ui.Label("Net $", DebugTheme.LabelSmall, GUILayout.Width(68f));
                    Ui.Label("$/min", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                    Ui.EndHorizontal();

                    int shown = 0;
                    for (int i = 0; i < _sortiesScratch.Count && shown < 32; i++)
                    {
                        DirectorEconomy.SortieEconSnapshot r = _sortiesScratch[i];
                        if (!MatchesSortieFilter(in r))
                        {
                            continue;
                        }
                        shown++;
                        Ui.BeginHorizontal();

                        string stBadge = r.Outcome == SortieEconOutcome.Active
                            ? (r.IsWarmup ? "NEW" : "AIR")
                            : (r.Outcome == SortieEconOutcome.Rtb ? "RTB" : (r.LostOwnedHull ? "LOST*" : "LOST"));
                        Color stCol = r.Outcome == SortieEconOutcome.Active
                            ? (r.IsWarmup ? DebugTheme.Neutral : DebugTheme.TextAccent)
                            : (r.Outcome == SortieEconOutcome.Rtb ? DebugTheme.Good : DebugTheme.Bad);
                        DebugTheme.DrawBadge(stBadge, stCol, 46f);

                        string unitLabel = r.UnitName + " #" + r.UnitId;
                        if (r.Outcome == SortieEconOutcome.Active && !r.IsPlayer && onSelectBot != null)
                        {
                            if (Ui.Button(unitLabel, DebugTheme.ChipButton, GUILayout.Width(130f)))
                            {
                                onSelectBot(r.UnitId);
                            }
                        }
                        else
                        {
                            Ui.Label(unitLabel, DebugTheme.LabelSmall, GUILayout.Width(130f));
                        }

                        string roleStr = r.IsPlayer ? "Player" : r.NeverAssigned ? "No task" : r.Role != MissionType.None ? MissionTypes.Name(r.Role) : r.IsSupport ? "Transp" : "Msn";
                        string srcStr = r.IsSupport ? "SUP" : SortieEconMetrics.SourceTag(r.Source);
                        Ui.Label(roleStr + " " + DebugTheme.Colored(srcStr, r.Source == SortieHullSource.Bought ? DebugTheme.Warn : DebugTheme.TextMuted),
                            DebugTheme.LabelSmall, GUILayout.Width(96f));

                        Ui.Label(SortieEconMetrics.FormatDuration(r.DurationSec), DebugTheme.LabelSmall, GUILayout.Width(44f));

                        string costStr = r.HullLoss > 0.05f
                            ? "$" + DebugTheme.F(r.HullLoss, "0") + "+" + DebugTheme.F(r.NetWeaponsCost, "0") + "M"
                            : "$" + DebugTheme.F(r.OperatingCost, "0.0") + "M";
                        Ui.Label(costStr, DebugTheme.LabelSmall, GUILayout.Width(72f));

                        string killsStr = FormatKillsCompact(in r);
                        string revStr = "$" + DebugTheme.F(r.TotalRevenue, "0.0") + "M" + (killsStr.Length > 0 ? " (" + killsStr + ")" : "");
                        Ui.Label(r.TotalRevenue > 0.05f ? DebugTheme.Colored(revStr, DebugTheme.Good) : revStr,
                            DebugTheme.LabelSmall, GUILayout.Width(118f));

                        Color netCol = r.Outcome == SortieEconOutcome.Active || r.IsSupport
                            ? DebugTheme.TextMuted
                            : (r.NetProfit >= 0.05f ? DebugTheme.Good : (r.NetProfit <= -0.05f ? DebugTheme.Bad : DebugTheme.TextPrimary));
                        string netSign = r.NetProfit >= 0f ? "+" : "";
                        Ui.Label(DebugTheme.Colored(netSign + "$" + DebugTheme.F(r.NetProfit, "0.0") + "M", netCol),
                            DebugTheme.LabelSmall, GUILayout.Width(68f));

                        string rateStr = float.IsNaN(r.RevPerMin) ? "-" : "$" + DebugTheme.F(r.RevPerMin, "0.0") + "/m";
                        Ui.Label(rateStr, DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));

                        Ui.EndHorizontal();
                    }
                    if (shown == 0)
                    {
                        Ui.Label("No sorties match this filter yet.", DebugTheme.LabelMuted);
                    }
                }
            }
            Ui.EndVertical();
        }

        private void DrawAirframesCard(FactionHQ hq)
        {
            DirectorEconomy.CopyAirframeStats(hq, _airframesScratch);
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            if (Ui.Button((_showAirframes ? "v " : "> ") + "FLEET & SPEND BY AIRFRAME (" + _airframesScratch.Count + ")", DebugTheme.Section, GUILayout.ExpandWidth(false)))
            {
                _showAirframes = !_showAirframes;
            }
            GUILayout.FlexibleSpace();
            Ui.EndHorizontal();

            if (_showAirframes)
            {
                if (_airframesScratch.Count == 0)
                {
                    Ui.Label("No Director sorties launched yet.", DebugTheme.LabelMuted);
                }
                else
                {
                    Ui.BeginHorizontal();
                    Ui.Label("Airframe", DebugTheme.LabelSmall, GUILayout.Width(122f));
                    Ui.Label("F/R/B", DebugTheme.LabelSmall, GUILayout.Width(58f));
                    Ui.Label("Bought $", DebugTheme.LabelSmall, GUILayout.Width(62f));
                    Ui.Label("Lost $", DebugTheme.LabelSmall, GUILayout.Width(62f));
                    Ui.Label("Wpn(net)", DebugTheme.LabelSmall, GUILayout.Width(64f));
                    Ui.Label("Rev $", DebugTheme.LabelSmall, GUILayout.Width(62f));
                    Ui.Label("Net $", DebugTheme.LabelSmall, GUILayout.Width(68f));
                    Ui.Label("Kills", DebugTheme.LabelSmall, GUILayout.Width(38f));
                    Ui.Label("AvgDur", DebugTheme.LabelSmall, GUILayout.Width(48f));
                    Ui.Label("Owned (R/A/L)", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                    Ui.EndHorizontal();

                    for (int i = 0; i < _airframesScratch.Count; i++)
                    {
                        DirectorEconomy.AirframeEconRow r = _airframesScratch[i];
                        float netWpn = SortieEconMetrics.NetWeaponsCost(r.SpentWeapons, r.Refunds);
                        float netProfit = r.KillRevenue - r.LostHullValue - netWpn;
                        Color netCol = netProfit >= 0.05f ? DebugTheme.Good : (netProfit <= -0.05f ? DebugTheme.Bad : DebugTheme.TextPrimary);
                        string netSign = netProfit >= 0f ? "+" : "";
                        Ui.BeginHorizontal();
                        Ui.Label(r.Name, DebugTheme.Label, GUILayout.Width(122f));
                        Ui.Label(r.FreeSorties + "/" + r.ReuseSorties + "/" + r.BoughtSorties, DebugTheme.LabelSmall, GUILayout.Width(58f));
                        string hullStr = r.SpentHulls > 0.05f
                            ? DebugTheme.Colored("$" + DebugTheme.F(r.SpentHulls, "0.0") + "M", DebugTheme.Warn)
                            : "$0.0M";
                        Ui.Label(hullStr, DebugTheme.LabelSmall, GUILayout.Width(62f));
                        Ui.Label("$" + DebugTheme.F(r.LostHullValue, "0.0") + "M", DebugTheme.LabelSmall, GUILayout.Width(62f));
                        Ui.Label("$" + DebugTheme.F(netWpn, "0.0") + "M", DebugTheme.LabelSmall, GUILayout.Width(64f));
                        string revStr = r.KillRevenue > 0.05f
                            ? DebugTheme.Colored("$" + DebugTheme.F(r.KillRevenue, "0.0") + "M", DebugTheme.Good)
                            : "$0.0M";
                        Ui.Label(revStr, DebugTheme.LabelSmall, GUILayout.Width(62f));
                        Ui.Label(DebugTheme.Colored(netSign + "$" + DebugTheme.F(netProfit, "0.0") + "M", netCol), DebugTheme.LabelSmall, GUILayout.Width(68f));
                        Ui.Label(r.KillsTotal.ToString(), DebugTheme.LabelSmall, GUILayout.Width(38f));
                        Ui.Label(r.AvgDurationSec > 0.5f ? SortieEconMetrics.FormatDuration(r.AvgDurationSec) : "-", DebugTheme.LabelSmall, GUILayout.Width(48f));
                        Ui.Label(r.OwnedReady + "/" + r.OwnedAirborne + "/" + r.LostOwned, DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                        Ui.EndHorizontal();
                    }
                }
            }
            Ui.EndVertical();
        }

        private void DrawLedgerCard(FactionHQ hq)
        {
            DirectorEconomy.CopyEvents(hq, _eventsScratch);
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            if (Ui.Button((_showLedger ? "v " : "> ") + "ECONOMIC LEDGER (" + _eventsScratch.Count + ")", DebugTheme.Section, GUILayout.ExpandWidth(false)))
            {
                _showLedger = !_showLedger;
            }
            GUILayout.FlexibleSpace();
            DrawFilterButton("All", LedgerFilter.All);
            DrawFilterButton("Sorties", LedgerFilter.Sorties);
            DrawFilterButton("Hulls", LedgerFilter.Hulls);
            DrawFilterButton("Kills", LedgerFilter.Kills);
            DrawFilterButton("Blocks", LedgerFilter.Blocks);
            DrawFilterButton("Posture", LedgerFilter.Posture);
            DrawFilterButton("Income", LedgerFilter.Income);
            Ui.EndHorizontal();

            if (_showLedger)
            {
                int shown = 0;
                for (int i = 0; i < _eventsScratch.Count && shown < 28; i++)
                {
                    DirectorEconomy.EconomyEvent ev = _eventsScratch[i];
                    if (!MatchesFilter(ev.Kind))
                    {
                        continue;
                    }
                    shown++;
                    Ui.BeginHorizontal();
                    Ui.Label(DebugTheme.F(ev.Time, "0.0") + "s", DebugTheme.LabelSmall, GUILayout.Width(48f));
                    DebugTheme.DrawBadge(ev.Badge, EventColor(ev.Kind), 56f);
                    string deltaStr = "";
                    if (ev.Delta > 0.004f)
                    {
                        string fmt = ev.Delta < 1f ? "0.00" : "0.0";
                        deltaStr = DebugTheme.Colored(" +$" + DebugTheme.F(ev.Delta, fmt) + "M", DebugTheme.Good);
                    }
                    else if (ev.Delta < -0.004f)
                    {
                        float mag = -ev.Delta;
                        string fmt = mag < 1f ? "0.00" : "0.0";
                        deltaStr = DebugTheme.Colored(" -$" + DebugTheme.F(mag, fmt) + "M", DebugTheme.Warn);
                    }
                    Ui.Label(ev.Summary + deltaStr + "  " + DebugTheme.Colored("[bal $" + DebugTheme.F(ev.BalanceAfter, "0.0") + "M]", DebugTheme.TextMuted),
                        DebugTheme.LabelSmall);
                    Ui.EndHorizontal();
                }
                if (shown == 0)
                {
                    Ui.Label("No events match this filter yet.", DebugTheme.LabelMuted);
                }
            }
            Ui.EndVertical();
        }

        private void DrawFilterButton(string label, LedgerFilter f)
        {
            if (Ui.Button(label, _filter == f ? DebugTheme.TabActive : DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                _filter = f;
            }
        }

        private void DrawSortieFilterButton(string label, SortieFilter f)
        {
            if (Ui.Button(label, _sortieFilter == f ? DebugTheme.TabActive : DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                _sortieFilter = f;
            }
        }

        private void DrawSortieSortButton(string label, SortieSort s)
        {
            if (Ui.Button(label, _sortieSort == s ? DebugTheme.TabActive : DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
            {
                _sortieSort = s;
            }
        }

        private bool MatchesSortieFilter(in DirectorEconomy.SortieEconSnapshot r)
        {
            switch (_sortieFilter)
            {
                case SortieFilter.Active: return r.Outcome == SortieEconOutcome.Active;
                case SortieFilter.Done: return r.Outcome != SortieEconOutcome.Active;
                case SortieFilter.Combat: return !r.IsSupport;
                default: return true;
            }
        }

        private static void SortSortieList(List<DirectorEconomy.SortieEconSnapshot> list, SortieSort sort)
        {
            switch (sort)
            {
                case SortieSort.NetDesc:
                    list.Sort((a, b) => b.NetProfit.CompareTo(a.NetProfit));
                    break;
                case SortieSort.RevDesc:
                    list.Sort((a, b) => b.TotalRevenue.CompareTo(a.TotalRevenue));
                    break;
                case SortieSort.CostDesc:
                    list.Sort((a, b) => b.OperatingCost.CompareTo(a.OperatingCost));
                    break;
                case SortieSort.RateDesc:
                    list.Sort((a, b) =>
                    {
                        float ra = float.IsNaN(a.RevPerMin) ? -1f : a.RevPerMin;
                        float rb = float.IsNaN(b.RevPerMin) ? -1f : b.RevPerMin;
                        return rb.CompareTo(ra);
                    });
                    break;
                case SortieSort.DurDesc:
                    list.Sort((a, b) => b.DurationSec.CompareTo(a.DurationSec));
                    break;
                default:
                    // Recent: already newest-first from CopySorties.
                    break;
            }
        }

        private static string FormatKillsCompact(in DirectorEconomy.SortieEconSnapshot r)
        {
            if (r.TotalKills <= 0) return "";
            string s = "";
            if (r.KillsAir > 0) s += r.KillsAir + "A";
            if (r.KillsGround > 0) s += (s.Length > 0 ? " " : "") + r.KillsGround + "G";
            if (r.KillsShip > 0) s += (s.Length > 0 ? " " : "") + r.KillsShip + "S";
            if (r.KillsMissile > 0) s += (s.Length > 0 ? " " : "") + r.KillsMissile + "M";
            return s;
        }

        private bool MatchesFilter(DirectorEconomy.EconomyEventKind kind)
        {
            switch (_filter)
            {
                case LedgerFilter.Sorties: return kind == DirectorEconomy.EconomyEventKind.Sortie || kind == DirectorEconomy.EconomyEventKind.HullBuy;
                case LedgerFilter.Hulls: return kind == DirectorEconomy.EconomyEventKind.HullBuy;
                case LedgerFilter.Kills: return kind == DirectorEconomy.EconomyEventKind.Kill;
                case LedgerFilter.Blocks: return kind == DirectorEconomy.EconomyEventKind.Block;
                case LedgerFilter.Posture: return kind == DirectorEconomy.EconomyEventKind.Posture;
                case LedgerFilter.Income: return kind == DirectorEconomy.EconomyEventKind.Distribute || kind == DirectorEconomy.EconomyEventKind.Refund || kind == DirectorEconomy.EconomyEventKind.Kill;
                default: return true;
            }
        }

        private static Color PostureColor(BudgetPosture p)
        {
            switch (p)
            {
                case BudgetPosture.Flush: return DebugTheme.Good;
                case BudgetPosture.Balanced: return DebugTheme.TextAccent;
                case BudgetPosture.Frugal: return DebugTheme.Warn;
                default: return DebugTheme.Bad;
            }
        }

        private static string ShortPosture(BudgetPosture p)
        {
            switch (p)
            {
                case BudgetPosture.Flush: return "FLSH";
                case BudgetPosture.Balanced: return "BAL";
                case BudgetPosture.Frugal: return "FRUG";
                default: return "AUST";
            }
        }

        private static Color EventColor(DirectorEconomy.EconomyEventKind kind)
        {
            switch (kind)
            {
                case DirectorEconomy.EconomyEventKind.Posture: return DebugTheme.TextAccent;
                case DirectorEconomy.EconomyEventKind.HullBuy: return DebugTheme.Warn;
                case DirectorEconomy.EconomyEventKind.Sortie: return DebugTheme.Neutral;
                case DirectorEconomy.EconomyEventKind.Block: return DebugTheme.Bad;
                case DirectorEconomy.EconomyEventKind.Distribute:
                case DirectorEconomy.EconomyEventKind.Refund:
                case DirectorEconomy.EconomyEventKind.Kill:
                    return DebugTheme.Good;
                default: return DebugTheme.Neutral;
            }
        }
    }
}
