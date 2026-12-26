using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Helpers;
using ItemTuner;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Globalization;
using SPT_AKI_Profile_Editor;
using MahApps.Metro.Controls.Dialogs;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        string root = Path.GetFullPath(args.Single());
        if (!File.Exists(Path.Combine(root, ".workbench-test-copy")) ||
            File.Exists(Path.Combine(root, "EscapeFromTarkov.exe")) ||
            new FileInfo(Path.Combine(root, "SPT_Runtime", "Server.exe")).Length != 0)
            throw new Exception("Only use the isolated fixture created by Test-Workbench.ps1.");
        var settings = AppData.AppSettings;
        settings.ServerPath = root;
        settings.LoadProfiles();
        if (!settings.PathIsServerFolder())
            throw new Exception(string.Join(", ", settings.CheckServerPath().Where(x => !x.IsFounded).Select(x => x.Path)));
        string file = Path.Combine(root, "SPT_Runtime", "user", "profiles", "sample.json");
        string output = Path.Combine(AppContext.BaseDirectory, "output.json");
        AppData.StartupEvents(new CleaningService());
        Console.WriteLine($"Loaded {AppData.ServerDatabase.ItemsDB.Count} templates, {AppData.Profile.Characters.Pmc.Inventory.Items.Length} inventory items. Dirty = {AppData.Profile.IsProfileChanged()}");
        void VerifyProfile(JObject expected)
        {
            foreach (var error in AppData.Profile.Save(file, output))
                throw new Exception(error.Entry.ToString(), error.Exception);
            var actual = JObject.Parse(File.ReadAllText(output));
            Diff(expected, actual);
            Require(JToken.DeepEquals(expected, actual), "Unexpected profile changes.");
        }
        var original = JObject.Parse(File.ReadAllText(file));
        VerifyProfile(original);
        var nickname = "SPTTest";
        AppData.Profile.Characters.Pmc.Info.Nickname = nickname;
        AppData.Profile.Characters.Pmc.TarCoinBalance = 999999;
        original["characters"]["pmc"]["Info"]["Nickname"] = nickname;
        original["characters"]["pmc"]["Info"]["LowerNickname"] = nickname.ToLower();
        original["characters"]["pmc"]["TarCoinBalance"] = 999999;
        VerifyProfile(original);
        using (var tcDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(output)))
            Require(tcDoc.RootElement.GetProperty("characters").GetProperty("pmc").GetProperty("TarCoinBalance").GetInt64() == 999999, "TarCoinBalance Int64 mismatch.");
        AppData.IssuesService.GetIssues();
        Console.WriteLine("Profile roundtrip and nickname edit passed.");
        CheckProfileEdgeCases(file, output);
        var standing = new SPT_AKI_Profile_Editor.Core.ServerClasses.QuestData.QuestConditions.QuestCondition
            { RequiredValue = 0.2f, CompareMethod = ">" };
        Require(!standing.CheckRequiredValue(.2f) && standing.CheckRequiredValue(standing.GetNearestFloatValue()),
            "Reputation checks must preserve decimals.");
        CheckRepeatedFix();

        string runtime = ServerInstallation.Current();
        var game = new GameData();
        Require(game.Load(runtime, out string error), error);
        Console.WriteLine($"Editable {game.Items.Count} items, including {game.LoadedModItemCount} mods.");
        Require(game.CheckChecksum(out error), error);
        var ammo = game.Items.Values.First(x => !x.IsModItem && x.Values.ContainsKey("Damage") && x.Values["Damage"] > 0);
        var originalItems = File.ReadAllBytes(game.ItemsPath);
        var originalChecks = File.ReadAllBytes(game.ChecksPath);
        var edits = new Dictionary<string, double> { ["Damage"] = ammo.Values["Damage"] + 1 };
        game.ApplyToFile(ammo.Id, edits, out error);
        Require(error == null && ammo.Modified && game.CheckChecksum(out error), error);
        var reloaded = new GameData();
        Require(reloaded.Load(runtime, out error), error);
        Require(reloaded.Items[ammo.Id].Values["Damage"] == edits["Damage"], "Ammo write was lost.");
        reloaded.RestoreItem(ammo.Id, out error);
        Require(error == null && reloaded.CheckChecksum(out error), error);
        Require(originalItems.SequenceEqual(File.ReadAllBytes(game.ItemsPath)), "Item restore mismatch.");
        Console.WriteLine("Item edit, reload, restore and checks passed.");
        game = reloaded;
        game.ApplyToFile(ammo.Id, new Dictionary<string, double> { ["Damage"] = double.NaN }, out error);
        Require(error != null && originalItems.SequenceEqual(File.ReadAllBytes(game.ItemsPath)), "NaN accepted.");
        using (File.Open(game.ChecksPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            game.ApplyToFile(ammo.Id, edits, out error);
            Require(error != null && originalItems.SequenceEqual(File.ReadAllBytes(game.ItemsPath)) &&
                game.CheckChecksum(out _), "Checksum write failure left changed data.");
        }
        Console.WriteLine("Invalid number and locked checks rollback passed.");
        var sample = game.Items.Values.Where(x => !x.IsModItem && x.Values.GetValueOrDefault("Damage") > 0).Take(12).ToList();
        var batch = sample.ToDictionary(x => x.Id, x => new Dictionary<string, double> { ["Damage"] = x.Values["Damage"] + 2 });
        foreach (string nested in new[] { "armorClass", "Cartridges[0]._max_count" })
        {
            var target = game.Items.Values.First(x => !x.IsModItem && x.Values.GetValueOrDefault(nested) >= 1);
            batch.Add(target.Id, new Dictionary<string, double> { [nested] = target.Values[nested] + 1 });
        }
        // The setup and restore both use the isolated database, never a real installation.
        foreach (var (id, change) in batch)
        {
            game.ApplyToFile(id, change, out error);
            Require(error == null, error);
        }
        var previousPairs = Directory.GetFiles(game.BackupDir, "items-*.json").ToHashSet();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        int restored = game.RestoreAll(out error);
        elapsed.Stop();
        Require(restored == batch.Count && error == null && game.ModifiedCount() == 0, error);
        Require(Directory.GetFiles(game.BackupDir, "items-*.json").Count(x => !previousPairs.Contains(x)) == 1, "Expected one backup.");
        Require(game.CheckChecksum(out error) && originalItems.SequenceEqual(File.ReadAllBytes(game.ItemsPath)), "Batch restore mismatch.");
        Console.WriteLine($"Batch restore passed for {restored} items in {elapsed.ElapsedMilliseconds} ms, one backup pair.");
        var fixtureMod = Path.Combine(runtime, "user", "mods", "test", "data.json");
        Directory.CreateDirectory(Path.GetDirectoryName(fixtureMod));
        const string modId = "0123456789abcdef01234567";
        File.WriteAllText(fixtureMod, new JObject { [modId] = new JObject {
            ["itemTplToClone"] = ammo.Id, ["overrideProperties"] = new JObject { ["Damage"] = 10 }
        }}.ToString());
        File.WriteAllText(game.ChecksPath, "invalid");
        var modGame = new GameData();
        Require(modGame.Load(runtime, out error) && !modGame.ChecksumValid, error);
        Require(File.ReadAllText(game.ChecksPath) == "invalid", "Opening the editor changed checks.dat.");
        modGame.ApplyToFile(ammo.Id, edits, out error);
        Require(error != null && originalItems.SequenceEqual(File.ReadAllBytes(game.ItemsPath)), "Invalid checks accepted.");
        File.WriteAllBytes(game.ChecksPath, originalChecks);
        modGame.ApplyModItem(modId, edits, out error);
        Require(error == null && modGame.Items[modId].Modified, error);
        modGame.RestoreItem(modId, out error);
        Require(error == null && (int)JObject.Parse(File.ReadAllText(fixtureMod))[modId]["overrideProperties"]["Damage"] == 10, error);
        string modSource = File.ReadAllText(fixtureMod);
        double speed = ammo.Values["InitialSpeed"] + 1;
        modGame.ApplyToFile(ammo.Id, new Dictionary<string, double> { ["InitialSpeed"] = speed }, out error);
        Require(error == null && modGame.Items[modId].Values["InitialSpeed"] == speed &&
                !modGame.Items[modId].Modified, "Inherited mod values are stale or marked as local edits.");
        Require(modGame.RestoreAll(out error) == 1 && error == null &&
                File.ReadAllText(fixtureMod) == modSource, "Restore wrote an unintended mod override.");
        Console.WriteLine("Inherited template values follow the source without writing to the mod.");
        File.Delete(fixtureMod);
        File.AppendAllText(game.ItemsPath, " ");
        modGame.ApplyToFile(ammo.Id, edits, out error);
        Require(error != null && File.ReadAllBytes(game.ItemsPath).Length == originalItems.Length + 1, "Stale write accepted.");
        File.WriteAllBytes(game.ItemsPath, originalItems);
        Console.WriteLine("Mod restore, read-only load and stale write guards passed.");
        CheckV510Features(root, file, output, ammo.Id);
        CheckWindow(ammo.Id);
    }

    static void CheckV510Features(string root, string profileFile, string output, string ammoId)
    {
        // 1. Path compatibility & directory inference
        Require(AppSettings.NormalizeServerDirectory(" /SPT/ ") == "SPT", "NormalizeServerDirectory failed.");
        Require(AppSettings.NormalizeServerDirectory("./") == "", "Root normalize failed.");
        string fakeRoot = Path.Combine(Path.GetTempPath(), "spt-wb-path-" + Guid.NewGuid().ToString("N"));
        try
        {
            string sptDir = Path.Combine(fakeRoot, "SPT");
            foreach (var d in DefaultValues.GetDefaultDirsList("SPT").Values)
                Directory.CreateDirectory(Path.Combine(fakeRoot, d));
            foreach (var f in DefaultValues.GetDefaultFilesList("SPT").Where(x => x.Key != SPT_AKI_Profile_Editor.Core.HelperClasses.SPTServerFile.serverexe))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fakeRoot, f.Value)));
                File.WriteAllText(Path.Combine(fakeRoot, f.Value), "{}");
            }
            File.WriteAllBytes(Path.Combine(sptDir, "SPT.Server.exe"), []);
            Require(AppSettings.TryAutoDetectServerDirectory(fakeRoot) == "SPT", "Failed to auto-detect SPT subdir.");
            var files = DefaultValues.GetDefaultFilesList("SPT", fakeRoot);
            Require(files[SPT_AKI_Profile_Editor.Core.HelperClasses.SPTServerFile.serverexe].EndsWith("SPT.Server.exe"), "SPT.Server.exe not resolved.");
            Require(AppData.AppSettings.CheckServerPath(fakeRoot, DefaultValues.GetDefaultDirsList("SPT"), files).All(x => x.IsFounded), "SPT.Server.exe path check failed.");
            Require(AppSettings.TryInferServerDirectory(files, DefaultValues.GetDefaultDirsList("SPT")) == "SPT", "ServerDirectory inference failed.");

            // Test arbitrary renamed executable (digits/letters/Chinese) + decoy Launcher.exe
            File.Delete(Path.Combine(sptDir, "SPT.Server.exe"));
            File.WriteAllBytes(Path.Combine(sptDir, "Launcher.exe"), System.Text.Encoding.ASCII.GetBytes("MZ...SPT.Launcher.dll..."));
            File.WriteAllBytes(Path.Combine(sptDir, "98765_abc_启动.exe"), System.Text.Encoding.ASCII.GetBytes("MZ...SPT.Server.dll..."));
            var staleFiles = DefaultValues.GetDefaultFilesList("SPT");
            Require(AppData.AppSettings.CheckServerPath(fakeRoot, DefaultValues.GetDefaultDirsList("SPT"), staleFiles).All(x => x.IsFounded),
                "Arbitrarily renamed server exe not detected.");
            Require(staleFiles[SPT_AKI_Profile_Editor.Core.HelperClasses.SPTServerFile.serverexe].EndsWith("98765_abc_启动.exe"),
                "Renamed server exe was not resolved accurately.");
            File.Delete(Path.Combine(sptDir, "98765_abc_启动.exe"));
            File.WriteAllBytes(Path.Combine(sptDir, "SPT.Server.dll"), []);
            var dllFallback = DefaultValues.GetDefaultFilesList("SPT", fakeRoot);
            Require(dllFallback[SPT_AKI_Profile_Editor.Core.HelperClasses.SPTServerFile.serverexe].EndsWith("SPT.Server.dll"),
                "SPT.Server.dll fallback failed.");
            File.Delete(Path.Combine(sptDir, "SPT.Server.dll"));

            bool missingDllMsg = false;
            try { ServerInstallation.Validate(sptDir); }
            catch (InvalidOperationException ex) { missingDllMsg = ex.Message.Contains("SPT.Server.dll"); }
            Require(missingDllMsg, "Missing DLL error message not split.");
        }
        finally { if (Directory.Exists(fakeRoot)) Directory.Delete(fakeRoot, true); }
        Console.WriteLine("Path auto-detection (SPT.Server.exe), inference and validation errors passed.");

        // 2. Tactical map catalog
        var maps = TacticalMapCatalog.LoadAll();
        Require(maps.Count == 13, $"Expected 13 maps, got {maps.Count}.");
        var customs = maps.First(m => m.Id.Contains("Customs"));
        var (u, v) = TacticalMapCatalog.ProjectPoint(customs.Bounds, customs.CoordinateRotation, 100, 0);
        Require(u >= 0 && u <= 1 && v >= 0 && v <= 1, "Map projection out of bounds.");
        Console.WriteLine($"Tactical map catalog passed ({maps.Count} maps loaded).");
        CheckRulesAndMail(profileFile, output, ammoId);
    }

    static void CheckRulesAndMail(string profileFile, string output, string ammoId)
    {
        // 3. ServerRulesService apply + checks.dat + restore baseline
        string runtime = ServerInstallation.Current();
        string locPath = Path.Combine(runtime, "SPT_Data", "configs", "location.json");
        string insPath = Path.Combine(runtime, "SPT_Data", "configs", "insurance.json");
        string checksPath = Path.Combine(runtime, "SPT_Data", "checks.dat");
        byte[] origLoc = File.ReadAllBytes(locPath);
        byte[] origIns = File.ReadAllBytes(insPath);
        byte[] origChecks = File.ReadAllBytes(checksPath);

        var rules = new ServerRulesService();
        // Simulate a repack/mod that edited location.json without updating checks.dat
        File.AppendAllText(locPath, " ");
        var snap = rules.Load(runtime);
        var customsRule = snap.Maps.First(m => m.MapKey == "bigmap");
        customsRule.LooseMultiplier = 3.5;
        customsRule.StaticMultiplier = 2.5;
        if (customsRule.HasBossSpawns) customsRule.BossChancePercent = 99;
        snap.InsuranceReturnChance = 100;
        snap.InsuranceReturnTimeSeconds = 10;
        snap.FleaMinLevel = 1;
        snap.DisableRaidItemRestrictions = true;
        int changed = rules.Apply(snap, false);
        Require(changed >= 4, $"Expected >=4 rule files updated (incl. customs Boss), got {changed}.");
        var checkGame = new GameData();
        Require(checkGame.Load(runtime, out string err) && checkGame.CheckChecksum(out err), err);
        var reloadedSnap = rules.Load(runtime);
        Require(Math.Abs(reloadedSnap.Maps.First(m => m.MapKey == "bigmap").LooseMultiplier - 3.5) < 0.001, "Loot multiplier lost.");
        Require(reloadedSnap.Maps.First(m => m.MapKey == "bigmap").BossChancePercent == 99, "Per-map Boss edit without checkbox lost.");
        Require(reloadedSnap.FleaMinLevel == 1 && reloadedSnap.InsuranceReturnTimeSeconds == 10 && reloadedSnap.DisableRaidItemRestrictions, "Rule edits lost.");
        int restored = rules.RestoreBaseline();
        Require(restored == changed, $"Restored count mismatch: {restored} vs {changed}.");
        File.WriteAllBytes(locPath, origLoc);
        File.WriteAllBytes(checksPath, origChecks);
        Require(origIns.SequenceEqual(File.ReadAllBytes(insPath)),
            "Baseline restore bytes mismatch.");
        Require(checkGame.CheckChecksum(out err), err);
        Console.WriteLine($"ServerRulesService apply ({changed} files), RestrictionsInRaid, checks.dat and byte-exact restore passed.");
        CheckV520Features(runtime, ammoId);

        // 4. Pending mail send & auto-stack splitting
        int stackMax = Math.Max(1, AppData.ServerDatabase.ItemsDB[ammoId].Properties.StackMaxSize);
        int sendCount = stackMax * 2 + 1;
        AppData.Profile.PendingMails.Add(new PendingMailItem
        {
            TemplateId = ammoId,
            ItemName = "TestAmmo",
            Count = sendCount,
            FoundInRaid = true,
            MessageText = "Workbench Mail Test"
        });
        Require(AppData.Profile.IsProfileChanged(), "Pending mail did not mark profile dirty.");
        Require(AppData.Profile.Save(profileFile, output).Count == 0, "Mail save failed.");
        var saved = JObject.Parse(File.ReadAllText(output));
        var sysDlg = (JObject)saved["dialogues"][PendingMailItem.SystemSenderId];
        var lastMsg = (JObject)((JArray)sysDlg["messages"]).Last;
        var itemsData = (JArray)lastMsg["items"]["data"];
        Require((string)lastMsg["text"] == "Workbench Mail Test" && (bool)lastMsg["hasRewards"], "Mail body missing.");
        Require(itemsData.Count == 3 && (int)itemsData[0]["upd"]["StackObjectsCount"] == stackMax
            && (int)itemsData[2]["upd"]["StackObjectsCount"] == 1
            && (bool)itemsData[0]["upd"]["SpawnedInSession"], "Mail stack split or FiR tag failed.");
        AppData.Profile.Load(profileFile);
        Require(AppData.Profile.PendingMails.Count == 0, "PendingMails not cleared after reload.");
        Console.WriteLine("Mail item sending, auto-stack split and FiR tag passed.");
        CheckQuestStartTimeFix(profileFile, output);
    }

    static void CheckQuestStartTimeFix(string profileFile, string output)
    {
        string origText = File.ReadAllText(profileFile);
        try
        {
            // Simulate a corrupted profile saved by older versions (float startTime like 1775848898.0)
            var broken = JObject.Parse(origText);
            var quests = (JArray)broken["characters"]["pmc"]["Quests"];
            Require(quests.Count >= 2, "Sample profile needs >=2 quests.");
            quests[0]["startTime"] = 1775848898.0;
            quests[1]["startTime"] = 1775848899.0;
            File.WriteAllText(profileFile, broken.ToString(Newtonsoft.Json.Formatting.Indented));

            AppData.Profile.Load(profileFile);
            // Edit quest 0 status (rewrite path), leave quest 1 untouched (auto-heal path), and append a new quest (AddAfterSelf path)
            var q0 = AppData.Profile.Characters.Pmc.Quests[0];
            q0.Status = q0.Status == SPT_AKI_Profile_Editor.Core.Enums.QuestStatus.Success
                ? SPT_AKI_Profile_Editor.Core.Enums.QuestStatus.Started
                : SPT_AKI_Profile_Editor.Core.Enums.QuestStatus.Success;
            AppData.Profile.Characters.Pmc.Quests =
            [
                .. AppData.Profile.Characters.Pmc.Quests,
                new SPT_AKI_Profile_Editor.Core.ProfileClasses.CharacterQuest
                {
                    Qid = "abcdef0123456789abcdef01",
                    StartTime = 1775849000,
                    Status = SPT_AKI_Profile_Editor.Core.Enums.QuestStatus.Started,
                    StatusTimers = new Dictionary<SPT_AKI_Profile_Editor.Core.Enums.QuestStatus, double> { [SPT_AKI_Profile_Editor.Core.Enums.QuestStatus.Started] = 1775849000 }
                }
            ];

            Require(AppData.Profile.Save(profileFile, output).Count == 0, "Quest startTime fix save failed.");
            using var stjDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(output));
            var stjQuests = stjDoc.RootElement.GetProperty("characters").GetProperty("pmc").GetProperty("Quests");
            int checkedCount = 0;
            foreach (var q in stjQuests.EnumerateArray())
            {
                if (q.TryGetProperty("startTime", out var st))
                {
                    Require(st.TryGetInt64(out _), "Strict System.Text.Json Int64 failed on startTime: " + st.GetRawText());
                    Require(!st.GetRawText().Contains('.'), "startTime still contains decimal point: " + st.GetRawText());
                    checkedCount++;
                }
            }
            Require(checkedCount >= 3, "Expected >=3 checked quest startTimes.");
            Console.WriteLine($"Quest startTime Int64 fix and broken-profile auto-heal passed ({checkedCount} quests verified with System.Text.Json).");
        }
        finally
        {
            File.WriteAllText(profileFile, origText);
            AppData.Profile.Load(profileFile);
        }
    }

    static void CheckV520Features(string runtime, string sampleItemId)
    {
        var g = new GameData();
        Require(g.Load(runtime, out string err) && g.ChecksumValid, err);
        byte[] origItems = File.ReadAllBytes(g.ItemsPath);
        byte[] origChecks = File.ReadAllBytes(g.ChecksPath);
        string globalsPath = Path.Combine(runtime, "SPT_Data", "database", "globals.json");
        byte[] origGlobals = File.ReadAllBytes(globalsPath);

        // 1. Stash & Gamma container internal grid resize + custom container filters
        const string eodStash = "5811ce772459770e9e5f9532";
        const string gammaId = "5857a8bc2459772bad15db29";
        Require(g.Items.TryGetValue(eodStash, out var stash) && stash.Family == Fields.FamilyContainer && stash.ContainerRole == Fields.ContainerStash, "EOD Stash missing.");
        Require(g.Items.TryGetValue(gammaId, out var gamma) && gamma.Family == Fields.FamilyContainer && gamma.HasGrids, "Gamma container missing.");
        double oldStashV = stash.Values["Grids[0]._props.cellsV"];
        double oldGammaH = gamma.Values["Grids[0]._props.cellsH"];
        g.ApplyToFile(eodStash, new Dictionary<string, double> { ["Grids[0]._props.cellsV"] = oldStashV + 20 }, out err);
        Require(err == null && g.CheckChecksum(out err), err);
        g.ApplyToFile(gammaId, new Dictionary<string, double> { ["Grids[0]._props.cellsH"] = oldGammaH + 2 }, out err);
        Require(err == null && g.CheckChecksum(out err), err);

        var stBefore = g.GetContainerFilterStatus(gammaId);
        Require(stBefore != null && !stBefore.IsUnrestricted, "Gamma should have filter restrictions by default.");
        Require(g.AllowItemInContainer(gammaId, sampleItemId, out err), err);
        Require(g.ClearContainerFilters(gammaId, out err) && g.GetContainerFilterStatus(gammaId).IsUnrestricted, err ?? "Clear filter failed.");
        Require(g.RestoreContainerFilters(gammaId, out err) && !g.GetContainerFilterStatus(gammaId).IsUnrestricted, err ?? "Restore filter failed.");
        var gCheck = new GameData();
        Require(gCheck.Load(runtime, out err) && gCheck.Items[gammaId].Values["Grids[0]._props.cellsH"] == oldGammaH + 2, "Restore filter overwrote resized grid.");
        g.RestoreItem(eodStash, out err); Require(err == null, err);
        g.RestoreItem(gammaId, out err); Require(err == null, err);

        // 2. Medical item nested fields + green stimulator (BuffseTGchange)
        const string salewaId = "544fb45d4bdc2dee738b4568";
        const string greenStimId = "5c0e534186f7747fa1419867";
        Require(g.Items.TryGetValue(salewaId, out var salewa) && salewa.Family == Fields.FamilyMedical && salewa.Values.ContainsKey("effects_damage.HeavyBleeding.cost"), "Salewa medical fields missing.");
        g.ApplyToFile(salewaId, new Dictionary<string, double> { ["effects_damage.HeavyBleeding.cost"] = 0 }, out err);
        Require(err == null && g.CheckChecksum(out err), err);
        g.RestoreItem(salewaId, out err); Require(err == null, err);

        Require(g.Items.TryGetValue(greenStimId, out var etg) && etg.Family == Fields.FamilyMedical && etg.StimulatorBuffKey == "BuffseTGchange", "Green stimulator BuffKey missing.");
        var buffs = g.LoadStimulatorBuffs("BuffseTGchange", out _);
        Require(buffs != null && buffs.Any(b => b.BuffType == "HealthRate"), "Green stimulator HealthRate buff missing.");
        var heal = buffs.First(b => b.BuffType == "HealthRate");
        double origHealVal = heal.Value, origHealDur = heal.Duration;
        heal.Value = 25; heal.Duration = 300;
        Require(g.ApplyStimulatorBuffs("BuffseTGchange", buffs, out err), err);
        var buffsReloaded = g.LoadStimulatorBuffs("BuffseTGchange", out bool hasStimBase);
        Require(hasStimBase && buffsReloaded.First(b => b.BuffType == "HealthRate").Value == 25 && buffsReloaded.First(b => b.BuffType == "HealthRate").Duration == 300, "Stimulator buff edit lost.");
        Require(g.RestoreStimulatorBuffs("BuffseTGchange", out err), err);
        var buffsRestored = g.LoadStimulatorBuffs("BuffseTGchange", out _);
        Require(buffsRestored.First(b => b.BuffType == "HealthRate").Value == origHealVal && buffsRestored.First(b => b.BuffType == "HealthRate").Duration == origHealDur, "Stimulator restore mismatch.");

        // Restore exact initial fixture bytes before UI tests
        File.WriteAllBytes(g.ItemsPath, origItems);
        File.WriteAllBytes(globalsPath, origGlobals);
        File.WriteAllBytes(g.ChecksPath, origChecks);
        Console.WriteLine("v5.2.0 Stash/Container resize, custom filters, medical items and green stimulator Buffs passed.");
    }

    private sealed class RepeatingIssue(Action callback) : SPT_AKI_Profile_Editor.Core.Issues.ProfileIssue("test")
    {
        public override string Description => "Unresolvable condition";
        public override Action FixAction => callback;
    }

    static void CheckRepeatedFix()
    {
        var service = new IssuesService();
        int calls = 0;
        var repeat = new RepeatingIssue(() => Require(++calls == 1, "Repeated an ineffective fix."));
        service.ProfileIssues.Add(repeat);
        service.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(service.ProfileIssues)) service.ProfileIssues.Insert(0, repeat);
        };
        service.FixAllIssues();
        Require(calls == 1 && service.HasIssues, "Unresolved issue was hidden.");
        Console.WriteLine("Reputation precision and automatic repair stop passed.");
    }

    private static void CheckProfileEdgeCases(string file, string output)
    {
        var original = File.ReadAllText(file);
        var failures = new List<string>();
        void Check(bool value, string description)
        {
            Console.WriteLine((value ? "PASS " : "FAIL ") + description);
            if (!value) failures.Add(description);
        }
        var profile = AppData.Profile;
        var test = JObject.Parse(original);
        var pmc = test["characters"]["pmc"];
        var items = (JArray)pmc["Inventory"]["items"];
        var spare = (JObject)items.First(x => (string)x["slotId"] == "Pockets").DeepClone();
        spare["_id"] = "111111111111111111111111";
        spare["_tpl"] = "222222222222222222222222";
        spare["parentId"] = "333333333333333333333333";
        items.AddFirst(spare);
        pmc["Bonuses"] = new JArray();
        File.WriteAllText(file, test.ToString());
        profile.Load(file);
        Check(profile.Save(file, output).Count == 0 && JToken.DeepEquals(test, JObject.Parse(File.ReadAllText(output))),
              "No-op save preserves separate pocket templates.");
        var equipped = items.Single(x => (string)x["slotId"] == "Pockets" && (string)x["parentId"] == (string)pmc["Inventory"]["equipment"]);
        var actual = profile.Characters.Pmc.Inventory;
        Check(actual.Pockets == (string)equipped["_tpl"], "Equipped pockets selected with mannequin first.");
        actual.Pockets = "555555555555555555555555";
        equipped["_tpl"] = actual.Pockets;
        Check(profile.Save(file, output).Count == 0 && JToken.DeepEquals(test, JObject.Parse(File.ReadAllText(output))),
              "Pocket edit affects only the equipped item.");
        profile.Characters.Pmc.StashRowsBonusCount = 4;
        Check(profile.Save(file, output).Count == 0 &&
              (int?)JObject.Parse(File.ReadAllText(output))["characters"]["pmc"]["Bonuses"].First?["value"] == 4,
              "Stash expansion with empty bonuses.");
        profile.ModdedEntitiesForRemoving.Add(new ModdedEntity("fakeTrader",
            SPT_AKI_Profile_Editor.Core.Enums.ModdedEntityType.Merchant, true));
        File.WriteAllText(file, original);
        profile.Load(file);
        Check(!profile.ModdedEntitiesForRemoving.Any(), "Pending trader removal cleared on profile load.");
        profile.ModdedEntitiesForRemoving.Clear();
        File.AppendAllText(file, " ");
        bool blocked = false;
        try { profile.Save(file); }
        catch (IOException) { blocked = true; }
        Check(blocked && File.ReadAllText(file) == original + " ", "Externally changed profile rejected.");
        File.WriteAllText(file, original);
        var wrong = JObject.Parse(original);
        wrong["characters"]["pmc"]["_id"] = "444444444444444444444444";
        var incomplete = JObject.Parse(original);
        incomplete["characters"]["pmc"]["Hideout"]["Areas"].Parent.Remove();
        foreach (string invalid in new[] { "{", "{}", wrong.ToString(), incomplete.ToString() })
        {
            File.WriteAllText(output, invalid);
            bool rejected = false;
            try { BackupService.RestoreBackup(output, file); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && File.ReadAllText(file) == original, "Invalid or unrelated backup rejected.");
            File.WriteAllText(file, original);
        }
        profile.Load(file);
        Require(failures.Count == 0, string.Join(" ", failures));
    }

    private static void CheckWindow(string templateId)
    {
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -12000, Left = -12000,
            ShowInTaskbar = false, ShowActivated = false, WindowState = WindowState.Normal,
            Width = 1210, Height = 760, SaveWindowPosition = false
        };
        Exception failure = null;
        window.ContentRendered += async (_, _) =>
        {
            try
            {
                await Task.Delay(3000);
                AppData.Profile.Characters.Pmc.Info.Nickname = "Operator";
                AppData.Profile.Characters.Pmc.Aid = "1000001";
                await Task.Delay(200);
                Capture(window, "info.png");
                var health = Descendants<Button>(window).First(b => b.Content as string == "全部恢复");
                health.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var head = AppData.Profile.Characters.Pmc.Health.BodyParts.Head.Health;
                Require(head.Current == head.Maximum, "Health restore failed.");
                AppData.Profile.Load(AppData.Profile.LoadedPath);
                window.StashPage.IsSelected = true;
                await Task.Delay(750);
                window.Tuner.SelectTemplate(templateId);
                window.TunerPage.IsSelected = true;
                var panel = window.Tuner;
                for (int i = 0; i < 100 && panel.ItemList.SelectedItem == null; i++) await Task.Delay(150);
                Require(panel.ItemList.SelectedItem is ItemEntry item && item.Id == templateId, panel.StatusText.Text);
                var saveBar = (FrameworkElement)window.Pages.Template.FindName("SaveBar", window.Pages);
                var badge = (FrameworkElement)window.Pages.Template.FindName("GlobalBadge", window.Pages);
                Require(!saveBar.IsVisible && badge.IsVisible, "Incorrect save scope.");
                await Task.Delay(500);
                Console.WriteLine("Inventory to item template navigation passed.");
                int before = AppData.Profile.Characters.Pmc.Inventory.Items.Length;
                string file = AppData.Profile.LoadedPath;
                string original = File.ReadAllText(file);
                string items = Path.Combine(ServerInstallation.Current(), "SPT_Data", "database", "templates", "items.json");
                byte[] beforeEdit = File.ReadAllBytes(items);
                Require(panel.StashButton.IsEnabled, "Add to stash disabled.");
                panel.StashButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(AppData.Profile.Characters.Pmc.Inventory.Items.Length == before + 1, panel.StatusText.Text);
                panel.OnlyOwned.IsChecked = true;
                Require(panel.ItemList.SelectedItem is ItemEntry owned && owned.Id == templateId, "Owned item filter failed.");
                panel.SearchBox.Text = templateId;
                Require(panel.ItemList.Items.Count == 1, "ID filter failed.");
                panel.OnlyOwned.IsChecked = false;
                panel.SearchBox.Clear();
                var fields = panel.DetailPanel.Children.OfType<Grid>().Single().Children.OfType<TextBox>();
                var field = fields.Single(x => (string)x.Tag == "Damage");
                var stack = fields.Single(x => (string)x.Tag == "StackMaxSize");
                int stackLimit = AppData.ServerDatabase.ItemsDB[templateId].Properties.StackMaxSize;
                field.Text = (int.Parse(field.Text, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
                async Task ClickWrite(Button button)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(panel.IsWriting && !window.Pages.IsEnabled, "Editing not locked during write.");
                    for (int attempt = 0; panel.IsWriting && attempt < 300; attempt++) await Task.Delay(50);
                    Require(!panel.IsWriting && window.Pages.IsEnabled, "Write did not release the workspace.");
                }
                panel.SearchBox.Text = "no such template";
                Require(panel.ItemList.SelectedItem is ItemEntry draft && draft.Id == templateId && panel.HasPendingInput, "Search lost a pending edit.");
                panel.SearchBox.Clear();
                stack.Text = "1.5";
                await ClickWrite(panel.ApplyButton);
                Require(panel.HasPendingInput && stack.Text == "1.5" && beforeEdit.SequenceEqual(File.ReadAllBytes(items)),
                        "Invalid stack size lost input or changed the database.");
                stack.Text = (stackLimit + 1).ToString(CultureInfo.InvariantCulture);
                await ClickWrite(panel.ApplyButton);
                Require(!panel.HasPendingInput && AppData.ServerDatabase.ItemsDB[templateId].Properties.StackMaxSize == stackLimit + 1,
                    "Inventory template did not reflect the new stack limit.");
                Console.WriteLine("Draft filtering, invalid stack size, retry and template refresh passed.");
                Require(panel.RestoreButton.IsEnabled && !beforeEdit.SequenceEqual(File.ReadAllBytes(items)), panel.StatusText.Text);
                Require(File.ReadAllText(file) == original, "Template write touched the profile.");
                Require(AppData.Profile.Characters.Pmc.Inventory.Items.Length == before + 1, "Pending inventory edit lost.");
                await Task.Delay(400);
                AppData.Profile.Characters.Pmc.Info.Nickname = "Operator";
                panel.PathLabel.Text = @"SPT_Runtime\SPT_Data\database\templates\items.json";
                await Task.Delay(100);
                Capture(window, "tuner.png");
                AppData.Profile.Characters.Pmc.Info.Nickname = JObject.Parse(original)["characters"]["pmc"]["Info"]["Nickname"].ToString();
                window.StashPage.IsSelected = true;
                await Task.Delay(250);
                AppData.AppSettings.IssuesAction = SPT_AKI_Profile_Editor.Core.Enums.IssuesAction.AlwaysIgnore;
                var saveButton = Descendants<Button>(saveBar).Single(b => b.Content is StackPanel);
                var templates = AppData.ServerDatabase.ItemsDB;
                Require(saveButton.IsVisible && saveButton.IsEnabled, "Save button unavailable.");
                saveButton.Command.Execute(null);
                MessageDialog confirmation = null;
                for (int i = 0; i < 300 && confirmation == null; i++)
                {
                    await Task.Delay(50);
                    confirmation = Descendants<MessageDialog>(window).FirstOrDefault(d => d.IsVisible);
                }
                Require(confirmation?.Message == AppData.AppLocalization.GetLocalizedString("save_profile_dialog_caption"),
                    "Save confirmation missing or failed: " + confirmation?.Message);
                await Task.Delay(400);
                Descendants<Button>(confirmation).First(b => b.IsVisible).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(500);
                var backup = AppData.BackupService.BackupList.First();
                Require(File.ReadAllText(backup.Path) == original && !AppData.Profile.IsProfileChanged() &&
                    ReferenceEquals(templates, AppData.ServerDatabase.ItemsDB), "Backup or reload after save failed.");
                Console.WriteLine("Save command, automatic backup and completion dialog passed.");
                var saved = JObject.Parse(File.ReadAllText(file));
                var inventory = (JArray)saved["characters"]["pmc"]["Inventory"]["items"];
                Require(inventory.Count == before + 1 && (string)inventory.Last["_tpl"] == templateId, "Inventory write lost.");
                inventory.Last.Remove();
                Require(JToken.DeepEquals(saved, JObject.Parse(original)), "Inventory save changed unrelated data.");
                BackupService.RestoreBackup(backup.Path);
                AppData.ReloadProfile(new CleaningService());
                Require(File.ReadAllText(file) == original && File.Exists(backup.Path), "Backup restore failed.");
                window.TunerPage.IsSelected = true;
                await Task.Delay(250);
                panel.OnlyModified.IsChecked = true;
                await ClickWrite(panel.RestoreButton);
                Require(beforeEdit.SequenceEqual(File.ReadAllBytes(items)), "Template restore failed.");
                Require(AppData.ServerDatabase.ItemsDB[templateId].Properties.StackMaxSize == stackLimit, "Stack limit not restored.");
                panel.OnlyModified.IsChecked = false;
                panel.SelectTemplate(templateId);
                Console.WriteLine("Pending inventory + global template edit, profile save and both restores passed.");
                window.Width = 980;
                window.Height = 640;
                await Task.Delay(300);
                Capture(window, "compact.png");
                Console.WriteLine("Add to stash and item filters passed.");
                AppData.Profile.Load(AppData.Profile.LoadedPath);
                Require(window.Pages.Items.Count == 18
                    && window.Pages.Items.Cast<TabItem>().Any(page => (string)page.Header == "关于")
                    && window.Pages.Items.Cast<TabItem>().Any(page => (string)page.Header == "战局规则")
                    && window.Pages.Items.Cast<TabItem>().Any(page => (string)page.Header == "邮件发物")
                    && window.Pages.Items.Cast<TabItem>().Any(page => (string)page.Header == "战术地图"),
                    "Unexpected navigation pages.");
                foreach (TabItem page in window.Pages.Items)
                {
                    page.IsSelected = true;
                    await Task.Delay(220);
                    Require(((FrameworkElement)page.Content).IsLoaded, $"Page failed: {page.Header}");
                    if ((string)page.Header == "战术地图") Capture(window, "map.png");
                    if ((string)page.Header == "战局规则") Capture(window, "rules.png");
                    if ((string)page.Header == "邮件发物") Capture(window, "mail.png");
                }
                Console.WriteLine($"Health controls, scope and all {window.Pages.Items.Count} pages passed.");
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                AppData.Profile.Load(AppData.Profile.LoadedPath);
                app.Shutdown();
            }
        };
        app.Run(window);
        if (failure != null) throw failure;
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    static void Capture(FrameworkElement element, string file)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string outFile = Path.Combine(AppContext.BaseDirectory, file);
        using (var stream = File.Create(outFile))
            encoder.Save(stream);
        string exportDir = Environment.GetEnvironmentVariable("WORKBENCH_SAVE_SHOTS");
        if (!string.IsNullOrEmpty(exportDir))
        {
            Directory.CreateDirectory(exportDir);
            File.Copy(outFile, Path.Combine(exportDir, file), true);
        }
    }

    static void Require(bool value, string error)
    {
        if (!value) throw new Exception(error ?? "Check failed");
    }

    static void Diff(JToken a, JToken b)
    {
        if (JToken.DeepEquals(a,b)) return;
        if (a is JObject obj && b is JObject other)
        {
            foreach (string key in obj.Properties().Concat(other.Properties()).Select(p=>p.Name).Distinct())
                Diff(a[key], b[key]);
        }
        else if (a is JArray arr && b is JArray otherArr && arr.Count == otherArr.Count)
        {
            for (int i = 0; i < arr.Count; i++) Diff(a[i], b[i]);
        }
        else Console.WriteLine($"Changed {(a ?? b).Path} ({a?.Type} -> {b?.Type})");
    }
}
