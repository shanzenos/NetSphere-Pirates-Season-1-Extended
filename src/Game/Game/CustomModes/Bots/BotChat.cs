using System;
using System.Collections.Generic;
using System.Linq;
using Netsphere.Network.Message.GameRule;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes.Bots
{
    // Bots talk in room chat, clients show the event chat message as a line from the bot
    internal class BotChat
    {
        private static readonly Random Rng = new Random();

        private readonly Room _room;
        private readonly List<Line> _queue = new List<Line>();
        private TimeSpan _time;
        private TimeSpan _nextLobbyLine;

        public BotChat(Room room)
        {
            _room = room;
            ScheduleLobbyLine();
        }

        private static BotChatConfig Config => BotConfig.Instance.Chat;

        public void Update(TimeSpan delta)
        {
            _time += delta;
            if (Config == null || !Config.Enabled)
                return;

            if (_room.GameRuleManager.GameRule?.StateMachine.IsInState(GameRuleState.Waiting) == true &&
                _time >= _nextLobbyLine)
            {
                var bots = Bots();
                if (bots.Length > 0)
                    Say(bots[Rng.Next(bots.Length)], Config.Lobby, TimeSpan.Zero);
                ScheduleLobbyLine();
            }

            Line[] due;
            lock (_queue)
            {
                due = _queue.Where(l => l.At <= _time).ToArray();
                _queue.RemoveAll(l => l.At <= _time);
            }

            foreach (var line in due)
            {
                if (line.Bot.Room != _room)
                    continue;

                _room.Broadcast(new SEventMessageAckMessage(GameEventMessage.ChatMessage,
                    line.Bot.Account.Id, 0, 0, line.Text));
            }
        }

        public void OnTransition(GameRuleState source, GameRuleState destination)
        {
            if (Config == null || !Config.Enabled)
                return;

            if (source == GameRuleState.Waiting && destination == GameRuleState.Playing)
                Reply(Config.MatchStart);
            else if (destination == GameRuleState.Result)
                Reply(Config.MatchEnd);
            else if (destination == GameRuleState.Waiting)
                ScheduleLobbyLine();
        }

        private void Reply(string[] phrases)
        {
            var bots = Bots();
            if (bots.Length == 0 || Rng.Next(100) >= Config.ReplyChance)
                return;

            Say(bots[Rng.Next(bots.Length)], phrases, TimeSpan.FromSeconds(1 + Rng.NextDouble() * 3));
        }

        private void Say(Player bot, string[] phrases, TimeSpan delay)
        {
            if (phrases == null || phrases.Length == 0)
                return;

            lock (_queue)
                _queue.Add(new Line(_time + delay, bot, phrases[Rng.Next(phrases.Length)]));
        }

        private Player[] Bots()
        {
            return _room.Players.Values.Where(p => p.IsBot).ToArray();
        }

        private void ScheduleLobbyLine()
        {
            var min = Math.Max(1, Config?.LobbyIntervalMin ?? 120);
            var max = Math.Max(min, Config?.LobbyIntervalMax ?? 300);
            _nextLobbyLine = _time + TimeSpan.FromSeconds(min + Rng.NextDouble() * (max - min));
        }

        private class Line
        {
            public Line(TimeSpan at, Player bot, string text)
            {
                At = at;
                Bot = bot;
                Text = text;
            }

            public TimeSpan At { get; }
            public Player Bot { get; }
            public string Text { get; }
        }
    }
}
