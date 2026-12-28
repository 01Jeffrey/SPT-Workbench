using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class HideoutCustomizationTab : UserControl
    {
        private HideoutCustomizationCatalog catalog;
        private Character character;
        private string[] visibleIds = [];

        public HideoutCustomizationTab()
        {
            InitializeComponent();
            RewardTabEvents.Bind(this, LoadCatalog, () => catalog = null);
        }

        private void LoadCatalog()
        {
            catalog = null;
            Options.ItemsSource = null;
            Summary.Text = "";
            Empty.Visibility = Visibility.Collapsed;
            UnlockAll.IsEnabled = UnlockFiltered.IsEnabled = false;
            try
            {
                var profile = AppData.Profile;
                if (profile.IsProfileEmpty || profile.CustomisationUnlocks == null)
                {
                    Status.Text = "请先载入包含外观数据的角色存档。";
                    return;
                }
                profile.Rewards.EnsureCurrent();
                character = profile.Characters.Pmc;
                var data = new HideoutCustomizationCatalog(ServerInstallation.Current(), AppData.ServerDatabase);
                Category.ItemsSource = data.Options.Select(o => o.Category).Distinct().Prepend("全部分类").ToArray();
                Category.SelectedIndex = 0;
                Search.Clear();
                OnlyMissing.IsChecked = false;
                OnlyPreviews.IsChecked = false;
                catalog = data;
                Status.Text = "解锁只添加外观记录，不更换当前布置。部分选项也可通过等级、设施或任务开放。";
                RefreshRows();
            }
            catch (Exception ex) { Status.Text = $"无法加载藏身处外观。{ex.Message}"; }
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (catalog == null) return;
            Scroller.ScrollToTop();
            RefreshRows();
        }

        private void RefreshRows()
        {
            var owned = AppData.Profile.CustomisationUnlocks.Select(x => x.Id).ToHashSet();
            string Access(HideoutOption option) => option.IncludedBy ?? (owned.Contains(option.Id) ? "已解锁" : null);
            string query = Search.Text.Trim();
            bool Matches(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            bool filtered = Category.SelectedIndex > 0 || query.Length > 0 || OnlyMissing.IsChecked == true || OnlyPreviews.IsChecked == true;
            var rows = catalog.Options
                .Where(o => Category.SelectedIndex <= 0 || o.Category == (string)Category.SelectedItem)
                .Where(o => Matches(o.Name) || Matches(o.SystemName) || Matches(o.Id))
                .Where(o => OnlyMissing.IsChecked != true || Access(o) == null)
                .Where(o => OnlyPreviews.IsChecked != true || o.Preview != null)
                .Select(o => new
                {
                    Option = o,
                    HasPreview = o.Preview != null,
                    NoPreview = o.Preview == null ? Visibility.Visible : Visibility.Collapsed,
                    Subtitle = o.SystemName + (o.Hidden ? "  ·  默认隐藏" : ""),
                    Access = Access(o),
                    Equipped = character.Hideout?.Customization?.ContainsValue(o.Id) == true ? "使用中" : "",
                    ButtonVisibility = Access(o) == null ? Visibility.Visible : Visibility.Collapsed
                }).ToArray();
            Options.ItemsSource = rows;
            Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            visibleIds = rows.Where(r => r.Access == null).Select(r => r.Option.Id).ToArray();
            int missing = catalog.Options.Count(o => Access(o) == null);
            Summary.Text = $"共 {catalog.Options.Count} 项　可解锁 {missing} 项" +
                (filtered ? $"　筛选出 {rows.Length} 项" : "");
            UnlockFiltered.IsEnabled = filtered && visibleIds.Length > 0;
            UnlockAll.IsEnabled = missing > 0;
        }

        private void UnlockOne_Click(object sender, RoutedEventArgs e) => Unlock([(string)((Button)sender).Tag]);
        private void UnlockFiltered_Click(object sender, RoutedEventArgs e) => Unlock(visibleIds);
        private void UnlockAll_Click(object sender, RoutedEventArgs e) => Unlock(null);

        private void Unlock(IEnumerable<string> ids)
        {
            if (catalog == null || character != AppData.Profile.Characters.Pmc) return;
            int added = catalog.Unlock(AppData.Profile, ids);
            RefreshRows();
            Status.Text = added == 0 ? "没有需要添加的外观。" : $"已添加 {added} 项外观，点击「保存存档」写入。当前布置保持不变。";
        }
    }
}
