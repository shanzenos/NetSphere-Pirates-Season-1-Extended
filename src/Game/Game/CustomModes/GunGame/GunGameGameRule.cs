using System;
using System.IO;
using System.Linq;
using Netsphere.Game.CustomModes.Bots;
using Netsphere.Game.GameRules;
using Newtonsoft.Json;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes.GunGame
{
    internal class GunGameMode : CustomGameMode
    {
        public override GameRule Rule => (GameRule)11;
        public override string Name => "Gun Game";
        public override GameRule BaseRule => GameRule.BattleRoyal;

        // One advance per weapon tier, the last one being the game winning kill
        public override ushort? ScoreLimit(byte itemLimit) => (ushort)GunGameConfig.Instance.TiersFor(itemLimit).Length;

        public override void LoadConfig()
        {
            _ = GunGameConfig.Instance;
        }

        public override GameRuleBase CreateGameRule(Room room)
        {
            return new GunGameGameRule(room, Rule);
        }
    }

    internal class GunGameConfig
    {
        private static readonly Lazy<GunGameConfig> s_instance = new Lazy<GunGameConfig>(
            () => CustomModeConfig.Load<GunGameConfig>("gungame.json", c =>
                c.Tiers != null && c.Tiers.Length > 0 &&
                c.SwordTiers != null && c.SwordTiers.Length > 0));

        public static GunGameConfig Instance => s_instance.Value;

        // Default weapon item ids in progression order
        // Configurable in the server config file
        [JsonProperty("tiers")]
        public uint[] Tiers { get; set; } = {
            2010001, 2010002, 2010004, 2010006, 2010007, 2010008,
            2020001, 2020002, 2030001, 2040001, 2050001, 2000001
        };

        // Secondary weapon item id given to every player, kills made with it derank the victim by 1 tier
        // Configurable in the server config file
        [JsonProperty("demotion_weapon")]
        public uint DemotionWeapon { get; set; } = 2000005;

        // Attack attribute reported when a kill is made with the demotion weapon
        [JsonProperty("demotion_attack_attribute")]
        public byte DemotionAttackAttribute { get; set; } = (byte)AttackAttribute.AssassinClaw;

        // Skill item id given to every player for the match
        // Configurable in the server config file
        [JsonProperty("skill")]
        public uint Skill { get; set; } = 3000002;

        // Room equip limit value for "Swords" rooms, these use the sword settings below
        [JsonProperty("sword_equip_limit")]
        public byte SwordEquipLimit { get; set; } = 3;

        // Default melee item ids in progression order for sword rooms
        // Configurable in the server config file
        [JsonProperty("sword_tiers")]
        public uint[] SwordTiers { get; set; } = {
            2000010, 2000002, 2000001, 2000003
        };

        // Secondary weapon item id for sword rooms, kills made with it derank the victim by 1 tier
        // Configurable in the server config file
        [JsonProperty("sword_demotion_weapon")]
        public uint SwordDemotionWeapon { get; set; } = 2000005;

        // Attack attribute reported when a kill is made with the sword room demotion weapon
        [JsonProperty("sword_demotion_attack_attribute")]
        public byte SwordDemotionAttackAttribute { get; set; } = (byte)AttackAttribute.AssassinClaw;

        public bool IsSwordRoom(byte itemLimit) => itemLimit == SwordEquipLimit;

        public uint[] TiersFor(byte itemLimit) => IsSwordRoom(itemLimit) ? SwordTiers : Tiers;

        public uint DemotionWeaponFor(byte itemLimit) => IsSwordRoom(itemLimit) ? SwordDemotionWeapon : DemotionWeapon;

        public byte DemotionAttackAttributeFor(byte itemLimit) =>
            IsSwordRoom(itemLimit) ? SwordDemotionAttackAttribute : DemotionAttackAttribute;
    }

    internal class GunGameGameRule : GameRuleBase
    {
        private const uint PlayersNeededToStart = 2;

        public override GameRule GameRule { get; }
        public override Briefing Briefing { get; }

        private uint ScoreToWin => (uint)GunGameConfig.Instance.TiersFor(Room.Options.ItemLimit).Length;

        public GunGameGameRule(Room room, GameRule rule)
            : base(room)
        {
            GameRule = rule;
            Briefing = new GunGameBriefing(this);

            StateMachine.Configure(GameRuleState.Waiting)
                .PermitIf(GameRuleStateTrigger.StartGame, GameRuleState.Neutral, CanStartGame);

            StateMachine.Configure(GameRuleState.Neutral)
                .SubstateOf(GameRuleState.Playing)
                .Permit(GameRuleStateTrigger.StartResult, GameRuleState.EnteringResult);

            StateMachine.Configure(GameRuleState.EnteringResult)
                .SubstateOf(GameRuleState.Playing)
                .Permit(GameRuleStateTrigger.StartResult, GameRuleState.Result);

            StateMachine.Configure(GameRuleState.Result)
                .SubstateOf(GameRuleState.Playing)
                .Permit(GameRuleStateTrigger.EndGame, GameRuleState.Waiting);
        }

        public override void Initialize()
        {
            Room.TeamManager.Add(Team.Alpha, (uint)Room.Options.MatchKey.PlayerLimit, (uint)Room.Options.MatchKey.SpectatorLimit);
            Room.TeamManager.Add(Team.Beta, (uint)Room.Options.MatchKey.PlayerLimit, (uint)Room.Options.MatchKey.SpectatorLimit);

            base.Initialize();

            Room.BroadcastBriefing();
        }

        public override void PlayerJoining(object room, RoomPlayerEventArgs e)
        {
            base.PlayerJoining(room, e);

            //The briefing carries the Gun Game config, it gets sent while the player is in the waiting lobby
            Room.SendBriefing(e.Player);
        }

        public override void Cleanup()
        {
            Room.TeamManager.Remove(Team.Alpha);
            Room.TeamManager.Remove(Team.Beta);

            base.Cleanup();
        }

        public override void Update(TimeSpan delta)
        {
            base.Update(delta);

            var teamMgr = Room.TeamManager;

            if (StateMachine.IsInState(GameRuleState.Playing) &&
                !StateMachine.IsInState(GameRuleState.EnteringResult) &&
                !StateMachine.IsInState(GameRuleState.Result) &&
                RoundTime >= TimeSpan.FromSeconds(5)) // Let the round run for at least 5 seconds to avoid a StartResult race on game start
            {
                if (StateMachine.IsInState(GameRuleState.Neutral))
                {
                    if (!Room.Options.IsFriendly && (teamMgr.PlayersPlaying.Count() < PlayersNeededToStart))
                        StateMachine.Fire(GameRuleStateTrigger.StartResult);

                    if (teamMgr.PlayersPlaying.Any(plr => plr.RoomInfo.Stats.TotalScore >= ScoreToWin))
                        StateMachine.Fire(GameRuleStateTrigger.StartResult);

                    var roundTimeLimit = TimeSpan.FromMilliseconds(Room.Options.TimeLimit.TotalMilliseconds);
                    if (RoundTime >= roundTimeLimit)
                        StateMachine.Fire(GameRuleStateTrigger.StartResult);
                }
            }
        }

        public override PlayerRecord GetPlayerRecord(Player plr)
        {
            return new GunGamePlayerRecord(plr);
        }

        public override void OnScoreKill(Player killer, Player assist, Player target, AttackAttribute attackAttribute)
        {
            base.OnScoreKill(killer, assist, target, attackAttribute);

            if ((byte)attackAttribute == GunGameConfig.Instance.DemotionAttackAttributeFor(Room.Options.ItemLimit))
            {
                if (target != null)
                    GetRecord(target).Demote();
            }
            else
            {
                GetRecord(killer).Promote();
            }

            // Clients take every player's tier from the briefing score
            Room.BroadcastBriefing();
        }

        private bool CanStartGame()
        {
            if (!StateMachine.IsInState(GameRuleState.Waiting))
                return false;
            if (Room.Options.IsFriendly)
                return true;
            var countReady = Room.TeamManager.Values.Sum(team => team.Values.Count(plr => plr.RoomInfo.IsReady));
            if (countReady < (PlayersNeededToStart - 1)) // Sum doesn't include master so decrease players needed by 1
                return false;
            return true;
        }

        private static GunGamePlayerRecord GetRecord(Player plr)
        {
            return (GunGamePlayerRecord)plr.RoomInfo.Stats;
        }
    }

    internal class GunGameBriefing : TrailerBriefing
    {
        public GunGameBriefing(GameRuleBase gameRule)
            : base(gameRule)
        { }

        protected override uint TrailerMagic => 0x31544747;

        // The config, so clients equip the same weapons the server scores:
        // u32 tier count, tier item ids, demotion weapon, demotion attack attribute, skill
        // Sword rooms get the sword tiers and sword demotion weapon instead
        protected override void WriteTrailer(BinaryWriter w)
        {
            var config = GunGameConfig.Instance;
            var itemLimit = GameRule.Room.Options.ItemLimit;
            var tiers = config.TiersFor(itemLimit);
            w.Write((uint)tiers.Length);
            foreach (var item in tiers)
                w.Write(item);
            w.Write(config.DemotionWeaponFor(itemLimit));
            w.Write((uint)config.DemotionAttackAttributeFor(itemLimit));
            w.Write(config.Skill);
        }

        // Bots play with their tier weapon, the demotion weapon and the mode's skill, their own loadout stays untouched
        protected override BotLoadout BotKit(Player bot)
        {
            var config = GunGameConfig.Instance;
            var itemLimit = GameRule.Room.Options.ItemLimit;
            var tiers = config.TiersFor(itemLimit);
            var tier = (int)((bot.RoomInfo.Stats as GunGamePlayerRecord)?.Tier ?? 0);
            if (tier >= tiers.Length)
                tier = tiers.Length - 1;

            return new BotLoadout
            {
                Costumes = bot.Loadout.Costumes,
                Weapons = new[] { tiers[tier], config.DemotionWeaponFor(itemLimit), 0u },
                Skill = config.Skill
            };
        }
    }

    internal class GunGamePlayerRecord : PlayerRecord
    {
        // Weapon tiers = score
        public uint Tier { get; private set; }

        public override uint TotalScore => Tier;

        public GunGamePlayerRecord(Player plr)
            : base(plr)
        { }

        public void Promote()
        {
            Tier++;
        }

        public void Demote()
        {
            if (Tier > 0)
                Tier--;
        }

        public override void Serialize(BinaryWriter w, bool isResult)
        {
            base.Serialize(w, isResult);

            w.Write(Kills);
            w.Write(KillAssists);
            w.Write(0u);
            w.Write(0u);
            for (var i = 0; i < 7; i++)
                w.Write(0);
        }

        public override void Reset()
        {
            base.Reset();

            Tier = 0;
        }

        public override uint GetExpGain(out uint bonusExp)
        {
            base.GetExpGain(out bonusExp);

            var config = Config.Instance.Game.BRExpRates;
            var place = 1;

            var plrs = Player.Room.TeamManager.Players
                .Where(plr => plr.RoomInfo.State == PlayerState.Waiting &&
                    plr.RoomInfo.Mode == PlayerGameMode.Normal)
                .ToArray();

            foreach (var plr in plrs.OrderByDescending(plr => plr.RoomInfo.Stats.TotalScore))
            {
                if (plr == Player)
                    break;

                place++;
                if (place > 3)
                    break;
            }

            var rankingBonus = 0f;
            switch (place)
            {
                case 1:
                    rankingBonus = config.FirstPlaceBonus;
                    break;

                case 2:
                    rankingBonus = config.SecondPlaceBonus;
                    break;

                case 3:
                    rankingBonus = config.ThirdPlaceBonus;
                    break;
            }

            return (uint)(TotalScore * config.ScoreFactor +
                rankingBonus +
                plrs.Length * config.PlayerCountFactor +
                Player.RoomInfo.PlayTime.TotalMinutes * config.ExpPerMin);
        }
    }
}
