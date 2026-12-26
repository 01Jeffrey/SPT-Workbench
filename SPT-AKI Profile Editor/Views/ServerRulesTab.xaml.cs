using SPT_AKI_Profile_Editor.Core;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class ServerRulesTab : UserControl
    {
        private readonly ServerRulesService service = new();
        private ServerRulesSnapshot snapshot;
        private string loadedRuntime;

        public ServerRulesTab()
        {
            InitializeComponent();
        }

        private void ServerRulesTab_Loaded(object sender, RoutedEventArgs e) => EnsureLoaded();

        private void ServerRulesTab_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible) EnsureLoaded();
        }

        private void EnsureLoaded()
        {
            try
            {
                string current = ServerInstallation.Current();
                if (!string.Equals(loadedRuntime, current, StringComparison.OrdinalIgnoreCase) || snapshot == null)
                    ReloadInternal(current);
            }
            catch (Exception ex)
            {
                loadedRuntime = null;
                snapshot = null;
                StatusText.Text = ex.Message;
                ApplyButton.IsEnabled = false;
                RestoreButton.IsEnabled = false;
            }
        }

        public void ReloadInternal(string runtime = null)
        {
            runtime ??= ServerInstallation.Current();
            snapshot = service.Load(runtime);
            loadedRuntime = service.Runtime;
            MapsGrid.ItemsSource = snapshot.Maps;
            BindControlsFromSnapshot(snapshot);
            ApplyButton.IsEnabled = true;
            RestoreButton.IsEnabled = service.HasBaseline;
            StatusText.Text = $"已载入服务端配置（{loadedRuntime}），修改后点「应用到服务端」并重启服务端生效。";
        }

        private void BindControlsFromSnapshot(ServerRulesSnapshot s)
        {
            InsChanceBox.Text = s.InsuranceReturnChance.ToString(CultureInfo.InvariantCulture);
            InsReturnTimeBox.Text = s.InsuranceReturnTimeSeconds.ToString(CultureInfo.InvariantCulture);
            InsStorageTimeBox.Text = s.InsuranceStorageTimeSeconds.ToString(CultureInfo.InvariantCulture);
            InsNoStealCheck.IsChecked = !s.SimulateItemsBeingTaken;
            HidCraftBox.Text = s.HideoutCraftTimeSeconds.ToString(CultureInfo.InvariantCulture);
            HidBuildBox.Text = s.HideoutBuildTimeSeconds.ToString(CultureInfo.InvariantCulture);
            HidCultistBox.Text = s.CultistCraftTimeSeconds.ToString(CultureInfo.InvariantCulture);
            KeepFirSecureCheck.IsChecked = s.KeepFirSecureOnDeath;
            AlwaysKeepFirCheck.IsChecked = s.AlwaysKeepFirOnRaidEnd;
            KeepEquipCheck.IsChecked = s.KeepEquipmentOnDeath;
            NoRaidRestrictCheck.IsChecked = s.DisableRaidItemRestrictions;
            FleaLevelBox.Text = s.FleaMinLevel.ToString(CultureInfo.InvariantCulture);
            FleaOnlyFirCheck.IsChecked = s.FleaOnlyFir;
            FleaNoBlacklistCheck.IsChecked = s.FleaDisableBsgBlacklist;
            ScavCooldownBox.Text = s.ScavCooldownSeconds.ToString(CultureInfo.InvariantCulture);
            StaminaCapBox.Text = s.StaminaCapacity.ToString(CultureInfo.InvariantCulture);
            StaminaRestBox.Text = s.StaminaRestoration.ToString(CultureInfo.InvariantCulture);
            WeightStartBox.Text = s.OverweightStartKg.ToString(CultureInfo.InvariantCulture);
            WeightMaxBox.Text = s.OverweightMaxKg.ToString(CultureInfo.InvariantCulture);
            NoSkillFatigueCheck.IsChecked = s.DisableSkillFatigue;
        }

        private void ReadControlsToSnapshot(ServerRulesSnapshot s)
        {
            s.InsuranceReturnChance = ParseDouble(InsChanceBox.Text, "保险返还概率");
            s.InsuranceReturnTimeSeconds = ParseInt(InsReturnTimeBox.Text, "保险返还时间");
            s.InsuranceStorageTimeSeconds = ParseInt(InsStorageTimeBox.Text, "保险保管时间");
            s.SimulateItemsBeingTaken = InsNoStealCheck.IsChecked != true;
            s.HideoutCraftTimeSeconds = ParseInt(HidCraftBox.Text, "制造时间");
            s.HideoutBuildTimeSeconds = ParseInt(HidBuildBox.Text, "升级时间");
            s.CultistCraftTimeSeconds = ParseInt(HidCultistBox.Text, "祭坛献祭时间");
            s.KeepFirSecureOnDeath = KeepFirSecureCheck.IsChecked == true;
            s.AlwaysKeepFirOnRaidEnd = AlwaysKeepFirCheck.IsChecked == true;
            s.KeepEquipmentOnDeath = KeepEquipCheck.IsChecked == true;
            s.DisableRaidItemRestrictions = NoRaidRestrictCheck.IsChecked == true;
            s.FleaMinLevel = ParseInt(FleaLevelBox.Text, "跳蚤解锁等级");
            s.FleaOnlyFir = FleaOnlyFirCheck.IsChecked == true;
            s.FleaDisableBsgBlacklist = FleaNoBlacklistCheck.IsChecked == true;
            s.ScavCooldownSeconds = ParseInt(ScavCooldownBox.Text, "Scav 冷却时间");
            s.StaminaCapacity = ParseDouble(StaminaCapBox.Text, "基础体力上限");
            s.StaminaRestoration = ParseDouble(StaminaRestBox.Text, "体力恢复速度");
            s.OverweightStartKg = ParseDouble(WeightStartBox.Text, "超重起算重量");
            s.OverweightMaxKg = ParseDouble(WeightMaxBox.Text, "最大负重");
            s.DisableSkillFatigue = NoSkillFatigueCheck.IsChecked == true;
        }

        private static double ParseDouble(string text, string label) =>
            double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v : throw new FormatException($"{label} 必须是有效数字。");

        private static int ParseInt(string text, string label) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : throw new FormatException($"{label} 必须是有效整数。");

        private void BatchLoot_Click(object sender, RoutedEventArgs e)
        {
            if (snapshot == null) return;
            try
            {
                double loose = ParseDouble(BatchLooseBox.Text, "批量松散倍率");
                double stat = ParseDouble(BatchStaticBox.Text, "批量容器倍率");
                foreach (var m in snapshot.Maps) { m.LooseMultiplier = loose; m.StaticMultiplier = stat; }
                StatusText.Text = $"已将全部地图松散倍率设为 {loose}x、容器倍率设为 {stat}x，点击「应用到服务端」保存。";
            }
            catch (Exception ex) { StatusText.Text = ex.Message; }
        }

        private void BatchBoss_Click(object sender, RoutedEventArgs e)
        {
            if (snapshot == null) return;
            try
            {
                int chance = Math.Clamp(ParseInt(BatchBossBox.Text, "Boss 概率"), 0, 100);
                foreach (var m in snapshot.Maps) if (m.HasBossSpawns) m.BossChancePercent = chance;
                ApplyBossCheck.IsChecked = true;
                StatusText.Text = $"已将全部有 Boss 的地图刷新概率设为 {chance}%，点击「应用到服务端」保存。";
            }
            catch (Exception ex) { StatusText.Text = ex.Message; }
        }

        private void PresetInsurance_Click(object sender, RoutedEventArgs e)
        {
            InsChanceBox.Text = "100"; InsReturnTimeBox.Text = "10"; InsNoStealCheck.IsChecked = true;
            StatusText.Text = "已填入「秒回必保」推荐值（100% 返还 / 10 秒到达 / 不被顺走），点击「应用到服务端」保存。";
        }

        private void PresetHideout_Click(object sender, RoutedEventArgs e)
        {
            HidCraftBox.Text = "5"; HidBuildBox.Text = "5"; HidCultistBox.Text = "10";
            StatusText.Text = "已填入「秒造秒建」推荐值（制造 5 秒 / 建造 5 秒 / 祭坛 10 秒），点击「应用到服务端」保存。";
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            try { ReloadInternal(); } catch (Exception ex) { StatusText.Text = "载入失败：" + ex.Message; }
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (snapshot == null)
            {
                EnsureLoaded();
                if (snapshot == null) return;
            }
            try
            {
                MapsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                MapsGrid.CommitEdit(DataGridEditingUnit.Row, true);
                ReadControlsToSnapshot(snapshot);
                int count = service.Apply(snapshot, ApplyBossCheck.IsChecked == true);
                if (count > 0)
                {
                    ReloadInternal(loadedRuntime);
                    StatusText.Text = $"写入成功！已更新 {count} 个服务端配置文件并同步 checks.dat，重启 SPT 服务端后生效。";
                }
                else
                {
                    StatusText.Text = "未检测到配置变化，未写入文件。";
                }
            }
            catch (Exception ex) { StatusText.Text = "写入失败：" + ex.Message; }
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int count = service.RestoreBaseline();
                ReloadInternal();
                StatusText.Text = count > 0 ? $"已一键还原 {count} 个服务端配置文件到初始基线并同步 checks.dat。" : "当前已是初始配置。";
            }
            catch (Exception ex) { StatusText.Text = "还原失败：" + ex.Message; }
        }
    }
}
