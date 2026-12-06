using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Data;
using System.Threading.Tasks;
using Dapper.FastCrud;
using ExpressMapper.Extensions;
using Netsphere.Database.Game;
using Netsphere.Network;
using Netsphere.Network.Data.Chat;
using Netsphere.Network.Message.Chat;
using Netsphere.Network.Message.Game;
using NLog;
using NLog.Fluent;

namespace Netsphere
{
    internal class Player
    {
        // ReSharper disable once InconsistentNaming
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private byte _tutorialState;
        private byte _level;
        private uint _totalExperience;
        private uint _totalMatches;
        private uint _totalWins;
        private uint _totalLosses;
        private uint _totalKills;
        private uint _totalDeaths;
        private uint _pen;
        private uint _ap;
        private uint _syncedPen;
        private uint _syncedAp;
        private uint _coins1;
        private uint _coins2;

        #region Properties

        internal bool NeedsToSave { get; set; }

        public GameSession Session { get; set; }
        public ChatSession ChatSession { get; set; }
        public RelaySession RelaySession { get; set; }

        public PlayerSettingManager Settings { get; }

        public DenyManager DenyManager { get; }
        public Mailbox Mailbox { get; }

        // friendAccountId -> FriendState (1=Requesting, 2=InList, 3=RequestDialog)
        public ConcurrentDictionary<ulong, uint> Friends { get; } = new ConcurrentDictionary<ulong, uint>();

        public Account Account { get; set; }
        public StatsManager stats { get; }
        public LicenseManager LicenseManager { get; }
        public CharacterManager CharacterManager { get; }
        public Inventory Inventory { get; }
        public Channel Channel { get; internal set; }

        public Room Room { get; internal set; }
        public PlayerRoomInfo RoomInfo { get; }

        internal bool SentPlayerList { get; set; }

        // Custom game modes the clientside dll announced on channel enter, takes ID's 11 to 15, so only 5 custom modes can be installed at once
        internal uint ClientModes { get; set; }

        internal bool SupportsMode(GameRule rule) => Netsphere.Game.CustomModes.CustomGameModes.ClientSupports(ClientModes, rule);

        public bool InTutorial { get; set; }
        public byte TutorialState
        {
            get { return _tutorialState; }
            set
            {
                if (_tutorialState == value)
                    return;
                _tutorialState = value;
                NeedsToSave = true;
            }
        }
        public byte Level
        {
            get { return _level; }
            set
            {
                if (_level == value)
                    return;
                _level = value;
                NeedsToSave = true;
            }
        }
        public uint TotalExperience
        {
            get { return _totalExperience; }
            set
            {
                if (_totalExperience == value)
                    return;
                _totalExperience = value;
                NeedsToSave = true;
            }
        }
        public uint PEN
        {
            get { return _pen; }
            set
            {
                if (_pen == value)
                    return;
                _pen = value;
                NeedsToSave = true;
            }
        }
        public uint AP
        {
            get { return _ap; }
            set
            {
                if (_ap == value)
                    return;
                _ap = value;
                NeedsToSave = true;
            }
        }
        public uint Coins1
        {
            get { return _coins1; }
            set
            {
                if (_coins1 == value)
                    return;
                _coins1 = value;
                NeedsToSave = true;
            }
        }
        public uint Coins2
        {
            get { return _coins2; }
            set
            {
                if (_coins2 == value)
                    return;
                _coins2 = value;
                NeedsToSave = true;
            }
        }

        #endregion

        public uint TotalMatches
        {
            get { return _totalMatches; }
            set { _totalMatches = value; NeedsToSave = true; }
        }
        public uint TotalWins
        {
            get { return _totalWins; }
            set { _totalWins = value; NeedsToSave = true; }
        }
        public uint TotalLosses
        {
            get { return _totalLosses; }
            set { _totalLosses = value; NeedsToSave = true; }
        }
        public uint TotalKills
        {
            get { return _totalKills; }
            set { _totalKills = value; NeedsToSave = true; }
        }
        public uint TotalDeaths
        {
            get { return _totalDeaths; }
            set { _totalDeaths = value; NeedsToSave = true; }
        }

        public Player(GameSession session, Account account, PlayerDto dto)
        {
            Session = session;
            Account = account;
            _tutorialState = dto.TutorialState;
            _level = dto.Level;
            _totalExperience = (uint)dto.TotalExperience;
            _pen = (uint)dto.PEN;
            _ap = (uint)dto.AP;
            _syncedPen = _pen;
            _syncedAp = _ap;
            _coins1 = (uint)dto.Coins1;
            _coins2 = (uint)dto.Coins2;
            _totalMatches = (uint)dto.TotalMatches;
            _totalWins = (uint)dto.TotalWins;
            _totalLosses = (uint)dto.TotalLosses;
            _totalKills = (uint)dto.TotalKills;
            _totalDeaths = (uint)dto.TotalDeaths;

            Settings = new PlayerSettingManager(this, dto);
            DenyManager = new DenyManager(this, dto);
            Mailbox = new Mailbox(this, dto);

            LicenseManager = new LicenseManager(this, dto);
            Inventory = new Inventory(this, dto);
            CharacterManager = new CharacterManager(this, dto);

            using (var db = GameDatabase.Open())
            {
                var mine = db.Find<Netsphere.Database.Game.PlayerFriendDto>(s => s
                    .Where($"{nameof(Netsphere.Database.Game.PlayerFriendDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id }));
                foreach (var f in mine)
                    Friends[(ulong)f.FriendId] = (uint)f.PlayerState;

                var incoming = db.Find<Netsphere.Database.Game.PlayerFriendDto>(s => s
                    .Where($"{nameof(Netsphere.Database.Game.PlayerFriendDto.FriendId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id }));
                foreach (var f in incoming)
                    Friends[(ulong)f.PlayerId] = (uint)f.FriendState;

                dto.DeathmatchInfo = db.Find<Netsphere.Database.Game.PlayerInfoDeathmatchDto>(x => x
                    .Where($"{nameof(Netsphere.Database.Game.PlayerInfoDeathmatchDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id })).ToList();
                dto.TouchdownInfo = db.Find<Netsphere.Database.Game.PlayerInfoTouchdownDto>(x => x
                    .Where($"{nameof(Netsphere.Database.Game.PlayerInfoTouchdownDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id })).ToList();
                dto.ChaserInfo = db.Find<Netsphere.Database.Game.PlayerInfoChaserDto>(x => x
                    .Where($"{nameof(Netsphere.Database.Game.PlayerInfoChaserDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id })).ToList();
                dto.BattleRoyalInfo = db.Find<Netsphere.Database.Game.PlayerInfoBattleRoyalDto>(x => x
                    .Where($"{nameof(Netsphere.Database.Game.PlayerInfoBattleRoyalDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id })).ToList();
                dto.CaptainInfo = db.Find<Netsphere.Database.Game.PlayerInfoCaptainDto>(x => x
                    .Where($"{nameof(Netsphere.Database.Game.PlayerInfoCaptainDto.PlayerId):C} = @Id")
                    .WithParameters(new { Id = (int)account.Id })).ToList();
            }

            stats = new StatsManager(this, dto);

            RoomInfo = new PlayerRoomInfo();
        }

        // Bot players have no session and are never saved
        internal bool IsBot { get; }
        internal Netsphere.Game.CustomModes.Bots.BotLoadout Loadout { get; set; }

        public Player(Account account, byte level, uint totalExperience)
        {
            IsBot = true;
            Account = account;
            _level = level;
            _totalExperience = totalExperience;

            var dto = new PlayerDto { Level = level, TotalExperience = (int)totalExperience };
            Settings = new PlayerSettingManager(this, dto);
            DenyManager = new DenyManager(this, dto);
            Mailbox = new Mailbox(this, dto);
            LicenseManager = new LicenseManager(this, dto);
            Inventory = new Inventory(this, dto);
            CharacterManager = new CharacterManager(this, dto);
            stats = new StatsManager(this, dto);
            RoomInfo = new PlayerRoomInfo();
        }

        /// <summary>
        /// Gains experiences and levels up if the player earned enough experience
        /// </summary>
        /// <param name="amount">Amount of experience to earn</param>
        /// <returns>true if the player leveled up</returns>
        public bool GainExp(uint amount)
        {
            Logger.Debug()
                .Account(this)
                .Message($"Gained {amount} exp")
                .Write();

            var expTable = GameServer.Instance.ResourceCache.GetExperience();
            var expInfo = expTable.GetValueOrDefault(Level);
            if (expInfo == null)
            {
                Logger.Warn()
                    .Account(this)
                    .Message($"Level {Level} not found")
                    .Write();

                return false;
            }

            // We cant earn exp when we reached max level
            if (expInfo.ExperienceToNextLevel == 0 || Level >= Config.Instance.Game.MaxLevel)
                return false;

            var leveledUp = false;
            TotalExperience += amount;

            // Did we level up?
            // Using a loop for multiple level ups
            while (expInfo.ExperienceToNextLevel != 0 &&
                expInfo.ExperienceToNextLevel <= (int)(TotalExperience - expInfo.TotalExperience))
            {
                var newLevel = Level + 1;
                expInfo = expTable.GetValueOrDefault(newLevel);

                if (expInfo == null)
                {
                    Logger.Warn()
                        .Account(this)
                        .Message($"Can't level up because level {newLevel} not found")
                        .Write();

                    break;
                }

                Logger.Debug()
                    .Account(this)
                    .Message($"Leveled up to {newLevel}")
                    .Write();

                // ToDo level rewards

                Level++;
                leveledUp = true;
            }

            if (!leveledUp)
                return false;

            Netsphere.Network.Services.MissionService.OnLevelUp(this);

            Channel?.Broadcast(new SUserDataAckMessage(this.Map<Player, UserDataDto>()));

            // ToDo Do we need to update inside rooms too?

            // ToDo Do we need this?
            //await Session.SendAsync(new SBeginAccountInfoAckMessage())
            //    .ConfigureAwait(false);

            return true;
        }

        /// <summary>
        /// Gets the maximum hp for the current character
        /// </summary>
        public float GetMaxHP()
        {
            return GameServer.Instance.ResourceCache.GetGameTempos()["GAMETEMPO_FREE"].ActorDefaultHPMax +
                   GetAttributeValue(Attribute.HP);
        }

        /// <summary>
        /// Gets the Chaser Cast Rate
        /// </summary>
        public float GetChaserRate()
        {
            return GetAttributeRate(Attribute.ChaserCastRate);
        }

        /// <summary>
        /// Gets the Chaser Move Speed
        /// </summary>
        public float GetChaserMoveSpeed()
        {
            return GetAttributeValue(Attribute.ChaserMovespeed);
        }

        public float GetExpRate()
        {
            return GetAttributeRate(Attribute.EXP);
        }

        public float GetPenRate()
        {
            return GetAttributeRate(Attribute.PEN);
        }

        /// <summary>
        /// Gets the total attribute value for the current character
        /// </summary>
        /// <param name="attribute">The attribute to retrieve</param>
        /// <returns></returns>
        public int GetAttributeValue(Attribute attribute)
        {
            if (CharacterManager.CurrentCharacter == null)
                return 0;

            var @char = CharacterManager.CurrentCharacter;
            var value = GetAttributeValueFromItems(attribute, @char.Weapons.GetItems());
            value += GetAttributeValueFromItems(attribute, @char.Skills.GetItems());
            value += GetAttributeValueFromItems(attribute, @char.Costumes.GetItems());

            return value;
        }

        /// <summary>
        /// Gets the total attribute rate for the current character
        /// </summary>
        /// <param name="attribute">The attribute to retrieve</param>
        /// <returns></returns>
        public float GetAttributeRate(Attribute attribute)
        {
            if (CharacterManager.CurrentCharacter == null)
                return 0;

            var @char = CharacterManager.CurrentCharacter;
            var value = GetAttributeRateFromItems(attribute, @char.Weapons.GetItems());
            value += GetAttributeRateFromItems(attribute, @char.Skills.GetItems());
            value += GetAttributeRateFromItems(attribute, @char.Costumes.GetItems());

            return value;
        }

        /// <summary>
        /// Sends a message to the game master console
        /// </summary>
        /// <param name="message">The message to send</param>
        public void SendConsoleMessage(string message)
        {
            var color = message.StartsWith("{CB-") ? message.Substring(0, message.IndexOf('}') + 1) : "";

            foreach (var line in message.Split('\n'))
            {
                var text = line.TrimEnd();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                Session?.SendAsync(new SAdminActionAckMessage
                {
                    Result = 0,
                    Message = text.StartsWith(color) ? text : color + text
                });
            }
        }

        /// <summary>
        /// Sends a notice message
        /// </summary>
        /// <param name="message">The message to send</param>
        public void SendNotice(string message)
        {
            Session?.SendAsync(new SNoticeMessageAckMessage(message));
        }

        /// <summary>
        /// Applies PEN/AP changes made directly in the database
        /// </summary>
        internal void SyncCurrency(IDbConnection db)
        {
            var dto = db.Get(new PlayerDto { Id = (int)Account.Id });
            if (dto == null)
                return;

            var dbPen = (uint)dto.PEN;
            var dbAp = (uint)dto.AP;
            if (dbPen == _syncedPen && dbAp == _syncedAp)
                return;

            _pen = (uint)Math.Max(0L, (long)_pen + dbPen - _syncedPen);
            _ap = (uint)Math.Max(0L, (long)_ap + dbAp - _syncedAp);
            _syncedPen = dbPen;
            _syncedAp = dbAp;

            Session?.SendAsync(new SRefreshCashInfoAckMessage(_pen, _ap));
        }

        /// <summary>
        /// Saves all pending changes to the database
        /// </summary>
        public void Save()
        {
            using (var db = GameDatabase.Open())
            {
                if (Config.Instance.CurrencySyncInterval > TimeSpan.Zero)
                    SyncCurrency(db);

                if (NeedsToSave)
                {
                    db.Update(new PlayerDto
                    {
                        Id = (int)Account.Id,
                        TutorialState = TutorialState,
                        Level = Level,
                        TotalExperience = (int)TotalExperience,
                        PEN = (int)PEN,
                        AP = (int)AP,
                        Coins1 = (int)Coins1,
                        Coins2 = (int)Coins2,
                        CurrentCharacterSlot = CharacterManager.CurrentSlot,
                        TotalMatches = (int)TotalMatches,
                        TotalWins = (int)TotalWins,
                        TotalLosses = (int)TotalLosses,
                        TotalKills = (int)TotalKills,
                        TotalDeaths = (int)TotalDeaths
                    });
                    NeedsToSave = false;
                    _syncedPen = PEN;
                    _syncedAp = AP;
                }

                stats.Save(db);
                Settings.Save(db);
                Inventory.Save(db);
                CharacterManager.Save(db);
                LicenseManager.Save(db);
                DenyManager.Save(db);
                Mailbox.Save(db);
            }
        }

        /// <summary>
        /// Disconnects the player
        /// </summary>
        public void Disconnect()
        {
            Session?.Dispose();
        }

        private static int GetAttributeValueFromItems(Attribute attribute, IEnumerable<PlayerItem> items)
        {
            return items.Where(item => item != null)
                .Select(item => item.GetItemEffect())
                .Where(effect => effect != null)
                .SelectMany(effect => effect.Attributes)
                .Where(attrib => attrib.Attribute == attribute)
                .Sum(attrib => attrib.Value);
        }

        private static float GetAttributeRateFromItems(Attribute attribute, IEnumerable<PlayerItem> items)
        {
            return items.Where(item => item != null)
                .Select(item => item.GetItemEffect())
                .Where(effect => effect != null)
                .SelectMany(effect => effect.Attributes)
                .Where(attrib => attrib.Attribute == attribute)
                .Sum(attrib => attrib.Rate);
        }
    }
}
