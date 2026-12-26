# Changelog

All notable changes to Over Road. The plugin was called BuildOverRoads up to 1.6.0.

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
