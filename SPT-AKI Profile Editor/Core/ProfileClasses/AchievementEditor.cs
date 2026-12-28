using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal sealed record AchievementEntry(string Id, string Name, string Description, string Side,
        string Rarity, bool Hidden, string Icon, string RewardText, JArray Rewards);

    internal sealed class AchievementPlan : RewardPlan
    {
        public List<AchievementEntry> NewAchievements { get; } = [];
        public int Unsupported { get; set; }
        public int RewardCount => Mail.Count + Unlocks.Count + Recipes.Count;
    }

    internal sealed class AchievementEditor
    {
        private readonly Profile profile;
        private readonly Character pmc;
        private readonly ServerDatabase db;
        private readonly RewardContext context;
        private readonly IReadOnlySet<string> shared;
        private readonly Dictionary<string, string> customizationTypes;
        private readonly HashSet<string> traderSuits;
        public IReadOnlyList<AchievementEntry> Entries { get; }

        public AchievementEditor(Profile profile, string runtime, ServerDatabase db)
        {
            this.profile = profile;
            pmc = profile.Characters.Pmc;
            this.db = db;
            context = profile.Rewards;
            if (pmc.Achievements == null || profile.Characters.Scav?.Achievements == null)
                throw new InvalidDataException("缺少角色成就数据。");

            string Read(string name) => File.ReadAllText(Path.Combine(runtime, "SPT_Data", "database", "templates", name));
            shared = db.GlobalCustomizationIds;
            customizationTypes = JObject.Parse(Read("customization.json")).Properties()
                .ToDictionary(p => p.Name, p => CustomisationUnlock.TypeFromParent((string)p.Value["_parent"]));
            traderSuits = db.TraderSuits.Select(x => x.SuiteId).ToHashSet();

            // SPT PostDbLoadService keeps the original definition for duplicate custom achievement IDs.
            var definitions = JArray.Parse(Read("achievements.json")).Concat(JArray.Parse(Read("customAchievements.json")))
                .DistinctBy(x => (string)x["id"]).OrderBy(x => (int?)x["index"] ?? int.MaxValue);
            var entries = new List<AchievementEntry>();
            foreach (var definition in definitions)
            {
                string id = (string)definition["id"];
                string side = (string)definition["side"];
                if (string.IsNullOrWhiteSpace(id) || side is not ("Pmc" or "All" or "Savage")) continue;
                var rewards = definition["rewards"] as JArray ?? [];
                string icon = Path.GetFileName((string)definition["imageUrl"] ?? "");
                entries.Add(new(id, Name(id, "name"), db.LocalesGlobal.GetValueOrDefault(id + " description", ""),
                    side, (string)definition["rarity"], (bool?)definition["hidden"] == true,
                    Path.Combine(runtime, "SPT_Data", "images", "achievement", icon),
                    string.Join("、", rewards.Select(RewardName).Distinct()), rewards));
            }
            Entries = entries;
        }

        private string Name(string id, string key = "Name") => db.LocalesGlobal.GetValueOrDefault(id + " " + key, id);

        private string RewardName(JToken reward)
        {
            string target = (string)reward["target"];
            string item = (string)reward["items"]?.First?["_tpl"];
            if (IsArenaSuit(reward))
                return "Arena 服装 · " + Name(target) + "（" + Name(target, "Description") + "）";
            return (string)reward["type"] switch
            {
                "AssortmentUnlock" => "商人报价 · " + Name(item),
                "CustomizationOffer" => "服装报价 · " + Name(target),
                "ProductionScheme" => "配方 · " + Name(item),
                "CustomizationDirect" => (IsPve(reward) ? "外观 · " : "仅限其他模式 · ") + Name(target),
                "Item" => "物品 · " + Name(item),
                _ => (string)reward["type"]
            };
        }

        // Only convert Arena offers explicitly attached to an achievement and backed by a trader suit.
        private bool IsArenaSuit(JToken reward) =>
            (string)reward["type"] is "CustomizationDirect" or "CustomizationOffer" &&
            reward["gameMode"] is JArray { Count: 1 } modes && (string)modes[0] == "arena" &&
            (string)reward["target"] is string id && traderSuits.Contains(id) &&
            customizationTypes.GetValueOrDefault(id) == "suite";

        private bool IsPve(JToken reward)
        {
            if (reward["gameMode"] is JArray { Count: > 0 } modes && !modes.Values<string>().Contains("pve"))
                return false;
            // Three 48982 cat rewards put "regular"/"pve" in the edition field instead of gameMode.
            bool Matches(string value) => value == "pve" || value == pmc.Info.GameVersion ||
                (pmc.Info.GameVersion == "unheard_edition" && value == "eod_tue_edition");
            if (reward["availableInGameEditions"] is JArray { Count: > 0 } allowed && !allowed.Values<string>().Any(Matches))
                return false;
            return reward["notAvailableInGameEditions"] is not JArray excluded || !excluded.Values<string>().Any(Matches);
        }

        private JObject Completed(AchievementEntry entry) =>
            (entry.Side == "Savage" ? profile.Characters.Scav : profile.Characters.Pmc).Achievements;

        public bool IsUnlocked(AchievementEntry entry) => Completed(entry).ContainsKey(entry.Id);
        public bool GrantsArenaClothing(AchievementEntry entry) => entry.Rewards.Any(IsArenaSuit);
        public bool IsFuturePrestige(AchievementEntry entry) =>
            PrestigeTier.AchievementLevel(entry.Id) > (profile.Prestige?.Level ?? context.PveLevel ?? 0);

        public AchievementPlan Unlock(string id) => Apply(Entries.Where(e => e.Id == id && !IsUnlocked(e)), true);
        public AchievementPlan UnlockAll(bool skipFuturePrestige = true) =>
            Apply(Entries.Where(e => !IsUnlocked(e) && (!skipFuturePrestige || !IsFuturePrestige(e))), true);
        public AchievementPlan Repair() => Apply(Entries.Where(IsUnlocked), false);
        public AchievementPlan PreviewRepair() => Plan(Entries.Where(IsUnlocked), false);

        private AchievementPlan Apply(IEnumerable<AchievementEntry> entries, bool unlock)
        {
            var plan = Plan(entries, unlock);
            long now = profile.Clock.GetUtcNow().ToUnixTimeSeconds();
            foreach (var entry in plan.NewAchievements)
                Completed(entry).Add(entry.Id, now);
            plan.Grant(profile);
            return plan;
        }

        private AchievementPlan Plan(IEnumerable<AchievementEntry> entries, bool unlock)
        {
            var plan = new AchievementPlan();
            var owned = context.OwnedItems();
            var unlocked = profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            unlocked.UnionWith(shared);
            var recipes = new HashSet<string>();
            foreach (var entry in entries)
            {
                if (unlock) plan.NewAchievements.Add(entry);
                foreach (var reward in entry.Rewards)
                {
                    bool arenaSuit = IsArenaSuit(reward);
                    if (!arenaSuit && !IsPve(reward)) continue;
                    string target = (string)reward["target"];
                    switch ((string)reward["type"])
                    {
                        case "CustomizationOffer" when arenaSuit:
                        case "CustomizationDirect":
                            if (!customizationTypes.TryGetValue(target, out var type) || type == null)
                                plan.Unsupported++;
                            else if (unlocked.Add(target))
                                plan.Unlocks.Add(new(target) { Type = type, Source = "achievement" });
                            break;
                        case "Item":
                            if (!RewardPlan.TryCreateMail(db, reward, $"成就「{entry.Name}」奖励", out var mail))
                                plan.Unsupported++;
                            else if (owned.Add(mail.TemplateId))
                                plan.Mail.Add(mail);
                            break;
                        case "ProductionScheme":
                            var id = RewardPlan.FindRecipe(db, reward);
                            var recipe = pmc.HideoutProductions.FirstOrDefault(x => x.Production.Id == id);
                            if (id == null || recipe == null) plan.Unsupported++;
                            else if (!recipe.Added && recipes.Add(id)) plan.Recipes.Add(recipe);
                            break;
                        // Other offers remain gated by the achievement and trader requirements.
                        case "AssortmentUnlock":
                        case "CustomizationOffer":
                            break;
                        default:
                            plan.Unsupported++;
                            break;
                    }
                }
            }
            return plan;
        }
    }
}
