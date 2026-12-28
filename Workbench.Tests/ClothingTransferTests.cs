using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using SPT_AKI_Profile_Editor.Core.ProgressTransfer;
using System;
using System.IO;
using System.Linq;

internal static class ClothingTransferTests
{
    public static void Run(JObject original)
    {
        string runtime = ServerInstallation.Current();
        var db = AppData.ServerDatabase;
        var settings = new SettingsModel();
        settings.ChangeAll(false);
        settings.Clothing = true;
        string path = Path.Combine(AppContext.BaseDirectory, "transfer-source.json");
        string transfer = Path.Combine(AppContext.BaseDirectory, "clothing-export.json");
        var sample = (JObject)original.DeepClone();
        sample["characters"]["pmc"]["Achievements"] = new JObject();
        sample["customisationUnlocks"] = new JArray();
        const string achievement = "675998a894008342eb04e47f";
        const string jacket = "675fd6dc7a57e0b2a00e340a";
        var source = new Profile();
        var target = new Profile();
        void Load(Profile profile)
        {
            File.WriteAllText(path, sample.ToString());
            profile.Load(path);
        }

        Load(source);
        var fromAchievements = new AchievementEditor(source, runtime, db);
        var suits = fromAchievements.Unlock(achievement).Unlocks;
        Check(suits.Count == 4, "missing achievement suits");
        ProgressTransferService.ExportProgress(settings, source, transfer);
        var exported = ProgressTransferService.ReadProgress(transfer);
        Check(exported.Clothing.ToHashSet().SetEquals(suits.Select(x => x.Id)), "missing exported achievements");

        Load(target);
        var arena = new ArenaRewardEditor(target, runtime, db);
        arena.UnlockAll(ArenaRewardGroup.ExtraClothing);
        ProgressTransferService.ImportProgress(settings, target, transfer);
        Check(target.CustomisationUnlocks.Length == 58 &&
            target.CustomisationUnlocks.Count(x => x.Source == "achievement") == 4, "merge or provenance");
        var achievements = new AchievementEditor(target, runtime, db);
        Check(achievements.Unlock(achievement).Unlocks.Count == 0, "import then unlock duplicated suits");
        ProgressTransferService.ImportProgress(settings, target, transfer);
        Check(target.CustomisationUnlocks.Length == 58, "repeated import");
        var preview = ProgressTransferService.PlanClothing(target, exported, true);
        // No battle pass, weapon templates or character inventory in this catalog.
        string clothingOnly = Path.Combine(AppContext.BaseDirectory, "clothing-only");
        string templates = Path.Combine("SPT_Data", "database", "templates");
        Directory.CreateDirectory(Path.Combine(clothingOnly, templates));
        string customization = Path.Combine(templates, "customization.json");
        File.Copy(Path.Combine(runtime, customization), Path.Combine(clothingOnly, customization), true);
        var catalog = new ArenaClothingCatalog(clothingOnly, db);
        Check(catalog.ExtraSuitIds.SetEquals(arena.Entries.Where(e => e.Group == ArenaRewardGroup.ExtraClothing)
            .Select(e => e.Id)), "transfer and Arena suit catalogs differ");
        Check(preview.RemovedIds.Length == 54 && catalog.CountExtraClothing(preview.RemovedIds) == 54 &&
            target.CustomisationUnlocks.Length == 58,
            "overwrite preview must be read-only");
        settings.ReplaceClothing = true;
        ProgressTransferService.ImportProgress(settings, target, transfer);
        Check(target.CustomisationUnlocks.Length == 4, "explicit overwrite");
        settings.ReplaceClothing = false;

        sample["customisationUnlocks"] = new JArray(new JObject
            { ["id"] = jacket, ["type"] = "suite", ["source"] = "unlockedInGame", ["extra"] = 42 });
        Load(target);
        Check(new AchievementEditor(target, runtime, db).Unlock(achievement).Unlocks.Count == 3, "clothing first");
        ProgressTransferService.ImportProgress(settings, target, transfer);
        var retained = target.CustomisationUnlocks.Single(x => x.Id == jacket);
        Check(retained.IsManualSuitUnlock && (int)JObject.FromObject(retained)["extra"] == 42, "existing metadata lost");
        ProgressTransferService.ExportProgress(settings, target, transfer);
        sample["customisationUnlocks"] = new JArray();
        Load(source);
        ProgressTransferService.ImportProgress(settings, source, transfer);
        Check(source.CustomisationUnlocks.Length == 4 &&
            (int)JObject.FromObject(source.CustomisationUnlocks.Single(x => x.Id == jacket))["extra"] == 42,
            "cross-profile metadata lost");

        File.WriteAllText(transfer, new JObject { ["Clothing"] = new JArray(jacket, jacket, db.GlobalSuitIds.First()) }.ToString());
        Load(source);
        ProgressTransferService.ImportProgress(settings, source, transfer);
        Check(source.CustomisationUnlocks.Single().Id == jacket, "legacy ID array or global deduplication");
        File.WriteAllText(transfer, "{\"Clothing\":[]}");
        ProgressTransferService.ImportProgress(settings, target, transfer);
        Check(target.CustomisationUnlocks.Length == 4, "empty merge");
        settings.ReplaceClothing = true;
        ProgressTransferService.ImportProgress(settings, target, transfer);
        Check(target.CustomisationUnlocks.Length == 3 && target.CustomisationUnlocks.All(u => u.Source == "achievement"),
            "overwrite removed earned suits");
        CheckGlobalAuthorizations(runtime, target);
        Console.WriteLine("PASS Clothing export, legacy import, safe merge, independent overwrite preview and source preservation.");
    }

    private static void CheckGlobalAuthorizations(string runtime, Profile profile)
    {
        var db = AppData.ServerDatabase;
        string fixture = Path.Combine(AppContext.BaseDirectory, "test-storage.json");
        string original = Path.Combine(runtime, "SPT_Data", "database", "templates", "customisationStorage.json");
        var ids = db.GlobalCustomizationIds;
        var suits = db.GlobalSuitIds;
        var before = AppData.Profile.CustomisationUnlocks;
        try
        {
            var suit = db.TraderSuits.First(s => s.CanEdit);
            File.WriteAllText(fixture, new JArray(
                new JObject { ["id"] = suit.SuiteId, ["type"] = "suite" },
                new JObject { ["id"] = "wall", ["type"] = "wall" }).ToString());
            db.LoadGlobalCustomizations(fixture);
            Check(db.GlobalCustomizationIds.SetEquals([suit.SuiteId, "wall"]) &&
                db.GlobalSuitIds.SetEquals([suit.SuiteId]) && !suit.CanEdit && suit.Boughted, "stale global grants");

            void Blocked(Action action)
            {
                try { action(); throw new Exception("Missing global grants allowed an edit."); }
                catch (InvalidDataException ex) when (ex.Message.Contains("customisationStorage.json")) { }
            }
            File.WriteAllText(fixture, """[{"type":"suite","id":"partial"},{}]""");
            db.LoadGlobalCustomizations(fixture);
            Check(!db.GlobalCustomizationsLoaded && db.GlobalSuitIds.Count == 0 && !suit.CanEdit, "partial global grants");
            db.AcquireAllClothing();
            Check(ReferenceEquals(before, AppData.Profile.CustomisationUnlocks), "clothing edits without global grants");
            Blocked(() => new AchievementEditor(profile, runtime, db));
            Blocked(() => new EndingRewardEditor(profile, runtime, db));
            Blocked(() => new ArenaRewardEditor(profile, runtime, db));
            Blocked(() => new HideoutCustomizationCatalog(runtime, db));
            Blocked(() => PrestigeTier.Load(runtime, db));
            Blocked(() => ProgressTransferService.PlanClothing(profile, new ProfileProgress { Clothing = [] }, true));
            db.LoadGlobalCustomizations(fixture + ".missing");
            Check(!db.GlobalCustomizationsLoaded && !suit.CanEdit, "missing global grants");
        }
        finally { db.LoadGlobalCustomizations(original); }
        Check(db.GlobalCustomizationIds.SetEquals(ids) && db.GlobalSuitIds.SetEquals(suits), "database reload failed");
        Console.WriteLine("PASS Shared global authorizations, missing or malformed data and database reload.");
    }

    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new Exception("Clothing transfer: " + detail);
    }
}
