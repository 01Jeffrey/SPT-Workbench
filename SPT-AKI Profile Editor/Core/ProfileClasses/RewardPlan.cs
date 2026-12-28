using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal class RewardPlan
    {
        public List<CustomisationUnlock> Unlocks { get; } = [];
        public List<PendingMailItem> Mail { get; } = [];
        public List<CharacterHideoutProduction> Recipes { get; } = [];

        // The existing mail writer can only reproduce a single standalone item template.
        public static bool TryCreateMail(ServerDatabase db, JToken reward, string origin, out PendingMailItem mail,
            bool allowQuestItem = true)
        {
            mail = null;
            if (reward["items"] is not JArray { Count: 1 } items || items[0] is not JObject root ||
                !string.IsNullOrEmpty((string)root["parentId"]) || (string)root["_tpl"] is not string id ||
                !db.ItemsDB.TryGetValue(id, out var item) || item.Type != "Item" ||
                (!allowQuestItem && item.IsQuestItem)) return false;

            var upd = root["upd"] as JObject;
            int count = (int?)upd?["StackObjectsCount"] ?? (int?)reward["value"] ?? 1;
            if (count < 1) return false;
            mail = new PendingMailItem
            {
                TemplateId = item.Id, ItemName = item.LocalizedName, Count = count,
                FoundInRaid = (bool?)upd?["SpawnedInSession"] == true,
                MessageText = $"{origin} · {item.LocalizedName}"
            };
            return true;
        }

        public void Grant(Profile profile)
        {
            foreach (var recipe in Recipes) recipe.Added = true;
            if (Unlocks.Count > 0)
                profile.CustomisationUnlocks = [.. profile.CustomisationUnlocks, .. Unlocks];
            if (Mail.Count > 0)
            {
                profile.PendingMails.AddRange(Mail);
                profile.OnPropertyChanged(nameof(Profile.PendingMails));
            }
        }

        public static string FindRecipe(ServerDatabase db, JToken reward)
        {
            var matches = db.HideoutProduction.Where(x => x.UnlocksByQuest &&
                x.AreaType == (int)reward["traderId"] && x.EndProduct == (string)reward["items"][0]["_tpl"]).ToList();
            return matches.Count == 1 ? matches[0].Id : null;
        }
    }
}
