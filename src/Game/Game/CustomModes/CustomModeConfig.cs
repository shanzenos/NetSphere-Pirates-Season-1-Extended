using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes
{
    // JSON settings for custom gamemodes "data\custom\gamemodes"
    internal static class CustomModeConfig
    {
        public static readonly string RootDirectory =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "custom");

        public static readonly string ConfigDirectory = Path.Combine(RootDirectory, "gamemodes");

        //Reads the file, if defaults don't exist writes them, invalid files fall back to defaults
        //Settings missing from an existing file get added with their default values
        public static T Load<T>(string fileName, Func<T, bool> isValid = null, string directory = null)
            where T : class, new()
        {
            directory = directory ?? ConfigDirectory;
            var path = Path.Combine(directory, fileName);
            var logger = NLog.LogManager.GetLogger("CustomGameModes");
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var config = JsonConvert.DeserializeObject<T>(json);
                    if (config != null && (isValid == null || isValid(config)))
                    {
                        var updated = JsonConvert.SerializeObject(config, Formatting.Indented);
                        if (!JToken.DeepEquals(JToken.Parse(json), JToken.Parse(updated)))
                        {
                            File.WriteAllText(path, updated);
                            logger.Info($"Added missing settings to {path}");
                        }

                        return config;
                    }

                    logger.Error($"{path} is invalid, using defaults");
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Failed to load {path}, using defaults");
            }

            var defaults = new T();
            try
            {
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(path, JsonConvert.SerializeObject(defaults, Formatting.Indented));
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Failed to create {path}");
            }

            return defaults;
        }
    }
}
