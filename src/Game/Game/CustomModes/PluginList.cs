using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes
{
    // Which client plugins may load, "data\custom\plugin_list.json"
    // Sent to the client when it logs in, the client only loads plugins whose SHA-256 is in the list
    // With no list (or an empty one) no plugins load, setting validate_plugins to false lets every plugin load
    internal class PluginListConfig
    {
        [JsonProperty("validate_plugins")]
        public bool ValidatePlugins { get; set; } = true;

        [JsonProperty("plugins")]
        public List<PluginEntry> Plugins { get; set; } = new List<PluginEntry>();
    }

    internal class PluginEntry
    {
        // Only for reading the list, the client checks the hash
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        [JsonProperty("sha256")]
        public string Sha256 { get; set; } = "";
    }

    internal static class PluginList
    {
        private const uint ListMagic = 0x314C4C50; //PLL1
        private const int MaxEntries = 256;
        private static readonly NLog.ILogger Logger = NLog.LogManager.GetLogger("CustomGameModes");

        // Read again on every login so changes apply without a restart
        public static byte[] Build()
        {
            var config = CustomModeConfig.Load<PluginListConfig>("plugin_list.json", directory: CustomModeConfig.RootDirectory);

            var hashes = new List<byte[]>();
            foreach (var entry in config.Plugins ?? new List<PluginEntry>())
            {
                var hash = ParseHash(entry?.Sha256);
                if (hash == null)
                {
                    Logger.Warn($"plugin_list.json: '{entry?.Name}' has an invalid sha256, skipped");
                    continue;
                }
                if (hashes.Count == MaxEntries)
                {
                    Logger.Warn($"plugin_list.json: only the first {MaxEntries} plugins are sent");
                    break;
                }
                hashes.Add(hash);
            }

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)(config.ValidatePlugins ? 0 : 1));
                w.Write((uint)hashes.Count);
                foreach (var hash in hashes)
                    w.Write(hash);
                w.Write(ListMagic);
                w.Write((uint)(ms.Position + 4)); // Size of everything above + this size value
                return ms.ToArray();
            }
        }

        private static byte[] ParseHash(string hex)
        {
            hex = hex?.Trim();
            if (string.IsNullOrEmpty(hex) || hex.Length != 64)
                return null;
            try
            {
                return Enumerable.Range(0, 32).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
