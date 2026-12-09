using System;
using System.Collections.Generic;
using System.Linq;
using Netsphere.Game.GameRules;
using NLog;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes
{
    // This is for cataloging custom gamemodes run as .dll plugins from the client with the S4ModEXFramework installed
    internal abstract class CustomGameMode
    {
        //Uses ID's 11-15 for new custom gamemodes
        public abstract GameRule Rule { get; }

        public abstract string Name { get; }

        //Client rule the mode runs as baseline, also uses map pool from the mode
        public abstract GameRule BaseRule { get; }

        public abstract GameRuleBase CreateGameRule(Room room);

        //Score limit for rooms of this mode with the given equip limit, or null to keep the one the room creator chose.
        public virtual ushort? ScoreLimit(byte itemLimit) => null;

        //Loads the mode's config file at server start
        public virtual void LoadConfig()
        { }
    }

    internal static class CustomGameModes
    {
        public const uint FirstRule = 11;
        public const uint LastRule = 15;

        //Set by the framework on the channel id of CChannelEnterReq, bits 16-20 list the installed modes
        private const uint ClientFlag = 0x80000000;

        private static readonly Logger Logger = LogManager.GetLogger("CustomGameModes");
        private static readonly IReadOnlyDictionary<GameRule, CustomGameMode> s_modes = Discover();

        public static IEnumerable<CustomGameMode> All => s_modes.Values;

        public static CustomGameMode Get(GameRule rule)
        {
            return s_modes.TryGetValue(rule, out var mode) ? mode : null;
        }

        public static bool IsCustom(GameRule rule)
        {
            return (uint)rule >= FirstRule && (uint)rule <= LastRule;
        }

        // Custom mode rooms are only usable by clients that have the mode's plugin
        public static bool ClientSupports(uint clientModes, GameRule rule)
        {
            return !IsCustom(rule) || (clientModes & (1u << (int)((uint)rule - FirstRule))) != 0;
        }

        public static ushort ScoreLimit(GameRule rule, byte itemLimit, ushort requested)
        {
            return Get(rule)?.ScoreLimit(itemLimit) ?? requested;
        }

        public static uint ParseChannelEnter(uint raw, out uint clientModes)
        {
            if ((raw & ClientFlag) == 0)
            {
                clientModes = 0;
                return raw;
            }

            clientModes = (raw >> 16) & 0x1F;
            return raw & 0xFFFF;
        }

        private static IReadOnlyDictionary<GameRule, CustomGameMode> Discover()
        {
            var modes = new Dictionary<GameRule, CustomGameMode>();
            var types = typeof(CustomGameMode).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(CustomGameMode).IsAssignableFrom(t));

            foreach (var type in types)
            {
                CustomGameMode mode;
                try
                {
                    mode = (CustomGameMode)Activator.CreateInstance(type);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"Failed to create custom game mode {type.Name}");
                    continue;
                }

                if (!IsCustom(mode.Rule))
                {
                    Logger.Error($"Custom game mode {mode.Name}: rule {(uint)mode.Rule} is outside {FirstRule}-{LastRule}");
                    continue;
                }

                if (modes.TryGetValue(mode.Rule, out var other))
                {
                    Logger.Error($"Custom game mode {mode.Name}: rule {(uint)mode.Rule} is already used by {other.Name}");
                    continue;
                }

                try
                {
                    mode.LoadConfig();
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"Failed to load config for custom game mode {mode.Name}");
                }

                modes.Add(mode.Rule, mode);
                Logger.Info($"Custom game mode {mode.Name} registered as rule {(uint)mode.Rule} (runs as {mode.BaseRule})");
            }

            //Create default plugin_list.json
            try
            {
                PluginList.Build();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to load plugin_list.json");
            }

            //Create default bots.json
            try
            {
                _ = Bots.BotConfig.Instance;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to load bots.json");
            }

            return modes;
        }
    }
}
