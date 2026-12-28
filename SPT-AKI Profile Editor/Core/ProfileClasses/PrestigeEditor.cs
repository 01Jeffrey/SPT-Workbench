using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    // Lives only until Profile.Load. Saving still goes through ProfileSaver's conflict and backup checks.
    internal sealed class PrestigeEditor
    {
        private readonly Profile profile;
        private readonly JObject records;
        private readonly JObject achievements;
        private readonly JObject extras;
        private readonly RewardContext context;
        private bool levelEdited;

        public PrestigeTier[] Tiers { get; }
        public int Level { get; private set; }
        public bool Changed { get; private set; }
        public int ContinuousLevel => Tiers.TakeWhile(t => records.ContainsKey(t.Id)).Count();
        public int HighestLevel => Tiers.LastOrDefault(t => records.ContainsKey(t.Id))?.Level ?? 0;
        public string DisplayedMode => levelEdited ? "pve" : context.DisplayedMode;
        public int? DisplayedLevel => levelEdited ? Level : context.DisplayedLevel;
        public bool DisplayMismatch => context.PveBadgeSelected && (DisplayedMode != "pve" || DisplayedLevel != Level);
        public bool HasConflict => ContinuousLevel != Level || HighestLevel != Level || DisplayMismatch;

        public PrestigeEditor(Profile profile, PrestigeTier[] tiers)
        {
            this.profile = profile;
            Tiers = tiers;
            context = profile.Rewards;
            if (context.PveLevel is not int level || context.PrestigeRecords == null ||
                profile.Characters.Pmc.Achievements == null || context.ExtraQuests == null)
                throw new InvalidDataException("存档缺少 PvE 转生、成就或额外任务数据。");
            if (level < 0 || level > tiers.Length)
                throw new InvalidDataException("存档的 PvE 转生次数超出模板范围。");
            Level = level;
            records = context.PrestigeRecords;
            achievements = profile.Characters.Pmc.Achievements;
            extras = context.ExtraQuests;
        }

        public PrestigePlan PreviewPvp()
        {
            var plan = new PrestigePlan();
            var owned = context.OwnedItems();
            var unlocked = profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            foreach (var tier in Tiers.Take(Level))
            {
                plan.Unlocks.AddRange(tier.Pvp.Unlocks.Where(x => unlocked.Add(x.Id)));
                plan.Mail.AddRange(tier.Pvp.Items.Where(x => owned.Add(x.TemplateId)));
            }
            return plan;
        }

        public PrestigePlan UnlockPvp()
        {
            var plan = PreviewPvp();
            // These two collections already participate in normal profile saving and dirty tracking.
            // Do not stage any changes to prestige counters, badges, achievements or skills.
            plan.Grant(profile);
            return plan;
        }

        public PrestigePlan Preview(int target)
        {
            context.EnsureCurrent();
            if (target < 0 || target > Tiers.Length)
                throw new ArgumentOutOfRangeException(nameof(target));

            // SPT counts a contiguous prefix of tier IDs, independently of the displayed PvE counter.
            var plan = new PrestigePlan { RefreshBadge = DisplayMismatch };
            int reached = Math.Max(Level, HighestLevel);
            plan.RemovedRecords.AddRange(Tiers.Skip(target).Where(t => records.ContainsKey(t.Id)));
            plan.Records.AddRange(Tiers.Take(target).Where(t => !records.ContainsKey(t.Id)));
            // Retain evidence of past levels, even if a partially saved profile lacks a timestamp.
            plan.Achievements.AddRange(Tiers.Take(Math.Max(reached, target))
                .Where(t => !achievements.ContainsKey(t.Achievement)));
            if (target < Level) return plan;

            var pmc = profile.Characters.Pmc;
            var owned = context.OwnedItems();
            var unlocked = profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            foreach (var tier in Tiers.Take(target))
            {
                if (tier.Level > reached && !achievements.ContainsKey(tier.Achievement))
                {
                    plan.Coins += tier.Coins;
                    plan.Charisma += tier.Charisma;
                }
                plan.Unlocks.AddRange(tier.Unlocks.Where(x => unlocked.Add(x.Id)));
                plan.Mail.AddRange(tier.Items.Where(x => owned.Add(x.TemplateId)));
                foreach (var (id, count) in tier.ExtraQuests)
                    if (((int?)extras[id] ?? 0) < count) plan.ExtraQuests[id] = count;

                if (tier.RecipeId != null)
                {
                    var recipe = pmc.HideoutProductions.FirstOrDefault(x => x.Production.Id == tier.RecipeId)
                        ?? throw new InvalidDataException("找不到转生成就对应的制作配方。");
                    if (!recipe.Added) plan.Recipes.Add(recipe);
                }
            }

            if (plan.Charisma > 0)
            {
                var skill = pmc.Skills.Common.FirstOrDefault(s => s.Id == "Charisma")
                    ?? throw new InvalidDataException("角色缺少魅力技能。");
                plan.Charisma = Math.Clamp(skill.MaxValue - skill.Progress, 0, plan.Charisma);
            }
            if (pmc.TarCoinBalance > int.MaxValue - plan.Coins && plan.Coins > 0)
                throw new InvalidDataException("发放转生奖励后 TC 币将超出服务端上限。");
            return plan;
        }

        public PrestigePlan Repair()
        {
            if (HighestLevel > Level)
                throw new InvalidDataException("存在高于当前等级的转生记录。请先选择目标次数并按目标修复。");
            return Apply(Level);
        }

        public PrestigePlan Apply(int target)
        {
            var plan = Preview(target);
            if (target == Level && plan.Empty) return plan;
            long now = profile.Clock.GetUtcNow().ToUnixTimeSeconds();
            foreach (var tier in plan.Records)
                records[tier.Id] = achievements[tier.Achievement] ?? new JValue(now);
            foreach (var tier in plan.Achievements)
                achievements[tier.Achievement] = records[tier.Id] ?? new JValue(now);
            foreach (var tier in plan.RemovedRecords)
                records.Remove(tier.Id);
            foreach (var (id, count) in plan.ExtraQuests) extras[id] = count;
            plan.Grant(profile);
            var pmc = profile.Characters.Pmc;
            if (plan.Coins > 0) pmc.TarCoinBalance += plan.Coins;
            if (plan.Charisma > 0) pmc.Skills.Common.First(x => x.Id == "Charisma").Progress += plan.Charisma;

            levelEdited |= target != Level || plan.RefreshBadge;
            Level = target;
            Changed = true;
            return plan;
        }

        public void WriteTo(JObject root)
        {
            if (!Changed) return;
            var pmc = root["characters"]["pmc"];
            if (levelEdited)
            {
                var info = pmc["Info"];
                info["PrestigeLevels"]["pve"] = Level;
                info["SelectedPrestigeGameMode"] = "pve";
                info["PrestigeGameMode"] = "pve";
                info["PrestigeLevel"] = Level;
            }
            pmc["Prestige"] = records;
            if (extras.Count > 0) root["spt"]["extraRepeatableQuests"] = extras;
        }
    }

    internal sealed class PrestigePlan : RewardPlan
    {
        public List<PrestigeTier> Records { get; } = [];
        public List<PrestigeTier> RemovedRecords { get; } = [];
        public bool RefreshBadge { get; init; }
        public List<PrestigeTier> Achievements { get; } = [];
        public Dictionary<string, int> ExtraQuests { get; } = [];
        public int Coins { get; set; }
        public float Charisma { get; set; }
        public bool Empty => !RefreshBadge && RemovedRecords.Count + Records.Count + Achievements.Count + Unlocks.Count + Mail.Count +
            Recipes.Count + ExtraQuests.Count == 0 && Coins == 0 && Charisma == 0;
    }
}
