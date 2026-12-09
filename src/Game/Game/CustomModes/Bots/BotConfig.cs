using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes.Bots
{
    // JSON settings for bot matches "data\custom\bots\bots.json"
    internal class BotConfig
    {
        private static readonly Lazy<BotConfig> s_instance = new Lazy<BotConfig>(
            () => CustomModeConfig.Load<BotConfig>("bots.json", c =>
                c.Presets != null && c.Presets.Length > 0 &&
                c.WeaponPools != null && c.WeaponPools.Length == 3,
                System.IO.Path.Combine(CustomModeConfig.RootDirectory, "bots")));

        private static readonly Random Rng = new Random();
        private const int BotIdBase = 1_900_000_000;
        private static int s_botSeq;

        public static BotConfig Instance => s_instance.Value;

        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        // Rooms with this text in their name get bots, an empty value gives every room of the rules below bots
        [JsonProperty("room_tag")]
        public string RoomTag { get; set; } = "[bots]";

        [JsonProperty("rules")]
        public GameRule[] Rules { get; set; } =
        {
            GameRule.Deathmatch, GameRule.BattleRoyal, GameRule.Chaser, GameRule.Touchdown
        };

        // A new bot takes a random preset that is not in the room yet, extra bots reuse one with a number
        // Empty costumes use the client default, empty weapons are picked from the pools below
        [JsonProperty("presets")]
        public BotPreset[] Presets { get; set; } =
        {
            new BotPreset { Nickname = "Bot Alpha" },
            new BotPreset { Nickname = "Bot Bravo" },
            new BotPreset { Nickname = "Bot Charlie" },
            new BotPreset { Nickname = "Bot Delta", Female = true },
            new BotPreset { Nickname = "Bot Echo", Female = true },
            new BotPreset { Nickname = "Bot Foxtrot" },
            new BotPreset { Nickname = "Bot Golf" },
            new BotPreset { Nickname = "Bot Hotel" },
            new BotPreset { Nickname = "Bot India", Female = true },
            new BotPreset { Nickname = "Bot Juliet", Female = true },
            new BotPreset { Nickname = "Bot Kilo" },
            new BotPreset { Nickname = "Bot Lima", Female = true },
            new BotPreset { Nickname = "Bot Mike" },
            new BotPreset { Nickname = "Bot November", Female = true },
            new BotPreset { Nickname = "Bot Oscar" },
            new BotPreset { Nickname = "Bot Sierra", Female = true }
        };

        // Item ids a random loadout picks from, one list per weapon slot
        //A melee weapon in another slot is moved to slot 1 when slot 1 has none

        // Missing or disabled melee itemids randomly choose: plasma sword, bat or counter sword
        // Missing or disabled gun itemids randomly choose: submachine gun, semi-rifle or revolver
        [JsonProperty("weapon_pools")]
        public uint[][] WeaponPools { get; set; } =
        {
            new uint[] { 2000001, 2000002, 2000003, 2000001, 2000002, 2000003, 2000006, 2000011, 2000010, 2000010 },
            new uint[] { 2010001, 2010002, 2010004, 2020001, 2030001, 2010015, 2010018, 2050002, 2050003, 2050001,
                         2010001, 2010002, 2010004, 2020001, 2030001, 2010015, 2010018, 2050002, 2050003, 2050001,
                         2040001, 2040002, 2040003, 2060002 },
            new uint[] { 2000005 }
        };

        //Weapon banlist override
        // false removes the weapon from the pools and the missing weapon fallback
        [JsonProperty("allowed_weapons")]
        public Dictionary<string, bool> AllowedWeapons { get; set; } = new Dictionary<string, bool>
        {
            ["plasma_sword"] = true,
            ["counter_sword"] = true,
            ["storm_bat"] = true,
            ["vital_shock"] = true,
            ["twin_blade"] = true,
            ["spy_dagger"] = true,
            ["bloody_spy_dagger"] = true,
            ["submachine_gun"] = true,
            ["revolver"] = true,
            ["semi_rifle"] = true,
            ["heavy_machine_gun"] = true,
            ["rail_gun"] = true,
            ["sentry_gun"] = true,
            ["sentiforce"] = true,
            ["sentry_nell"] = true,
            ["mine_gun"] = true,
            ["mind_shock"] = true,
            ["homing_rifle"] = true,
            ["spark_rifle"] = true,
            ["earth_bomber"] = true,
            ["lightning_bomber"] = true
        };

        // Melee fighting style override for specific item ids, used instead of the weapon's script lookup
        // Styles: plasma, counter, bat, twin, vital, spy
        [JsonProperty("melee_overrides")]
        public Dictionary<uint, string> MeleeOverrides { get; set; } = new Dictionary<uint, string>();

        [JsonProperty("chat")]
        public BotChatConfig Chat { get; set; } = new BotChatConfig();

        public bool AppliesTo(RoomCreationOptions options)
        {
            if (!Enabled || !Rules.Contains(options.MatchKey.GameRule))
                return false;

            return string.IsNullOrEmpty(RoomTag) ||
                   (options.Name ?? "").IndexOf(RoomTag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public Player CreateBot(ICollection<string> usedNames)
        {
            BotPreset preset;
            var weapons = new uint[3];
            lock (Rng)
            {
                var free = Presets.Where(p => !usedNames.Contains(p.Nickname)).ToArray();
                preset = free.Length > 0 ? free[Rng.Next(free.Length)] : Presets[Rng.Next(Presets.Length)];

                for (var i = 0; i < weapons.Length; i++)
                {
                    if (preset.Weapons != null && i < preset.Weapons.Length && preset.Weapons[i] != 0)
                        weapons[i] = preset.Weapons[i];
                    else if (WeaponPools[i].Length > 0)
                    {
                        var pool = WeaponPools[i].Where(BotWeapons.Allowed).ToArray();
                        if (pool.Length == 0)
                            pool = WeaponPools[i];
                        weapons[i] = pool[Rng.Next(pool.Length)];
                    }
                    weapons[i] = BotWeapons.Resolve(weapons[i], Rng);
                }

                if (!BotWeapons.IsMelee(weapons[0]))
                {
                    for (var i = 1; i < weapons.Length; i++)
                    {
                        if (!BotWeapons.IsMelee(weapons[i]))
                            continue;
                        var held = weapons[0];
                        weapons[0] = weapons[i];
                        weapons[i] = held;
                        break;
                    }
                }
            }

            var nickname = preset.Nickname;
            for (var n = 2; usedNames.Contains(nickname); n++)
                nickname = $"{preset.Nickname} {n}";

            // Clients read the bot's model from its id, odd ids are female
            var dto = new Netsphere.Database.Auth.AccountDto
            {
                Id = BotIdBase + Interlocked.Add(ref s_botSeq, 2) + (preset.Female ? 1 : 0),
                Username = nickname,
                Nickname = nickname,
                SecurityLevel = (byte)SecurityLevel.User
            };

            return new Player(new Account(dto), preset.Level, 0)
            {
                Loadout = new BotLoadout
                {
                    Costumes = preset.Costumes ?? new uint[0],
                    Weapons = weapons,
                    Skill = preset.Skill
                }
            };
        }
    }

    internal class BotPreset
    {
        [JsonProperty("nickname")]
        public string Nickname { get; set; } = "Bot";

        [JsonProperty("level")]
        public byte Level { get; set; } = 30;

        // Female character model
        [JsonProperty("female")]
        public bool Female { get; set; }

        // Costume item ids in the client's costume slot order
        [JsonProperty("costumes")]
        public uint[] Costumes { get; set; } = new uint[0];

        // Item ids for weapon slots 1-3, 0 or missing entries are picked from the weapon pools
        [JsonProperty("weapons")]
        public uint[] Weapons { get; set; } = new uint[0];

        // Skill item id, 0 for none
        [JsonProperty("skill")]
        public uint Skill { get; set; }
    }

    internal class BotChatConfig
    {
        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        // Seconds between random lines while the room waits in the lobby
        [JsonProperty("lobby_interval_min")]
        public int LobbyIntervalMin { get; set; } = 45;

        [JsonProperty("lobby_interval_max")]
        public int LobbyIntervalMax { get; set; } = 120;

        // Seconds between random lines during a match
        [JsonProperty("match_interval_min")]
        public int MatchIntervalMin { get; set; } = 45;

        [JsonProperty("match_interval_max")]
        public int MatchIntervalMax { get; set; } = 120;

        // Seconds between random lines from the half time countdown until the second half starts
        [JsonProperty("half_time_interval_min")]
        public int HalfTimeIntervalMin { get; set; } = 15;

        [JsonProperty("half_time_interval_max")]
        public int HalfTimeIntervalMax { get; set; } = 30;

        // Chance (0-100) that one random bot says something when a match starts or ends
        [JsonProperty("reply_chance")]
        public int ReplyChance { get; set; } = 35;

        // Chance (0-100) that a bot comments on a kill or on being killed
        [JsonProperty("kill_chance")]
        public int KillChance { get; set; } = 12;

        // Chance (0-100) that a triggered line is skipped and the bot stays quiet
        [JsonProperty("skip_chance")]
        public int SkipChance { get; set; } = 30;

        [JsonProperty("lobby")]
        public string[] Lobby { get; set; } =
        {
            "Hurry up!", "Ready for the next match?", "Let's go!", "Anyone ready?",
            "Start the game already", "Waiting...", "I'm ready", "Come on, start it!",
            "Who's hosting?", "Pick a good map", "I'm warmed up", "Let's play already",
            "Teams look fair to me", "Don't go easy on me", "I've been practicing",
            "Is everyone here?", "Can we start?", "Nice outfit", "Who wants a 1v1?",
            "Zzz...", "Let's make this quick", "Ready when you are"
        };

        [JsonProperty("match_start")]
        public string[] MatchStart { get; set; } =
        {
            "Let's go!", "Good luck!", "GL HF", "Here we go!", "Bring it on!",
            "Time to fight!", "Don't hold back!", "Let's win this!"
        };

        [JsonProperty("match")]
        public string[] Match { get; set; } =
        {
            "Bring it on!", "I'm going after the enemy team!", "Push forward!", "Cover me!",
            "Where are they?", "Watch your back!", "Stick together!", "Come out and fight!",
            "I've got this!", "Keep it up!", "They're over here!", "Don't let them escape!"
        };

        [JsonProperty("half_time")]
        public string[] HalfTime { get; set; } =
        {
            "Gonna get ya in the second half!", "Changing my loadout", "Get ready", "Halftime already?",
            "Second half is ours", "Time for a breather", "We can turn this around", "Funny dance",
            "Let's keep it up", "Gotta switch things up", "Round two, here we go"
        };

        [JsonProperty("kill")]
        public string[] Kill { get; set; } =
        {
            "Too easy!", "Got one!", "Next!", "Gotcha!", "Down you go!", "Is that all?",
            "Nice try!", "Who's next?"
        };

        [JsonProperty("death")]
        public string[] Death { get; set; } =
        {
            "Ouch!", "Lucky shot!", "I'll get you next time!", "No way!", "Not again...",
            "Nice one", "Hey!"
        };

        [JsonProperty("match_end")]
        public string[] MatchEnd { get; set; } =
        {
            "GG", "That was fun", "GG WP", "Nice game!", "Rematch?", "Close one!", "Ready for the next match?"
        };
    }

    internal class BotLoadout
    {
        public uint[] Costumes { get; set; }
        public uint[] Weapons { get; set; }
        public uint Skill { get; set; }
    }
}
