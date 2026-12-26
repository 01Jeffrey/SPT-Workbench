using SPT_AKI_Profile_Editor.Core;
using TarkovItem = SPT_AKI_Profile_Editor.Core.ServerClasses.TarkovItem;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ItemTuner
{
    public partial class TunerPanel : UserControl
    {
        private GameData _game;
        private List<ItemEntry> _all = [];
        private ItemEntry _current;
        private readonly Dictionary<string, TextBox> _editors = [];
        private HashSet<string> _owned = [];
        private bool _suppressEvents = true;
        private bool _loading;
        internal bool IsWriting { get; private set; }
        private string _requested;

        private static readonly string[] ArmorRoles = ["护甲：全部", Fields.RoleCarrier, Fields.RoleLiner, Fields.RolePlate, Fields.RoleMisc];
        private static readonly string[] ContainerRoles = ["容器：全部", Fields.ContainerStash, Fields.ContainerBackpack, Fields.ContainerCase, Fields.ContainerRig, Fields.ContainerSecurePocket, Fields.ContainerOther];

        public TunerPanel()
        {
            InitializeComponent();
            FamilyBox.ItemsSource = new[] { "全部分类", Fields.FamilyContainer, Fields.FamilyMedical, Fields.FamilyWeapon, Fields.FamilyAmmo, Fields.FamilyArmor, Fields.FamilyMod, Fields.FamilyOther };
            RoleBox.ItemsSource = ArmorRoles;
            FamilyBox.SelectedIndex = RoleBox.SelectedIndex = 0;
            RoleBox.IsEnabled = false;
            _suppressEvents = false;
            Loaded += async (_, _) => await LoadAsync();
            AppData.Profile.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppData.Profile.Characters))
                    Dispatcher.InvokeAsync(async () => { if (IsLoaded) await LoadAsync(); });
            };
        }

        public void SelectTemplate(string id)
        {
            if (IsWriting || (id != _current?.Id && !ConfirmDiscard())) return;
            _requested = id;
            if (IsLoaded && !_loading) _ = LoadAsync();
        }

        private async Task LoadAsync(bool force = false)
        {
            if (_loading || IsWriting) return;
            _loading = true;
            ReloadButton.IsEnabled = false;
            try
            {
                string runtime = ServerInstallation.Current();
                if (force || !string.Equals(_game?.Runtime, runtime, StringComparison.OrdinalIgnoreCase))
                {
                    Workspace.IsEnabled = BackupButton.IsEnabled = false;
                    Status("正在读取物品库和模组…");
                    PathLabel.Text = runtime;
                    _game = null;
                    _all.Clear();
                    _current = null;
                    _history.Clear();
                    UpdateBackButton();
                    _suppressEvents = true;
                    ItemList.ItemsSource = null;
                    _suppressEvents = false;
                    RenderDetail();
                    var fresh = new GameData();
                    string failure = null;
                    if (!await Task.Run(() => fresh.Load(runtime, out failure)))
                        throw new InvalidOperationException(failure);
                    if (runtime != ServerInstallation.Current())
                        throw new InvalidOperationException("目录已更换，请重新载入。");
                    _game = fresh;
                    _all = fresh.Items.Values.OrderBy(x => string.IsNullOrEmpty(x.Name) ? x.TemplateName : x.Name).ToList();
                    PathLabel.Text = fresh.ItemsPath;
                    if (force) await Task.Run(AppData.RefreshItemTemplates);
                    Status($"已载入 {_all.Count:N0} 个物品，含 {fresh.LoadedModItemCount} 个模组物品。原始值以首次载入为准。");
                    if (!fresh.ChecksumValid)
                        StatusWarn("物品库校验记录缺失或不一致。官方模板仅供查看，请检查游戏文件后重新载入。");
                }

                Workspace.IsEnabled = BackupButton.IsEnabled = true;
                UpdateInventory();
                RefreshList();
                if (_requested != null)
                {
                    string id = _requested;
                    _requested = null;
                    if (_game.Items.TryGetValue(id, out var entry))
                    {
                        if (entry != _current) NavigateTo(entry);
                    }
                    else
                    {
                        _current = null;
                        SearchBox.Text = id;
                        RenderDetail();
                        StatusWarn("此模板没有可编辑的数值或未被识别。模板 ID 为 " + id);
                    }
                }
                else if (_current == null && ItemList.Items.Count > 0)
                    ItemList.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Workspace.IsEnabled = false;
                StatusWarn("加载失败，" + ex.Message);
            }
            finally
            {
                _loading = false;
                ReloadButton.IsEnabled = true;
            }
        }

        private void UpdateInventory()
        {
            var inventory = AppData.Profile.Characters?.Pmc?.Inventory;
            _owned = inventory?.Items?.Select(i => i.Tpl).ToHashSet() ?? [];
            StashButton.IsEnabled = _current != null && !_current.BuiltIn && !_current.IsModItem
                && inventory?.ContainsModdedItems == false && AppData.ServerDatabase.ItemsDB != null
                && AppData.ServerDatabase.ItemsDB.TryGetValue(_current.Id, out var template)
                && template.CanBeAddedToStash && !template.IsQuestItem && template.Properties?.StackMaxSize > 0;
            ScopeLabel.Text = _current == null ? "" : (_current.IsModItem ? _current.ModName : "官方模板")
                + (_owned.Contains(_current.Id) ? "  ·  当前角色持有" : "");
        }

        private void AddToStash_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || !StashButton.IsEnabled) return;
            try
            {
                ServerInstallation.EnsureStopped(_game.Runtime);
                var template = AppData.ServerDatabase.ItemsDB[_current.Id];
                AppData.Profile.Characters.Pmc.Inventory.AddNewItemsToStash(TarkovItem.CopyFrom(template));
                UpdateInventory();
                RefreshList();
                Status("已加入 1 件「" + template.LocalizedName + "」。请切到库存页保存存档。");
            }
            catch (Exception ex) { StatusWarn("未能加入库存，" + ex.Message); }
        }

        internal bool HasPendingInput => _current != null && _editors.Any(x =>
            !double.TryParse(x.Value.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value) || Math.Abs(_current.Values[x.Key] - value) > 1e-9);

        internal bool ConfirmDiscard()
        {
            if (!HasPendingInput)
                return true;
            return MessageBox.Show("当前物品有尚未应用的数值，确定放弃这些输入吗？", "物品数值",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private void RefreshList()
        {
            if (_game == null) return;
            string q = SearchBox.Text.Trim();
            IEnumerable<ItemEntry> src = _all;
            if (FamilyBox.SelectedIndex > 0)
                src = src.Where(x => x.Family == (string)FamilyBox.SelectedItem);
            if (RoleBox.IsEnabled && RoleBox.SelectedIndex > 0)
            {
                string role = (string)RoleBox.SelectedItem;
                string fam = FamilyBox.SelectedItem as string;
                src = fam == Fields.FamilyContainer
                    ? src.Where(x => x.ContainerRole == role)
                    : src.Where(x => x.ArmorRole == role);
            }
            if (q.Length != 0)
                src = src.Where(x => x.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                    x.TemplateName?.Contains(q, StringComparison.OrdinalIgnoreCase) == true ||
                    x.Id.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (OnlyModified.IsChecked == true) src = src.Where(x => x.Modified);
            if (OnlyOwned.IsChecked == true) src = src.Where(x => _owned.Contains(x.Id));
            var list = src.ToList();
            // Keep a draft visible even when the next search excludes it.
            bool keepDraft = HasPendingInput && !list.Contains(_current);
            if (keepDraft) list.Insert(0, _current);
            _suppressEvents = true;
            ItemList.ItemsSource = list;
            if (_current != null && list.Contains(_current))
            {
                ItemList.SelectedItem = _current;
                ItemList.ScrollIntoView(_current);
            }
            else if (_current != null)
            {
                _current = null;
                RenderDetail();
            }
            _suppressEvents = false;
            int modified = _game.ModifiedCount();
            RestoreAllButton.IsEnabled = modified > 0;
            CountLabel.Text = keepDraft
                ? $"匹配 {list.Count - 1:N0} 项，首行保留尚未应用的输入"
                : $"显示 {list.Count:N0} / {_all.Count:N0}   ·   已修改 {modified:N0}";
        }

        private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEvents || ItemList.SelectedItem == _current) return;
            if (!ConfirmDiscard())
            {
                _suppressEvents = true;
                ItemList.SelectedItem = _current;
                _suppressEvents = false;
                return;
            }
            _current = ItemList.SelectedItem as ItemEntry;
            RenderDetail();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressEvents) return;
            RefreshList();
        }

        private void FamilyBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEvents) return;
            string fam = FamilyBox.SelectedItem as string;
            _suppressEvents = true;
            if (fam == Fields.FamilyArmor)
            {
                RoleBox.ItemsSource = ArmorRoles;
                RoleBox.ToolTip = "护甲子类";
                RoleBox.IsEnabled = true;
            }
            else if (fam == Fields.FamilyContainer)
            {
                RoleBox.ItemsSource = ContainerRoles;
                RoleBox.ToolTip = "容器子类";
                RoleBox.IsEnabled = true;
            }
            else
            {
                RoleBox.IsEnabled = false;
            }
            RoleBox.SelectedIndex = 0;
            _suppressEvents = false;
            RefreshList();
        }

        private void RoleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEvents) return;
            RefreshList();
        }

        private void OnlyModified_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressEvents) return;
            RefreshList();
        }

        // ---------- 详情 ----------

        private void RenderDetail()
        {
            DetailScroll.ScrollToTop();
            UpdateInventory();
            bool canWrite = _current != null && (_current.IsModItem || _game.ChecksumValid);
            ApplyButton.IsEnabled = canWrite;
            RestoreButton.IsEnabled = canWrite && _current.Modified;
            DetailPanel.Children.Clear();
            _editors.Clear();

            if (_current == null)
            {
                DetailPanel.Children.Add(new TextBlock
                {
                    Text = "在左侧搜索并选择物品，查看原始值与当前值。",
                    Foreground = Brushes.Gray,
                    Margin = new Thickness(0, 20, 0, 0)
                });
                return;
            }

            var e = _current;

            DetailPanel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(e.Name) ? e.TemplateName : e.Name,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = e.Modified ? Brushes.IndianRed : Foreground
            });

            DetailPanel.Children.Add(new TextBlock
            {
                Text = "短名：" + (string.IsNullOrEmpty(e.ShortName) ? "—" : e.ShortName)
                     + "　　分类：" + e.Family,
                Foreground = Foreground,
                Margin = new Thickness(0, 4, 0, 0)
            });

            DetailPanel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "模板 ID  " + e.Id + "　　(内部名 " + (e.TemplateName ?? "—") + ")",
                Foreground = Foreground,
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 12)
            });

            if (e.Family == Fields.FamilyArmor)
            {
                var info = new List<string>();
                info.Add("护甲角色：" + (string.IsNullOrEmpty(e.ArmorRole) ? "—" : e.ArmorRole));
                if (e.Zones.Count > 0) info.Add("覆盖部位：" + string.Join("、", e.Zones));
                if (!string.IsNullOrEmpty(e.Material)) info.Add("护甲材质：" + e.Material);
                if (e.Owners.Count > 0) info.Add("所属装备：" + string.Join("；", e.Owners));

                foreach (var line in info)
                {
                    DetailPanel.Children.Add(new TextBlock
                    {
                        Text = line,
                        Foreground = Brushes.SteelBlue,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 2)
                    });
                }

                DetailPanel.Children.Add(new TextBlock { Text = "", Margin = new Thickness(0, 0, 0, 6) });
            }

            if (e.HasGrids)
            {
                string role = string.IsNullOrEmpty(e.ContainerRole) ? e.Family : e.ContainerRole;
                DetailPanel.Children.Add(new TextBlock
                {
                    Text = $"容器类型：{role}  ·  当前内部总空间：{e.TotalGridCells} 格（扩充安全；若需缩小请先在游戏内腾空超出物品）",
                    Foreground = Brushes.SteelBlue,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 10)
                });
            }


            var baseline = _game.BaselineOf(e.Id);

            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.5, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddCell(grid, 0, 0, "字段", true, null);
            AddCell(grid, 0, 1, "原始值", true, null);
            AddCell(grid, 0, 2, "当前值（可编辑）", true, null);
            AddCell(grid, 0, 3, "状态", true, null);

            int row = 1;
            foreach (var spec in Fields.For(e.Family))
            {
                double cur;
                if (!e.Values.TryGetValue(spec.Key, out cur)) continue;

                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                double orig = 0;
                bool hasOrig = baseline != null && baseline.TryGetValue(spec.Key, out orig);
                bool changed = hasOrig && !e.InheritedFields.Contains(spec.Key) && Math.Abs(orig - cur) > 1e-9;

                AddCell(grid, row, 0, spec.Display, false, null);
                AddCell(grid, row, 1, hasOrig ? JsonPatcher.Format(orig) : "—", false, Foreground);

                // mod 物品的嵌套字段：若 mod 文件本身覆盖了该路径则可改，否则只读（继承自模板）
                bool nestedOnMod = e.ReadOnlyFields.Contains(spec.Key);
                if (nestedOnMod)
                {
                    AddCell(grid, row, 2, JsonPatcher.Format(cur) + "（只读·来自模板）", false, Foreground);
                    AddCell(grid, row, 3, changed ? "已修改" : "", false, changed ? Brushes.OrangeRed : Brushes.Gray);
                    row++;
                    continue;
                }

                var tb = new TextBox
                {
                    Tag = spec.Key,
                    ToolTip = spec.Key,
                    Text = JsonPatcher.Format(cur),
                    Margin = new Thickness(0, 3, 10, 3),
                    Padding = new Thickness(4, 2, 4, 2),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    MinWidth = 60,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                Grid.SetRow(tb, row);
                Grid.SetColumn(tb, 2);
                grid.Children.Add(tb);
                _editors[spec.Key] = tb;

                AddCell(grid, row, 3, changed ? "已修改" : e.InheritedFields.Contains(spec.Key) ? "继承" : "",
                    false, changed ? Brushes.OrangeRed : Brushes.Gray);

                row++;
            }

            DetailPanel.Children.Add(grid);
            RenderContainerFilters(e);
            RenderStimulatorBuffs(e);
            RenderSlots(e);

            DetailPanel.Children.Add(new TextBlock
            {
                Text = "原始值以首次载入为准。每次写入前自动备份，可在右上角打开备份目录。",
                Foreground = Foreground,
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        private void AddCell(Grid grid, int row, int col, string text, bool header, Brush foreground)
        {
            var tb = new TextBlock
            {
                Text = text ?? "",
                Margin = new Thickness(0, 4, 8, 4),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = header ? FontWeights.Bold : FontWeights.Normal,
                Foreground = foreground ?? Foreground,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        // ---------- 操作 ----------

        private async void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            var edits = new Dictionary<string, double>();
            foreach (var (key, box) in _editors)
            {
                if (!double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
                    || !double.IsFinite(val))
                {
                    StatusWarn("请输入有效数字，字段为 " + SpecDisplay(_current.Family, key));
                    box.Focus();
                    return;
                }
                if (Math.Abs(_current.Values[key] - val) > 1e-9) edits[key] = val;
            }
            if (edits.Count == 0) { Status("没有需要应用的改动。"); return; }

            var item = _current;
            await WriteAsync(() =>
            {
                string error;
                if (item.IsModItem) _game.ApplyModItem(item.Id, edits, out error);
                else _game.ApplyToFile(item.Id, edits, out error);
                return (error == null ? 1 : 0, error, $"已应用 {edits.Count} 项修改。重启服务端后生效。");
            });
        }

        private async void RestoreOne_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || !ConfirmDiscard()) return;
            var item = _current;
            await WriteAsync(() =>
            {
                _game.RestoreItem(item.Id, out var error);
                return (error == null ? 1 : 0, error, "已还原「" + item.DisplayName + "」。");
            });
        }

        private async void RestoreAll_Click(object sender, RoutedEventArgs e)
        {
            int n = _game.ModifiedCount();
            if (n == 0 || !ConfirmDiscard()) return;
            if (MessageBox.Show($"将把所有 {n} 个已修改模板还原为首次载入时的数值，包括筛选结果之外的物品。是否继续？",
                "全部还原", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await WriteAsync(() =>
            {
                int done = _game.RestoreAll(out var error);
                return (done, error, $"已还原 {done} 个物品。");
            }, batch: true);
        }

        private async Task WriteAsync(Func<(int Done, string Error, string Message)> action, bool batch = false)
        {
            if (IsWriting || _loading) return;
            var main = Window.GetWindow(this) as SPT_AKI_Profile_Editor.MainWindow;
            IsWriting = true;
            if (main != null) main.Pages.IsEnabled = false;
            Status("正在备份并写入，请稍候…");
            try
            {
                var previousText = _game.Text;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                var result = await Task.Run(action);
                if (result.Done > 0)
                {
                    if (!ReferenceEquals(previousText, _game.Text))
                        SynchronizeInventory(batch ? _all : [_current]);
                    RenderDetail();
                    RefreshList();
                }
                if (result.Error == null) Status(result.Message);
                else StatusWarn((result.Done > 0 ? result.Message : "未完成写入。") + result.Error);
            }
            catch (Exception ex) { StatusWarn("操作中断，请重新载入并核对物品库。" + ex.Message); }
            finally
            {
                if (main != null) main.Pages.IsEnabled = true;
                IsWriting = false;
            }
        }

        // The profile editor only consumes these numeric properties. Retain the existing
        // template instances shared by the handbook, open containers and pending edits.
        private static void SynchronizeInventory(IEnumerable<ItemEntry> updated)
        {
            var templates = AppData.ServerDatabase.ItemsDB;
            foreach (var item in updated)
            {
                if (item.IsModItem || !templates.TryGetValue(item.Id, out var template) ||
                    template.Properties is not { } props) continue;
                var values = item.Values;
                if (values.TryGetValue("Width", out var width)) props.Width = (int)width;
                if (values.TryGetValue("Height", out var height)) props.Height = (int)height;
                if (values.TryGetValue("StackMaxSize", out var stack)) props.StackMaxSize = (int)stack;
                if (values.TryGetValue("Ergonomics", out var ergo)) props.Ergonomics = (float)ergo;
                if (values.TryGetValue("Recoil", out var recoil)) props.Recoil = (float)recoil;
                if (values.TryGetValue("RecoilForceUp", out var up)) props.RecoilForceUp = (float)up;
                if (values.TryGetValue("RecoilForceBack", out var back)) props.RecoilForceBack = (float)back;
            }
        }

        private void OpenBackup_Click(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            try { Process.Start(new ProcessStartInfo(_game.BackupDir) { UseShellExecute = true }); }
            catch (Exception ex) { StatusWarn(ex.Message); }
        }

        private async void Reload_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            _requested = _current?.Id;
            await LoadAsync(true);
        }

        /// <summary>在这件装备自己的页面上，列出它的槽位以及每个槽位能装什么，可点击直达编辑。</summary>
        private void RenderSlots(ItemEntry e)
        {
            List<GameData.SlotInfo> slotList;
            if (!_game.SlotsByOwner.TryGetValue(e.Id, out slotList) || slotList == null || slotList.Count == 0)
                return;

            DetailPanel.Children.Add(new TextBlock
            {
                Text = "槽位与可装部件（点击部件即可跳转编辑）",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 4, 0, 2)
            });

            DetailPanel.Children.Add(new TextBlock
            {
                Text = "【原版】= 出厂自带、游戏内不可拆卸（分类 BuiltInInserts）；【可加装】= 后期安装的插板/部件",
                FontSize = 11,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap
            });

            foreach (var slot in slotList)
            {
                var cands = _game.CandidatesOf(slot);
                string role = SlotRoleLabel(slot.Name);

                bool anyBuiltIn = cands.Any(c => c.BuiltIn);
                bool anyAddon = cands.Any(c => !c.BuiltIn);
                string kind = anyBuiltIn && anyAddon ? "原版自带 + 可加装"
                            : anyBuiltIn ? "原版自带"
                            : (cands.Count > 0 ? "可加装" : "");

                string head = "· " + slot.Name;
                var tags = new List<string>();
                if (!string.IsNullOrEmpty(role)) tags.Add(role);
                if (!string.IsNullOrEmpty(kind)) tags.Add(kind);
                if (tags.Count > 0) head += "（" + string.Join(" · ", tags) + "）";
                head += "　候选 " + cands.Count + " 个";

                DetailPanel.Children.Add(new TextBlock
                {
                    Text = head,
                    Foreground = Foreground,
                    FontSize = 12,
                    Margin = new Thickness(0, 2, 0, 2)
                });

                if (cands.Count == 0) continue;

                var wrap = new WrapPanel { Margin = new Thickness(12, 0, 0, 8) };
                int shown = 0;
                foreach (var c in cands)
                {
                    if (shown++ >= 20) break;
                    var btn = new Button
                    {
                        Content = c.CandidateLabel,
                        Tag = c,
                        Margin = new Thickness(0, 0, 6, 4),
                        Padding = new Thickness(6, 2, 6, 2),
                        FontSize = 11,
                        Cursor = Cursors.Hand,
                        ToolTip = c.Id
                    };
                    btn.Click += (s, ev) =>
                    {
                        var b = s as Button;
                        if (b != null && ConfirmDiscard()) NavigateTo(b.Tag as ItemEntry);
                    };
                    wrap.Children.Add(btn);
                }
                DetailPanel.Children.Add(wrap);

                if (cands.Count > 20)
                {
                    DetailPanel.Children.Add(new TextBlock
                    {
                        Text = "　… 还有 " + (cands.Count - 20) + " 个，可在左侧搜索名称定位",
                        FontSize = 11,
                        Foreground = Brushes.Gray,
                        Margin = new Thickness(12, 0, 0, 8)
                    });
                }
            }
        }

        private static string SlotRoleLabel(string slotName)
        {
            var n = (slotName ?? "").ToLowerInvariant();
            if (n.Contains("plate")) return "硬插板";
            if (n.Contains("soft") || n.Contains("collar") || n.Contains("shoulder") || n.Contains("groin"))
                return "内衬/软甲";
            if (n.Contains("mod_")) return "改装件";
            return "";
        }

        private readonly List<ItemEntry> _history = new List<ItemEntry>();

        private void NavigateTo(ItemEntry target)
        {
            if (target == null) return;
            if (_current != null && _current.Id != target.Id) _history.Add(_current);
            SelectEntry(target);
            UpdateBackButton();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_history.Count == 0 || !ConfirmDiscard()) return;
            var prev = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);
            SelectEntry(prev);
            UpdateBackButton();
        }

        private void UpdateBackButton()
        {
            if (BackButton == null) return;
            BackButton.IsEnabled = _history.Count > 0;
            BackButton.Content = _history.Count > 0 ? "← 返回 (" + _history.Count + ")" : "← 返回";
        }

        private void SelectEntry(ItemEntry target)
        {
            if (target == null) return;
            _suppressEvents = true;
            SearchBox.Text = "";
            OnlyModified.IsChecked = OnlyOwned.IsChecked = false;
            FamilyBox.SelectedItem = target.Family;
            RoleBox.IsEnabled = target.Family == Fields.FamilyArmor;
            RoleBox.SelectedIndex = 0;
            _current = target;
            _suppressEvents = false;
            RenderDetail();
            RefreshList();
            ItemList.ScrollIntoView(target);
        }

        private static string SpecDisplay(string family, string key)
            => Fields.For(family).FirstOrDefault(x => x.Key == key)?.Display ?? key;

        private void Status(string text)
        {
            StatusText.Text = text;
            StatusText.ClearValue(TextBlock.ForegroundProperty);
        }

        private void StatusWarn(string text)
        {
            StatusText.Text = text;
            StatusText.Foreground = Brushes.IndianRed;
        }
    }
}
