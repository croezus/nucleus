using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Net;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// AI Director Inspector tab: visualizes Faction Role Pools, Active Packages (clickable members),
    /// Mission Request Queue with human-readable "how &amp; why" explanations, SortieFactory demands/spawns,
    /// and a live filterable Decision Feed.
    /// </summary>
    internal sealed class DirectorTab
    {
        private enum QueueFilter { All, Active, Waiting, Rejected }
        private enum FeedFilter { All, Request, Risk, Package, Sortie }

        private string _selectedFaction;
        private QueueFilter _queueFilter = QueueFilter.All;
        private FeedFilter _feedFilter = FeedFilter.All;
        private bool _showSortie = true;
        private bool _showFeed = true;
        private Vector2 _scroll;

        private readonly List<MissionRequest> _sortedRequests = new List<MissionRequest>(32);
        private readonly List<SortieFactory.PendingInfo> _pendingScratch = new List<SortieFactory.PendingInfo>(16);
        private readonly List<(string Name, int Available, int Airborne)> _ownedScratch = new List<(string, int, int)>(16);

        public string ActiveFactionName => _selectedFaction;

        public void Draw(Action<uint> onSelectBot, Action<string> onOpenEconomy = null, Action<string> onOpenLogistics = null)
        {
            if (NetRole.IsPureClient)
            {
                DrawRemote(onSelectBot, onOpenEconomy, onOpenLogistics);
                return;
            }
            if (!DirectorConfig.On)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label(DebugTheme.Colored("AI Director is OFF", DebugTheme.Warn), DebugTheme.Title);
                Ui.Label("Enable [Director] Enabled = true in config to activate operational planning.", DebugTheme.LabelMuted);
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
            if (s == null)
            {
                return;
            }

            _scroll = Ui.BeginScrollView(_scroll);
            DrawOverviewAndPools(s);
            DrawEconomyCard(s, onOpenEconomy);
            DrawPackages(s, onSelectBot);
            DrawLogistics(s.Name, LogisticsSnapshot.Summary(s.Hq), onOpenLogistics);
            DrawRequestQueue(s);
            DrawSortieSection(s);
            DrawDecisionFeed(s);
            Ui.EndScrollView();
        }

        private void DrawRemote(Action<uint> onSelectBot, Action<string> onOpenEconomy, Action<string> onOpenLogistics)
        {
            DebugDirectorSnap snap = ClientDebugState.Director;
            if (!ClientDebugState.Allowed || snap == null || snap.Factions.Count == 0)
            {
                DebugTheme.DrawClientStatusCard("AI Director");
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
                bool active = string.Equals(fname, _selectedFaction, StringComparison.Ordinal);
                if (Ui.Button(fname, active ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _selectedFaction = fname;
                }
            }
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge("REMOTE", DebugTheme.Good);
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);

            // Overview & Pools
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("DIRECTOR OVERVIEW — " + snap.ActiveFaction, DebugTheme.Section);
            Ui.Label("Ticks: " + snap.Ticks + " (" + DebugTheme.F(snap.LastMs, "0.00") + " ms)  |  Obj: " + snap.Objectives
                + "  |  Candidates: " + snap.Candidates + "  |  Known Ground: " + snap.KnownGround + "  |  Enemy Air: " + snap.EnemyAir,
                DebugTheme.LabelSmall);
            Ui.Label("Stock: " + snap.StockSpawnable + "/" + snap.StockTotal + " (keep " + snap.StockKeepPerType + "/type)"
                + "  |  Friendly Players: " + snap.FriendlyPlayers + (snap.PlayerAwacs ? " [AWACS]" : ""), DebugTheme.LabelSmall);
            for (int i = 0; i < snap.Pools.Count; i++)
            {
                DebugPoolRow p = snap.Pools[i];
                float ratio = p.Cap > 0.01f ? p.Active / p.Cap : 0f;
                DebugTheme.DrawBar(p.Role, ratio, ratio >= 0.95f ? DebugTheme.Warn : DebugTheme.Good,
                    DebugTheme.F(p.Active, "0.#") + " / " + DebugTheme.F(p.Cap, "0.#"), 56f);
            }
            Ui.EndVertical();

            // Compact Economy Card
            if (snap.EconomyOn)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.BeginHorizontal();
                Ui.Label("ECONOMY SUMMARY", DebugTheme.Section);
                GUILayout.FlexibleSpace();
                if (onOpenEconomy != null && Ui.Button("Open Economy Tab ->", DebugTheme.Button, GUILayout.ExpandWidth(false)))
                {
                    onOpenEconomy(snap.ActiveFaction);
                }
                Ui.EndHorizontal();
                Ui.Label("Posture: " + DebugTheme.Colored(snap.Posture, DebugTheme.TextPrimary)
                    + "  |  Funds: $" + DebugTheme.F(snap.Treasury, "0.0") + "M"
                    + "  |  5m Net: $" + DebugTheme.F(snap.Net5m, "+0.0;-0.0;0.0") + "M/m"
                    + "  |  " + snap.SpendCapText, DebugTheme.LabelSmall);
                Ui.EndVertical();
            }

            // Active Packages
            Ui.BeginVertical(DebugTheme.Card);
            for (int i = 0; i < snap.Operations.Count; i++)
            {
                Ui.Label(snap.Operations[i], DebugTheme.LabelSmall);
            }
            Ui.Label("ACTIVE PACKAGES (" + snap.Packages.Count + ")", DebugTheme.Section);
            if (snap.Packages.Count == 0)
            {
                Ui.Label("No active packages.", DebugTheme.LabelMuted);
            }
            for (int i = 0; i < snap.Packages.Count; i++)
            {
                DebugPackageRow pkg = snap.Packages[i];
                string flags = (pkg.Suppressing ? " [SUPP]" : "") + (pkg.WaitingForEscort ? " [WAIT ESC]" : "") + (pkg.WaitingForSlots ? " [WAIT SLOT]" : "")
                    + (!pkg.Pushed && pkg.PushRemaining > 0.5f ? " (PUSH " + DebugTheme.F(pkg.PushRemaining, "0") + "s)" : "");
                Ui.Label(DebugTheme.Colored("PKG#" + pkg.Id + " " + DirectorExplain.MissionTag(pkg.Type, pkg.TaskId), DebugTheme.ColorOf(pkg.Type))
                    + flags + (string.IsNullOrEmpty(pkg.Slots) ? "" : "  " + pkg.Slots), DebugTheme.LabelSmall);
                Ui.BeginHorizontal();
                for (int m = 0; m < pkg.Members.Count; m++)
                {
                    DebugPackageMemberRow mem = pkg.Members[m];
                    string mLabel = mem.Label + " [" + MissionTypes.Name(mem.Role) + "]" + (string.IsNullOrEmpty(mem.PairText) ? "" : " " + mem.PairText);
                    if (Ui.Button(mLabel, DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
                    {
                        onSelectBot?.Invoke(mem.BotId);
                    }
                }
                Ui.EndHorizontal();
            }
            Ui.EndVertical();

            DrawLogistics(snap.ActiveFaction, snap.LogiSummary, onOpenLogistics);

            // Requests
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("MISSION REQUESTS (" + snap.Requests.Count + ")", DebugTheme.Section);
            for (int i = 0; i < snap.Requests.Count; i++)
            {
                DebugRequestRow rq = snap.Requests[i];
                Ui.Label(DebugTheme.Colored("[" + rq.State + "] ", DebugTheme.ColorOf(rq.State))
                    + "#" + rq.Id + " " + DirectorExplain.MissionTag(rq.Type, rq.TaskId)
                    + "  prio " + DebugTheme.F(rq.Priority, "0.0")
                    + "  risk " + DirectorExplain.Pct(rq.Risk)
                    + (string.IsNullOrEmpty(rq.Reason) ? "" : "  — " + rq.Reason), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();

            // Pending Sorties
            if (snap.PendingSorties.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("PENDING SORTIES (" + snap.PendingSorties.Count + ")", DebugTheme.Section);
                for (int i = 0; i < snap.PendingSorties.Count; i++)
                {
                    DebugPendingSortieRow ps = snap.PendingSorties[i];
                    Ui.Label("  " + ps.Role + " " + ps.Airframe + " (" + ps.Airbase + ", " + DebugTheme.F(ps.Age, "0") + "s)", DebugTheme.LabelSmall);
                }
                Ui.EndVertical();
            }

            // Decision Feed
            if (snap.Decisions.Count > 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("DECISION FEED (" + snap.Decisions.Count + ")", DebugTheme.Section);
                for (int i = snap.Decisions.Count - 1; i >= 0; i--)
                {
                    DebugDecisionRow d = snap.Decisions[i];
                    Ui.Label("[" + DebugTheme.F(d.Time, "0.0") + "s] " + d.Kind + ": " + d.Summary, DebugTheme.LabelSmall);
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
                bool active = ReferenceEquals(st, current);
                if (Ui.Button(st.Name + " (" + st.Packages.Count + " pkg)", active ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _selectedFaction = st.Name;
                    current = st;
                }
            }
            GUILayout.FlexibleSpace();
            Ui.Label("Posture: " + DebugTheme.Colored(DirectorConfig.PrioritySet.Value.ToUpperInvariant(), DebugTheme.TextAccent)
                + "   Tick: " + DebugTheme.F(current.LastMs, "0.00") + " ms", DebugTheme.LabelSmall, GUILayout.ExpandWidth(false));
            Ui.EndHorizontal();
            return current;
        }

        private void DrawEconomyCard(FactionDirector.DirectorState s, Action<string> onOpenEconomy)
        {
            DirectorEconomy.WalletSnapshot eco = DirectorEconomy.Snapshot(s.Hq);
            if (!eco.Enabled)
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("DIRECTOR ECONOMY", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            Color pCol = eco.Posture == BudgetPosture.Flush ? DebugTheme.Good
                : eco.Posture == BudgetPosture.Balanced ? DebugTheme.TextAccent
                : eco.Posture == BudgetPosture.Frugal ? DebugTheme.Warn
                : DebugTheme.Bad;
            float slots = eco.AiSlots > 1f ? eco.AiSlots : 1f;
            float perSlot = eco.Balance / slots;
            Ui.Label("Posture: " + DebugTheme.Colored(EconomyEvaluator.PostureName(eco.Posture), pCol)
                + "   Balance: " + DebugTheme.Colored("$" + DebugTheme.F(eco.Balance, "0.0") + "M", DebugTheme.TextPrimary)
                + " ($" + DebugTheme.F(perSlot, "0.0") + "M/slot, " + DebugTheme.F(slots, "0") + " combat slots, rsv $" + DebugTheme.F(eco.OperatingReserve, "0") + "M)"
                + "   FactionFunds: $" + DebugTheme.F(eco.FactionFunds, "0.0") + "M", DebugTheme.LabelSmall);
            if (onOpenEconomy != null && Ui.Button("Details ->", DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
            {
                onOpenEconomy(s.Name);
            }
            Ui.EndHorizontal();

            string savings = eco.SavingsTarget > 0f ? "   SavingFor: $" + DebugTheme.F(eco.SavingsTarget, "0.0") + "M" : "";
            Ui.Label("Income: Dist $" + DebugTheme.F(eco.TotalIncomeDistribute, "0.0") + "M"
                + "  Kills $" + DebugTheme.F(eco.TotalIncomeKills, "0.0") + "M"
                + "  Refunds $" + DebugTheme.F(eco.TotalIncomeRefunds, "0.0") + "M"
                + "  |  Spent: Hulls $" + DebugTheme.F(eco.TotalSpentHulls, "0.0") + "M"
                + "  Weapons $" + DebugTheme.F(eco.TotalSpentWeapons, "0.0") + "M"
                + savings, DebugTheme.LabelSmall);

            Ui.Label("Owned Hangar: " + eco.OwnedAvailableTotal + " ready, " + eco.OwnedAirborneTotal
                + " airborne (bought " + eco.PurchasedHullsCount + ", lost " + eco.LostOwnedHullsCount
                + ", unfunded blocks " + eco.UnfundedBlocks + ")", DebugTheme.LabelMuted);

            DirectorEconomy.CopyOwnedSummary(s.Hq, _ownedScratch);
            if (_ownedScratch.Count > 0)
            {
                string line = "  Fleet: ";
                for (int i = 0; i < _ownedScratch.Count; i++)
                {
                    if (i > 0) line += ", ";
                    line += _ownedScratch[i].Name + " (" + _ownedScratch[i].Available + " rdy / " + _ownedScratch[i].Airborne + " air)";
                }
                Ui.Label(line, DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private void DrawOverviewAndPools(FactionDirector.DirectorState s)
        {
            SortieFactory.PoolSnapshot snap = SortieFactory.GetSnapshot(s.Hq);
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("OPERATIONAL OVERVIEW & ROLE POOLS", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            Ui.Label("Free Candidates: " + DebugTheme.Colored(s.LastCandidateCount.ToString(), DebugTheme.TextPrimary)
                + "   Known Ground: " + s.LastKnownGround
                + "   Enemy Air: " + s.LastEnemyAir
                + "   Objectives: " + s.Objectives, DebugTheme.LabelSmall);
            Ui.EndHorizontal();

            if (snap.Valid)
            {
                int lim = Math.Max(0, (int)Math.Floor(snap.Limit));
                float combatFrac = lim > 0 ? snap.WeightedActive / (float)lim : 0f;
                Color slotCol = snap.FreeSlots > 0 ? DebugTheme.Good : DebugTheme.Warn;
                string slotLabel = snap.SeparateLogisticsPool ? "Combat AI" : "AI Slots";
                string slotText = snap.UcavActive > 0
                    ? DebugTheme.F(snap.WeightedActive, "0.0") + "/" + lim + " (" + snap.Active + " units, " + snap.UcavActive + " UCAV, free " + snap.FreeSlots + ")"
                    : snap.Active + "/" + lim + " (free " + snap.FreeSlots + ")";
                DebugTheme.DrawBar(slotLabel, combatFrac, slotCol, slotText, 72f);

                if (snap.SeparateLogisticsPool && snap.LogisticsLimit > 0)
                {
                    Color logiCol = snap.LogisticsFreeSlots > 0 ? DebugTheme.TextAccent : DebugTheme.Warn;
                    string logiText = snap.LogisticsActive + "/" + snap.LogisticsLimit
                        + " (" + snap.LogisticsHelos + " helo, " + snap.LogisticsPlanes + " plane"
                        + (snap.LogisticsPending > 0 ? ", +" + snap.LogisticsPending + " queued" : "")
                        + ", free " + snap.LogisticsFreeSlots + "  |  Total AI: " + (snap.Active + snap.LogisticsActive) + "/" + (lim + snap.LogisticsLimit) + ")";
                    DebugTheme.DrawBar("Logi AI", snap.LogisticsActive / (float)snap.LogisticsLimit, logiCol, logiText, 72f);
                }

                if (snap.PoolsEnabled)
                {
                    int defCap = Math.Max(1, snap.Caps.Defence);
                    int offCap = Math.Max(1, snap.Caps.Offence);
                    int flexCap = Math.Max(1, snap.Caps.Flex);
                    Ui.BeginHorizontal();
                    Ui.BeginVertical();
                    DebugTheme.DrawBar("Defence", snap.InDef / (float)defCap, DebugTheme.RoleCap,
                        snap.InDef + "/" + snap.Caps.Defence, 56f);
                    Ui.EndVertical();
                    GUILayout.Space(8);
                    Ui.BeginVertical();
                    DebugTheme.DrawBar("Offence", snap.InOff / (float)offCap, DebugTheme.RoleStrike,
                        snap.InOff + "/" + snap.Caps.Offence, 56f);
                    Ui.EndVertical();
                    if (!snap.SmallLimitMode && snap.Caps.Flex > 0)
                    {
                        GUILayout.Space(8);
                        Ui.BeginVertical();
                        DebugTheme.DrawBar("Flex", snap.InFlex / (float)flexCap, DebugTheme.TextAccent,
                            snap.InFlex + "/" + snap.Caps.Flex, 36f);
                        Ui.EndVertical();
                    }
                    Ui.EndHorizontal();
                    Ui.Label(DirectorExplain.ExplainPoolFlex(in snap.Caps, snap.SmallLimitMode)
                        + "   |   Sortie Mode: " + DirectorConfig.Sortie.Value
                        + "   |   Stock: " + snap.StockSpawnable + "/" + snap.StockTotal + " (keep " + snap.Reserve + "/type)", DebugTheme.LabelSmall);
                }

                if (!string.IsNullOrEmpty(snap.LastBlockReason))
                {
                    Ui.Label(DebugTheme.Colored("Spawner note: ", DebugTheme.Warn) + snap.LastBlockReason, DebugTheme.LabelSmall);
                }
            }
            if (s.LastPlayers.TotalPlayers > 0)
            {
                PlayerPresenceSummary p = s.LastPlayers;
                PlayerComplementTuning pc = DirectorConfig.PlayerComplementTuning;
                float shiftPct = PlayerComplementPolicy.PoolDefenceShift(in p, in pc) * 100f;
                string roles = "Players (" + p.TotalPlayers + "):"
                    + (p.StrikeCount > 0 ? " Strike " + p.StrikeCount : "")
                    + (p.SeadCount > 0 ? " SEAD " + p.SeadCount : "")
                    + (p.OffenceAirCount > 0 ? " AirOff " + p.OffenceAirCount : "")
                    + (p.DefenceAirCount > 0 ? " Def " + p.DefenceAirCount : "")
                    + (p.AwacsCount > 0 ? " AWACS " + p.AwacsCount : "")
                    + (p.EwCount > 0 ? " EW " + p.EwCount : "")
                    + (p.LogisticsCount > 0 ? " Logi " + p.LogisticsCount : "");
                string comp = pc.Enabled && pc.Strength > 0f
                    ? "  |  AI Complement: "
                        + (p.AwacsCount == 0 ? "+AWACS " : "skip-AWACS ")
                        + (p.EwCount == 0 ? "+EW " : "")
                        + (p.LogisticsCount == 0 ? "+LOGI " : "")
                        + (shiftPct > 0.5f ? "DefPool +" + DebugTheme.F(shiftPct, "0") + "%" : "")
                    : "  |  AI Complement: OFF";
                Ui.Label(DebugTheme.Colored(roles, DebugTheme.TextAccent) + comp, DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private static void DrawLogistics(string faction, string summary, Action<string> onOpenLogistics)
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("LOGISTICS", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            if (onOpenLogistics != null && Ui.Button("Details ->", DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
            {
                onOpenLogistics(faction);
            }
            Ui.EndHorizontal();
            Ui.Label(summary, DebugTheme.LabelSmall);
            Ui.EndVertical();
        }

        private void DrawPackages(FactionDirector.DirectorState s, Action<uint> onSelectBot)
        {
            if (OperationPlanner.ActiveCount(s.Operations) > 0)
            {
                Ui.Label("OPERATIONS", DebugTheme.Section);
                Ui.BeginVertical(DebugTheme.Card);
                for (int i = 0; i < s.Operations.Count; i++)
                {
                    if (s.Operations[i].Active)
                    {
                        Ui.Label(FactionDirector.DescribeOperation(s, s.Operations[i], Time.timeSinceLevelLoad), DebugTheme.LabelSmall);
                    }
                }
                Ui.EndVertical();
            }
            Ui.Label("ACTIVE PACKAGES (" + s.Packages.Count + ")", DebugTheme.Section);
            if (s.Packages.Count == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No active packages flying right now.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                FactionDirector.Package pkg = s.Packages[i];
                MissionRequest r = pkg.Request;
                Ui.BeginVertical(i % 2 == 0 ? DebugTheme.Card : DebugTheme.CardAlt);

                // Row 1: Pkg ID, Mission Badge, Target, Phase/Push status
                Ui.BeginHorizontal();
                DebugTheme.DrawBadge("PKG #" + pkg.Id, DebugTheme.TextAccent, 52f);
                DebugTheme.DrawBadge(DirectorExplain.MissionTag(r.Type, r.TaskId), DebugTheme.ColorOf(r.Type), 74f);
                if (r.Type == MissionType.Strike && r.Kind != StrikeKind.General)
                {
                    DebugTheme.DrawBadge(r.Kind.ToString().ToUpperInvariant(), DebugTheme.Neutral);
                }
                string targetDesc = !string.IsNullOrEmpty(r.TargetType)
                    ? r.TargetType + (r.TargetId != 0 ? " #" + r.TargetId : "")
                    : (!string.IsNullOrEmpty(r.TaskId) ? r.TaskId : (r.TargetId != 0 ? "Unit #" + r.TargetId : "Station"));
                Ui.Label(DebugTheme.Colored(targetDesc, DebugTheme.TextPrimary)
                    + DebugTheme.Colored("  (Req #" + r.Id + " " + (r.OriginTag ?? "") + ")", DebugTheme.TextMuted), DebugTheme.Label);
                GUILayout.FlexibleSpace();

                string phaseText;
                Color phaseCol;
                if (pkg.Suppressing)
                {
                    phaseText = "SUPPRESSING (" + pkg.Mask.Count + " SAM)";
                    phaseCol = DebugTheme.RoleSead;
                }
                else if (pkg.Pushed)
                {
                    phaseText = "PUSHED";
                    phaseCol = DebugTheme.Good;
                }
                else if (pkg.WaitingForSlots)
                {
                    phaseText = "WAITING FOR A SLOT";
                    phaseCol = DebugTheme.Warn;
                }
                else if (pkg.WaitingForEscort)
                {
                    phaseText = "FORMING UP (WAIT ESCORT)";
                    phaseCol = DebugTheme.Warn;
                }
                else if (pkg.PushTime > now)
                {
                    phaseText = "HOLD -> PUSH " + DebugTheme.F((float)(pkg.PushTime - now), "0") + "s";
                    phaseCol = DebugTheme.Warn;
                }
                else
                {
                    phaseText = "ON STATION";
                    phaseCol = DebugTheme.TextAccent;
                }
                DebugTheme.DrawBadge(phaseText, phaseCol);
                Ui.EndHorizontal();

                // Row 2: Risk vs ALR summary if checked
                if (r.LastAlr > 0f)
                {
                    float effRisk = pkg.Suppressing ? r.LastResidual : r.LastRisk;
                    Color rCol = effRisk <= r.LastAlr ? DebugTheme.Good : (r.LastResidual <= r.LastAlr ? DebugTheme.Warn : DebugTheme.Bad);
                    string riskRight = DirectorExplain.Pct(effRisk) + " / " + DirectorExplain.Pct(r.LastAlr);
                    DebugTheme.DrawBar("Risk/ALR", effRisk / Math.Max(0.05f, r.LastAlr), rCol, riskRight, 58f);
                }

                if (pkg.Slots.Count > 0)
                {
                    Ui.Label("Slots: " + PackageSlots.Describe(pkg.Slots) + (pkg.Main ? "  (main)" : ""), DebugTheme.LabelSmall);
                }

                // Row 3: Clickable member chips
                Ui.BeginHorizontal();
                Ui.Label("Members:", DebugTheme.LabelSmall, GUILayout.Width(58f));
                for (int m = 0; m < pkg.Members.Count; m++)
                {
                    FactionDirector.Member mem = pkg.Members[m];
                    string chipText = mem.Label + " [" + MissionTypes.Name(mem.Role).ToUpperInvariant() + "]";
                    if (DebugTheme.DrawChip(chipText, DebugTheme.ColorOf(mem.Role)))
                    {
                        onSelectBot?.Invoke(mem.BotId);
                    }
                }
                GUILayout.FlexibleSpace();
                Ui.EndHorizontal();

                Ui.EndVertical();
            }
        }

        private void DrawRequestQueue(FactionDirector.DirectorState s)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            int cOpen = 0, cWait = 0, cFly = 0, cRej = 0;
            for (int i = 0; i < items.Count; i++)
            {
                switch (items[i].State)
                {
                    case RequestState.Open: cOpen++; break;
                    case RequestState.Waiting: cWait++; break;
                    case RequestState.Flying: cFly++; break;
                    case RequestState.Rejected: cRej++; break;
                }
            }

            Ui.BeginHorizontal();
            Ui.Label("MISSION REQUEST QUEUE — HOW & WHY", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            if (Ui.Button("All (" + (cOpen + cWait + cFly + cRej) + ")", _queueFilter == QueueFilter.All ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                _queueFilter = QueueFilter.All;
            if (Ui.Button("Flying (" + cFly + ")", _queueFilter == QueueFilter.Active ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                _queueFilter = QueueFilter.Active;
            if (Ui.Button("Open/Wait (" + (cOpen + cWait) + ")", _queueFilter == QueueFilter.Waiting ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                _queueFilter = QueueFilter.Waiting;
            if (Ui.Button("Rejected (" + cRej + ")", _queueFilter == QueueFilter.Rejected ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                _queueFilter = QueueFilter.Rejected;
            Ui.EndHorizontal();

            double now = Time.timeSinceLevelLoad;
            _sortedRequests.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.State == RequestState.Done)
                {
                    continue;
                }
                if (_queueFilter == QueueFilter.Active && r.State != RequestState.Flying) continue;
                if (_queueFilter == QueueFilter.Waiting && r.State != RequestState.Waiting && r.State != RequestState.Open) continue;
                if (_queueFilter == QueueFilter.Rejected && r.State != RequestState.Rejected) continue;
                _sortedRequests.Add(r);
            }
            _sortedRequests.Sort((a, b) =>
            {
                int st = StateOrder(a.State).CompareTo(StateOrder(b.State));
                if (st != 0) return st;
                int t = RequestQueue.Tier(b).CompareTo(RequestQueue.Tier(a));
                if (t != 0) return t;
                return s.Queue.Effective(b, now).CompareTo(s.Queue.Effective(a, now));
            });

            if (_sortedRequests.Count == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No requests matching filter.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            int maxWait = DirectorConfig.WaitCycles.Value;
            for (int i = 0; i < _sortedRequests.Count; i++)
            {
                MissionRequest r = _sortedRequests[i];
                DirectorExplain.ExplainRequest(r, now, maxWait, out string headline, out string detail, out DecisionTone tone);

                Ui.BeginVertical(i % 2 == 0 ? DebugTheme.Card : DebugTheme.CardAlt);
                Ui.BeginHorizontal();
                DebugTheme.DrawBadge(r.OriginTag ?? "DIR", DebugTheme.Neutral, 46f);
                DebugTheme.DrawBadge(DirectorExplain.MissionTag(r.Type, r.TaskId), DebugTheme.ColorOf(r.Type), 74f);
                DebugTheme.DrawBadge(MissionTypes.Name(r.State).ToUpperInvariant(), DebugTheme.ColorOf(r.State), 58f);

                string target = !string.IsNullOrEmpty(r.TargetType)
                    ? r.TargetType + (r.TargetId != 0 ? " #" + r.TargetId : "")
                    : (!string.IsNullOrEmpty(r.TaskId) ? r.TaskId : (r.TargetId != 0 ? "Unit #" + r.TargetId : "Area"));
                Ui.Label(DebugTheme.Colored("#" + r.Id + " " + target, DebugTheme.TextPrimary), DebugTheme.LabelBold);
                GUILayout.FlexibleSpace();

                float effPrio = s.Queue.Effective(r, now);
                int tier = RequestQueue.Tier(r);
                Ui.Label("T" + tier + "  P:" + DebugTheme.F(effPrio, "0") + " (base " + DebugTheme.F(r.Priority, "0") + ")",
                    DebugTheme.LabelSmall, GUILayout.ExpandWidth(false));
                Ui.EndHorizontal();

                // Human-readable WHY line
                Ui.Label("  " + DebugTheme.Colored(headline, DebugTheme.ColorOf(tone))
                    + (string.IsNullOrEmpty(detail) ? "" : DebugTheme.Colored("  —  " + detail, DebugTheme.TextMuted)),
                    DebugTheme.LabelSmall);
                Ui.EndVertical();
            }
        }

        private void DrawSortieSection(FactionDirector.DirectorState s)
        {
            SortieFactory.FillPending(s.Hq, _pendingScratch);
            RingBuffer<SortieDecision> recent = SortieFactory.DecisionsOf(s.Hq);

            Ui.BeginHorizontal();
            if (Ui.Button((_showSortie ? "v " : "> ") + "SORTIE FACTORY  (Demands: " + s.Demands.Count
                + ", Pending: " + _pendingScratch.Count + ")", DebugTheme.Section, GUILayout.ExpandWidth(false)))
            {
                _showSortie = !_showSortie;
            }
            GUILayout.FlexibleSpace();
            Ui.EndHorizontal();

            if (!_showSortie)
            {
                return;
            }

            Ui.BeginVertical(DebugTheme.Card);
            if (s.Demands.Count > 0)
            {
                Ui.Label("Open Spawn Demands:", DebugTheme.LabelBold);
                for (int i = 0; i < s.Demands.Count; i++)
                {
                    SortieDemand d = s.Demands[i];
                    string profile = d.Role == MissionType.Strike ? "  |  " + DirectorExplain.ExplainTargetProfile(in d.TargetProfile) : "";
                    string flags = (d.Contested ? " [CONTESTED]" : "") + (d.AllowNuclear ? " [NUKE OK]" : "");
                    Ui.Label("  " + DebugTheme.Colored(d.Count + "x " + MissionTypes.Name(d.Role).ToUpperInvariant(), DebugTheme.ColorOf(d.Role))
                        + " for Req #" + d.RequestId + " (P:" + DebugTheme.F(d.Priority, "0") + ")" + flags
                        + DebugTheme.Colored(profile, DebugTheme.TextMuted), DebugTheme.LabelSmall);
                }
            }
            else
            {
                Ui.Label("No unfilled sortie demands.", DebugTheme.LabelSmall);
            }

            if (_pendingScratch.Count > 0)
            {
                GUILayout.Space(3);
                Ui.Label("Pending / Departing Sorties:", DebugTheme.LabelBold);
                for (int i = 0; i < _pendingScratch.Count; i++)
                {
                    SortieFactory.PendingInfo p = _pendingScratch[i];
                    Ui.Label("  Req #" + p.RequestId + " " + MissionTypes.Name(p.Role).ToUpperInvariant()
                        + (p.AircraftId != 0 ? " -> Unit #" + p.AircraftId + " (departing)" : " (queued on airbase/carrier)")
                        + "  " + DebugTheme.F(p.AgeSeconds, "0") + "s ago", DebugTheme.LabelSmall);
                }
            }

            if (recent != null && recent.Count > 0)
            {
                GUILayout.Space(3);
                Ui.Label("Recent Spawn Decisions:", DebugTheme.LabelBold);
                int start = Math.Max(0, recent.Count - 8);
                for (int i = recent.Count - 1; i >= start; i--)
                {
                    ref readonly SortieDecision sd = ref recent[i];
                    Ui.Label("  " + DebugTheme.Colored(DebugTheme.F((float)sd.Time, "0.0") + "s ", DebugTheme.TextMuted)
                        + DebugTheme.Colored("[" + sd.Outcome + "] ", DebugTheme.ColorOf(sd.Tone))
                        + MissionTypes.Name(sd.Role).ToUpperInvariant() + " #" + sd.RequestId + ": " + sd.Detail, DebugTheme.LabelSmall);
                }
            }
            Ui.EndVertical();
        }

        private void DrawDecisionFeed(FactionDirector.DirectorState s)
        {
            Ui.BeginHorizontal();
            if (Ui.Button((_showFeed ? "v " : "> ") + "DECISION FEED (" + s.Decisions.Count + ")", DebugTheme.Section, GUILayout.ExpandWidth(false)))
            {
                _showFeed = !_showFeed;
            }
            GUILayout.FlexibleSpace();
            if (_showFeed)
            {
                if (Ui.Button("All", _feedFilter == FeedFilter.All ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false))) _feedFilter = FeedFilter.All;
                if (Ui.Button("Req", _feedFilter == FeedFilter.Request ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false))) _feedFilter = FeedFilter.Request;
                if (Ui.Button("Risk", _feedFilter == FeedFilter.Risk ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false))) _feedFilter = FeedFilter.Risk;
                if (Ui.Button("Pkg", _feedFilter == FeedFilter.Package ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false))) _feedFilter = FeedFilter.Package;
                if (Ui.Button("Spawn", _feedFilter == FeedFilter.Sortie ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false))) _feedFilter = FeedFilter.Sortie;
            }
            Ui.EndHorizontal();

            if (!_showFeed)
            {
                return;
            }

            Ui.BeginVertical(DebugTheme.Card);
            int shown = 0;
            for (int i = s.Decisions.Count - 1; i >= 0 && shown < 28; i--)
            {
                ref readonly DirectorDecision d = ref s.Decisions[i];
                if (!MatchesFeed(d.Category))
                {
                    continue;
                }
                shown++;
                Ui.Label(
                    DebugTheme.Colored(DebugTheme.F((float)d.Time, "0.0") + "s ", DebugTheme.TextMuted)
                    + DebugTheme.Colored("[" + DirectorExplain.CategoryTag(d.Category) + "] ", DebugTheme.TextAccent)
                    + DebugTheme.Colored(d.Title, DebugTheme.ColorOf(d.Tone))
                    + (string.IsNullOrEmpty(d.Detail) ? "" : DebugTheme.Colored(" — " + d.Detail, DebugTheme.TextMuted)),
                    DebugTheme.LabelSmall);
            }
            if (shown == 0)
            {
                Ui.Label("No director decisions recorded yet.", DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private bool MatchesFeed(DecisionCategory cat)
        {
            switch (_feedFilter)
            {
                case FeedFilter.Request: return cat == DecisionCategory.Request;
                case FeedFilter.Risk: return cat == DecisionCategory.RiskCheck;
                case FeedFilter.Package: return cat == DecisionCategory.Package || cat == DecisionCategory.Push || cat == DecisionCategory.Assign || cat == DecisionCategory.Release;
                case FeedFilter.Sortie: return cat == DecisionCategory.Sortie;
                default: return true;
            }
        }

        private static int StateOrder(RequestState s)
        {
            switch (s)
            {
                case RequestState.Flying: return 0;
                case RequestState.Waiting: return 1;
                case RequestState.Open: return 2;
                case RequestState.Rejected: return 3;
                default: return 4;
            }
        }
    }
}
