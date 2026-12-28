using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class RewardContextTests
{
    private sealed class TestClock(long seconds) : TimeProvider
    {
        public long Seconds { get; set; } = seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }

    public static void Run(JObject sample)
    {
        var clock = new TestClock(1000);
        var profile = new Profile { Clock = clock };
        var db = AppData.ServerDatabase;
        string runtime = ServerInstallation.Current();
        string file = Path.Combine(AppContext.BaseDirectory, "reward-context.json");
        var source = (JObject)sample.DeepClone();
        var pmc = source["characters"]["pmc"];
        pmc["Info"]["PrestigeLevels"]["pve"] = 1;
        pmc["Info"]["PrestigeLevel"] = 1;
        pmc["Prestige"] = new JObject { [PrestigeTier.Load(runtime, db)[0].Id] = 987 };
        pmc["Achievements"] = new JObject { ["675998a894008342eb04e47f"] = 111 };
        source["customisationUnlocks"] = new JArray();
        var messages = new JArray();
        source["dialogues"] = new JObject { ["test"] = new JObject { ["messages"] = messages } };
        void Load()
        {
            File.WriteAllText(file, source.ToString());
            profile.Load(file);
        }

        Load();
        var first = profile.OpenPrestige().Tiers[0];
        string arenaItem = new ArenaRewardEditor(profile, runtime, db).Entries.Single(x => x.Item != null).Id;
        string endingItem = new EndingRewardEditor(profile, runtime, db).Groups[0].Items[0].TemplateId;
        const string armband = "67614b3ab8c060ebb204b106";
        string[] ids = [first.Items[0].TemplateId, first.Pvp.Items[0].TemplateId, armband, arenaItem, endingItem];
        foreach (var entry in pmc["Inventory"]["items"].Where(x => ids.Contains((string)x["_tpl"])).ToArray())
            entry.Remove();
        foreach (var lifetime in new[] { 10, 2 })
        foreach (var id in ids)
            messages.Add(new JObject
            {
                ["dt"] = 1000, ["maxStorageTime"] = lifetime, ["hasRewards"] = true,
                ["items"] = new JObject { ["data"] = new JArray(new JObject { ["_tpl"] = id }) }
            });
        Load();
        var prestige = profile.OpenPrestige();
        var achievements = new AchievementEditor(profile, runtime, db);
        var arena = new ArenaRewardEditor(profile, runtime, db);
        var endings = new EndingRewardEditor(profile, runtime, db);
        clock.Seconds = 1003;
        Check(ids.All(profile.Rewards.OwnedItems().Contains) &&
            !prestige.Preview(1).Mail.Any(x => x.TemplateId == ids[0]) && achievements.PreviewRepair().Mail.Count == 0 &&
            arena.Owned().Contains(arenaItem) && !profile.IsProfileChanged(), "last valid message should block reissue");
        clock.Seconds = 1009;
        Check(profile.NextMailExpiry() == TimeSpan.FromSeconds(2) && ids.All(profile.Rewards.OwnedItems().Contains),
            "expiry timer before the last second");
        clock.Seconds = 1010;
        Check(profile.NextMailExpiry() == TimeSpan.FromSeconds(1) && ids.All(profile.Rewards.OwnedItems().Contains) &&
            prestige.Preview(1).Mail.All(x => x.TemplateId != ids[0]) && achievements.PreviewRepair().Mail.Count == 0 &&
            arena.Unlock(arenaItem).Mail.Count == 0 && endings.UnlockReward(endings.Groups[0].Id, endingItem).Mail.Count == 0 &&
            !profile.IsProfileChanged(), "items are still claimable in the last second");
        clock.Seconds = 1011;
        Check(profile.NextMailExpiry() == null && !profile.Rewards.OwnedItems().Overlaps(ids), "first expired second");
        Check(profile.OpenPrestige().Repair().Mail.Any(x => x.TemplateId == ids[0]) &&
            prestige.UnlockPvp().Mail.Any(x => x.TemplateId == ids[1]) &&
            achievements.Repair().Mail.Single().TemplateId == armband &&
            arena.Unlock(arenaItem).Mail.Count == 1 &&
            endings.UnlockReward(endings.Groups[0].Id, endingItem).Mail.Count == 1, "expiry without reload");
        Check(ids.All(id => profile.PendingMails.Count(m => m.TemplateId == id) == 1) &&
            prestige.Repair().Empty && achievements.Repair().RewardCount == 0, "pending mail duplicate");
        foreach (long lifetime in new[] { 0L, long.MaxValue })
        {
            foreach (var message in messages) message["maxStorageTime"] = lifetime;
            Load();
            Check(profile.NextMailExpiry() == null && ids.All(profile.Rewards.OwnedItems().Contains),
                "unlimited or overflowing lifetime");
        }
        clock.Seconds = 1001;
        foreach (var message in messages) message["hasRewards"] = false;
        Load();
        Check(!profile.Rewards.OwnedItems().Overlaps(ids), "mail without rewards blocked repair");

        var hideout = new HideoutCustomizationCatalog(runtime, db);
        foreach (bool wipe in new[] { false, true })
        {
            source["info"]["wipe"] = wipe;
            source["spt"]["pendingPrestige"] = wipe ? null : new JObject();
            Load();
            void Blocked(Action action)
            {
                try { action(); throw new Exception("Unsafe profile accepted"); }
                catch (InvalidDataException e) when (e.Message.Contains("结算")) { }
            }
            Blocked(() => profile.OpenPrestige());
            Blocked(() => new AchievementEditor(profile, runtime, db));
            Blocked(() => new ArenaRewardEditor(profile, runtime, db));
            Blocked(() => new EndingRewardEditor(profile, runtime, db));
            Blocked(() => hideout.Unlock(profile));
            Check(!profile.IsProfileChanged(), "blocked profile changed");
        }
        var reward = new JObject { ["items"] = new JArray(new JObject { ["_tpl"] = arenaItem, ["parentId"] = "child" }) };
        Check(!RewardPlan.TryCreateMail(db, reward, "test", out _), "orphan attachment");
        ((JArray)reward["items"]).Add(new JObject { ["_tpl"] = armband });
        Check(!RewardPlan.TryCreateMail(db, reward, "test", out _), "multiple item template");
        Console.WriteLine("PASS Live mail expiry, pending queue, invalid attachments and pending wipe guards.");
    }

    private static void Check(bool value, string reason)
    {
        if (!value) throw new Exception("Reward context: " + reason);
    }
}
