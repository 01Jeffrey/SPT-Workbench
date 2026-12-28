using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal sealed record HideoutOption(string Id, string Type, string Category, string Name,
        string SystemName, string IncludedBy, bool Hidden, string Preview);

    internal sealed class HideoutCustomizationCatalog
    {
        private static readonly Dictionary<string, string> Categories = new()
        {
            ["wall"] = "墙面",
            ["floor"] = "地板",
            ["ceiling"] = "天花板",
            ["shootingRangeMark"] = "靶纸",
            ["mannequinPose"] = "人模姿势"
        };

        public IReadOnlyList<HideoutOption> Options { get; }

        public HideoutCustomizationCatalog(string runtime, ServerDatabase db)
        {
            string Read(string file) => File.ReadAllText(Path.Combine(runtime, "SPT_Data", "database", file));
            var locales = db.LocalesGlobal;
            var templates = JObject.Parse(Read("templates/customization.json"));
            var shared = db.GlobalCustomizationIds;
            var globals = JObject.Parse(Read("hideout/customisation.json"))["globals"] as JArray
                ?? throw new InvalidDataException("缺少藏身处外观选项。");
            var options = new Dictionary<string, HideoutOption>();
            var images = RewardImages.Hideout(runtime);

            void Add(string id, string type, string systemName, bool isDefault, string offerId = null)
            {
                var template = templates[id];
                if (template == null || (string)template["_id"] != id ||
                    CustomisationUnlock.TypeFromParent((string)template["_parent"]) != type)
                    throw new InvalidDataException($"外观模板与分类不匹配（{id}）。");

                string name = locales.GetValueOrDefault(id + " Name");
                if (string.IsNullOrWhiteSpace(name) && offerId != null)
                    name = locales.GetValueOrDefault(offerId + " name");
                if (string.IsNullOrWhiteSpace(name)) name = systemName ?? id;
                string included = shared.Contains(id) ? "全局已解锁" :
                    isDefault || (bool?)template["_props"]?["AvailableAsDefault"] == true ? "默认可用" : null;
                options.TryAdd(id, new(id, type, Categories[type], name, systemName ?? id, included,
                    (bool?)template["_props"]?["HiddenByDefault"] == true, images.GetValueOrDefault(id)));
            }

            // Only enabled offers can be equipped. Storage uses itemId, never the offer or decoration slot ID.
            foreach (var offer in globals)
            {
                string type = (string)offer["type"];
                if ((bool?)offer["isEnabled"] != true || type is not ("wall" or "floor" or "ceiling" or "shootingRangeMark"))
                    continue;
                Add((string)offer["itemId"], type, (string)offer["systemName"],
                    offer["conditions"] is JArray { Count: 0 }, (string)offer["id"]);
            }
            // Mannequin poses live in the customization table, outside hideout offers.
            foreach (var (id, template) in templates)
                if (CustomisationUnlock.TypeFromParent((string)template["_parent"]) == "mannequinPose" &&
                    (string)template["_type"] == "Item")
                    Add(id, "mannequinPose", (string)template["_name"], false);

            Options = Categories.Keys.SelectMany(type => options.Values.Where(o => o.Type == type).OrderBy(o => o.Name)).ToArray();
        }

        public int Unlock(Profile profile, IEnumerable<string> selectedIds = null)
        {
            profile.Rewards.EnsureCurrent();
            var selected = selectedIds?.ToHashSet();
            var owned = profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            var additions = Options.Where(o => o.IncludedBy == null && !owned.Contains(o.Id) &&
                    (selected == null || selected.Contains(o.Id)))
                .Select(o => new CustomisationUnlock(o.Id) { Type = o.Type }).ToArray();
            if (additions.Length > 0)
                profile.CustomisationUnlocks = [.. profile.CustomisationUnlocks, .. additions];
            return additions.Length;
        }
    }
}
