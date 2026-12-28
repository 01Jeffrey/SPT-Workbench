using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    // The clothing transfer preview only needs suit and model definitions.
    internal sealed class ArenaClothingCatalog
    {
        public JObject Templates { get; }
        public IReadOnlySet<string> ExtraSuitIds { get; }

        public ArenaClothingCatalog(string runtime, ServerDatabase db)
        {
            string path = Path.Combine(runtime, "SPT_Data", "database", "templates", "customization.json");
            Templates = JObject.Parse(File.ReadAllText(path));
            var excluded = db.TraderSuits.Select(s => s.SuiteId).ToHashSet();
            excluded.UnionWith(db.GlobalCustomizationIds);
            var ids = new HashSet<string>();
            foreach (var (id, template) in Templates)
                if (!excluded.Contains(id) && IsExtraSuit(template, Templates))
                    ids.Add(id);
            ExtraSuitIds = ids;
        }

        public int CountExtraClothing(IEnumerable<string> ids) => ExtraSuitIds.Intersect(ids).Count();

        private static bool IsExtraSuit(JToken template, JObject templates)
        {
            string parent = (string)template["_parent"];
            if (CustomisationUnlock.TypeFromParent(parent) != "suite" ||
                template["_props"] is not JObject props || props["Game"] is not JArray games ||
                !games.Values<string>().Contains("arena") || !games.Values<string>().Contains("regular") ||
                props["Side"] is not JArray sides || !sides.Values<string>().Any(s => s is "Bear" or "Usec"))
                return false;

            // SPT applies Body + Hands for an upper, Feet for a lower. Raw parts are not suit IDs.
            string[] parts = parent == "5cd944ca1388ce03a44dc2a4" ? ["Body", "Hands"] : ["Feet"];
            bool arena = false;
            foreach (string part in parts)
            {
                if (props[part]?.ToString() is not string id || templates[id] is not JObject model ||
                    model["_props"] is not JObject modelProps || (string)modelProps["BodyPart"] != part ||
                    modelProps["Side"] is not JArray modelSides || sides.Values<string>().Except(modelSides.Values<string>()).Any() ||
                    string.IsNullOrWhiteSpace((string)modelProps["Prefab"]?["path"])) return false;
                arena |= ((string)model["_name"])?.Contains("arena", StringComparison.OrdinalIgnoreCase) == true;
            }
            return arena;
        }
    }
}
