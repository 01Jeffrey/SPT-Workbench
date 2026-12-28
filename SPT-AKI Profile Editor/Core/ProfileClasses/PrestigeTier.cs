using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal sealed record PrestigeTier(int Level, string Id, string Achievement, string Name)
    {
        public List<CustomisationUnlock> Unlocks { get; } = [];
        public List<PendingMailItem> Items { get; } = [];
        public string Badge { get; private set; }
        public List<(string Image, string Name)> Previews { get; } = [];
        public PvpPrestigeRewards Pvp { get; } = new();
        public Dictionary<string, int> ExtraQuests { get; } = [];
        public string RecipeId { get; private set; }
        public int Charisma { get; private set; }
        public int Coins { get; private set; }

        // Some mode-specific variants have identical localized names in the 48982 database.
        public static string DisplayItem(PendingMailItem item) => item.TemplateId switch
        {
            "6aa94a3ca7cdc313b50cdd15" => item.ItemName + "（象牙柄）",
            "6aa2d19ecff7211b380d9f6f" or "6aa2d17e3fe081d16109ab7d" => item.ItemName + "（单色版）",
            _ => item.ItemName
        };

        // SPT 5.0 PrestigeHelper uses a separate level-indexed achievement table.
        private static readonly string[] Achievements =
        [
            "676091c0f457869a94017a23", "676094451fec2f7426093be6", "6842c25bd02bc07d70054019",
            "6842c27a38482d35ac0bd847", "68d3fe84757f8967ec09099b", "68d3ff840531ed76e808866c"
        ];

        internal static int AchievementLevel(string id) => System.Array.IndexOf(Achievements, id) + 1;

        public static PrestigeTier[] Load(string runtime, ServerDatabase db)
        {
            string Read(string file) => File.ReadAllText(Path.Combine(runtime, "SPT_Data", "database", "templates", file));
            var elements = (JArray)JObject.Parse(Read("prestige.json"))["elements"];
            var cosmetics = JObject.Parse(Read("customization.json"));
            var achievements = JArray.Parse(Read("achievements.json")).ToDictionary(a => (string)a["id"]);
            var shared = db.GlobalCustomizationIds;
            if (elements == null || elements.Count is 0 || elements.Count > Achievements.Length ||
                elements.Select(e => (string)e["id"]).Distinct().Count() != elements.Count)
                throw new InvalidDataException("转生模板数量或 ID 异常。");

            var tiers = new List<PrestigeTier>();
            foreach (var element in elements)
            {
                string achievement = Achievements[tiers.Count];
                if (!achievements.TryGetValue(achievement, out var definition) ||
                    element["rewards"] is not JArray rewards || string.IsNullOrEmpty((string)element["id"]))
                    throw new InvalidDataException($"缺少 {tiers.Count + 1} 转模板或成就。");
                var tier = new PrestigeTier(tiers.Count + 1, (string)element["id"], achievement,
                    db.LocalesGlobal.GetValueOrDefault(achievement + " name", achievement));
                tier.Badge = RewardImages.Local(runtime, "prestige", (string)element["image"]);
                foreach (var reward in rewards)
                {
                    if (reward["gameMode"] is JArray modes && modes.Count > 0 && !modes.Values<string>().Contains("pve"))
                        continue;
                    string target = (string)reward["target"];
                    string previewName = null;
                    switch ((string)reward["type"])
                    {
                        case "CustomizationDirect":
                            if (!shared.Contains(target))
                            {
                                var unlock = new CustomisationUnlock(target)
                                {
                                    Type = CustomisationUnlock.TypeFromParent((string)cosmetics[target]?["_parent"])
                                        ?? throw new InvalidDataException($"无法识别的转生外观 {target}。"),
                                    Source = "prestige"
                                };
                                tier.Unlocks.Add(unlock);
                                // Menu background illustrations contain the game's wordmark.
                                if (unlock.Type != "environment")
                                    previewName = db.LocalesGlobal.GetValueOrDefault(target + " Name", target);
                            }
                            break;
                        case "Item":
                            if (!RewardPlan.TryCreateMail(db, reward, $"PvE 转生 {tier.Level} 级奖励", out var mail) ||
                                mail.Count != 1 || (int?)reward["value"] != 1)
                                throw new InvalidDataException($"{tier.Level} 转物品模板不匹配。");
                            tier.Items.Add(mail);
                            previewName = DisplayItem(mail);
                            break;
                        case "ExtraDailyQuest": tier.ExtraQuests.Add(target, (int)reward["value"]); break;
                        case "Skill" when target == "Charisma": tier.Charisma += (int)reward["value"]; break;
                        case "Tarcoin": tier.Coins += (int)reward["value"]; break;
                        case "Stub": break;
                        default: throw new InvalidDataException($"无法识别的转生奖励 {reward["type"]}。");
                    }
                    if (previewName != null && reward["illustrationConfig"] is JObject art &&
                        RewardImages.Local(runtime, "prestige/reward/small", (string)art["image"]) is string path)
                        tier.Previews.Add((path, previewName));
                }

                // The achievement reward's target is an item ID, not a production ID.
                foreach (var reward in definition["rewards"].Where(x => (string)x["type"] == "ProductionScheme"))
                {
                    string recipe = RewardPlan.FindRecipe(db, reward);
                    if (recipe == null || tier.RecipeId != null)
                        throw new InvalidDataException($"无法确定 {tier.Level} 转成就的制作配方。");
                    tier.RecipeId = recipe;
                }
                tiers.Add(tier);
            }
            PvpPrestigeRewards.Populate(tiers, db, cosmetics, shared);
            return [.. tiers];
        }
    }
}
