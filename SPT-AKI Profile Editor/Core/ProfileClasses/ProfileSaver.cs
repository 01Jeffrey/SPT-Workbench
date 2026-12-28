using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using static SPT_AKI_Profile_Editor.Core.ProfileClasses.ProfileSaver;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    public static class SaveEntryExtension
    {
        public static string LocalizedName(this SaveEntry entry)
            => entry switch
            {
                SaveEntry.UserBuilds => AppData.AppLocalization.GetLocalizedString("tab_presets_title"),
                SaveEntry.Suits => AppData.AppLocalization.GetLocalizedString("tab_clothing_title"),
                SaveEntry.Traders => AppData.AppLocalization.GetLocalizedString("tab_merchants_title"),
                SaveEntry.Encyclopedia => AppData.AppLocalization.GetLocalizedString("tab_examined_items_title"),
                SaveEntry.CharacterInfoPmc => $"{AppData.AppLocalization.GetLocalizedString("tab_info_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_pmc")})",
                SaveEntry.CharacterInfoScav => $"{AppData.AppLocalization.GetLocalizedString("tab_info_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_scav")})",
                SaveEntry.CharacterHealthPmc => $"{AppData.AppLocalization.GetLocalizedString("tab_info_health")} ({AppData.AppLocalization.GetLocalizedString("tab_info_pmc")})",
                SaveEntry.CharacterHealthScav => $"{AppData.AppLocalization.GetLocalizedString("tab_info_health")} ({AppData.AppLocalization.GetLocalizedString("tab_info_scav")})",
                SaveEntry.Quests => AppData.AppLocalization.GetLocalizedString("tab_quests_title"),
                SaveEntry.CommonSkillsPmc => $"{AppData.AppLocalization.GetLocalizedString("tab_skills_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_pmc")})",
                SaveEntry.CommonSkillsScav => $"{AppData.AppLocalization.GetLocalizedString("tab_skills_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_scav")})",
                SaveEntry.MasteringSkillsPmc => $"{AppData.AppLocalization.GetLocalizedString("tab_mastering_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_pmc")})",
                SaveEntry.MasteringSkillsScav => $"{AppData.AppLocalization.GetLocalizedString("tab_mastering_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_scav")})",
                SaveEntry.StashPmc => $"{AppData.AppLocalization.GetLocalizedString("tab_stash_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_pmc")})",
                SaveEntry.StashScav => $"{AppData.AppLocalization.GetLocalizedString("tab_stash_title")} ({AppData.AppLocalization.GetLocalizedString("tab_info_scav")})",
                SaveEntry.Hideout => $"{AppData.AppLocalization.GetLocalizedString("tab_hideout_title")} ({AppData.AppLocalization.GetLocalizedString("tab_hideout_zones")})",
                SaveEntry.HideoutCrafts => $"{AppData.AppLocalization.GetLocalizedString("tab_hideout_title")} ({AppData.AppLocalization.GetLocalizedString("tab_hideout_crafts_unlock")})",
                SaveEntry.HideoutStartedCrafts => $"{AppData.AppLocalization.GetLocalizedString("tab_hideout_title")} ({AppData.AppLocalization.GetLocalizedString("tab_hideout_crafts")})",
                SaveEntry.Bonuses => AppData.AppLocalization.GetLocalizedString("tab_stash_additional_lines"),
                SaveEntry.Dialogues => "邮件发送",
                SaveEntry.Prestige => "PvE 转生",
                SaveEntry.Achievements => "成就",
                _ => entry.ToString(),
            };
    }

    public static class IEnumerableExtension
    {
        public static bool HaveAllErrors(this IEnumerable<SaveException> entries)
            => Enum.GetNames<SaveEntry>().Length == entries.Count();

        public static string GetLocalizedDescription(this IEnumerable<SaveException> exceptions)
            => string.Join("\n", exceptions.Select(x => $"{x.Entry.LocalizedName()}: {x.Exception.Message}"));
    }

    public class ProfileSaver(Profile profile, AppSettings appSettings, ServerDatabase serverDatabase)
    {
        private readonly List<SaveException> exceptions = [];

        public enum SaveEntry
        {
            Suits,
            Traders,
            Encyclopedia,
            CharacterInfoPmc,
            CharacterInfoScav,
            CharacterHealthPmc,
            CharacterHealthScav,
            Quests,
            CommonSkillsPmc,
            CommonSkillsScav,
            MasteringSkillsPmc,
            MasteringSkillsScav,
            StashPmc,
            StashScav,
            Hideout,
            UserBuilds,
            HideoutCrafts,
            HideoutStartedCrafts,
            Bonuses,
            Dialogues,
            Prestige,
            Achievements
        }

        private static JsonSerializerSettings SeriSettings => new()
        {
            Formatting = Formatting.Indented,
            Converters = [new StringEnumConverterExt()]
        };

        public List<SaveException> Save(string targetPath, string savePath = null)
        {
            if (string.IsNullOrEmpty(savePath))
                savePath = targetPath;
            string source = File.ReadAllText(targetPath);
            profile.EnsureUnchanged(targetPath, source);
            using var reader = new JsonTextReader(new StringReader(source)) { DateParseHandling = DateParseHandling.None };
            JObject jobject = JObject.Load(reader);
            JToken pmc = jobject.SelectToken("characters")["pmc"];
            JToken scav = jobject.SelectToken("characters")["scav"];
            WriteCharacterInfo(pmc, profile.Characters.Pmc, SaveEntry.CharacterInfoPmc);
            WriteCharacterInfo(scav, profile.Characters.Scav, SaveEntry.CharacterInfoScav);
            WriteCharacterHealth(pmc, profile.Characters.Pmc.Health, SaveEntry.CharacterHealthPmc);
            WriteCharacterHealth(scav, profile.Characters.Scav.Health, SaveEntry.CharacterHealthScav);
            WriteEncyclopedia(pmc);
            WriteTraders(pmc, profile.Characters.Pmc);
            WriteTraders(scav, profile.Characters.Scav);
            WriteQuests(pmc);
            WriteHideout(pmc, profile.Characters.Pmc.Inventory, out string newStash);
            WriteHideoutCrafts(pmc);
            WriteHideoutStartedCrafts(pmc);
            WriteSkills(profile.Characters.Pmc.Skills.Common, pmc, "Common", SaveEntry.CommonSkillsPmc);
            WriteSkills(profile.Characters.Scav.Skills.Common, scav, "Common", SaveEntry.CommonSkillsScav);
            WriteSkills(profile.Characters.Pmc.Skills.Mastering, pmc, "Mastering", SaveEntry.MasteringSkillsPmc);
            WriteSkills(profile.Characters.Scav.Skills.Mastering, scav, "Mastering", SaveEntry.MasteringSkillsScav);
            WriteSuits(jobject);
            WriteStashBonus(pmc);
            // Stash writing always must be after after writing hideout due to update stashes by hideout area stages
            WriteStash(pmc, profile.Characters.Pmc.Inventory, newStash, SaveEntry.StashPmc);
            WriteStash(scav, profile.Characters.Scav.Inventory, null, SaveEntry.StashScav);
            WriteUserBuilds(jobject);
            WritePendingMails(jobject);
            try { profile.Prestige?.WriteTo(jobject); }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Prestige, ex)); }
            try
            {
                AppendAchievements(pmc, profile.Characters.Pmc.Achievements);
                AppendAchievements(scav, profile.Characters.Scav.Achievements);
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Achievements, ex)); }
            if (exceptions.Count == 0)
            {
                string json = SerializeProfile(jobject);
                _ = JObject.Parse(json);
                profile.EnsureUnchanged(targetPath, File.ReadAllText(targetPath));
                FileCommit.Write(savePath, json);
            }
            return exceptions;
        }

        private static void AppendAchievements(JToken character, JObject completed)
        {
            if (completed == null || completed.Count == 0) return;
            character["Achievements"] ??= new JObject();
            var destination = (JObject)character["Achievements"];
            foreach (var (id, timestamp) in completed)
                if (!destination.ContainsKey(id)) destination.Add(id, timestamp);
        }

        private static string SerializeProfile(JObject profileObject)
        {
            JsonSerializer jsonSerializer = JsonSerializer.CreateDefault(SeriSettings);
            jsonSerializer.Formatting = Formatting.Indented;

            StringBuilder sb = new(256);
            StringWriter sw = new(sb, CultureInfo.InvariantCulture);
            using (JsonTextWriter jsonWriter = new(sw))
            {
                jsonWriter.Formatting = jsonSerializer.Formatting;
                jsonWriter.IndentChar = '\t';
                jsonWriter.Indentation = 1;

                jsonSerializer.Serialize(jsonWriter, profileObject);
            }

            return sw.ToString();
        }

        private void UpdateStashForHideoutArea(HideoutAreaInfo hideoutAreaInfo, string type, int level, CharacterInventory inventory)
        {
            if (hideoutAreaInfo == null)
                return;
            var areaInfoObject = JObject.Parse(hideoutAreaInfo.Stages[level.ToString()].ToString());
            var areaStageContainer = (string)areaInfoObject["container"];
            inventory.HideoutAreaStashes ??= [];
            if (!inventory.HideoutAreaStashes.TryGetValue(type, out var containerId) || string.IsNullOrEmpty(containerId))
                containerId = hideoutAreaInfo.Id;
            if (!string.IsNullOrEmpty(areaStageContainer))
            {
                var inventoryItemsList = inventory.Items.ToList();
                inventory.HideoutAreaStashes[type] = containerId;
                var inventoryItem = inventory.Items.FirstOrDefault(x => x.Id == containerId);
                if (inventoryItem != null)
                    inventoryItem.Tpl = areaStageContainer;
                else
                    inventoryItemsList.Add(new InventoryItem() { Id = containerId, Tpl = areaStageContainer });

                if (type == appSettings.HideoutAreaEquipmentPresetsType.ToString() && serverDatabase.ItemsDB.ContainsKey(areaStageContainer))
                    AddMissingPresetStandItems(areaStageContainer, inventoryItemsList, containerId, inventory.Pockets);
                inventory.Items = [.. inventoryItemsList];
            }
            else
            {
                if (inventory.Items.Any(x => x.ParentId == containerId))
                    throw new InvalidOperationException("该藏身处容器中仍有物品，请先清空后再降级。");
                inventory.HideoutAreaStashes.Remove(type);
                inventory.Items = [.. inventory.Items.Where(x => x.Id != containerId)];
            }
        }

        private void AddMissingPresetStandItems(string container, List<InventoryItem> inventoryItemsList, string areaId, string pocketsTpl)
        {
            var slots = serverDatabase.ItemsDB[container].Properties?.Slots;
            if (slots == null)
                return;

            void AddItem(string id, string tpl, string parentId, string slotId)
            {
                InventoryItem newItem = new()
                {
                    Id = id,
                    Tpl = tpl,
                    ParentId = parentId,
                    SlotId = slotId
                };
                inventoryItemsList.Add(newItem);
            }

            foreach (var mannequinSlot in slots)
            {
                if (inventoryItemsList.FirstOrDefault(x => x.ParentId == areaId && x.SlotId == mannequinSlot.Name) != null)
                    continue;
                List<string> iDs = [.. inventoryItemsList.Select(x => x.Id)];
                string newId = ExtMethods.GenerateNewId(iDs);
                AddItem(newId, appSettings.MannequinInventoryTpl, areaId, mannequinSlot.Name);
                iDs.Add(newId);
                // Add pocket child item
                AddItem(ExtMethods.GenerateNewId(iDs), pocketsTpl, newId, appSettings.PocketsSlotId);
            }
        }

        private void WriteSuits(JObject jobject)
        {
            try
            {
                var source = jobject["customisationUnlocks"];
                var original = source.ToObject<CustomisationUnlock[]>();
                if (JsonConvert.SerializeObject(original) != JsonConvert.SerializeObject(profile.CustomisationUnlocks))
                    source.Replace(JToken.FromObject(profile.CustomisationUnlocks));
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Suits, ex)); }
        }

        private void WriteTraders(JToken token, Character character)
        {
            try
            {
                JToken TradersInfo = token.SelectToken("TradersInfo");
                var tradersIdsForRemove = profile.ModdedEntitiesForRemoving
                    .Where(x => x.Type == ModdedEntityType.Merchant)
                    .Select(x => x.Id);
                if (tradersIdsForRemove.Any())
                    TradersInfo.RemoveFields(tradersIdsForRemove);
                foreach (var trader in character.TraderStandings.Where(x => !tradersIdsForRemove.Contains(x.Key)))
                {
                    JToken traderToken = TradersInfo.SelectToken($"['{trader.Key}']");
                    var traderInfo = character.TraderStandings[trader.Key];
                    traderToken["loyaltyLevel"] = traderInfo.LoyaltyLevel;
                    traderToken["salesSum"] = traderInfo.SalesSum;
                    if (traderToken["standing"]?.Value<float>() != traderInfo.Standing)
                        traderToken["standing"] = Math.Round(traderInfo.Standing, 2);
                    traderToken["unlocked"] = traderInfo.Unlocked;
                }
                if (token["RagfairInfo"]["rating"]?.Value<float>() != character.RagfairInfo.Rating)
                    token["RagfairInfo"]["rating"] = Math.Round(character.RagfairInfo.Rating, 2);
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Traders, ex)); }
        }

        private void WriteEncyclopedia(JToken pmc)
        {
            try { pmc.SelectToken("Encyclopedia").Replace(JToken.FromObject(profile.Characters.Pmc.Encyclopedia)); }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Encyclopedia, ex)); }
        }

        private void WriteCharacterInfo(JToken character, Character profileCharacter, SaveEntry entry)
        {
            try
            {
                JToken infoToken = character.SelectToken("Info");
                infoToken["Nickname"] = profileCharacter.Info.Nickname;
                infoToken["Level"] = profileCharacter.Info.Level;
                infoToken["Experience"] = profileCharacter.Info.Experience;
                character.SelectToken("Customization")["Head"] = profileCharacter.Customization.Head;
                character.SelectToken("Customization")["Voice"] = profileCharacter.Customization.Voice;

                if (!profileCharacter.IsScav)
                {
                    infoToken["LowerNickname"] = profileCharacter.Info.Nickname.ToLower();
                    infoToken["Side"] = profileCharacter.Info.Side;
                    if (character["TarCoinBalance"] != null || profileCharacter.TarCoinBalance != 0)
                        character["TarCoinBalance"] = profileCharacter.TarCoinBalance;
                }
            }
            catch (Exception ex) { exceptions.Add(new(entry, ex)); }
        }

        private void WriteCharacterHealth(JToken character, CharacterHealth characterHealth, SaveEntry entry)
        {
            try
            {
                JToken healthToken = character.SelectToken("Health");
                // SPT 5 stores fractional health. Preserve the original precision of untouched values.
                static void Update(JToken token, CharacterMetric metric)
                {
                    if (token["Current"].Value<float>() != metric.Current)
                        token["Current"] = metric.Current;
                    if (token["Maximum"].Value<float>() != metric.Maximum)
                        token["Maximum"] = metric.Maximum;
                }

                Update(healthToken["Energy"], characterHealth.Energy);
                Update(healthToken["Hydration"], characterHealth.Hydration);
                var parts = healthToken["BodyParts"];
                Update(parts["Head"]["Health"], characterHealth.BodyParts.Head.Health);
                Update(parts["Chest"]["Health"], characterHealth.BodyParts.Chest.Health);
                Update(parts["Stomach"]["Health"], characterHealth.BodyParts.Stomach.Health);
                Update(parts["LeftArm"]["Health"], characterHealth.BodyParts.LeftArm.Health);
                Update(parts["RightArm"]["Health"], characterHealth.BodyParts.RightArm.Health);
                Update(parts["LeftLeg"]["Health"], characterHealth.BodyParts.LeftLeg.Health);
                Update(parts["RightLeg"]["Health"], characterHealth.BodyParts.RightLeg.Health);
            }
            catch (Exception ex) { exceptions.Add(new(entry, ex)); }
        }

        private void WriteQuests(JToken pmc)
        {
            try
            {
                JToken questsToken = pmc.SelectToken("Quests");
                List<JToken> questsForRemove = [];

                var questsObject = questsToken.ToObject<CharacterQuest[]>();
                if (questsObject.Length != 0)
                {
                    for (int index = 0; index < questsObject.Length; ++index)
                    {
                        JToken questToken = questsToken[index];
                        var quest = questToken.ToObject<CharacterQuest>();

                        var edited = profile.Characters.Pmc.Quests.Where(x => x.Qid == quest.Qid).FirstOrDefault();
                        if (edited != null)
                        {
                            if (questToken["startTime"] is JValue stVal && stVal.Type == JTokenType.Float)
                                questToken["startTime"] = (long)Math.Round(Convert.ToDouble(stVal.Value, CultureInfo.InvariantCulture));
                            if (quest != null && quest.Status != edited.Status)
                            {
                                questToken["status"] = edited.Status.ToString();
                                questToken["startTime"] = edited.StartTime;
                                questToken["statusTimers"] = JObject.FromObject(edited.StatusTimers);
                                if (edited.Status <= QuestStatus.AvailableForStart && questToken["completedConditions"] != null)
                                    questToken["completedConditions"]?.Replace(JToken.FromObject(Array.Empty<string>()));
                            }
                        }
                        else
                            questsForRemove.Add(questToken);
                    }

                    foreach (var token in questsForRemove)
                        token.Remove();

                    foreach (var quest in profile.Characters.Pmc.Quests.Where(x => !questsObject.Any(y => y.Qid == x.Qid)))
                    {
                        var lastQuestToken = questsToken.LastOrDefault();
                        if (lastQuestToken != null)
                            lastQuestToken.AddAfterSelf(JObject.FromObject(quest));
                        else
                        {
                            questsToken.Replace(JToken.FromObject(new CharacterQuest[] { quest }));
                            questsToken = pmc.SelectToken("Quests");
                        }
                    }
                }
                else
                    questsToken.Replace(JToken.FromObject(profile.Characters.Pmc.Quests));
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Quests, ex)); }
        }

        private void WriteSkills(CharacterSkill[] skills, JToken character, string type, SaveEntry entry)
        {
            try
            {
                JToken skillsToken = character.SelectToken("Skills").SelectToken(type);
                var skillsObject = skillsToken.ToObject<CharacterSkill[]>();
                if (skillsObject.Length > 0)
                {
                    for (int index = 0; index < skillsObject.Length; ++index)
                    {
                        JToken skillToken = skillsToken[index];
                        var probe = skillToken?.ToObject<CharacterSkill>();
                        var edited = skills.Where(x => x.Id == probe.Id).FirstOrDefault();
                        if (edited != null && probe != null && edited.Progress != probe.Progress)
                            skillToken["Progress"] = edited.Progress;
                    }
                    foreach (var skill in skills.Where(x => !skillsObject.Any(y => y.Id == x.Id)))
                        skillsToken.LastOrDefault().AddAfterSelf(JObject.FromObject(skill));
                }
                else
                    skillsToken.Replace(JToken.FromObject(skills));
            }
            catch (Exception ex) { exceptions.Add(new(entry, ex)); }
        }

        private void WriteStashBonus(JToken pmc)
        {
            try
            {
                var bonuses = (JArray)pmc["Bonuses"];
                int rows = profile.Characters.Pmc.StashRowsBonusCount;
                var bonus = bonuses.FirstOrDefault(x => (string)x["type"] == CharacterBonus.StashRowsType);
                if (rows <= 0)
                    bonus?.Remove();
                else if (bonus != null)
                    bonus["value"] = rows;
                else
                    bonuses.Add(JObject.FromObject(CharacterBonus.CreateStashRowsBonus(rows)).RemoveNullAndEmptyProperties());
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Bonuses, ex)); }
        }

        private void WriteStash(JToken characterToken, CharacterInventory inventory, string newStash, SaveEntry entry)
        {
            try
            {
                var inventoryToken = characterToken["Inventory"];
                var stored = (JArray)inventoryToken["items"];
                var existingIds = new HashSet<string>(StringComparer.Ordinal);
                var edited = inventory.Items.ToDictionary(x => x.Id, StringComparer.Ordinal);
                // Each mannequin has its own pockets. Only update the instance actually edited.
                for (int i = stored.Count - 1; i >= 0; --i)
                {
                    var item = stored[i];
                    string id = (string)item["_id"];
                    if (!edited.TryGetValue(id, out var current))
                    {
                        stored.RemoveAt(i);
                        continue;
                    }
                    existingIds.Add(id);
                    string template = id == inventory.Stash && !string.IsNullOrEmpty(newStash) ? newStash : current.Tpl;
                    if (template != (string)item["_tpl"])
                        item["_tpl"] = template;
                }
                JsonSerializer serializer = JsonSerializer.Create(SeriSettings);
                foreach (var item in inventory.Items.Where(x => !existingIds.Contains(x.Id)))
                    stored.Add(JObject.FromObject(item, serializer).RemoveNullAndEmptyProperties());
                if (inventory.HideoutAreaStashes != null)
                    inventoryToken["hideoutAreaStashes"] = JToken.FromObject(inventory.HideoutAreaStashes);
            }
            catch (Exception ex) { exceptions.Add(new(entry, ex)); }
        }

        private void WriteHideout(JToken pmc, CharacterInventory inventory, out string newStash)
        {
            newStash = string.Empty;
            try
            {
                JToken areasToken = pmc.SelectToken("Hideout").SelectToken("Areas");
                var hideoutAreasObject = areasToken.ToObject<HideoutArea[]>();
                for (int i = 0; i < hideoutAreasObject.Length; i++)
                {
                    JToken areaToken = areasToken[i];
                    var probe = areaToken.ToObject<HideoutArea>();
                    var areaInfo = profile.Characters.Pmc.Hideout.Areas.Where(x => x.Type == probe.Type).FirstOrDefault();
                    if (areaInfo == null || areaInfo.Level == probe.Level)
                        continue;
                    var areaDBInfo = serverDatabase.HideoutAreaInfos
                        .Where(x => x.Type == probe.Type)
                        .FirstOrDefault();
                    if (areaInfo.Level > 0 && areaInfo.Level > probe.Level)
                    {
                        for (int l = probe.Level + 1; l <= areaInfo.Level; l++)
                        {
                            var areaBonuses = areaDBInfo.Stages[l.ToString()];
                            if (areaBonuses == null)
                                continue;
                            var areaInfoObject = JObject.Parse(areaBonuses.ToString());
                            var BonusesList = areaInfoObject.SelectToken("bonuses").ToObject<List<JToken>>();
                            if (BonusesList == null || BonusesList.Count == 0)
                                continue;
                            foreach (var listItem in BonusesList)
                            {
                                var bonus = listItem.ToObject<CharacterBonus>();
                                if (bonus == null)
                                    continue;
                                switch (bonus.Type)
                                {
                                    case "StashSize":
                                        newStash = bonus.TemplateId;
                                        break;

                                    case "MaximumEnergyReserve":
                                        pmc.SelectToken("Health").SelectToken("Energy")["Maximum"] = Math.Max(110, profile.Characters.Pmc.Health.Energy.Maximum);
                                        break;
                                }
                                ((JArray)pmc["Bonuses"]).Add(listItem.DeepClone());
                            }
                        }
                    }
                    areaToken["level"] = areaInfo.Level;
                    UpdateStashForHideoutArea(areaDBInfo, areaInfo.Type.ToString(), areaInfo.Level, inventory);
                }
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Hideout, ex)); }
        }

        private void WriteHideoutCrafts(JToken pmc)
        {
            try
            {
                var known = profile.Characters.Pmc.HideoutProductions.ToDictionary(x => x.Production.Id, x => x.Added);
                var recipes = (JArray)pmc["UnlockedInfo"]["unlockedProductionRecipe"];
                foreach (var id in recipes.Where(x => known.TryGetValue((string)x, out bool selected) && !selected).ToList())
                    id.Remove();
                foreach (var recipe in known.Where(x => x.Value && !recipes.Values<string>().Contains(x.Key)))
                    recipes.Add(recipe.Key);
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.HideoutCrafts, ex)); }
        }

        private void WriteHideoutStartedCrafts(JToken pmc)
        {
            try
            {
                var forSave = profile.Characters.Pmc.Hideout?.Production;
                if (forSave != null && forSave.Count != 0)
                {
                    JToken productionToken = pmc.SelectToken("Hideout").SelectToken("Production");
                    if (productionToken == null)
                        return;
                    foreach (var startedCraft in forSave?.Values)
                    {
                        var production = productionToken[startedCraft.RecipeId];
                        if (production == null)
                            continue;
                        production["Progress"] = startedCraft.Progress;
                        production["StartTimestamp"] = startedCraft.StartTimestamp;
                    }
                    var existCrafts = productionToken.ToObject<Dictionary<string, object>>()?.Keys;
                    var forRemove = existCrafts.Except(forSave.Keys);
                    productionToken.RemoveFields(forRemove);
                }
                else
                {
                    var emptyDict = new Dictionary<string, object>();
                    pmc.SelectToken("Hideout").SelectToken("Production").Replace(JToken.FromObject(emptyDict));
                }
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.HideoutStartedCrafts, ex)); }
        }

        private void WriteUserBuilds(JObject jobject)
        {
            try
            {
                // Leave new SPT fields and unedited presets intact.
                var builds = jobject["userbuilds"];
                var original = builds.ToObject<UserBuilds>();
                if (JToken.DeepEquals(JToken.FromObject(original), JToken.FromObject(profile.UserBuilds)))
                    return;

                profile.UserBuilds.RemoveParentsFromBuilds();
                var edited = JObject.FromObject(profile.UserBuilds).RemoveNullAndEmptyProperties();
                foreach (string key in new[] { "weaponBuilds", "equipmentBuilds" })
                    builds[key] = edited[key] ?? new JArray();
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.UserBuilds, ex)); }
        }

        private void WritePendingMails(JObject jobject)
        {
            if (profile.PendingMails.Count == 0) return;
            try
            {
                if (jobject["dialogues"] is not JObject dialogues)
                {
                    dialogues = [];
                    jobject["dialogues"] = dialogues;
                }
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (var mail in profile.PendingMails)
                {
                    string sender = string.IsNullOrWhiteSpace(mail.SenderId) ? PendingMailItem.SystemSenderId : mail.SenderId;
                    if (dialogues[sender] is not JObject dlg)
                    {
                        dlg = new JObject
                        {
                            ["_id"] = sender,
                            ["type"] = mail.DialogueType,
                            ["messages"] = new JArray(),
                            ["pinned"] = false,
                            ["new"] = 0,
                            ["attachmentsNew"] = 0,
                            ["Users"] = null
                        };
                        dialogues[sender] = dlg;
                    }
                    if (dlg["messages"] is not JArray messages)
                    {
                        messages = [];
                        dlg["messages"] = messages;
                    }

                    string stashId = NewMongoId();
                    int maxStack = 1;
                    if (serverDatabase?.ItemsDB != null && serverDatabase.ItemsDB.TryGetValue(mail.TemplateId, out var tpl)
                        && tpl?.Properties?.StackMaxSize > 1)
                        maxStack = tpl.Properties.StackMaxSize;

                    var data = new JArray();
                    int remaining = Math.Max(1, mail.Count);
                    while (remaining > 0)
                    {
                        int stack = Math.Min(remaining, maxStack);
                        remaining -= stack;
                        var upd = new JObject { ["StackObjectsCount"] = stack };
                        if (mail.FoundInRaid) upd["SpawnedInSession"] = true;
                        data.Add(new JObject
                        {
                            ["_id"] = NewMongoId(),
                            ["_tpl"] = mail.TemplateId,
                            ["parentId"] = stashId,
                            ["slotId"] = "main",
                            ["upd"] = upd
                        });
                    }

                    messages.Add(new JObject
                    {
                        ["_id"] = NewMongoId(),
                        ["uid"] = sender,
                        ["type"] = mail.DialogueType,
                        ["dt"] = now++,
                        ["text"] = string.IsNullOrWhiteSpace(mail.MessageText) ? "补给物品已送达" : mail.MessageText.Trim(),
                        ["hasRewards"] = true,
                        ["rewardCollected"] = false,
                        ["items"] = new JObject { ["stash"] = stashId, ["data"] = data },
                        ["maxStorageTime"] = Math.Min((long)int.MaxValue, Math.Max(1L, mail.StorageDays) * 86400L)
                    });
                    dlg["new"] = ((int?)dlg["new"] ?? 0) + 1;
                    dlg["attachmentsNew"] = ((int?)dlg["attachmentsNew"] ?? 0) + 1;
                }
            }
            catch (Exception ex) { exceptions.Add(new(SaveEntry.Dialogues, ex)); }
        }

        private static string NewMongoId()
            => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    }

    public class SaveException(ProfileSaver.SaveEntry entry, Exception exception)
    {
        public SaveEntry Entry { get; } = entry;
        public Exception Exception { get; } = exception;
    }
}
