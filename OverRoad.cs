using System;
using System.Collections.Generic;
using Network;
using Newtonsoft.Json;
using UnityEngine;

namespace Oxide.Plugins
{
    // Over Road
    // https://github.com/Russ773/Over-Road
    // Licensed under the GNU General Public License v3.0. See the LICENSE file in the repository.
    //
    // Lets players build right up to the edge of a road and bridge over it, where Rust normally answers
    // "Placing too close to road".
    //
    // How Rust blocks it (Construction.TestPlacingCloseToRoad): within 9 m of the ground, a piece is refused when Road
    // or Rail topology lies under it or within a margin of up to 3 m. Each buildable has a canPlaceOnRoads switch that
    // skips the test. This plugin works out where the piece is going to land, decides for itself whether it may go
    // there, and if so turns that switch on for that one build and puts it back on the next tick. Everything else
    // stays vanilla.
    //
    // The rules, with a minimum height set (the default, one wall):
    //   - a piece at or above that height may go anywhere over the road: that is the bridge deck and what stands on it;
    //   - a lower piece may go beside the road, as close as the gap in the config, but never on the road itself.
    // With the minimum height at 0, anything may go on the road.
    //
    // The game client runs the same test for the build preview, and it cannot see the server's switch. The only thing
    // the server can do about the preview is creative mode's "free placement", so while a player holds a build tool
    // near a road the plugin marks them as creative and tells their client (only theirs) that free placement is on.
    // The server never treats free placement as on, so every placement rule is still checked when they click. The
    // preview cannot tell the road from its edge, so a piece aimed at the road shows as placeable and is then refused
    // with a message.
    //
    // A deck has nothing under it but road, and the game's stability rule would bring it down a few tiles out. So the
    // lowest floor directly over the road is marked as standing on the ground (the same switch foundations have), and
    // what is built on it loses stability storey by storey as it would on a foundation. That only lasts while the
    // deck's building has a real foundation within reach: a deck cut off from its bases in a raid loses the help and
    // falls. Floors beside the road, and floors higher up over it, are left to the game.
    //
    // Pieces only join when they share one 3 m grid, so a foundation put down by eye across the road never meets the
    // deck. A square foundation placed across the road from the player's own building is moved onto that building's
    // grid before it is built.
    [Info("Over Road", "Russ", "1.9.1")]
    [Description("Lets players build up to the edge of a road and bridge over it, and optionally over train tracks.")]
    public class OverRoad : RustPlugin
    {
        private const string PermUse = "overroad.use";

        // TerrainTopology bits. Rust's own road test uses 0x80800, which is these two together.
        private const int TopologyRoad = 0x800;
        private const int TopologyRail = 0x80000;
        private const int TopologyBlocked = TopologyRoad | TopologyRail;

        // Rust's margin around a road at ground level.
        private const float VanillaMargin = 3f;

        // Slack for a piece that snaps onto something already built, in metres.
        private const float SnapSlack = 0.25f;

        // A piece narrower than this (half its width, in metres) counts as thin: walls, doorways, frames, doors.
        private const float ThinPiece = 0.75f;

        // Slack on the minimum height, so a deck on a full wall still counts where the road is a touch higher than the
        // ground the foundation stands on. A deck carried on from one that is already there may sag this much more.
        private const float HeightSlack = 0.25f;
        private const float DeckSag = 1f;

        // Distance between the points tested under a piece, in metres. The road map's cells are larger than this.
        private const float GridSpacing = 0.75f;

        // The building grid: pieces are 3 m square, and levels differ by half a wall.
        private const float GridSize = 3f;
        private const float HalfWall = 1.5f;

        // How far to look for one of the player's own pieces to line a new foundation up with, and for a road.
        private const float LineUpRange = 25f;

        // The furthest a foundation is moved along the ground to line it up. The nearest spot on a 3 m grid is never
        // more than 2.2 m away, so this only rules out jumping to a neighbouring spot from far off.
        private const float MaxLineUpShift = 2.5f;
        private const int ConstructionLayerMask = 2097152;

        // How close to a road a player must stand, build tool in hand, before their preview is helped.
        private const float AssistRange = 20f;
        private const float AssistInterval = 0.25f;

        // A floor counts as part of a deck, for lining a foundation up with it, when it is this close to the road. To be
        // kept stable it has to be right over the road and at least MinDeckHeight off the ground.
        private const float DeckReach = 1.5f;
        private const float MinDeckHeight = 1f;

        // The column under a deck that is searched for another floor: it starts this far below the deck and is this
        // far across from its middle, which keeps the decks of the tiles next door out of it.
        private const float ColumnGap = 0.4f;
        private const float ColumnHalfWidth = 1f;

        // Working out which way a road runs: the road map is read on a grid this fine, over a circle this big round
        // the piece. The circle is several road widths across, so the road shows in it as a long strip. With fewer
        // road points than the last number there is too little to go on.
        private const float RoadSampleStep = 1.5f;
        private const float RoadSampleRadius = 18f;
        private const int MinRoadSamples = 12;

        // A foundation counts towards a bridge's width when the road is this close to its middle and it is within
        // this distance of the bridge. The first is generous on purpose: a foundation lined up across the road sits
        // on the other side's grid, so its middle can be 5 m from the road and still be the front row.
        private const float RoadsideRange = 6.5f;
        private const float SupportRange = 30f;

        // How wide, in floor tiles, a bridge may be until it is joined to foundations on both sides of the road.
        private const int UnjoinedWidth = 1;

        // How near a road a floor must be to be looked at when the plugin loads.
        private const float NearRoadRange = 4f;

        // How often to look for players who should see the hint about lining up, and the least time between two
        // showings of it to one player, both in seconds.
        private const float HintInterval = 2f;
        private const float HintCooldown = 60f;
        private const string BuildingPlan = "building.planner";

        // After a building piece is destroyed the game needs a moment to split what is left into separate buildings.
        private const float SweepDelay = 2f;
        private const float SweepInterval = 60f;

        private const string FreePlacementConVar = "creative.freeplacement";

        private class ConfigData
        {
            [JsonProperty("Allow building on roads")]
            public bool AllowRoads = true;

            [JsonProperty("Allow building on train tracks")]
            public bool AllowRails = false;

            [JsonProperty("Minimum height above the ground in metres (0 = build straight onto the road, 4 = bridges only, with 4 m of clearance)")]
            public float MinHeight = 3f;

            [JsonProperty("Gap to keep between the road and pieces below that height, in metres (0 = right up to the edge, 3 = the game's normal gap)")]
            public float RoadGap = 0.5f;

            [JsonProperty("Bridge decks over the road never collapse (floor pieces only, while their building still has a foundation)")]
            public bool StableDecks = true;

            [JsonProperty("Furthest a bridge deck may be from a foundation of its building and still be kept stable, in metres")]
            public float MaxSpan = 18f;

            [JsonProperty("Highest players may build over the road, in walls above the top of their foundation (0 = no limit)")]
            public int MaxBridgeHeight = 4;

            [JsonProperty("Bridge width earned by each pair of foundations, one on each side of the road, in floor tiles (0 = width does not depend on foundations)")]
            public int WidthPerFoundation = 3;

            [JsonProperty("Widest a bridge may be along the road, in floor tiles (0 = no limit)")]
            public int MaxBridgeWidth = 3;

            [JsonProperty("Line up a foundation placed across the road with the player's building on the other side")]
            public bool LineUp = true;

            [JsonProperty("Require the overroad.use permission (false = everyone can)")]
            public bool RequirePermission = false;

            [JsonProperty("Show the build preview as placeable near roads")]
            public bool ClientAssist = true;

            [JsonProperty("Messages to players (each can be a game tip on screen, a chat line, both or neither)")]
            public MessageSettings Messages = new MessageSettings();

            [JsonProperty("Log road builds to the server console (for testing)")]
            public bool Debug = false;
        }

        private class MessageSettings
        {
            [JsonProperty("A build was refused because it would sit on the road")]
            public MessageChannels Refused = new MessageChannels { GameTip = true, Chat = false };

            [JsonProperty("A foundation was automatically lined up across the road")]
            public MessageChannels AutoAligned = new MessageChannels { GameTip = true, Chat = true };

            [JsonProperty("Hint when a player crosses the road with a building plan")]
            public MessageChannels Hint = new MessageChannels { GameTip = true, Chat = false };
        }

        private class MessageChannels
        {
            [JsonProperty("Game tip")]
            public bool GameTip = true;

            [JsonProperty("Chat")]
            public bool Chat = false;

            [JsonIgnore]
            public bool Any => GameTip || Chat;
        }

        private ConfigData _config;
        private bool _configUnreadable;

        // What we changed for the build in progress, and what it was before.
        private readonly Dictionary<Construction, bool> _changedPrefabs = new Dictionary<Construction, bool>();
        private readonly Dictionary<Socket_Base, SocketMod[]> _changedSockets = new Dictionary<Socket_Base, SocketMod[]>();
        private readonly List<SocketMod> _modBuffer = new List<SocketMod>();
        private bool _restoreQueued;

        // An empty object the game is asked to position, to learn where a piece would land before it is built.
        private GameObject _probe;

        // Players whose creative flag was set by this plugin (never ones who were in creative mode already).
        private readonly HashSet<BasePlayer> _assisted = new HashSet<BasePlayer>();
        private readonly List<BasePlayer> _assistBuffer = new List<BasePlayer>();
        private ConsoleSystem.Command _freePlacement;

        #region Config

        protected override void LoadConfig()
        {
            base.LoadConfig();
            _configUnreadable = false;

            try
            {
                _config = Config.ReadObject<ConfigData>();
                if (_config == null) throw new Exception("the file is empty");
            }
            catch (Exception ex)
            {
                // A file with a typo in it is left alone, so the settings in it are not lost.
                _configUnreadable = true;
                _config = new ConfigData();
                PrintError($"Could not read the config ({ex.Message}). Using the default settings and leaving the file as it is.");
            }

            if (_config.MinHeight < 0f) _config.MinHeight = 0f;
            if (_config.MaxSpan < 0f) _config.MaxSpan = 0f;
            if (_config.MaxBridgeHeight < 0) _config.MaxBridgeHeight = 0;
            if (_config.MaxBridgeWidth < 0) _config.MaxBridgeWidth = 0;
            if (_config.WidthPerFoundation < 0) _config.WidthPerFoundation = 0;
            _config.RoadGap = Mathf.Clamp(_config.RoadGap, 0f, VanillaMargin);

            // A section written as null in the file would otherwise switch its messages off by accident.
            var defaults = new MessageSettings();
            if (_config.Messages == null) _config.Messages = defaults;
            if (_config.Messages.Refused == null) _config.Messages.Refused = defaults.Refused;
            if (_config.Messages.AutoAligned == null) _config.Messages.AutoAligned = defaults.AutoAligned;
            if (_config.Messages.Hint == null) _config.Messages.Hint = defaults.Hint;

            if (!_configUnreadable) SaveConfig();
        }

        protected override void LoadDefaultConfig() => _config = new ConfigData();

        protected override void SaveConfig()
        {
            if (_config != null && !_configUnreadable) Config.WriteObject(_config, true);
        }

        #endregion

        #region Messages

        private const string MsgOnTheRoad = "OnTheRoad";
        private const string MsgAutoAligned = "AutoAligned";
        private const string MsgLineUpHint = "LineUpHint";
        private const string MsgBridgeTooHigh = "BridgeTooHigh";
        private const string MsgBridgeTooWide = "BridgeTooWide";
        private const string MsgBridgeNotJoined = "BridgeNotJoined";
        private const string MsgBridgeNeedsPair = "BridgeNeedsPair";
        private const string MsgChatPrefix = "ChatPrefix";

        // The least time, in seconds, before the same chat line goes to the same player again. A refused build can be
        // clicked many times a second; the game tip just refreshes, but chat would fill up.
        private const float ChatRepeat = 15f;
        private readonly Dictionary<string, float> _chatSentAt = new Dictionary<string, float>();

        // Every message to a player goes through here, so the switches in the config apply to all of them.
        private void Tell(BasePlayer player, MessageChannels channels, GameTip.Styles style, string key, params object[] args)
        {
            if (player == null || channels == null || !channels.Any) return;

            string text = lang.GetMessage(key, this, player.UserIDString);
            if (string.IsNullOrEmpty(text)) return;

            if (args != null && args.Length > 0)
            {
                // A lang file edited by hand may have lost or gained a {0}. Show the text as it is in that case.
                try { text = string.Format(text, args); }
                catch (FormatException) { }
            }

            if (channels.GameTip) player.ShowToast(style, text, false);

            if (!channels.Chat) return;

            string sentKey = player.UserIDString + ":" + key;
            float now = Time.realtimeSinceStartup;
            float last;
            if (_chatSentAt.TryGetValue(sentKey, out last) && now - last < ChatRepeat) return;

            if (_chatSentAt.Count > 2000) _chatSentAt.Clear();
            _chatSentAt[sentKey] = now;
            player.ChatMessage(lang.GetMessage(MsgChatPrefix, this, player.UserIDString) + text);
        }

        protected override void LoadDefaultMessages()
        {
            lang.RegisterMessages(new Dictionary<string, string>
            {
                [MsgOnTheRoad] = "That would sit on the road. Build beside the road, then bridge across it at least {0} m above the ground (one full wall up).",
                [MsgAutoAligned] = "Your foundation was automatically aligned with your building on the other side of the road, so the bridge will join up.",
                [MsgLineUpHint] = "Foundation on other side detected. Place yours close to where it should be and it will be lined up automatically.",
                [MsgBridgeTooHigh] = "That is too high. Over the road you can build {0} wall(s) high, counted from the top of your foundation.",
                [MsgBridgeTooWide] = "A bridge can be at most {0} floor tile(s) wide. Build across the road, not along it.",
                [MsgBridgeNotJoined] = "A bridge can only be {0} floor tile(s) wide until it joins foundations at the road's edge on both sides of the road.",
                [MsgBridgeNeedsPair] = "This bridge can be {0} floor tile(s) wide. Add a foundation at the road's edge on both sides to make it {1} wider.",
                [MsgChatPrefix] = "[Over Road] ",
            }, this);
        }

        #endregion

        #region Lifecycle

        private void Init()
        {
            permission.RegisterPermission(PermUse, this);

            // These two hooks fire for every piece built or destroyed on the server, so they are only listened to
            // while there is work for them: OnEntityBuilt when decks are held up at all, OnEntityKill while at least
            // one deck is being held up.
            Unsubscribe(nameof(OnEntityKill));
            if (_config == null || !_config.StableDecks) Unsubscribe(nameof(OnEntityBuilt));
        }

        private void OnServerInitialized()
        {
            if (_config.ClientAssist)
            {
                _freePlacement = ConsoleSystem.Index.Server.Find(FreePlacementConVar);
                if (_freePlacement == null)
                    PrintWarning($"This Rust build has no {FreePlacementConVar} setting, so the build preview near roads cannot be helped. The server will still accept the builds.");
                else
                    timer.Every(AssistInterval, AssistTick);
            }

            if (_config.StableDecks)
            {
                FindStableDecks();
                timer.Every(SweepInterval, SweepStableDecks);
            }

            if (_config.LineUp && _config.Messages.Hint.Any) timer.Every(HintInterval, HintTick);

            Puts($"Roads: {(_config.AllowRoads ? "allowed" : "vanilla")}, train tracks: {(_config.AllowRails ? "allowed" : "vanilla")}, "
                + (_config.MinHeight > 0f
                    ? $"over them from {_config.MinHeight:0.##} m above the ground, beside them to within {_config.RoadGap:0.##} m"
                    : "at any height")
                + (_config.RequirePermission ? $", for players with {PermUse}." : ", for everyone.")
                + (_config.StableDecks ? $" Bridge decks kept stable: {_stableDecks.Count}." : ""));
        }

        private void Unload()
        {
            RestoreChanges();

            // Hand the decks back to the game's own rule, without asking it to check them this instant: a reload of
            // the plugin marks them again a moment later, and nothing should fall in between.
            foreach (var deck in _stableDecks)
            {
                if (deck != null && !deck.IsDestroyed) SetStable(deck, false, false);
            }
            _stableDecks.Clear();

            if (_probe != null) UnityEngine.Object.Destroy(_probe);
            _probe = null;

            _assistBuffer.Clear();
            _assistBuffer.AddRange(_assisted);
            foreach (var player in _assistBuffer) StopAssist(player);
            _assistBuffer.Clear();
        }

        private void OnPlayerDisconnected(BasePlayer player, string reason)
        {
            if (player != null)
            {
                _hintShowing.Remove(player.userID);
                _hintShownAt.Remove(player.userID);
            }

            if (player != null && _assisted.Contains(player)) StopAssist(player);
        }

        #endregion

        #region Server side: deciding one build

        // This hook is called from Planner.DoBuild, just before the game checks the placement. Null means "carry on as
        // normal". The only build this plugin refuses itself is a low piece that would sit on the road, and only so
        // the player gets a message that says what to do instead of the game's "too close to road".
        private object CanBuild(Planner planner, Construction prefab, Construction.Target target)
        {
            if (prefab == null || planner == null) return null;

            var player = planner.GetOwnerPlayer();
            if (player == null) return null;

            var topology = TerrainMeta.TopologyMap;
            var heights = TerrainMeta.HeightMap;
            if (topology == null || heights == null) return null;

            // Quick way out for the usual case, a build nowhere near a road. The game tests the middle and corners of
            // the piece; all we know so far is where it attaches, so look a little wider than the piece is big.
            var attach = target.entity != null && target.socket != null ? target.GetWorldPosition() : target.position;
            float reach = VanillaMargin + prefab.bounds.extents.magnitude + prefab.bounds.center.magnitude + 1f;
            int nearby = topology.GetTopology(attach, reach) & TopologyBlocked;
            int allowed = AllowedTopology();

            // A square foundation put down on open ground with a road not far off may be the far end of a bridge.
            bool mayLineUp = _config.LineUp && target.socket == null && target.onTerrain && IsSquareFoundation(prefab)
                && (topology.GetTopology(attach, LineUpRange) & allowed) != 0;

            if (nearby == 0 && !mayLineUp) return null;

            if ((nearby & ~allowed) != 0)
            {
                Log(player, prefab, (nearby & TopologyRail & ~allowed) != 0
                    ? "left to the game (train tracks are switched off in the config)"
                    : "left to the game (roads are switched off in the config)");
                return null;
            }

            if (!IsAllowed(player))
            {
                if (nearby != 0) Log(player, prefab, $"left to the game (no {PermUse} permission)");
                return null;
            }

            // From here the road test is off for this build, first so the game can tell us where the piece would land.
            LiftRoadTest(prefab);

            bool capsHeight = _config.MaxBridgeHeight > 0 && target.entity != null && prefab.deployable == null;

            if (_config.MinHeight <= 0f && !mayLineUp && !capsHeight)
            {
                Log(player, prefab, "road test lifted");
                return null;
            }

            Vector3 position;
            Quaternion rotation;
            if (!TryFindPlacement(prefab, target, out position, out rotation))
            {
                // The game would refuse it for a reason that has nothing to do with roads. Let it say so itself.
                RestoreChanges();
                if (nearby != 0) Log(player, prefab, "left to the game (it cannot be placed there anyway)");
                return null;
            }

            // What stands over the road may only go so high. A base beside the road is as tall as it likes.
            if (capsHeight && (topology.GetTopology(position, 0f) & allowed) != 0)
            {
                float walls, foundationTop;
                if (IsTooHighOverRoad(prefab, target.entity, position, topology, allowed, out walls, out foundationTop))
                {
                    RestoreChanges();
                    Log(player, prefab, $"refused, it would stand {walls:0.#} wall(s) above the foundation (limit {_config.MaxBridgeHeight}; the foundation's top is at a height of {foundationTop:0.##})");
                    Tell(player, _config.Messages.Refused, GameTip.Styles.Error, MsgBridgeTooHigh, _config.MaxBridgeHeight);
                    return false;
                }
            }

            // A bridge goes across the road. A floor that would run the deck along it instead is refused.
            if (_config.MinHeight > 0f && (_config.MaxBridgeWidth > 0 || _config.WidthPerFoundation > 0) && nearby != 0 && target.entity != null && IsFloorPrefab(prefab))
            {
                var floorBox = new OBB(position, Vector3.one, rotation, prefab.bounds);
                float width, roadHeading;
                int allowedTiles, oneBank, otherBank;
                if (IsBridgeTooWide(target.entity, floorBox, prefab.bounds.extents, rotation, topology, heights, allowed, out width, out roadHeading, out allowedTiles, out oneBank, out otherBank))
                {
                    RestoreChanges();
                    Log(player, prefab, $"refused, it would make the bridge {width / GridSize:0.#} tiles wide along the road (limit {allowedTiles}: {oneBank} foundation(s) by the road on one side and {otherBank} on the other; the road runs at about {roadHeading:0} degrees here)");

                    // Say what would earn a wider one, when there is still room under the overall limit.
                    bool canWiden = _config.WidthPerFoundation > 0 && (_config.MaxBridgeWidth <= 0 || allowedTiles < _config.MaxBridgeWidth);
                    if (!canWiden) Tell(player, _config.Messages.Refused, GameTip.Styles.Error, MsgBridgeTooWide, allowedTiles);
                    else if (Mathf.Min(oneBank, otherBank) == 0) Tell(player, _config.Messages.Refused, GameTip.Styles.Error, MsgBridgeNotJoined, allowedTiles);
                    else Tell(player, _config.Messages.Refused, GameTip.Styles.Error, MsgBridgeNeedsPair, allowedTiles, _config.WidthPerFoundation);
                    return false;
                }
            }

            if (mayLineUp && TryLineUp(planner, player, prefab, target, position, rotation, topology, heights, allowed))
                return false;

            if (nearby == 0)
            {
                // No road close enough for the game to object, and nothing to line up with: an ordinary build.
                RestoreChanges();
                return null;
            }

            if (_config.MinHeight <= 0f)
            {
                Log(player, prefab, "road test lifted");
                return null;
            }

            var box = new OBB(position, Vector3.one, rotation, prefab.bounds);
            var extents = prefab.bounds.extents;
            bool snapped = target.entity != null && target.socket != null;

            // A thin piece snapping onto something already built (a wall on the edge of a foundation, a door in its
            // frame) covers no ground of its own, so it goes wherever the piece it stands on was allowed.
            if (snapped && Mathf.Min(extents.x, extents.z) < ThinPiece)
            {
                Log(player, prefab, "road test lifted, it stands on a piece that is already there");
                return null;
            }

            // Anything else snapping on gets a little slack at the edges, for the same reason.
            float slack = snapped ? SnapSlack : 0f;

            float roadGround;
            if (!FindRoadUnder(box, extents, topology, heights, allowed, Mathf.Max(0f, _config.RoadGap - slack), slack, out roadGround))
            {
                Log(player, prefab, "road test lifted, beside the road");
                return null;
            }

            // Clearance is measured over the road only, not over a bank beside it that the piece also happens to cover.
            float clearance = position.y - roadGround;
            if (clearance >= _config.MinHeight - HeightSlack)
            {
                Log(player, prefab, $"road test lifted, {clearance:0.##} m above the road");
                return null;
            }

            if (snapped && ContinuesDeck(target.entity, position, topology, heights, allowed))
            {
                Log(player, prefab, $"road test lifted, it carries on a deck that is already there ({clearance:0.##} m above the road)");
                return null;
            }

            RestoreChanges();
            Log(player, prefab, $"refused, over the road and only {clearance:0.##} m above it (the config asks for {_config.MinHeight:0.##} m, less {HeightSlack:0.##} m of slack)");
            Tell(player, _config.Messages.Refused, GameTip.Styles.Error, MsgOnTheRoad, _config.MinHeight.ToString("0.##"));
            return false;
        }

        // True when the new piece snaps onto a floor that is itself a deck over the road, at the same level or higher.
        // A deck that was allowed to start can then be carried across, even where the crown of the road takes a little
        // off the clearance.
        private bool ContinuesDeck(BaseEntity support, Vector3 position, TerrainTopologyMap topology, TerrainHeightMap heights, int mask)
        {
            var floor = support as BuildingBlock;
            if (floor == null || !IsFloor(floor)) return false;
            if (position.y < floor.transform.position.y - 0.1f) return false;

            float roadGround;
            if (!FindRoadUnder(floor.WorldSpaceBounds(), floor.bounds.extents, topology, heights, mask, _config.RoadGap, 0f, out roadGround)) return false;

            return floor.transform.position.y - roadGround >= _config.MinHeight - DeckSag;
        }

        private static bool IsFloor(BuildingBlock block)
        {
            return block.ShortPrefabName.StartsWith("floor", StringComparison.Ordinal);
        }

        #endregion

        #region Lining up a foundation across the road

        // Building pieces only join when they sit on one grid: 3 m apart, turned the same way, and level with each
        // other in steps of half a wall. A foundation put down by eye on the far side of a road never does, so the
        // bridge would not meet it. When a player puts a square foundation down across the road from a square piece of
        // their own, it is moved onto that piece's grid before it is built.

        private readonly int[] NodeOffsetsX = { 0, 1, -1, 0, 0 };
        private readonly int[] NodeOffsetsZ = { 0, 0, 0, 1, -1 };
        private readonly float[] LevelOffsets = { 0f, -HalfWall, HalfWall };

        private static bool IsSquareFoundation(Construction prefab)
        {
            return prefab.fullName != null && prefab.fullName.EndsWith("/foundation.prefab", StringComparison.Ordinal);
        }

        private bool TryLineUp(Planner planner, BasePlayer player, Construction prefab, Construction.Target target, Vector3 position, Quaternion rotation,
            TerrainTopologyMap topology, TerrainHeightMap heights, int allowed)
        {
            // The game makes this check just after the CanBuild hook. Leave it to say no in its own words.
            if (!prefab.canBypassBuildingPermission && !player.CanBuild()) return false;

            BuildingBlock reference = FindReference(player, position, topology, heights, allowed);
            if (reference == null) return false;

            Vector3 origin = reference.transform.position;
            float gridYaw = reference.transform.eulerAngles.y;
            Quaternion grid = Quaternion.Euler(0f, gridYaw, 0f);

            // Where the foundation is on the reference piece's grid, and the nearest quarter turn to how it is facing.
            Vector3 local = Quaternion.Inverse(grid) * (position - origin);
            int nodeX = Mathf.RoundToInt(local.x / GridSize);
            int nodeZ = Mathf.RoundToInt(local.z / GridSize);
            float yaw = gridYaw + 90f * Mathf.RoundToInt(Mathf.DeltaAngle(gridYaw, rotation.eulerAngles.y) / 90f);
            Quaternion wantRotation = Quaternion.Euler(0f, yaw, 0f);
            float level = origin.y + HalfWall * Mathf.RoundToInt((position.y - origin.y) / HalfWall);

            // The nearest spot on the grid first, then its neighbours and half a wall up or down, for when the nearest
            // is on the road or does not fit the ground.
            for (int n = 0; n < NodeOffsetsX.Length; n++)
            {
                Vector3 want = origin + grid * new Vector3((nodeX + NodeOffsetsX[n]) * GridSize, 0f, (nodeZ + NodeOffsetsZ[n]) * GridSize);

                // Never carry the piece far from where the player aimed it.
                if (new Vector2(want.x - position.x, want.z - position.z).magnitude > MaxLineUpShift) continue;

                for (int l = 0; l < LevelOffsets.Length; l++)
                {
                    want.y = level + LevelOffsets[l];
                    if (!MayStandAt(prefab, want, wantRotation, topology, heights, allowed)) continue;

                    Construction.Target moved;
                    if (!TryAimAt(prefab, target, position, rotation, want, wantRotation, out moved)) continue;

                    BaseEntity built = planner.DoBuild(moved, prefab);
                    if (built == null)
                    {
                        // The game agreed a moment ago and has now said no (and told the player why). Fall back to
                        // where they aimed.
                        Log(player, prefab, "could not be lined up after all, trying where it was aimed");
                        return false;
                    }

                    // The two things Planner.DoBuild does after a build, which cancelling the player's own skips.
                    var decay = built as DecayEntity;
                    if (decay != null) decay.timePlaced = planner.GetNetworkTime();
                    var block = built as BuildingBlock;
                    if (block != null) block.UpgradeToStartingGrade(player);

                    Vector3 moveBy = want - position;
                    Log(player, prefab, $"lined up with the {reference.ShortPrefabName} at {origin}: moved {new Vector2(moveBy.x, moveBy.z).magnitude:0.##} m along the ground and {moveBy.y:0.##} m up");
                    Tell(player, _config.Messages.AutoAligned, GameTip.Styles.Blue_Long, MsgAutoAligned);
                    return true;
                }
            }

            Log(player, prefab, $"found the {reference.ShortPrefabName} at {origin} to line up with, but no spot on its grid would take a foundation here");
            return false;
        }

        // The square foundation or floor nearest the new foundation, of those that belong to the player or their team,
        // when it is the other side of the road or is part of a deck over it. Null otherwise.
        private BuildingBlock FindReference(BasePlayer player, Vector3 position, TerrainTopologyMap topology, TerrainHeightMap heights, int allowed)
        {
            List<BuildingBlock> blocks = Facepunch.Pool.Get<List<BuildingBlock>>();
            Vis.Entities(position, LineUpRange, blocks, ConstructionLayerMask, QueryTriggerInteraction.Ignore);

            // Only the nearest of the player's square pieces counts. If that is a foundation on this side of the road,
            // they are building beside something that is already here and can snap to it in the usual way.
            BuildingBlock nearest = null;
            float nearestDistance = float.MaxValue;

            foreach (var block in blocks)
            {
                if (block == null || block.IsDestroyed) continue;

                string name = block.ShortPrefabName;
                if (name != "foundation" && name != "floor") continue;
                if (!IsOwnOrTeam(player, block.OwnerID)) continue;

                float distance = (block.transform.position - position).sqrMagnitude;
                if (distance >= nearestDistance) continue;

                nearest = block;
                nearestDistance = distance;
            }

            Facepunch.Pool.FreeUnmanaged(ref blocks);
            if (nearest == null) return null;

            if (CrossesRoad(nearest.transform.position, position, topology, allowed)) return nearest;

            // Not across the road: then it has to be the deck itself, reaching over to this side.
            if (nearest.ShortPrefabName != "floor") return null;

            float ignored;
            if (FindRoadUnder(nearest.WorldSpaceBounds(), nearest.bounds.extents, topology, heights, allowed, DeckReach, 0f, out ignored)) return nearest;

            foreach (var deck in _stableDecks)
            {
                if (deck != null && !deck.IsDestroyed && deck.buildingID == nearest.buildingID) return nearest;
            }

            return null;
        }

        // Players who are, right now, standing where the hint applies, and when each last saw it. The hint is shown on
        // arriving there, not over and over while they stay.
        private readonly HashSet<ulong> _hintShowing = new HashSet<ulong>();
        private readonly Dictionary<ulong, float> _hintShownAt = new Dictionary<ulong, float>();

        private void HintTick()
        {
            var topology = TerrainMeta.TopologyMap;
            if (topology == null) return;

            int allowed = AllowedTopology();
            if (allowed == 0) return;

            var players = BasePlayer.activePlayerList;
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player == null) continue;

                ulong id = player.userID;
                if (!WantsHint(player, topology, allowed))
                {
                    _hintShowing.Remove(id);
                    continue;
                }

                if (!_hintShowing.Add(id)) continue;

                float now = Time.realtimeSinceStartup;
                float last;
                if (_hintShownAt.TryGetValue(id, out last) && now - last < HintCooldown) continue;

                _hintShownAt[id] = now;
                Tell(player, _config.Messages.Hint, GameTip.Styles.Blue_Long, MsgLineUpHint);
            }
        }

        // Building plan in hand, off the road, and the nearest foundation of the player's own is across the road: they
        // have come over to start the far end of a bridge. With a foundation of theirs already on this side there is
        // nothing to tell them, because the next one snaps to it.
        private bool WantsHint(BasePlayer player, TerrainTopologyMap topology, int allowed)
        {
            if (!player.IsConnected || player.IsDead() || player.IsSleeping()) return false;

            var item = player.GetActiveItem();
            if (item == null || item.info.shortname != BuildingPlan) return false;
            if (!IsAllowed(player)) return false;

            Vector3 position = player.transform.position;
            if ((topology.GetTopology(position, LineUpRange) & allowed) == 0) return false;
            if ((topology.GetTopology(position, 0f) & allowed) != 0) return false;

            List<BuildingBlock> blocks = Facepunch.Pool.Get<List<BuildingBlock>>();
            Vis.Entities(position, LineUpRange, blocks, ConstructionLayerMask, QueryTriggerInteraction.Ignore);

            BuildingBlock nearest = null;
            float nearestDistance = float.MaxValue;

            foreach (var block in blocks)
            {
                if (block == null || block.IsDestroyed || block.ShortPrefabName != "foundation") continue;
                if (!IsOwnOrTeam(player, block.OwnerID)) continue;

                Vector3 offset = block.transform.position - position;
                float distance = offset.x * offset.x + offset.z * offset.z;
                if (distance >= nearestDistance) continue;

                nearest = block;
                nearestDistance = distance;
            }

            Facepunch.Pool.FreeUnmanaged(ref blocks);
            return nearest != null && CrossesRoad(nearest.transform.position, position, topology, allowed);
        }

        private static bool IsOwnOrTeam(BasePlayer player, ulong owner)
        {
            if (owner == player.userID) return true;
            var team = player.Team;
            return team != null && team.members.Contains(owner);
        }

        // True when the straight line between two points passes over the road.
        private static bool CrossesRoad(Vector3 from, Vector3 to, TerrainTopologyMap topology, int mask)
        {
            Vector3 step = to - from;
            step.y = 0f;
            float length = step.magnitude;
            if (length < 0.5f) return false;

            step /= length;
            for (float along = 0f; along <= length; along += GridSpacing)
            {
                if ((topology.GetTopology(from + step * along, 0f) & mask) != 0) return true;
            }
            return false;
        }

        // The road rules for a foundation at this spot: clear of anything we were told to leave to the game, and not
        // on the road itself (a foundation is never high enough to count as a deck).
        private bool MayStandAt(Construction prefab, Vector3 position, Quaternion rotation, TerrainTopologyMap topology, TerrainHeightMap heights, int allowed)
        {
            var box = new OBB(position, Vector3.one, rotation, prefab.bounds);
            var extents = prefab.bounds.extents;
            float roadGround;

            int leftToGame = TopologyBlocked & ~allowed;
            if (leftToGame != 0 && FindRoadUnder(box, extents, topology, heights, leftToGame, VanillaMargin, 0f, out roadGround)) return false;

            if (_config.MinHeight <= 0f) return true;
            if (!FindRoadUnder(box, extents, topology, heights, allowed, _config.RoadGap, 0f, out roadGround)) return true;

            return position.y - roadGround >= _config.MinHeight - HeightSlack;
        }

        // Changes the player's aim so the game puts the piece at the wanted spot, facing the wanted way, and asks the
        // game to confirm it would. A foundation lands at the aimed point less a fixed offset, turned by the aim, so
        // shifting the point and adding to the turn is all it takes.
        private bool TryAimAt(Construction prefab, Construction.Target target, Vector3 position, Quaternion rotation, Vector3 want, Quaternion wantRotation, out Construction.Target moved)
        {
            moved = target;

            Quaternion turn = wantRotation * Quaternion.Inverse(rotation);
            moved.rotation = new Vector3(target.rotation.x, target.rotation.y + Mathf.DeltaAngle(rotation.eulerAngles.y, wantRotation.eulerAngles.y), target.rotation.z);
            moved.position = want + turn * (target.position - position);

            Vector3 landed;
            Quaternion landedRotation;
            if (!TryFindPlacement(prefab, moved, out landed, out landedRotation)) return false;

            return (landed - want).sqrMagnitude < 0.0001f && Quaternion.Angle(landedRotation, wantRotation) < 0.1f;
        }

        // Asks the game where this piece would end up (it may snap to a socket or settle on the ground) by running its
        // own placement on an empty object. False when the game would not place it at all.
        private bool TryFindPlacement(Construction prefab, Construction.Target target, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            if (!target.valid || target.player == null) return false;

            // The hook can fire before the game fills this in, so do it the way Planner.ShouldParent does.
            var parent = target.entity;
            target.shouldParent = parent != null && parent.SupportsChildDeployables()
                && (parent.ForceDeployableSetParent() || (prefab.deployable != null && prefab.deployable.setSocketParent));

            if (_probe == null)
            {
                _probe = new GameObject("OverRoad placement probe");
                _probe.SetActive(false);
            }

            try
            {
                _probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                if (!prefab.UpdatePlacement(_probe.transform, prefab, ref target)) return false;
            }
            catch (Exception ex)
            {
                if (_config.Debug) PrintWarning($"Could not work out where {prefab.fullName} would land: {ex.Message}");
                return false;
            }

            position = _probe.transform.position;
            rotation = _probe.transform.rotation;
            return true;
        }

        // Walks a grid of points over the footprint of the piece, close enough together that no cell of the road map
        // slips between them. True when any point is on the road (or track) or within the gap of it; roadGround is then
        // the highest ground among those points, which is what a deck has to clear. The grid is pulled in from the
        // faces by "inset".
        private static bool FindRoadUnder(OBB box, Vector3 extents, TerrainTopologyMap topology, TerrainHeightMap heights, int mask, float gap, float inset, out float roadGround)
        {
            roadGround = float.MinValue;
            bool found = false;

            float halfX = Mathf.Max(0f, extents.x - inset);
            float halfZ = Mathf.Max(0f, extents.z - inset);
            int stepsX = GridSteps(halfX);
            int stepsZ = GridSteps(halfZ);

            for (int x = -stepsX; x <= stepsX; x++)
            {
                float alongX = stepsX == 0 || extents.x <= 0f ? 0f : halfX / extents.x * x / stepsX;

                for (int z = -stepsZ; z <= stepsZ; z++)
                {
                    float alongZ = stepsZ == 0 || extents.z <= 0f ? 0f : halfZ / extents.z * z / stepsZ;

                    Vector3 point = box.GetPoint(alongX, 0f, alongZ);
                    if ((topology.GetTopology(point, gap) & mask) == 0) continue;

                    found = true;
                    roadGround = Mathf.Max(roadGround, heights.GetHeight(point));
                }
            }

            return found;
        }

        // True when this floor would make the bridge it joins wider, along the road, than it has earned. Every floor
        // of the building that is over the road has to fit in one strip across it, so a deck can cross the road but
        // cannot be run along it.
        //
        // How wide the strip may be depends on what carries it, and it has to be carried at both ends. Until the
        // building has a foundation by the road on both banks, which it only can once the deck has reached the far
        // side, the bridge is a single tile wide. After that it earns so many tiles for each foundation it has on
        // both banks (the bank with fewer decides), up to a limit.
        //
        // Foundations are counted by the places they fill side by side along the road, not by the piece: one behind
        // another carries no wider a bridge, so the two count once.
        //
        // The width is measured in the building's own grid, along whichever side of the new piece runs most nearly
        // the way the road does. A bridge that crosses at an angle is then as wide as its tiles, not as its slant.
        private bool IsBridgeTooWide(BaseEntity support, OBB box, Vector3 extents, Quaternion rotation, TerrainTopologyMap topology, TerrainHeightMap heights, int allowed,
            out float width, out float roadHeading, out int allowedTiles, out int oneBank, out int otherBank)
        {
            width = 0f;
            roadHeading = 0f;
            allowedTiles = 0;
            oneBank = 0;
            otherBank = 0;

            float ignored;
            if (!FindRoadUnder(box, extents, topology, heights, allowed, 0f, 0f, out ignored)) return false;

            // Which way the road runs here, and its middle, to tell one bank from the other.
            Vector3 road, roadMiddle;
            if (!TryFindRoad(box.position, topology, allowed, out road, out roadMiddle)) return false;

            var acrossRoad = new Vector3(road.z, 0f, -road.x);
            _oneBankColumns.Clear();
            _otherBankColumns.Clear();

            Vector3 right = rotation * Vector3.right;
            Vector3 forward = rotation * Vector3.forward;
            right.y = 0f;
            forward.y = 0f;
            right.Normalize();
            forward.Normalize();
            Vector3 along = Mathf.Abs(Vector3.Dot(right, road)) >= Mathf.Abs(Vector3.Dot(forward, road)) ? right : forward;

            float origin = Vector3.Dot(box.position, along);
            float min = origin;
            float max = origin;

            var decay = support as DecayEntity;
            var building = decay != null ? decay.GetBuilding() : null;
            if (building != null)
            {
                foreach (var block in building.buildingBlocks)
                {
                    if (block == null || block.IsDestroyed) continue;

                    if (IsRoadsideFoundation(block, roadMiddle, topology, allowed))
                    {
                        // Which place along the road it fills, counted in tiles from the new piece.
                        int column = Mathf.RoundToInt((Vector3.Dot(block.transform.position, along) - origin) / GridSize);
                        bool onOneBank = Vector3.Dot(block.transform.position - roadMiddle, acrossRoad) >= 0f;
                        (onOneBank ? _oneBankColumns : _otherBankColumns).Add(column);
                        continue;
                    }

                    if (!IsFloor(block)) continue;

                    // One cheap look first: most floors in a base are nowhere near the road.
                    if ((topology.GetTopology(block.transform.position, GridSize) & allowed) == 0) continue;

                    OBB other = block.WorldSpaceBounds();
                    if (!FindRoadUnder(other, block.bounds.extents, topology, heights, allowed, 0f, 0f, out ignored)) continue;

                    float at = Vector3.Dot(other.position, along);
                    if (at < min) min = at;
                    if (at > max) max = at;
                }
            }

            oneBank = _oneBankColumns.Count;
            otherBank = _otherBankColumns.Count;

            // The bank with fewer foundations decides. With none on one of them the bridge is not joined yet.
            int pairs = Mathf.Min(oneBank, otherBank);
            if (_config.WidthPerFoundation > 0) allowedTiles = pairs > 0 ? _config.WidthPerFoundation * pairs : UnjoinedWidth;
            else allowedTiles = _config.MaxBridgeWidth;
            if (_config.MaxBridgeWidth > 0) allowedTiles = Mathf.Min(allowedTiles, _config.MaxBridgeWidth);

            width = max - min + GridSize;
            roadHeading = Mathf.Repeat(Mathf.Atan2(road.x, road.z) * Mathf.Rad2Deg, 180f);
            return width > allowedTiles * GridSize + 0.5f;
        }

        // A real foundation (not a deck this plugin holds up) of the building, by the road and near enough to this
        // bridge to be what carries it.
        private bool IsRoadsideFoundation(BuildingBlock block, Vector3 roadMiddle, TerrainTopologyMap topology, int mask)
        {
            if (!IsRealFoundation(block)) return false;

            Vector3 offset = block.transform.position - roadMiddle;
            if (offset.x * offset.x + offset.z * offset.z > SupportRange * SupportRange) return false;

            return (topology.GetTopology(block.transform.position, RoadsideRange) & mask) != 0;
        }

        // Which way the road runs near a point, and where its middle is, worked out from the road map. Every point
        // of a grid laid over a circle round the place that is on the road is gathered up; the line those points
        // spread along the most is the road, and their middle is the middle of the road.
        //
        // The circle is several road widths across, so the road shows in it as a long strip whichever part of the
        // road the place is over. Following the road from a single point does not work: from the very edge of a
        // bend the longest straight run of road is a diagonal across it.
        private static bool TryFindRoad(Vector3 around, TerrainTopologyMap topology, int mask, out Vector3 direction, out Vector3 middle)
        {
            direction = Vector3.zero;
            middle = around;

            int steps = Mathf.CeilToInt(RoadSampleRadius / RoadSampleStep);
            int count = 0;
            float sumX = 0f, sumZ = 0f, sumXX = 0f, sumZZ = 0f, sumXZ = 0f;

            for (int i = -steps; i <= steps; i++)
            {
                float x = i * RoadSampleStep;

                for (int j = -steps; j <= steps; j++)
                {
                    float z = j * RoadSampleStep;
                    if (x * x + z * z > RoadSampleRadius * RoadSampleRadius) continue;
                    if ((topology.GetTopology(new Vector3(around.x + x, around.y, around.z + z), 0f) & mask) == 0) continue;

                    count++;
                    sumX += x;
                    sumZ += z;
                    sumXX += x * x;
                    sumZZ += z * z;
                    sumXZ += x * z;
                }
            }

            if (count < MinRoadSamples) return false;

            float meanX = sumX / count;
            float meanZ = sumZ / count;
            float spreadX = sumXX / count - meanX * meanX;
            float spreadZ = sumZZ / count - meanZ * meanZ;
            float lean = sumXZ / count - meanX * meanZ;

            // The long axis of the patch of road points.
            float angle = 0.5f * Mathf.Atan2(2f * lean, spreadX - spreadZ);
            direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            middle = new Vector3(around.x + meanX, around.y, around.z + meanZ);
            return true;
        }

        private static bool IsFloorPrefab(Construction prefab)
        {
            string path = prefab.fullName ?? string.Empty;
            return path.Substring(path.LastIndexOf('/') + 1).StartsWith("floor", StringComparison.Ordinal);
        }

        // How many grid steps each side of the middle, for half a piece this long.
        private static int GridSteps(float half)
        {
            return half < 0.05f ? 0 : Mathf.Clamp(Mathf.CeilToInt(half / GridSpacing), 1, 6);
        }

        private int AllowedTopology()
        {
            return (_config.AllowRoads ? TopologyRoad : 0) | (_config.AllowRails ? TopologyRail : 0);
        }

        private bool IsAllowed(BasePlayer player)
        {
            return !_config.RequirePermission || permission.UserHasPermission(player.UserIDString, PermUse);
        }

        private void Log(BasePlayer player, Construction prefab, string outcome)
        {
            if (_config.Debug) Puts($"{player.displayName} is placing {prefab.fullName} near a road or track: {outcome}.");
        }

        private void LiftRoadTest(Construction prefab)
        {
            if (!_changedPrefabs.ContainsKey(prefab)) _changedPrefabs[prefab] = prefab.canPlaceOnRoads;
            prefab.canPlaceOnRoads = true;

            // A few deployables carry their own "Cannot be placed on road" test on a socket. Drop it for this build.
            if (prefab.allSockets != null)
            {
                foreach (var socket in prefab.allSockets)
                {
                    if (socket == null || socket.socketMods == null || _changedSockets.ContainsKey(socket)) continue;

                    _modBuffer.Clear();
                    foreach (var mod in socket.socketMods)
                    {
                        var roadCheck = mod as SocketMod_RoadCheck;
                        if (roadCheck != null && !roadCheck.wantsCollide) continue;
                        _modBuffer.Add(mod);
                    }

                    if (_modBuffer.Count == socket.socketMods.Length) continue;

                    _changedSockets[socket] = socket.socketMods;
                    socket.socketMods = _modBuffer.ToArray();
                }
                _modBuffer.Clear();
            }

            if (_restoreQueued) return;
            _restoreQueued = true;
            NextTick(RestoreChanges);
        }

        private void RestoreChanges()
        {
            _restoreQueued = false;

            foreach (var entry in _changedPrefabs)
            {
                if (entry.Key != null) entry.Key.canPlaceOnRoads = entry.Value;
            }
            _changedPrefabs.Clear();

            foreach (var entry in _changedSockets)
            {
                if (entry.Key != null) entry.Key.socketMods = entry.Value;
            }
            _changedSockets.Clear();
        }

        #endregion

        #region Bridge decks: stability

        // The help is kept to the bridge and nothing else. A floor gets it only when all of these hold:
        //   - it is directly over the road surface, not merely beside it, so a base at the roadside gets nothing;
        //   - it is the lowest floor there, so a roof or an upper storey over the road gets nothing;
        //   - one of its building's real foundations is within the span in the config, so a deck cannot run along a road;
        //   - its building still has a real foundation at all, so a deck cut off in a raid falls.
        // A floor that stops meeting them is handed back to the game's own stability rule: it stays if it is properly
        // supported and falls only if it was leaning on the help.

        // Floors this plugin has marked as standing on the ground.
        private readonly HashSet<BuildingBlock> _stableDecks = new HashSet<BuildingBlock>();

        // Scratch lists for counting a bridge's foundations on each bank, kept to save making new ones per build.
        private readonly HashSet<int> _oneBankColumns = new HashSet<int>();
        private readonly HashSet<int> _otherBankColumns = new HashSet<int>();
        private readonly List<BuildingBlock> _deckBuffer = new List<BuildingBlock>();
        private readonly Dictionary<uint, List<Vector3>> _buildingGround = new Dictionary<uint, List<Vector3>>();
        private bool _sweepQueued;
        private bool _killHooked;

        // Listens for pieces being destroyed only while there is a deck that could be affected.
        private void UpdateKillHook()
        {
            bool wanted = _stableDecks.Count > 0;
            if (wanted == _killHooked) return;

            _killHooked = wanted;
            if (wanted) Subscribe(nameof(OnEntityKill));
            else Unsubscribe(nameof(OnEntityKill));
        }

        private void OnEntityBuilt(Planner planner, GameObject gameObject)
        {
            if (!_config.StableDecks || gameObject == null) return;

            var block = gameObject.ToBaseEntity() as BuildingBlock;
            if (block == null || !IsFloor(block)) return;

            _buildingGround.Clear();
            string why;
            bool stable = ShouldBeStable(block, out why);
            _buildingGround.Clear();

            if (stable)
            {
                SetStable(block, true, true);
                _stableDecks.Add(block);
                UpdateKillHook();
                if (_config.Debug) Puts($"Bridge deck at {block.transform.position} is over the road: kept stable ({_stableDecks.Count} in all).");
            }
            else if (_config.Debug && why != null)
            {
                Puts($"Floor at {block.transform.position} is over the road but not kept stable: {why}.");
            }

            // A deck built under another one takes over from it.
            if (stable && _stableDecks.Count > 1) QueueSweep();
        }

        private void OnEntityKill(BuildingBlock block)
        {
            if (_stableDecks.Count == 0) return;

            _stableDecks.Remove(block);
            QueueSweep();
        }

        private void QueueSweep()
        {
            if (_sweepQueued) return;
            _sweepQueued = true;
            timer.Once(SweepDelay, SweepStableDecks);
        }

        // The mark is not saved with the map, so after a restart (or a reload of the plugin) the decks are found again
        // from where they are.
        private void FindStableDecks()
        {
            var topology = TerrainMeta.TopologyMap;
            if (topology == null) return;

            int allowed = AllowedTopology();
            _buildingGround.Clear();

            foreach (var entity in BaseNetworkable.serverEntities)
            {
                var block = entity as BuildingBlock;
                if (block == null || !IsFloor(block)) continue;

                // One cheap look first: most floors on a server are nowhere near a road.
                if ((topology.GetTopology(block.transform.position, NearRoadRange) & allowed) == 0) continue;

                string why;
                if (ShouldBeStable(block, out why))
                {
                    SetStable(block, true, true);
                    _stableDecks.Add(block);
                }
                else
                {
                    // A floor by a road that is not helped (an earlier version of this plugin may have helped it):
                    // have the game look at it again now, under its own rule, so nothing is left standing on a
                    // stability figure that no longer holds.
                    block.UpdateStability();
                }
            }

            _buildingGround.Clear();
            UpdateKillHook();
        }

        // The four conditions. "why" says which one failed, for a floor that is over the road; it is null for a floor
        // that has nothing to do with a road.
        private bool ShouldBeStable(BuildingBlock block, out string why)
        {
            why = null;
            if (block == null || block.IsDestroyed || !IsFloor(block)) return false;

            var topology = TerrainMeta.TopologyMap;
            var heights = TerrainMeta.HeightMap;
            if (topology == null || heights == null) return false;

            // Directly over the road surface: no gap, so a floor that only comes near the road does not count.
            float roadGround;
            if (!FindRoadUnder(block.WorldSpaceBounds(), block.bounds.extents, topology, heights, AllowedTopology(), 0f, 0f, out roadGround)) return false;

            if (block.transform.position.y - roadGround < MinDeckHeight)
            {
                why = "it is lying on the ground";
                return false;
            }

            if (HasFloorBelow(block, roadGround))
            {
                why = "there is a deck under it, and only the lowest floor over the road is helped";
                return false;
            }

            if (!IsNearRealFoundation(block))
            {
                why = $"none of its building's foundations is within {_config.MaxSpan:0.#} m";
                return false;
            }

            return true;
        }

        // True when another floor lies anywhere under this one, all the way down to the road. It looks at the whole
        // column and not just the first piece below: a staircase or a wall in between must not hide the deck under it
        // (1.5.0 looked along a single line, stopped at stairs, and so held up floors at the top of a tower).
        private static bool HasFloorBelow(BuildingBlock block, float roadGround)
        {
            float top = block.transform.position.y - ColumnGap;
            float height = top - roadGround;
            if (height <= 0.1f) return false;

            Vector3 centre = block.WorldSpaceBounds().position;
            centre.y = top - height * 0.5f;
            var half = new Vector3(ColumnHalfWidth, height * 0.5f, ColumnHalfWidth);

            Collider[] hits = Physics.OverlapBox(centre, half, block.transform.rotation, ConstructionLayerMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var below = hits[i].ToBaseEntity() as BuildingBlock;
                if (below != null && below != block && !below.IsDestroyed && IsFloor(below)) return true;
            }

            return false;
        }

        // True when one of the real foundations in the deck's building (not a floor this plugin marked) is within the
        // span, measured along the ground.
        private bool IsNearRealFoundation(BuildingBlock deck)
        {
            var building = deck.GetBuilding();
            if (building == null) return false;

            List<Vector3> ground;
            if (!_buildingGround.TryGetValue(building.ID, out ground))
            {
                ground = new List<Vector3>();
                foreach (var block in building.buildingBlocks)
                {
                    if (block == null || block.IsDestroyed || !block.grounded || _stableDecks.Contains(block)) continue;
                    ground.Add(block.transform.position);
                }
                _buildingGround[building.ID] = ground;
            }

            Vector3 position = deck.transform.position;
            float span = _config.MaxSpan * _config.MaxSpan;

            foreach (var point in ground)
            {
                float x = point.x - position.x;
                float z = point.z - position.z;
                if (x * x + z * z <= span) return true;
            }

            return false;
        }

        // Takes the help away from any deck that no longer meets the conditions, and lets the game decide whether it
        // still stands.
        private void SweepStableDecks()
        {
            _sweepQueued = false;
            if (_stableDecks.Count == 0)
            {
                UpdateKillHook();
                return;
            }

            _buildingGround.Clear();
            _deckBuffer.Clear();

            foreach (var deck in _stableDecks)
            {
                string why;
                if (deck == null || deck.IsDestroyed)
                {
                    _deckBuffer.Add(deck);
                }
                else if (!ShouldBeStable(deck, out why))
                {
                    _deckBuffer.Add(deck);
                    if (_config.Debug) Puts($"Bridge deck at {deck.transform.position} is no longer kept stable: {why ?? "it is not over the road"}.");
                }
            }

            foreach (var deck in _deckBuffer)
            {
                _stableDecks.Remove(deck);
                if (deck != null && !deck.IsDestroyed) SetStable(deck, false, true);
            }

            _deckBuffer.Clear();
            _buildingGround.Clear();
            UpdateKillHook();
        }

        // True when a building piece would stand higher over the road than the config allows. The height is counted
        // in walls from the top of the building's foundations by the road (the highest of them, so the whole bridge
        // has one ceiling). A floor or roof across the tops of the last walls closes the build off and is allowed;
        // a wall standing on it is not. Only asked about pieces that are themselves over the road.
        private bool IsTooHighOverRoad(Construction prefab, BaseEntity support, Vector3 position, TerrainTopologyMap topology, int mask, out float walls, out float foundationTop)
        {
            walls = 0f;
            foundationTop = 0f;

            var decay = support as DecayEntity;
            var building = decay != null ? decay.GetBuilding() : null;
            if (building == null) return false;

            // Foundations by the road are what the bridge stands on. A base set back from the road has none, and
            // then any of its foundations within reach will do.
            bool found = false;
            bool foundRoadside = false;

            foreach (var block in building.buildingBlocks)
            {
                if (block == null || block.IsDestroyed || !IsRealFoundation(block)) continue;

                Vector3 at = block.transform.position;
                float offsetX = at.x - position.x;
                float offsetZ = at.z - position.z;
                if (offsetX * offsetX + offsetZ * offsetZ > SupportRange * SupportRange) continue;

                bool roadside = (topology.GetTopology(at, RoadsideRange) & mask) != 0;
                if (foundRoadside && !roadside) continue;

                if (!found || (roadside && !foundRoadside) || at.y > foundationTop) foundationTop = at.y;
                found = true;
                foundRoadside |= roadside;
            }

            if (!found) return false;

            string path = prefab.fullName ?? string.Empty;
            string file = path.Substring(path.LastIndexOf('/') + 1);
            bool caps = file.StartsWith("floor", StringComparison.Ordinal) || file.StartsWith("roof", StringComparison.Ordinal);

            float above = position.y - foundationTop;
            float limit = _config.MaxBridgeHeight * GridSize;
            walls = above / GridSize;

            return caps ? above > limit + 0.3f : above > limit - 0.3f;
        }

        // A foundation standing on the ground, not a deck this plugin holds up. Steps do not count.
        private bool IsRealFoundation(BuildingBlock block)
        {
            if (!block.grounded || _stableDecks.Contains(block)) return false;

            string name = block.ShortPrefabName;
            return name.StartsWith("foundation", StringComparison.Ordinal) && name != "foundation.steps";
        }

        // Rebuilding the support list matters both ways: a grounded piece has none, and a piece handed back to the
        // game needs its own again.
        private static void SetStable(StabilityEntity entity, bool stable, bool recheck)
        {
            entity.grounded = stable;
            entity.InitializeSupports();
            if (recheck) entity.UpdateStability();
        }

        #endregion

        #region Client side: the build preview

        private void AssistTick()
        {
            // A server that really runs creative mode needs no help, and its settings are not ours to touch.
            bool usable = _freePlacement != null && !ConVar.Creative.allUsers && !ConVar.Creative.freePlacement;

            var players = BasePlayer.activePlayerList;
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player == null) continue;

                bool wanted = usable && WantsAssist(player);
                bool assisted = _assisted.Contains(player);

                if (wanted && !assisted) StartAssist(player);
                else if (!wanted && assisted) StopAssist(player);
            }
        }

        // Any build tool in hand within range of a road. It is deliberately this simple: a narrower rule (1.1.0 looked
        // at where the player stood and aimed) left the preview red for pieces the server would have accepted.
        private bool WantsAssist(BasePlayer player)
        {
            if (!player.IsConnected || player.IsDead() || player.IsSleeping()) return false;
            if (!(player.GetHeldEntity() is Planner)) return false;
            if (!IsAllowed(player)) return false;

            var topology = TerrainMeta.TopologyMap;
            if (topology == null) return false;

            return (topology.GetTopology(player.transform.position, AssistRange) & AllowedTopology()) != 0;
        }

        private void StartAssist(BasePlayer player)
        {
            // Already in creative mode for real (an admin switched it on): leave them be, now and when they walk away.
            if (player.HasPlayerFlag(BasePlayer.PlayerFlags.CreativeMode)) return;

            player.SetPlayerFlag(BasePlayer.PlayerFlags.CreativeMode, true);
            SendFreePlacement(player, "True");
            _assisted.Add(player);
        }

        private void StopAssist(BasePlayer player)
        {
            _assisted.Remove(player);
            if (player == null) return;

            player.SetPlayerFlag(BasePlayer.PlayerFlags.CreativeMode, false);
            if (_freePlacement != null) SendFreePlacement(player, _freePlacement.String);
        }

        // Tells one client what creative.freePlacement is. The server's own value is not changed, so the server goes
        // on checking every placement in full.
        private void SendFreePlacement(BasePlayer player, string value)
        {
            var connection = player.Connection;
            if (connection == null || !connection.connected || _freePlacement == null || Net.sv == null) return;

            NetWrite write = Net.sv.StartWrite();
            write.PacketID(Message.Type.ConsoleReplicatedVars);
            write.Int32(1);
            write.String(_freePlacement.FullName);
            write.String(value);
            write.Send(new SendInfo(connection));
        }

        #endregion
    }
}
