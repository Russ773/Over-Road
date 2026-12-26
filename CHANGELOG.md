# Changelog

All notable changes to Over Road. The plugin was called BuildOverRoads up to 1.6.0.

## 1.9.1 (2026-12-26)

- Fixed the last tile of a bridge being refused as "too wide" at the edge of a bend. The plugin misjudged
  which way the road ran there and counted the bridge's length as its width. The road's direction is now
  worked out from the whole stretch of road around the piece, not from one point.

## 1.9.0 (2026-12-26)

- Added a height limit for what is built over the road: 4 walls above the top of the foundation by default,
  with a floor or roof across the top. Bases beside the road are not limited. The setting is in the config.
- This replaces the storey setting, which counted from the bridge deck and was off by default. Its message
  `BridgeTooTall` is replaced by `BridgeTooHigh`.

## 1.8.4 (2026-12-26)

- The widest a bridge may be is now 3 floor tiles by default (was 6). It is a config setting, so a server
  can raise it.

## 1.8.3 (2026-12-26)

- A bridge now has to be joined to foundations on both sides of the road before it can be widened. Until
  then it is 1 floor tile wide. After that it earns 3 tiles for each foundation it has on both sides (the
  side with fewer decides), up to 6.
- Foundations are counted side by side along the road, so one behind another counts once.

## 1.8.2 (2026-12-26)

- Bridge width now depends on what carries it: 3 floor tiles for each foundation at the road's edge, counted
  on each bank separately, up to 6. Both numbers are in the config.

## 1.8.1 (2026-12-26)

- Added a bridge width limit. A deck could be run along the road for as far as foundations lined the
  roadside; now all of a building's floors over the road must fit in one strip across it. A floor that would
  break the limit is refused with a message.

## 1.8.0 (2026-12-26)

- Now a standard Oxide plugin (`RustPlugin` in `Oxide.Plugins`), so it loads on Oxide as well as Carbon.
  Developed and tested on Carbon; not yet run on an Oxide server.
- The plugin title is "Over Road". File names, the config and the permission are unchanged.
- The plugin only listens for destroyed building pieces while it is holding up at least one bridge deck, and
  only listens for built pieces when holding decks up is switched on.

## 1.7.1 (2026-12-26)

- The plugin's author is now listed as Russ.

## 1.7.0 (2026-12-26)

- Renamed to **Over Road**. The file is now `OverRoad.cs`, the config and lang files are `OverRoad.json`,
  and the permission is `overroad.use`.
- First public release on GitHub, under GPL-3.0.
- Removed two lang lines that were no longer shown (`BridgeTooLow`, `LinedUp`).

Upgrading from BuildOverRoads: remove `BuildOverRoads.cs`, add `OverRoad.cs`, and copy your settings from
`BuildOverRoads.json` to `OverRoad.json`. The permission setting has a new name in the config.

## 1.6.0

- Added a Messages section to the config. Each message can be shown as a game tip, a chat line, both or
  neither.
- Chat lines carry a prefix that can be changed in the lang file, and the same line is sent to a player at
  most once every 15 seconds.

## 1.5.2

- Fixed floors high up in a tower over the road being held up as if they were bridge deck. A staircase
  between two floors hid the lower one from the check.

## 1.5.1

- No storey limit over the road by default. The game's stability decides how high a build can go.

## 1.5.0

- Stability help narrowed to the bridge itself: the lowest floor directly over the road, within reach of a
  real foundation of its own building.
- Added a message when a foundation is lined up, and a hint when a player crosses the road with a building
  plan.
- Added an optional limit on storeys built on a deck over the road.

## 1.4.1

- Lining up only uses the nearest of the player's own pieces, and never moves a foundation more than 2.5 m.

## 1.4.0

- A foundation placed across the road is lined up with the player's building on the other side, so a bridge
  can join the two.

## 1.3.1

- Height over the road is measured from the road surface, not from the bank beside it. A floor on a full
  wall is no longer refused.
- Walls and other thin pieces snapped onto an existing piece are always accepted.
- A deck can be continued from a tile that is already over the road.

## 1.3.0

- Bridge decks over the road are held up, so a deck can span the full width of a road.

## 1.2.0

- Foundations can be placed close to the road's edge (0.5 m by default).
- The build preview is helped whenever a player holds a build tool near a road.
- A message says why a build was refused.

## 1.1.0

- Roads are kept clear: pieces are only allowed over the road from one full wall up.

## 1.0.0

- Players can build near and on roads, and the build preview shows it.
