using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class PrestigeTests
{
    public static void Run(JObject sample)
    {
        var profile = new Profile();
        string file = Path.Combine(AppContext.BaseDirectory, "prestige.json");
        var tiers = PrestigeTier.Load(ServerInstallation.Current(), AppData.ServerDatabase);
        var source = (JObject)sample.DeepClone();
        var pmc = source["characters"]["pmc"];
        var info = pmc["Info"];
        info["PrestigeLevels"] = new JObject { ["regular"] = 2, ["pve"] = 0 };
        info["PrestigeLevel"] = 2;
        info["PrestigeGameMode"] = info["SelectedPrestigeGameMode"] = "regular";
        pmc["Prestige"] = new JObject();
        pmc["Achievements"] = new JObject { ["test-achievement"] = 123 };
        source["characters"]["scav"]["Achievements"] = new JObject();
        pmc["TarCoinBalance"] = 7;
        pmc["Skills"]["Common"].First(x => (string)x["Id"] == "Charisma")["Progress"] = 100;
        pmc["UnlockedInfo"]["unlockedProductionRecipe"] = new JArray();
        source["spt"]["extraRepeatableQuests"] = new JObject { ["other"] = 4 };
        source["dialogues"] = new JObject();
        source["customisationUnlocks"] = new JArray(new JObject
            { ["id"] = "test-outfit", ["type"] = "suite", ["source"] = "default", ["extra"] = true });
        var items = tiers.SelectMany(t => t.Items).Select(i => i.TemplateId).ToHashSet();
        var pvpItems = tiers.SelectMany(t => t.Pvp.Items).Select(i => i.TemplateId).ToHashSet();
        Check(pvpItems.Count == 11 && !items.Overlaps(pvpItems) &&
            tiers.All(t => t.Pvp.MissingTemplates == 0) &&
            tiers.SelectMany(t => t.Pvp.Unlocks).Select(x => x.Id).ToHashSet().Count == 10 &&
            !tiers.SelectMany(t => t.Unlocks).Select(x => x.Id).Intersect(
                tiers.SelectMany(t => t.Pvp.Unlocks).Select(x => x.Id)).Any(), "distinct PvP templates");
        var inventory = (JArray)pmc["Inventory"]["items"];
        foreach (var item in inventory.Where(x => items.Contains((string)x["_tpl"]) ||
            pvpItems.Contains((string)x["_tpl"])).ToArray()) item.Remove();

        void Load(JObject data)
        {
            File.WriteAllText(file, data.ToString());
            profile.Load(file);
        }
        JObject Save()
        {
            var errors = profile.Save(file);
            Check(errors.Count == 0, string.Join(", ", errors.Select(e => e.Exception.Message)));
            return JObject.Parse(File.ReadAllText(file));
        }

        Load(source);
        var editor = profile.OpenPrestige();
        Check(editor.UnlockPvp().Empty && !profile.IsProfileChanged(), "level zero PvP");
        Check(editor.Level == 0 && editor.Repair().Empty && !profile.IsProfileChanged(), "viewing or checking level 0 changed data");
        Check(editor.Preview(6).Coins == 600 && !profile.IsProfileChanged(), "preview was not read-only");
        editor.Apply(2);
        Check(editor.PreviewPvp().Unlocks.Count == 2 && editor.PreviewPvp().Mail.Count == 3 &&
            profile.PendingMails.Count == 5, "PvP preview should follow applied level and be read-only");
        var result = editor.Apply(6);
        Check(result.Coins == 500 && profile.PendingMails.Count == 17 && profile.IsProfileChanged(), "multi-step rewards");
        Check(editor.Repair().Empty && editor.Apply(6).Empty, "repeat before save");
        var saved = Save();
        var after = saved["characters"]["pmc"];
        Check((int)after["Info"]["PrestigeLevel"] == 6 && (int)after["Info"]["PrestigeLevels"]["pve"] == 6 &&
            (int)after["Info"]["PrestigeLevels"]["regular"] == 2 && (string)after["Info"]["SelectedPrestigeGameMode"] == "pve" &&
            (string)after["Info"]["PrestigeGameMode"] == "pve", "PvE display or regular counter");
        Check(tiers.All(t => (long)after["Prestige"][t.Id] > 0 &&
            JToken.DeepEquals(after["Prestige"][t.Id], after["Achievements"][t.Achievement])), "level records or achievements");
        Check((int)after["Achievements"]["test-achievement"] == 123 && (bool)saved["customisationUnlocks"][0]["extra"] &&
            saved["customisationUnlocks"].Count(x => (string)x["source"] == "prestige") == 34, "customisations or unknown data");
        Check((int)after["TarCoinBalance"] == 607 &&
            (float)after["Skills"]["Common"].First(x => (string)x["Id"] == "Charisma")["Progress"] == 700, "coins or skill");
        Check(after["UnlockedInfo"]["unlockedProductionRecipe"].Values<string>().Contains("68f68abd75ecb35e20030e85") &&
            tiers[1].ExtraQuests.Keys.All(k => (int)saved["spt"]["extraRepeatableQuests"][k] == 1), "recipe or extra quests");
        Check(JToken.DeepEquals(source["characters"]["scav"], saved["characters"]["scav"]) &&
            JToken.DeepEquals(pmc["Inventory"], after["Inventory"]) && JToken.DeepEquals(pmc["Hideout"], after["Hideout"]) &&
            JToken.DeepEquals(pmc["Quests"], after["Quests"]), "unrelated changes");
        profile.Load(file);
        editor = profile.OpenPrestige();
        Check(editor.Repair().Empty && !profile.IsProfileChanged() && JToken.DeepEquals(saved, Save()), "repeat after reload");

        var pvp = editor.UnlockPvp();
        Check(pvp.Unlocks.Count(u => u.Type == "dogTag") == 6 && pvp.Unlocks.Count(u => u.Type == "shootingRangeMark") == 4 &&
            pvp.Mail.Count == 11 && pvp.Mail.All(m => pvpItems.Contains(m.TemplateId)) &&
            pvp.Mail.Any(m => m.TemplateId == "68f244ae22c8979ee308f4d8") &&
            pvp.Coins == 0 && pvp.Charisma == 0 && pvp.Achievements.Count == 0 && profile.IsProfileChanged(),
            "PvP-only rewards");
        Check(editor.UnlockPvp().Empty && editor.Repair().Empty, "duplicate PvP or PvE before save");
        var withPvp = Save();
        var unchanged = (JObject)withPvp.DeepClone();
        unchanged["dialogues"] = saved["dialogues"];
        unchanged["customisationUnlocks"] = saved["customisationUnlocks"];
        Check(JToken.DeepEquals(saved, unchanged) &&
            JToken.DeepEquals(saved["customisationUnlocks"], new JArray(withPvp["customisationUnlocks"].Take(saved["customisationUnlocks"].Count()))) &&
            withPvp.SelectTokens("dialogues.*.messages[*].items.data[*]._tpl").Count() == 28, "PvP touched unrelated data");
        profile.Load(file);
        editor = profile.OpenPrestige();
        Check(editor.UnlockPvp().Empty && editor.Repair().Empty && !profile.IsProfileChanged(), "duplicate PvP after reload");

        // PvP first: an owned poster, a queued dagger and a target already unlocked via hideout.
        var partial = (JObject)source.DeepClone();
        partial["characters"]["pmc"]["Info"]["PrestigeLevels"]["pve"] = 6;
        ((JArray)partial["customisationUnlocks"]).Add(new JObject
            { ["id"] = "6841c50c3fcc417de40a676a", ["source"] = "unlockedInGame", ["type"] = "shootingRangeMark" });
        Load(partial);
        editor = profile.OpenPrestige();
        profile.Characters.Pmc.Inventory.Items[0].Tpl = "6759bb94b8913ff13e049669";
        profile.PendingMails.Add(new PendingMailItem { TemplateId = "674d90b55704568fe60bc8f5", Count = 1 });
        var remaining = editor.UnlockPvp();
        Check(remaining.Mail.Count == 9 && remaining.Unlocks.Count == 9 && editor.UnlockPvp().Empty &&
            editor.Preview(6).Mail.Count == 17 && editor.Preview(6).Unlocks.Count == 34,
            "PvP deduplication must leave unclaimed PvE rewards intact");
        Console.WriteLine("PASS PvP prestige variants, level gating, shared rewards and repeat after reload.");

        // A higher existing quest count, an expired mail and a collected item still held in inventory.
        var quests = (JObject)saved["spt"]["extraRepeatableQuests"];
        quests.Remove(tiers[1].ExtraQuests.Keys.First());
        quests[tiers[1].ExtraQuests.Keys.Last()] = 3;
        ((JObject)after["Achievements"]).Remove(tiers[2].Achievement);
        ((JObject)after["Prestige"]).Remove(tiers[3].Id);
        saved["customisationUnlocks"][1].Remove();
        after["UnlockedInfo"]["unlockedProductionRecipe"] = new JArray();
        var messages = saved["dialogues"][PendingMailItem.SystemSenderId]["messages"];
        messages[0]["rewardCollected"] = true;
        messages[1]["rewardCollected"] = true;
        messages[2]["dt"] = 1;
        messages[2]["maxStorageTime"] = 3600;
        after["TarCoinBalance"] = 0;
        var inventoryItem = after["Inventory"]["items"][0];
        inventoryItem["_tpl"] = tiers[0].Items[0].TemplateId;
        Load(saved);
        editor = profile.OpenPrestige();
        var repair = editor.Repair();
        Check(repair.Coins == 0 && repair.Charisma == 0 && repair.ExtraQuests.Count == 1 && repair.Recipes.Count == 1 &&
            repair.Records.Count == 1 && repair.Achievements.Count == 1 && repair.Unlocks.Count == 1 &&
            repair.Mail.Count == 2 && repair.Mail[0].TemplateId == tiers[0].Items[1].TemplateId &&
            repair.Mail[1].TemplateId == tiers[1].Items[0].TemplateId &&
            editor.Level == 6 && editor.Repair().Empty, "repair or duplicate detection");
        var repaired = Save();
        Check((int)repaired["spt"]["extraRepeatableQuests"][tiers[1].ExtraQuests.Keys.Last()] == 3 &&
            (int)repaired["spt"]["extraRepeatableQuests"]["other"] == 4 &&
            (int)repaired["characters"]["pmc"]["TarCoinBalance"] == 0 &&
            JToken.DeepEquals(after["Info"], repaired["characters"]["pmc"]["Info"]) &&
            JToken.DeepEquals(after["Skills"], repaired["characters"]["pmc"]["Skills"]) &&
            JToken.DeepEquals(after["Prestige"][tiers[0].Id], repaired["characters"]["pmc"]["Prestige"][tiers[0].Id]),
            "repair overwrote existing data");
        profile.Load(file);
        editor = profile.OpenPrestige();
        Check(editor.Repair().Empty && !profile.IsProfileChanged(), "repair after save");
        editor.Apply(1);
        var reduced = Save();
        Check(reduced["characters"]["pmc"]["Prestige"].Count() == 1 &&
            JToken.DeepEquals(reduced["characters"]["pmc"]["Achievements"], repaired["characters"]["pmc"]["Achievements"]),
            "lowering should retain achievements");
        profile.Load(file);
        editor = profile.OpenPrestige();
        var restored = editor.Apply(6);
        Check(restored.Coins == 0 && restored.Charisma == 0 && restored.Mail.Count == 0, "downgrade/re-up credited twice");

        // The displayed PvE counter can disagree with the prefix used by the server.
        var conflict = (JObject)source.DeepClone();
        var broken = conflict["characters"]["pmc"];
        broken["Info"]["PrestigeLevels"]["pve"] = 2;
        broken["Prestige"]["unknown"] = 123;
        foreach (var t in tiers) broken["Prestige"][t.Id] = 1000 + t.Level;
        Load(conflict);
        editor = profile.OpenPrestige();
        Check(editor.HasConflict && editor.ContinuousLevel == 6 && editor.HighestLevel == 6 &&
            editor.Preview(3).RemovedRecords.Count == 3, "missing excess-record warning");
        try { editor.Repair(); throw new Exception("Repair silently removed excess history."); }
        catch (InvalidDataException) { }
        Check(!profile.IsProfileChanged() && editor.Apply(3).Coins == 0 && !editor.HasConflict, "resolve against target");
        var aligned = Save()["characters"]["pmc"];
        Check((int)aligned["Info"]["PrestigeLevels"]["pve"] == 3 && (int)aligned["Prestige"]["unknown"] == 123 &&
            tiers.Take(3).All(t => (int)aligned["Prestige"][t.Id] == 1000 + t.Level) &&
            tiers.Skip(3).All(t => aligned["Prestige"][t.Id] == null &&
                (int)aligned["Achievements"][t.Achievement] == 1000 + t.Level), "preserve history when realigning");
        profile.Load(file);
        editor = profile.OpenPrestige();
        Check(!editor.HasConflict && editor.ContinuousLevel == 3 && editor.Apply(6).Coins == 0, "re-credit on realignment");

        broken["Info"]["PrestigeLevels"]["pve"] = 3;
        broken["Prestige"] = new JObject { [tiers[0].Id] = 234 };
        Load(conflict);
        editor = profile.OpenPrestige();
        editor.Apply(1);
        Save();
        profile.Load(file);
        result = profile.OpenPrestige().Apply(3);
        Check(result.Coins == 0 && result.Charisma == 0, "partial 3 to 1 to 3 re-credited");
        broken["Prestige"][tiers[2].Id] = 567;
        broken["Info"]["SelectedPrestigeGameMode"] = "pve";
        broken["Info"]["PrestigeLevel"] = 1;
        Load(conflict);
        editor = profile.OpenPrestige();
        Check(editor.DisplayMismatch && editor.ContinuousLevel == 1 && editor.HighestLevel == 3, "gap or stale badge");
        var gap = editor.Repair();
        Check(gap.Records.Count == 1 && gap.Coins == 0 && !editor.HasConflict, "fill missing tier");
        aligned = Save()["characters"]["pmc"];
        Check((int)aligned["Info"]["PrestigeLevel"] == 3 && (int)aligned["Prestige"][tiers[2].Id] == 567,
            "repair displayed level without losing timestamps");

        foreach (string defect in new[] { "wrong mode", "missing mode", "missing level", "wrong level" })
        {
            var badge = (JObject)conflict.DeepClone();
            badge["characters"]["pmc"] = aligned.DeepClone();
            var badgeInfo = (JObject)badge["characters"]["pmc"]["Info"];
            if (defect == "wrong mode") badgeInfo["PrestigeGameMode"] = "regular";
            if (defect == "missing mode") badgeInfo.Remove("PrestigeGameMode");
            if (defect == "missing level") badgeInfo.Remove("PrestigeLevel");
            if (defect == "wrong level") badgeInfo["PrestigeLevel"] = 2;
            Load(badge);
            editor = profile.OpenPrestige();
            Check(editor.HasConflict && editor.Preview(3).RefreshBadge && !profile.IsProfileChanged(), defect);
            Check(editor.Repair().RefreshBadge && !editor.HasConflict, "unrepaired badge: " + defect);
            var fixedInfo = Save()["characters"]["pmc"]["Info"];
            Check(JToken.DeepEquals(fixedInfo, aligned["Info"]), "unexpected info changes: " + defect);
            profile.Load(file);
            Check(!profile.OpenPrestige().HasConflict && profile.OpenPrestige().Repair().Empty, "badge reload: " + defect);
        }

        Load(source);
        Check(!profile.OpenPrestige().HasConflict && profile.OpenPrestige().Repair().Empty &&
            JToken.DeepEquals(Save()["characters"]["pmc"]["Info"], info), "preserve a selected regular badge");
        profile.Load(file);
        var achievements = new AchievementEditor(profile, ServerInstallation.Current(), AppData.ServerDatabase);
        var safe = achievements.UnlockAll();
        Check(safe.NewAchievements.Count == 127 && tiers.All(t => !profile.Characters.Pmc.Achievements.ContainsKey(t.Achievement)),
            "safe bulk unlock included future prestige");
        Save();
        profile.Load(file);
        editor = profile.OpenPrestige();
        result = editor.Apply(6);
        Check(result.Coins == 600 && result.Charisma == 600 && editor.Repair().Empty, "achievement-first credits");
        Load(source);
        achievements = new AchievementEditor(profile, ServerInstallation.Current(), AppData.ServerDatabase);
        profile.OpenPrestige().Apply(2);
        achievements.UnlockAll();
        Check(tiers.Skip(2).All(t => !profile.Characters.Pmc.Achievements.ContainsKey(t.Achievement)) &&
            achievements.UnlockAll(skipFuturePrestige: false).NewAchievements.Count == 4 &&
            profile.OpenPrestige().Apply(6).Coins == 0, "explicit all must respect prior completion evidence");
        Console.WriteLine("PASS Prestige conflict, missing records, downgrade, badge and both bulk achievement modes.");

        source["spt"]["pendingPrestige"] = new JObject();
        Load(source);
        try { profile.OpenPrestige(); throw new Exception("Pending prestige accepted."); }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS PvE prestige, rewards, repair, persistence and idempotence.");
    }

    private static void Check(bool valid, string detail)
    {
        if (!valid) throw new Exception("Prestige test failed: " + detail);
    }
}
