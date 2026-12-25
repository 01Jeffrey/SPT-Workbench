using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SPT_AKI_Profile_Editor.Views
{
    public class QuestsTabViewModel(IDialogManager dialogManager,
        RelayCommand reloadCommand,
        RelayCommand faqCommand,
        IWorker worker,
        IHelperModManager helperModManager) : PmcBindableViewModel
    {
        private readonly Dictionary<string, bool> questTypesExpander = [];
        private ObservableCollection<CharacterQuest> questsCollection = [];
        private string traderNameFilter;
        private string questNameFilter;
        private string questStatusFilter;
        private bool hasMissingQuests;
        private bool hasMissingEventQuests;
        private bool showInternal;
        public bool ShowInternal
        {
            get => showInternal;
            set
            {
                showInternal = value;
                OnPropertyChanged(nameof(ShowInternal));
                ApplyFilter();
            }
        }

        public string InternalLabel => AppLocalization.GetLocalizedString("quest_ui_toggle",
            (Profile?.Characters?.Pmc?.Quests?.Count(x => x.IsInternal) ?? 0).ToString());

        public static QuestStatus SetAllValue { get; set; } = QuestStatus.Success;

        public RelayCommand SetAllCommand => new(_ =>
        {
            foreach (var quest in QuestsCollection.Where(q => !q.IsInternal).ToArray())
                quest.Status = SetAllValue;
            ApplyFilter();
        });

        public static RelayCommand AddMissingQuests => new(_ => AddMissingQuest(false));

        public static RelayCommand AddMissingEventQuests => new(_ => AddMissingQuest(true));

        public string TraderNameFilter
        {
            get => traderNameFilter;
            set
            {
                traderNameFilter = value;
                OnPropertyChanged(nameof(TraderNameFilter));
                ApplyFilter();
            }
        }

        public string QuestNameFilter
        {
            get => questNameFilter;
            set
            {
                questNameFilter = value;
                OnPropertyChanged(nameof(QuestNameFilter));
                ApplyFilter();
            }
        }

        public string QuestStatusFilter
        {
            get => questStatusFilter;
            set
            {
                questStatusFilter = value;
                OnPropertyChanged(nameof(QuestStatusFilter));
                ApplyFilter();
            }
        }

        public RelayCommand ExpanderStateChanged => new(obj => UpdateExpanderGroups(obj as RoutedEventArgs));

        public RelayCommand ExpanderLoaded => new(obj => UpdateLoadedExpander(obj as RoutedEventArgs));

        public ObservableCollection<CharacterQuest> QuestsCollection
        {
            get => questsCollection;
            set
            {
                questsCollection = value;
                OnPropertyChanged(nameof(QuestsCollection));
            }
        }

        public RelayCommand RemoveQuestCommand => new(obj =>
        {
            if (obj is string qid)
                RemoveQuest(qid);
        });

        public RelayCommand OpenSettingsCommand
            => new(async obj => await dialogManager.ShowSettingsDialog(reloadCommand,
                                                                       faqCommand,
                                                                       worker,
                                                                       helperModManager,
                                                                       1));

        public bool HasMissingQuests
        {
            get => hasMissingQuests;
            set
            {
                hasMissingQuests = value;
                OnPropertyChanged(nameof(HasMissingQuests));
            }
        }

        public bool HasMissingEventQuests
        {
            get => hasMissingEventQuests;
            set
            {
                hasMissingEventQuests = value;
                OnPropertyChanged(nameof(HasMissingEventQuests));
            }
        }

        public override void ApplyFilter()
        {
            var pmc = Profile?.Characters?.Pmc;
            var quests = pmc?.Quests ?? [];
            HasMissingQuests = pmc?.MissingQuests(false).Any() == true;
            HasMissingEventQuests = pmc?.MissingQuests(true).Any() == true;
            OnPropertyChanged(nameof(InternalLabel));
            QuestsCollection = new(quests.Where(q => (ShowInternal || !q.IsInternal) && CanShow(q))
                .OrderBy(q => q.IsInternal));
        }

        private static void AddMissingQuest(bool isEvent)
            => Profile.Characters.Pmc.AddAllMisingQuests(isEvent);

        private async void RemoveQuest(string qid)
        {
            if (await dialogManager.YesNoDialog("remove_quest_title", "remove_quest_caption"))
                Profile?.Characters?.Pmc?.RemoveQuests([qid]);
        }

        private void UpdateExpanderGroups(RoutedEventArgs e)
        {
            if (e.Source is not Expander expander || expander.DataContext is not CollectionViewGroup group)
                return;
            var groupName = group.Name.ToString();
            if (!questTypesExpander.ContainsKey(groupName))
                questTypesExpander.Add(groupName, expander.IsExpanded);
            else
                questTypesExpander[groupName] = expander.IsExpanded;
        }

        private void UpdateLoadedExpander(RoutedEventArgs e)
        {
            if (e.Source is not Expander expander || expander.DataContext is not CollectionViewGroup group)
                return;
            var groupName = group.Name.ToString();
            questTypesExpander.TryAdd(groupName, true);
            expander.IsExpanded = questTypesExpander[groupName];
        }

        private bool CanShow(CharacterQuest quest)
        {
            return QuestNameContainsFilterText()
                && QuestTraderNameContainsFilterText()
                && QuestStatusContainsFilterText();

            bool QuestNameContainsFilterText()
            {
                return string.IsNullOrEmpty(QuestNameFilter)
                || quest.Qid?.Contains(QuestNameFilter, System.StringComparison.OrdinalIgnoreCase) == true
                || quest.LocalizedQuestName.Contains(QuestNameFilter, System.StringComparison.CurrentCultureIgnoreCase);
            }

            bool QuestTraderNameContainsFilterText()
            {
                return string.IsNullOrEmpty(TraderNameFilter)
                || quest.QuestTrader?.Contains(TraderNameFilter, System.StringComparison.OrdinalIgnoreCase) == true
                || quest.LocalizedTraderName.Contains(TraderNameFilter, System.StringComparison.CurrentCultureIgnoreCase);
            }

            bool QuestStatusContainsFilterText()
            {
                return string.IsNullOrEmpty(QuestStatusFilter)
                || QuestStatusValueConverter.GetString(quest.Status).Contains(QuestStatusFilter, System.StringComparison.CurrentCultureIgnoreCase)
                || quest.Status.ToString().Contains(QuestStatusFilter, System.StringComparison.CurrentCultureIgnoreCase);
            }
        }
    }
}
