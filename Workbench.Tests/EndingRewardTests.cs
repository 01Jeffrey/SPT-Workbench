using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class EndingRewardTests
{
    private static readonly string[] ArenaSuits =
    [
        "5cdea42e7d6c8b0474535dad", "64ef3fa81a5f313cb144bf89",
        "675fd6dc7a57e0b2a00e340a", "675fd71c1c153e52f1050fd6",
        "675998aba378f89a3e089b5c", "67599889a378f89a3e089b5a"
    ];

    public static void Run(JObject original)
    {
        var db = AppData.ServerDatabase;
        string runtime = ServerInstallation.Current();
        var profile = AppData.Profile;
        string previous = profile.LoadedPath;
        string file = Path.Combine(AppContext.BaseDirectory, "ending-sample.json");
        var sample = (JObject)original.DeepClone();
        var pmc = sample["characters"]["pmc"];
        pmc["Achievements"] = new JObject();
        pmc["Ending"] = new JObject
        {
            ["current"] = "", ["achieved"] = new JArray(), ["display"] = "existing-display",
            ["available"] = new JObject { ["pve"] = new JArray("68a6e8c834a37e244710d516") }
        };
        sample["customisationUnlocks"] = new JArray(new JObject
            { ["id"] = "unknown", ["type"] = "suite", ["source"] = "other", ["test"] = true });
        sample["dialogues"] = new JObject { ["other"] = new JObject { ["messages"] = new JArray() } };

        EndingRewardEditor Load(JObject data)
        {
            File.WriteAllText(file, data.ToString());
            profile.Load(file);
            return new EndingRewardEditor(profile, runtime, db);
        }
        JObject Save()
        {
            string output = Path.Combine(AppContext.BaseDirectory, "ending-output.json");
            var errors = profile.Save(file, output);
            Check(errors.Count == 0, string.Join(", ", errors.Select(e => e.Exception.Message)));
            return JObject.Parse(File.ReadAllText(output));
        }
        try
        {
            var real = Load(original);
            var missing = real.Preview(real.Groups);
            Console.WriteLine($"Ending sample: {real.Selected.Count} groups selected, {missing.Unlocks.Count} cosmetics and {missing.Mail.Count} items missing across all groups.");
            var groups = Load(sample).Groups;
            var items = groups.SelectMany(g => g.Items).Select(i => i.TemplateId).ToHashSet();
            foreach (var item in pmc["Inventory"]["items"].Where(x => items.Contains((string)x["_tpl"])).ToList())
                item.Remove();
            var endings = Load(sample);
            var achievements = new AchievementEditor(profile, runtime, db);
            var suits = db.TraderSuits.Where(s => ArenaSuits.Contains(s.SuiteId)).ToList();
            Check(suits.Count == 6 && suits.All(s => !s.Boughted), "arena fixture");
            Check(achievements.Unlock("6514143d59647d2cb3213c93").Unlocks.Single().Id == ArenaSuits[0] &&
                achievements.Unlock("6529097eccf6aa5f8737b3d0").Unlocks.Single().Id == ArenaSuits[1] &&
                achievements.Unlock("675998a894008342eb04e47f").Unlocks.Count == 4, "individual Arena grants");
            Check(suits.All(s => s.Boughted), "achievement grants not visible in clothing");
            db.AcquireAllClothing();
            Check(ArenaSuits.All(id => profile.CustomisationUnlocks.Count(u => u.Id == id && u.Source == "achievement") == 1)
                && !profile.CustomisationUnlocks.Any(u => db.GlobalSuitIds.Contains(u.Id)), "bulk clothing duplicates");
            foreach (var suit in suits) suit.Boughted = false;
            Check(achievements.Repair().Unlocks.Select(u => u.Id).ToHashSet().SetEquals(ArenaSuits) &&
                achievements.Repair().RewardCount == 0, "repair missing Arena clothing");
            Load(Save());
            Check(suits.All(s => s.Boughted) && new AchievementEditor(profile, runtime, db).Repair().RewardCount == 0,
                "clothing reload");

            endings = Load(sample);
            db.AcquireAllClothing();
            achievements = new AchievementEditor(profile, runtime, db);
            Check(!achievements.UnlockAll().Unlocks.Any(u => u.IsSuitUnlock) &&
                ArenaSuits.All(id => profile.CustomisationUnlocks.Count(u => u.Id == id) == 1), "clothing first");
            var hideout = new HideoutCustomizationCatalog(runtime, db);
            hideout.Unlock(profile);
            endings = Load(Save());
            Check(endings.Selected.Count == 0 && endings.Repair().Mail.Count == 0 && !profile.IsProfileChanged(),
                "achievements, available endings or hideout cosmetics triggered repair");
            var afterHideout = endings.UnlockAll();
            Check(afterHideout.Unlocks.Count == 8 && afterHideout.Mail.Count == 8 &&
                afterHideout.Unlocks.All(u => u.Type is "dogTag" or "environment"), "hideout first");

            endings = Load(sample);
            var first = endings.Groups[0];
            var background = first.Cosmetics.Single(u => u.Type == "environment");
            Check(endings.UnlockReward(first.Id, background.Id).Unlocks.Count == 1 &&
                profile.PendingMails.Count == 0 && endings.Selected.Count == 0, "single background");
            var singleGroup = endings.Unlock(first.Id);
            Check(singleGroup.Unlocks.Count == 4 && singleGroup.Mail.Count == 2 &&
                endings.Selected.SetEquals([first.Id]) && endings.Repair().Mail.Count == 0, "one group only");
            var partial = Save();
            partial["customisationUnlocks"].First.Next.Remove();
            partial["dialogues"][PendingMailItem.SystemSenderId]["messages"][0]["rewardCollected"] = true;
            endings = Load(partial);
            var repair = endings.Repair();
            Check(endings.Selected.SetEquals([first.Id]) && repair.Unlocks.Count == 1 && repair.Mail.Count == 1 &&
                endings.Repair().Mail.Count == 0, "isolated repair after reload");
            var remaining = endings.UnlockAll();
            Check(remaining.Unlocks.Count == 15 && remaining.Mail.Count == 6 && endings.UnlockAll().Mail.Count == 0,
                "remaining groups and pending mail");
            var saved = Save();
            var records = saved["customisationUnlocks"].Skip(1).ToList();
            Check(records.Count == 20 && records.All(u => (string)u["source"] == "ending") &&
                records.Select(u => (string)u["id"]).Distinct().Count() == 20 &&
                records.Count(u => (string)u["type"] == "dogTag") == 4 &&
                records.Count(u => (string)u["type"] == "environment") == 4, "distinct ending cosmetics");
            var compare = (JObject)saved.DeepClone();
            ((JObject)compare["dialogues"]).Remove(PendingMailItem.SystemSenderId);
            compare["customisationUnlocks"] = new JArray(compare["customisationUnlocks"].First.DeepClone());
            Check(JToken.DeepEquals(compare, sample), "story, dialogues, profile or ending progress changed");
            endings = Load(saved);
            Check(endings.Selected.Count == 4 && endings.Repair().Mail.Count == 0 && !profile.IsProfileChanged(),
                "repeat after save");
            Check(hideout.Unlock(profile, records.Select(u => (string)u["id"])) == 0, "ending first");

            pmc["Ending"]["achieved"] = new JArray(groups[1].Id);
            pmc["Ending"]["current"] = groups[2].Id;
            endings = Load(sample);
            Check(endings.Groups[1].Achieved && !endings.Groups[1].Current &&
                endings.Groups[2].Current && !endings.Groups[2].Achieved, "current is distinct from achieved");
            profile.Characters.Pmc.Inventory.Items[0].Tpl = groups[1].Items[0].TemplateId;
            profile.PendingMails.Add(groups[2].Items[0]);
            Check(endings.Selected.SetEquals([groups[1].Id, groups[2].Id]) && endings.Repair().Mail.Count == 2 &&
                profile.CustomisationUnlocks.Length == 11, "achieved/current, inventory and mail scope");
            Console.WriteLine("PASS Arena clothing and ending rewards, scoped repair, no story progress changes.");
        }
        finally { profile.Load(previous); }
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception("Ending/Arena test failed: " + reason);
    }
}
