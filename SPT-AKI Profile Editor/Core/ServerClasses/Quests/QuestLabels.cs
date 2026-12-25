using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ServerClasses
{
    internal static class QuestLabels
    {
        private static string Text(string key) => AppData.AppLocalization.GetLocalizedString("quest_ui_" + key);

        internal static string Trader(string id)
        {
            var database = AppData.ServerDatabase;
            var name = database.LocalesGlobal?.GetValueOrDefault(id.Nickname());
            if (!string.IsNullOrWhiteSpace(name) && name != "trader_player" && name != id) return name;
            var nickname = database.TraderInfos?.GetValueOrDefault(id ?? "")?.Nickname;
            if (nickname == "trader_player" || name == "trader_player") return Text("player");
            if (!string.IsNullOrWhiteSpace(nickname) && nickname != id) return nickname;
            return Text("unknown_trader");
        }

        internal static void ResolveTitles(Dictionary<string, QuestData> quests, Dictionary<string, string> locales)
        {
            foreach (var (id, data) in quests)
            {
                var title = locales.GetValueOrDefault(data.NameKey ?? id.QuestName());
                if (string.IsNullOrWhiteSpace(title)) title = locales.GetValueOrDefault(id.QuestName());
                data.DisplayTitle = string.IsNullOrWhiteSpace(title) || title == id || title == id.QuestName() ? null : title.Trim();
                data.IsStoryStep = data.IsStoryQuest && data.DisplayTitle == null;
            }

            // SPT stores chapter steps as separate quests. The localized chapter's finish
            // requirements give the corresponding child IDs in objective order.
            foreach (var chapter in quests.Values.Where(q => q.IsStoryQuest && !q.IsStoryStep && q.DisplayTitle != null))
            {
                int number = 0;
                foreach (var condition in chapter.Conditions?.AvailableForFinish ?? [])
                {
                    if (condition.ConditionType != "Quest" || condition.Target is not string target) continue;
                    number++;
                    if (!quests.TryGetValue(target, out var step) || step.DisplayTitle != null) continue;
                    step.IsStoryStep = true;
                    step.DisplayTitle = $"{chapter.DisplayTitle} · {Text("step")} {number:00}";
                }
            }

            var counters = new Dictionary<string, int>();
            foreach (var pair in quests.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var quest = pair.Value;
                if (quest.DisplayTitle != null) continue;
                string kind = Text(quest.Hidden ? "hidden" : quest.IsStoryStep ? "step" : "unnamed");
                string objective = quest.Objective switch
                {
                    "Exploration" or "Discover" => Text("explore"),
                    "Elimination" => Text("eliminate"),
                    "PickUp" => Text("collect"),
                    "Merchant" => Text("trade"),
                    _ => null
                };
                string label = objective == null ? kind : $"{kind} · {objective}";
                int number = counters[label] = counters.GetValueOrDefault(label) + 1;
                quest.DisplayTitle = $"{label} {number:00}";
            }
        }
    }
}
