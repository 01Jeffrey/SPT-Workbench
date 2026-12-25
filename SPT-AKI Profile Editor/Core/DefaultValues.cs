using Newtonsoft.Json;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace SPT_AKI_Profile_Editor.Core
{
    public static class DefaultValues
    {
        public const string ColorScheme = "Light.Blue";
        public const string DefaultServerDirectory = "SPT_Runtime";
        public const string ModHelperDirectoryName = "SPT-AKI Profile Editor.ModHelper";
        public const string ModHelperDbDirectoryName = "exportedDB";
        public const string PocketsContainerTpl = "557596e64bdc2dc2118b4571";
        public const string PocketsSlotId = "Pockets";
        public const string FirstPrimaryWeaponSlotId = "FirstPrimaryWeapon";
        public const string HeadwearSlotId = "Headwear";
        public const string TacticalVestSlotId = "TacticalVest";
        public const string BackpackSlotId = "Backpack";
        public const string EarpieceSlotId = "Earpiece";
        public const string SecuredContainerSlotId = "SecuredContainer";
        public const string FaceCoverSlotId = "FaceCover";
        public const string EyewearSlotId = "Eyewear";
        public const string ArmorVestSlotId = "ArmorVest";
        public const string SecondPrimaryWeaponSlotId = "SecondPrimaryWeapon";
        public const string HolsterSlotId = "Holster";
        public const string ScabbardSlotId = "Scabbard";
        public const string ArmBandSlotId = "ArmBand";
        public const bool CheckUpdates = false;
        public const string MoneysDollarsTpl = "5696686a4bdc2da3298b456a";
        public const string MoneysRublesTpl = "5449016a4bdc2d6f028b456f";
        public const string MoneysEurosTpl = "569668774bdc2da2298b4568";
        public const string EndlessDevBackpackId = "56e294cdd2720b603a8b4575";
        public const string BearDogtagTpl = "59f32bb586f774757e1e8442";
        public const float CommonSkillMaxValue = 5100;
        public const IssuesAction DefaultIssuesAction = IssuesAction.AlwaysShow;
        public const string FenceTraderId = "579dc571d53a0658a154fbec";
        public const string MannequinInventoryTpl = "55d7217a4bdc2d86028b456d";
        public const int HideoutAreaEquipmentPresetsType = 26;
        public const int WeaponStandAreaType = 24;
        public const int WeaponStandSecondaryAreaType = 25;

        public static readonly string AppDataFolder = AppDomain.CurrentDomain.BaseDirectory;

        public static List<string> BannedItems =>
        [
            "543be5dd4bdc2deb348b4569",
            "55d720f24bdc2d88028b456d",
            "557596e64bdc2dc2118b4571",
            "566965d44bdc2d814c8b4571",
            "566abbb64bdc2d144c8b457d",
            "5448f39d4bdc2d0a728b4568",
            "5943d9c186f7745a13413ac9",
            "5996f6cb86f774678763a6ca",
            "5996f6d686f77467977ba6cc",
            "5996f6fc86f7745e585b4de3",
            "5cdeb229d7f00c000e7ce174",
            "5d52cc5ba4b9367408500062"
        ];

        public static readonly string[] ServerExecutableNames = ["Server.exe", "SPT.Server.exe"];
        private static readonly byte[] AppHostMarker = System.Text.Encoding.ASCII.GetBytes("SPT.Server.dll");

        public static bool IsSptServerExecutable(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                return false;
            try
            {
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(fullPath);
                string meta = $"{vi.OriginalFilename}|{vi.InternalName}|{vi.ProductName}";
                if (meta.Contains("Launcher", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (meta.Contains("SPT.Server", StringComparison.OrdinalIgnoreCase))
                    return true;

                var fi = new FileInfo(fullPath);
                if (fi.Length > 0 && fi.Length <= 4 * 1024 * 1024)
                {
                    byte[] bytes = File.ReadAllBytes(fullPath);
                    if (bytes.AsSpan().IndexOf(AppHostMarker) >= 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsTarkovClientExecutable(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                return false;
            try
            {
                string fileName = Path.GetFileNameWithoutExtension(fullPath);
                if (string.Equals(fileName, "EscapeFromTarkov", StringComparison.OrdinalIgnoreCase))
                    return true;
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(fullPath);
                string meta = $"{vi.OriginalFilename}|{vi.InternalName}|{vi.ProductName}|{vi.FileDescription}";
                return meta.Contains("EscapeFromTarkov", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Escape From Tarkov", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string ResolveServerExecutable(string rootPath, string serverDirectory)
        {
            string normalizedDir = serverDirectory ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(rootPath))
            {
                string baseDir = Path.Combine(rootPath, normalizedDir);
                if (Directory.Exists(baseDir))
                {
                    // 1. Content/PE signature match (works for ANY renamed .exe like 123abc.exe)
                    foreach (string exePath in Directory.EnumerateFiles(baseDir, "*.exe"))
                    {
                        if (IsSptServerExecutable(exePath))
                            return Path.GetFileName(exePath);
                    }
                    // 2. Fallback to conventional executable names (e.g., empty test fixtures)
                    foreach (var exe in ServerExecutableNames)
                    {
                        if (File.Exists(Path.Combine(baseDir, exe)))
                            return exe;
                    }
                    // 3. Final fallback: core server DLL present even if .exe was removed
                    if (File.Exists(Path.Combine(baseDir, "SPT.Server.dll")))
                        return "SPT.Server.dll";
                }
            }
            return ServerExecutableNames[0];
        }

        public static Dictionary<string, string> GetDefaultDirsList(string serverDirectory)
        {
            string dir = serverDirectory ?? string.Empty;
            return new()
            {
                [SPTServerDir.globals] = Path.Combine(dir, "SPT_Data", "database", "locales", "global"),
                [SPTServerDir.traders] = Path.Combine(dir, "SPT_Data", "database", "traders"),
                [SPTServerDir.bots] = Path.Combine(dir, "SPT_Data", "database", "bots", "types"),
                [SPTServerDir.profiles] = Path.Combine(dir, "user", "profiles"),
                [SPTServerDir.mods] = Path.Combine(dir, "user", "mods"),
                [SPTServerDir.handbookIcons] = Path.Combine(dir, "SPT_Data", "images", "handbook"),
                [SPTServerDir.traderImages] = Path.Combine(dir, "SPT_Data", "images", "trader", "avatar")
            };
        }

        public static Dictionary<string, string> GetDefaultFilesList(string serverDirectory, string rootPath = null)
        {
            string dir = serverDirectory ?? string.Empty;
            string exeName = ResolveServerExecutable(rootPath, dir);
            return new()
            {
                [SPTServerFile.globals] = Path.Combine(dir, "SPT_Data", "database", "globals.json"),
                [SPTServerFile.items] = Path.Combine(dir, "SPT_Data", "database", "templates", "items.json"),
                [SPTServerFile.quests] = Path.Combine(dir, "SPT_Data", "database", "templates", "quests.json"),
                [SPTServerFile.questConfig] = Path.Combine(dir, "SPT_Data", "configs", "quest.json"),
                [SPTServerFile.areas] = Path.Combine(dir, "SPT_Data", "database", "hideout", "areas.json"),
                [SPTServerFile.production] = Path.Combine(dir, "SPT_Data", "database", "hideout", "production.json"),
                [SPTServerFile.handbook] = Path.Combine(dir, "SPT_Data", "database", "templates", "handbook.json"),
                [SPTServerFile.languages] = Path.Combine(dir, "SPT_Data", "database", "locales", "languages.json"),
                [SPTServerFile.serverexe] = Path.Combine(dir, exeName)
            };
        }

        public static Dictionary<string, string> DefaultDirsList => GetDefaultDirsList(DefaultServerDirectory);

        public static Dictionary<string, string> DefaultFilesList => GetDefaultFilesList(DefaultServerDirectory);

        public static List<AppLocalization> DefaultLocalizations()
        {
            List<AppLocalization> loaded = [];
            foreach (var file in new string[] { "en.json", "ru.json", "ch.json", "jp.json" })
            {
                try
                {
                    Assembly assembly = Assembly.GetExecutingAssembly();
                    Stream embeddedFile = assembly.GetManifestResourceStream("SPT_AKI_Profile_Editor.Resources.Localizations." + file);
                    StreamReader reader = new(embeddedFile);
                    AppLocalization appLocalization = JsonConvert.DeserializeObject<AppLocalization>(reader.ReadToEnd());
                    loaded?.Add(appLocalization);
                }
                catch (Exception ex) { Logger.Log($"Loading embedded localization file ({file}) error: {ex.Message}"); }
            }
            return loaded;
        }
    }
}
