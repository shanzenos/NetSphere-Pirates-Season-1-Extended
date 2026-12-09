using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using BlubLib.Threading.Tasks;
using ExpressMapper.Extensions;
using Netsphere.Game.CustomModes.Bots;
using Netsphere.Game.Systems;
using System.Threading.Tasks;
using Netsphere.Network;
using Netsphere.Network.Data.Chat;
using Netsphere.Network.Data.Game;
using Netsphere.Network.Data.GameRule;
using Netsphere.Network.Message.Chat;
using Netsphere.Network.Message.Game;
using Netsphere.Network.Message.GameRule;
using NLog;
using NLog.Fluent;
using ProudNet;
using SLeavePlayerAckMessage = Netsphere.Network.Message.GameRule.SLeavePlayerAckMessage;

namespace Netsphere
{
    internal class Room
    {
        // ReSharper disable once InconsistentNaming
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private readonly AsyncLock _slotIdSync = new AsyncLock();

        private readonly ConcurrentDictionary<ulong, Player> _players = new ConcurrentDictionary<ulong, Player>();
        private readonly ConcurrentDictionary<ulong, object> _kickedPlayers = new ConcurrentDictionary<ulong, object>();
        private readonly ConcurrentDictionary<ulong, byte> _peerIdSeq = new ConcurrentDictionary<ulong, byte>();
        private readonly TimeSpan _hostUpdateTime = TimeSpan.FromSeconds(30);
        private readonly TimeSpan _changingRulesTime = TimeSpan.FromSeconds(5);
        private readonly BotChat _botChat;
        private bool _botsEnabled;

        internal BotChat BotChat => _botChat;

        private const uint PingDifferenceForChange = 25; // CHECK THIS

        private bool _hadPlayers;
        private TimeSpan _emptySince;
        private TimeSpan _hostUpdateTimer;
        private TimeSpan _changingRulesTimer;

        public RoomManager RoomManager { get; }
        public uint Id { get; }
        public RoomCreationOptions Options { get; }
        public DateTime TimeCreated { get; }

        public TeamManager TeamManager { get; }
        public GameRuleManager GameRuleManager { get; }

        public IReadOnlyDictionary<ulong, Player> Players => _players;

        public Player Master { get; private set; }
        public Player Host { get; private set; }
        public Player Creator { get; private set; }

        public P2PGroup Group { get; }

        public bool IsChangingRules { get; private set; }

        #region Events

        public event EventHandler<RoomPlayerEventArgs> PlayerJoining;
        public event EventHandler<RoomPlayerEventArgs> PlayerJoined;
        public event EventHandler<RoomPlayerEventArgs> PlayerLeft;
        public event EventHandler StateChanged;

        protected virtual void OnPlayerJoining(RoomPlayerEventArgs e)
        {
            PlayerJoining?.Invoke(this, e);
            RoomManager.Channel.BroadcastRoom(this, new SChangeGameRoomAckMessage(this.Map<Room, RoomDto>()));
            RoomManager.Channel.Broadcast(new SUserDataAckMessage(e.Player.Map<Player, UserDataDto>()));
        }

        internal virtual void OnPlayerJoined(RoomPlayerEventArgs e)
        {
            PlayerJoined?.Invoke(this, e);
            RoomManager.Channel.Broadcast(new SUserDataAckMessage(e.Player.Map<Player, UserDataDto>()));
        }

        protected virtual void OnPlayerLeft(RoomPlayerEventArgs e)
        {
            PlayerLeft?.Invoke(this, e);
            RoomManager.Channel.BroadcastRoom(this, new SChangeGameRoomAckMessage(this.Map<Room, RoomDto>()));
            RoomManager.Channel.Broadcast(new SUserDataAckMessage(e.Player.Map<Player, UserDataDto>()));
        }

        protected virtual void OnStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
            RoomManager.Channel.BroadcastRoom(this, new SChangeGameRoomAckMessage(this.Map<Room, RoomDto>()));
        }

        #endregion

        public Room(RoomManager roomManager, uint id, RoomCreationOptions options, P2PGroup group)
        {
            RoomManager = roomManager;
            Id = id;
            Options = options;
            TimeCreated = DateTime.Now;
            TeamManager = new TeamManager(this);
            GameRuleManager = new GameRuleManager(this);
            Group = group;
            _botChat = new BotChat(this);

            TeamManager.TeamChanged += TeamManager_TeamChanged;

            GameRuleManager.GameRuleChanged += GameRuleManager_OnGameRuleChanged;
            GameRuleManager.MapInfo = GameServer.Instance.ResourceCache.GetMaps()[options.MatchKey.Map];
            GameRuleManager.GameRule = RoomManager.GameRuleFactory.Get(Options.MatchKey.GameRule, this);
        }

        public void Update(TimeSpan delta)     //Host change midmatch based on who has the least ping via unreliableping
        {
            //Remove rooms with no players logic
            if (Players.Count == 0)
            {
                if (_hadPlayers)
                {
                    RoomManager.Remove(this);
                    return;
                }

                // Do not keep a room that never had any players up after 30 seconds
                _emptySince += delta;
                if (_emptySince >= TimeSpan.FromSeconds(30))
                    RoomManager.Remove(this);
                return;
            }

            if (Host != null)
            {
                _hostUpdateTimer += delta;
                if (_hostUpdateTimer >= _hostUpdateTime)
                {
                    var lowest = GetPlayerWithLowestPing();
                    if (lowest != null && Host != lowest)
                    {
                        var diff = Math.Abs(Host.Session.UnreliablePing - lowest.Session.UnreliablePing);
                        if (diff >= PingDifferenceForChange)
                            ChangeHost(lowest);
                    }

                    _hostUpdateTimer = TimeSpan.Zero;
                }
            }

            if (IsChangingRules)
            {
                _changingRulesTimer += delta;
                if (_changingRulesTimer >= _changingRulesTime)
                {
                    GameRuleManager.MapInfo = GameServer.Instance.ResourceCache.GetMaps()[Options.MatchKey.Map];
                    GameRuleManager.GameRule = RoomManager.GameRuleFactory.Get(Options.MatchKey.GameRule, this);
                    Broadcast(new SChangeRuleAckMessage(Options.Map<RoomCreationOptions, ChangeRuleDto>()));
                    IsChangingRules = false;
                    ReadyBots();
                    BroadcastBriefing();
                }
            }

            _botChat.Update(delta);
            GameRuleManager.Update(delta);
        }

        // Bots waiting in the room are always ready, a match ending or the rules changing clears it
        public void ReadyBots()
        {
            foreach (var bot in _players.Values.Where(p => p.IsBot && !p.RoomInfo.IsReady))
            {
                bot.RoomInfo.IsReady = true;
                Broadcast(new SReadyRoundAckMessage(bot.Account.Id, true));
            }
        }

        public void Join(Player plr)
        {
            if (plr.Room != null)
                throw new RoomException("Player is already inside a room");

            if (_kickedPlayers.ContainsKey(plr.Account.Id))
                throw new RoomAccessDeniedException();

            // A bot gives its slot up to a joining player when the room is full
            if (_players.Count >= Options.MatchKey.PlayerLimit ||
                !TeamManager.Values.Any(t => t.PlayerLimit > 0 && t.Players.Count() < t.PlayerLimit))
                RemoveBotForPlayer();

            if (_players.Count > Options.MatchKey.PlayerLimit) // changed >= to >, fixes bugs
                throw new RoomLimitReachedException();

            AssignSlot(plr);

            plr.RoomInfo.State = PlayerState.Lobby;
            plr.RoomInfo.Mode = PlayerGameMode.Normal;
            plr.RoomInfo.Stats = GameRuleManager.GameRule.GetPlayerRecord(plr);
            plr.RoomInfo.Reset();
            TeamManager.Join(plr);

            _players.TryAdd(plr.Account.Id, plr);
            _hadPlayers = true;
            plr.Room = this;
            plr.RoomInfo.IsConnecting = true;

            if (Master == null)
            {
                ChangeMaster(plr);
                ChangeHost(plr);
                Creator = plr;
            }

            Broadcast(new SEnteredPlayerAckMessage(plr.Map<Player, RoomPlayerDto>()));
            plr.Session.SendAsync(new SSuccessEnterRoomAckMessage(this.Map<Room, EnterRoomInfoDto>()));
            //plr.Session.SendAsync(new SIdsInfoAckMessage(0, plr.RoomInfo.Slot)); //edited here
            plr.Session.SendAsync(new SIdsInfoAckMessage(1, plr.RoomInfo.Slot));
            plr.Session.SendAsync(new SEnteredPlayerListAckMessage(_players.Values.Select(p => p.Map<Player, RoomPlayerDto>()).ToArray()));
            OnPlayerJoining(new RoomPlayerEventArgs(plr));
        }

        private void AssignSlot(Player plr)
        {
            using (_slotIdSync.Lock())
            {
                byte id = 3;
                while (Players.Values.Any(p => p.RoomInfo.Slot == id))
                    id++;

                plr.RoomInfo.Slot = id;

                // Make sure an old PeerID is not re-assigned to a rejoining player
                var gen = _peerIdSeq.AddOrUpdate(plr.Account.Id, (byte)0, (_, prev) => (byte)(prev + 1));
                plr.RoomInfo.PeerId = new LongPeerId(plr.Account.Id, new PeerId(gen, id, 1));
            }
        }

        // Fills the free player slots with bots, they are teamed and announced like real players
        public void AddBots()
        {
            if (_botsEnabled)
                return;

            _botsEnabled = true;
            FillBots();
        }

        // Bots take every free slot while the room waits for a match, and during a match where they can join
        public void FillBots()
        {
            if (!_botsEnabled || IsChangingRules || !_players.Values.Any(p => !p.IsBot))
                return;

            var inMatch = BotsJoinMidMatch();
            if (!inMatch && !GameRuleManager.GameRule.StateMachine.IsInState(GameRuleState.Waiting))
                return;

            var added = new List<Player>();
            var botCount = Options.MatchKey.PlayerLimit - _players.Count;
            var used = new HashSet<string>(_players.Values.Select(p => p.Account.Nickname), StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < botCount; i++)
            {
                if (!TeamManager.Values.Any(t => t.Players.Count() < t.PlayerLimit))
                    break;

                var bot = BotConfig.Instance.CreateBot(used);
                try
                {
                    AddBot(bot);
                    if (inMatch)
                        bot.RoomInfo.State = PlayerState.Alive;
                    added.Add(bot);
                    used.Add(bot.Account.Nickname);
                }
                catch (TeamLimitReachedException)
                {
                    break;
                }
            }

            if (added.Count == 0)
                return;

            // Players already logged in on the relay learn about the bots here, later logins get them in the relay login
            foreach (var human in _players.Values.Where(p => !p.IsBot && p.RelaySession != null))
            {
                foreach (var bot in added)
                    human.RelaySession.SendAsync(new Network.Message.Relay.SEnterLoginPlayerMessage(
                        bot.RoomInfo.Slot, bot.Account.Id, bot.Account.Nickname));
            }

            RoomManager.Channel.BroadcastRoom(this, new SChangeGameRoomAckMessage(this.Map<Room, RoomDto>()));
            if (inMatch)
                BroadcastBriefing();
            else
            {
                foreach (var bot in added)
                    Broadcast(new SReadyRoundAckMessage(bot.Account.Id, true));
            }
        }

        // Bots join a running match during a half or a free for all match, round based chaser waits for the room
        private bool BotsJoinMidMatch()
        {
            var rule = GameRuleManager.GameRule;
            if (rule.GameRule == GameRule.Chaser)
                return false;

            var sm = rule.StateMachine;
            return sm.IsInState(GameRuleState.FirstHalf) || sm.IsInState(GameRuleState.SecondHalf) ||
                   sm.IsInState(GameRuleState.Neutral);
        }

        // Takes one bot out of the team with the most bots, the chaser stays
        private void RemoveBotForPlayer()
        {
            var chaser = (GameRuleManager.GameRule as Netsphere.Game.GameRules.ChaserGameRule)?.Chaser;
            var bot = TeamManager.Values
                .OrderByDescending(t => t.Players.Count(p => p.IsBot))
                .SelectMany(t => t.Players.Where(p => p.IsBot && p != chaser))
                .FirstOrDefault();
            if (bot == null)
                return;

            Broadcast(new SLeavePlayerAckMessage(bot.Account.Id, bot.Account.Nickname, RoomLeaveReason.Left));
            bot.RoomInfo.Team.Leave(bot);
            _players.Remove(bot.Account.Id);
            bot.Room = null;
            OnPlayerLeft(new RoomPlayerEventArgs(bot));
        }

        private void AddBot(Player bot)
        {
            AssignSlot(bot);

            bot.RoomInfo.State = PlayerState.Lobby;
            bot.RoomInfo.Mode = PlayerGameMode.Normal;
            bot.RoomInfo.Stats = GameRuleManager.GameRule.GetPlayerRecord(bot);
            bot.RoomInfo.Reset();
            bot.RoomInfo.IsReady = true;
            TeamManager.Join(bot);

            _players.TryAdd(bot.Account.Id, bot);
            bot.Room = this;

            Broadcast(new SEnteredPlayerAckMessage(bot.Map<Player, RoomPlayerDto>()));
            Broadcast(new SEnterPlayerAckMessage(bot.Account.Id, bot.Account.Nickname,
                (byte)bot.RoomInfo.Team.Team, bot.RoomInfo.Mode, (int)bot.TotalExperience));
        }

        private void RemoveBots()
        {
            foreach (var bot in _players.Values.Where(p => p.IsBot).ToArray())
            {
                bot.RoomInfo.Team.Leave(bot);
                _players.Remove(bot.Account.Id);
                bot.Room = null;
            }
        }

        public void Leave(Player plr, RoomLeaveReason roomLeaveReason = RoomLeaveReason.Left)
        {
            if (plr.Room != this)
                return;

            if (plr.RelaySession != null)
                Group.Leave(plr.RelaySession.HostId);
            Broadcast(new SLeavePlayerAckMessage(plr.Account.Id, plr.Account.Nickname, roomLeaveReason));

            if (roomLeaveReason == RoomLeaveReason.Kicked ||
                roomLeaveReason == RoomLeaveReason.ModeratorKick ||
                roomLeaveReason == RoomLeaveReason.VoteKick)
                _kickedPlayers.TryAdd(plr.Account.Id, null);

            plr.RoomInfo.PeerId = 0;
            plr.RoomInfo.Team.Leave(plr);
            _players.Remove(plr.Account.Id);
            plr.Room = null;
            plr.Session?.SendAsync(new Network.Message.Game.SLeavePlayerAckMessage(plr.Account.Id));

            OnPlayerLeft(new RoomPlayerEventArgs(plr)); //If someone leaves, host is selected from lowestping player


            // Bots do not keep a room alive
            if (!_players.Values.Any(p => !p.IsBot))
            {
                RemoveBots();
                RoomManager.Remove(this); //anti-stuck, remove if empty
                return;
            }


                try
            {
                Player next = GetPlayerWithLowestPing();

                if (_players.Count > 0)
                {
                    if (Master == plr)
                        ChangeMaster(GetNextMaster() ?? next);

                    if (Host == plr)
                        ChangeHost(next);

                    FillBots();
                }
                else
                {
                    RoomManager.Remove(this);
                }
            }catch(Exception ex) { }
        }

        public uint GetLatency() //this is the room-list display ping
        {
            // ToDo add this to config
            var good = 30;
            var bad = 190;

            var players = TeamManager.SelectMany(t => t.Value.Values).Where(plr => plr.Session != null).ToArray();
            if (players.Length == 0)
                return 0;
            var total = players.Sum(plr => plr.Session.UnreliablePing) / players.Length;

            if (total <= good)
                return 100;
            if (total >= bad)
                return 0;

            var result = (uint)(100f * total / bad);
            return 100 - result;
        }

        public void ChangeMaster(Player plr)
        {
            if (plr.Room != this || Master == plr)
                return;

            Master = plr;
            Broadcast(new SChangeMasterAckMessage(Master.Account.Id));
        }

        public void ChangeHost(Player plr)
        {
            if (plr.Room != this || Host == plr)
                return;

            // TODO Add Room extension?
            Logger.Debug($"<Room {Id}> Changing host to {plr.Account.Nickname} - Ping:{plr.Session.UnreliablePing} ms");
            Host = plr;
            Broadcast(new SChangeRefeReeAckMessage(Host.Account.Id));
        }

        public void ChangeRules(ChangeRuleDto options)
        {
            if (IsChangingRules)
                return;

            if (!RoomManager.GameRuleFactory.Contains(options.MatchKey.GameRule))
            {
                Logger.Error()
                    .Account(Master)
                    .Message($"Game rule {options.MatchKey.GameRule} does not exist")
                    .Write();
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }

            var map = GameServer.Instance.ResourceCache.GetMaps().GetValueOrDefault(options.MatchKey.Map);
            if (map == null)
            {
                Logger.Error()
                    .Account(Master)
                    .Message($"Map {options.MatchKey.Map} does not exist")
                    .Write();
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }

            if (!map.GameRules.Contains(options.MatchKey.GameRule) && options.MatchKey.GameRule != GameRule.Practice)
            {
                Logger.Error()
                    .Account(Master)
                    .Message($"Map {map.Id}({map.Name}) is not available for game rule {options.MatchKey.GameRule}")
                    .Write();
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }

            if (Players.Values.Any(p => !p.SupportsMode(options.MatchKey.GameRule)))
            {
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }

            //if (options.MatchKey.PlayerLimit < Players.Count) //original
            if (Math.Max(options.MatchKey.PlayerLimit, 1) < Players.Count)
            {
                Logger.Error()
                    .Account(Master)
                    .Message($"Map {map.Id}({map.Name}) Room has more players than the selected player limit {options.MatchKey.GameRule}")
                    .Write();
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }


            int curplayercount = 0; //anti spectator crash
            int speccount = 0;

            foreach (Player a in Master.Room.Players.Values)
            {
                curplayercount++;
            }
            foreach (Player a in Master.RoomInfo.Team.Spectators)
            {
                speccount++;
            }

            if (curplayercount > options.MatchKey.PlayerLimit)
            {
                Master.ChatSession.SendAsync(new SWhisperChatMessageAckMessage(0, Master.Account.Nickname, Master.Account.Id, "SYSTEM", "You cannot lower the playerlimit!"));
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }

            if (speccount > options.MatchKey.SpectatorLimit)
            {
                Master.ChatSession.SendAsync(new SWhisperChatMessageAckMessage(0, Master.Account.Nickname, Master.Account.Id, "SYSTEM", "You cannot lower the spectatorlimit!"));
                Master.Session.SendAsync(new SServerResultInfoAckMessage(ServerResult.FailedToRequestTask));
                return;
            }


            _changingRulesTimer = TimeSpan.Zero;
            IsChangingRules = true;
            Options.Name = options.Name;
            Options.MatchKey = options.MatchKey;
            Options.TimeLimit = options.TimeLimit;
            Options.ScoreLimit = Netsphere.Game.CustomModes.CustomGameModes.ScoreLimit(options.MatchKey.GameRule, options.ItemLimit, options.ScoreLimit);
            Options.Password = options.Password;
            Options.IsFriendly = options.IsFriendly;
            Options.IsBalanced = options.IsBalanced;
            Options.ItemLimit = options.ItemLimit;
            Options.IsNoIntrusion = options.IsNoIntrusion;

            Broadcast(new SChangeRuleNotifyAckMessage(Options.Map<RoomCreationOptions, ChangeRuleDto>()));
        }

        private Player GetPlayerWithLowestPing() //player with lowest ping defined here
        {
            // Bots have no connection so they can't be master or host
            var humans = _players.Values.Where(plr => !plr.IsBot).ToArray();
            var candidates = humans.Where(plr => plr.RoomInfo.Mode == PlayerGameMode.Normal).ToArray();
            if (candidates.Length == 0)
                candidates = humans;

            if (candidates.Length == 0)
                return null;

            return candidates.Aggregate((lowestPlayer, player) => (lowestPlayer == null || player.Session.UnreliablePing < lowestPlayer.Session.UnreliablePing ? player : lowestPlayer));
        }

        // The master's game runs the bots, so a player who is in the match takes over first
        private Player GetNextMaster()
        {
            var playing = _players.Values.Where(plr => !plr.IsBot && plr.RoomInfo.Mode == PlayerGameMode.Normal &&
                                                       plr.RoomInfo.State != PlayerState.Lobby).ToArray();
            if (playing.Length == 0)
                return null;

            return playing.Aggregate((lowest, plr) => plr.Session.UnreliablePing < lowest.Session.UnreliablePing ? plr : lowest);
        }

        private void TeamManager_TeamChanged(object sender, TeamChangedEventArgs e)
        {
            RoomManager.Channel.Broadcast(new SUserDataAckMessage(e.Player.Map<Player, UserDataDto>()));
        }

        private void GameRuleManager_OnGameRuleChanged(object sender, EventArgs e)
        {
            GameRuleManager.GameRule.StateMachine.OnTransitioned(t =>
            {
                OnStateChanged();
                _botChat.OnTransition(t.Source, t.Destination);
                if (t.Destination == GameRuleState.Waiting || t.Destination == GameRuleState.SecondHalf)
                    FillBots();
            });

            foreach (var plr in Players.Values)
            {
                plr.RoomInfo.Stats = GameRuleManager.GameRule.GetPlayerRecord(plr);
                var team = TeamManager[plr.RoomInfo.Team.Team];

                // Move spectators to normal when spectators are disabled
                if (plr.RoomInfo.Mode == PlayerGameMode.Spectate && !Options.MatchKey.IsObserveEnabled)
                    plr.RoomInfo.Mode = PlayerGameMode.Normal;

                // Try to rejoin the old team first then fallback to default join
                try
                {
                    if (team != null)
                        team.Join(plr);
                    else
                        TeamManager.Join(plr);
                }
                catch (TeamLimitReachedException)
                {
                    try
                    {
                        // Original team was full
                        // fallback to default join and try to join another team
                        TeamManager.Join(plr);
                    }
                    catch (TeamLimitReachedException) when (plr.RoomInfo.Mode == PlayerGameMode.Spectate)
                    {
                        // Should only happen when the spectator limit got reduced
                        // Move spectators to normal when spectator slots are filled
                        plr.RoomInfo.Mode = PlayerGameMode.Normal;
                        TeamManager.Join(plr);
                    }
                    }
                }

                //Prevent broadcasting briefing during room settings changes
                if (!IsChangingRules)
                    BroadcastBriefing();
            }


            #region Broadcast

            public void Broadcast(IGameMessage message)
        {
            foreach (var plr in _players.Values)
                plr.Session?.SendAsync(message);
        }

        public void Broadcast(IGameRuleMessage message)
        {
            foreach (var plr in _players.Values)
                plr.Session?.SendAsync(message);
        }

        public void Broadcast(IChatMessage message)
        {
            foreach (var plr in _players.Values)
                plr.Session?.SendAsync(message);
        }

        public void BroadcastBriefing(bool isResult = false)
        {
            var gameRule = GameRuleManager.GameRule;
            //var isResult = gameRule.StateMachine.IsInState(GameRuleState.Result);
            Broadcast(new SBriefingAckMessage(isResult, false, gameRule.Briefing.ToArray(isResult)));

        }
        public void SendBriefing(Player plr)
        {
            var gameRule = GameRuleManager.GameRule;
            plr.Session?.SendAsync(new SBriefingAckMessage(false, false, gameRule.Briefing.ToArray(false)));
        }

        public void BroadcastBriefing(Player plr)
        {
            bool isResult = false;
            var gameRule = GameRuleManager.GameRule;

            var isPlaying = gameRule.StateMachine.IsInState(GameRuleState.Playing);

            if (gameRule.GameRule == GameRule.Chaser && isPlaying && gameRule.notInitialBriefing)
            {
                //Player intruding, ParkIntruder sends the briefing to the intruder only
                //Don't broadcast the briefing to the entire room
                ((Netsphere.Game.GameRules.ChaserGameRule)gameRule).ParkIntruder(plr);
            }
            // Use IntrudeCompleted function, do not send briefing mid-match for Captain either
            else if (gameRule.GameRule == GameRule.Captain && isPlaying)
                ((Netsphere.Game.GameRules.CaptainGameRule)gameRule).IntrudeCompleted(plr);

            //Otherwise, send briefing
            else
                Broadcast(new SBriefingAckMessage(isResult, false, gameRule.Briefing.ToArray(isResult)));
        }

        #endregion
    }
}
