using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class PrestigeTab : UserControl
    {
        private PrestigeEditor editor;

        public PrestigeTab()
        {
            InitializeComponent();
            RewardTabEvents.Bind(this, Refresh, () => editor = null, RefreshMail);
        }

        private void Refresh()
        {
            editor = null;
            Target.ItemsSource = null;
            TierList.ItemsSource = null;
            Current.Text = "PvE 转生";
            Preview.Text = PvpPreview.Text = Status.Text = "";
            Conflict.Visibility = Visibility.Collapsed;
            Target.IsEnabled = ApplyLevel.IsEnabled = Repair.IsEnabled = UnlockPvp.IsEnabled = false;
            try
            {
                if (AppData.Profile.IsProfileEmpty) return;
                editor = AppData.Profile.OpenPrestige();
                Target.ItemsSource = Enumerable.Range(0, editor.Tiers.Length + 1);
                Target.IsEnabled = true;
                ShowRewards();
            }
            catch (Exception ex) { Status.Text = $"无法加载转生数据。{ex.Message}"; }
        }

        private void ShowRewards()
        {
            Current.Text = $"当前 {editor.Level} 转";
            Target.SelectedItem = editor.Level;
            Conflict.Visibility = editor.HasConflict ? Visibility.Visible : Visibility.Collapsed;
            Conflict.Text = $"PvE 等级 {editor.Level}，连续记录 {editor.ContinuousLevel}，最高记录 {editor.HighestLevel}" +
                (editor.DisplayMismatch
                    ? $"，已选 PvE 徽章，显示模式 {editor.DisplayedMode ?? "缺失"}，显示等级 {editor.DisplayedLevel?.ToString() ?? "缺失"}"
                    : "") +
                "。请选择要保留的目标次数，核对下方变更后按目标修复。";
            ApplyLevel.Content = editor.HasConflict ? "按目标修复" : "应用次数与奖励";
            Repair.IsEnabled = (editor.Level > 0 || editor.DisplayMismatch) && editor.HighestLevel <= editor.Level;
            TierList.ItemsSource = editor.Tiers.Select(t => new
            {
                Title = $"{t.Level} 转",
                t.Badge,
                Previews = t.Previews.Select(p => new { p.Image, p.Name }).ToArray(),
                State = t.Level <= editor.Level ? "已达成" : "未达成",
                Summary = $"成就「{t.Name}」  ·  {t.Coins} TC 币  ·  魅力 +{t.Charisma}" +
                    (t.ExtraQuests.Count > 0 ? "  ·  每日、每周任务各 +1" : "") +
                    (t.RecipeId != null ? "  ·  实体比特币的左半边配方" : ""),
                Cosmetics = "PvE 外观　" + string.Join("、", t.Unlocks.Select(x => UnlockName(x, "PvE"))),
                Items = "PvE 邮件　" + string.Join("、", t.Items.Select(PrestigeTier.DisplayItem)),
                Pvp = "PvP 另有　" + string.Join("、", t.Pvp.Unlocks.Select(x => UnlockName(x, "PvP"))
                    .Concat(t.Pvp.Items.Select(i => i.ItemName)))
            }).ToList();
            RefreshMail();
        }

        private void RefreshMail()
        {
            if (editor == null) return;
            ShowPreview();
            ShowPvpPreview();
        }

        private static string UnlockName(CustomisationUnlock unlock, string mode) =>
            AppData.ServerDatabase.LocalesGlobal.GetValueOrDefault(unlock.Id + " Name", unlock.Id) +
            (unlock.Type == "dogTag" ? $"（{mode}）" : "");

        private void ShowPvpPreview()
        {
            var plan = editor.PreviewPvp();
            int missing = editor.Tiers.Take(editor.Level).Sum(t => t.Pvp.MissingTemplates);
            UnlockPvp.IsEnabled = !plan.Empty;
            PvpPreview.Text = editor.Level == 0 ? "PvP 差异奖励从 1 转开始" :
                $"PvP 差异奖励 · 当前 {editor.Level} 转　" + (plan.Empty ? "没有可补发的奖励" : Describe(plan));
            if (missing > 0) PvpPreview.Text += $"　已跳过 {missing} 项缺失或不匹配的模板";
        }

        private void UnlockPvp_Click(object sender, RoutedEventArgs e)
        {
            if (editor == null || editor != AppData.Profile.Prestige) return;
            var result = editor.UnlockPvp();
            ShowPvpPreview();
            Status.Text = result.Empty ? "没有可补发的 PvP 奖励。" :
                $"已添加 PvP 奖励　{Describe(result)}。点击「保存存档」写入。";
        }

        private void TargetChanged(object sender, SelectionChangedEventArgs e)
        {
            Status.Text = "";
            ShowPreview();
        }

        private void ShowPreview()
        {
            ApplyLevel.IsEnabled = false;
            if (editor == null || Target.SelectedItem is not int target) return;
            try
            {
                var plan = editor.Preview(target);
                string action = editor.HasConflict ? $"以 {target} 转为准　" :
                    target < editor.Level ? $"降至 {target} 转，保留已获成就与奖励　" :
                    target > editor.Level ? $"升至 {target} 转并切换 PvE 徽章　" :
                    "当前可补齐　";
                Preview.Text = target == 0 && editor.Level == 0 && !editor.HasConflict
                    ? "选择目标次数即可预览奖励。" : action + Describe(plan);
                ApplyLevel.IsEnabled = target != editor.Level || editor.HasConflict;
            }
            catch (Exception ex) { Preview.Text = ex.Message; }
        }

        private void ApplyLevel_Click(object sender, RoutedEventArgs e)
        {
            if (Target.SelectedItem is int target) UpdateRewards(target);
        }

        private void Repair_Click(object sender, RoutedEventArgs e) => UpdateRewards(null);

        private void UpdateRewards(int? target)
        {
            if (editor == null || editor != AppData.Profile.Prestige) return;
            try
            {
                var result = target.HasValue ? editor.Apply(target.Value) : editor.Repair();
                ShowRewards();
                if (!target.HasValue && result.Empty)
                {
                    Status.Text = "已检查，当前没有需要补齐的奖励。";
                    return;
                }
                string action = target.HasValue ? $"已调整至 {target} 转" : "已补齐";
                Status.Text = action + (result.Empty ? "" : "　" + Describe(result)) + "。点击「保存存档」写入。";
            }
            catch (Exception ex) { Status.Text = $"无法应用转生奖励。{ex.Message}"; }
        }

        private static string Describe(PrestigePlan plan)
        {
            var parts = new List<string>();
            if (plan.Records.Count > 0) parts.Add($"补入记录 {plan.Records.Count} 条");
            if (plan.RemovedRecords.Count > 0) parts.Add($"移除高阶记录 {plan.RemovedRecords.Count} 条");
            if (plan.RefreshBadge) parts.Add("同步 PvE 徽章");
            if (plan.Achievements.Count > 0) parts.Add($"成就 {plan.Achievements.Count} 项");
            if (plan.Unlocks.Count > 0) parts.Add($"外观 {plan.Unlocks.Count} 项");
            if (plan.Mail.Count > 0) parts.Add($"物品 {plan.Mail.Count} 件");
            if (plan.ExtraQuests.Count > 0) parts.Add($"任务名额 {plan.ExtraQuests.Count} 项");
            if (plan.Recipes.Count > 0) parts.Add($"配方 {plan.Recipes.Count} 项");
            if (plan.Coins > 0) parts.Add($"TC 币 +{plan.Coins}");
            if (plan.Charisma > 0) parts.Add($"魅力 +{plan.Charisma:0.##}");
            return parts.Count == 0 ? "无缺失" : string.Join("、", parts);
        }
    }
}
