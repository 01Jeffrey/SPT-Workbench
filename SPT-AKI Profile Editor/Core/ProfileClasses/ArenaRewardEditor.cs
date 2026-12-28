using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    internal enum ArenaRewardGroup
    {
        BattlePass,
        ExtraClothing
    }

    internal sealed record ArenaReward(string Id, string Name, string Type, string Category, string Side,
        ArenaRewardGroup Group, int? Page, string Image, PendingMailItem Item = null);

    // Grant the underlying customization or item. Never claim a battle-pass slot or modify documents.
    internal sealed class ArenaRewardEditor
    {
        private readonly Profile profile;
        private readonly RewardContext context;
        private readonly IReadOnlySet<string> shared;
        public IReadOnlyList<ArenaReward> Entries { get; }

        public ArenaRewardEditor(Profile profile, string runtime, ServerDatabase db)
        {
            this.profile = profile;
            context = profile.Rewards;
            if (profile.Characters.Pmc.Inventory?.Items == null)
                throw new InvalidDataException("角色缺少库存数据。");

            var clothing = new ArenaClothingCatalog(runtime, db);
            string path = Path.Combine(runtime, "SPT_Data", "database", "season", "battlePass.json");
            var passes = JObject.Parse(File.ReadAllText(path))["battlePasses"] as JArray
                ?? throw new InvalidDataException("未找到本地通行证。");
            shared = db.GlobalCustomizationIds;
            var entries = new Dictionary<string, ArenaReward>();

            void AddCosmetic(string id, ArenaRewardGroup group, int? page = null, string image = null)
            {
                if (clothing.Templates[id] is not JObject template || (string)template["_id"] != id || (string)template["_type"] != "Item")
                    throw new InvalidDataException($"外观模板缺失（{id}）。");
                string parent = (string)template["_parent"];
                string type = CustomisationUnlock.TypeFromParent(parent);
                if (type is not ("head" or "voice" or "suite")) return;
                string category = type switch
                {
                    "head" => "头部", "voice" => "语音",
                    _ => parent == "5cd944ca1388ce03a44dc2a4" ? "上装" : "下装"
                };
                var sides = template["_props"]?["Side"]?.Values<string>().ToArray() ?? [];
                string side = sides.Contains("Bear") && sides.Contains("Usec") ? "通用" :
                    sides.Contains("Bear") ? "BEAR" : sides.Contains("Usec") ? "USEC" : "";
                if (side.Length == 0) return;
                entries.TryAdd(id, new(id, db.LocalesGlobal.GetValueOrDefault(id + " Name", id), type,
                    category, side, group, page, image));
            }

            foreach (var pass in passes)
            {
                int pageNumber = 0;
                foreach (var page in pass["pages"])
                {
                    pageNumber++;
                    foreach (var slot in page["rewards"])
                    foreach (var reward in slot["rewards"])
                    {
                        if (reward["gameMode"] is not JArray { Count: 1 } modes || (string)modes[0] != "arena")
                            continue;
                        string image = RewardImages.Local(runtime, "battle-pass", (string)slot["imageUrl"]);
                        switch ((string)reward["type"])
                        {
                            case "CustomizationDirect":
                                AddCosmetic((string)reward["target"], ArenaRewardGroup.BattlePass, pageNumber, image);
                                break;
                            case "Item":
                                if (!RewardPlan.TryCreateMail(db, reward, "Arena 奖励", out var mail, allowQuestItem: false))
                                    throw new InvalidDataException($"第 {pageNumber} 页物品模板不匹配。");
                                entries.TryAdd(mail.TemplateId, new(mail.TemplateId, mail.ItemName, "item", "武器", "通用",
                                    ArenaRewardGroup.BattlePass, pageNumber, image, mail));
                                break;
                            // AssortmentUnlock is a trader offer, not a free item.
                        }
                    }
                }
            }

            foreach (string id in clothing.ExtraSuitIds)
                AddCosmetic(id, ArenaRewardGroup.ExtraClothing);
            Entries = entries.Values.ToArray();
        }

        public HashSet<string> Owned()
        {
            var ids = context.OwnedItems();
            ids.UnionWith(shared);
            ids.UnionWith(profile.CustomisationUnlocks.Select(x => x.Id));
            return ids;
        }

        public RewardPlan Unlock(string id) => Grant(Entries.Where(x => x.Id == id));

        public RewardPlan UnlockAll(ArenaRewardGroup group) => Grant(Entries.Where(x => x.Group == group));

        private RewardPlan Grant(IEnumerable<ArenaReward> rewards)
        {
            var owned = Owned();
            var plan = new RewardPlan();
            foreach (var reward in rewards)
            {
                if (!owned.Add(reward.Id)) continue;
                if (reward.Item != null) plan.Mail.Add(reward.Item);
                else plan.Unlocks.Add(new(reward.Id) { Type = reward.Type });
            }
            plan.Grant(profile);
            return plan;
        }
    }
}
