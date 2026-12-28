using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    // Resolve only installed SPT artwork. An optional preview must never prevent editing a profile.
    internal static class RewardImages
    {
        public static string Local(string runtime, string folder, string url)
        {
            string prefix = "/files/" + folder + "/";
            if (url == null || !url.StartsWith(prefix, StringComparison.Ordinal)) return null;
            string file = url[prefix.Length..];
            if (file.Length != 28 || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                !file[..24].All(Uri.IsHexDigit)) return null;
            string path = Path.Combine(runtime, "SPT_Data", "images", folder, file);
            return File.Exists(path) ? path : null;
        }

        private static IEnumerable<JToken> Read(string runtime, string file, string path)
        {
            try
            {
                string source = Path.Combine(runtime, "SPT_Data", "database", file);
                return File.Exists(source) ? JToken.Parse(File.ReadAllText(source)).SelectTokens(path).ToArray() : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return [];
            }
        }

        public static Dictionary<string, string> EndingIcons(string runtime)
        {
            var icons = new Dictionary<string, string>();
            foreach (var entry in Read(runtime, "templates/achievements.json", "$[*]"))
                if (entry["id"]?.ToString() is string id &&
                    Local(runtime, "achievement", (string)entry["imageUrl"]) is string icon)
                    icons.TryAdd(id, icon);
            return icons;
        }

        public static Dictionary<string, string> Hideout(string runtime)
        {
            var result = new Dictionary<string, string>();
            void Add(JToken reward, string folder, string image)
            {
                if ((string)reward?["type"] == "CustomizationDirect" && reward["target"]?.ToString() is string id &&
                    Local(runtime, folder, image) is string path)
                    result.TryAdd(id, path);
            }

            foreach (string file in new[] { "templates/prestige.json", "templates/endings.json" })
                foreach (var reward in Read(runtime, file, "$.elements[*].rewards[*]"))
                    if ((string)reward["type"] == "CustomizationDirect")
                        Add(reward, "prestige/reward/small", (string)reward["illustrationConfig"]?["image"]);
            foreach (var slot in Read(runtime, "season/battlePass.json", "$.battlePasses[*].pages[*].rewards[*]"))
                if (slot["rewards"] is JArray { Count: 1 } rewards)
                    Add(rewards[0], "battle-pass", (string)slot["imageUrl"]);
            foreach (var slot in Read(runtime, "templates/leagueRanks.json", "$[*].rewards[*]"))
                Add(slot["reward"], "league/rank", (string)slot["imageUrl"]);
            return result;
        }
    }
}
