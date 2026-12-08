using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Netsphere.Resource;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes.Bots
{
    // How a bot fights with a melee weapon, picked from the weapon's script so skins share their base weapon's style
    internal static class BotMeleeStyle
    {
        public const byte Unknown = 0;
        public const byte Plasma = 1;
        public const byte Counter = 2;
        public const byte Bat = 3;
        public const byte Twin = 4;
        public const byte Vital = 5;
        public const byte Spy = 6;

        private static readonly NLog.ILogger Logger = NLog.LogManager.GetLogger("CustomGameModes");
        private static readonly Lazy<Dictionary<uint, byte>> s_scripts = new Lazy<Dictionary<uint, byte>>(LoadScripts);

        private static readonly Dictionary<string, byte> Names =
            new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase)
            {
                ["plasma"] = Plasma, ["counter"] = Counter, ["bat"] = Bat,
                ["twin"] = Twin, ["vital"] = Vital, ["spy"] = Spy
            };

        private static readonly Dictionary<string, byte> Scripts =
            new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase)
            {
                ["PlasmaSword"] = Plasma, ["CounterSword"] = Counter, ["BatSword"] = Bat,
                ["DoubleSword"] = Twin, ["AssassinClaw"] = Vital, ["SpyDagger"] = Spy
            };

        public static byte Resolve(uint item, ItemInfoWeapon info)
        {
            if (item == 0)
                return Unknown;

            // Overrides ignore the weapon's script
            var overrides = BotConfig.Instance.MeleeOverrides;
            if (overrides != null && overrides.TryGetValue(item, out var name))
            {
                if (name != null && Names.TryGetValue(name.Trim(), out var style))
                    return style;
                Logger.Warn($"bots.json: melee override '{name}' for item {item} is not a known style");
            }

            if (s_scripts.Value.TryGetValue(item, out var scripted))
                return scripted;

            switch (info?.Type ?? 0xFF)
            {
                case 0: return Plasma;
                case 1: return Counter;
                case 13: return Bat;
                case 20: return Vital;
                case 24: return Spy;
                case 26: return Twin;
                default: return Unknown;
            }
        }

        // Item id to style from the weapon script list, items of other melee scripts are Unknown
        private static Dictionary<uint, byte> LoadScripts()
        {
            var map = new Dictionary<uint, byte>();
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "xml", "weapon_lua.x7");
            try
            {
                if (!File.Exists(path))
                {
                    Logger.Warn($"{path} not found, bot melee styles use the weapon type");
                    return map;
                }

                foreach (var e in XDocument.Load(path).Descendants("lua_func"))
                {
                    if (!string.Equals((string)e.Attribute("state"), "normal", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var ani = (string)e.Attribute("ani") ?? "";
                    if (!ani.StartsWith("NormalState_", StringComparison.OrdinalIgnoreCase) ||
                        !uint.TryParse((string)e.Attribute("item_key"), out var item))
                        continue;

                    Scripts.TryGetValue(ani.Substring("NormalState_".Length), out var style);
                    map[item] = style;
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"Failed to read {path}, bot melee styles use the weapon type");
            }

            return map;
        }
    }
}
