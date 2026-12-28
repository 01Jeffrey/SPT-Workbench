using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class ArenaRewardTests
{
    public static void Run(JObject original)
    {
        const string knife = "6a39358c658f5889ba050ef3";
        var profile = AppData.Profile;
        string previous = profile.LoadedPath;
        var db = AppData.ServerDatabase;
        string runtime = ServerInstallation.Current();
        string file = Path.Combine(AppContext.BaseDirectory, "arena-sample.json");
        var sample = (JObject)original.DeepClone();
        var pmc = sample["characters"]["pmc"];
        pmc["BattlePassProgress"] = new JObject { ["test"] = new JObject { ["page"] = 4, ["claimed"] = new JArray("keep") } };
        pmc["BattlePassUniversalDocumentBalance"] = 99;
        pmc["battlePassDocumentLimitData"] = new JObject { ["limit"] = 7 };
        pmc["Achievements"] = new JObject();
        sample["customisationUnlocks"] = new JArray(new JObject { ["type"] = "suite", ["id"] = "keep",
            ["source"] = "default", ["unknown"] = 42 });
        sample["dialogues"] = new JObject { ["other"] = new JObject { ["messages"] = new JArray() } };
        foreach (var item in pmc["Inventory"]["items"].Where(i => (string)i["_tpl"] == knife).ToArray()) item.Remove();

        ArenaRewardEditor Load(JObject value)
        {
            File.WriteAllText(file, value.ToString());
            profile.Load(file);
            return new ArenaRewardEditor(profile, runtime, db);
        }
        JObject Save()
        {
            string output = Path.Combine(AppContext.BaseDirectory, "arena-output.json");
            var errors = profile.Save(file, output);
            Check(errors.Count == 0, string.Join(", ", errors.Select(e => e.Exception.Message)));
            return JObject.Parse(File.ReadAllText(output));
        }

        try
        {
            var arena = Load(sample);
            var pass = arena.Entries.Where(e => e.Group == ArenaRewardGroup.BattlePass).ToArray();
            var extra = arena.Entries.Where(e => e.Group == ArenaRewardGroup.ExtraClothing).ToArray();
            Check(pass.Length == 13 && pass.Count(e => e.Type == "suite") == 6 &&
                pass.Count(e => e.Type == "voice") == 2 && pass.Count(e => e.Type == "head") == 4 &&
                pass.Single(e => e.Type == "item").Id == knife, "pass grants, no trader offers");
            Check(extra.Length == 54 && extra.Count(e => e.Category == "上装") == 39 &&
                extra.Count(e => e.Category == "下装") == 15 && arena.Entries.Select(x => x.Id).Distinct().Count() == 67,
                "extra suits and uniqueness");
            Check(!profile.IsProfileChanged(), "loading changed profile");
            var first = pass.First(e => e.Type == "suite");
            Check(arena.Unlock(first.Id).Unlocks.Count == 1 && arena.Unlock(first.Id).Unlocks.Count == 0, "single unlock");
            var grants = arena.UnlockAll(ArenaRewardGroup.BattlePass);
            Check(grants.Unlocks.Count == 11 && grants.Mail.Single().TemplateId == knife &&
                extra.All(x => !arena.Owned().Contains(x.Id)) && arena.UnlockAll(ArenaRewardGroup.BattlePass).Mail.Count == 0, "pass scope or duplicate");
            var passSave = Save();
            arena = Load(passSave);
            Check(arena.UnlockAll(ArenaRewardGroup.BattlePass).Mail.Count == 0 && !profile.IsProfileChanged(), "unclaimed or pending mail duplicate");
            Check(arena.UnlockAll(ArenaRewardGroup.ExtraClothing).Unlocks.Count == 54 && arena.UnlockAll(ArenaRewardGroup.ExtraClothing).Unlocks.Count == 0, "extra selection");
            var saved = Save();
            var records = (JArray)saved["customisationUnlocks"];
            Check(records.Count == 67 && records.Skip(1).All(x => (string)x["source"] == "unlockedInGame") &&
                records.Skip(1).Select(x => (string)x["id"]).Distinct().Count() == 66, "stored cosmetic types");
            var unchanged = (JObject)saved.DeepClone();
            unchanged["customisationUnlocks"] = new JArray(records.First.DeepClone());
            ((JObject)unchanged["dialogues"]).Remove(PendingMailItem.SystemSenderId);
            Check(JToken.DeepEquals(unchanged, sample), "battle pass, equipment, quests or other progress changed");
            arena = Load(saved);
            Check(arena.Entries.All(e => arena.Owned().Contains(e.Id)), "missing after reload");
            db.AcquireAllClothing();
            var achievements = new AchievementEditor(profile, runtime, db);
            achievements.UnlockAll();
            Check(profile.CustomisationUnlocks.Select(x => x.Id).Distinct().Count() == profile.CustomisationUnlocks.Length &&
                !arena.UnlockAll(ArenaRewardGroup.BattlePass).Unlocks.Any() && !arena.UnlockAll(ArenaRewardGroup.ExtraClothing).Unlocks.Any(), "Arena first, clothing/achievement duplicate");

            arena = Load(sample);
            new AchievementEditor(profile, runtime, db).UnlockAll();
            db.AcquireAllClothing();
            profile.Characters.Pmc.Inventory.Items[0].Tpl = knife;
            profile.CustomisationUnlocks = [.. profile.CustomisationUnlocks, new CustomisationUnlock(first.Id) { Source = "achievement" }];
            Check(arena.Unlock(first.Id).Unlocks.Count == 0 && arena.UnlockAll(ArenaRewardGroup.BattlePass).Mail.Count == 0 &&
                profile.CustomisationUnlocks.Count(x => x.Id == first.Id) == 1, "inventory and existing grant");

            var prestige = profile.OpenPrestige();
            var endings = new EndingRewardEditor(profile, runtime, db);
            var hideout = new HideoutCustomizationCatalog(runtime, db);
            Check(endings.Groups.All(g => g.AchievementIcon == null || Path.GetFileName(Path.GetDirectoryName(g.AchievementIcon)) == "achievement"),
                "ending banner used instead of achievement icon");
            Console.WriteLine($"PASS Arena 13+54, no progress changes. Images: Arena {pass.Count(e => e.Image != null)}, " +
                $"ending icons {endings.Groups.Count(g => g.AchievementIcon != null)}, prestige badges {prestige.Tiers.Count(t => t.Badge != null)}, " +
                $"prestige previews {prestige.Tiers.Sum(t => t.Previews.Count)}, hideout {hideout.Options.Count(o => o.Preview != null)}.");
        }
        finally { profile.Load(previous); }
    }

    private static void Check(bool value, string reason)
    {
        if (!value) throw new Exception("Arena test failed: " + reason);
    }
}
