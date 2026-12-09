using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Netsphere.Network;
using Netsphere.Resource;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes.Bots
{
    // Weapon lookups for bot loadouts
    internal static class BotWeapons
    {
        private static readonly NLog.ILogger Logger = NLog.LogManager.GetLogger("CustomGameModes");
        private static readonly HashSet<uint> s_warned = new HashSet<uint>();

        // Plasma Sword, Storm Bat, Counter Sword
        private static readonly uint[] MeleeFallback = { 2000001, 2000003, 2000002 };

        // Submachine Gun, Semi-Rifle, Revolver
        private static readonly uint[] GunFallback = { 2010001, 2010004, 2010002 };

        // Names of the default pool weapons, matched even when the server has no english name for them
        private static readonly Dictionary<uint, string> KnownNames = new Dictionary<uint, string>
        {
            [2000001] = "plasma_sword",
            [2000002] = "counter_sword",
            [2000003] = "storm_bat",
            [2000005] = "vital_shock",
            [2000010] = "twin_blade",
            [2000006] = "spy_dagger",
            [2000011] = "bloody_spy_dagger",
            [2010001] = "submachine_gun",
            [2010002] = "revolver",
            [2010004] = "semi_rifle",
            [2020001] = "heavy_machine_gun",
            [2030001] = "rail_gun",
            [2040001] = "sentry_gun",
            [2040002] = "sentiforce",
            [2040003] = "sentry_nell",
            [2050001] = "mine_gun",
            [2060002] = "mind_shock",
            [2010015] = "homing_rifle",
            [2010018] = "spark_rifle",
            [2050002] = "earth_bomber",
            [2050003] = "lightning_bomber"
        };

        private static bool s_checked;

        public static bool Exists(uint item)
        {
            return item != 0 && GameServer.Instance.ResourceCache.GetItems().ContainsKey(item);
        }

        // Weapon type sent to the client; items listed without weapon stats are typed by sub category
        public static byte TypeOf(uint item, ItemInfoWeapon info)
        {
            if (info == null)
                return 0xFF;
            if (info.RateOfFire != 0 || info.Power != 0)
                return info.Type;

            switch (item / 10000 % 100)
            {
                case 0: return 0xFF;
                case 1: return 2;
                case 2: return 5;
                case 3: return 6;
                case 5: return 29;
                default: return 0xFE;
            }
        }

        // Melee weapons share the first weapon sub category
        public static bool IsMelee(uint item)
        {
            return item != 0 && item / 1000000 == 2 && item / 10000 % 100 == 0;
        }

        // Items the server does not know or that are disallowed are swapped for a random basic weapon of the same kind
        public static uint Resolve(uint item, Random rng)
        {
            var exists = Exists(item);
            if (item == 0 || (exists && Allowed(item)))
                return item;

            var pool = IsMelee(item) ? MeleeFallback : GunFallback;
            var start = rng.Next(pool.Length);
            var replacement = 0u;
            for (var i = 0; i < pool.Length && replacement == 0; i++)
            {
                var candidate = pool[(start + i) % pool.Length];
                if (Exists(candidate) && Allowed(candidate))
                    replacement = candidate;
            }

            lock (s_warned)
            {
                if (s_warned.Add(item))
                    Logger.Warn($"bots.json: weapon {item} {(exists ? "is not allowed" : "does not exist")}, bots use a random {(IsMelee(item) ? "melee" : "gun")} instead");
            }

            return replacement;
        }

        // Weapons switched off in allowed_weapons by name or item id
        public static bool Allowed(uint item)
        {
            var allowed = BotConfig.Instance.AllowedWeapons;
            if (item == 0 || allowed == null)
                return true;

            if (!s_checked)
                CheckNames(allowed);

            var keys = KeysOf(item);
            foreach (var pair in allowed)
            {
                if (!pair.Value && keys.Contains(Normalize(pair.Key)))
                    return false;
            }

            return true;
        }

        private static HashSet<string> KeysOf(uint item)
        {
            var keys = new HashSet<string> { item.ToString() };
            if (KnownNames.TryGetValue(item, out var known))
                keys.Add(known);
            if (GameServer.Instance.ResourceCache.GetItems().TryGetValue(item, out var info) && !string.IsNullOrEmpty(info.Name))
                keys.Add(Normalize(info.Name));
            return keys;
        }

        private static string Normalize(string name)
        {
            return Regex.Replace((name ?? "").ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        }

        // Disabled item names that match no item are reported once
        private static void CheckNames(Dictionary<string, bool> allowed)
        {
            s_checked = true;
            var all = new HashSet<string>();
            foreach (var item in GameServer.Instance.ResourceCache.GetItems().Keys)
                all.UnionWith(KeysOf(item));
            all.UnionWith(KnownNames.Values);

            foreach (var pair in allowed)
            {
                if (!pair.Value && !all.Contains(Normalize(pair.Key)))
                    Logger.Warn($"bots.json: allowed_weapons entry '{pair.Key}' does not match any weapon");
            }
        }
    }
}
