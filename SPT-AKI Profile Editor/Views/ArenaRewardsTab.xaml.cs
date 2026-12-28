using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class ArenaRewardsTab : UserControl
    {
        private ArenaRewardEditor editor;
        private ArenaReward[] entries = [];
        private ArenaRewardGroup Group => (ArenaRewardGroup)Scope.SelectedValue;

        public ArenaRewardsTab()
        {
            InitializeComponent();
            Scope.ItemsSource = new Dictionary<ArenaRewardGroup, string>
            {
                [ArenaRewardGroup.BattlePass] = "通行证奖励",
                [ArenaRewardGroup.ExtraClothing] = "扩展服装"
            };
            Scope.SelectedValue = ArenaRewardGroup.BattlePass;
            RewardTabEvents.Bind(this, Refresh, () => editor = null, () => { if (editor != null) RefreshRows(); });
        }

        private void Refresh()
        {
            editor = null;
            UnlockAll.IsEnabled = false;
            Cards.ItemsSource = null;
            Hint.Text = Summary.Text = Status.Text = "";
            Empty.Visibility = Visibility.Collapsed;
            try
            {
                if (AppData.Profile.IsProfileEmpty) return;
                editor = new ArenaRewardEditor(AppData.Profile, ServerInstallation.Current(), AppData.ServerDatabase);
                UpdateScope();
            }
            catch (Exception ex) { Status.Text = $"无法加载 Arena 奖励。{ex.Message}"; }
        }

        private void ScopeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (editor != null) UpdateScope();
        }

        private void UpdateScope()
        {
            entries = editor.Entries.Where(x => x.Group == Group).ToArray();
            Category.ItemsSource = entries.Select(x => x.Category).Distinct().Prepend("全部类别").ToArray();
            Category.SelectedIndex = 0;
            Search.Clear();
            OnlyMissing.IsChecked = false;
            bool extras = Group == ArenaRewardGroup.ExtraClothing;
            UnlockAll.Content = extras ? "解锁全部扩展服装" : "一键全部解锁";
            Hint.Text = extras ? "这些服装有本地模型和服务端换装支持，尚未逐件在客户端试穿。全选仅处理扩展服装，穿戴受阵营限制。"
                : "只发放通行证中的 Arena 外观与武器，不消耗文件、不改变通行证进度。扩展服装单独解锁。";
            Status.Text = "全部解锁覆盖当前分组的所有类别。已有授权、库存物品、待领和待发邮件会跳过。";
            Scroller.ScrollToTop();
            RefreshRows();
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            Scroller.ScrollToTop();
            RefreshRows();
        }

        private void RefreshRows()
        {
            string query = Search.Text.Trim();
            bool Matches(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
            var owned = editor.Owned();
            var rows = entries.Where(x => Category.SelectedIndex <= 0 || x.Category == (string)Category.SelectedItem)
                .Where(x => Matches(x.Name) || Matches(x.Side) || Matches(x.Id))
                .Where(x => OnlyMissing.IsChecked != true || !owned.Contains(x.Id))
                .Select(x => new
                {
                    Entry = x, x.Image, Fallback = x.Image == null ? Visibility.Visible : Visibility.Collapsed,
                    Labels = x.Category + " · " + x.Side + (x.Page.HasValue ? $" · 第 {x.Page} 页" : ""),
                    Available = !owned.Contains(x.Id),
                    Action = owned.Contains(x.Id) ? (x.Item == null ? "已解锁" : "已有或已发") :
                        x.Item == null ? "解锁" : "加入邮件"
                }).ToArray();
            Cards.ItemsSource = rows;
            int count = entries.Count(x => owned.Contains(x.Id));
            Summary.Text = $"已拥有或待领 {count} / {entries.Length}　显示 {rows.Length} 项";
            UnlockAll.IsEnabled = count < entries.Length;
            Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UnlockOne_Click(object sender, RoutedEventArgs e) => Apply((string)((Button)sender).Tag);
        private void UnlockAll_Click(object sender, RoutedEventArgs e) => Apply(null);

        private void Apply(string id)
        {
            if (editor == null) return;
            try
            {
                var plan = id == null ? editor.UnlockAll(Group) : editor.Unlock(id);
                RefreshRows();
                Status.Text = $"新增外观 {plan.Unlocks.Count} 项、待发物品 {plan.Mail.Count} 件。点击「保存存档」写入。";
            }
            catch (Exception ex) { Status.Text = $"无法发放 Arena 奖励。{ex.Message}"; }
        }
    }
}
