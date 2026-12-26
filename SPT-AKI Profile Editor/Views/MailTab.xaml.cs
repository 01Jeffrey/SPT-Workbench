using SPT_AKI_Profile_Editor.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class MailTab : UserControl
    {
        private sealed record MailCatalogItem(string Id, string Name, int MaxStack)
        {
            public string SubTitle => $"{Id} · 最大堆叠 {MaxStack}";
        }

        private sealed record MailSenderOption(string Id, string Label, int DialogueType);

        private static readonly MailSenderOption[] Senders =
        [
            new(PendingMailItem.SystemSenderId, "系统消息 (System)", 7),
            new("54cb50c76803fa8b248b4571", "普拉波尔 (Prapor)", 2),
            new("54cb57776803fa99248b456e", "治疗师 (Therapist)", 2),
            new("58330581ace78e27b8b10cee", "斯基尔 (Skier)", 2),
            new("5935c25fb3acc3127c3d8cd9", "维和人员 (Peacekeeper)", 2),
            new("5a7c2eca46aef81a7ca2145d", "机械师 (Mechanic)", 2),
            new("5ac3b934156ae10c4430e83c", "拉格曼 (Ragman)", 2),
            new("5c0647fdd443bc2504c2d371", "耶格 (Jaeger)", 2)
        ];

        private List<MailCatalogItem> catalog = [];
        private object loadedDbRef;
        private bool subscribed;

        public MailTab()
        {
            InitializeComponent();
            SenderBox.ItemsSource = Senders;
            SenderBox.SelectedIndex = 0;
        }

        private void MailTab_Loaded(object sender, RoutedEventArgs e)
        {
            if (!subscribed)
            {
                subscribed = true;
                AppData.Profile.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(Core.ProfileClasses.Profile.PendingMails))
                        Dispatcher.InvokeAsync(RefreshQueue);
                };
            }
            RefreshQueue();
            var db = AppData.ServerDatabase?.ItemsDB;
            if (db == null || ReferenceEquals(loadedDbRef, db))
                return;
            loadedDbRef = db;
            var banned = AppData.AppSettings?.BannedItems ?? [];
            catalog = db.Values
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Id) && x.Type == "Item"
                    && x.Properties != null && !banned.Contains(x.Id) && !x.Properties.QuestItem
                    && !(x.LocalizedName?.StartsWith("!!!DO NOT USE", StringComparison.OrdinalIgnoreCase) ?? false))
                .Select(x => new MailCatalogItem(
                    x.Id,
                    string.IsNullOrWhiteSpace(x.LocalizedName) ? x.Id : x.LocalizedName,
                    Math.Max(1, x.Properties.StackMaxSize)))
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            ApplyFilter();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            string q = SearchBox.Text?.Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? catalog
                : catalog.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || x.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            ItemsList.ItemsSource = filtered;
            ItemCountText.Text = $"显示 {filtered.Count} / 共 {catalog.Count} 项物品";
        }

        private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ItemsList.SelectedItem is MailCatalogItem item)
            {
                SelectedItemText.Text = $"{item.Name} ({item.Id})";
                QueueButton.IsEnabled = true;
            }
            else
            {
                SelectedItemText.Text = "请先在左侧选择一件物品";
                QueueButton.IsEnabled = false;
            }
        }

        private void QueueMail_Click(object sender, RoutedEventArgs e)
        {
            if (ItemsList.SelectedItem is not MailCatalogItem item) return;
            if (!int.TryParse(CountBox.Text?.Trim(), out int count) || count < 1)
            {
                MailStatusText.Text = "发送数量必须是大于 0 的整数。";
                return;
            }
            int stacks = (int)(((long)count + item.MaxStack - 1) / item.MaxStack);
            if (stacks > 5000)
            {
                MailStatusText.Text = $"单封邮件最多拆分为 5000 堆（当前需 {stacks} 堆，建议先改大该物品最大堆叠数或分批发送）。";
                return;
            }
            if (!int.TryParse(DaysBox.Text?.Trim(), out int days) || days < 1)
            {
                MailStatusText.Text = "保管天数必须是大于 0 的整数。";
                return;
            }
            var senderOpt = SenderBox.SelectedItem as MailSenderOption ?? Senders[0];
            AppData.Profile.PendingMails.Add(new PendingMailItem
            {
                TemplateId = item.Id,
                ItemName = item.Name,
                Count = count,
                FoundInRaid = FirCheck.IsChecked == true,
                SenderId = senderOpt.Id,
                SenderName = senderOpt.Label,
                DialogueType = senderOpt.DialogueType,
                MessageText = MessageBox.Text?.Trim(),
                StorageDays = days
            });
            RefreshQueue();
            MailStatusText.Text = $"已加入队列（共拆分为 {stacks} 堆），点下方「保存存档」写入。";
        }

        private void RemoveQueued_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PendingMailItem item)
            {
                AppData.Profile.PendingMails.Remove(item);
                RefreshQueue();
            }
        }

        private void ClearQueue_Click(object sender, RoutedEventArgs e)
        {
            AppData.Profile.PendingMails.Clear();
            RefreshQueue();
            MailStatusText.Text = "已清空待发邮件队列。";
        }

        private void RefreshQueue()
        {
            QueueList.ItemsSource = null;
            QueueList.ItemsSource = AppData.Profile.PendingMails;
        }
    }
}
