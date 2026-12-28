# Nucleus

AI overhaul for **Nuclear Option** (game version 0.35): smarter pilots, coordinated air operations and a faction
director that runs the war. A [BepInEx](https://github.com/BepInEx/BepInEx) 5 mod.

## What it does

**Pilots.** Every AI plane gets a new pilot brain with a skill from 0 to 4.

- Dogfights with energy management, guns, and fights beyond visual range.
- Missile defence: notching, last-ditch breaks, flares and chaff.
- Own eyes and memory: a pilot can lose sight of you.
- Leaves the fight when out of fuel or weapons, damaged, or losing. Flies in two-ship elements.

**Faction director.** Each side plans its air war instead of launching random aircraft.

- Strike, CAP, intercept, SEAD, jamming and AWACS sorties, grouped into packages with loadouts for the task.
- A risk map of enemy air defence, with routes around it and low flying behind terrain.
- An economy: aircraft and weapons cost money, and the director weighs what a sortie is worth.

## Install

1. Install BepInEx 5 (x64) for Nuclear Option and start the game once.
2. Download `Nucleus-<version>.zip` from Releases and unpack it into the game folder.
   The result is `BepInEx/plugins/Nucleus/Nucleus.dll`.
3. Start the game.

To remove the mod, delete `BepInEx/plugins/Nucleus`.

## Multiplayer

- The AI runs on the host or the dedicated server, so only the server needs the mod. Players without it can join.
- A player who has the mod can also open the debug overlay and the map layers of the server, which show the plans of
  both sides. For a competitive server set `Net / ClientDebug` to `Spectators` or `Off`.
- On a server without the mod the AI stays vanilla.

## Settings

File: `BepInEx/config/com.projectnucleus.ai.cfg`. Every key has a description, and most apply without a restart.

| Section | Key | Default | Effect |
|---|---|---|---|
| General | Enabled | true | Master switch, needs a restart. |
| Tactics.Skill | Base | 3.5 | Skill of an average bot, 0 to 4. See the note on difficulty below. |
| Tactics.Skill | Override | -1 | One skill for every bot, 0 to 4, applies at once. -1: off. |
| Director.Sortie | Mode | Exclusive | `Exclusive`: only the director launches AI aircraft. `Directed`: the game may add its own. `Vanilla`: the game decides. |
| Assist | SpoofDelete | true | A bot's deliberate advantage: a missile it has clearly defeated is removed. |
| Net | ClientDebug | All | Server: which players with the mod may see the debug data: `Off`, `Spectators`, `All`. |
| Net | RequireMod | false | Server: refuse players without the mod. |

> **Note on difficulty.** By default every AI pilot is an ace: skill 3.5 of 4, a little more or less for each pilot.
> The game's own normal skill is 1. If the bots are too strong, lower `Tactics.Skill / Base`: 2 is a strong pilot, 1 a
> normal one. Set it to -1 to use exactly the skill that the mission gives each aircraft.

### Hotkeys

Ctrl + Shift + a key:

| Key | Action |
|---|---|
| O | Debug overlay |
| N | Next bot |
| M | Risk heatmap on the map |
| B | Bookmark this moment in the log |
| D | Save the flight recorder of the selected bot |

## Other mods

Mods that also change the AI pilots will conflict. CNO-EVIL is detected, and Nucleus then uses numbers that fit its
radar and countermeasure rules.

Improved AI is detected too: it then rearms the ground vehicles, and Nucleus does not. For the aircraft you also need a
version of Improved AI that knows Nucleus. The two have not been tested together in a match yet.

## Reporting a bug

Feedback on these first versions is very welcome. The mod records each match on your PC, so a report can show what the
AI was thinking. Nothing is sent anywhere by itself.

1. Press Ctrl + Shift + B when it happens. This marks the moment in the log.
2. Open an issue with the version, the mission, what you saw and what you expected.
3. Attach the files of that match from `BepInEx/Nucleus logs/logs` (sort by date; zip them). In multiplayer the useful
   files are the ones of the host or server. They can contain player names.

To turn the recording off, set `Trace / Enabled` and `Recorder / Enabled` to `false`.

## Build

Needs the .NET SDK (8 or newer) and the game with BepInEx installed.

1. Copy `local.props.example` to `local.props` and set your game folder.
2. `dotnet build src/Nucleus/Nucleus.csproj -c Release`. The result is `obj/check/Nucleus.dll`.
3. `dotnet test tests/Nucleus.Tests` runs the unit tests; they do not need the game.

Comments in the code sometimes refer to internal design notes that are not part of this repository.

## Credits

- **croezus**: author.
- **paintedblacknails**: author.
- **[FreeFalcon](https://github.com/FreeFalcon/freefalcon-central)**: parts of the pilot AI are adapted from its code,
  see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

MIT, see [LICENSE](LICENSE). Not affiliated with the developers of Nuclear Option.
