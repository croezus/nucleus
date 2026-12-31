# NUCLEUS
An extensive AI overhaul mod for bots in Nuclear Option

## An Introduction
Hey all, I'm paintedblacknails, co-dev and main "advisor" to croezus. I'm a longtime player of Nuclear Option, with 1673.5 hours of gameplay at time of writing, and originally starting nearly 2 years ago around January-Febuary 2024 (you may remember under my previous name "drunk driving compilation #42", though you can probably guess why I don't use it anymore). I've also participated and won numerous NOCS tournaments with my team Battery Acid, have created multiple liveries with thousands of subscribers, created textures and did advisory for Primeva 2082, and now doing code reviewer work for NOMNOM. Needless to say I've been around the block (sorry now this reads like i have a huge ego)

Throughout my entire "career" in Nuclear Option, it's always bothered me how brainless the bots are. PvE servers were always underwhelming, bots fly with no goals, no cohesion other than to do whatever their loadout allows them to (which isn't made any better due from the fact they carry absolutely random loadouts unless predefined). For this reason almost all of my time has been spent in PvP, where players are able to fly smarter, more dynamically, more competitively. It's nearly impossible for for a player to lose in a match of PvE unless they don't understand the game or the mission is stacked against them.

Therefore, we've created this mod in mind to drastically overhaul the AI of nuclear option!
## Main Features
Individually, the AI now flies much more intelligently, with a number of new skills, and can path-find around threats instead of flying directly into them.

Now new is the **faction-wide AI Director**, which plans sorties, loadouts, missions, and much more in order to make sure that the overhauled bots fly planned and cohesively! 

A common flaw of the vanilla AI is that they're only able to fly within whatever's in the faction reserves, while players have their own balance to purchase whichever airframes they'd like. Now, the **AI Director also has it's own wallet!** It's now able to purchase it's own airframes through the money it's given, profit off of kills it's given, and fill roles it wouldn't have filled with the reserves it was given! Depending on the AI Director's wallet, it's also able to balance it's own purchases, going for higher tier when rich, and avoiding spending money and reserving when poor.

Also new is a **fully fledged AI Logistics system!** Integrated with the AI director, AI Logistics will launch flights to haul cargo wherever it's needed. AI Logistics is able to recognize what's missing at an airbase, not just destroyed buildings, but also air defense layers, and the units that make them up! AI Logistics can also upgrade existing defenses at an airbase; you'll find more than just airdroppable vehicles at reinforced bases. **AI Logistics also has it's own separate AI slots**, so players can continue to take up the more fun roles and gameplay while leaving the more boring stuff to bots.

Finally, the mod is **completely vanilla compatible!** Only the host needs to download the mod for it to be playable by vanilla clients, meaning independent hosts and dedicated servers alike can install the mod and not worry about compatibility!

## Some other features

 If I were to list the entire feature-list, it absolutely would not fit within this description!
 **Find the full manual [here](https://github.com/croezus/nucleus/blob/master/Guide/Nucleus-Pilot-Manual-Dark.pdf)!**
Therefore, here's a few standout ones along with some previous ones relisted (and somewhat expanded):

- Generally much more intelligent decision-making for individual AI
- The ability for aircraft to take stealth loadouts to do deep strikes
- Stratobombing
- Preflaring
- A risk map based on numerous factors like like air defence, aircraft, radar/detection, altitude, and terrain masking that allows AI to path-find around threats

an AI director that manages the entire faction (bots) for cohesiveness by:
- Creating individual missions, then creating sorties with dynamic loadouts to execute them
some missions include: the following:
- Proper AWACs high altitude loitering behavior (very proud of this!!)
- Requests for standoff jamming
- Strike missions on HVTs
- CAP flights and area defence
- Active interception of enemies
- Long range scimitar interception of enemy AWACS

- The ability to manage money, taking profits from kills and other actions just like players, and using them to buy it's own airframes 
- AI logistics, that not only repairs airbases but also recognizes what units are missing so it can both fill holes and upgrade existing defenses
- Separate logistics AI slots, so AI can do more boring stuff like capturing while players can have fun doing combat
- Piledriver Interception for AI Mercator lasers
- Extremely short takeoffs and landings with AI Mercator

## Our Design Philosophy, and other notes (unfinished for now)

Honestly, most design philosophy notes were in the introduction...

As you've probably read in the introduction, I have a lot of experience in Nuclear Option. Therefore, the contents of this mod are trained and intended to fly competitively as would a high level player would! The intended experience is to have ai at ~3.5-4.0 skill, but if you find the bots too difficult, you can lower the skill in the config settings!

This mod was based off of the great work of the AI in Falcon 4.0! The systems we have researched are over 28 years old (1998), and work incredibly! Highly recommend you try Falcon BMS if you're into flight-simming! No code is reused from Falcon 4.0

While at the time of writing, this mod is still work in progress and needs a ton of polish until we can create what we consider a finished product, I'm extremely proud of how far this mod has come, and we need your help to get feedback to polish even better!

I will not try to hide that this mod is vibe coded. However, we wish to create a quality mod with the utmost in attention to detail and effort (which is also why I wanted to specifically write this description!) This mod has been rigorously designed and tested to ensure the human touch stays! 

As read before, this is completely vanilla compatible! My final wish is to see the large dedicated servers utilizing this mod, where large scale teamplay is truly useful

## How to Install

1. Install [BepInEx](https://github.com/BepInEx/BepInEx) (x64) for Nuclear Option
2. Download `Nucleus-<version>.zip` from Releases and unpack it into the game folder.
   The result is `BepInEx/plugins/Nucleus/Nucleus.dll`.
3. Start the game!

To remove the mod, delete `BepInEx/plugins/Nucleus`.

## Some Settings

File: `BepInEx/config/com.projectnucleus.ai.cfg`. Most apply without a restart!
You may find https://github.com/BepInEx/BepInEx.ConfigurationManager useful!

| Section | Key | Default | Effect |
|---|---|---|---|
| General | Enabled | true | Master switch, needs a restart. |
| Tactics.Skill | Base | 3.5 | Skill of an average bot, 0 to 4. See the note on difficulty below. |
| Tactics.Skill | Override | -1 | One skill for every bot, 0 to 4, applies at once. -1: off. |
| Director.Sortie | Mode | Exclusive | `Exclusive`: only the director launches AI aircraft. `Directed`: the game may add its own. `Vanilla`: the game decides. |
| Assist | SpoofDelete | true | A bot's deliberate advantage: a missile it has clearly defeated is removed. |
| Net | ClientDebug | All | Server: which players with the mod may see the debug data: `Off`, `Spectators`, `All`. |
| Net | RequireMod | false | Server: refuse players without the mod. |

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

Mods that also change the AI pilots will conflict! 

CNO-EVIL is supported by Nucleus!

Improved AI is detected too: it then rearms the ground vehicles, and Nucleus does not. For the aircraft you also need a version of Improved AI that knows Nucleus. The two have not been tested together in a match yet.

## Reporting a bug & providing feedback

Feedback is HIGHLY IN NEED! Not just in bugs, but also general! Here's how you can help report!

1. Press Ctrl + Shift + B to create a bookmark. This creates a reference point in the logs for a specific unit at a specific time. Remember the bookmark number, or open the debug overlay (Ctrl + Shift + B) and go to system to view your previously made bookmarks.
2. Open an issue with the version, the mission, what you saw and what you expected for bugs, or in general what feedback you would like to provide! Remember to attach the bookmark number!
3. Zip the folder of that match from `BepInEx/Nucleus logs/logs` (its name is the date and the mission) and attach it. In multiplayer the useful folder is the one of the host or server. The files can contain player names.

To turn the recording off, set `Trace / Enabled` and `Recorder / Enabled` to `false`.

## Build

Needs the .NET SDK (8 or newer) and the game with BepInEx installed.

1. Copy `local.props.example` to `local.props` and set your game folder.
2. `dotnet build Nucleus.csproj -c Release`. The result is `obj/check/Nucleus.dll`.
3. `dotnet test Tests` runs the unit tests; they do not need the game.

Comments in the code sometimes refer to internal design notes that are not part of this repository.

## Credits

- **croezus**: author.
- **paintedblacknails**: author.
- **[FreeFalcon](https://github.com/FreeFalcon/freefalcon-central)**: parts of the pilot AI are adapted from its code,
  see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

MIT, see [LICENSE](LICENSE). Not affiliated with the developers of Nuclear Option.
