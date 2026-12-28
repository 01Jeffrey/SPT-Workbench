using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    // SPT 5.0 (48982) supplies the PvE table only. Match the distinct variants from
    // https://escapefromtarkov.fandom.com/wiki/Prestige to local template IDs, never translated names.
    internal sealed class PvpPrestigeRewards
    {
        private const string Finka = "68f244ae22c8979ee308f4d8";
        private const string Origins = "6841b6b674a3c16f5e03d653";
        private const string Hardened = "68f11224197b61ffe703b16f";

        private sealed record Tier(string DogTag, string Target, string Poster, params string[] OtherItems);

        private static readonly Tier[] Variants =
        [
            new("674dbf593bee1152d407f005", null, "6759bb94b8913ff13e049669"),
            new("675dcfea7ae1a8792107ca99", null, "6759e07e4ff23436160d7fed",
                "674d90b55704568fe60bc8f5"), // Akula
            new("6841818c20f5c35b53017729", "6841c50c3fcc417de40a676a", "6841b179322db20d190b4b99",
                Origins),
            new("6841b11620f5c35b5301772b", "6841c7963fcc417de40a676c", "6841b1ff51bf8645f7067bca"),
            new("68f113af8c147e61f50fb520", "6841c7f03fcc417de40a676e", "68f0f8a1375a44d1ed01ea4b",
                Finka), // Required by the Bitcoin craft, distinct from PvE ivory
            new("68f11478a1e799f1c3027c77", "68f11506a1e799f1c3027c79", "68f0f8f1a1e799f1c3027c71",
                Hardened, "68f117b8121d878a2303eee0") // Gamma (Loui Peeton)
        ];

        public List<CustomisationUnlock> Unlocks { get; } = [];
        public List<PendingMailItem> Items { get; } = [];
        public int MissingTemplates { get; private set; }

        public static void Populate(IEnumerable<PrestigeTier> tiers, ServerDatabase db, JObject cosmetics, IReadOnlySet<string> shared)
        {
            // Exclude even unclaimed PvE rewards, across every level. Do not grant the same template twice.
            var excluded = new HashSet<string>(shared);
            excluded.UnionWith(tiers.SelectMany(t => t.Items).Select(i => i.TemplateId));
            excluded.UnionWith(tiers.SelectMany(t => t.Unlocks).Select(u => u.Id));

            foreach (var tier in tiers)
            {
                if (tier.Level > Variants.Length) continue;
                var variant = Variants[tier.Level - 1];
                var rewards = tier.Pvp;
                AddUnlock(variant.DogTag, "dogTag");
                AddUnlock(variant.Target, "shootingRangeMark");

                foreach (var id in variant.OtherItems.Prepend(variant.Poster))
                {
                    if (!excluded.Add(id)) continue;
                    if (!db.ItemsDB.TryGetValue(id, out var item) || item.Type != "Item" || item.Id != id)
                    {
                        rewards.MissingTemplates++;
                        continue;
                    }
                    string name = id switch
                    {
                        Finka => item.LocalizedName + "（普通款）",
                        Origins or Hardened => item.LocalizedName + "（彩色版）",
                        _ => item.LocalizedName
                    };
                    rewards.Items.Add(new PendingMailItem
                    {
                        TemplateId = id, ItemName = name, Count = 1, FoundInRaid = true,
                        MessageText = $"PvP 转生 {tier.Level} 级奖励 · {name}"
                    });
                }

                void AddUnlock(string id, string type)
                {
                    if (id == null || !excluded.Add(id)) return;
                    if (cosmetics[id] is not JObject entry || (string)entry["_id"] != id ||
                        CustomisationUnlock.TypeFromParent((string)entry["_parent"]) != type)
                    {
                        rewards.MissingTemplates++;
                        return;
                    }
                    rewards.Unlocks.Add(new(id) { Type = type, Source = "prestige" });
                }
            }
        }
    }
}
