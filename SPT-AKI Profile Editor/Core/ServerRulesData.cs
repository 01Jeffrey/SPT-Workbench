using System.Collections.Generic;
using System.Collections.ObjectModel;
using SPT_AKI_Profile_Editor.Core.HelperClasses;

namespace SPT_AKI_Profile_Editor.Core
{
    public sealed class MapLootRule : BindableEntity
    {
        private double looseMultiplier = 1;
        private double staticMultiplier = 1;
        private int raidTimeMinutes = 35;
        private int bossChancePercent = -1;

        public string MapKey { get; init; }
        public string DisplayName { get; init; }
        public bool HasBaseJson { get; init; }
        public bool HasBossSpawns { get; init; }
        public int InitialBossChancePercent { get; init; } = -1;

        public double LooseMultiplier
        {
            get => looseMultiplier;
            set { looseMultiplier = value; OnPropertyChanged(nameof(LooseMultiplier)); }
        }

        public double StaticMultiplier
        {
            get => staticMultiplier;
            set { staticMultiplier = value; OnPropertyChanged(nameof(StaticMultiplier)); }
        }

        public int RaidTimeMinutes
        {
            get => raidTimeMinutes;
            set { raidTimeMinutes = value; OnPropertyChanged(nameof(RaidTimeMinutes)); }
        }

        public int BossChancePercent
        {
            get => bossChancePercent;
            set { bossChancePercent = value; OnPropertyChanged(nameof(BossChancePercent)); }
        }
    }

    public sealed class ServerRulesSnapshot
    {
        public ObservableCollection<MapLootRule> Maps { get; } = [];
        public double OriginalInsuranceReturnChance { get; set; } = 85;
        public double InsuranceReturnChance { get; set; } = 85;
        public int InsuranceReturnTimeSeconds { get; set; }
        public int InsuranceStorageTimeSeconds { get; set; }
        public bool SimulateItemsBeingTaken { get; set; } = true;
        public int HideoutCraftTimeSeconds { get; set; } = -1;
        public int HideoutBuildTimeSeconds { get; set; } = -1;
        public int CultistCraftTimeSeconds { get; set; } = -1;
        public bool KeepFirSecureOnDeath { get; set; }
        public bool AlwaysKeepFirOnRaidEnd { get; set; }
        public bool KeepEquipmentOnDeath { get; set; }
        public int FleaMinLevel { get; set; } = 15;
        public bool FleaOnlyFir { get; set; }
        public bool FleaDisableBsgBlacklist { get; set; }
        public int ScavCooldownSeconds { get; set; } = 1500;
        public double StaminaCapacity { get; set; } = 115;
        public double StaminaRestoration { get; set; } = 4.5;
        public double OverweightStartKg { get; set; } = 26;
        public double OverweightMaxKg { get; set; } = 77;
        public bool DisableSkillFatigue { get; set; }
        public bool DisableRaidItemRestrictions { get; set; }
    }
}
