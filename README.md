<h1 align="center">Over Road</h1>

<p align="center">
  <b>Build beside the road. Bridge over it. Keep the road clear.</b><br>
  A Carbon plugin for Rust that lets players connect bases on both sides of a road with a bridge.
</p>

<p align="center">
  <img alt="Version" src="https://img.shields.io/badge/version-1.7.0-2ea44f">
  <img alt="Game" src="https://img.shields.io/badge/game-Rust-cd412b">
  <img alt="Framework" src="https://img.shields.io/badge/framework-Carbon-1f6feb">
  <img alt="Licence" src="https://img.shields.io/badge/licence-GPL--3.0-blue">
</p>

---

## What is Over Road?

Roads are some of the best real estate in Rust, and the game will not let you near them. Try to put a
foundation down by the roadside and you get **"Placing too close to road"**, no matter how sensible the
spot is.

Over Road replaces that blanket ban with one simple idea: **the road belongs to everyone, the air above it
does not.** Players can build right up to the edge of a road on both sides, then join the two halves with a
bridge that crosses at least one full wall above the tarmac. Cars, horses and anything else that uses the
road still drive straight through underneath.

> **It is Over Road, not Over Load.** Your base goes over the road. The plugin makes sure it does not come
> down on it.

### How a bridge gets built

1. **Build beside the road.** Put your foundations down close to the edge. The plugin allows them to within
   half a metre of the road, where the game would keep you three metres back.
2. **Go up one wall.** Anything lower than a full wall is refused over the road, with a message saying why.
   That is what keeps the road itself clear.
3. **Lay the deck.** From the top of that wall, place floor tiles out across the road. Normally Rust's
   stability would drop them a few tiles out, because nothing is underneath. Over Road holds the bridge deck
   up, so it reaches the other side.
4. **Land on the far side.** Cross over and put a foundation down roughly where the deck ends. Pieces in
   Rust only connect when they sit on exactly the same grid, which is impossible to judge by eye across a
   road, so the plugin slides your foundation into line with your base and tells you it did.
5. **Build on.** Walls, a roof, more storeys: whatever you put on the bridge follows the game's normal
   stability from there, getting weaker the higher you go, just like on any other base.

The bridge is only as safe as the bases it joins. Cut it off from its foundations in a raid and it falls
like anything else.

```
        base                    bridge deck                    base
     +---------+=========================================+---------+
     |         |      at least one full wall (3 m)       |         |
     |         |           above the road                |         |
 ----+---------+--+                                   +--+---------+----
                  |               road                |
              0.5 m gap                           0.5 m gap
```

## Features

- **Build up to the road's edge.** Foundations and other low pieces can go to within 0.5 m of the road
  (the game's own gap is 3 m).
- **Bridge across.** Anything one full wall or more above the road is allowed over it, so a deck can span
  from one base to another.
- **Roads stay clear.** Nothing low can be placed on the road surface itself.
- **Bridges that stand.** A road is about four floor tiles wide, which is further than Rust's stability lets
  a floor reach. The lowest deck over the road is held up so the bridge does not collapse.
- **Far side lines up by itself.** A foundation placed across the road is moved onto the same building grid
  as the player's base, so the bridge actually meets it.
- **A usable build preview.** The preview shows as placeable near roads instead of staying red.
- **Train tracks too, if you want.** Off by default.
- **Everything is a setting.** Heights, gaps, stability, messages and permissions are all in the config,
  and every message is in a lang file.

## The rules

| Where the piece would go | Result |
| --- | --- |
| Beside the road, outside the gap (0.5 m by default) | Allowed |
| On the road, lower than the minimum height (3 m by default) | Refused, with a message |
| Over the road, at or above the minimum height | Allowed |
| A wall, doorway or similar snapped onto a piece that is already there | Allowed |
| Near a train track | Left to the game, unless tracks are switched on |

Everything else about building is untouched: building privilege, costs, monuments and the game's other
placement checks all work as normal.

## Requirements

- A Rust dedicated server running [Carbon](https://carbonmod.gg/).

The plugin is written against Carbon's plugin base (`CarbonPlugin`) and has not been tried on Oxide/uMod.

## Installation

1. Download [`OverRoad.cs`](OverRoad.cs).
2. Put it in your server's `carbon/plugins` folder. Carbon loads it straight away, no restart needed.
3. Edit `carbon/configs/OverRoad.json` if you want to change anything, then reload:

```
c.reload OverRoad
```

## Configuration

The config is created at `carbon/configs/OverRoad.json` the first time the plugin loads.

| Setting | Default | What it does |
| --- | --- | --- |
| Allow building on roads | `true` | The main switch for roads. |
| Allow building on train tracks | `false` | Apply the same rules to train tracks. |
| Minimum height above the ground in metres | `3.0` | How high a piece must be to go over the road. `0` lets players build straight onto the road. |
| Gap to keep between the road and pieces below that height, in metres | `0.5` | How close low pieces may come to the road. `3` is the game's normal gap. |
| Bridge decks over the road never collapse | `true` | Holds up the lowest floor over the road. Turn off to leave stability entirely to the game. |
| Furthest a bridge deck may be from a foundation of its building, in metres | `18.0` | Decks further than this from a real foundation are not held up, so a deck cannot run off along the road. |
| Storeys players may build on a bridge deck over the road | `0` | `0` is no limit: the game's stability decides. `1` allows walls and a roof on the deck and nothing higher. |
| Line up a foundation placed across the road | `true` | Moves a far side foundation onto the grid of the player's base. |
| Require the overroad.use permission | `false` | `false` means every player can use the plugin. |
| Show the build preview as placeable near roads | `true` | See [The build preview](#the-build-preview) below. |
| Messages to players | see below | Each message can be a game tip, a chat line, both or neither. |
| Log road builds to the server console | `false` | Prints every decision the plugin makes. Useful when testing. |

### Messages

Each message has its own pair of switches:

```json
"Messages to players (each can be a game tip on screen, a chat line, both or neither)": {
  "A build was refused because it would sit on the road": {
    "Game tip": true,
    "Chat": false
  },
  "A foundation was automatically lined up across the road": {
    "Game tip": true,
    "Chat": true
  },
  "Hint when a player crosses the road with a building plan": {
    "Game tip": true,
    "Chat": false
  }
}
```

The wording lives in `carbon/lang/en/OverRoad.json` and can be changed or translated there. The same chat
line is sent to a player at most once every 15 seconds.

## Permission

Only used when **Require the overroad.use permission** is `true`:

```
c.grant group default overroad.use
```

Players without it get the game's normal road rules.

## How it works

### Placement

When a player places a piece near a road, the plugin asks the game where the piece would land, decides
whether that spot is allowed under the rules above, and if so switches off the game's road test for that one
build only. The switch is put back on the next server tick.

### Stability

A floor is held up only when all of these are true:

- it is directly over the road surface, not just beside it;
- it is the lowest floor there, so roofs and upper storeys get no help;
- a real foundation of the same building is within the configured distance;
- that building still has a real foundation at all.

A held deck counts as ground, the same way a foundation does. What players build on top of it loses
stability storey by storey as it would on a normal base. A deck that stops meeting the conditions, for
example because a raid cut it off from its base, is handed back to the game's own rule and falls if it was
relying on the help.

### Lining up

Building pieces only join when they share one 3 m grid, the same rotation, and levels half a wall apart.
A foundation put down by eye across a road never does. When a player places a square foundation across the
road from one of their own (or their team's) pieces, the plugin moves it up to 2.5 m onto that grid before
it is built, and tells them. The game still checks the new spot in full.

### The build preview

The game client runs its own road test to colour the preview, and the server cannot change that test.
The only lever is creative mode's free placement. While a player holds a building plan or deployable near
a road, the plugin sets the creative mode flag on that player and tells that one client that free placement
is on. The server's own creative settings are never changed, so every placement is still checked when the
player clicks.

Two things follow from that:

- Near a road the preview shows as placeable even for a piece the server will refuse. The player is told why
  when they click.
- The flag is removed when the player puts the tool away, walks away from the road or disconnects, and when
  the plugin unloads. Servers that really run creative mode are left alone.

Turn this off with **Show the build preview as placeable near roads** if you would rather not use it.
Builds are still accepted, but the preview will often be red.

## Good to know

- With the minimum height at `0`, players can build on the road itself. That can block anything that drives
  along it.
- If train tracks are left to the game, a road that runs very close to a track follows the game's rules too.
- A row of foundations along the roadside can carry a long canopy over the road, since every tile is close
  to one of them.
- If the plugin is removed, existing decks stay until the game next rechecks them, and may then fall.

## Building from source

There is nothing to build for a server: `OverRoad.cs` is the plugin. The project file is only there to
compile check changes against a local Carbon server.

1. Copy `Local.props.example` to `Local.props` and set `CarbonRoot` to a Rust server folder with Carbon
   installed.
2. Run:

```
dotnet build
```

## Contributing

Issues and pull requests are welcome. Please keep one change per pull request and say how you tested it.

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## Licence

Over Road is released under the [GNU General Public License v3.0](LICENSE). You may use, change and share
it, and anything you publish that is built on it must be released under the same licence.

<p align="center"><sub>Made by Chaos-Gaming</sub></p>
