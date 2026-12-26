using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Text;

namespace ItemTuner
{
    internal sealed class StimBuffRow
    {
        public int Index { get; init; }
        public string BuffType { get; init; }
        public string SkillName { get; init; }
        public string DisplayEffect { get; init; }
        public double Value { get; set; }
        public double Duration { get; set; }
        public double Delay { get; set; }
        public double Chance { get; set; }
    }

    internal partial class GameData
    {
        private static readonly Dictionary<string, string> BuffTypeZh = new(StringComparer.OrdinalIgnoreCase)
        {
            ["HealthRate"] = "每秒回血", ["EnergyRate"] = "每秒能量", ["HydrationRate"] = "每秒水分",
            ["StaminaRate"] = "体力恢复", ["MaxStamina"] = "最大体力", ["WeightLimit"] = "负重上限",
            ["SkillRate"] = "技能加成", ["DamageModifier"] = "受伤倍率", ["HandsTremor"] = "手部颤抖",
            ["QuantumTunnelling"] = "视野模糊", ["RemoveAllBloodlosses"] = "清除全部出血",
            ["Contusion"] = "震荡", ["Pain"] = "疼痛", ["Antidote"] = "解毒/防毒",
            ["BodyTemperature"] = "体温变化", ["UnknownToxin"] = "剧毒效果",
            ["Health"] = "生命", ["Energy"] = "能量", ["Hydration"] = "水分"
        };

        private string StimBaselinePath => Path.Combine(DataDir, "stim-buffs-baseline.json");
        private string GlobalsPath => Path.Combine(Runtime, "SPT_Data", "database", "globals.json");

        public List<StimBuffRow> LoadStimulatorBuffs(string buffKey, out bool hasBaseline)
        {
            hasBaseline = false;
            if (string.IsNullOrWhiteSpace(buffKey) || string.IsNullOrEmpty(Runtime) || !File.Exists(GlobalsPath))
                return null;
            var root = JObject.Parse(File.ReadAllText(GlobalsPath, Encoding.UTF8));
            if (root["config"]?["Health"]?["Effects"]?["Stimulator"]?["Buffs"]?[buffKey] is not JArray arr)
                return null;
            hasBaseline = LoadStimBaselines().ContainsKey(buffKey);
            var list = new List<StimBuffRow>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JObject b) continue;
                string type = (string)b["BuffType"] ?? "";
                string skill = (string)b["SkillName"] ?? "";
                string zh = BuffTypeZh.TryGetValue(type, out string t) ? t : type;
                if (!string.IsNullOrEmpty(skill)) zh += $" ({skill})";
                list.Add(new StimBuffRow
                {
                    Index = i,
                    BuffType = type,
                    SkillName = skill,
                    DisplayEffect = zh,
                    Value = (double?)b["Value"] ?? 0,
                    Duration = (double?)b["Duration"] ?? 0,
                    Delay = (double?)b["Delay"] ?? 0,
                    Chance = (double?)b["Chance"] ?? 1
                });
            }
            return list;
        }

        private Dictionary<string, string> LoadStimBaselines()
        {
            if (string.IsNullOrEmpty(DataDir) || !File.Exists(StimBaselinePath))
                return new(StringComparer.Ordinal);
            try { return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(StimBaselinePath, Encoding.UTF8)) ?? new(StringComparer.Ordinal); }
            catch { return new(StringComparer.Ordinal); }
        }

        public bool ApplyStimulatorBuffs(string buffKey, IReadOnlyList<StimBuffRow> rows, out string error)
        {
            error = null;
            try
            {
                foreach (var r in rows)
                {
                    if (!double.IsFinite(r.Value) || !double.IsFinite(r.Duration) || !double.IsFinite(r.Delay) || !double.IsFinite(r.Chance))
                        throw new ArgumentException("药效数值无效：" + r.DisplayEffect);
                    if (r.Duration < 0 || r.Delay < 0 || r.Chance < 0 || r.Chance > 1)
                        throw new ArgumentException("持续时间/延迟不能小于 0，概率需在 0~1 之间：" + r.DisplayEffect);
                }
                return CommitGlobalsBuffs(buffKey, arr =>
                {
                    foreach (var r in rows)
                    {
                        if (r.Index < 0 || r.Index >= arr.Count || arr[r.Index] is not JObject b) continue;
                        b["Value"] = r.Value;
                        b["Duration"] = r.Duration;
                        b["Delay"] = r.Delay;
                        b["Chance"] = r.Chance;
                    }
                }, out error);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public bool RestoreStimulatorBuffs(string buffKey, out string error)
        {
            var baselines = LoadStimBaselines();
            if (!baselines.TryGetValue(buffKey, out string saved))
            {
                error = "当前针剂尚未修改过药效。";
                return false;
            }
            return CommitGlobalsBuffs(buffKey, arr =>
            {
                var orig = JArray.Parse(saved);
                arr.Clear();
                foreach (var item in orig) arr.Add(item);
            }, out error);
        }

        private bool CommitGlobalsBuffs(string buffKey, Action<JArray> mutate, out string error)
        {
            error = null;
            try
            {
                ServerInstallation.EnsureStopped(Runtime);
                byte[] origGlobals = File.ReadAllBytes(GlobalsPath);
                byte[] origChecks = null;
                JArray records = null;
                JObject rec = null;
                if (File.Exists(ChecksPath))
                {
                    try
                    {
                        origChecks = File.ReadAllBytes(ChecksPath);
                        records = JArray.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(Encoding.UTF8.GetString(origChecks).Trim())));
                        rec = records.OfType<JObject>().FirstOrDefault(x => string.Equals((string)x["Path"], "database/globals.json", StringComparison.OrdinalIgnoreCase));
                    }
                    catch { origChecks = null; records = null; rec = null; }
                }

                var root = JObject.Parse(Encoding.UTF8.GetString(origGlobals));
                if (root["config"]?["Health"]?["Effects"]?["Stimulator"]?["Buffs"]?[buffKey] is not JArray arr)
                    throw new InvalidOperationException("未在 globals.json 中找到药效键：" + buffKey);

                var baselines = LoadStimBaselines();
                if (!baselines.ContainsKey(buffKey))
                {
                    baselines[buffKey] = arr.ToString(Formatting.None);
                    File.WriteAllText(StimBaselinePath, JsonConvert.SerializeObject(baselines, Formatting.Indented), Encoding.UTF8);
                }

                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
                File.WriteAllBytes(Path.Combine(BackupDir, "globals-" + stamp + ".json"), origGlobals);
                if (origChecks != null)
                    File.WriteAllBytes(Path.Combine(BackupDir, "checks-" + stamp + ".dat"), origChecks);

                mutate(arr);
                byte[] nextBytes = Encoding.UTF8.GetBytes(root.ToString(Formatting.Indented) + "\n");
                if (rec != null) rec["Hash"] = Convert.ToHexString(XxHash3.Hash(nextBytes));

                try
                {
                    FileCommit.Write(GlobalsPath, nextBytes);
                    if (records != null)
                    {
                        string nextChecks = Convert.ToBase64String(Encoding.UTF8.GetBytes(records.ToString(Formatting.None)));
                        FileCommit.Write(ChecksPath, nextChecks);
                    }
                    return true;
                }
                catch
                {
                    try { FileCommit.Write(GlobalsPath, origGlobals); } catch { }
                    if (origChecks != null) try { FileCommit.Write(ChecksPath, origChecks); } catch { }
                    throw;
                }
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
    }
}
