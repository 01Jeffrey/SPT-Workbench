using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ItemTuner
{
    internal sealed class ContainerFilterStatus
    {
        public int GridCount { get; init; }
        public int AllowCount { get; init; }
        public int ExcludeCount { get; init; }
        public bool IsUnrestricted { get; init; }
        public bool HasBaseline { get; init; }

        public string Summary => IsUnrestricted
            ? $"当前限制：无限制（共 {GridCount} 个格区，可放入任意物品）"
            : $"当前限制：有限制（{GridCount} 格区 · 白名单 {AllowCount} 项 / 禁止黑名单 {ExcludeCount} 项）";
    }

    internal partial class GameData
    {
        private string FilterBaselinePath => Path.Combine(DataDir, "container-filters-baseline.json");

        public ContainerFilterStatus GetContainerFilterStatus(string itemId)
        {
            if (string.IsNullOrEmpty(Text) || !JsonPatcher.TryFindPropsPropertyRange(Text, itemId, "Grids", out int s, out int e))
                return null;
            var grids = JArray.Parse(Text.Substring(s, e - s + 1));
            int allow = 0, exclude = 0;
            bool restricted = false;
            foreach (var g in grids.OfType<JObject>())
            {
                if (g["_props"]?["filters"] is not JArray filters || filters.Count == 0) continue;
                foreach (var f in filters.OfType<JObject>())
                {
                    var fl = f["Filter"] as JArray;
                    var ex = f["ExcludedFilter"] as JArray;
                    int fc = fl?.Count ?? 0;
                    int ec = ex?.Count ?? 0;
                    allow += fc;
                    exclude += ec;
                    bool isRootOnly = fc == 1 && (string)fl![0] == RootItemId && ec == 0;
                    if ((fc > 0 || ec > 0) && !isRootOnly) restricted = true;
                }
            }
            var baselines = LoadFilterBaselines();
            return new ContainerFilterStatus
            {
                GridCount = grids.Count,
                AllowCount = allow,
                ExcludeCount = exclude,
                IsUnrestricted = !restricted,
                HasBaseline = baselines.ContainsKey(itemId)
            };
        }

        private Dictionary<string, List<string>> LoadFilterBaselines()
        {
            if (string.IsNullOrEmpty(DataDir) || !File.Exists(FilterBaselinePath))
                return new(StringComparer.Ordinal);
            try { return JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(File.ReadAllText(FilterBaselinePath, Encoding.UTF8)) ?? new(StringComparer.Ordinal); }
            catch { return new(StringComparer.Ordinal); }
        }

        private void EnsureFilterBaseline(string itemId, JArray grids)
        {
            var baselines = LoadFilterBaselines();
            if (baselines.ContainsKey(itemId)) return;
            baselines[itemId] = grids.OfType<JObject>()
                .Select(g => (g["_props"]?["filters"] ?? new JArray()).ToString(Formatting.None))
                .ToList();
            File.WriteAllText(FilterBaselinePath, JsonConvert.SerializeObject(baselines, Formatting.Indented), Encoding.UTF8);
        }

        private bool PatchContainerGrids(string itemId, Action<JArray> mutate, out string error)
        {
            error = null;
            try
            {
                if (!JsonPatcher.TryFindPropsPropertyRange(Text, itemId, "Grids", out int s, out int e))
                    throw new InvalidOperationException("该物品不包含可修改的内部格区 (Grids)。");
                var grids = JArray.Parse(Text.Substring(s, e - s + 1));
                EnsureFilterBaseline(itemId, grids);
                mutate(grids);
                string replaced = Text[..s] + grids.ToString(Formatting.None) + Text[(e + 1)..];
                CommitItems(replaced);
                Text = replaced;
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public bool ClearContainerFilters(string itemId, out string error) =>
            PatchContainerGrids(itemId, grids =>
            {
                foreach (var g in grids.OfType<JObject>())
                    if (g["_props"] is JObject p) p["filters"] = new JArray();
            }, out error);

        public bool AllowItemInContainer(string containerId, string allowedTplId, out string error)
        {
            if (string.IsNullOrWhiteSpace(allowedTplId)) { error = "请先输入或选择要放行的物品模板 ID。"; return false; }
            allowedTplId = allowedTplId.Trim();
            var lineage = new HashSet<string>(StringComparer.Ordinal) { allowedTplId };
            string cur = allowedTplId;
            for (int i = 0; i < 12 && Parents.TryGetValue(cur, out string parent) && !string.IsNullOrEmpty(parent); i++)
            {
                if (parent == RootItemId) break;
                lineage.Add(parent);
                cur = parent;
            }
            return PatchContainerGrids(containerId, grids =>
            {
                foreach (var g in grids.OfType<JObject>())
                {
                    if (g["_props"]?["filters"] is not JArray filters || filters.Count == 0) continue;
                    foreach (var f in filters.OfType<JObject>())
                    {
                        if (f["Filter"] is JArray fl && fl.Count > 0
                            && !fl.Any(x => (string)x == RootItemId || (string)x == allowedTplId))
                            fl.Add(allowedTplId);
                        if (f["ExcludedFilter"] is JArray ex)
                            foreach (var tok in ex.Where(x => lineage.Contains((string)x ?? "")).ToList())
                                tok.Remove();
                    }
                }
            }, out error);
        }

        public bool RestoreContainerFilters(string itemId, out string error)
        {
            var baselines = LoadFilterBaselines();
            if (!baselines.TryGetValue(itemId, out var saved))
            {
                error = "当前容器尚未修改过放入限制。";
                return false;
            }
            return PatchContainerGrids(itemId, grids =>
            {
                for (int i = 0; i < grids.Count && i < saved.Count; i++)
                    if (grids[i] is JObject g && g["_props"] is JObject p)
                        p["filters"] = JArray.Parse(saved[i]);
            }, out error);
        }
    }
}
