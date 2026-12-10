using System.Collections.Generic;
using System.IO;
using System.Linq;
using Netsphere.Game.CustomModes.Bots;
using Netsphere.Game.GameRules;
using Netsphere.Game.Systems;
using Netsphere.Network;
using Netsphere.Resource;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game
{
    internal class Briefing
    {
        public GameRuleBase GameRule { get; }

        public Briefing(GameRuleBase gameRule)
        {
            GameRule = gameRule;
        }

        protected virtual PlayerTeam GetWinnerTeam()
        {
            var teamMgr = GameRule.Room.TeamManager;
            var max = teamMgr.Values.Max(t => t.Score);
            var teams = teamMgr.Values.Where(t => t.Score == max).ToArray();

            if (teams.Length > 1)
            {
                var scores = new Dictionary<Team, uint>();
                foreach (var team in teams)
                {
                    var score = team.PlayersPlaying.Sum(plr => plr.RoomInfo.Stats.TotalScore);
                    scores.Add(team.Team, (uint)score);
                }

                max = scores.Values.Max();
                teams = teamMgr.Values.Where(t => scores[t.Team] == max).ToArray();
            }

            return teams[0];
        }

        protected virtual void WriteData(BinaryWriter w, bool isResult)
        {
            var teamMgr = GameRule.Room.TeamManager;
            var players = teamMgr.Players.ToArray();
            var spectators = teamMgr.Spectators.ToArray();

            w.Write((uint)GetWinnerTeam().Team);
            w.Write(teamMgr.Count);
            w.Write(players.Length);
            w.Write(spectators.Length);

            foreach (var team in teamMgr.Values)
            {
                w.WriteEnum(team.Team);

                if (GameRule.GameRule == Netsphere.GameRule.Arcade)
                w.Write((uint)0);

                w.Write(team.Score);
            }

            foreach (var plr in players)
                plr.RoomInfo.Stats.Serialize(w, isResult);

            foreach (var plr in spectators)
            {
                w.Write(plr.Account.Id);
                w.Write((ulong)0);
            }
        }

        private const uint BotLoadoutMagic = 0x334C4253; //SBL3

        public byte[] ToArray(bool isResult)
        {
            using (var w = new BinaryWriter(new MemoryStream()))
            {
                WriteData(w, isResult);
                WriteBotLoadouts(w);
                return w.ToArray();
            }
        }

        // The loadout a bot plays with in this mode
        protected virtual BotLoadout BotKit(Player bot)
        {
            return bot.Loadout;
        }

        // Bot loadouts go last so the bot plugin can read them from the end of the packet in any mode
        // Each weapon's type and melee style are sent along so the client knows how to use it, then the costumes by slot
        private void WriteBotLoadouts(BinaryWriter w)
        {
            var bots = GameRule.Room.TeamManager.Players
                .Where(plr => plr.IsBot && plr.Loadout != null)
                .ToArray();
            if (bots.Length == 0)
                return;

            var items = GameServer.Instance.ResourceCache.GetItems();
            var start = w.BaseStream.Position;
            w.Write((uint)bots.Length);
            foreach (var bot in bots)
            {
                var kit = BotKit(bot) ?? bot.Loadout;
                var weapons = kit.Weapons ?? new uint[0];
                w.Write(bot.Account.Id);
                for (var i = 0; i < 3; ++i)
                    w.Write(i < weapons.Length ? weapons[i] : 0u);
                w.Write(kit.Skill);
                var infos = new ItemInfoWeapon[3];
                for (var i = 0; i < 3; ++i)
                {
                    infos[i] = i < weapons.Length && weapons[i] != 0
                        ? items.GetValueOrDefault(weapons[i]) as ItemInfoWeapon
                        : null;
                    w.Write(BotWeapons.TypeOf(weapons[i], infos[i]));
                }
                w.Write((byte)0);
                for (var i = 0; i < 3; ++i)
                    w.Write(BotMeleeStyle.Resolve(i < weapons.Length ? weapons[i] : 0u, BotWeapons.TypeOf(i < weapons.Length ? weapons[i] : 0u, infos[i])));
                w.Write((byte)0);
                var costumes = bot.Loadout.Costumes ?? new uint[0];
                for (var i = 0; i < 7; ++i)
                    w.Write(i < costumes.Length ? costumes[i] : 0u);
            }
            w.Write(BotLoadoutMagic);
            w.Write((uint)(w.BaseStream.Position - start + 4));
        }
    }
}
