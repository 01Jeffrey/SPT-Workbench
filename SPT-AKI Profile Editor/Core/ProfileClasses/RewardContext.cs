using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    // One snapshot per Profile.Load. Keep only the fields not already in the editable model.
    internal sealed class RewardContext
    {
        private readonly Profile profile;
        private readonly Character pmc;
        private readonly Dictionary<string, long> mailExpiry = [];

        public int? PveLevel { get; }
        public bool PveBadgeSelected { get; }
        public string DisplayedMode { get; }
        public int? DisplayedLevel { get; }
        public JObject PrestigeRecords { get; }
        public JObject ExtraQuests { get; }
        public JObject Ending { get; }

        public TimeSpan? NextMailExpiry()
        {
            long now = profile.Clock.GetUtcNow().ToUnixTimeSeconds();
            long next = mailExpiry.Values.Where(t => t > now).DefaultIfEmpty(long.MaxValue).Min();
            return next == long.MaxValue ? null : TimeSpan.FromSeconds(Math.Min(next - now, 86400));
        }

        public RewardContext(Profile profile)
        {
            this.profile = profile;
            pmc = profile.Characters?.Pmc;
            if (pmc?.Info == null || string.IsNullOrEmpty(profile.LoadedText))
                throw new InvalidDataException("请先载入角色存档。");

            var source = JObject.Parse(profile.LoadedText);
            if ((bool?)source["info"]?["wipe"] == true || source["spt"]?["pendingPrestige"] is { Type: not JTokenType.Null })
                throw new InvalidDataException("角色正在清档或结算转生，请先在游戏内完成结算。");
            if (profile.CustomisationUnlocks == null)
                throw new InvalidDataException("缺少角色外观授权数据。");

            var character = source["characters"]["pmc"];
            var info = character["Info"];
            if (info["PrestigeLevels"] is JObject levels && levels["pve"]?.Type == JTokenType.Integer)
                PveLevel = (int)levels["pve"];
            PveBadgeSelected = (string)info["SelectedPrestigeGameMode"] == "pve";
            DisplayedMode = (string)info["PrestigeGameMode"];
            if (info["PrestigeLevel"]?.Type == JTokenType.Integer)
                DisplayedLevel = (int)info["PrestigeLevel"];

            PrestigeRecords = (character["Prestige"] as JObject)?.DeepClone() as JObject;
            Ending = (character["Ending"] as JObject)?.DeepClone() as JObject;
            if (source["spt"] is JObject spt)
                ExtraQuests = spt["extraRepeatableQuests"] switch
                {
                    null or { Type: JTokenType.Null } => new JObject(),
                    JObject quests => (JObject)quests.DeepClone(),
                    _ => null
                };

            foreach (var message in source.SelectTokens("dialogues.*.messages[*]"))
            {
                if ((bool?)message["rewardCollected"] == true || (bool?)message["hasRewards"] == false ||
                    message["items"] is not JObject attachments || attachments["data"] is not JArray data)
                    continue;
                long lifetime = (long?)message["maxStorageTime"] ?? 0;
                // SPT MessageExtensions.HasExpired keeps the last second inclusive.
                long expires = lifetime > 0 && (long?)message["dt"] is long sent && sent < long.MaxValue - lifetime
                    ? sent + lifetime + 1 : long.MaxValue;
                foreach (var item in data)
                    if ((string)item["_tpl"] is string id)
                        mailExpiry[id] = Math.Max(mailExpiry.GetValueOrDefault(id), expires);
            }
        }

        public void EnsureCurrent()
        {
            if (pmc != profile.Characters.Pmc)
                throw new InvalidOperationException("角色已更换，请重新打开当前页面。");
        }

        public HashSet<string> OwnedItems()
        {
            EnsureCurrent();
            long now = profile.Clock.GetUtcNow().ToUnixTimeSeconds();
            var owned = pmc.Inventory.Items.Select(x => x.Tpl).ToHashSet();
            foreach (var (id, expires) in mailExpiry)
                if (expires > now) owned.Add(id);
            owned.UnionWith(profile.PendingMails.Select(m => m.TemplateId));
            return owned;
        }
    }
}
