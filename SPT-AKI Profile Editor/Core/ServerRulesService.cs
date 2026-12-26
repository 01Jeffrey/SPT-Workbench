using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Text;

namespace SPT_AKI_Profile_Editor.Core
{
    public sealed class ServerRulesService
    {
        public static readonly (string Key, string Name)[] KnownMaps =
        [
            ("bigmap", "海关 (Customs)"),
            ("factory4_day", "工厂-白昼 (Factory Day)"),
            ("factory4_night", "工厂-夜晚 (Factory Night)"),
            ("woods", "森林 (Woods)"),
            ("shoreline", "海岸线 (Shoreline)"),
            ("interchange", "立交桥 (Interchange)"),
            ("rezervbase", "储备站 (Reserve)"),
            ("lighthouse", "灯塔 (Lighthouse)"),
            ("tarkovstreets", "塔科夫街区 (Streets)"),
            ("laboratory", "实验室 (Labs)"),
            ("sandbox", "中心区 (Ground Zero)"),
            ("sandbox_high", "中心区-高阶 (GZ High)"),
            ("labyrinth", "迷宫 (Labyrinth)"),
            ("terminal", "终点站 (Terminal)"),
            ("icebreaker", "破冰船 (Icebreaker)")
        ];

        public string Runtime { get; private set; }
        public string DataDir { get; private set; }
        public string BaselineDir { get; private set; }
        public string BackupDir { get; private set; }
        public bool HasBaseline => !string.IsNullOrEmpty(BaselineDir) && Directory.Exists(BaselineDir)
            && Directory.GetFiles(BaselineDir, "*", SearchOption.AllDirectories).Length > 0;

        private string DataPath(string rel) => Path.Combine(Runtime, "SPT_Data", rel.Replace('/', Path.DirectorySeparatorChar));

        private void InitRuntime(string runtime)
        {
            Runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtime));
            string scope = Convert.ToHexString(XxHash3.Hash(Encoding.UTF8.GetBytes(Runtime.ToUpperInvariant())));
            DataDir = Path.Combine(AppContext.BaseDirectory, ".workbench-rules", scope);
            BaselineDir = Path.Combine(DataDir, "baseline");
            BackupDir = Path.Combine(DataDir, "backup");
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(BackupDir);
        }

        private JObject ReadJson(string rel)
        {
            string path = DataPath(rel);
            return File.Exists(path) ? JObject.Parse(File.ReadAllText(path, Encoding.UTF8)) : null;
        }

        public ServerRulesSnapshot Load(string runtime)
        {
            ServerInstallation.Validate(runtime);
            InitRuntime(runtime);
            var s = new ServerRulesSnapshot();

            var loc = ReadJson("configs/location.json");
            var loose = loc?["looseLootMultiplier"] as JObject;
            var stat = loc?["staticLootMultiplier"] as JObject;
            foreach (var (key, name) in KnownMaps)
            {
                string baseRel = $"database/locations/{key}/base.json";
                var mapBase = ReadJson(baseRel);
                var bosses = mapBase?["BossLocationSpawn"] as JArray;
                int avgBoss = bosses != null && bosses.Count > 0
                    ? (int)Math.Round(bosses.Average(b => (double?)b["BossChance"] ?? 0)) : -1;
                s.Maps.Add(new MapLootRule
                {
                    MapKey = key,
                    DisplayName = name,
                    HasBaseJson = mapBase != null,
                    HasBossSpawns = bosses != null && bosses.Count > 0,
                    InitialBossChancePercent = avgBoss,
                    LooseMultiplier = (double?)loose?[key] ?? 1,
                    StaticMultiplier = (double?)stat?[key] ?? 1,
                    RaidTimeMinutes = (int?)mapBase?["EscapeTimeLimit"] ?? 35,
                    BossChancePercent = avgBoss
                });
            }

            var ins = ReadJson("configs/insurance.json");
            if (ins != null)
            {
                var chances = (ins["returnChancePercent"] as JObject)?.Properties().Select(p => (double)p.Value).ToList();
                if (chances is { Count: > 0 })
                {
                    s.InsuranceReturnChance = Math.Round(chances.Average(), 1);
                    s.OriginalInsuranceReturnChance = s.InsuranceReturnChance;
                }
                s.InsuranceReturnTimeSeconds = (int?)ins["returnTimeOverrideSeconds"] ?? 0;
                s.InsuranceStorageTimeSeconds = (int?)ins["storageTimeOverrideSeconds"] ?? 0;
                s.SimulateItemsBeingTaken = (bool?)ins["simulateItemsBeingTaken"] ?? true;
            }

            var hid = ReadJson("configs/hideout.json");
            if (hid != null)
            {
                s.HideoutCraftTimeSeconds = (int?)hid["overrideCraftTimeSeconds"] ?? -1;
                s.HideoutBuildTimeSeconds = (int?)hid["overrideBuildTimeSeconds"] ?? -1;
                s.CultistCraftTimeSeconds = (int?)hid["cultistCircle"]?["craftTimeOverride"] ?? -1;
            }

            LoadRaidAndGlobals(s);
            return s;
        }

        private void LoadRaidAndGlobals(ServerRulesSnapshot s)
        {
            var inraid = ReadJson("configs/inraid.json");
            if (inraid != null)
            {
                s.KeepFirSecureOnDeath = (bool?)inraid["keepFiRSecureContainerOnDeath"] ?? false;
                s.AlwaysKeepFirOnRaidEnd = (bool?)inraid["alwaysKeepFoundInRaidOnRaidEnd"] ?? false;
            }
            var lod = ReadJson("configs/lostondeath.json");
            if (lod?["equipment"] is JObject eq)
                s.KeepEquipmentOnDeath = eq.Properties().All(p => !(bool)p.Value);

            var ragfair = ReadJson("configs/ragfair.json");
            if (ragfair != null)
                s.FleaDisableBsgBlacklist = !((bool?)ragfair["dynamic"]?["blacklist"]?["enableBsgList"] ?? true);

            var globals = ReadJson("database/globals.json");
            var cfg = globals?["config"] as JObject;
            if (cfg != null)
            {
                s.FleaMinLevel = (int?)cfg["RagFair"]?["minUserLevel"] ?? 15;
                s.FleaOnlyFir = (bool?)cfg["RagFair"]?["isOnlyFoundInRaidAllowed"] ?? false;
                s.ScavCooldownSeconds = (int?)cfg["SavagePlayCooldown"] ?? 1500;
                s.DisableSkillFatigue = ((double?)cfg["SkillFatiguePerPoint"] ?? 0.45) <= 0.0001;
                s.DisableRaidItemRestrictions = cfg["RestrictionsInRaid"] is JArray rir && rir.Count == 0;
                if (cfg["Stamina"] is JObject st)
                {
                    s.StaminaCapacity = (double?)st["Capacity"] ?? 115;
                    s.StaminaRestoration = (double?)st["BaseRestorationRate"] ?? 4.5;
                    s.OverweightStartKg = (double?)st["BaseOverweightLimits"]?["x"] ?? 26;
                    s.OverweightMaxKg = (double?)st["BaseOverweightLimits"]?["y"] ?? 77;
                }
            }
        }

        public int Apply(ServerRulesSnapshot s, bool applyMapBossOverrides)
        {
            if (string.IsNullOrEmpty(Runtime))
                throw new InvalidOperationException("请先载入服务端配置。");
            ServerInstallation.EnsureStopped(Runtime);
            ValidateSnapshot(s);

            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            BuildConfigUpdates(s, updates);
            BuildMapUpdates(s, applyMapBossOverrides, updates);
            return CommitWithChecks(updates);
        }

        private static void ValidateSnapshot(ServerRulesSnapshot s)
        {
            foreach (var m in s.Maps)
            {
                if (!double.IsFinite(m.LooseMultiplier) || m.LooseMultiplier < 0)
                    throw new ArgumentOutOfRangeException(nameof(m.LooseMultiplier), $"{m.DisplayName} 松散倍率不能小于 0。");
                if (!double.IsFinite(m.StaticMultiplier) || m.StaticMultiplier < 0)
                    throw new ArgumentOutOfRangeException(nameof(m.StaticMultiplier), $"{m.DisplayName} 容器倍率不能小于 0。");
                if (m.HasBaseJson && m.RaidTimeMinutes < 1)
                    throw new ArgumentOutOfRangeException(nameof(m.RaidTimeMinutes), $"{m.DisplayName} 战局时长必须大于 0 分钟。");
            }
            if (!double.IsFinite(s.InsuranceReturnChance) || s.InsuranceReturnChance < 0 || s.InsuranceReturnChance > 100)
                throw new ArgumentOutOfRangeException(nameof(s.InsuranceReturnChance), "保险返还概率需在 0~100 之间。");
            if (s.FleaMinLevel < 0)
                throw new ArgumentOutOfRangeException(nameof(s.FleaMinLevel), "跳蚤市场解锁等级不能小于 0。");
            if (!double.IsFinite(s.OverweightStartKg) || !double.IsFinite(s.OverweightMaxKg) || s.OverweightStartKg <= 0 || s.OverweightMaxKg < s.OverweightStartKg)
                throw new ArgumentOutOfRangeException(nameof(s.OverweightMaxKg), "最大负重必须不小于起算负重且大于 0。");
        }

        private void StageIfChanged(string rel, JObject updated, IDictionary<string, string> updates)
        {
            if (updated == null) return;
            string path = DataPath(rel);
            if (!File.Exists(path)) return;
            string before = File.ReadAllText(path, Encoding.UTF8);
            if (JToken.DeepEquals(JObject.Parse(before), updated)) return;
            updates[rel] = updated.ToString(Formatting.Indented) + "\n";
        }

        private void BuildConfigUpdates(ServerRulesSnapshot s, IDictionary<string, string> updates)
        {
            var loc = ReadJson("configs/location.json");
            if (loc != null)
            {
                if (loc["looseLootMultiplier"] is JObject loose)
                    foreach (var m in s.Maps) if (loose.ContainsKey(m.MapKey)) loose[m.MapKey] = m.LooseMultiplier;
                if (loc["staticLootMultiplier"] is JObject stat)
                    foreach (var m in s.Maps) if (stat.ContainsKey(m.MapKey)) stat[m.MapKey] = m.StaticMultiplier;
                StageIfChanged("configs/location.json", loc, updates);
            }

            var ins = ReadJson("configs/insurance.json");
            if (ins != null)
            {
                if (Math.Abs(s.InsuranceReturnChance - s.OriginalInsuranceReturnChance) > 0.01 && ins["returnChancePercent"] is JObject rc)
                    foreach (var p in rc.Properties()) p.Value = s.InsuranceReturnChance;
                ins["returnTimeOverrideSeconds"] = s.InsuranceReturnTimeSeconds;
                ins["storageTimeOverrideSeconds"] = s.InsuranceStorageTimeSeconds;
                ins["simulateItemsBeingTaken"] = s.SimulateItemsBeingTaken;
                StageIfChanged("configs/insurance.json", ins, updates);
            }

            var hid = ReadJson("configs/hideout.json");
            if (hid != null)
            {
                hid["overrideCraftTimeSeconds"] = s.HideoutCraftTimeSeconds;
                hid["overrideBuildTimeSeconds"] = s.HideoutBuildTimeSeconds;
                if (hid["cultistCircle"] is JObject cc) cc["craftTimeOverride"] = s.CultistCraftTimeSeconds;
                StageIfChanged("configs/hideout.json", hid, updates);
            }

            var inraid = ReadJson("configs/inraid.json");
            if (inraid != null)
            {
                inraid["keepFiRSecureContainerOnDeath"] = s.KeepFirSecureOnDeath;
                inraid["alwaysKeepFoundInRaidOnRaidEnd"] = s.AlwaysKeepFirOnRaidEnd;
                StageIfChanged("configs/inraid.json", inraid, updates);
            }

            var lod = ReadJson("configs/lostondeath.json");
            if (lod?["equipment"] is JObject eq)
            {
                bool wasKeepAll = eq.Properties().All(p => !(bool)p.Value);
                if (wasKeepAll != s.KeepEquipmentOnDeath)
                {
                    foreach (var p in eq.Properties())
                        p.Value = !s.KeepEquipmentOnDeath && p.Name is not ("ArmBand" or "Compass" or "Scabbard" or "SecuredContainer");
                    lod["questItems"] = !s.KeepEquipmentOnDeath;
                    StageIfChanged("configs/lostondeath.json", lod, updates);
                }
            }
            BuildRagfairAndGlobalsUpdates(s, updates);
        }

        private void BuildRagfairAndGlobalsUpdates(ServerRulesSnapshot s, IDictionary<string, string> updates)
        {
            var ragfair = ReadJson("configs/ragfair.json");
            if (ragfair?["dynamic"]?["blacklist"] is JObject bl)
            {
                bl["enableBsgList"] = !s.FleaDisableBsgBlacklist;
                StageIfChanged("configs/ragfair.json", ragfair, updates);
            }

            var globals = ReadJson("database/globals.json");
            if (globals?["config"] is JObject cfg)
            {
                if (cfg["RagFair"] is JObject rf)
                {
                    rf["minUserLevel"] = s.FleaMinLevel;
                    rf["isOnlyFoundInRaidAllowed"] = s.FleaOnlyFir;
                }
                cfg["SavagePlayCooldown"] = s.ScavCooldownSeconds;
                bool wasNoFatigue = ((double?)cfg["SkillFatiguePerPoint"] ?? 0.45) <= 0.0001;
                if (wasNoFatigue != s.DisableSkillFatigue)
                    cfg["SkillFatiguePerPoint"] = s.DisableSkillFatigue ? 0 : 0.45;
                if (cfg["RestrictionsInRaid"] is JArray curRir)
                {
                    if (s.DisableRaidItemRestrictions && curRir.Count > 0)
                        cfg["RestrictionsInRaid"] = new JArray();
                    else if (!s.DisableRaidItemRestrictions && curRir.Count == 0)
                    {
                        string baseGlobals = Path.Combine(BaselineDir, "database", "globals.json");
                        if (File.Exists(baseGlobals) && JObject.Parse(File.ReadAllText(baseGlobals, Encoding.UTF8))["config"]?["RestrictionsInRaid"] is JArray origRir)
                            cfg["RestrictionsInRaid"] = origRir.DeepClone();
                    }
                }
                if (cfg["Stamina"] is JObject st)
                {
                    st["Capacity"] = s.StaminaCapacity;
                    st["BaseRestorationRate"] = s.StaminaRestoration;
                    double oldStart = (double?)st["BaseOverweightLimits"]?["x"] ?? 26;
                    double oldMax = (double?)st["BaseOverweightLimits"]?["y"] ?? 77;
                    if (Math.Abs(oldStart - s.OverweightStartKg) > 0.01 || Math.Abs(oldMax - s.OverweightMaxKg) > 0.01)
                    {
                        double ratioX = oldStart > 0 ? s.OverweightStartKg / oldStart : 1;
                        double ratioY = oldMax > 0 ? s.OverweightMaxKg / oldMax : 1;
                        foreach (string vec in new[] { "BaseOverweightLimits", "WalkOverweightLimits", "SprintOverweightLimits", "WalkSpeedOverweightLimits" })
                        {
                            if (st[vec] is JObject v)
                            {
                                v["x"] = Math.Round(((double?)v["x"] ?? oldStart) * ratioX, 2);
                                v["y"] = Math.Round(((double?)v["y"] ?? oldMax) * ratioY, 2);
                            }
                        }
                    }
                }
                StageIfChanged("database/globals.json", globals, updates);
            }
        }

        private void BuildMapUpdates(ServerRulesSnapshot s, bool applyBoss, IDictionary<string, string> updates)
        {
            foreach (var m in s.Maps)
            {
                if (!m.HasBaseJson) continue;
                string rel = $"database/locations/{m.MapKey}/base.json";
                var mapBase = ReadJson(rel);
                if (mapBase == null) continue;
                mapBase["EscapeTimeLimit"] = m.RaidTimeMinutes;
                bool writeBoss = m.HasBossSpawns && m.BossChancePercent >= 0
                    && (applyBoss || m.BossChancePercent != m.InitialBossChancePercent);
                if (writeBoss && mapBase["BossLocationSpawn"] is JArray bosses)
                {
                    int clamped = Math.Clamp(m.BossChancePercent, 0, 100);
                    foreach (var b in bosses.OfType<JObject>())
                        b["BossChance"] = clamped;
                }
                StageIfChanged(rel, mapBase, updates);
            }
        }

        private int CommitWithChecks(IDictionary<string, string> updates)
        {
            if (updates.Count == 0) return 0;
            string checksPath = DataPath("checks.dat");
            JArray records = null;
            byte[] originalChecks = null;
            if (File.Exists(checksPath))
            {
                try
                {
                    originalChecks = File.ReadAllBytes(checksPath);
                    records = ParseChecks(checksPath);
                }
                catch { records = null; originalChecks = null; }
            }

            var originals = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            string snapDir = Path.Combine(BackupDir, stamp);
            Directory.CreateDirectory(snapDir);
            if (originalChecks != null)
                File.WriteAllBytes(Path.Combine(snapDir, "checks.dat"), originalChecks);

            foreach (var rel in updates.Keys)
            {
                string full = DataPath(rel);
                byte[] orig = File.ReadAllBytes(full);
                originals[rel] = orig;

                string baseFile = Path.Combine(BaselineDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(baseFile))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(baseFile)!);
                    File.WriteAllBytes(baseFile, orig);
                }
                string bkFile = Path.Combine(snapDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(bkFile)!);
                File.WriteAllBytes(bkFile, orig);
            }

            var written = new List<string>();
            try
            {
                foreach (var (rel, text) in updates)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(text);
                    FileCommit.Write(DataPath(rel), bytes);
                    written.Add(rel);
                    if (records != null) UpdateCheckRecord(records, rel, bytes);
                }
                if (records != null)
                {
                    string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(records.ToString(Formatting.None)));
                    FileCommit.Write(checksPath, encoded);
                }
                return updates.Count;
            }
            catch (Exception ex)
            {
                Rollback(written, originals, checksPath, originalChecks);
                throw new IOException("写入服务端配置失败，已自动回滚：" + ex.Message, ex);
            }
        }

        public int RestoreBaseline()
        {
            if (string.IsNullOrEmpty(Runtime))
                throw new InvalidOperationException("请先载入服务端配置。");
            ServerInstallation.EnsureStopped(Runtime);
            if (!HasBaseline) return 0;

            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(BaselineDir, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(BaselineDir, file).Replace('\\', '/');
                string target = DataPath(rel);
                if (!File.Exists(target)) continue;
                byte[] origBytes = File.ReadAllBytes(file);
                if (!origBytes.SequenceEqual(File.ReadAllBytes(target)))
                    updates[rel] = Encoding.UTF8.GetString(origBytes);
            }
            return CommitWithChecks(updates);
        }

        private static JArray ParseChecks(string checksPath)
        {
            string raw = Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(checksPath, Encoding.UTF8).Trim()));
            return JArray.Parse(raw);
        }

        private static void VerifySingleChecksum(JArray records, string rel, byte[] actualBytes)
        {
            var rec = records.OfType<JObject>().FirstOrDefault(x => string.Equals((string)x["Path"], rel, StringComparison.OrdinalIgnoreCase));
            if (rec == null) return;
            string actual = Convert.ToHexString(XxHash3.Hash(actualBytes));
            string expected = (string)rec["Hash"];
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"文件 {rel} 与 checks.dat 校验不一致（预期 {expected}，实际 {actual}），已取消写入。");
        }

        private static void UpdateCheckRecord(JArray records, string rel, byte[] newBytes)
        {
            var rec = records.OfType<JObject>().FirstOrDefault(x => string.Equals((string)x["Path"], rel, StringComparison.OrdinalIgnoreCase));
            if (rec != null)
                rec["Hash"] = Convert.ToHexString(XxHash3.Hash(newBytes));
        }

        private void Rollback(List<string> written, Dictionary<string, byte[]> originals, string checksPath, byte[] originalChecks)
        {
            foreach (string rel in written)
            {
                try { FileCommit.Write(DataPath(rel), originals[rel]); } catch { }
            }
            if (originalChecks != null)
                try { FileCommit.Write(checksPath, originalChecks); } catch { }
        }
    }
}
