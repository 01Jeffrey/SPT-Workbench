using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class AchievementsTab : UserControl
    {
        private AchievementEditor editor;
        private readonly Dictionary<string, BitmapImage> icons = [];

        public AchievementsTab()
        {
            InitializeComponent();
            RewardTabEvents.Bind(this, Refresh, () => editor = null, ShowRepairPreview);
        }

        private void Refresh()
        {
            editor = null;
            Achievements.ItemsSource = null;
            Summary.Text = ResultCount.Text = Status.Text = "";
            UnlockAll.IsEnabled = Repair.IsEnabled = false;
            Empty.Visibility = Visibility.Collapsed;
            PrestigeOptions.Visibility = Visibility.Collapsed;
            SkipFuturePrestige.IsChecked = true;
            Progress.Value = 0;
            try
            {
                if (AppData.Profile.IsProfileEmpty) return;
                editor = new AchievementEditor(AppData.Profile, ServerInstallation.Current(), AppData.ServerDatabase);
                RefreshRows();
                ShowRepairPreview();
            }
            catch (Exception ex) { Status.Text = $"无法读取成就。{ex.Message}"; }
        }

        private void ShowRepairPreview()
        {
            if (editor == null) return;
            var missing = editor.PreviewRepair();
            Status.Text = missing.RewardCount == 0
                ? "解锁时同步添加对应奖励，不改变实际转生等级。批量操作覆盖所有筛选分类。"
                : $"已解锁成就中有 {missing.RewardCount} 项奖励可补齐。物品将加入待发邮件。";
        }

        private BitmapImage Icon(string path)
        {
            if (icons.TryGetValue(path, out var image)) return image;
            if (!File.Exists(path)) return null;
            try
            {
                using var stream = File.OpenRead(path);
                image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 92;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return icons[path] = image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException)
            {
                return null;
            }
        }

        private static string Labels(AchievementEntry entry)
        {
            string side = entry.Side switch { "Savage" => "Scav", "Pmc" => "PMC", _ => "通用" };
            string rarity = entry.Rarity switch
            {
                "Legendary" => "传奇", "Rare" => "稀有", "Common" => "普通", "Seasonal" => "赛季", _ => entry.Rarity
            };
            return $"{side} · {rarity}" + (entry.Hidden ? " · 隐藏" : "");
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            Scroller.ScrollToTop();
            RefreshRows();
        }

        private void PrestigeOptionChanged(object sender, RoutedEventArgs e)
        {
            if (editor != null) UpdateBulkOptions();
        }

        private void UpdateBulkOptions()
        {
            var locked = editor.Entries.Where(x => !editor.IsUnlocked(x)).ToList();
            int future = locked.Count(editor.IsFuturePrestige);
            bool skip = SkipFuturePrestige.IsChecked == true;
            PrestigeOptions.Visibility = future > 0 ? Visibility.Visible : Visibility.Collapsed;
            UnlockAll.IsEnabled = locked.Count > (skip ? future : 0);
            if (future == 0) return;
            if (skip)
            {
                PrestigeWarning.Text = $"将保留 {future} 项供后续转生解锁。单独提前解锁会影响对应等级的 TC 币和魅力。";
                return;
            }

            PrestigeWarning.Text = $"将包含 {future} 项尚未达到的转生成就。后续升到这些等级将不再追加 TC 币和魅力。";
            try
            {
                var prestige = AppData.Profile.OpenPrestige();
                var plan = prestige.Preview(prestige.Tiers.Length);
                if (plan.Coins > 0 || plan.Charisma > 0)
                    PrestigeWarning.Text += $"按当前存档估算，先升至满转可获得 {plan.Coins} TC 币和 {plan.Charisma:0.##} 魅力点。";
            }
            catch (Exception ex)
            {
                PrestigeWarning.Text += $"无法估算转生奖励。{ex.Message}";
            }
        }

        private void RefreshRows()
        {
            string query = Search.Text.Trim();
            bool Matches(string s) => s.Contains(query, StringComparison.OrdinalIgnoreCase);
            bool Include(AchievementEntry entry) => Filter.SelectedIndex switch
            {
                1 => !editor.IsUnlocked(entry),
                2 => editor.IsUnlocked(entry),
                3 => entry.Rewards.Count > 0,
                4 => entry.Hidden,
                5 => entry.Side == "Savage",
                6 => editor.GrantsArenaClothing(entry),
                _ => true
            };
            int completed = editor.Entries.Count(editor.IsUnlocked);
            int count = editor.Entries.Count;
            Summary.Text = $"已解锁 {completed} / {count}";
            Progress.Maximum = count;
            Progress.Value = completed;
            UpdateBulkOptions();
            Repair.IsEnabled = completed > 0;
            var rows = editor.Entries.Where(Include)
                .Where(x => Matches(x.Name) || Matches(x.Description) || Matches(x.RewardText) || Matches(x.Id))
                .Select(x => new
                {
                    Entry = x, Icon = Icon(x.Icon), Labels = Labels(x),
                    ButtonVisibility = editor.IsUnlocked(x) ? Visibility.Collapsed : Visibility.Visible,
                    CompletedVisibility = editor.IsUnlocked(x) ? Visibility.Visible : Visibility.Collapsed,
                    RewardVisibility = x.Rewards.Count > 0 ? Visibility.Visible : Visibility.Collapsed
                }).ToList();
            Achievements.ItemsSource = rows;
            ResultCount.Text = $"显示 {rows.Count} 项";
            Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UnlockOne_Click(object sender, RoutedEventArgs e) => Apply(() => editor.Unlock((string)((Button)sender).Tag));
        private void UnlockAll_Click(object sender, RoutedEventArgs e) =>
            Apply(() => editor.UnlockAll(skipFuturePrestige: SkipFuturePrestige.IsChecked == true));
        private void Repair_Click(object sender, RoutedEventArgs e) => Apply(() => editor.Repair());

        private void Apply(Func<AchievementPlan> action)
        {
            if (editor == null) return;
            try
            {
                var result = action();
                RefreshRows();
                var parts = new List<string>();
                if (result.NewAchievements.Count > 0) parts.Add($"成就 {result.NewAchievements.Count} 项");
                if (result.Unlocks.Count > 0) parts.Add($"外观 {result.Unlocks.Count} 项");
                if (result.Recipes.Count > 0) parts.Add($"配方 {result.Recipes.Count} 项");
                if (result.Mail.Count > 0) parts.Add($"待发物品 {result.Mail.Count} 件");
                Status.Text = parts.Count == 0 ? "已检查，没有缺失的可发放奖励。" :
                    $"已添加{string.Join("、", parts)}。点击「保存存档」写入。";
                if (result.Unsupported > 0) Status.Text += $" 已跳过 {result.Unsupported} 项无法匹配的奖励。";
            }
            catch (Exception ex) { Status.Text = $"无法应用成就。{ex.Message}"; }
        }
    }
}
