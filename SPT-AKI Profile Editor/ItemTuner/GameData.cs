using SPT_AKI_Profile_Editor.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ItemTuner
{
    internal class ItemEntry
    {
        public string Id;
        public string TemplateName;
        public string Name;
        public string ShortName;
        public string Family;
        public Dictionary<string, double> Values = new Dictionary<string, double>();

        /// <summary>是否已被修改（与原始基线不同）—— 列表里用红色显示（WPF 只能绑定属性，不能用字段）</summary>
        public bool Modified { get; set; }

        // mod 自定义物品
        public bool IsModItem;
        public string ModName;
        public string ModFilePath;
        public string ModFormat = "spt";
        public string CloneId;
        public Dictionary<string, bool> FieldAsString = new Dictionary<string, bool>(StringComparer.Ordinal);
        /// <summary>只读字段（mod 物品里来自克隆模板、mod 文件未覆盖的嵌套字段）</summary>
        public HashSet<string> ReadOnlyFields = new HashSet<string>(StringComparer.Ordinal);
        // Inherited values follow the source. They aren't local edits until explicitly overridden.
        public HashSet<string> InheritedFields { get; } = new(StringComparer.Ordinal);

        // 护甲专用只读信息
        public string ArmorRole;                     // 防弹衣/头盔、内衬/软甲、硬插板、其他护甲
        public bool BuiltIn;                         // 原版自带内衬（分类 BuiltInInserts，游戏内不可拆/不可单独购买）
        public List<string> Zones = new List<string>();    // 覆盖部位（中文）
        public List<string> Owners = new List<string>();   // 所属装备 · 槽位
        public string Material;                      // ArmorMaterial

        // 容器/仓库与医疗信息
        public string ContainerRole;                 // 主仓库、背包、箱子与容器、弹挂与胸挂、安全箱与口袋
        public string StimulatorBuffKey;             // 针剂/药膏关联的 globals.json Buffs 键名（如 BuffseTGchange）
        public bool HasGrids => Values.Keys.Any(k => k.StartsWith("Grids[", StringComparison.Ordinal));
        public int TotalGridCells
        {
            get
            {
                int total = 0;
                for (int i = 0; i < 16; i++)
                {
                    if (Values.TryGetValue($"Grids[{i}]._props.cellsH", out double w)
                        && Values.TryGetValue($"Grids[{i}]._props.cellsV", out double h))
                        total += (int)Math.Round(w) * (int)Math.Round(h);
                }
                return total;
            }
        }

        public string ListSubtitle => !string.IsNullOrEmpty(ContainerRole)
            ? $"{ContainerRole}  ·  {Id}"
            : Family + "  ·  " + Id;

        public string DisplayName
        {
            get
            {
                var n = string.IsNullOrEmpty(Name) ? (string.IsNullOrEmpty(TemplateName) ? Id : TemplateName) : Name;
                var s = string.IsNullOrEmpty(ShortName) ? "" : "  [" + ShortName + "]";

                string extra = "";
                if (BuiltIn) extra += "〔原版·不可拆〕";
                if (IsModItem) extra += "〔模组:" + (string.IsNullOrEmpty(ModName) ? "?" : ModName) + "〕";

                // 护甲零件（内衬/插板）同名很多，追加部位与槽位以便区分
                if (!string.IsNullOrEmpty(ArmorRole) && ArmorRole != Fields.RoleCarrier)
                {
                    if (Zones.Count > 0)
                    {
                        var z = Zones.Count > 3
                            ? string.Join("/", Zones.Take(3)) + "…"
                            : string.Join("/", Zones);
                        extra += "  （" + z + "）";
                    }
                    else if (Owners.Count > 0)
                    {
                        extra += "  （" + Owners[0] + "）";
                    }
                }
                return n + s + extra;
            }
        }

        /// <summary>用于“槽位候选”按钮的文字：原版/加装标记 · 名称 · 等级 · 耐久</summary>
        public string CandidateLabel
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(BuiltIn ? "【原版】" : "【可加装】");
                sb.Append(string.IsNullOrEmpty(Name) ? (TemplateName ?? Id) : Name);
                if (Zones.Count > 0) sb.Append("（").Append(string.Join("/", Zones.Take(3))).Append("）");
                double ac, md;
                if (Values.TryGetValue("armorClass", out ac) && ac > 0) sb.Append(" ").Append(JsonPatcher.Format(ac)).Append("级");
                if (Values.TryGetValue("MaxDurability", out md) && md > 0) sb.Append(" ").Append(JsonPatcher.Format(md)).Append("耐久");
                return sb.ToString();
            }
        }
    }

    internal partial class GameData
    {
        public string Runtime { get; private set; }
        private readonly Dictionary<string, byte[]> modVersions = new(StringComparer.OrdinalIgnoreCase);
        public string ItemsPath;
        public string LocalePath;
        public string ChecksPath;
        public string DataDir;
        public string BackupDir;
        public string BaselinePath;

        public string Text;
        public Dictionary<string, ItemEntry> Items = new Dictionary<string, ItemEntry>(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, double>> Baseline =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);

        /// <summary>装备模板id -> 它的槽位（含每个槽位允许的模板/分类 id）</summary>
        public Dictionary<string, List<SlotInfo>> SlotsByOwner = new Dictionary<string, List<SlotInfo>>(StringComparer.Ordinal);
        /// <summary>模板id -> 父级id（用于按分类展开槽位候选）</summary>
        public Dictionary<string, string> Parents = new Dictionary<string, string>(StringComparer.Ordinal);

        internal class SlotInfo
        {
            public string Name;
            public HashSet<string> Ids;
        }

        private const string RootItemId = "54009119af1c881c07000029";
        private string _builtInCategoryId;   // “BuiltInInserts” 分类节点 id（原版自带内衬）

        // ---------- 定位与加载 ----------

        private class SlotRef
        {
            public string OwnerId;
            public string OwnerName;
            public string SlotName;
            public HashSet<string> FilterIds;
        }

        public bool Load(string root, out string error)
        {
            error = null;
            try
            {
                Runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                ServerInstallation.Validate(Runtime);
                string data = Path.Combine(Runtime, "SPT_Data");
                ItemsPath = Path.Combine(data, "database", "templates", "items.json");
                LocalePath = Path.Combine(data, "database", "locales", "global", "ch.json");
                ChecksPath = Path.Combine(data, "checks.dat");
                string scope = Convert.ToHexString(XxHash3.Hash(Encoding.UTF8.GetBytes(Runtime.ToUpperInvariant())));
                DataDir = Path.Combine(AppContext.BaseDirectory, ".itemtuner", scope);
                BackupDir = Path.Combine(DataDir, "backup");
                BaselinePath = Path.Combine(DataDir, "baseline-values-v2.json");
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(BackupDir);

                if (!File.Exists(ItemsPath)) { error = "找不到物品库：" + ItemsPath; return false; }
                if (!File.Exists(LocalePath)) { error = "找不到中文本地化：" + LocalePath; return false; }

                Text = File.ReadAllText(ItemsPath, Encoding.UTF8);

                var names = new Dictionary<string, string>(StringComparer.Ordinal);
                var parents = new Dictionary<string, string>(StringComparer.Ordinal);
                var categoryIds = new HashSet<string>(StringComparer.Ordinal);
                var locale = LoadLocale(LocalePath);

                Items.Clear();
                var slots = new List<SlotRef>();

                using (var doc = JsonDocument.Parse(Text, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                }))
                {
                    var rootEl = doc.RootElement;

                    // 第一遍：名字 / 父级 / 分类集合 / 槽位索引
                    foreach (var prop in rootEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                        string par = GetString(prop.Value, "_parent");
                        names[prop.Name] = GetString(prop.Value, "_name");
                        parents[prop.Name] = par;
                        if (!string.IsNullOrEmpty(par)) categoryIds.Add(par);
                        if (names[prop.Name] == "BuiltInInserts") _builtInCategoryId = prop.Name;

                        JsonElement props;
                        if (!prop.Value.TryGetProperty("_props", out props) || props.ValueKind != JsonValueKind.Object)
                            continue;

                        JsonElement slotArr;
                        if (!props.TryGetProperty("Slots", out slotArr) || slotArr.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (var s in slotArr.EnumerateArray())
                        {
                            string sname = GetString(s, "_name");
                            if (string.IsNullOrEmpty(sname)) continue;

                            var set = new HashSet<string>(StringComparer.Ordinal);
                            JsonElement sp, filters;
                            if (s.TryGetProperty("_props", out sp) && sp.ValueKind == JsonValueKind.Object &&
                                sp.TryGetProperty("filters", out filters) && filters.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var f in filters.EnumerateArray())
                                {
                                    JsonElement fl;
                                    if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("Filter", out fl) &&
                                        fl.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var id in fl.EnumerateArray())
                                            if (id.ValueKind == JsonValueKind.String) set.Add(id.GetString());
                                    }
                                }
                            }

                            slots.Add(new SlotRef
                            {
                                OwnerId = prop.Name,
                                OwnerName = null,       // 稍后用 locale 填
                                SlotName = sname,
                                FilterIds = set
                            });
                        }
                    }

                    foreach (var sr in slots)
                    {
                        LocaleEntry le;
                        if (locale.TryGetValue(sr.OwnerId, out le) && !string.IsNullOrEmpty(le.Name)) sr.OwnerName = le.Name;
                        else sr.OwnerName = names.ContainsKey(sr.OwnerId) ? names[sr.OwnerId] : sr.OwnerId;
                    }

                    // 槽位索引（供“为什么这件护甲用哪些内衬/插板”展示）
                    SlotsByOwner.Clear();
                    foreach (var sr in slots)
                    {
                        List<SlotInfo> list;
                        if (!SlotsByOwner.TryGetValue(sr.OwnerId, out list))
                        {
                            list = new List<SlotInfo>();
                            SlotsByOwner[sr.OwnerId] = list;
                        }
                        list.Add(new SlotInfo { Name = sr.SlotName, Ids = sr.FilterIds });
                    }
                    Parents = parents;
                    TemplateNames = names;

                    // 第二遍：建立条目
                    foreach (var prop in rootEl.EnumerateObject())
                    {
                        if (prop.Name == RootItemId) continue;
                        if (categoryIds.Contains(prop.Name)) continue;
                        if (prop.Value.ValueKind != JsonValueKind.Object) continue;

                        JsonElement props;
                        if (!prop.Value.TryGetProperty("_props", out props) || props.ValueKind != JsonValueKind.Object)
                            continue;

                        string fam = DetectFamily(props, prop.Name, parents, names);
                        var specs = Fields.For(fam);

                        var vals = new Dictionary<string, double>(StringComparer.Ordinal);
                        foreach (var spec in specs)
                        {
                            double v;
                            if (TryGetNumberByPath(props, spec.Key, out v))
                                vals[spec.Key] = spec.Integer ? Math.Round(v) : v;
                        }
                        if (vals.Count == 0) continue;

                        var e = new ItemEntry
                        {
                            Id = prop.Name,
                            TemplateName = names[prop.Name],
                            Family = fam,
                            Values = vals
                        };

                        LocaleEntry le;
                        if (locale.TryGetValue(prop.Name, out le))
                        {
                            e.Name = le.Name;
                            e.ShortName = le.ShortName;
                        }

                        if (fam == Fields.FamilyArmor)
                            FillArmorInfo(e, props, slots, parents, categoryIds, _builtInCategoryId);
                        if (fam == Fields.FamilyContainer)
                            FillContainerInfo(e, prop.Name, parents, names);
                        if (props.TryGetProperty("StimulatorBuffs", out var sbEl) && sbEl.ValueKind == JsonValueKind.String)
                        {
                            string sbKey = sbEl.GetString();
                            if (!string.IsNullOrWhiteSpace(sbKey)) e.StimulatorBuffKey = sbKey;
                        }

                        Items[prop.Name] = e;
                    }
                }

                LoadBaseline();
                LoadModItems();
                RefreshModifiedFlags();
                ChecksumValid = CheckChecksum(out _);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>护甲：角色（本体/内衬/硬插板）、覆盖部位、所属装备槽位、材质。</summary>
        private static void FillArmorInfo(ItemEntry e, JsonElement props, List<SlotRef> slots,
            Dictionary<string, string> parents, HashSet<string> categoryIds, string builtInCategoryId)
        {
            // 覆盖部位
            JsonElement colliders;
            if (props.TryGetProperty("armorColliders", out colliders) && colliders.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in colliders.EnumerateArray())
                    if (c.ValueKind == JsonValueKind.String) e.Zones.Add(Fields.ZoneName(c.GetString()));
            }

            e.Material = GetString(props, "ArmorMaterial");

            // 自身是否带槽位（= 防弹衣/头盔本体）
            bool hasSlots = false;
            JsonElement slotArr;
            if (props.TryGetProperty("Slots", out slotArr) && slotArr.ValueKind == JsonValueKind.Array && slotArr.GetArrayLength() > 0)
                hasSlots = true;

            // 反查：哪些装备的哪些槽位接受本模板（含“分类放宽”的情况）
            var ancestors = new List<string>();
            string cur = e.Id;
            for (int i = 0; i < 10; i++)
            {
                string p;
                if (!parents.TryGetValue(cur, out p) || string.IsNullOrEmpty(p)) break;
                ancestors.Add(p);
                cur = p;
            }

            // 原版自带内衬：祖先链里含有 BuiltInInserts 分类
            if (!string.IsNullOrEmpty(builtInCategoryId) && ancestors.Contains(builtInCategoryId))
                e.BuiltIn = true;

            bool usedByPlateSlot = false;
            bool usedBySoftSlot = false;

            foreach (var sr in slots)
            {
                if (sr.FilterIds.Count == 0) continue;
                if (sr.OwnerId == e.Id) continue;

                bool matched = sr.FilterIds.Contains(e.Id);
                if (!matched)
                {
                    foreach (var a in ancestors)
                        if (sr.FilterIds.Contains(a)) { matched = true; break; }
                }
                if (!matched) continue;

                string sn = sr.SlotName.ToLowerInvariant();
                if (sn == "buildslot") continue;      // 藏身处“整理台”等容器槽，和装备无关

                if (sn.Contains("plate")) usedByPlateSlot = true;
                if (sn.Contains("soft") || sn.Contains("collar") || sn.Contains("shoulder") || sn.Contains("groin"))
                    usedBySoftSlot = true;

                if (e.Owners.Count < 3)
                    e.Owners.Add(sr.OwnerName + " · " + sr.SlotName);
            }

            if (hasSlots) e.ArmorRole = Fields.RoleCarrier;
            else if (usedByPlateSlot) e.ArmorRole = Fields.RolePlate;
            else if (usedBySoftSlot) e.ArmorRole = Fields.RoleLiner;
            else if (e.Zones.Count > 0)
            {
                // 只看头部区域的独立件按其它护甲处理
                e.ArmorRole = Fields.RoleMisc;
            }
            else e.ArmorRole = Fields.RoleMisc;
        }

        /// <summary>某个槽位允许安装的全部模板（含按分类展开）。</summary>
        public List<ItemEntry> CandidatesOf(SlotInfo slot)
        {
            var res = new List<ItemEntry>();
            if (slot == null || slot.Ids == null || slot.Ids.Count == 0) return res;

            foreach (var e in Items.Values)
                if (MatchesSlot(slot.Ids, e.Id)) res.Add(e);

            res.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCulture));
            return res;
        }

        private bool MatchesSlot(HashSet<string> ids, string itemId)
        {
            if (ids.Contains(itemId)) return true;

            // 官方物品：按祖先分类展开
            string cur = itemId;
            for (int i = 0; i < 10; i++)
            {
                string p;
                if (!Parents.TryGetValue(cur, out p) || string.IsNullOrEmpty(p)) break;
                if (ids.Contains(p)) return true;
                cur = p;
            }

            // mod 物品：沿克隆链展开（mod 的槽位过滤器可能给的是官方分类 id）
            ItemEntry e;
            if (Items.TryGetValue(itemId, out e) && e.IsModItem)
            {
                string c = e.CloneId;
                for (int i = 0; i < 8 && !string.IsNullOrEmpty(c); i++)
                {
                    if (ids.Contains(c)) return true;

                    string pc = c;
                    for (int j = 0; j < 10; j++)
                    {
                        string p;
                        if (!Parents.TryGetValue(pc, out p) || string.IsNullOrEmpty(p)) break;
                        if (ids.Contains(p)) return true;
                        pc = p;
                    }

                    ItemEntry ce;
                    if (!Items.TryGetValue(c, out ce)) break;
                    c = ce.IsModItem ? ce.CloneId : null;
                }
            }

            return false;
        }

        private static string GetString(JsonElement obj, string key)
        {
            JsonElement v;
            if (obj.TryGetProperty(key, out v) && v.ValueKind == JsonValueKind.String) return v.GetString();
            return null;
        }

        private static bool HasProp(JsonElement props, string key)
        {
            double dummy;
            return TryGetNumber(props, key, out dummy);
        }

        /// <summary>读取数值字段：兼容 JSON 数字与字符串两种写法（armorClass 等是 "3" 这种字符串）。</summary>
        private static bool TryGetNumber(JsonElement obj, string key, out double value)
        {
            value = 0;
            JsonElement v;
            if (!obj.TryGetProperty(key, out v)) return false;
            if (v.ValueKind == JsonValueKind.Number) { value = v.GetDouble(); return true; }
            if (v.ValueKind == JsonValueKind.String)
                return double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            return false;
        }

        /// <summary>支持嵌套路径，如 Cartridges[0]._max_count。</summary>
        private static bool TryGetNumberByPath(JsonElement root, string path, out double value)
        {
            value = 0;
            var el = root;

            foreach (var rawSeg in path.Split('.'))
            {
                string seg = rawSeg;
                int index = -1;

                int lb = seg.IndexOf('[');
                if (lb >= 0)
                {
                    int rb = seg.IndexOf(']', lb);
                    if (rb > lb) int.TryParse(seg.Substring(lb + 1, rb - lb - 1), out index);
                    seg = seg.Substring(0, lb);
                }

                JsonElement next;
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(seg, out next)) return false;
                el = next;

                if (index >= 0)
                {
                    if (el.ValueKind != JsonValueKind.Array || index >= el.GetArrayLength()) return false;
                    el = el[index];
                }
            }

            if (el.ValueKind == JsonValueKind.Number) { value = el.GetDouble(); return true; }
            if (el.ValueKind == JsonValueKind.String)
                return double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            return false;
        }

        private static string DetectFamily(JsonElement props, string id,
            Dictionary<string, string> parents, Dictionary<string, string> names)
        {
            if (HasProp(props, "PenetrationPower") && HasProp(props, "InitialSpeed")) return Fields.FamilyAmmo;
            if (HasProp(props, "bFirerate")) return Fields.FamilyWeapon;
            if (HasProp(props, "armorClass")) return Fields.FamilyArmor;

            string cur = id;
            for (int g = 0; g < 10; g++)
            {
                string p;
                if (!parents.TryGetValue(cur, out p) || string.IsNullOrEmpty(p)) break;
                string pn;
                if (names.TryGetValue(p, out pn) && !string.IsNullOrEmpty(pn))
                {
                    if (pn == "Mod") return Fields.FamilyMod;
                    if (pn == "Weapon") return Fields.FamilyWeapon;
                    if (pn == "Ammo") return Fields.FamilyAmmo;
                    if (pn == "Armor" || pn == "ArmorPlate" || pn == "BuiltInInserts" || pn == "ArmoredEquipment")
                        return Fields.FamilyArmor;
                    if (pn == "Meds" || pn == "MedKit" || pn == "Drugs" || pn == "Stimulator" || pn == "Medical")
                        return Fields.FamilyMedical;
                    if (pn == "Item") break;
                }
                cur = p;
            }

            if (HasProp(props, "Recoil") && HasProp(props, "Ergonomics")) return Fields.FamilyMod;

            if (props.TryGetProperty("Grids", out var grids) && grids.ValueKind == JsonValueKind.Array && grids.GetArrayLength() > 0)
                return Fields.FamilyContainer;

            return Fields.FamilyOther;
        }

        private static readonly Dictionary<string, string> StashFriendlyNames = new(StringComparer.Ordinal)
        {
            ["566abbc34bdc2d92178b4576"] = "主仓库 Lv.1（标准版 10×30）",
            ["5811ce572459770cba1a34ea"] = "主仓库 Lv.2（遗留版 10×40）",
            ["5811ce662459770f6f490f32"] = "主仓库 Lv.3（准备逃离版 10×50）",
            ["5811ce772459770e9e5f9532"] = "主仓库 Lv.4（黑边版 10×68）",
            ["6602bcf19cc643f44a04274b"] = "主仓库（未闻版 10×72）",
            ["6401c7b213d9b818bf0e7dd7"] = "藏身处武器架 Lv.1",
            ["64381b582bb1c5dedd0fc925"] = "藏身处武器架 Lv.2",
            ["64381b6e44b37a080d0245b9"] = "藏身处武器架 Lv.3",
            ["65e5957613227bb7690ce9f6"] = "藏身处装备架 Lv.1",
            ["65e597266017f07a3204b775"] = "藏身处装备架 Lv.2",
            ["65e5972a13227bb7690cea07"] = "藏身处装备架 Lv.3",
            ["63dbd45917fff4dee40fe16e"] = "藏身处荣誉墙 Lv.1",
            ["65424185a57eea37ed6562e9"] = "藏身处荣誉墙 Lv.2",
            ["6542435ea57eea37ed6562f0"] = "藏身处荣誉墙 Lv.3",
            ["66740c3739b9da6ce402ee65"] = "藏身处异教徒祭坛",
        };

        private static void FillContainerInfo(ItemEntry e, string id,
            Dictionary<string, string> parents, Dictionary<string, string> names)
        {
            if (StashFriendlyNames.TryGetValue(id, out string friendly))
                e.Name = friendly;

            string cur = id;
            for (int g = 0; g < 10; g++)
            {
                if (!parents.TryGetValue(cur, out string p) || string.IsNullOrEmpty(p)) break;
                if (names.TryGetValue(p, out string pn) && !string.IsNullOrEmpty(pn))
                {
                    if (pn == "Stash") { e.ContainerRole = Fields.ContainerStash; return; }
                    if (pn == "Backpack") { e.ContainerRole = Fields.ContainerBackpack; return; }
                    if (pn == "Vest") { e.ContainerRole = Fields.ContainerRig; return; }
                    if (pn == "MobContainer" || pn == "Pockets") { e.ContainerRole = Fields.ContainerSecurePocket; return; }
                    if (pn == "SimpleContainer" || pn == "LockableContainer" || pn == "Inventory")
                    { e.ContainerRole = Fields.ContainerCase; return; }
                }
                cur = p;
            }
            e.ContainerRole = Fields.ContainerOther;
        }

        private class LocaleEntry { public string Name; public string ShortName; }

        private static Dictionary<string, LocaleEntry> LoadLocale(string path)
        {
            // SPT 的 locale 是扁平键："<模板id> Name" / "<模板id> ShortName"
            var dict = new Dictionary<string, LocaleEntry>(StringComparer.Ordinal);
            var text = File.ReadAllText(path, Encoding.UTF8);
            using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            }))
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.String) continue;
                    string key = prop.Name;
                    string val = prop.Value.GetString();

                    if (key.EndsWith(" Name", StringComparison.Ordinal))
                    {
                        string id = key.Substring(0, key.Length - 5);
                        LocaleEntry e;
                        if (!dict.TryGetValue(id, out e)) { e = new LocaleEntry(); dict[id] = e; }
                        e.Name = val;
                    }
                    else if (key.EndsWith(" ShortName", StringComparison.Ordinal))
                    {
                        string id = key.Substring(0, key.Length - 10);
                        LocaleEntry e;
                        if (!dict.TryGetValue(id, out e)) { e = new LocaleEntry(); dict[id] = e; }
                        e.ShortName = val;
                    }
                }
            }
            return dict;
        }

        // ---------- 基线 ----------

        private void LoadBaseline()
        {
            Baseline.Clear();
            if (File.Exists(BaselinePath))
            {
                try
                {
                    var txt = File.ReadAllText(BaselinePath, Encoding.UTF8);
                    using (var doc = JsonDocument.Parse(txt))
                    {
                        foreach (var itemProp in doc.RootElement.EnumerateObject())
                        {
                            var d = new Dictionary<string, double>(StringComparer.Ordinal);
                            foreach (var f in itemProp.Value.EnumerateObject())
                                if (f.Value.ValueKind == JsonValueKind.Number) d[f.Name] = f.Value.GetDouble();
                            if (d.Count > 0) Baseline[itemProp.Name] = d;
                        }
                    }
                }
                catch (Exception ex) { throw new InvalidDataException("物品基线损坏，未覆盖原文件：" + BaselinePath, ex); }
            }

            bool changed = false;
            foreach (var e in Items.Values)
                changed |= Baseline.TryAdd(e.Id, new Dictionary<string, double>(e.Values));
            if (changed) SaveBaseline();
        }

        private void SaveBaseline() => FileCommit.Write(BaselinePath, JsonSerializer.Serialize(Baseline));

        public Dictionary<string, double> BaselineOf(string id)
        {
            Dictionary<string, double> d;
            return Baseline.TryGetValue(id, out d) ? d : null;
        }

        public bool IsModified(ItemEntry e)
        {
            var b = BaselineOf(e.Id);
            if (b == null) return false;
            foreach (var kv in e.Values)
            {
                if (e.InheritedFields.Contains(kv.Key)) continue;
                double orig;
                if (b.TryGetValue(kv.Key, out orig) && Math.Abs(orig - kv.Value) > 1e-9) return true;
            }
            return false;
        }

        public int ModifiedCount()
        {
            int n = 0;
            foreach (var e in Items.Values) if (e.Modified) n++;
            return n;
        }

        /// <summary>重新计算每个条目的“已修改”标记（列表颜色用）</summary>
        public void RefreshModifiedFlags()
        {
            foreach (var e in Items.Values) e.Modified = IsModified(e);
        }

        // ---------- 写回 ----------

        public bool ChecksumValid { get; private set; }

        /// <summary>已载入的 mod 自定义物品数量</summary>
        public int LoadedModItemCount;
        public List<string> ModLoadWarnings = new List<string>();

        private static string ReadLocaleName(JsonElement item, string lang)
        {
            JsonElement locales, langEl, nameEl;
            if (!item.TryGetProperty("locales", out locales) || locales.ValueKind != JsonValueKind.Object) return null;
            if (!locales.TryGetProperty(lang, out langEl) || langEl.ValueKind != JsonValueKind.Object) return null;
            if (langEl.TryGetProperty("name", out nameEl) && nameEl.ValueKind == JsonValueKind.String) return nameEl.GetString();
            return null;
        }

        private class ModItemDef
        {
            public string Id;
            public string CloneId;
            public string ParentId;           // 完整模板才有
            public string File;
            public string ModName;
            public string Name;
            public string Format = "spt";     // spt / mg / full
            public Dictionary<string, double> Overrides = new Dictionary<string, double>(StringComparer.Ordinal);
            public HashSet<string> NestedPresent = new HashSet<string>(StringComparer.Ordinal);
            public List<KeyValuePair<string, HashSet<string>>> Slots = new List<KeyValuePair<string, HashSet<string>>>();
            public List<string> Colliders = new List<string>();
        }

        /// <summary>按 mod 的收录统计（供 --audit 输出）</summary>
        public class ModAuditInfo
        {
            public string ModName;
            public int SptFiles;
            public int MgFiles;
            public int FullFiles;
            public int Defined;
            public int Loaded;
            public int Collisions;          // id 已由官方/其他 mod 提供，同 id 不重复收录
            public int CloneUnresolved;     // 克隆源缺失（真缺口）
            public int NoFields;            // 无可改数值字段 / 非物品（非缺口）
            public List<string> SkipReasons = new List<string>();
        }

        public Dictionary<string, ModAuditInfo> ModAudit = new Dictionary<string, ModAuditInfo>(StringComparer.Ordinal);
        public Dictionary<string, string> TemplateNames = new Dictionary<string, string>(StringComparer.Ordinal);

        private ModAuditInfo AuditOf(string modName)
        {
            ModAuditInfo a;
            if (!ModAudit.TryGetValue(modName, out a))
            {
                a = new ModAuditInfo { ModName = modName };
                ModAudit[modName] = a;
            }
            return a;
        }

        private void TryAddFullDef(List<ModItemDef> defs, JsonElement tpl, string fallbackId, string file, string modName)
        {
            string id = GetString(tpl, "_id");
            if (string.IsNullOrEmpty(id)) id = fallbackId;
            if (string.IsNullOrEmpty(id)) return;

            string type = GetString(tpl, "_type");
            if (!string.IsNullOrEmpty(type) && type != "Item") return;

            JsonElement pp;
            if (!tpl.TryGetProperty("_props", out pp) || pp.ValueKind != JsonValueKind.Object) return;

            var def = new ModItemDef
            {
                Id = id,
                ParentId = GetString(tpl, "_parent") ?? "",
                File = file,
                ModName = modName,
                Format = "full"
            };

            string nm = GetString(pp, "Name");
            if (string.IsNullOrEmpty(nm)) nm = GetString(tpl, "_name");
            def.Name = nm;

            foreach (var f in pp.EnumerateObject())
            {
                double v;
                if (TryGetNumber(pp, f.Name, out v)) def.Overrides[f.Name] = v;
            }
            double cap;
            if (TryGetNumberByPath(pp, "Cartridges[0]._max_count", out cap))
            {
                def.Overrides["Cartridges[0]._max_count"] = cap;
                def.NestedPresent.Add("Cartridges[0]._max_count");
            }
            foreach (var nk in Fields.NestedKeys())
            {
                double nv;
                if (TryGetNumberByPath(pp, nk, out nv))
                {
                    def.Overrides[nk] = nv;
                    def.NestedPresent.Add(nk);
                }
            }

            JsonElement collEl;
            if (pp.TryGetProperty("armorColliders", out collEl) && collEl.ValueKind == JsonValueKind.Array)
                foreach (var c in collEl.EnumerateArray())
                    if (c.ValueKind == JsonValueKind.String) def.Colliders.Add(c.GetString());

            JsonElement slotsEl;
            if (pp.TryGetProperty("Slots", out slotsEl) && slotsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var sl in slotsEl.EnumerateArray())
                {
                    if (sl.ValueKind != JsonValueKind.Object) continue;
                    string sname = GetString(sl, "_name");
                    if (string.IsNullOrEmpty(sname)) continue;

                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    JsonElement sp, filters;
                    if (sl.TryGetProperty("_props", out sp) && sp.ValueKind == JsonValueKind.Object &&
                        sp.TryGetProperty("filters", out filters) && filters.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var f in filters.EnumerateArray())
                        {
                            JsonElement fl;
                            if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("Filter", out fl) && fl.ValueKind == JsonValueKind.Array)
                                foreach (var x in fl.EnumerateArray())
                                    if (x.ValueKind == JsonValueKind.String) ids.Add(x.GetString());
                        }
                    }
                    def.Slots.Add(new KeyValuePair<string, HashSet<string>>(sname, ids));
                }
            }

            defs.Add(def);
        }

        private bool AncestorNamesContain(string cur, string target)
        {
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(cur); i++)
            {
                string nm;
                if (TemplateNames.TryGetValue(cur, out nm) && nm == target) return true;
                string p;
                if (!Parents.TryGetValue(cur, out p)) break;
                cur = p;
            }
            return false;
        }

        private string DetectFamilyFromFull(ModItemDef def)
        {
            var v = def.Overrides;
            if (v.ContainsKey("PenetrationPower") && v.ContainsKey("InitialSpeed")) return Fields.FamilyAmmo;
            if (v.ContainsKey("bFirerate")) return Fields.FamilyWeapon;
            if (v.ContainsKey("armorClass")) return Fields.FamilyArmor;

            string cur = def.ParentId;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(cur); i++)
            {
                string nm;
                if (TemplateNames.TryGetValue(cur, out nm) && !string.IsNullOrEmpty(nm))
                {
                    if (nm == "Mod") return Fields.FamilyMod;
                    if (nm == "Weapon") return Fields.FamilyWeapon;
                    if (nm == "Ammo") return Fields.FamilyAmmo;
                    if (nm == "Armor" || nm == "ArmorPlate" || nm == "BuiltInInserts" || nm == "ArmoredEquipment") return Fields.FamilyArmor;
                    if (nm == "Item") break;
                }
                string p;
                if (!Parents.TryGetValue(cur, out p)) break;
                cur = p;
            }

            if (v.ContainsKey("Recoil") && v.ContainsKey("Ergonomics")) return Fields.FamilyMod;
            return Fields.FamilyOther;
        }

        /// <summary>载入 mod 的“自定义物品”（克隆官方模板 + overrideProperties 覆盖）。支持 mod 之间互相克隆。</summary>
        private void LoadModItems()
        {
            LoadedModItemCount = 0;
            ModLoadWarnings.Clear();

            var modsDir = Path.Combine(Runtime, "user", "mods");
            if (!Directory.Exists(modsDir)) return;

            // 第一遍：把所有自定义物品定义解析到内存（每文件只读一次）
            var defs = new List<ModItemDef>();
            foreach (var modDir in Directory.GetDirectories(modsDir))
            {
                string modName = Path.GetFileName(modDir);
                string[] found;
                try { found = Directory.GetFiles(modDir, "*.json", SearchOption.AllDirectories); }
                catch { continue; }

                foreach (var file in found)
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.Length > 16 * 1024 * 1024) continue;

                        string text = File.ReadAllText(file, Encoding.UTF8);
                        bool isSpt = text.IndexOf("itemTplToClone", StringComparison.Ordinal) >= 0;
                        bool isMg = !isSpt
                                    && text.IndexOf("\"items\"", StringComparison.Ordinal) >= 0
                                    && text.IndexOf("\"cloneId\"", StringComparison.Ordinal) >= 0
                                    && text.IndexOf("\"newId\"", StringComparison.Ordinal) >= 0;
                        bool isFull = !isSpt && !isMg
                                    && text.IndexOf("\"_props\"", StringComparison.Ordinal) >= 0
                                    && text.IndexOf("\"_id\"", StringComparison.Ordinal) >= 0
                                    && text.IndexOf("\"_parent\"", StringComparison.Ordinal) >= 0;
                        if (!isSpt && !isMg && !isFull) continue;

                        modVersions[file] = XxHash3.Hash(Encoding.UTF8.GetBytes(text));
                        var audit = AuditOf(modName);
                        if (isSpt) audit.SptFiles++;
                        else if (isMg) audit.MgFiles++;
                        else audit.FullFiles++;

                        using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions
                        {
                            AllowTrailingCommas = true,
                            CommentHandling = JsonCommentHandling.Skip
                        }))
                        {
                            if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;

                            if (isFull)
                            {
                                // 形态 A：{ "item": { "_id": ..., "_props": ... } }
                                JsonElement single;
                                if (doc.RootElement.TryGetProperty("item", out single) && single.ValueKind == JsonValueKind.Object)
                                {
                                    TryAddFullDef(defs, single, null, file, modName);
                                }
                                else
                                {
                                    // 形态 B：根对象自身就是模板
                                    JsonElement propsProbe;
                                    if (doc.RootElement.TryGetProperty("_props", out propsProbe) && propsProbe.ValueKind == JsonValueKind.Object)
                                    {
                                        TryAddFullDef(defs, doc.RootElement, null, file, modName);
                                    }
                                    else
                                    {
                                        // 形态 C：{ "<id>": { "_id":..., "_props":... } }
                                        foreach (var p in doc.RootElement.EnumerateObject())
                                        {
                                            if (p.Value.ValueKind != JsonValueKind.Object) continue;
                                            JsonElement pp;
                                            if (!p.Value.TryGetProperty("_props", out pp) || pp.ValueKind != JsonValueKind.Object) continue;
                                            TryAddFullDef(defs, p.Value, p.Name, file, modName);
                                        }
                                    }
                                }
                                continue;
                            }

                            if (isMg)
                            {
                                JsonElement itemsEl;
                                if (doc.RootElement.TryGetProperty("items", out itemsEl) && itemsEl.ValueKind == JsonValueKind.Object)
                                {
                                    string newId = GetString(itemsEl, "newId");
                                    string cloneId = GetString(itemsEl, "cloneId");
                                    if (!string.IsNullOrEmpty(newId) && !string.IsNullOrEmpty(cloneId))
                                    {
                                        var mgDef = new ModItemDef
                                        {
                                            Id = newId,
                                            CloneId = cloneId,
                                            File = file,
                                            ModName = modName,
                                            Format = "mg"
                                        };

                                        JsonElement desc;
                                        if (doc.RootElement.TryGetProperty("description", out desc) && desc.ValueKind == JsonValueKind.Object)
                                            mgDef.Name = GetString(desc, "name");

                                        JsonElement pp;
                                        if (itemsEl.TryGetProperty("_props", out pp) && pp.ValueKind == JsonValueKind.Object)
                                        {
                                            foreach (var f in pp.EnumerateObject())
                                            {
                                                double v;
                                                if (TryGetNumber(pp, f.Name, out v)) mgDef.Overrides[f.Name] = v;
                                            }
                                            double cap;
                                            if (TryGetNumberByPath(pp, "Cartridges[0]._max_count", out cap))
                                            {
                                                mgDef.Overrides["Cartridges[0]._max_count"] = cap;
                                                mgDef.NestedPresent.Add("Cartridges[0]._max_count");
                                            }
                                            foreach (var nk in Fields.NestedKeys())
                                            {
                                                double nv;
                                                if (TryGetNumberByPath(pp, nk, out nv))
                                                {
                                                    mgDef.Overrides[nk] = nv;
                                                    mgDef.NestedPresent.Add(nk);
                                                }
                                            }
                                        }

                                        defs.Add(mgDef);
                                    }
                                }
                                continue;
                            }

                            foreach (var p in doc.RootElement.EnumerateObject())
                            {
                                if (p.Value.ValueKind != JsonValueKind.Object) continue;

                                JsonElement cloneEl;
                                if (!p.Value.TryGetProperty("itemTplToClone", out cloneEl) || cloneEl.ValueKind != JsonValueKind.String) continue;
                                string cloneId = cloneEl.GetString();
                                if (string.IsNullOrWhiteSpace(cloneId)) continue;

                                var def = new ModItemDef
                                {
                                    Id = p.Name,
                                    CloneId = cloneId,
                                    File = file,
                                    ModName = modName,
                                    Name = ReadLocaleName(p.Value, "zh") ?? ReadLocaleName(p.Value, "en")
                                };

                                JsonElement op;
                                if (p.Value.TryGetProperty("overrideProperties", out op) && op.ValueKind == JsonValueKind.Object)
                                {
                                    foreach (var f in op.EnumerateObject())
                                    {
                                        double v;
                                        if (TryGetNumber(op, f.Name, out v)) def.Overrides[f.Name] = v;
                                    }

                                    // 嵌套字段（如 Cartridges[0]._max_count）：mod 若覆盖了就必须以 mod 为准
                                    foreach (var nk in Fields.NestedKeys())
                                    {
                                        double nv;
                                        if (TryGetNumberByPath(op, nk, out nv))
                                        {
                                            def.Overrides[nk] = nv;
                                            def.NestedPresent.Add(nk);
                                        }
                                    }

                                    // mod 自带的槽位定义（防弹衣/头盔的插板槽等）
                                    JsonElement slotsEl;
                                    if (op.TryGetProperty("Slots", out slotsEl) && slotsEl.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var sl in slotsEl.EnumerateArray())
                                        {
                                            if (sl.ValueKind != JsonValueKind.Object) continue;
                                            string sname = GetString(sl, "_name");
                                            if (string.IsNullOrEmpty(sname)) continue;

                                            var ids = new HashSet<string>(StringComparer.Ordinal);
                                            JsonElement sp, filters;
                                            if (sl.TryGetProperty("_props", out sp) && sp.ValueKind == JsonValueKind.Object &&
                                                sp.TryGetProperty("filters", out filters) && filters.ValueKind == JsonValueKind.Array)
                                            {
                                                foreach (var f in filters.EnumerateArray())
                                                {
                                                    JsonElement fl;
                                                    if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("Filter", out fl) &&
                                                        fl.ValueKind == JsonValueKind.Array)
                                                    {
                                                        foreach (var id in fl.EnumerateArray())
                                                            if (id.ValueKind == JsonValueKind.String) ids.Add(id.GetString());
                                                    }
                                                }
                                            }
                                            def.Slots.Add(new KeyValuePair<string, HashSet<string>>(sname, ids));
                                        }
                                    }

                                    JsonElement collEl;
                                    if (op.TryGetProperty("armorColliders", out collEl) && collEl.ValueKind == JsonValueKind.Array)
                                        foreach (var c in collEl.EnumerateArray())
                                            if (c.ValueKind == JsonValueKind.String) def.Colliders.Add(c.GetString());
                                }

                                defs.Add(def);
                            }
                        }
                    }
                    catch { ModLoadWarnings.Add(Path.GetFileName(file)); }
                }
            }

            // 第二遍：多轮解析（先官方克隆，再逐轮解析克隆自 mod 物品的）
            // 统计口径：同一 mod 下同一个 id 只算一次（有些 mod 会在多个文件里重复声明）
            var seenDefIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in defs)
                if (seenDefIds.Add(d.ModName + "|" + d.Id)) AuditOf(d.ModName).Defined++;
            bool baselineChanged = false;

            for (int pass = 0; pass < 8; pass++)
            {
                int n = 0;
                foreach (var def in defs)
                {
                    if (Items.ContainsKey(def.Id)) continue;

                    // ---- 完整模板（MGMod traders/items 等）----
                    if (def.Format == "full")
                    {
                        string ffam = DetectFamilyFromFull(def);
                        var fspecs = Fields.For(ffam);
                        var fvals = new Dictionary<string, double>(StringComparer.Ordinal);
                        foreach (var spec in fspecs)
                        {
                            double v;
                            if (def.Overrides.TryGetValue(spec.Key, out v)) fvals[spec.Key] = spec.Integer ? Math.Round(v) : v;
                        }
                        if (fvals.Count == 0) continue;

                        var fe = new ItemEntry
                        {
                            Id = def.Id,
                            TemplateName = def.Name,
                            Family = ffam,
                            Values = fvals,
                            IsModItem = true,
                            ModName = def.ModName,
                            ModFilePath = def.File,
                            ModFormat = "full",
                            Name = string.IsNullOrEmpty(def.Name) ? def.Id : def.Name
                        };
                        foreach (var c in def.Colliders) fe.Zones.Add(Fields.ZoneName(c));

                        if (ffam == Fields.FamilyArmor)
                        {
                            if (def.Slots.Count > 0) fe.ArmorRole = Fields.RoleCarrier;
                            else if (AncestorNamesContain(def.ParentId, "BuiltInInserts")) fe.ArmorRole = Fields.RoleLiner;
                            else fe.ArmorRole = Fields.RoleMisc;
                        }

                        if (def.Slots.Count > 0)
                        {
                            var flist = new List<SlotInfo>();
                            foreach (var kv in def.Slots) flist.Add(new SlotInfo { Name = kv.Key, Ids = kv.Value });
                            SlotsByOwner[fe.Id] = flist;
                        }

                        foreach (var spec in fspecs)
                            if (fvals.ContainsKey(spec.Key)) fe.FieldAsString[spec.Key] = (spec.Key == "armorClass");

                        foreach (var spec in fspecs)
                            if (spec.Key.IndexOf('[') >= 0 && fvals.ContainsKey(spec.Key) && !def.NestedPresent.Contains(spec.Key))
                                fe.ReadOnlyFields.Add(spec.Key);

                        Items[fe.Id] = fe;
                        AuditOf(def.ModName).Loaded++;
                        n++;
                        LoadedModItemCount++;

                        if (!Baseline.ContainsKey(fe.Id))
                        {
                            Baseline[fe.Id] = new Dictionary<string, double>(fe.Values);
                            baselineChanged = true;
                        }
                        continue;
                    }

                    ItemEntry baseEntry;
                    if (!Items.TryGetValue(def.CloneId, out baseEntry)) continue;

                    var specs = Fields.For(baseEntry.Family);
                    var vals = new Dictionary<string, double>(baseEntry.Values, StringComparer.Ordinal);
                    foreach (var spec in specs)
                    {
                        double v;
                        if (def.Overrides.TryGetValue(spec.Key, out v)) vals[spec.Key] = spec.Integer ? Math.Round(v) : v;
                    }
                    if (vals.Count == 0) continue;

                    var e = new ItemEntry
                    {
                        Id = def.Id,
                        TemplateName = baseEntry.TemplateName,
                        Family = baseEntry.Family,
                        Values = vals,
                        IsModItem = true,
                        ModName = def.ModName,
                        ModFilePath = def.File,
                        ModFormat = def.Format,
                        CloneId = def.CloneId,
                        ArmorRole = baseEntry.ArmorRole,
                        Material = baseEntry.Material,
                        Name = string.IsNullOrEmpty(def.Name)
                            ? ((baseEntry.Name ?? baseEntry.TemplateName) + " [mod]")
                            : def.Name
                    };
                    e.Zones.AddRange(baseEntry.Zones);
                    e.InheritedFields.UnionWith(vals.Keys.Where(key => !def.Overrides.ContainsKey(key)));

                    // mod 自带 armorColliders 优先
                    if (def.Colliders.Count > 0)
                    {
                        e.Zones.Clear();
                        foreach (var c in def.Colliders) e.Zones.Add(Fields.ZoneName(c));
                    }

                    // 槽位：优先用 mod 自己定义的，其次继承克隆源的槽位
                    if (def.Slots.Count > 0)
                    {
                        var list = new List<SlotInfo>();
                        foreach (var kv in def.Slots)
                            list.Add(new SlotInfo { Name = kv.Key, Ids = kv.Value });
                        SlotsByOwner[e.Id] = list;
                        if (e.Family == Fields.FamilyArmor) e.ArmorRole = Fields.RoleCarrier;
                    }
                    else
                    {
                        List<SlotInfo> inherited;
                        if (SlotsByOwner.TryGetValue(baseEntry.Id, out inherited) && inherited.Count > 0)
                            SlotsByOwner[e.Id] = inherited;
                    }

                    foreach (var spec in specs)
                        if (vals.ContainsKey(spec.Key))
                            e.FieldAsString[spec.Key] = (spec.Key == "armorClass");

                    foreach (var spec in specs)
                        if (spec.Key.IndexOf('[') >= 0 && vals.ContainsKey(spec.Key) && !def.NestedPresent.Contains(spec.Key))
                            e.ReadOnlyFields.Add(spec.Key);

                    Items[e.Id] = e;
                    AuditOf(def.ModName).Loaded++;
                    n++;
                    LoadedModItemCount++;

                    if (!Baseline.ContainsKey(e.Id))
                    {
                        Baseline[e.Id] = new Dictionary<string, double>(e.Values);
                        baselineChanged = true;
                    }
                }

                if (n == 0) break;
            }

            // 未收录条目原因（供 --audit）
            var seenSkip = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in defs)
            {
                if (Items.ContainsKey(d.Id))
                {
                    ItemEntry existing;
                    Items.TryGetValue(d.Id, out existing);
                    bool ours = existing != null && existing.IsModItem && existing.ModName == d.ModName;

                    if (ours) continue;   // 本 mod 已成功收录

                    // id 已由官方/其他 mod 提供：不算缺失
                    if (seenSkip.Add(d.ModName + "|" + d.Id))
                        AuditOf(d.ModName).Collisions++;
                    continue;
                }
                if (!seenSkip.Add(d.ModName + "|" + d.Id)) continue;

                var a = AuditOf(d.ModName);
                if (a.SkipReasons.Count >= 15) continue;

                string reason;
                if (d.Format != "full" && !string.IsNullOrEmpty(d.CloneId) && !Items.ContainsKey(d.CloneId))
                {
                    reason = "克隆源未收录(" + d.CloneId + ")";
                    a.CloneUnresolved++;
                }
                else if (d.Format == "full" && string.IsNullOrEmpty(d.ParentId))
                {
                    reason = "非物品/无 parent";
                    a.NoFields++;
                }
                else if (d.Format != "full")
                {
                    ItemEntry be;
                    reason = (Items.TryGetValue(d.CloneId ?? "", out be) && be.Family == Fields.FamilyOther)
                        ? "该物品没有任何可改数值字段"
                        : "无可改数值字段";
                    a.NoFields++;
                }
                else
                {
                    reason = "无可改数值字段（装饰/狗牌/标记类）";
                    a.NoFields++;
                }

                a.SkipReasons.Add(d.Id + "：" + reason);
            }

            if (baselineChanged) SaveBaseline();
        }

        /// <summary>修改 mod 自定义物品：写进它自己的 db json 的 overrideProperties（自动备份）。</summary>
        public void ApplyModItem(string itemId, IDictionary<string, double> edits, out string error)
        {
            error = null;
            try
            {
                ItemEntry e;
                if (!Items.TryGetValue(itemId, out e) || !e.IsModItem || string.IsNullOrEmpty(e.ModFilePath))
                    throw new InvalidOperationException("不是 mod 自定义物品：" + itemId);
                if (edits.Count == 0) return;

                ServerInstallation.EnsureStopped(Runtime);
                ValidateEdits(e, edits);
                string text = File.ReadAllText(e.ModFilePath, Encoding.UTF8);
                if (!modVersions[e.ModFilePath].SequenceEqual(XxHash3.Hash(Encoding.UTF8.GetBytes(text))))
                    throw new IOException("模组文件已被其他程序修改，请重新载入。");
                bool isMg = e.ModFormat == "mg";
                bool isFull = e.ModFormat == "full";

                foreach (var kv in edits)
                {
                    bool asString = e.FieldAsString.ContainsKey(kv.Key) && e.FieldAsString[kv.Key];

                    if (isFull)
                    {
                        text = JsonPatcher.SetFullTemplateField(text, e.Id, kv.Key, kv.Value, asString);
                    }
                    else if (isMg)
                    {
                        text = JsonPatcher.SetMgItemField(text, kv.Key, kv.Value, asString);
                    }
                    else
                    {
                        text = JsonPatcher.SetOverrideField(text, e.Id, kv.Key, kv.Value, asString);
                    }
                }

                using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                }))
                {
                    if (isFull)
                    {
                        JsonElement tpl = doc.RootElement;
                        if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        {
                            JsonElement inner;
                            if (doc.RootElement.TryGetProperty("item", out inner) && inner.ValueKind == JsonValueKind.Object)
                                tpl = inner;
                            else
                            {
                                JsonElement byId;
                                if (doc.RootElement.TryGetProperty(e.Id, out byId) && byId.ValueKind == JsonValueKind.Object)
                                    tpl = byId;
                            }
                        }

                        JsonElement pp;
                        if (!tpl.TryGetProperty("_props", out pp)) throw new InvalidOperationException("校验失败：缺 _props");

                        foreach (var kv in edits)
                        {
                            double got;
                            bool ok = kv.Key.IndexOf('[') >= 0
                                ? TryGetNumberByPath(pp, kv.Key, out got)
                                : TryGetNumber(pp, kv.Key, out got);
                            if (!ok || Math.Abs(got - kv.Value) > 1e-9)
                                throw new InvalidOperationException(string.Format("校验失败：{0} 期望 {1} 实际 {2}", kv.Key, kv.Value, got));
                        }
                    }
                    else if (isMg)
                    {
                        JsonElement itemsEl, pp;
                        if (!doc.RootElement.TryGetProperty("items", out itemsEl)) throw new InvalidOperationException("校验失败：找不到 items");
                        if (!itemsEl.TryGetProperty("_props", out pp)) throw new InvalidOperationException("校验失败：缺 items._props");

                        foreach (var kv in edits)
                        {
                            double got;
                            bool ok = kv.Key.IndexOf('[') >= 0
                                ? TryGetNumberByPath(pp, kv.Key, out got)
                                : TryGetNumber(pp, kv.Key, out got);
                            if (!ok || Math.Abs(got - kv.Value) > 1e-9)
                                throw new InvalidOperationException(string.Format("校验失败：{0} 期望 {1} 实际 {2}", kv.Key, kv.Value, got));
                        }
                    }
                    else
                    {
                        JsonElement item, op;
                        if (!doc.RootElement.TryGetProperty(e.Id, out item)) throw new InvalidOperationException("校验失败：找不到物品");
                        if (!item.TryGetProperty("overrideProperties", out op)) throw new InvalidOperationException("校验失败：缺 overrideProperties");

                        foreach (var kv in edits)
                        {
                            double got;
                            bool ok = kv.Key.IndexOf('[') >= 0
                                ? TryGetNumberByPath(op, kv.Key, out got)
                                : TryGetNumber(op, kv.Key, out got);
                            if (!ok || Math.Abs(got - kv.Value) > 1e-9)
                                throw new InvalidOperationException(string.Format("校验失败：{0} 期望 {1} 实际 {2}", kv.Key, kv.Value, got));
                        }
                    }
                }

                var modBak = Path.Combine(BackupDir, "mods");
                Directory.CreateDirectory(modBak);
                var dst = Path.Combine(modBak,
                    Path.GetFileNameWithoutExtension(e.ModFilePath) + "-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture) + ".json");
                File.Copy(e.ModFilePath, dst);

                FileCommit.Write(e.ModFilePath, text);
                modVersions[e.ModFilePath] = XxHash3.Hash(Encoding.UTF8.GetBytes(text));
                AppendChangeLog(e.Id, edits);

                e.InheritedFields.ExceptWith(edits.Keys);
                UpdateValues(e, edits);
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private const string ItemsChecksumKey = "database/templates/items.json";

        /// <summary>SPT 5.0.0 的 checks.dat 每项是 XxHash3(64) 的大写十六进制。</summary>
        public static string XxHash3Hex(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                var h = new XxHash3();
                h.Append(fs);
                return Convert.ToHexString(h.GetCurrentHash());
            }
        }

        private List<KeyValuePair<string, string>> ReadChecksEntries()
        {
            var list = new List<KeyValuePair<string, string>>();
            string b64 = File.ReadAllText(ChecksPath, Encoding.UTF8).Trim();
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            using (var doc = JsonDocument.Parse(json))
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    string p = el.TryGetProperty("Path", out var pe) ? pe.GetString() : null;
                    string h = el.TryGetProperty("Hash", out var he) ? he.GetString() : null;
                    if (p != null) list.Add(new KeyValuePair<string, string>(p, h));
                }
            }
            return list;
        }

        /// <summary>校验当前 items.json 与 checks.dat 记录是否一致。</summary>
        public bool CheckChecksum(out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(ChecksPath)) { error = "找不到 checks.dat"; return false; }
                string recorded = null;
                foreach (var kv in ReadChecksEntries())
                    if (kv.Key == ItemsChecksumKey) { recorded = kv.Value; break; }
                if (recorded == null) { error = "checks.dat 中没有 items.json 条目"; return false; }

                string actual = XxHash3Hex(ItemsPath);
                if (string.Equals(recorded, actual, StringComparison.OrdinalIgnoreCase)) return true;
                error = "checks.dat 记录 " + recorded + "，当前 items.json 实际 " + actual;
                return false;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        private static void ValidateEdits(ItemEntry entry, IDictionary<string, double> edits)
        {
            foreach (var (key, value) in edits)
            {
                var spec = Fields.For(entry.Family).FirstOrDefault(f => f.Key == key);
                if (spec == null || !entry.Values.ContainsKey(key) || entry.ReadOnlyFields.Contains(key))
                    throw new InvalidOperationException("该字段不可修改：" + key);
                if (!double.IsFinite(value) || Math.Abs(value) > int.MaxValue ||
                    (spec.Integer && value != Math.Truncate(value)))
                    throw new ArgumentException("数值超出范围或整数格式错误：" + spec.Display);
                if ((key is "Width" or "Height" or "StackMaxSize" or "Cartridges[0]._max_count"
                    || key.EndsWith("._props.cellsH", StringComparison.Ordinal)
                    || key.EndsWith("._props.cellsV", StringComparison.Ordinal)) && value < 1)
                    throw new ArgumentException("容量或尺寸必须大于零：" + spec.Display);
            }
        }

        private void UpdateValues(ItemEntry entry, IDictionary<string, double> edits)
        {
            foreach (var (key, value) in edits) entry.Values[key] = value;
            entry.Modified = IsModified(entry);
            if (LoadedModItemCount == 0) return;
            foreach (var clone in Items.Values.Where(x => x.CloneId == entry.Id))
            {
                var inherited = edits.Where(x => clone.InheritedFields.Contains(x.Key))
                                     .ToDictionary(x => x.Key, x => x.Value);
                if (inherited.Count > 0) UpdateValues(clone, inherited);
            }
        }

        private void CommitItems(string newText)
        {
            ServerInstallation.EnsureStopped(Runtime);
            if (File.ReadAllText(ItemsPath, Encoding.UTF8) != Text)
                throw new IOException("物品库已被其他程序修改。请重新载入后再编辑。");
            if (!CheckChecksum(out var reason))
                throw new IOException("数据库与校验记录不匹配，未写入。请检查游戏文件。\n" + reason);

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            string itemsBackup = Path.Combine(BackupDir, "items-" + stamp + ".json");
            string checksBackup = Path.Combine(BackupDir, "checks-" + stamp + ".dat");
            File.Copy(ItemsPath, itemsBackup);
            File.Copy(ChecksPath, checksBackup);
            var records = System.Text.Json.Nodes.JsonNode.Parse(
                Convert.FromBase64String(File.ReadAllText(checksBackup)))!.AsArray();
            var record = records.Single(x => (string)x["Path"] == ItemsChecksumKey);
            byte[] bytes = Encoding.UTF8.GetBytes(newText);
            record["Hash"] = Convert.ToHexString(XxHash3.Hash(bytes));
            var checks = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(records));

            FileCommit.Write(ItemsPath, bytes);
            bool wroteChecks = false;
            try
            {
                FileCommit.Write(ChecksPath, checks);
                wroteChecks = true;
                if (!CheckChecksum(out reason)) throw new IOException(reason);
            }
            catch (Exception failure)
            {
                try
                {
                    FileCommit.Write(ItemsPath, File.ReadAllBytes(itemsBackup));
                    if (wroteChecks) FileCommit.Write(ChecksPath, File.ReadAllBytes(checksBackup));
                }
                catch (Exception rollback)
                {
                    throw new IOException($"回滚失败，请从 {BackupDir} 恢复同一时间的两个文件。{rollback.Message}", failure);
                }
                throw new IOException("校验同步失败，已回滚。" + failure.Message, failure);
            }
            ChecksumValid = true;
            // Only remove older pairs once both new files have been verified.
            try
            {
                foreach (var path in Directory.GetFiles(BackupDir, "items-*.json").OrderByDescending(x => x).Skip(5))
                {
                    string suffix = Path.GetFileNameWithoutExtension(path).Substring("items-".Length);
                    File.Delete(path);
                    File.Delete(Path.Combine(BackupDir, "checks-" + suffix + ".dat"));
                }
            }
            catch (Exception ex) { Logger.Log("清理旧备份失败 " + ex.Message); }
        }

        public void ApplyToFile(string itemId, IDictionary<string, double> edits, out string error)
        {
            error = null;
            try
            {
                if (edits.Count == 0) return;

                ValidateEdits(Items[itemId], edits);
                string newText = JsonPatcher.ApplyFields(Text, itemId, edits);
                JsonPatcher.Validate(newText, itemId, edits);
                CommitItems(newText);

                Text = newText;
                AppendChangeLog(itemId, edits);

                UpdateValues(Items[itemId], edits);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        private Dictionary<string, double> RestoreEdits(ItemEntry entry)
        {
            var baseline = BaselineOf(entry.Id) ?? throw new InvalidOperationException("没有该物品的原始值记录。");
            return baseline.Where(x => !entry.InheritedFields.Contains(x.Key) &&
                                  entry.Values.TryGetValue(x.Key, out double current) && Math.Abs(current - x.Value) > 1e-9)
                           .ToDictionary(x => x.Key, x => x.Value);
        }

        public void RestoreItem(string itemId, out string error)
        {
            error = null;
            try
            {
                var cur = Items[itemId];
                var edits = RestoreEdits(cur);
                if (edits.Count == 0) return;
                if (cur.IsModItem) ApplyModItem(itemId, edits, out error);
                else ApplyToFile(itemId, edits, out error);
            }
            catch (Exception ex) { error = ex.Message; }
        }

        public int RestoreAll(out string error)
        {
            error = null;
            int changed = 0;
            try
            {
                var batch = Items.Values.Where(x => !x.IsModItem && IsModified(x))
                    .ToDictionary(x => x.Id, RestoreEdits, StringComparer.Ordinal);
                if (batch.Count > 0)
                {
                    foreach (var (id, edits) in batch) ValidateEdits(Items[id], edits);
                    var newText = JsonPatcher.ApplyBatch(Text, batch);
                    CommitItems(newText);
                    Text = newText;
                    foreach (var (id, edits) in batch)
                    {
                        UpdateValues(Items[id], edits);
                        AppendChangeLog(id, edits);
                    }
                    changed = batch.Count;
                }
                foreach (var e in Items.Values.Where(x => x.IsModItem && IsModified(x)))
                {
                    RestoreItem(e.Id, out error);
                    if (error != null) break;
                    changed++;
                }
            }
            catch (Exception ex) { error = ex.Message; }
            return changed;
        }

        private void AppendChangeLog(string itemId, IDictionary<string, double> edits)
        {
            try
            {
                var sb = new StringBuilder();
                string name = Items.ContainsKey(itemId) ? Items[itemId].DisplayName : itemId;
                foreach (var kv in edits)
                    sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                      .Append('\t').Append(itemId).Append('\t').Append(name)
                      .Append('\t').Append(kv.Key).Append('=').Append(JsonPatcher.Format(kv.Value))
                      .AppendLine();
                File.AppendAllText(Path.Combine(DataDir, "changes.log"), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
