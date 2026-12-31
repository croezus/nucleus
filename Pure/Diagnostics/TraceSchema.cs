using System;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// JSON names of the generic <see cref="TraceEvent"/> fields per kind. A null name means the field is not written.
    /// New phases add kinds here; the offline tools (<c>Tools/trace.py</c>) read the same names.
    /// </summary>
    public sealed class TraceSchema
    {
        private static readonly TraceSchema[] Table = Build();

        public readonly string Event;
        public readonly string A;
        public readonly string B;
        public readonly string C;
        public readonly string I0;
        public readonly string I1;
        public readonly string I2;
        public readonly string[] F;

        private TraceSchema(string ev, string a = null, string b = null, string c = null,
            string i0 = null, string i1 = null, string i2 = null, string[] f = null)
        {
            Event = ev;
            A = a;
            B = b;
            C = c;
            I0 = i0;
            I1 = i1;
            I2 = i2;
            F = f ?? Array.Empty<string>();
        }

        public static TraceSchema For(TraceKind kind)
        {
            int i = (int)kind;
            return i < Table.Length && Table[i] != null ? Table[i] : Table[(int)TraceKind.Raw];
        }

        private static TraceSchema[] Build()
        {
            var t = new TraceSchema[Enum.GetValues(typeof(TraceKind)).Length];
            t[(int)TraceKind.Raw] = new TraceSchema("raw");
            t[(int)TraceKind.SessionStart] = new TraceSchema("session");
            t[(int)TraceKind.SessionEnd] = new TraceSchema("session_end");
            t[(int)TraceKind.BotSpawn] = new TraceSchema("spawn", a: "pilot", b: "hosting", f: new[] { "skill" });
            t[(int)TraceKind.BotRemoved] = new TraceSchema("removed", a: "how");
            t[(int)TraceKind.BotDeath] = new TraceSchema("death", a: "reason", b: "cause", c: "dirRole", i0: "killer", i1: "agLeft", i2: "aaLeft",
                f: new[] { "risk", "alr", "ralt", "spd", "detached", "fuel", "dmgPierce", "dmgBlast", "dmgFire", "dmgImpact", "dmgG", "dmgAge" });
            t[(int)TraceKind.PilotState] = new TraceSchema("state", a: "from", b: "to");
            t[(int)TraceKind.RecorderDump] = new TraceSchema("dump", a: "reason", i0: "dump", i1: "samples");
            t[(int)TraceKind.Sample] = new TraceSchema("sample", a: "mode", b: "evade", c: "dirRole", i0: "dump", i1: "tgt", i2: "dirTgt",
                f: new[] { "x", "y", "z", "spd", "ralt", "g", "fuel", "tgtRange", "tgtAspect", "msl", "pitch", "vy", "thr", "risk", "alr", "ag", "roll", "aoa", "pCmd", "ctrlFlags" });
            t[(int)TraceKind.Anomaly] = new TraceSchema("anomaly", a: "check", b: "detail", c: "severity", f: new[] { "value", "limit" });
            t[(int)TraceKind.Exception] = new TraceSchema("exception", a: "where", b: "message");
            t[(int)TraceKind.Bookmark] = new TraceSchema("bookmark", a: "note", i0: "n");
            t[(int)TraceKind.Perf] = new TraceSchema("perf", a: "subsystem", f: new[] { "avgMs", "maxMs", "timeScale" });
            t[(int)TraceKind.Hosting] = new TraceSchema("hosting", a: "action", b: "detail");
            t[(int)TraceKind.Log] = new TraceSchema("log", a: "level", b: "message");
            t[(int)TraceKind.Config] = new TraceSchema("config", a: "key", b: "value");

            // Phase 2 (Tactics). See Docs/ROADMAP.md phase 2.
            t[(int)TraceKind.Loadout] = new TraceSchema("loadout", a: "role", b: "countermeasures", c: "weapons", i0: "agStores", i1: "aaStores",
                f: new[] { "aaRange", "gunRange", "defendRadius", "flares", "jamIntensity" });
            // via (first alert only): 0 = vanilla seeker / own faction, 1 = sight within the missile sight range, 2 = launch cue (Sensors).
            t[(int)TraceKind.MissileAlert] = new TraceSchema("msl_alert", a: "seeker", b: "noticed", c: "ownerType", i0: "msl", i1: "via",
                f: new[] { "dist", "delay", "offNose", "owner" });
            t[(int)TraceKind.MissileLaunch] = new TraceSchema("msl_launch", a: "seeker", b: "weapon", i0: "msl", i1: "tgt",
                f: new[] { "range", "alt", "tgtAlt", "tgtAspect", "maxRange", "ata" }); // ata: nose to target when the missile leaves
            t[(int)TraceKind.MissileEnd] = new TraceSchema("msl_end", a: "outcome", b: "maneuver", i0: "msl",
                f: new[] { "minDist", "flightTime", "flaresUsed", "jamSeconds", "defending", "flaresLeft", "jamNotchSeconds" });
            t[(int)TraceKind.PreemptiveFlare] = new TraceSchema("preflare", i0: "threat", f: new[] { "dist", "noseAngle" });
            t[(int)TraceKind.Fix] = new TraceSchema("fix", a: "what", b: "detail");
            // action: hold (own missile ended near a live target) / veto (a shot held back) / out (pilot out, shot vetoed);
            // by: missile / vanilla / brain / choice. until = end of the hold (mission time; NaN for out).
            t[(int)TraceKind.BdaHold] = new TraceSchema("bda_hold", a: "action", b: "by", i0: "tgt", i1: "msl", f: new[] { "missDist", "until", "detached" });
            // class = gun / aa / ag / none (PilotProfile rule) and seeker after a colon. Seeker values: -1 / NaN where the seeker has none.
            t[(int)TraceKind.Weapon] = new TraceSchema("weapon", a: "weapon", b: "class", i0: "ammo",
                f: new[] { "antiAir", "antiSurface", "antiRadar", "minRange", "maxRange", "pK", "flareRejection", "seekerRange", "minSignal", "jamTolerance" });

            // Shooter side, any config: tgtState = alive / out / unknown when the missile was deregistered. agl near 0 = it hit the ground.
            t[(int)TraceKind.MissileGone] = new TraceSchema("msl_gone", a: "seeker", b: "tgtState", i0: "msl", i1: "tgt",
                f: new[] { "flightTime", "tgtDist", "speed", "agl" });

            // Phase 3b (Brain). See Docs/ROADMAP.md phase 3b. Mode names: BrainModes; "from" in brain_mode is the previous mode's index (BrainMode).
            t[(int)TraceKind.BrainMode] = new TraceSchema("brain_mode", a: "to", b: "reason", i0: "tgt", i1: "losers",
                f: new[] { "dist", "speed", "dwell", "alt", "from" });
            t[(int)TraceKind.BrainDefeat] = new TraceSchema("brain_defeat", a: "maneuver", b: "choice", i0: "msl",
                f: new[] { "dist", "tti", "mslSpeed", "ownSpeed", "band", "reactDelay", "inWindow", "lookDown", "beamErr", "notchDive" });
            t[(int)TraceKind.ThreatReact] = new TraceSchema("threat_react", a: "reaction", b: "trigger", i0: "contact",
                f: new[] { "dist", "hotFor", "seconds", "hisRange", "skill" });
            t[(int)TraceKind.BrainRoll] = new TraceSchema("brain_roll", a: "what", b: "result", f: new[] { "p", "roll" });
            t[(int)TraceKind.PilotReport] = new TraceSchema("pilot_report", a: "kind", b: "launcherType", i0: "launcher",
                f: new[] { "dist", "p", "roll" });
            t[(int)TraceKind.BrainFault] = new TraceSchema("brain_fault", a: "where", b: "message", i0: "faults");
            t[(int)TraceKind.BrainLaunch] = new TraceSchema("brain_launch", a: "weapon", b: "reason", i0: "tgt", i1: "inFlight",
                f: new[] { "range", "rdyn", "rlaunch", "mar", "aspect", "closure", "skill", "maxRange", "pk", "eta", "tgtFlares", "tgtHeat", "tgtIdleHeat" });
            t[(int)TraceKind.BrainLaunchHold] = new TraceSchema("brain_launch_hold", a: "weapon", b: "reason", i0: "tgt", i1: "inFlight",
                f: new[] { "range", "rlaunch", "aspect", "closure", "ata", "skill", "maxRange", "pk", "minPk", "alt", "tgtFlares", "tgtHeat", "tgtIdleHeat" });
            t[(int)TraceKind.BrainClimb] = new TraceSchema("brain_climb", a: "action", b: "reason", i0: "tgt",
                f: new[] { "alt", "goal", "range", "risk", "seconds" });
            t[(int)TraceKind.SlowClimb] = new TraceSchema("slow_climb", a: "action",
                f: new[] { "speed", "corner", "aoa", "ralt", "hold", "available" });
            t[(int)TraceKind.Merge] = new TraceSchema("merge", a: "choice", b: "side", i0: "tgt",
                f: new[] { "s0", "s1", "s2", "s3", "speedRatio" });
            t[(int)TraceKind.BrainGuns] = new TraceSchema("brain_guns", a: "action", b: "kind", i0: "tgt", i1: "harass",
                f: new[] { "range", "ata", "sigma", "yaw", "pitch", "minAim", "tol", "fireRange", "bore", "bursts" });
            t[(int)TraceKind.BrainSeparate] = new TraceSchema("brain_separate", a: "reason", b: "phase", i0: "from",
                f: new[] { "range", "fuel", "speed", "seconds", "alr", "risk", "riskAhead" });
            t[(int)TraceKind.BrainAux] = new TraceSchema("brain_aux", a: "channel", b: "mode", c: "kind", i0: "tgt", i1: "count",
                // bomb_spread (tracker #95): count = entries of a stratobomb salvo (one bomb each), range = reach of the bombs (m), charge = entries redirected.
                // egress (phase 10): range = the risk here. laser_*: off = angle from the cone axis to the target (deg), fired = seconds of
                // real fire at the target before this event (laser_on / laser_switch: at the previous target).
                f: new[] { "range", "charge", "off", "fired" });
            t[(int)TraceKind.Stratobomb] = new TraceSchema("stratobomb", a: "phase", b: "reason", i0: "tgt", i1: "bombs",
                f: new[] { "alt", "cruiseAlt", "speed", "dist", "eta", "armDelay", "miss", "diveDeg" });
            t[(int)TraceKind.BrainProfile] = new TraceSchema("brain_profile", a: "profile", b: "step", i0: "tgt",
                f: new[] { "score", "range", "mar", "dor", "commit" });
            t[(int)TraceKind.BrainFuel] = new TraceSchema("brain_fuel", a: "state", b: "reason",
                f: new[] { "fuel", "bingo", "joker", "baseDist", "burn" });
            t[(int)TraceKind.ElemForm] = new TraceSchema("elem_form", a: "action", b: "reason", i0: "elem", i1: "wing",
                f: new[] { "dist", "leadSkill", "wingSkill" });
            t[(int)TraceKind.ElemSort] = new TraceSchema("elem_sort", i0: "elem", i1: "groupSize",
                f: new[] { "t0", "t1" });
            t[(int)TraceKind.ElemProfile] = new TraceSchema("elem_profile", a: "profile", b: "reason", i0: "elem", i1: "groupKey",
                f: new[] { "score", "range", "leadSkill" });
            t[(int)TraceKind.ElemLatch] = new TraceSchema("elem_latch", a: "action", b: "step", i0: "elem", i1: "tgt",
                f: new[] { "slot", "shooter" });
            t[(int)TraceKind.ElemTask] = new TraceSchema("elem_task", a: "step", b: "tactic", i0: "elem", i1: "tgt",
                f: new[] { "slot", "side", "helpTgt" });

            // Network handshake (phase 8, the server's side): a = event (hello, welcome, peer_out, parity, refused, mismatch),
            // b = player name, i0 = the peer's protocol, i1 = mod peers now; f: parity (1 = on), non-host players now.
            t[(int)TraceKind.Net] = new TraceSchema("net", a: "event", b: "player", i0: "protocol", i1: "peers",
                f: new[] { "parity", "players" });
            // Bot advantage (0.12.0): a = spoof, b = missile type, i0 = missile id, i1 = shooter id;
            // f: range to the bot (m), opening time (s), opening time needed (s), missile flight time (s).
            t[(int)TraceKind.Assist] = new TraceSchema("assist", a: "what", b: "weapon", i0: "msl", i1: "shooter",
                f: new[] { "range", "open", "need", "flight" });
            // Engine data of a type (0.14.0), once per type per session: a = aircraft type, b = source (turbojet / turbofan, doctrine override),
            // i0 = afterburner allowed in transit; f: MIL throttle, MIL / max thrust (N), MIL / max burn (kg/s), internal fuel (kg).
            t[(int)TraceKind.Engines] = new TraceSchema("engines", a: "aircraft", b: "source", i0: "abTransit",
                f: new[] { "milThrottle", "milThrust", "maxThrust", "milBurn", "maxBurn", "fuel" });
            // Flight assist switched by the brain (0.14.0): a = off / on, b = why (fight / energy / ground / gloc / leave);
            // f: speed (m/s), q ratio to corner, pilot g, simulated blood pressure, seconds since the last switch.
            t[(int)TraceKind.FlightAssist] = new TraceSchema("flight_assist", a: "state", b: "why",
                f: new[] { "speed", "q", "g", "blood", "held", "turnRate", "dSpeed", "maxAlpha", "limited" });
            // Pre-warning missile cue (0.14.0): a = pitbull / datalink, b = seeker, i0 = missile id, i1 = shooter id;
            // f: range (m), time to go (s), off-boresight of the missile's velocity to us (deg).
            t[(int)TraceKind.MissileCue] = new TraceSchema("missile_cue", a: "via", b: "seeker", i0: "msl", i1: "shooter",
                f: new[] { "range", "tgo", "off" });
            // Power use (0.14.0), every 60 s per brain bot with an afterburner: a = mil / ab_transit (the type's transit policy);
            // f: seconds dry and in afterburner in transit (task mode), then in fights, since spawn; fuel fraction; pilot level;
            // climbAb / returnAb = seconds of afterburner in a climb / on a stratobomber's way home (tracker #61).
            t[(int)TraceKind.Power] = new TraceSchema("power", a: "policy",
                f: new[] { "transitDry", "transitAb", "fightDry", "fightAb", "fuel", "skill", "turnOn", "dvOn", "turnOff", "dvOff", "climbAb", "returnAb" });
            // Gun aim detail (0.15.4, Brain.Guns.AimTraceHz): a = snapshot / tracking, i0 = target, i1 = 1 while firing;
            // f: range (m), aim error from the gun axis (deg), its right / up parts in body axes (deg), its rate (deg/s), stick pitch (before the fly-by-wire; b = the law that gave it) / roll / yaw
            // (last frame), speed / corner, AutoAim effort.
            t[(int)TraceKind.BrainAim] = new TraceSchema("brain_aim", a: "kind", b: "stick", i0: "tgt", i1: "firing",
                f: new[] { "range", "off", "right", "up", "rate", "pitch", "roll", "yaw", "speedRatio", "effort" });
            // Fight sample (0.15.7, Brain.Guns.FightTrace): 1 Hz while an enemy aircraft is within 10 km. a = brain mode, b = WVR branch,
            // i0 = target (or the nearest enemy), i1 = gun rounds left (or live A-A missiles when gun is absent/dry); f: altitude (m), speed (m/s), range (m), closure (m/s, + closing),
            // throttle out, G, our nose off him (deg), his nose off us (deg), his altitude minus ours (m), 1 when we see him,
            // angle of attack (deg), corner speed (m/s), radar altitude (m), lowest height the pursuit may aim at (m, WVR / merge; V28),
            // vertical move in the aim point (m, + up: yo-yo, out of plane; V36), turn radius at the present speed (m; V38).
            // blood = blood pressure of the G-LOC model (GL1). branch in wvr = intent/move of the dogfight core (V38). bank (deg, right wing down = +), gnd = share of the time since the last
            // sample under the ground override (V42). nozzle = deg down, only on a Vortex or Vagrant in a fight (V57).
            // leadOff = our nose off the lead point (deg; V21): on an intercept course the nose is ahead of him, so ata alone looks bad.
            t[(int)TraceKind.BrainFight] = new TraceSchema("brain_fight", a: "mode", b: "branch", i0: "tgt", i1: "ammo",
                f: new[] { "alt", "speed", "range", "closure", "throttle", "g", "ata", "hisAta", "dAlt", "seen", "aoa", "corner", "ralt", "floor", "vert", "rNow", "bank", "gnd", "nozzle", "blood", "leadOff" });
            // 0.16.1 focus events. see: sensor = radar / eye, mode = brain mode, contact; f: range (m), offNose (our nose to him, deg),
            // aspect (his tail to us = 0, deg), dAlt (his height - ours, m), gap (s since the last sighting; null = first);
            // 0.16.2 own eyes: zone = 0 gaze / 1 peripheral (-1 = a vanilla sensor), visRange = the eyes' range against him (m; null for vanilla).
            t[(int)TraceKind.See] = new TraceSchema("see", a: "sensor", b: "mode", i0: "contact", i1: "zone",
                f: new[] { "range", "offNose", "aspect", "dAlt", "gap", "visRange" });
            // lost: held = s of the run of sightings, range now (m), unseen = s since the last sighting; sensor = lane of the last sighting.
            t[(int)TraceKind.Lost] = new TraceSchema("lost", a: "mode", b: "sensor", i0: "contact", f: new[] { "held", "range", "unseen" });
            // memory: source = true (Assist.TrueKinematics) / extrap; err = picture vs true position (m), unseen (s), range (m), age of the state (s),
            // velErr = picture vs true velocity (m/s).
            t[(int)TraceKind.Memory] = new TraceSchema("memory", a: "source", i0: "contact", f: new[] { "err", "unseen", "range", "age", "velErr" });
            // visual: phase = retain (seconds = retention left) / reacquired / expired (seconds blind); range, ata to the target.
            t[(int)TraceKind.Visual] = new TraceSchema("visual", a: "phase", i0: "tgt", f: new[] { "seconds", "range", "ata" });
            // 0.16.2 ground_avoid: phase = on / off, mode = brain mode; f: radar alt (m), speed (m/s), vertical speed (m/s), vertical accel (m/s²),
            // then on: recovery altitude needed, predicted radar alt, predicted vertical speed, roll error from upright (deg), reaction time (s);
            // held = s the override lasted (off only).
            // trigger (on only): 1 = predicted altitude, 2 = terrain ahead, 3 = emergency floor; obstDist = terrain-probe hit along the velocity (m, 0 = none).
            t[(int)TraceKind.GroundAvoid] = new TraceSchema("ground_avoid", a: "phase", b: "mode", i0: "trigger", i1: "obstDist",
                f: new[] { "ralt", "speed", "vy", "ay", "needed", "altPred", "vyPred", "bank", "react", "held" });
            // 0.16.2 gaze: kind = scan / track / check6, mode = brain mode, tgt = the watched bandit (0 in a scan); range to it (m).
            t[(int)TraceKind.Gaze] = new TraceSchema("gaze", a: "kind", b: "mode", i0: "tgt", f: new[] { "range" });
            // 0.19.0 risk map.
            t[(int)TraceKind.RiskType] = new TraceSchema("risk_type", a: "class", b: "weapon", i0: "gun", i1: "los",
                f: new[] { "antiAir", "antiSurface", "minRange", "maxRange", "minAlt", "maxAlt", "maxSpeed" });
            t[(int)TraceKind.RiskThreat] = new TraceSchema("risk_threat", a: "faction", b: "action", i0: "bands", i1: "stations",
                f: new[] { "range", "pk", "x", "z", "moved", "launchers", "assumed" });
            t[(int)TraceKind.RiskRebuild] = new TraceSchema("risk_rebuild", a: "faction", b: "layers", i0: "ad", i1: "air",
                f: new[] { "cells", "chunks", "frames", "ms", "adCells", "airCells", "cellM", "maxStepMs", "workerMs", "airStale" });
            t[(int)TraceKind.RiskRoute] = new TraceSchema("risk_route", a: "event", b: "user", i0: "pts", i1: "tgt",
                f: new[] { "directMax", "routeMax", "directExp", "routeExp", "ratio", "alr", "band", "ms", "extra", "expanded", "maxStepMs", "frames" });
            t[(int)TraceKind.RiskTarget] = new TraceSchema("risk_target", a: "tgtType", b: "weapon", i0: "tgt", i1: "band",
                f: new[] { "ringRisk", "alr", "range", "dist" });
            // reason = AgFireGate's, or obscured (an ARAD in range without line of sight). At most one per 5 s and bot.
            t[(int)TraceKind.AgHold] = new TraceSchema("ag_hold", a: "reason", b: "weapon", i0: "tgt",
                f: new[] { "range", "maxRange", "alt" });
            // event = new, go_in, timeout; user = task (the assigned radar) or attack; dist = point to radar, own = bot to radar.
            t[(int)TraceKind.SeadPoint] = new TraceSchema("sead_point", a: "event", b: "user", i0: "tgt",
                f: new[] { "dist", "own", "needAlt", "alt", "risk", "alr", "x", "z" });
            t[(int)TraceKind.RiskDump] = new TraceSchema("risk_dump", a: "faction", b: "reason", i0: "seq", i1: "cells",
                f: new[] { "ms" });
            // 0.20.0 faction director.
            t[(int)TraceKind.DirRequest] = new TraceSchema("dir_request", a: "event", b: "role", i0: "req", i1: "tgt",
                f: new[] { "prio", "x", "z", "value", "rej", "type", "src" });
            t[(int)TraceKind.DirObjective] = new TraceSchema("dir_obj", a: "objective", b: "kind", i0: "targets", i1: "known",
                f: new[] { "x", "z" });
            t[(int)TraceKind.DirReport] = new TraceSchema("dir_report", a: "state", b: "launcher", i0: "tgt", i1: "req",
                f: new[] { "dist" });
            t[(int)TraceKind.DirCheck] = new TraceSchema("dir_check", a: "verdict", b: "reason", c: "stage", i0: "req", i1: "threat",
                // stage: plan = from the nearest free aircraft or airbase, reassign / recheck = from the aircraft own. weapon: its range, x / z: the start point.
                f: new[] { "routeMax", "ringRisk", "routeSup", "ringSup", "alr", "risk", "residual", "range", "sup", "ms", "own", "weapon", "band", "x", "z" });
            t[(int)TraceKind.DirPackage] = new TraceSchema("dir_package", a: "event", b: "roles", c: "slots", i0: "pkg", i1: "req",
                f: new[] { "members", "x", "z", "eta", "age", "pushIn", "rx", "rz" });
            t[(int)TraceKind.DirAssign] = new TraceSchema("dir_assign", a: "role", b: "phase", i0: "pkg", i1: "tgt",
                f: new[] { "dist", "alr", "engageR", "pushIn", "score", "req", "near", "nearDist", "plain", "nearShare" });
            t[(int)TraceKind.DirPush] = new TraceSchema("dir_push", a: "event", b: "phase", i0: "pkg", i1: "req",
                f: new[] { "at", "members", "late", "masked" });
            t[(int)TraceKind.DirRelease] = new TraceSchema("dir_release", a: "role", b: "reason", i0: "pkg", i1: "tgt",
                f: new[] { "held", "req" });
            t[(int)TraceKind.DirSortie] = new TraceSchema("dir_sortie", a: "event", b: "type", c: "alt", i0: "req", i1: "role",
                // alt: the best other type and why it did not fly (PassedOver); quality / altQuality: best score of each type without variety and price.
                // exch / altExch (SEAD spawns only): LossStats.ExchangeFactor of both types, part of their quality.
                f: new[] { "supply", "reserve", "active", "limit", "fit", "composed", "bases", "demands", "nuke", "fuel", "quality", "altQuality", "altActive", "topOnly", "hvt", "exch", "altExch" });
            t[(int)TraceKind.DirRoles] = new TraceSchema("dir_roles", a: "type", b: "best", i0: "ag", i1: "aa",
                f: new[] { "as", "int", "sf", "atk", "bmb", "sead", "ew", "relCost", "turn", "rangeMil", "volley" });
            t[(int)TraceKind.DirPools] = new TraceSchema("dir_pools", a: "action", b: "detail", i0: "limit", i1: "req",
                f: new[] { "defCap", "offCap", "flexCap", "flexToDef", "inDef", "inOff", "inFlex" });
            t[(int)TraceKind.IdleLand] = new TraceSchema("idle_land", a: "action", b: "type",
                f: new[] { "idleSec", "fuel", "baseDist" });
            t[(int)TraceKind.DamageRtb] = new TraceSchema("damage_rtb", a: "reason",
                f: new[] { "detached", "thrust", "deadEngines", "controlSurfaces" });
            t[(int)TraceKind.AwacsStation] = new TraceSchema("awacs_station", a: "mode", i0: "pkg", i1: "req", i2: "station",
                f: new[] { "dist", "leash", "alt", "ralt", "speed", "hold", "x", "z" });
            // Human player telemetry (isolated from AI bot stats).
            t[(int)TraceKind.PlayerSpawn] = new TraceSchema("player_spawn", a: "player", b: "pilot", i0: "local",
                f: new[] { "aaStores", "agStores", "flares", "jam", "rcs" });
            t[(int)TraceKind.PlayerDeath] = new TraceSchema("player_death", a: "reason", b: "lastThreat",
                f: new[] { "alt", "ralt", "speed", "g", "fuel" });
            t[(int)TraceKind.PlayerRemoved] = new TraceSchema("player_removed", a: "how");
            t[(int)TraceKind.PlayerFight] = new TraceSchema("player_fight", a: "phase", b: "flags", i0: "tgt", i1: "msl",
                f: new[] { "alt", "ralt", "speed", "g", "aoa", "turnRate", "throttle", "range", "closure", "ata" });
            t[(int)TraceKind.PlayerCtrl] = new TraceSchema("player_ctrl", a: "phase", i0: "tgt",
                f: new[] { "pitch", "roll", "yaw", "throttle", "brake", "tvc", "vy", "hisAta", "dAlt", "mslDist" });
            t[(int)TraceKind.PlayerLaunch] = new TraceSchema("player_launch", a: "weapon", b: "seeker", i0: "msl", i1: "tgt",
                f: new[] { "range", "closure", "offNose", "tgtAspect", "alt", "tgtAlt", "speed", "tgtSpeed", "g", "aoa" });
            t[(int)TraceKind.PlayerGuns] = new TraceSchema("player_guns", a: "weapon", b: "action", i0: "tgt", i1: "rounds",
                f: new[] { "dur", "range", "minRange", "ata", "minAta", "closure", "speed", "tgtSpeed", "g", "aoa" });
            t[(int)TraceKind.PlayerCm] = new TraceSchema("player_cm", a: "station", b: "seeker", i0: "msl", i1: "used",
                f: new[] { "dur", "mslDist", "mslTti", "beamErr", "throttle", "g", "speed", "alt" });
            t[(int)TraceKind.PlayerAssist] = new TraceSchema("player_assist", a: "state", b: "tgtType", i0: "tgt", i1: "mslCount",
                f: new[] { "speed", "alt", "ralt", "g", "aoa", "held", "turnRate", "dSpeed", "maxAoa", "range" });
            t[(int)TraceKind.PlayerTarget] = new TraceSchema("player_target", a: "what", b: "name", i0: "tgt", i1: "count",
                f: new[] { "range", "offNose", "aspect", "dAlt" });
            t[(int)TraceKind.PlayerRadar] = new TraceSchema("player_radar", a: "state", i0: "tgt",
                f: new[] { "range", "alt", "speed" });
            // AI logistics (airbase repair, airbase AD, hold-position AD replacement, Stratolance radar recovery).
            t[(int)TraceKind.Logistics] = new TraceSchema("logistics", a: "action", b: "detail", i0: "need", i1: "unit",
                f: new[] { "x", "z", "dist", "prio", "count", "straight", "grade" }); // straight: ground_assign only, dist is the length of the drive there
            // grade: cargo_landed only, steepest part of the straight way to its place, degrees
            t[(int)TraceKind.SortieSummary] = new TraceSchema("sortie_summary", a: "outcome", b: "weapons", c: "roles",
                i0: "anomalies", i1: "agInit", i2: "agLeft",
                f: new[] { "airSec", "offMissionSec", "redZoneSec", "minSpd", "maxPitch", "maxRisk", "aaInit", "aaLeft", "modeSwitches", "groundAvoids" });
            // Own navigation. route_plan: plan = direct / route / low / vhigh / blocked; ahead = air-defence risk outside the terminal radius
            // (only computed when the route is above the ALR).
            t[(int)TraceKind.RoutePlan] = new TraceSchema("route_plan", a: "plan", b: "user", c: "goal", i0: "points", i1: "tgt",
                f: new[] { "risk", "alr", "exposure", "dist", "x", "z", "ahead" });
            t[(int)TraceKind.Checkpoint] = new TraceSchema("checkpoint", a: "action", b: "user", c: "kind", i0: "next", i1: "points",
                f: new[] { "x", "z" });
            // angle and held = degrees clockwise from the threat's bearing (escape: from the wanted heading); risk = worst air-defence risk
            // 5-15 s ahead on it, risk0 = on the first candidate; tti -1 = no missile in the air.
            t[(int)TraceKind.DefenceHeading] = new TraceSchema("defence_heading", a: "turn", i0: "threat",
                f: new[] { "angle", "risk", "risk0", "tti", "held" });
            // Coordinated pair salvos (SEAD / Strike).
            t[(int)TraceKind.SalvoPlan] = new TraceSchema("salvo_plan", a: "phase", b: "roles", i0: "salvo", i1: "tgt", i2: "shooters",
                f: new[] { "impactAt", "launchAt", "tof", "pk", "x", "z" });
            t[(int)TraceKind.SalvoFire] = new TraceSchema("salvo_fire", a: "weapon", i0: "salvo", i1: "tgt", i2: "msl",
                f: new[] { "plannedAt", "actualAt", "tof", "estImpact", "planImpact", "delta" });
            t[(int)TraceKind.SalvoAbort] = new TraceSchema("salvo_abort", a: "reason", b: "state", i0: "salvo", i1: "tgt", i2: "shooters",
                f: new[] { "waited", "pk" });
            // Performance. gc = garbage collections finished in the frame; steps = physics steps in it; skipped = slow frames since the last event.
            t[(int)TraceKind.SlowFrame] = new TraceSchema("slow_frame", a: "top1", b: "top2", c: "top3", i0: "gc", i1: "fighting", i2: "steps",
                f: new[] { "frameMs", "medianMs", "modMs", "ms1", "ms2", "ms3", "skipped", "timeScale" });
            t[(int)TraceKind.PerfFrame] = new TraceSchema("perf_frame", i0: "gc", i1: "fighting", i2: "bots",
                f: new[] { "medianMs", "p99Ms", "maxMs", "modAvgMs", "modMaxMs", "frames", "timeScale" });
            // Economy, $M. amount = change of the wallet; hull = paid for the hull; value = what the hull is worth; spawnRole = MissionType.
            t[(int)TraceKind.EcoSortie] = new TraceSchema("eco_sortie", a: "action", b: "role", c: "source", i0: "req", i1: "spawnRole",
                f: new[] { "amount", "hull", "weapons", "value", "revenue", "airSec", "balance" });
            t[(int)TraceKind.EcoWallet] = new TraceSchema("eco_wallet", a: "posture", i0: "bought", i1: "lostOwned", i2: "blocks",
                f: new[] { "balance", "funds", "distributed", "kills", "refunds", "hulls", "weapons", "start", "ratio", "slots", "surplus", "startFunds", "startSlots",
                    "escalation", "phase" });
            t[(int)TraceKind.EcoType] = new TraceSchema("eco_type", a: "aircraft", i0: "bases", i1: "restricted",
                f: new[] { "price", "supply", "reserve" });
            t[(int)TraceKind.DirOperation] = new TraceSchema("dir_operation", a: "event", b: "step", c: "reason", i0: "op", i1: "req", i2: "tgt",
                f: new[] { "kills", "losses", "failed", "threats", "age" });
            t[(int)TraceKind.Opportunity] = new TraceSchema("opportunity", a: "action", b: "tgtType", c: "weapon", i0: "tgt",
                f: new[] { "range", "weaponRange", "fuel" });
            // hold, agl = mean ordered and flown height while terrain was followed (sec); nap, low = share of it at <= 45 m and < 304 m, grade = mean slope ahead; ga* = overrides per trigger over the whole sortie; airTgtSec = s the height of a far air target was refused, homeSec = s on the way home.
            t[(int)TraceKind.LowFlight] = new TraceSchema("low_flight", i0: "gaAltitude", i1: "gaTerrain", i2: "gaEmergency",
                f: new[] { "sec", "hold", "agl", "nap", "low", "grade", "airTgtSec", "homeSec" });
            // The same samples apart: kind = leg, home (the way home over 8 km from the pattern), pattern (closer), high (over 600 m, on the way down or up).
            t[(int)TraceKind.LowLeg] = new TraceSchema("low_leg", a: "kind", f: new[] { "sec", "hold", "agl", "grade" });
            // offset, from = degrees right of the bearing to the goal, new and old.
            t[(int)TraceKind.MaskSteer] = new TraceSchema("mask_steer", f: new[] { "offset", "from", "ralt", "dist" });
            // A turn (bank over 30 deg for 6 s) begun under 200 m: height at its start, the highest, at its end, mean height ordered; own = share flown by LowTurn.
            // V52: a turn of a low guns defence begins: load with the side as sign (right = +), sec = its length, a = a ridge comes between or not.
            t[(int)TraceKind.LowEvade] = new TraceSchema("low_evade", a: "cover", i0: "from", f: new[] { "range", "ralt", "speed", "load", "sec" });
            t[(int)TraceKind.LowTurn] = new TraceSchema("low_turn", a: "mode", f: new[] { "sec", "start", "top", "end", "hold", "own" });
            // YW1: max = largest slip, deg; big = s over 8 deg; rudder = s with the rudders held out; swings = changes of side over 3 deg.
            t[(int)TraceKind.YawSlip] = new TraceSchema("yaw_slip", i0: "swings", f: new[] { "sec", "max", "big", "rudder" });
            // ratio = gain / loss; pk, ploss = estimated chances to kill and to be lost.
            t[(int)TraceKind.FightWorth] = new TraceSchema("fight_worth", a: "action", b: "tgtType", c: "regime", i0: "tgt", i1: "missiles", i2: "hisMissiles",
                f: new[] { "ratio", "pk", "ploss", "range", "enemies", "friends" });
            // reason = why the faction's last launch attempt failed (any role); tti = s until the nearest Piledriver hits.
            // state = airborne (on station, not about to leave) / launching / needed; supply = can_launch / no_supply, when one is still to be launched; need = LaserNeed (1 expected, 2 salvo).
            t[(int)TraceKind.BmdDemand] = new TraceSchema("bmd_demand", a: "state", b: "reason", c: "supply", i0: "req", i1: "tgt", i2: "need",
                f: new[] { "tti", "free", "limit", "balance", "escalation" });
            // event = start / refused / end; dist = aircraft to the defended point, moved = duty point to the normal orbit, sec = length of the duty.
            t[(int)TraceKind.BmdDuty] = new TraceSchema("bmd_duty", a: "event", b: "reason", i0: "tgt", i1: "missiles",
                f: new[] { "dist", "moved", "sec" });
            // action = land / eject / over_limit (the Mercator starts above the limit) / end; reason = its use (SlotUse), at the end done / task / no_launch;
            // hull = its price in $M, sec = since the release.
            t[(int)TraceKind.SlotRelease] = new TraceSchema("slot_release", a: "action", b: "reason", i0: "bot", i1: "need",
                f: new[] { "hull", "sec", "free", "limit" });
            // action = fight / leave / end; tgt = the enemy that decided it (0 = none).
            t[(int)TraceKind.LowFlares] = new TraceSchema("low_flares", a: "action", b: "reason", c: "mode", i0: "tgt", i1: "flares", i2: "max",
                f: new[] { "range", "ata", "hisAta" });
            // state = launching / departing / parked (an AWACS on the ground: awacs) / none; reason as in bmd_demand; hold = no hull may be bought.
            t[(int)TraceKind.AwacsWait] = new TraceSchema("awacs_wait", a: "state", b: "reason", c: "purchase", i0: "station", i1: "req", i2: "awacs",
                f: new[] { "sec", "free", "balance" });
            t[(int)TraceKind.AwacsPlan] = new TraceSchema("awacs_plan", a: "kind", i0: "station", f: new[] { "x", "z", "covered", "total" });
            // vy, roll, lateral (m right of the centreline of the landing direction): how the aircraft flies at the change.
            t[(int)TraceKind.LandingMode] = new TraceSchema("landing_mode", a: "to", b: "from", c: "gear",
                f: new[] { "speed", "corner", "ralt", "detached", "vy", "roll", "lateral" });
            // stores = clean / external (flown), reason = the policy's; risk = highest kill probability on the way, score = job x survival, of the clean and the full variant (full = 0 when the bays were enough).
            t[(int)TraceKind.StealthLoadout] = new TraceSchema("stealth_loadout", a: "stores", b: "type", c: "reason", i0: "req", i1: "role",
                f: new[] { "need", "cleanStores", "fullStores", "cleanRisk", "fullRisk", "cleanScore", "fullScore", "cleanRcs", "fullRcs" });
            // Tracker #106. decision = none (no hidden way, no stratobombing), launch, start (of the run), replan, seen (first time a known radar sees it
            // before the dive), seen_close (tracker #130: close enough to dive at once), abort; from = airbase or air; radar, seenX / seenZ / seenAlt = who sees it and where; dist = straight, length = over the via point.
            t[(int)TraceKind.StratoRoute] = new TraceSchema("strato_route", a: "decision", b: "from", c: "radar", i0: "req", i1: "tgt", i2: "radarId",
                f: new[] { "dist", "length", "viaX", "viaZ", "seenX", "seenZ", "seenAlt" });
            // kind = aircraft / ground; dist, stationDist = target to the jammer and to its station, toStation = jammer to its station (all horizontal).
            t[(int)TraceKind.SojStation] = new TraceSchema("soj_station", a: "kind", b: "state", i0: "tgt", i1: "pkg", i2: "jams",
                f: new[] { "dist", "range", "toStation", "stationDist", "alt", "inSight" }); // inSight: orbit points of 8 that see the target over the terrain
            // state = on / end (out of reach or nobody asks) / lost (the jammer is gone or goes home); dist = its orbit to the radar.
            t[(int)TraceKind.JamCover] = new TraceSchema("jam_cover", a: "state", i0: "tgt", i1: "req", f: new[] { "dist" });
            // action = move (every new point), stay (threat, but no better point), back; dist = threat to the normal orbit, shift = orbit moved by, gap = threat to the orbit now.
            t[(int)TraceKind.EscortLeash] = new TraceSchema("escort_leash", a: "action", i0: "ward", i1: "tgt", f: new[] { "wardDist", "tgtDist", "tgtWardDist" });
            t[(int)TraceKind.AwacsStandoff] = new TraceSchema("awacs_standoff", a: "action", i0: "threat", i1: "station", f: new[] { "dist", "shift", "gap" });
            // action = move / stay (no point, or the orbit is out of range) / deep / unknown (position of the jammer) / back; sinceJam = s since the radar was last blind.
            t[(int)TraceKind.AwacsJam] = new TraceSchema("awacs_jam", a: "action", b: "change", i0: "jammer", i1: "station",
                f: new[] { "dist", "range", "shift", "sinceJam" });
            // action = choose / reject / land / served / liftoff / abort; detail = the point's type or the reason; need, gives: 1 ammunition, 2 fuel;
            // dist, base = to the point and the airbase; saved = seconds; missing, stock = kg; cost = paid for ammunition; sec = time on the ground.
            t[(int)TraceKind.FieldRearm] = new TraceSchema("field_rearm", a: "action", b: "detail", c: "reason", i0: "point", i1: "need", i2: "gives",
                f: new[] { "x", "z", "dist", "base", "saved", "missing", "stock", "fuel", "cost", "sec", "lift" });
            // action = launch / release / drone (unit = the drone) / retask / home / skip; x, z = launch point; dist = from it to the target;
            // base = target to the nearest own airbase that launches the drones (none = no such airbase); drones = still aboard.
            t[(int)TraceKind.DroneCarrier] = new TraceSchema("drone_carrier", a: "action", b: "reason", i0: "req", i1: "tgt", i2: "drones",
                f: new[] { "x", "z", "dist", "base", "risk", "alr" });
            // Tracker #82. block = what kept the first unit aboard last: sink / low / line (off the line) / water / doors (shut), late = nothing, the
            // run began too late; late, limit = metres past the release point and accepted; vy = vertical speed;
            // left = units still aboard (less than the load: the rest of a string needs another pass).
            t[(int)TraceKind.AirdropMiss] = new TraceSchema("airdrop_miss", a: "block", b: "kind", i0: "need", i1: "pass", i2: "left",
                f: new[] { "dist", "late", "limit", "ralt", "vy", "speed", "offLine" });
            // action = site / go_around / ignite / touchdown / gear / stop / unload / run / jato / liftoff / away / abort / fly (test runs: 4 per second);
            // along = metres past the start of the strip, cross = off its centre line, h = wheels above the strip; gear = legs left.
            t[(int)TraceKind.Stol] = new TraceSchema("stol", a: "action", b: "phase", c: "reason", i0: "goarounds", i1: "gear", i2: "hill",
                f: new[] { "x", "z", "len", "mass", "speed", "vy", "along", "cross", "h", "pitch", "bank", "sec", "thr", "axis", "ralt", "parts", "heading" });
            // state = out / awake; sec = time without control (of awake: 0); stamina 0-1.
            t[(int)TraceKind.Gloc] = new TraceSchema("gloc", a: "state", b: "mode", f: new[] { "g", "blood", "stamina", "sec", "ralt", "speed", "skill" });
            // cause = engines (none left) / control (damaged and out of control); sink = m/s down.
            t[(int)TraceKind.Eject] = new TraceSchema("eject", a: "cause", b: "mode", f: new[] { "ralt", "sink", "aoa", "detached", "speed" });
            // state = planned / refused / busy / gave_up / lined_up / airborne / done / failed; need, len = metres of straight needed and there;
            // saving = seconds of taxiing against the usual runway; run, sec = from 12 m/s to 3 m of height (of airborne).
            t[(int)TraceKind.QuickTakeoff] = new TraceSchema("quick_takeoff", a: "state", b: "reason", c: "kind",
                f: new[] { "need", "len", "taxi", "saving", "speed", "run", "sec", "wait" });
            // state = refused / planned / turn / clear / stopped / gave_up; sec = since the touchdown; angle to the runway, right positive; turnAt,
            // clearAt = metres of the way; bank = highest so far; gear = legs left (of stopped).
            t[(int)TraceKind.QuickLanding] = new TraceSchema("quick_landing", a: "state", b: "reason", i0: "gear",
                f: new[] { "speed", "sec", "angle", "turnAt", "clearAt", "bank", "detached" });
            // The first target of a long-range volley: cover = air defence over it or on the way, need = missiles it should get, onWay = already flying
            // at it, given = its share of this volley; targets, fired = of the whole volley; ammo = aboard before it.
            t[(int)TraceKind.VolleyShare] = new TraceSchema("volley_share", a: "weapon", b: "tgtType", i0: "tgt", i1: "ammo", i2: "targets",
                f: new[] { "cover", "need", "onWay", "given", "fired" });
            // use = sight: action climb / move (to x, z) / none (the plain pop-up) / seen (the game has the target in sight), agl = height wanted,
            // extra = of it added because the game saw nothing, ata = nose to target, deg; use = missile: action open / cover (towards x, z) / masked.
            t[(int)TraceKind.HeloTerrain] = new TraceSchema("helo_terrain", a: "use", b: "action", i0: "target",
                f: new[] { "agl", "ralt", "dist", "x", "z", "extra", "tti", "ata" });
            // task = close, or why not (off, task, radar_sam, risk, far; for the nearest airbase that launches one); helo = flown, or no_base, stock, buy, cap, slot, no_fit;
            // dist = target to that airbase, m (-1 = none); free = AI slots left before the launch; half = 1 when it started from half a slot;
            // first = 1 when it went before the other demands; risk = air-defence risk for a low helicopter from that airbase (-1 = not known); kind = StrikeKind of the target.
            // type "waiting": a close target nobody was launched for yet, once a minute; helo = queue when only its turn is missing.
            t[(int)TraceKind.HeloCas] = new TraceSchema("helo_cas", a: "task", b: "type", c: "helo", i0: "req",
                f: new[] { "dist", "free", "lossP", "half", "first", "risk", "kind" });
            // end = taxi / quick (onto the grass) / stranded (unloads where it stands) / stopped / aborted / left; air = seconds off the ground after the
            // touchdown, top = highest radar altitude then, sink = hardest contact after a bounce, m/s over the ground (0 = none); legs before and now.
            t[(int)TraceKind.Rollout] = new TraceSchema("rollout", a: "end", i0: "legs", i1: "legsLeft",
                f: new[] { "air", "top", "sink", "speed", "detached" });
            // action = begin / drop (one release) / blocked (cannot release: low, water) / clear (the missile is gone) / crew (it stays for the load) /
            // eject (after that, with the rest) / end (all out: delivered or far); cause = damage / missile; left, chutes = units aboard, and those of
            // them with a parachute; dist = landing point to the target; tti = time to impact, none without a missile.
            t[(int)TraceKind.CargoEmergency] = new TraceSchema("cargo_emergency", a: "action", b: "cause", c: "detail", i0: "need", i1: "left", i2: "chutes",
                f: new[] { "ralt", "vy", "speed", "dist", "tti", "detached" });
            // action = allow / refuse (of an evaluation, when the answer changes) / plan / pair (reason pincer or decoy) / press (the final attack
            // begins) / release (first weapon) / kill (the target died within 90 s of it) / abort / end; reach = chance to get to the release point; value = price of the target as it counts; cost = average loss ($M) of the
            // aircraft that flies (price hull); ratio = average gain over cost; maxHull = dearest aircraft it is worth; worstAt = m flown to the
            // most dangerous place before the release.
            t[(int)TraceKind.Raid] = new TraceSchema("raid", a: "action", b: "kind", c: "reason", i0: "req", i1: "tgt",
                f: new[] { "reach", "pk", "value", "cost", "ratio", "dist", "loss", "hull", "maxHull", "worstAt" });
            return t;
        }
    }
}
