using SPT_AKI_Profile_Editor.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ItemTuner
{
    public partial class TunerPanel
    {
        private sealed record FilterCandidate(string Id, string Label);

        private void RenderContainerFilters(ItemEntry e)
        {
            if (e.IsModItem || !e.HasGrids) return;
            var status = _game.GetContainerFilterStatus(e.Id);
            if (status == null) return;

            var card = new Border
            {
                Margin = new Thickness(0, 8, 0, 8),
                Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)TryFindResource("MahApps.Brushes.Gray7") ?? Brushes.Gray
            };
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = "容器放入限制（仅针对当前选中容器自定义）", FontWeight = FontWeights.SemiBold, FontSize = 13 });
            box.Children.Add(new TextBlock { Text = status.Summary, FontSize = 12, Opacity = 0.82, Margin = new Thickness(0, 4, 0, 8), TextWrapping = TextWrapping.Wrap });

            bool canWrite = _game.ChecksumValid;
            var btnRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            var clearBtn = new Button { Content = "解除此容器全部放入限制", Style = (Style)TryFindResource("Action"), IsEnabled = canWrite && !status.IsUnrestricted };
            clearBtn.Click += async (_, _) => await RunFilterWriteAsync(
                () => _game.ClearContainerFilters(e.Id, out string err) ? null : err,
                () => $"已解除「{e.DisplayName}」的全部放入限制，重启服务端后可放入任意物品。");
            var restoreBtn = new Button { Content = "还原此容器原始限制", Style = (Style)TryFindResource("Action"), IsEnabled = canWrite && status.HasBaseline };
            restoreBtn.Click += async (_, _) => await RunFilterWriteAsync(
                () => _game.RestoreContainerFilters(e.Id, out string err) ? null : err,
                () => $"已还原「{e.DisplayName}」的原始放入限制（已改的内部格子大小不受影响）。");
            btnRow.Children.Add(clearBtn);
            btnRow.Children.Add(restoreBtn);
            box.Children.Add(btnRow);

            BuildCustomAllowRow(box, e, canWrite && !status.IsUnrestricted);
            card.Child = box;
            DetailPanel.Children.Add(card);
        }

        private void BuildCustomAllowRow(StackPanel box, ItemEntry container, bool enabled)
        {
            box.Children.Add(new TextBlock
            {
                Text = "精细放行：仅允许某件原本装不进去的物品放入当前容器（保留其余原版规则）",
                FontSize = 11,
                Opacity = 0.72,
                Margin = new Thickness(0, 0, 0, 5),
                TextWrapping = TextWrapping.Wrap
            });
            var row = new WrapPanel { IsEnabled = enabled };
            var queryBox = new TextBox { Width = 165, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 6, 4) };
            MahApps.Metro.Controls.TextBoxHelper.SetWatermark(queryBox, "搜索物品名或粘贴 ID");
            var pickBox = new ComboBox { Width = 230, Height = 30, DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 6, 4) };
            var allowBtn = new Button { Content = "放行此物品", Style = (Style)TryFindResource("Action"), Margin = new Thickness(0, 0, 0, 4) };

            void RefreshCandidates()
            {
                string q = queryBox.Text.Trim();
                var db = AppData.ServerDatabase?.ItemsDB;
                var list = new List<FilterCandidate>();
                if (db != null)
                {
                    foreach (var it in db.Values)
                    {
                        if (it == null || it.Type != "Item" || string.IsNullOrEmpty(it.Id)) continue;
                        string name = string.IsNullOrWhiteSpace(it.LocalizedName) ? it.Id : it.LocalizedName;
                        if (q.Length == 0 || name.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || it.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(new FilterCandidate(it.Id, $"{name} ({it.Id})"));
                            if (list.Count >= 40) break;
                        }
                    }
                }
                if (list.Count == 0 && q.Length == 24)
                    list.Add(new FilterCandidate(q, q));
                pickBox.ItemsSource = list;
                if (list.Count > 0) pickBox.SelectedIndex = 0;
            }

            queryBox.TextChanged += (_, _) => RefreshCandidates();
            allowBtn.Click += async (_, _) =>
            {
                string targetId = (pickBox.SelectedItem as FilterCandidate)?.Id ?? queryBox.Text.Trim();
                string targetLabel = (pickBox.SelectedItem as FilterCandidate)?.Label ?? targetId;
                await RunFilterWriteAsync(
                    () => _game.AllowItemInContainer(container.Id, targetId, out string err) ? null : err,
                    () => $"已允许「{targetLabel}」放入「{container.DisplayName}」，重启服务端后生效。");
            };
            row.Children.Add(queryBox);
            row.Children.Add(pickBox);
            row.Children.Add(allowBtn);
            box.Children.Add(row);
        }

        private async Task RunFilterWriteAsync(Func<string> action, Func<string> successMsg)
        {
            if (IsWriting || _loading) return;
            IsWriting = true;
            var host = Window.GetWindow(this) is SPT_AKI_Profile_Editor.MainWindow w ? w.Pages : null;
            if (host != null) host.IsEnabled = false;
            try
            {
                string err = await Task.Run(action);
                if (err != null) { StatusWarn("操作失败：" + err); return; }
                await Task.Run(AppData.RefreshItemTemplates);
                RenderDetail();
                Status(successMsg());
            }
            catch (Exception ex) { StatusWarn("操作失败：" + ex.Message); }
            finally
            {
                IsWriting = false;
                if (host != null) host.IsEnabled = true;
            }
        }

        private void RenderStimulatorBuffs(ItemEntry e)
        {
            if (string.IsNullOrWhiteSpace(e.StimulatorBuffKey)) return;
            var rows = _game.LoadStimulatorBuffs(e.StimulatorBuffKey, out bool hasBaseline);
            if (rows == null || rows.Count == 0) return;

            var card = new Border
            {
                Margin = new Thickness(0, 8, 0, 8),
                Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)TryFindResource("MahApps.Brushes.Gray7") ?? Brushes.Gray
            };
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = $"针剂 / 药效详细参数 ({e.StimulatorBuffKey})", FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });

            var dg = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                ItemsSource = rows,
                RowHeight = 28,
                Margin = new Thickness(0, 0, 0, 8)
            };
            dg.Columns.Add(new DataGridTextColumn { Header = "药效项", Binding = new System.Windows.Data.Binding("DisplayEffect"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            dg.Columns.Add(new DataGridTextColumn { Header = "数值", Binding = new System.Windows.Data.Binding("Value") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, Width = 72 });
            dg.Columns.Add(new DataGridTextColumn { Header = "持续(秒)", Binding = new System.Windows.Data.Binding("Duration") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, Width = 78 });
            dg.Columns.Add(new DataGridTextColumn { Header = "延迟(秒)", Binding = new System.Windows.Data.Binding("Delay") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, Width = 74 });
            dg.Columns.Add(new DataGridTextColumn { Header = "概率(0~1)", Binding = new System.Windows.Data.Binding("Chance") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged }, Width = 78 });
            box.Children.Add(dg);

            var btnRow = new WrapPanel();
            var saveBtn = new Button { Content = "应用药效到服务端", Style = (Style)TryFindResource("PrimaryButton"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsEnabled = _game.ChecksumValid };
            saveBtn.Click += async (_, _) =>
            {
                dg.CommitEdit(DataGridEditingUnit.Row, true);
                await RunFilterWriteAsync(
                    () => _game.ApplyStimulatorBuffs(e.StimulatorBuffKey, rows, out string err) ? null : err,
                    () => $"已更新「{e.DisplayName}」的药效参数并同步 checks.dat，重启服务端后生效。");
            };
            var clearNegBtn = new Button { Content = "清零负面效果", Style = (Style)TryFindResource("Action"), IsEnabled = _game.ChecksumValid };
            clearNegBtn.Click += (_, _) =>
            {
                foreach (var r in rows)
                {
                    if (r.Value < 0 || r.BuffType is "HandsTremor" or "QuantumTunnelling" or "Contusion" or "Pain" or "UnknownToxin")
                    { r.Value = 0; r.Duration = 0; r.Chance = 0; }
                }
                dg.Items.Refresh();
                Status("已将负面副作用数值与持续时间清零，点击「应用药效到服务端」保存。");
            };
            var restoreBtn = new Button { Content = "还原原始药效", Style = (Style)TryFindResource("Action"), IsEnabled = _game.ChecksumValid && hasBaseline };
            restoreBtn.Click += async (_, _) => await RunFilterWriteAsync(
                () => _game.RestoreStimulatorBuffs(e.StimulatorBuffKey, out string err) ? null : err,
                () => $"已还原「{e.DisplayName}」的原始药效参数。");

            btnRow.Children.Add(saveBtn);
            btnRow.Children.Add(clearNegBtn);
            btnRow.Children.Add(restoreBtn);
            box.Children.Add(btnRow);
            card.Child = box;
            DetailPanel.Children.Add(card);
        }
    }
}
