using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.IO;
using System.Linq;

internal static class HideoutCustomizationTests
{
    public static void Run(string samplePath)
    {
        var catalog = new HideoutCustomizationCatalog(ServerInstallation.Current(), AppData.ServerDatabase);
        var options = catalog.Options;
        Check(options.Count == 113 && options.Select(x => x.Id).Distinct().Count() == 113, "unique options");
        Check(options.Count(o => o.Type == "mannequinPose") == 17 && options.Count(o => o.IncludedBy != null) == 30,
            "poses, shared and default options");

        var profile = new Profile();
        profile.Load(samplePath);
        var expected = JObject.Parse(File.ReadAllText(samplePath));
        var original = (JArray)expected["customisationUnlocks"];
        var owned = original.Select(o => (string)o["id"]).ToHashSet();
        var missing = options.Where(o => o.IncludedBy == null && !owned.Contains(o.Id)).ToList();
        Check(catalog.Unlock(profile, options.Where(o => o.IncludedBy != null).Select(o => o.Id)
            .Append("unknown").Concat(owned)) == 0 && !profile.IsProfileChanged(), "implicit or existing grants");
        if (missing.Count > 0)
        {
            var id = missing[0].Id;
            Check(catalog.Unlock(profile, [id, id]) == 1 && profile.CustomisationUnlocks.Last().Id == id &&
                catalog.Unlock(profile, [id]) == 0 && profile.IsProfileChanged(), "single selection");
        }
        int added = catalog.Unlock(profile);
        Check(added == Math.Max(0, missing.Count - 1) && catalog.Unlock(profile) == 0, "bulk deduplication");
        foreach (var option in missing)
            original.Add(new JObject { ["id"] = option.Id, ["source"] = "unlockedInGame", ["type"] = option.Type });

        string output = Path.Combine(AppContext.BaseDirectory, "hideout-unlocks.json");
        Check(profile.Save(samplePath, output).Count == 0, "save");
        var saved = JObject.Parse(File.ReadAllText(output));
        Check(JToken.DeepEquals(expected, saved), "unexpected changes outside the appended unlocks");
        profile.Load(output);
        Check(catalog.Unlock(profile) == 0 && !profile.IsProfileChanged(), "save and reload");
        Check(!profile.OpenPrestige().Preview(6).Unlocks.Any(x => options.Any(o => o.Id == x.Id)),
            "prestige should not grant existing cosmetics twice");
        Console.WriteLine($"PASS Hideout customization: {options.Count} options, {missing.Count} added, original profile preserved.");
    }

    private static void Check(bool valid, string detail)
    {
        if (!valid) throw new Exception("Hideout customization test failed: " + detail);
    }
}
