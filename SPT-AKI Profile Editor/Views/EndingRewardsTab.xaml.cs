using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class EndingRewardsTab : UserControl
    {
        private sealed record Detail(string GroupId, string Id, string Kind, string Name, bool CanUnlock)
        {
            public string Action => CanUnlock ? "解锁" : "已有";
        }

        private EndingRewardEditor editor;
        private readonly HashSet<string> expanded = [];

        public EndingRewardsTab()
        {
            InitializeComponent();
            RewardTabEvents.Bind(this, Refresh, () => editor = null, () => { if (editor != null) ShowRewards(); });
        }

        private void Refresh()
        {
            editor = null;
            expanded.Clear();
            Groups.ItemsSource = null;
            UnlockAll.IsEnabled = Repair.IsEnabled = false;
            Summary.Text = Status.Text = "";
            try
            {
                if (AppData.Profile.IsProfileEmpty) return;
                editor = new EndingRewardEditor(AppData.Profile, ServerInstallation.Current(), AppData.ServerDatabase);
                ShowRewards();
                Status.Text = "背景和狗牌包含 PvP 专属款。海报与臂带通过系统邮件发放，保存前可在「邮件发物」查看。";
            }
            catch (Exception ex) { Status.Text = $"无法加载结局奖励。{ex.Message}"; }
        }

        private void ShowRewards()
        {
            var missing = editor.Preview(editor.Groups);
            var ids = missing.Unlocks.Select(x => x.Id).Concat(missing.Mail.Select(m => m.TemplateId)).ToHashSet();
            UnlockAll.IsEnabled = ids.Count > 0;
            string Name(string id) => AppData.ServerDatabase.LocalesGlobal.GetValueOrDefault(id + " Name", id);
            Groups.ItemsSource = editor.Groups.Select(g =>
            {
                var details = g.Cosmetics.Select(x => new Detail(g.Id, x.Id, x.Type switch
                {
                    "wall" => "墙面", "floor" => "地板", "ceiling" => "天花板",
                    "environment" => "PvP 菜单背景", "dogTag" => "PvP 狗牌", _ => x.Type
                }, x.Type == "dogTag" ? g.Name + "狗牌" : Name(x.Id), ids.Contains(x.Id)))
                    .Concat(g.Items.Select(i => new Detail(g.Id, i.TemplateId, "系统邮件", i.ItemName, ids.Contains(i.TemplateId))))
                    .ToList();
                int owned = details.Count(x => !x.CanUnlock);
                return new
                {
                    g.Id, g.Name, Details = details, Expanded = expanded.Contains(g.Id),
                    Selected = editor.Selected.Contains(g.Id),
                    Image = g.AchievementIcon,
                    State = $"奖励 {owned} / {details.Count}" + (g.Current ? " · 当前结局" : "") +
                        (g.Achieved ? " · 已达成结局" : ""),
                    Background = "PvP 背景 · " + Name(g.Cosmetics.Single(x => x.Type == "environment").Id)
                        + "　PvP 狗牌 · " + g.Name,
                    Items = "装修 3 项　" + string.Join("、", g.Items.Select(i => i.ItemName)),
                    CanUnlock = owned < details.Count,
                    Action = owned < details.Count ? "解锁此组" : "已集齐"
                };
            }).ToList();
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            Repair.IsEnabled = editor.Selected.Count > 0;
            Summary.Text = $"共 {editor.Groups.Count} 组　已勾选 {editor.Selected.Count} 组";
        }

        private void Selection_Click(object sender, RoutedEventArgs e)
        {
            if (editor == null || sender is not CheckBox { Tag: string id } box) return;
            if (box.IsChecked == true) editor.Selected.Add(id);
            else editor.Selected.Remove(id);
            UpdateSelection();
        }

        private void ExpandGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Expander { Tag: string id }) expanded.Add(id);
        }

        private void CollapseGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Expander { Tag: string id }) expanded.Remove(id);
        }

        private void UnlockOne_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: Detail detail }) Apply(() => editor.UnlockReward(detail.GroupId, detail.Id));
        }

        private void UnlockGroup_Click(object sender, RoutedEventArgs e) => Apply(() => editor.Unlock((string)((Button)sender).Tag));
        private void UnlockAll_Click(object sender, RoutedEventArgs e) => Apply(() => editor.UnlockAll());
        private void Repair_Click(object sender, RoutedEventArgs e) => Apply(() => editor.Repair());

        private void Apply(Func<RewardPlan> action)
        {
            if (editor == null) return;
            try
            {
                var result = action();
                ShowRewards();
                Status.Text = result.Unlocks.Count + result.Mail.Count == 0 ? "已检查，所选结局没有缺失的奖励。" :
                    $"新增外观 {result.Unlocks.Count} 项、待发物品 {result.Mail.Count} 件。点击「保存存档」写入。";
            }
            catch (Exception ex) { Status.Text = $"无法发放结局奖励。{ex.Message}"; }
        }
    }
}
