using System;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Element;
using Nucleus.AI.Risk;
using Nucleus.AI.Sensors;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Net;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Selected Bot Deep Inspector tab: 2-column tactical dashboard replacing the old raw text dump.
    /// Shows Director Order ("why am I doing this?"), Brain &amp; Tactics, Flight Telemetry bars,
    /// Element &amp; Risk Route state, and recent bot events.
    /// </summary>
    internal sealed class BotInspectorTab
    {
        private Vector2 _scroll;
        private bool _showAllModes;
        private DebugBotDetailSnap _cargo;
        private float _cargoAt;

        public void Draw(BotState bot, Action onPrev, Action onNext, Action onDump)
        {
            if (NetRole.IsPureClient)
            {
                DrawRemote(onPrev, onNext, onDump);
                return;
            }
            if (bot == null)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No bot selected.", DebugTheme.Title);
                Ui.Label("Press " + NucleusConfig.KeyNextBot.Value + " or pick a unit from the Director or Bots tab.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            Aircraft a = bot.Aircraft;
            Pilot pilot = bot.Pilot;

            // Header bar
            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            if (Ui.Button("< Prev", DebugTheme.Button, GUILayout.ExpandWidth(false))) onPrev?.Invoke();
            if (Ui.Button("Next >", DebugTheme.Button, GUILayout.ExpandWidth(false))) onNext?.Invoke();
            GUILayout.Space(6);
            string subBadge = bot.SubClass != AircraftSubClass.Unknown ? " [" + AircraftSubClassifier.ShortTag(bot.SubClass) + "]" : "";
            Ui.Label(DebugTheme.Colored(bot.Label, DebugTheme.TextPrimary)
                + DebugTheme.Colored(subBadge + "  [" + bot.Faction + "]  skill " + DebugTheme.F(bot.Tactics.Skill, "0.##"), DebugTheme.TextMuted),
                DebugTheme.Title);
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge(bot.IsHosted ? "HOSTED" : "VANILLA", bot.IsHosted ? DebugTheme.Good : DebugTheme.Neutral);
            if (Ui.Button("Dump Rec (" + bot.Recorder.Count + ")", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                onDump?.Invoke();
            }
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);

            // Two-column main grid
            Ui.BeginHorizontal();

            // Left column: Director Order + Sortie Economy + Element & Risk Route
            Ui.BeginVertical(GUILayout.Width(355f));
            DrawDirectorOrderCard(bot, a);
            LogisticsTab.DrawCargoCard(CargoOf(bot));
            DrawSortieEconomyCard(bot, a);
            DrawElementAndRouteCard(bot, a);
            Ui.EndVertical();

            GUILayout.Space(6);

            // Right column: Brain & Tactics + Flight Telemetry + Threats
            Ui.BeginVertical(GUILayout.ExpandWidth(true));
            DrawBrainCard(bot, a, pilot);
            DrawTelemetryCard(bot, a, pilot);
            DrawThreatsCard(bot);
            Ui.EndVertical();

            Ui.EndHorizontal();

            // Bottom: Recent trace events
            DrawRecentEvents(bot);

            Ui.EndScrollView();
        }

        /// <summary>Cargo and delivery of the bot, read again four times a second and never within one frame.</summary>
        private DebugBotDetailSnap CargoOf(BotState bot)
        {
            float now = Time.unscaledTime;
            if (_cargo == null || _cargo.Id != bot.Id || now < _cargoAt || now - _cargoAt >= 0.25f)
            {
                _cargo = new DebugBotDetailSnap { Id = bot.Id };
                _cargoAt = now;
                LogisticsSnapshot.FillBot(bot, _cargo);
            }
            return _cargo;
        }

        private void DrawRemote(Action onPrev, Action onNext, Action onDump)
        {
            if (!ClientDebugState.Allowed)
            {
                DebugTheme.DrawClientStatusCard("Bot Inspector");
                return;
            }
            DebugBotDetailSnap d = ClientDebugState.BotDetail;
            if (d == null || d.Id == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No bot selected (or waiting for server snapshot).", DebugTheme.Title);
                Ui.Label("Press " + NucleusConfig.KeyNextBot.Value + " or pick a unit from the Director, Bots, or M-key map.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            if (Ui.Button("< Prev", DebugTheme.Button, GUILayout.ExpandWidth(false))) onPrev?.Invoke();
            if (Ui.Button("Next >", DebugTheme.Button, GUILayout.ExpandWidth(false))) onNext?.Invoke();
            GUILayout.Space(6);
            string subBadge = d.SubClass != AircraftSubClass.Unknown ? " [" + AircraftSubClassifier.ShortTag(d.SubClass) + "]" : "";
            Ui.Label(DebugTheme.Colored(d.Label, DebugTheme.TextPrimary)
                + DebugTheme.Colored(subBadge + "  [" + d.Faction + "]  skill " + DebugTheme.F(d.Skill, "0.##"), DebugTheme.TextMuted),
                DebugTheme.Title);
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge("REMOTE", DebugTheme.Good);
            DebugTheme.DrawBadge(d.IsHosted ? "HOSTED" : "VANILLA", d.IsHosted ? DebugTheme.Good : DebugTheme.Neutral);
            if (Ui.Button("Server Dump Rec (" + d.RecorderCount + ")", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                onDump?.Invoke();
            }
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);
            Ui.BeginHorizontal();

            Ui.BeginVertical(GUILayout.Width(355f));
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("DIRECTOR ORDER", DebugTheme.Section);
            if (d.ShouldRtb)
            {
                DebugTheme.DrawBadge(d.DamageRtb ? "RTB (DAMAGED)" : "RTB", DebugTheme.Warn);
            }
            Ui.Label(d.OrderSummary, DebugTheme.LabelSmall);
            Ui.EndVertical();

            LogisticsTab.DrawCargoCard(d);

            if (d.HasEconomy)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("SORTIE ECONOMY", DebugTheme.Section);
                Ui.Label(d.EconSummary, DebugTheme.LabelSmall);
                Ui.EndVertical();
            }

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("ELEMENT & RISK ROUTE", DebugTheme.Section);
            Ui.Label("Element: " + d.ElementSummary, DebugTheme.LabelSmall);
            Ui.Label("Route: " + d.RouteSummary, DebugTheme.LabelSmall);
            Ui.EndVertical();
            Ui.EndVertical();

            GUILayout.Space(6);

            Ui.BeginVertical(GUILayout.ExpandWidth(true));
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("BRAIN & AUX SYSTEMS", DebugTheme.Section);
            Ui.Label(DebugTheme.Colored(d.BrainSummary, DebugTheme.ColorOf(d.BrainMode)), DebugTheme.LabelSmall);
            Ui.Label(d.AuxSummary, DebugTheme.LabelSmall);
            Ui.Label("Target: " + d.TargetSummary, DebugTheme.LabelSmall);
            Ui.EndVertical();

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("FLIGHT TELEMETRY", DebugTheme.Section);
            Ui.Label("Spd: " + DebugTheme.F(d.Speed, "0") + " m/s  |  Alt: " + DebugTheme.F(d.Alt, "0") + " m  (AGL " + DebugTheme.F(d.RadarAlt, "0") + " m)", DebugTheme.LabelSmall);
            DrawResourceBars(d.Fuel, d.Flares, d.FlaresMax, d.Charge, d.ChargeKj, d.GReserve, d.GlocOutLeft, d.GForce);
            DrawSortieStatus(d.HasRadar, d.RadarOn, d.EnemySight, d.EnemySightAge, d.OriginalRole, d.OriginalRequestId);
            DebugTheme.DrawBar("Damage", d.Damage, d.Damage > 0.25f ? DebugTheme.Bad : DebugTheme.Neutral, DebugTheme.F(d.Damage * 100f, "0") + "%", 64f);
            Ui.Label("Throttle: " + DebugTheme.F(d.Throttle * 100f, "0") + "%  |  FA: " + (d.FlightAssist ? "ON" : "OFF"), DebugTheme.LabelSmall);
            Ui.EndVertical();

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("INCOMING THREATS (" + d.Threats.Count + ")", DebugTheme.Section);
            if (d.Threats.Count == 0)
            {
                Ui.Label("None", DebugTheme.LabelMuted);
            }
            for (int i = 0; i < d.Threats.Count; i++)
            {
                Ui.Label("  " + DebugTheme.Colored(d.Threats[i], DebugTheme.Bad), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
            Ui.EndVertical();

            Ui.EndHorizontal();

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("RECENT EVENTS (" + d.RecentEvents.Count + ")", DebugTheme.Section);
            for (int i = 0; i < d.RecentEvents.Count; i++)
            {
                Ui.Label("  " + d.RecentEvents[i], DebugTheme.LabelSmall);
            }
            Ui.EndVertical();

            Ui.EndScrollView();
        }

        private static void DrawDirectorOrderCard(BotState bot, Aircraft a)
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("DIRECTOR ORDER", DebugTheme.Section);
            Assignment asgn = bot.Assignment;
            if (asgn == null)
            {
                if (bot.Brain.ShouldRtb)
                {
                    string rtbBadge = bot.Brain.Damage.Rtb ? "RTB (DAMAGED)"
                        : bot.Brain.Fuel.Rtb ? "RTB (BINGO FUEL)" : bot.Brain.WinchesterRtb ? "RTB (WINCHESTER)" : "RTB (LOW FLARES)";
                    DebugTheme.DrawBadge(rtbBadge, DebugTheme.Warn);
                }
                else
                {
                    Ui.Label(DebugTheme.Colored("Unassigned", DebugTheme.TextMuted)
                        + (double.IsNaN(bot.IdleSince) ? "" : "  (idle " + DebugTheme.F((float)(Time.timeSinceLevelLoad - bot.IdleSince), "0") + "s)"),
                        DebugTheme.Label);
                }
                Ui.EndVertical();
                return;
            }

            double now = Time.timeSinceLevelLoad;
            Ui.BeginHorizontal();
            DebugTheme.DrawBadge(MissionTypes.Name(asgn.Role).ToUpperInvariant(), DebugTheme.ColorOf(asgn.Role));
            DebugTheme.DrawBadge(MissionTypes.Name(asgn.Phase).ToUpperInvariant(), DebugTheme.TextAccent);
            Ui.Label("Pkg #" + asgn.PackageId + "  |  Req #" + asgn.RequestId, DebugTheme.LabelBold);
            GUILayout.FlexibleSpace();
            Ui.EndHorizontal();

            if (a != null)
            {
                GlobalPosition p = a.GlobalPosition();
                var myXz = new XZ(p.x, p.z);
                float tgtKm = (float)(XZ.Distance(myXz, asgn.TargetPos) / 1000.0);
                float ancKm = (float)(XZ.Distance(myXz, asgn.Anchor) / 1000.0);
                Ui.Label("Target: " + (asgn.TargetId != 0 ? "Unit #" + asgn.TargetId : "Area/Station")
                    + " at " + DebugTheme.Colored(DebugTheme.F(tgtKm, "0.0") + " km", DebugTheme.TextPrimary), DebugTheme.LabelSmall);
                Ui.Label("Anchor: " + DebugTheme.F(ancKm, "0.0") + " km away"
                    + (asgn.PushTime > now ? "  |  " + DebugTheme.Colored("PUSH in " + DebugTheme.F((float)(asgn.PushTime - now), "0") + "s", DebugTheme.Warn) : ""),
                    DebugTheme.LabelSmall);
            }
            float effAlr = RiskRoutes.AlrOf(bot);
            string alrText = Math.Abs(effAlr - asgn.Alr) >= 0.01f
                ? DirectorExplain.Pct(asgn.Alr) + " (eff " + DirectorExplain.Pct(effAlr) + ")"
                : DirectorExplain.Pct(asgn.Alr);
            Ui.Label("ALR: " + alrText
                + "  |  Engage Tether: " + DirectorExplain.Km(asgn.EngageRadius)
                + (asgn.TargetRadius > 0f ? "  |  Target Rad: " + DirectorExplain.Km(asgn.TargetRadius) : ""),
                DebugTheme.LabelSmall);

            // Show parent request's WHY explanation if available
            FactionDirector.DirectorState ds = a != null ? FactionDirector.StateOf(a.NetworkHQ) : null;
            MissionRequest req = ds != null ? ds.Queue.Find(asgn.RequestId) : null;
            if (req != null)
            {
                DirectorExplain.ExplainRequest(req, now, DirectorConfig.WaitCycles.Value, out string head, out string det, out DecisionTone tone);
                Ui.Label(DebugTheme.Colored("Why: " + head, DebugTheme.ColorOf(tone)), DebugTheme.LabelSmall);
                if (!string.IsNullOrEmpty(det))
                {
                    Ui.Label("  " + det, DebugTheme.LabelSmall);
                }
            }
            Ui.EndVertical();
        }

        private static void DrawSortieEconomyCard(BotState bot, Aircraft a)
        {
            if (!EconomyConfig.Enabled || a == null || a.NetworkHQ == null)
            {
                return;
            }
            if (!DirectorEconomy.TryGetSortie(a.NetworkHQ, bot.Id, out DirectorEconomy.SortieEconSnapshot se))
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("SORTIE ECONOMY", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            DebugTheme.DrawBadge(SortieEconMetrics.SourceTag(se.Source),
                se.Source == SortieHullSource.Bought ? DebugTheme.Warn
                    : (se.Source == SortieHullSource.OwnedReuse ? DebugTheme.TextAccent : DebugTheme.Good), 44f);
            if (se.IsSupport)
            {
                DebugTheme.DrawBadge("SUP", DebugTheme.TextAccent, 36f);
            }
            else if (se.IsWarmup)
            {
                DebugTheme.DrawBadge("NEW", DebugTheme.Neutral, 38f);
            }
            Ui.Label(SortieEconMetrics.FormatDuration(se.DurationSec), DebugTheme.LabelSmall, GUILayout.ExpandWidth(false));
            Ui.EndHorizontal();

            Color netCol = se.IsWarmup || se.IsSupport
                ? DebugTheme.TextMuted
                : (se.NetProfit >= 0.05f ? DebugTheme.Good : (se.NetProfit <= -0.05f ? DebugTheme.Bad : DebugTheme.TextPrimary));
            string netSign = se.NetProfit >= 0f ? "+" : "";
            string rateStr = float.IsNaN(se.RevPerMin) ? "-" : "$" + DebugTheme.F(se.RevPerMin, "0.0") + "M/m";
            Ui.Label("Cost: $" + DebugTheme.F(se.OperatingCost, "0.0") + "M"
                + " (hull at risk $" + DebugTheme.F(se.HullReplacementValue, "0.0") + "M"
                + (se.HullCost > 0.05f ? ", bought" : "") + ")"
                + "  |  Rev: " + DebugTheme.Colored("$" + DebugTheme.F(se.TotalRevenue, "0.0") + "M", se.TotalRevenue > 0.05f ? DebugTheme.Good : DebugTheme.TextPrimary),
                DebugTheme.LabelSmall);
            if (EconomyConfig.EconomyRiskScaling)
            {
                EconomyContext ecoCtx = DirectorEconomy.GetCachedContext(a.NetworkHQ);
                MissionType role = bot.Assignment != null ? bot.Assignment.Role : bot.SpawnRole;
                float econAlr = EconomyRiskPolicy.SortieAlrMultiplier(
                    bot.SortieHullSource, bot.SortieHullPaid, bot.SortieWeaponsPaid, in ecoCtx, role, se.IsSupport);
                float econBravery = EconomyRiskPolicy.BvrBraveryScale(bot.SortieHullSource, in ecoCtx);
                int econDefBonus = EconomyRiskPolicy.BvrDefensiveScoreBonus(bot.SortieHullSource, in ecoCtx);
                if (Math.Abs(econAlr - 1f) >= 0.01f || Math.Abs(econBravery - 1f) >= 0.01f || econDefBonus > 0)
                {
                    Ui.Label("Econ Risk:  ALR " + DebugTheme.Colored(DebugTheme.F(econAlr, "0.00") + "x", econAlr < 0.95f ? DebugTheme.Warn : DebugTheme.TextPrimary)
                        + "  |  BVR Bravery " + DebugTheme.F(econBravery, "0.00") + "x"
                        + "  |  BVR Def +" + econDefBonus,
                        DebugTheme.LabelSmall);
                }
            }
            Ui.Label("Net: " + DebugTheme.Colored(netSign + "$" + DebugTheme.F(se.NetProfit, "0.0") + "M", netCol)
                + "  |  Rate: " + rateStr
                + "  |  Kills: " + se.KillsAir + "A " + se.KillsGround + "G " + se.KillsShip + "S " + se.KillsMissile + "M"
                + " (dmg $" + DebugTheme.F(se.DestroyedValue, "0") + "M)",
                DebugTheme.LabelSmall);
            Ui.EndVertical();
        }

        private static void DrawElementAndRouteCard(BotState bot, Aircraft a)
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("ELEMENT & RISK ROUTE", DebugTheme.Section);

            ElementSlot slot = bot.Element;
            if (slot != null && slot.Element != null)
            {
                BotState partner = slot.Partner;
                Ui.Label("Pair #" + slot.Element.Id + "  [" + (slot.Slot == 0 ? "LEAD" : "WING") + "]  State: "
                    + DebugTheme.Colored(slot.Element.State.ToString(), DebugTheme.TextAccent), DebugTheme.LabelSmall);
                Ui.Label("Partner: " + (partner != null ? partner.Label : "none")
                    + "  |  Task: " + (slot.Task.Valid ? slot.Task.Profile + "/" + slot.Task.Tactic : "none"), DebugTheme.LabelSmall);
            }
            else
            {
                Ui.Label("Element: Solo", DebugTheme.LabelSmall);
            }

            Unit fightTarget = bot.Brain.Target;
            if (AI.Brain.FightWorthGate.TryGetLast(bot, fightTarget, out bool worth, out Pure.Brain.FightEstimate fe))
            {
                Ui.Label("Fight worth: " + DebugTheme.Colored(DebugTheme.F(fe.Ratio, "0.00") + (worth ? " fight" : " refuse"), worth ? DebugTheme.Good : DebugTheme.Warn)
                    + "  kill " + DirectorExplain.Pct(fe.KillChance) + "  loss " + DirectorExplain.Pct(fe.LossChance), DebugTheme.LabelSmall);
            }

            RouteState rt = bot.Route;
            if (rt != null && rt.Active)
            {
                Ui.Label("A* Route: " + DebugTheme.Colored("ACTIVE (" + (rt.User ?? "-") + ")", DebugTheme.Good)
                    + "  wp " + rt.Next + "/" + rt.Points.Count + "  detour " + DebugTheme.F(rt.Ratio, "0.00") + "x",
                    DebugTheme.LabelSmall);
                Ui.Label("Route Max Risk: " + DirectorExplain.Pct(rt.Route.Max)
                    + " vs Direct " + DirectorExplain.Pct(rt.Direct.Max)
                    + " (ALR " + DirectorExplain.Pct(rt.Alr) + ")", DebugTheme.LabelSmall);
            }
            else
            {
                Ui.Label("A* Route: Direct / None", DebugTheme.LabelSmall);
            }

            if (a != null)
            {
                RiskMask mask = RiskRoutes.MaskOf(bot);
                if (mask != null && (mask.HasStealth || mask.HasIrScale))
                {
                    float irInt = AI.Brain.VisionTick.CombatIrIntensity(a);
                    Ui.Label("Stealth RCS factor: " + DebugTheme.F(mask.RcsFactor, "0.00") + "x"
                        + "  |  IR risk scale: " + DebugTheme.F(mask.IrScale, "0.00") + "x"
                        + " (IR " + DebugTheme.F(irInt, "0.00") + ")",
                        DebugTheme.LabelSmall);
                }
            }
            Ui.EndVertical();
        }

        private void DrawBrainCard(BotState bot, Aircraft a, Pilot pilot)
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("BRAIN & TACTICS", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            string pilotState = pilot != null && pilot.currentState != null ? pilot.GetCurrentState() : "none";
            Ui.Label("State: " + pilotState, DebugTheme.LabelSmall);
            Ui.EndHorizontal();

            PilotBrain br = bot.Brain;
            Ui.BeginHorizontal();
            if (br.Active)
            {
                DebugTheme.DrawBadge(BrainModes.Name(br.Mode).ToUpperInvariant(), DebugTheme.ColorOf(br.Mode));
                Ui.Label(DebugTheme.Colored(string.IsNullOrEmpty(br.Reason) ? "active" : br.Reason, DebugTheme.TextPrimary), DebugTheme.Label);
            }
            else
            {
                DebugTheme.DrawBadge("VANILLA AI", DebugTheme.Neutral);
                if (pilot != null && pilot.AICombatState != null)
                {
                    Ui.Label(CombatModesAccess.AttackModeName(CombatModesAccess.GetAttackMode(pilot.AICombatState)), DebugTheme.Label);
                }
            }
            GUILayout.FlexibleSpace();
            if (br.Active && Ui.Button(_showAllModes ? "Hide modes" : "Why?", DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
            {
                _showAllModes = !_showAllModes;
            }
            Ui.EndHorizontal();

            if (br.Active && br.Intent.Next != NextIntent.None)
            {
                string side = br.Intent.PreferTurnSign < 0f ? "L" : br.Intent.PreferTurnSign > 0f ? "R" : "-";
                string sec = br.Intent.SecondaryTargetId != 0
                    ? "  |  Sec #" + br.Intent.SecondaryTargetId + " (" + DebugTheme.F(br.Intent.SecondaryRange / 1000f, "0.0") + " km)"
                    : "";
                string sam = br.Intent.SamBoundaryAhead ? "  |  " + DebugTheme.Colored("SAM AHEAD", DebugTheme.Warn) : "";
                Ui.Label("Next: " + DebugTheme.Colored(TacticalIntent.Name(br.Intent.Next), DebugTheme.TextAccent)
                    + " (" + br.Intent.Reason + ", side " + side + ")" + sec + sam, DebugTheme.LabelSmall);
            }

            if (_showAllModes && br.Active)
            {
                for (int i = 0; i < BrainModes.Count; i++)
                {
                    string r = br.Reasons[i];
                    if (!string.IsNullOrEmpty(r))
                    {
                        bool win = (int)br.Mode == i;
                        Ui.Label("  " + DebugTheme.Colored(BrainModes.Name((BrainMode)i) + ": " + r,
                            win ? DebugTheme.Good : DebugTheme.TextMuted), DebugTheme.LabelSmall);
                    }
                }
            }

            // Target line
            Unit target = br.Active && br.Target != null ? br.Target
                : (pilot != null && pilot.AICombatState != null ? CombatModesAccess.GetTarget(pilot.AICombatState) : null);
            if (target != null && a != null)
            {
                Vector3 toTarget = target.GlobalPosition() - a.GlobalPosition();
                float distKm = toTarget.magnitude / 1000f;
                float aspect = Vector3.Angle(target.transform.forward, toTarget);
                string tname = target.definition != null ? target.definition.unitName : target.name;
                Ui.Label("Target: " + DebugTheme.Colored(tname + " #" + target.persistentID.Id, DebugTheme.TextPrimary)
                    + "  " + DebugTheme.F(distKm, "0.0") + " km  |  aspect " + DebugTheme.F(aspect, "0") + " deg", DebugTheme.LabelSmall);
            }
            else
            {
                Ui.Label("Target: none", DebugTheme.LabelSmall);
            }

            LoadoutInfo l = bot.Tactics.Loadout;
            Ui.Label("Loadout: " + (!l.HasWeapons ? "unarmed" : l.IsAwacs ? "AWACS" : l.IsStriker ? "striker" : "fighter")
                + " (A-G " + l.AgStores + ", A-A " + l.AaStores + ")"
                + "  |  Painters: " + bot.Tactics.CountPainters(Time.timeSinceLevelLoad, TacticsConfig.PaintMemory.Value),
                DebugTheme.LabelSmall);
            Ui.EndVertical();
        }

        private static void DrawTelemetryCard(BotState bot, Aircraft a, Pilot pilot)
        {
            if (a == null)
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("FLIGHT TELEMETRY", DebugTheme.Section);

            byte flareSt = PilotProfile.Loadout(bot).FlareStation;
            PowerSupply power = a.GetPowerSupply();
            float g = pilot != null ? pilot.gForce : 0f;
            float gReserve = GlocReserve(bot, out float glocOutLeft);
            DrawResourceBars(a.GetFuelLevel(),
                CountermeasureAccess.Ammo(a.countermeasureManager, flareSt),
                CountermeasureAccess.MaxAmmo(a.countermeasureManager, flareSt),
                power != null ? power.GetCharge() : float.NaN,
                power != null ? power.GetChargeKJ() : float.NaN,
                gReserve, glocOutLeft, g);
            DatalinkSight sight = EnemyDatalink.Of(a, out float sightAge);
            DrawSortieStatus(a.radar != null, a.radar != null && a.radar.activated, sight, sightAge, bot.OriginalRole, bot.OriginalRequestId);

            float aoaDeg = 0f;
            if (a.rb != null && a.rb.linearVelocity.sqrMagnitude > 1f)
            {
                Vector3 localVel = Quaternion.Inverse(a.transform.rotation) * a.rb.linearVelocity;
                aoaDeg = -Mathf.Atan2(localVel.y, localVel.z) * Mathf.Rad2Deg;
            }
            Ui.Label("Speed: " + DebugTheme.F(a.speed, "0") + " m/s   |   Radar Alt: " + DebugTheme.F(a.radarAlt, "0") + " m   |   G: "
                + DebugTheme.F(g, "0.0") + "   |   AoA: " + DebugTheme.F(aoaDeg, "0.0") + " deg", DebugTheme.LabelSmall);
            Ui.EndVertical();
        }

        /// <summary>
        /// <see cref="GlocView.Reserve"/> of the bot's pilot; NaN = no G-LOC model: unmanned, switched off, or never stepped (helicopters).
        /// <paramref name="outLeft"/> = seconds until he wakes, 0 = conscious. Also for the server's snapshot, so nothing is drawn here.
        /// </summary>
        internal static float GlocReserve(BotState bot, out float outLeft)
        {
            outLeft = 0f;
            PilotBrain b = bot.Brain;
            if (bot.IsMechanical || !BrainConfig.On || !BrainConfig.Gloc.Value || float.IsNegativeInfinity(b.GlocAt))
            {
                return float.NaN;
            }
            if (GlocControl.Out(bot))
            {
                outLeft = b.Gloc.OutLeft;
                return 0f;
            }
            return GlocView.Reserve(b.Gloc.BloodPressure, Time.timeSinceLevelLoad - b.GlocAt);
        }

        /// <summary>Fuel, flares, capacitor and G-LOC bars. <paramref name="flares"/> below 0, a NaN charge or reserve = the aircraft has none.</summary>
        private static void DrawResourceBars(float fuel, int flares, int flaresMax, float charge, float chargeKj, float gReserve, float glocOutLeft, float g)
        {
            const float width = 64f;
            DebugTheme.DrawBar("Fuel", fuel, LevelColor(fuel, 0.20f, 0.40f), DebugTheme.F(fuel * 100f, "0") + "%", width);

            if (flares < 0)
            {
                DrawNoResource("Flares", width);
            }
            else if (flaresMax > 0)
            {
                float left = flares / (float)flaresMax;
                DebugTheme.DrawBar("Flares", left, LevelColor(left, 0.20f, 0.40f), flares + "/" + flaresMax, width);
            }
            else
            {
                // The full load is unknown: the count alone, no bar that would claim a fraction.
                Ui.BeginHorizontal();
                Ui.Label("Flares", DebugTheme.LabelMuted, GUILayout.Width(width));
                Ui.Label(DebugTheme.Colored(flares.ToString(), flares == 0 ? DebugTheme.Bad : DebugTheme.TextPrimary), DebugTheme.LabelSmall);
                Ui.EndHorizontal();
            }

            if (float.IsNaN(charge))
            {
                DrawNoResource("Capacitor", width);
            }
            else
            {
                string energy = chargeKj >= 10000f ? DebugTheme.F(chargeKj / 1000f, "0.0") + "MJ" : DebugTheme.F(chargeKj, "0") + "kJ";
                // Vanilla target choice wants a charge of 0.6 for energy weapons.
                DebugTheme.DrawBar("Capacitor", charge, LevelColor(charge, 0.30f, 0.60f),
                    DebugTheme.F(charge * 100f, "0") + "% " + energy, width);
            }

            if (float.IsNaN(gReserve))
            {
                DrawNoResource("G-LOC", width);
            }
            else
            {
                // Half = the player's screen starts to darken, empty = out.
                DebugTheme.DrawBar("G-LOC", gReserve, LevelColor(gReserve, 0.20f, 0.50f), glocOutLeft > 0f
                    ? DebugTheme.Colored("OUT " + DebugTheme.F(glocOutLeft, "0.0") + "s", DebugTheme.Bad)
                    : DebugTheme.F(gReserve * 100f, "0") + "% " + DebugTheme.F(g, "0.0") + "g", width);
            }
        }

        /// <summary>Own radar, what the enemy datalink knows of the aircraft, and what the director spawned it for.</summary>
        private static void DrawSortieStatus(bool hasRadar, bool radarOn, DatalinkSight sight, float sightAge, MissionType originalRole, int originalRequest)
        {
            string radar = !hasRadar ? DebugTheme.Colored("none", DebugTheme.TextMuted)
                : radarOn ? DebugTheme.Colored("ON", DebugTheme.Good) : DebugTheme.Colored("OFF", DebugTheme.Warn);
            string seen = sight == DatalinkSight.Tracked ? DebugTheme.Colored("TRACKED", DebugTheme.Bad)
                : sight == DatalinkSight.LastKnown
                    ? DebugTheme.Colored("LAST KNOWN " + DebugTheme.F(sightAge, "0") + "s ago", DebugTheme.Warn)
                    : DebugTheme.Colored("NOT DETECTED", DebugTheme.Good);
            Ui.Label("Radar: " + radar + "  |  Enemy datalink: " + seen, DebugTheme.LabelSmall);
            Ui.Label("Original sortie: " + (originalRole == MissionType.None
                    ? DebugTheme.Colored("not from the director", DebugTheme.TextMuted)
                    : DebugTheme.Colored(MissionTypes.Name(originalRole).ToUpperInvariant(), DebugTheme.TextAccent) + " (req #" + originalRequest + ")"),
                DebugTheme.LabelSmall);
        }

        private static void DrawNoResource(string label, float width)
        {
            Ui.BeginHorizontal();
            Ui.Label(label, DebugTheme.LabelMuted, GUILayout.Width(width));
            Ui.Label("none", DebugTheme.LabelSmall);
            Ui.EndHorizontal();
        }

        private static Color LevelColor(float level, float bad, float warn)
        {
            return level < bad ? DebugTheme.Bad : level < warn ? DebugTheme.Warn : DebugTheme.Good;
        }

        private static void DrawThreatsCard(BotState bot)
        {
            TacticsState t = bot.Tactics;
            if (t.Threats.Count == 0)
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            Ui.BeginVertical(DebugTheme.CardAlt);
            Ui.Label(DebugTheme.Colored("INCOMING MISSILE THREATS (" + t.Threats.Count + ")", DebugTheme.Bad), DebugTheme.Section);
            for (int i = 0; i < t.Threats.Count; i++)
            {
                MissileThreat th = t.Threats[i];
                string action = th.Defending
                    ? (th.LastDitch ? "LAST-DITCH" : th.Radar ? DefencePlanner.Name(th.Maneuver) + (th.InNotch ? " + NOTCH" : "") + (th.InCover ? " + TERRAIN" : "") : "FLARES")
                      + (th.Counter == Pure.Brain.MissileCounter.Jammer && t.JamOn ? " + ECM" : "")
                      + (!float.IsNaN(th.EvadeAltitude) ? " @" + DebugTheme.F(th.EvadeAltitude, "0") + "m" : "")
                    : float.IsNaN(th.NoticeAt) ? "unseen"
                    : th.NoticeAt > now ? "react in " + DebugTheme.F(th.NoticeAt - now, "0.0") + "s"
                    : "queued";
                Ui.Label("  " + th.Seeker + " #" + th.Id + "  ->  " + DebugTheme.Colored(action, th.Defending ? DebugTheme.Bad : DebugTheme.Warn),
                    DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private static void DrawRecentEvents(BotState bot)
        {
            int count = Mathf.Min(NucleusConfig.OverlayRecentEvents.Value, bot.Recent.Count);
            if (count <= 0)
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("RECENT BOT EVENTS (" + count + ")", DebugTheme.Section);
            for (int i = bot.Recent.Count - 1; i >= bot.Recent.Count - count; i--)
            {
                Ui.Label("  " + TraceText.Short(in bot.Recent[i]), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }
    }
}
