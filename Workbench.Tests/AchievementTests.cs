using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class AchievementTests
{
    public static void Run(JObject original)
    {
        string runtime = ServerInstallation.Current();
        string file = Path.Combine(AppContext.BaseDirectory, "achievements.json");
        var db = AppData.ServerDatabase;
        var profile = new Profile();
        var source = (JObject)original.DeepClone();
        var pmc = source["characters"]["pmc"];
        pmc["Achievements"] = new JObject { ["unknown"] = 123 };
        ((JObject)source["characters"]["scav"]).Remove("Achievements");
        pmc["Prestige"] = new JObject();
        pmc["Info"]["PrestigeLevels"]["pve"] = 0;
        pmc["UnlockedInfo"]["unlockedProductionRecipe"] = new JArray();
        source["customisationUnlocks"] = new JArray(new JObject { ["id"] = "other", ["type"] = "suite",
            ["source"] = "default", ["extra"] = 42 });
        source["dialogues"] = new JObject();

        AchievementEditor Load(JObject data)
        {
            File.WriteAllText(file, data.ToString());
            profile.Load(file);
            return new AchievementEditor(profile, runtime, db);
        }
        JObject Save()
        {
            var output = Path.Combine(AppContext.BaseDirectory, "achievement-output.json");
            var errors = profile.Save(file, output);
            Check(errors.Count == 0, string.Join(", ", errors.Select(e => e.Exception.Message)));
            return JObject.Parse(File.ReadAllText(output));
        }

        var editor = Load(original);
        var baseline = editor.UnlockAll(skipFuturePrestige: false);
        editor.Repair();
        var actual = Save();
        Check(JToken.DeepEquals(actual["characters"]["pmc"]["Info"], original["characters"]["pmc"]["Info"]) &&
            JToken.DeepEquals(actual["characters"]["pmc"]["Prestige"], original["characters"]["pmc"]["Prestige"]),
            "existing profile prestige changed");
        editor = Load(actual);
        Check(editor.UnlockAll().NewAchievements.Count == 0 && editor.Repair().RewardCount == 0, "real profile repeat");
        Console.WriteLine($"PASS Achievement sample: {baseline.NewAchievements.Count} new, {baseline.Mail.Count} items, " +
            $"{baseline.Unlocks.Count} cosmetics, {baseline.Recipes.Count} recipes.");
        editor = Load(source);
        Check(editor.Entries.Count == 133 && editor.Entries.Count(a => a.Hidden) == 25 &&
            editor.Entries.Count(a => a.Rewards.Count > 0) == 25, "merged template catalog");
        var templates = editor.Entries.SelectMany(a => a.Rewards).Where(r => (string)r["type"] == "Item")
            .Select(r => (string)r["items"][0]["_tpl"]).ToHashSet();
        var inventory = (JArray)pmc["Inventory"]["items"];
        foreach (var item in inventory.Where(x => templates.Contains((string)x["_tpl"])).ToArray()) item.Remove();
        editor = Load(source);
        var prestige = profile.OpenPrestige();
        Check(!profile.IsProfileChanged() && editor.Repair().RewardCount == 0 &&
            editor.Unlock("absent").NewAchievements.Count == 0 && !profile.IsProfileChanged(), "read-only and empty repair");
        Check(editor.Unlock("6512ea46f7a078264a4376e4").NewAchievements.Count == 1 && profile.IsProfileChanged(),
            "record-only edit not tracked");
        var one = Save();
        var stamp = one["characters"]["pmc"]["Achievements"]["6512ea46f7a078264a4376e4"];
        Check((long)stamp > 0 && one["characters"]["scav"]["Achievements"] == null, "single PMC achievement");
        stamp.Parent.Remove();
        Check(JToken.DeepEquals(source, one), "single unlock touched unrelated data");
        Check(editor.Unlock("6512ea46f7a078264a4376e4").NewAchievements.Count == 0, "repeat unlock");
        Check(editor.Unlock("68d3fe84757f8967ec09099b").Recipes.Count == 1 &&
            prestige.Preview(5).Recipes.Count == 0 && prestige.Preview(5).Achievements.Count == 4, "achievement before prestige");
        var all = editor.UnlockAll(skipFuturePrestige: false);
        Check(all.NewAchievements.Count == 131 && all.Mail.Count == 11 && all.Unlocks.Count == 18 &&
            all.Recipes.Count == 1 && all.Unsupported == 0, "all rewards and eligibility");
        Check(all.Mail.Select(x => x.TemplateId).ToHashSet().SetEquals(templates) &&
            all.Unlocks.All(u => u.Source == "achievement") && editor.Repair().RewardCount == 0 &&
            editor.UnlockAll().NewAchievements.Count == 0, "same-item and repeated rewards");
        var saved = Save();
        var completed = saved["characters"]["pmc"]["Achievements"];
        Check(completed.Count() == 133 && (long)completed["unknown"] == 123 &&
            (long)completed["6512ea46f7a078264a4376e4"] == (long)stamp &&
            (long)saved["characters"]["scav"]["Achievements"]["6527ee4a647c29201011defe"] > 0 &&
            completed["6527ee4a647c29201011defe"] == null, "timestamps, unknown IDs and Scav routing");
        foreach (string key in new[] { "Info", "Prestige", "Skills", "Hideout", "Inventory", "TarCoinBalance", "Quests" })
            Check(JToken.DeepEquals(pmc[key], saved["characters"]["pmc"][key]), "unexpected change to " + key);
        editor = Load(saved);
        Check(editor.Repair().RewardCount == 0 && !profile.IsProfileChanged() && JToken.DeepEquals(saved, Save()),
            "repeat after save and reload");

        // Simulate missing grants without changing earned timestamps. One item is already in the inventory.
        saved["customisationUnlocks"][1].Remove();
        saved["characters"]["pmc"]["UnlockedInfo"]["unlockedProductionRecipe"][0].Remove();
        var messages = saved["dialogues"][PendingMailItem.SystemSenderId]["messages"];
        messages[0]["rewardCollected"] = true;
        messages[1]["rewardCollected"] = true;
        editor = Load(saved);
        profile.Characters.Pmc.Inventory.Items[0].Tpl = (string)messages[0]["items"]["data"][0]["_tpl"];
        var repair = editor.Repair();
        Check(repair.NewAchievements.Count == 0 && repair.Mail.Count == 1 && repair.Unlocks.Count == 1 &&
            repair.Recipes.Count == 1 && editor.Repair().RewardCount == 0, "repair must only fill missing rewards");
        Check(JToken.DeepEquals(profile.Characters.Pmc.Achievements, completed), "repair changed timestamps");

        var missingSuit = (JObject)source.DeepClone();
        missingSuit["characters"]["pmc"]["Achievements"]["6514143d59647d2cb3213c93"] = 123456;
        editor = Load(missingSuit);
        Check(editor.Repair().Unlocks.Single().Id == "5cdea42e7d6c8b0474535dad", "existing achievement missing Adik");
        editor = Load(Save());
        Check(editor.Repair().RewardCount == 0 && !profile.IsProfileChanged(), "repeat Adik repair after reload");

        editor = Load(source);
        var hideout = new HideoutCustomizationCatalog(runtime, db);
        hideout.Unlock(profile);
        prestige = profile.OpenPrestige();
        prestige.Apply(6);
        prestige.UnlockPvp();
        var afterOtherPages = editor.UnlockAll();
        Check(afterOtherPages.NewAchievements.Count == 127 && afterOtherPages.Recipes.Count == 1 &&
            afterOtherPages.Unlocks.Count == 6 && afterOtherPages.Unlocks.All(u => u.IsSuitUnlock) &&
            prestige.Repair().Empty && prestige.PreviewPvp().Empty &&
            hideout.Unlock(profile) == 0 && editor.Repair().RewardCount == 0, "cross-page duplicate grants");
        var combined = Save();
        Check(combined["characters"]["pmc"]["Achievements"].Count() == 133 &&
            combined["characters"]["pmc"]["Prestige"].Count() == 6, "combined save lost records");
        Console.WriteLine("PASS Achievements: single, all, repair, cross-page unlocks and reload.");
    }

    private static void Check(bool valid, string detail)
    {
        if (!valid) throw new Exception("Achievement test failed: " + detail);
    }
}
