using System;
using System.Collections.Generic;

namespace ItemTuner
{
    internal class FieldSpec
    {
        public string Key;          // JSON 属性名
        public string Zh;           // 中文显示名
        public string Unit;         // 单位提示（可空）
        public bool Integer;        // 是否只接受整数

        public FieldSpec(string key, string zh, string unit, bool integer)
        {
            Key = key; Zh = zh; Unit = unit; Integer = integer;
        }

        public string Display
        {
            get
            {
                // 嵌套路径（如 Cartridges[0]._max_count 或 effects_damage.Pain.duration）只显示中文，避免太啰嗦
                if (Key.IndexOf('[') >= 0 || Key.IndexOf('.') >= 0)
                    return string.IsNullOrEmpty(Unit) ? Zh : Zh + " " + Unit;

                return string.IsNullOrEmpty(Unit) ? Zh + "  (" + Key + ")" : Zh + " " + Unit + "  (" + Key + ")";
            }
        }
    }

    /// <summary>按物品家族定义可编辑数值字段（字段名来自 items.json 实测）。</summary>
    internal static class Fields
    {
        public const string FamilyMod = "配件";
        public const string FamilyWeapon = "枪械";
        public const string FamilyAmmo = "弹药";
        public const string FamilyArmor = "护甲";
        public const string FamilyContainer = "容器与仓库";
        public const string FamilyMedical = "医疗与针剂";
        public const string FamilyOther = "其他";

        // 护甲子类
        public const string RoleCarrier = "防弹衣/头盔";
        public const string RoleLiner = "内衬/软甲";
        public const string RolePlate = "硬插板";
        public const string RoleMisc = "其他护甲";

        // 容器子类
        public const string ContainerStash = "主仓库 (Stash)";
        public const string ContainerBackpack = "背包";
        public const string ContainerCase = "箱子与容器";
        public const string ContainerRig = "弹挂与胸挂";
        public const string ContainerSecurePocket = "安全箱与口袋";
        public const string ContainerOther = "其他容器";

        /// <summary>armorColliders 部位名 -> 中文</summary>
        public static readonly Dictionary<string, string> ZoneZh = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ParietalHead",      "头顶" },
            { "HeadCommon",        "头部" },
            { "BackHead",          "后脑" },
            { "Jaw",               "下颌" },
            { "Eyes",              "眼部" },
            { "Ears",              "耳部" },
            { "NeckFront",         "颈前" },
            { "NeckBack",          "颈后" },
            { "RibcageUp",         "上胸" },
            { "RibcageLow",        "下胸" },
            { "SpineTop",          "上背" },
            { "SpineDown",         "下背" },
            { "Pelvis",            "骨盆" },
            { "PelvisBack",        "后骨盆" },
            { "LeftSideChestDown", "左腋下" },
            { "RightSideChestDown","右腋下" },
            { "LeftUpperArm",      "左上臂" },
            { "RightUpperArm",     "右上臂" },
        };

        /// <summary>所有带嵌套路径的字段名（含 '[' 或 '.'），供 mod 物品解析时统一捕获。</summary>
        public static IEnumerable<string> NestedKeys()
        {
            var set = new List<string>();
            foreach (var fam in AllFamilies)
                foreach (var spec in For(fam))
                    if ((spec.Key.IndexOf('[') >= 0 || spec.Key.IndexOf('.') >= 0) && !set.Contains(spec.Key)) set.Add(spec.Key);
            return set;
        }

        public static string ZoneName(string raw)
        {
            string zh;
            return ZoneZh.TryGetValue(raw ?? "", out zh) ? zh : (raw ?? "");
        }

        public static readonly string[] AllFamilies = { FamilyMod, FamilyWeapon, FamilyAmmo, FamilyArmor, FamilyContainer, FamilyMedical, FamilyOther };

        private static List<FieldSpec> BuildGridFields(int maxGrids = 16)
        {
            var list = new List<FieldSpec>(maxGrids * 2);
            for (int i = 0; i < maxGrids; i++)
            {
                string label = i == 0 ? "内部宽(格区1)" : $"格区{i + 1} 内部宽";
                string labelV = i == 0 ? "内部高(格区1)" : $"格区{i + 1} 内部高";
                list.Add(new FieldSpec($"Grids[{i}]._props.cellsH", label, "格", true));
                list.Add(new FieldSpec($"Grids[{i}]._props.cellsV", labelV, "格", true));
            }
            return list;
        }

        private static readonly List<FieldSpec> ContainerFields = CreateContainerFields();

        private static List<FieldSpec> CreateContainerFields()
        {
            var list = BuildGridFields(16);
            list.Add(new FieldSpec("Width",                  "外形占地宽", "格", true));
            list.Add(new FieldSpec("Height",                 "外形占地高", "格", true));
            list.Add(new FieldSpec("Weight",                 "重量",       "kg", false));
            list.Add(new FieldSpec("speedPenaltyPercent",    "移速惩罚",   "%",  false));
            list.Add(new FieldSpec("mousePenalty",           "转向惩罚",   "%",  false));
            list.Add(new FieldSpec("weaponErgonomicPenalty", "人机惩罚",   "",   false));
            return list;
        }

        private static readonly List<FieldSpec> ModFields = new List<FieldSpec>
        {
            new FieldSpec("Cartridges[0]._max_count", "弹匣容量", "发", true),
            new FieldSpec("Width",             "占用宽",            "格",   true),
            new FieldSpec("Height",            "占用高",            "格",   true),
            new FieldSpec("Ergonomics",        "人机工效",        "",     false),
            new FieldSpec("Recoil",            "后坐力修正",      "%",    false),
            new FieldSpec("Accuracy",          "精度修正",        "",     false),
            new FieldSpec("Velocity",          "弹速加成",        "%",    false),
            new FieldSpec("Weight",            "重量",            "kg",   false),
            new FieldSpec("Loudness",          "响度",            "",     false),
            new FieldSpec("SightingRange",     "瞄准距离",        "m",    true),
            new FieldSpec("MalfunctionChance", "故障率",          "",     false),
            new FieldSpec("LoadUnloadModifier","装填速度修正",    "",     false),
            new FieldSpec("CheckTimeModifier", "检视时间修正",    "",     false),
            new FieldSpec("Durability",        "耐久",            "",     false),
            new FieldSpec("RepairCost",        "维修费",          "",     false),
        };

        private static readonly List<FieldSpec> WeaponFields = new List<FieldSpec>
        {
            new FieldSpec("bFirerate",              "射速",            "发/分", true),
            new FieldSpec("SingleFireRate",         "单发间隔",        "",      true),
            new FieldSpec("Ergonomics",             "人机工效",        "",      false),
            new FieldSpec("RecoilForceUp",          "垂直后坐力",      "",      false),
            new FieldSpec("RecoilForceBack",        "水平后坐力",      "",      false),
            new FieldSpec("CenterOfImpact",         "精度(散布中心)",  "",      false),
            new FieldSpec("Velocity",               "弹速加成",        "%",     false),
            new FieldSpec("bEffDist",               "有效距离",        "m",     true),
            new FieldSpec("CameraSnap",             "镜头跳动",        "",      false),
            new FieldSpec("RecolDispersion",        "后坐散布",        "",      false),
            new FieldSpec("chamberAmmoCount",       "弹膛容弹",        "发",    true),
            new FieldSpec("BaseMalfunctionChance",  "基础故障率",      "",      false),
            new FieldSpec("OperatingResource",      "耐久资源",        "",      true),
            new FieldSpec("Durability",             "耐久",            "",      false),
            new FieldSpec("MaxDurability",          "耐久上限",        "",      false),
            new FieldSpec("HeatFactorGun",          "过热系数",        "",      false),
            new FieldSpec("Weight",                 "重量",            "kg",    false),
        };

        private static readonly List<FieldSpec> AmmoFields = new List<FieldSpec>
        {
            new FieldSpec("Damage",                 "伤害",            "",      false),
            new FieldSpec("PenetrationPower",       "穿甲",            "",      true),
            new FieldSpec("ArmorDamage",            "对甲伤害",        "%",     false),
            new FieldSpec("InitialSpeed",           "弹速",            "m/s",   false),
            new FieldSpec("RicochetChance",         "跳弹率",          "",      false),
            new FieldSpec("FragmentationChance",    "碎裂率",          "",      false),
            new FieldSpec("BallisticCoeficient",    "弹道系数",        "",      false),
            new FieldSpec("BulletMassGram",         "弹头质量",        "g",     false),
            new FieldSpec("DurabilityBurnModificator","枪械耐久消耗",   "",      false),
            new FieldSpec("MalfMisfireChance",      "哑火率",          "",      false),
            new FieldSpec("MalfFeedChance",         "供弹故障率",      "",      false),
            new FieldSpec("HeavyBleedingDelta",     "大出血系数",      "",      false),
            new FieldSpec("LightBleedingDelta",     "小出血系数",      "",      false),
            new FieldSpec("StaminaBurnPerDamage",   "体力消耗",        "",      false),
            new FieldSpec("HeatFactor",             "过热系数",        "",      false),
            new FieldSpec("ammoAccr",               "精度加成",        "",      false),
            new FieldSpec("ammoRec",                "后坐加成",        "",      false),
            new FieldSpec("FuzeArmTimeSec",         "引信解除保险时间", "秒",   false),
            new FieldSpec("ArmingTime",             "解除保险时间",    "秒",    false),
            new FieldSpec("AmmoLifeTimeSec",        "飞行自毁时间",    "秒",    false),
            new FieldSpec("StackMaxSize",           "最大堆叠数",      "发",    true),
            new FieldSpec("StackMinRandom",         "随机堆叠下限",    "",      true),
            new FieldSpec("StackMaxRandom",         "随机堆叠上限",    "",      true),
            new FieldSpec("Weight",                 "重量",            "kg",    false),
        };

        private static readonly List<FieldSpec> ArmorFields = CreateArmorFields();

        private static List<FieldSpec> CreateArmorFields()
        {
            var list = new List<FieldSpec>
            {
                new FieldSpec("armorClass",             "防护等级",        "级",    true),
                new FieldSpec("Durability",             "当前耐久",        "",      false),
                new FieldSpec("MaxDurability",          "耐久上限",        "",      false),
                new FieldSpec("BluntThroughput",        "钝伤穿透率",      "",      false),
                new FieldSpec("Indestructibility",      "不可破坏度",      "",      false),
                new FieldSpec("speedPenaltyPercent",    "移速惩罚",        "%",     false),
                new FieldSpec("mousePenalty",           "转向惩罚",        "%",     false),
                new FieldSpec("weaponErgonomicPenalty", "人机惩罚",        "",      false),
                new FieldSpec("RepairCost",             "维修费",          "",      false),
                new FieldSpec("Weight",                 "重量",            "kg",    false),
            };
            list.AddRange(BuildGridFields(16));
            return list;
        }

        private static readonly List<FieldSpec> MedicalFields = new List<FieldSpec>
        {
            new FieldSpec("MaxHpResource",                                  "总医疗量 / 可用次数", "",   true),
            new FieldSpec("hpResourceRate",                                 "单次治疗血量",        "",   true),
            new FieldSpec("medUseTime",                                     "使用耗时",            "秒", false),
            new FieldSpec("effects_damage.Pain.duration",                   "止痛持续时间",        "秒", true),
            new FieldSpec("effects_damage.LightBleeding.cost",              "止轻出血消耗",        "",   true),
            new FieldSpec("effects_damage.HeavyBleeding.cost",              "止重出血消耗",        "",   true),
            new FieldSpec("effects_damage.Fracture.cost",                   "治骨折消耗",          "",   true),
            new FieldSpec("effects_damage.DestroyedPart.healthPenaltyMin",  "手术惩罚下限",        "%",  true),
            new FieldSpec("effects_damage.DestroyedPart.healthPenaltyMax",  "手术惩罚上限",        "%",  true),
            new FieldSpec("StackMaxSize",                                   "最大堆叠数",          "",   true),
            new FieldSpec("Width",                                          "占用宽",              "格", true),
            new FieldSpec("Height",                                         "占用高",              "格", true),
            new FieldSpec("Weight",                                         "重量",                "kg", false),
        };

        private static readonly List<FieldSpec> OtherFields = new List<FieldSpec>
        {
            new FieldSpec("MaximumNumberOfUsage", "钥匙可用次数", "", true),
            new FieldSpec("MaxResource",          "资源/食物容量", "", true),
            new FieldSpec("foodUseTime",          "进食耗时", "秒", false),
            new FieldSpec("ExplDelay",            "引爆延迟", "秒", false),
            new FieldSpec("ArmingTime",           "解除保险时间", "秒", false),
            new FieldSpec("StackMaxSize",         "最大堆叠数", "", true),
            new FieldSpec("StackMinRandom",       "随机堆叠下限", "", true),
            new FieldSpec("StackMaxRandom",       "随机堆叠上限", "", true),
            new FieldSpec("Width",                "占用宽", "格", true),
            new FieldSpec("Height",               "占用高", "格", true),
            new FieldSpec("Weight",               "重量", "kg", false),
        };

        public static List<FieldSpec> For(string family)
        {
            switch (family)
            {
                case FamilyWeapon: return WeaponFields;
                case FamilyAmmo: return AmmoFields;
                case FamilyArmor: return ArmorFields;
                case FamilyMod: return ModFields;
                case FamilyContainer: return ContainerFields;
                case FamilyMedical: return MedicalFields;
                default: return OtherFields;
            }
        }

        /// <summary>判断某个家族是否含有该字段（用于校验/提示）。</summary>
        public static bool Has(string family, string key)
        {
            foreach (var f in For(family)) if (f.Key == key) return true;
            return false;
        }
    }
}
