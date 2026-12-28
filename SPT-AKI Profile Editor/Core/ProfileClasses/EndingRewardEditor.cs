using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal sealed record EndingRewardGroup(string Id, string Name, bool Current, bool Achieved)
    {
        public List<CustomisationUnlock> Cosmetics { get; } = [];
        public List<PendingMailItem> Items { get; } = [];
        public string AchievementIcon { get; init; }
    }

    // Only grants cosmetics and queued mail. Ending progress and quest conditions are read-only.
    internal sealed class EndingRewardEditor
    {
        private static readonly (string SystemName, string Name, string AchievementId)[] Endings =
        [
            ("EscapedFromTarkovAndSurvived", "幸存者", "68e8f02ff3a1196d1a05f2cb"),
            ("EscapedFromTarkovToFallInTheDarkness", "陨落之人", "68e8f042b8efa2bbeb009d89"),
            ("YouDidntEscapeFromYourself", "旧债沉疴", "68e8f04eb841bc8ac305350a"),
            ("EscapedFromTarkovForHumanity", "救星", "68e8f0575eb7e5ce5000ba0a")
        ];

        private readonly Profile profile;
        private readonly RewardContext context;
        private readonly IReadOnlySet<string> shared;
        public IReadOnlyList<EndingRewardGroup> Groups { get; }
        public HashSet<string> Selected { get; } = [];

        public EndingRewardEditor(Profile profile, string runtime, ServerDatabase db)
        {
            this.profile = profile;
            context = profile.Rewards;
            var ending = context.Ending;
            var achieved = (ending?["achieved"] as JArray)?.Values<string>().ToHashSet() ?? [];
            string current = (string)ending?["current"];

            string Read(string name) => File.ReadAllText(Path.Combine(runtime, "SPT_Data", "database", "templates", name));
            var definitions = JObject.Parse(Read("endings.json"))["elements"].ToDictionary(x => (string)x["systemName"]);
            var customization = JObject.Parse(Read("customization.json"));
            shared = db.GlobalCustomizationIds;
            var priorGrants = profile.CustomisationUnlocks.Where(x => x.Source == "ending").Select(x => x.Id).ToHashSet();
            var groups = new List<EndingRewardGroup>();
            var icons = RewardImages.EndingIcons(runtime);
            foreach (var (key, name, achievementId) in Endings)
            {
                if (!definitions.TryGetValue(key, out var definition) || definition["rewards"] is not JArray rewards)
                    throw new InvalidDataException($"缺少「{name}」的结局奖励模板。");
                string id = (string)definition["id"];
                var group = new EndingRewardGroup(id, name, id == current, achieved.Contains(id))
                    { AchievementIcon = icons.GetValueOrDefault(achievementId) };
                foreach (var reward in rewards)
                {
                    switch ((string)reward["type"])
                    {
                        case "CustomizationDirect":
                            string target = (string)reward["target"];
                            string type = CustomisationUnlock.TypeFromParent((string)customization[target]?["_parent"]);
                            if (type is not ("wall" or "floor" or "ceiling" or "dogTag" or "environment"))
                                throw new InvalidDataException($"无法识别「{name}」的外观模板 {target}。");
                            // Include the regular/pvp-season dog tag and environment without changing the displayed ending.
                            group.Cosmetics.Add(new(target) { Type = type, Source = "ending" });
                            break;
                        case "Item":
                            if (!RewardPlan.TryCreateMail(db, reward, $"结局「{name}」奖励", out var mail))
                                throw new InvalidDataException($"无法识别「{name}」的物品模板。");
                            group.Items.Add(mail);
                            break;
                        case "Stub": break;
                        default: throw new InvalidDataException($"无法识别「{name}」的奖励类型 {reward["type"]}。");
                    }
                }
                if (group.Cosmetics.Count != 5 || group.Cosmetics.Select(c => c.Type).Distinct().Count() != 5 ||
                    group.Items.Count != 2 || string.IsNullOrEmpty(id))
                    throw new InvalidDataException($"「{name}」的奖励模板不完整。");
                groups.Add(group);
                // Neither a matching achievement nor a generic hideout unlock proves this ending was completed.
                if (group.Current || group.Achieved || group.Cosmetics.Any(x => priorGrants.Contains(x.Id)))
                    Selected.Add(id);
            }
            Groups = groups;
        }

        public RewardPlan Preview(IEnumerable<EndingRewardGroup> groups)
        {
            var plan = new RewardPlan();
            var owned = context.OwnedItems();
            var unlocked = profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            unlocked.UnionWith(shared);
            foreach (var group in groups)
            {
                plan.Unlocks.AddRange(group.Cosmetics.Where(x => unlocked.Add(x.Id)));
                plan.Mail.AddRange(group.Items.Where(x => owned.Add(x.TemplateId)));
            }
            return plan;
        }

        public RewardPlan Unlock(string id) => Apply(Groups.Where(g => g.Id == id));
        public RewardPlan UnlockReward(string groupId, string rewardId) =>
            Apply(Groups.Where(g => g.Id == groupId), rewardId);
        public RewardPlan UnlockAll() => Apply(Groups);
        public RewardPlan Repair() => Apply(Groups.Where(g => Selected.Contains(g.Id)));

        private RewardPlan Apply(IEnumerable<EndingRewardGroup> groups, string rewardId = null)
        {
            var requested = groups.ToArray();
            var plan = Preview(requested);
            if (rewardId != null)
            {
                plan.Unlocks.RemoveAll(x => x.Id != rewardId);
                plan.Mail.RemoveAll(x => x.TemplateId != rewardId);
            }
            plan.Grant(profile);
            if (rewardId == null) Selected.UnionWith(requested.Select(g => g.Id));
            return plan;
        }
    }
}
