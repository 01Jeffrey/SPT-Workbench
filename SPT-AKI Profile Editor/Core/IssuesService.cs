using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.Issues;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core
{
    public interface IIssuesService
    {
        public ObservableCollection<ProfileIssue> ProfileIssues { get; set; }
        public bool HasIssues { get; }

        public void GetIssues();

        public void UpdateIssues();

        public void FixAllIssues();
    }

    public class IssuesService : BindableEntity, IIssuesService
    {
        private ObservableCollection<ProfileIssue> profileIssues = [];

        public ObservableCollection<ProfileIssue> ProfileIssues { get => profileIssues; set => profileIssues = value; }

        public bool HasIssues => ProfileIssues != null && ProfileIssues.Count > 0;

        public void GetIssues()
        {
            profileIssues.Clear();
            GetDuplicateItemsIDIssues(AppData.Profile?.Characters?.Pmc?.Inventory);
            GetDuplicateItemsIDIssues(AppData.Profile?.Characters?.Scav?.Inventory);
            GetTraderIssues(AppData.Profile?.Characters?.Pmc);
            GetQuestIssues(AppData.Profile?.Characters?.Pmc);
            UpdateIssues();
        }

        public void UpdateIssues()
        {
            OnPropertyChanged(nameof(ProfileIssues));
            OnPropertyChanged(nameof(HasIssues));
        }

        public void FixAllIssues()
        {
            // Incompatible quest requirements can keep undoing one another.
            var attempted = new HashSet<(System.Type Kind, string Target, string Description)>();
            while (HasIssues)
            {
                var next = profileIssues[0];
                if (!attempted.Add((next.GetType(), next.TargetId, next.Description)))
                    return;
                next.FixAction();
                GetIssues();
            }
        }

        private void GetDuplicateItemsIDIssues(CharacterInventory inventory)
        {
            if (inventory?.InventoryHaveDuplicatedItems ?? false)
                profileIssues.Add(new DuplicateItemsIDIssue(inventory));
        }

        private void GetTraderIssues(Character character)
        {
            var tradersWithIssues = character?.TraderStandingsExt?.Where(x => x.HasLevelIssue(character?.Info?.Level));
            if (tradersWithIssues == null) return;
            foreach (var trader in tradersWithIssues)
                profileIssues.Add(new PMCLevelIssue(trader));
        }

        private void GetQuestIssues(Character character)
        {
            if (character?.Quests == null) return;
            var traders = character.TraderStandingsExt?.ToDictionary(x => x.Id) ?? [];
            foreach (var quest in character.Quests.Where(x => x.QuestData != null && x.Status >= QuestStatus.AvailableForStart))
            {
                foreach (var condition in quest.QuestData.Conditions?.AvailableForStart ?? [])
                {
                    switch (condition.Type)
                    {
                        case QuestConditionType.Level:
                            int maxLevel = AppData.ServerDatabase.ServerGlobals.Config.Exp.Level.MaxLevel;
                            int goal = System.Math.Clamp(condition.GetNearestValue(), 1, maxLevel);
                            int level = character.Info?.Level ?? 1;
                            if (level != goal && !condition.CheckRequiredValue(level))
                                profileIssues.Add(new PMCLevelIssue(quest, goal));
                            break;

                        case QuestConditionType.Quest:
                            var requiredStatus = condition.RequiredStatuses?.FirstOrDefault();
                            var targetQuest = character.Quests.Where(x => x.Qid == condition?.Target).FirstOrDefault();
                            if (requiredStatus != null && targetQuest != null && targetQuest.Status < requiredStatus)
                                profileIssues.Add(new QuestStatusIssue(quest, targetQuest, (QuestStatus)requiredStatus));
                            break;

                        case QuestConditionType.TraderLoyalty:
                            var targetTrader = traders.GetValueOrDefault(condition.Target ?? "");
                            if (targetTrader != null && !(condition?.CheckRequiredValue(targetTrader.LoyaltyLevel) ?? true))
                            {
                                var requiredLoyaltyLevel = condition.GetNearestValue();
                                if (requiredLoyaltyLevel < 1)
                                    continue;
                                profileIssues.Add(new TraderLoyaltyIssue(quest, targetTrader, requiredLoyaltyLevel));
                            }
                            break;

                        case QuestConditionType.TraderStanding:
                            var targetTrader2 = traders.GetValueOrDefault(condition.Target ?? "");
                            if (targetTrader2 != null && !condition.CheckRequiredValue(targetTrader2.TraderStanding.Standing))
                            {
                                var requiredStanding = condition.GetNearestFloatValue();
                                if (requiredStanding < 0.01f)
                                    continue;
                                profileIssues.Add(new TraderStandingIssue(quest, targetTrader2, requiredStanding));
                            }
                            break;
                    }
                }
            }
        }
    }
}
