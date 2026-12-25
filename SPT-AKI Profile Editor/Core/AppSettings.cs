using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core
{
    public class AppSettings(string configurationFile) : BindableEntity
    {
        [JsonIgnore]
        public readonly string repoAuthor = "SkiTles55";

        [JsonIgnore]
        public readonly string repoName = "SPT-AKI-Profile-Editor";

        [JsonIgnore]
        public readonly string modHelperUpdateUrl = "https://raw.githubusercontent.com/SkiTles55/SPT-AKI-Profile-Editor/master/SPT-AKI%20Profile%20Editor.ModHelper/bin/Release/net10.0/";

        [JsonIgnore]
        public readonly string modHelperHowToUseUrl = "https://github.com/SkiTles55/SPT-AKI-Profile-Editor/blob/master/Guidelines/ModHelper";

        [JsonIgnore]
        public readonly List<QuestStatus> standartQuestStatuses =
        [
            QuestStatus.Locked,
            QuestStatus.AvailableForStart,
            QuestStatus.Started,
            QuestStatus.Fail,
            QuestStatus.AvailableForFinish,
            QuestStatus.Success
        ];

        [JsonIgnore]
        public readonly List<QuestStatus> repeatableQuestStatuses =
        [
            QuestStatus.AvailableForStart,
            QuestStatus.Started,
            QuestStatus.Fail,
            QuestStatus.AvailableForFinish,
            QuestStatus.Success
        ];

        [JsonIgnore]
        public readonly string configurationFile = configurationFile;

        [JsonIgnore]
        public bool Loaded = false;

        private string serverPath;
        private string serverDirectory = DefaultValues.DefaultServerDirectory;
        private string defaultProfile;
        private string language;
        private string colorScheme;
        private bool autoAddMissingScavSkills;
        private bool autoAddMissingMasterings;
        private Dictionary<string, string> serverProfiles;
        private IssuesAction issuesAction;
        private bool fastModeOpened = false;
        private bool? checkUpdates;
        private bool usingModHelper;

        public string ServerPath
        {
            get => serverPath;
            set
            {
                bool _needReload = serverPath != value;
                serverPath = value;
                OnPropertyChanged(nameof(ServerPath));
                if (Loaded)
                {
                    if (_needReload)
                        LoadProfiles();
                    Save();
                }
            }
        }

        public string ServerDirectory
        {
            get => serverDirectory;
            set
            {
                string normalized = NormalizeServerDirectory(value);
                if (serverDirectory == normalized) return;
                serverDirectory = normalized;
                RebuildServerPaths();
                NotifyPropertyChangedAndSave(nameof(ServerDirectory));
            }
        }

        public string DefaultProfile
        {
            get => defaultProfile;
            set
            {
                defaultProfile = value;
                NotifyPropertyChangedAndSave(nameof(DefaultProfile));
            }
        }

        public string Language
        {
            get => language;
            set
            {
                language = value;
                NotifyPropertyChangedAndSave(nameof(Language));
            }
        }

        public string ColorScheme
        {
            get => colorScheme;
            set
            {
                colorScheme = value;
                NotifyPropertyChangedAndSave(nameof(ColorScheme));
            }
        }

        public bool? CheckUpdates
        {
            get => checkUpdates;
            set
            {
                checkUpdates = value;
                NotifyPropertyChangedAndSave(nameof(CheckUpdates));
            }
        }

        public bool UsingModHelper
        {
            get => usingModHelper;
            set
            {
                usingModHelper = value;
                NotifyPropertyChangedAndSave(nameof(UsingModHelper));
            }
        }

        public Dictionary<string, string> DirsList { get; set; }

        public Dictionary<string, string> FilesList { get; set; }

        public bool AutoAddMissingMasterings
        {
            get => autoAddMissingMasterings;
            set
            {
                autoAddMissingMasterings = value;
                NotifyPropertyChangedAndSave(nameof(AutoAddMissingMasterings));
            }
        }

        public bool AutoAddMissingScavSkills
        {
            get => autoAddMissingScavSkills;
            set
            {
                autoAddMissingScavSkills = value;
                NotifyPropertyChangedAndSave(nameof(AutoAddMissingScavSkills));
            }
        }

        public string PocketsContainerTpl { get; set; }

        public float CommonSkillMaxValue { get; set; }

        public string PocketsSlotId { get; set; }

        public string FirstPrimaryWeaponSlotId { get; set; }

        public string HeadwearSlotId { get; set; }

        public string TacticalVestSlotId { get; set; }

        public string SecuredContainerSlotId { get; set; }

        public string BackpackSlotId { get; set; }

        public string EarpieceSlotId { get; set; }

        public string FaceCoverSlotId { get; set; }

        public string EyewearSlotId { get; set; }

        public string ArmorVestSlotId { get; set; }

        public string SecondPrimaryWeaponSlotId { get; set; }

        public string HolsterSlotId { get; set; }

        public string ScabbardSlotId { get; set; }

        public string ArmBandSlotId { get; set; }

        public string MoneysDollarsTpl { get; set; }

        public string MoneysRublesTpl { get; set; }

        public string MoneysEurosTpl { get; set; }

        public string EndlessDevBackpackId { get; set; }

        public string BearDogtagTpl { get; set; }

        public List<string> BannedItems { get; set; }

        public string FenceTraderId { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public IssuesAction IssuesAction
        {
            get => issuesAction;
            set
            {
                issuesAction = value;
                NotifyPropertyChangedAndSave(nameof(IssuesAction));
            }
        }

        public List<string> SkipMigrationTags { get; set; }

        public string MannequinInventoryTpl { get; set; }

        public int HideoutAreaEquipmentPresetsType { get; set; }

        [JsonIgnore]
        public Dictionary<string, string> ServerProfiles
        {
            get => serverProfiles;
            set
            {
                serverProfiles = value;
                OnPropertyChanged(nameof(ServerProfiles));
            }
        }

        [JsonIgnore]
        public bool FastModeOpened
        {
            get => fastModeOpened;
            set
            {
                fastModeOpened = value;
                OnPropertyChanged(nameof(FastModeOpened));
            }
        }

        public string GetStamp() => JsonConvert.SerializeObject(this, Formatting.None);

        public bool ServerHaveProfiles() => ServerProfiles != null && ServerProfiles.Count > 0;

        public bool PathIsServerFolder(string path = null) => CheckServerPath(path)?.All(x => x.IsFounded) == true;

        public List<ServerPathEntry> CheckServerPath(string path = null,
                                                      Dictionary<string, string> dirs = null,
                                                      Dictionary<string, string> files = null)
        {
            if (string.IsNullOrEmpty(path)) path = ServerPath;
            if (string.IsNullOrEmpty(path)) return null;
            if (!Directory.Exists(path)) return null;
            dirs ??= DirsList;
            files ??= FilesList;
            var result = new List<ServerPathEntry>();

            foreach (var entry in files.ToList())
            {
                string relPath = entry.Value;
                bool exists = File.Exists(Path.Combine(path, relPath));
                if (!exists && entry.Key == SPTServerFile.serverexe)
                {
                    string subDir = Path.GetDirectoryName(relPath) ?? ServerDirectory ?? string.Empty;
                    string resolved = DefaultValues.ResolveServerExecutable(path, subDir);
                    string candidate = Path.Combine(subDir, resolved);
                    if (File.Exists(Path.Combine(path, candidate)))
                    {
                        relPath = candidate;
                        files[entry.Key] = candidate;
                        exists = true;
                    }
                }
                result.Add(new ServerPathEntry(entry.Key, relPath, exists));
            }
            result.AddRange(dirs.Select(x => new ServerPathEntry(x.Key, x.Value, Directory.Exists(Path.Combine(path, x.Value)))));

            return result;
        }

        private static readonly HashSet<string> SkipScanDirs = new(StringComparer.OrdinalIgnoreCase)
        {
            "BepInEx", "EscapeFromTarkov_Data", "Logs", "dotnet", "D3D12", "user", "SPT_Data", ".git", "cache"
        };

        public static string TryAutoDetectServerDirectory(string rootPath)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
                return null;

            foreach (var known in new[] { "SPT_Runtime", "SPT" })
            {
                string candidate = Path.Combine(rootPath, known);
                if (Directory.Exists(candidate) && LooksLikeServerDir(candidate))
                    return known;
            }

            if (LooksLikeServerDir(rootPath))
                return "";

            var level1 = Directory.GetDirectories(rootPath)
                .Where(d => !SkipScanDirs.Contains(Path.GetFileName(d)))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var dir in level1)
            {
                if (LooksLikeServerDir(dir))
                    return Path.GetFileName(dir);
            }

            foreach (var dir in level1)
            {
                try
                {
                    foreach (var sub in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        if (SkipScanDirs.Contains(Path.GetFileName(sub))) continue;
                        if (LooksLikeServerDir(sub))
                            return Path.Combine(Path.GetFileName(dir), Path.GetFileName(sub));
                    }
                }
                catch { }
            }

            return null;
        }

        private static bool LooksLikeServerDir(string path)
        {
            if (!Directory.Exists(Path.Combine(path, "SPT_Data", "database")))
                return false;
            if (File.Exists(Path.Combine(path, "SPT.Server.dll")))
                return true;
            try
            {
                if (Directory.EnumerateFiles(path, "*.exe").Any(DefaultValues.IsSptServerExecutable))
                    return true;
            }
            catch { }
            return File.Exists(Path.Combine(path, "Server.exe"))
                || File.Exists(Path.Combine(path, "SPT.Server.exe"))
                || Directory.Exists(Path.Combine(path, "user", "profiles"));
        }

        public static string NormalizeServerDirectory(string value)
        {
            if (value == null)
                return DefaultValues.DefaultServerDirectory;
            string trimmed = value.Trim().Replace('/', '\\');
            while (trimmed.StartsWith(".\\", StringComparison.Ordinal))
                trimmed = trimmed[2..];
            trimmed = trimmed.Trim('\\');
            return trimmed == "." ? string.Empty : trimmed;
        }

        public static string TryInferServerDirectory(Dictionary<string, string> files, Dictionary<string, string> dirs)
        {
            if (files != null && files.TryGetValue(SPTServerFile.items, out string itemsPath) && !string.IsNullOrWhiteSpace(itemsPath))
            {
                string normalized = itemsPath.Trim().Replace('/', '\\').TrimStart('\\');
                const string suffix = @"SPT_Data\database\templates\items.json";
                if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return NormalizeServerDirectory(normalized[..^suffix.Length]);
            }
            if (dirs != null && dirs.TryGetValue(SPTServerDir.profiles, out string profilesPath) && !string.IsNullOrWhiteSpace(profilesPath))
            {
                string normalized = profilesPath.Trim().Replace('/', '\\').TrimStart('\\');
                const string suffix = @"user\profiles";
                if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return NormalizeServerDirectory(normalized[..^suffix.Length]);
            }
            return null;
        }

        public bool SyncServerDirectoryFromPaths()
        {
            string inferred = TryInferServerDirectory(FilesList, DirsList);
            if (inferred == null || string.Equals(serverDirectory, inferred, StringComparison.OrdinalIgnoreCase))
                return false;
            serverDirectory = inferred;
            OnPropertyChanged(nameof(ServerDirectory));
            return true;
        }

        public void RebuildServerPaths()
        {
            DirsList = DefaultValues.GetDefaultDirsList(ServerDirectory);
            FilesList = DefaultValues.GetDefaultFilesList(ServerDirectory, ServerPath);
        }

        public void Load()
        {
            Loaded = false;
            if (File.Exists(configurationFile))
                LoadFromFile();
            else
                CreateDefault();
            Loaded = true;
            LoadProfiles();
        }

        public void Save() => File.WriteAllText(configurationFile, JsonConvert.SerializeObject(this, Formatting.Indented));

        public void LoadProfiles()
        {
            if (string.IsNullOrEmpty(ServerPath) || !Directory.Exists(Path.Combine(ServerPath, DirsList[SPTServerDir.profiles])))
            {
                DefaultProfile = null;
                ServerProfiles = [];
                return;
            }
            Dictionary<string, string> Profiles = [];
            foreach (var file in Directory.GetFiles(Path.Combine(ServerPath, DirsList[SPTServerDir.profiles]), "*.json"))
            {
                try
                {
                    string profileFile = File.ReadAllText(file);
                    ServerProfile serverProfile = JsonConvert.DeserializeObject<ServerProfile>(profileFile);
                    if (serverProfile.Characters.Pmc.Info == null)
                        serverProfile.Characters.Pmc.Info = new() { Nickname = "Empty", Level = 0, Side = "Empty" };
                    Profiles.Add(Path.GetFileName(file), serverProfile.ToString() + $" [{Path.GetFileName(file)}]");
                }
                catch (Exception ex) { Logger.Log($"Profile ({file}) reading error: {ex.Message}"); }
            }
            if (Profiles.Count > 0)
            {
                if (string.IsNullOrEmpty(DefaultProfile) || !Profiles.ContainsKey(DefaultProfile))
                    DefaultProfile = Profiles.Keys.First();
            }
            else
                DefaultProfile = null;
            ServerProfiles = Profiles;
        }

        public void SkipMigrationTag(string tag)
        {
            SkipMigrationTags.Add(tag);
            Save();
        }

        private void NotifyPropertyChangedAndSave(string prop)
        {
            OnPropertyChanged(prop);
            if (Loaded)
                Save();
        }

        public void ApplyServerLocation(string path, string directory)
        {
            string normalized = NormalizeServerDirectory(directory);
            serverPath = path;
            serverDirectory = normalized;
            RebuildServerPaths();
            OnPropertyChanged(nameof(ServerDirectory));
            OnPropertyChanged(nameof(ServerPath));
            if (Loaded)
            {
                LoadProfiles();
                Save();
            }
        }

        private bool RepairServerPathsIfNeeded()
        {
            bool changed = SyncServerDirectoryFromPaths();
            if (string.IsNullOrWhiteSpace(ServerPath) || !Directory.Exists(ServerPath))
                return changed;

            if (FilesList != null && FilesList.TryGetValue(SPTServerFile.serverexe, out string currentExe)
                && !File.Exists(Path.Combine(ServerPath, currentExe)))
            {
                string resolved = DefaultValues.ResolveServerExecutable(ServerPath, ServerDirectory);
                string candidate = Path.Combine(ServerDirectory ?? string.Empty, resolved);
                if (File.Exists(Path.Combine(ServerPath, candidate))
                    && !string.Equals(currentExe, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    FilesList[SPTServerFile.serverexe] = candidate;
                    changed = true;
                }
            }

            if (!PathIsServerFolder(ServerPath))
            {
                string detected = TryAutoDetectServerDirectory(ServerPath);
                if (detected != null)
                {
                    var dirs = DefaultValues.GetDefaultDirsList(detected);
                    var files = DefaultValues.GetDefaultFilesList(detected, ServerPath);
                    if (CheckServerPath(ServerPath, dirs, files)?.All(x => x.IsFounded) == true)
                    {
                        serverDirectory = NormalizeServerDirectory(detected);
                        DirsList = dirs;
                        FilesList = files;
                        OnPropertyChanged(nameof(ServerDirectory));
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private void LoadFromFile()
        {
            try
            {
                string cfg = File.ReadAllText(configurationFile);
                AppSettings loaded = JsonConvert.DeserializeObject<AppSettings>(cfg);
                bool _needReSave = loaded.CheckValues();
                ApplyLoadedValues(loaded);
                if (RepairServerPathsIfNeeded())
                    _needReSave = true;
                if (_needReSave)
                {
                    Logger.Log($"Configuration file updated");
                    Save();
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"Configuration file ({configurationFile}) loading error: {ex.Message}");
                CreateDefault();
            }
        }

        private void ApplyLoadedValues(AppSettings loaded)
        {
            serverPath = loaded.ServerPath;
            serverDirectory = NormalizeServerDirectory(loaded.ServerDirectory);
            DirsList = loaded.DirsList;
            FilesList = loaded.FilesList;
            OnPropertyChanged(nameof(ServerPath));
            OnPropertyChanged(nameof(ServerDirectory));
            DefaultProfile = loaded.DefaultProfile;
            Language = loaded.Language;
            ColorScheme = loaded.ColorScheme;
            CheckUpdates = loaded.CheckUpdates;
            UsingModHelper = false;
            AutoAddMissingMasterings = loaded.AutoAddMissingMasterings;
            AutoAddMissingScavSkills = loaded.AutoAddMissingScavSkills;
            PocketsContainerTpl = loaded.PocketsContainerTpl;
            FirstPrimaryWeaponSlotId = loaded.FirstPrimaryWeaponSlotId;
            HeadwearSlotId = loaded.HeadwearSlotId;
            TacticalVestSlotId = loaded.TacticalVestSlotId;
            SecuredContainerSlotId = loaded.SecuredContainerSlotId;
            BackpackSlotId = loaded.BackpackSlotId;
            EarpieceSlotId = loaded.EarpieceSlotId;
            FaceCoverSlotId = loaded.FaceCoverSlotId;
            EyewearSlotId = loaded.EyewearSlotId;
            ArmorVestSlotId = loaded.ArmorVestSlotId;
            SecondPrimaryWeaponSlotId = loaded.SecondPrimaryWeaponSlotId;
            HolsterSlotId = loaded.HolsterSlotId;
            ScabbardSlotId = loaded.ScabbardSlotId;
            ArmBandSlotId = loaded.ArmBandSlotId;
            CommonSkillMaxValue = loaded.CommonSkillMaxValue;
            PocketsSlotId = loaded.PocketsSlotId;
            MoneysDollarsTpl = loaded.MoneysDollarsTpl;
            MoneysEurosTpl = loaded.MoneysEurosTpl;
            MoneysRublesTpl = loaded.MoneysRublesTpl;
            BannedItems = loaded.BannedItems;
            IssuesAction = loaded.IssuesAction;
            BearDogtagTpl = loaded.BearDogtagTpl;
            EndlessDevBackpackId = loaded.EndlessDevBackpackId;
            FenceTraderId = loaded.FenceTraderId;
            SkipMigrationTags = loaded.SkipMigrationTags;
            MannequinInventoryTpl = loaded.MannequinInventoryTpl;
            HideoutAreaEquipmentPresetsType = loaded.HideoutAreaEquipmentPresetsType;
        }

        private bool CheckValues()
        {
            bool _needReSave = false;
            if (serverDirectory == null)
            {
                serverDirectory = DefaultValues.DefaultServerDirectory;
                _needReSave = true;
            }
            if (DirsList == null)
            {
                DirsList = [];
                _needReSave = true;
            }
            if (FilesList == null)
            {
                FilesList = [];
                _needReSave = true;
            }
            foreach (var dir in DefaultValues.GetDefaultDirsList(ServerDirectory).Where(x => !DirsList.ContainsKey(x.Key)))
            {
                DirsList.Add(dir.Key, dir.Value);
                _needReSave = true;
            }
            foreach (var file in DefaultValues.GetDefaultFilesList(ServerDirectory).Where(x => !FilesList.ContainsKey(x.Key)))
            {
                FilesList.Add(file.Key, file.Value);
                _needReSave = true;
            }
            if (PocketsContainerTpl == null)
            {
                PocketsContainerTpl = DefaultValues.PocketsContainerTpl;
                _needReSave = true;
            }
            if (PocketsSlotId == null)
            {
                PocketsSlotId = DefaultValues.PocketsSlotId;
                _needReSave = true;
            }
            if (MoneysDollarsTpl == null)
            {
                MoneysDollarsTpl = DefaultValues.MoneysDollarsTpl;
                _needReSave = true;
            }
            if (MoneysRublesTpl == null)
            {
                MoneysRublesTpl = DefaultValues.MoneysRublesTpl;
                _needReSave = true;
            }
            if (MoneysEurosTpl == null)
            {
                MoneysEurosTpl = DefaultValues.MoneysEurosTpl;
                _needReSave = true;
            }
            if (CommonSkillMaxValue == 0)
            {
                CommonSkillMaxValue = DefaultValues.CommonSkillMaxValue;
                _needReSave = true;
            }
            if (ColorScheme == null)
            {
                ColorScheme = DefaultValues.ColorScheme;
                _needReSave = true;
            }
            if (Language == null)
            {
                Language = ExtMethods.WindowsCulture;
                _needReSave = true;
            }
            if (BannedItems == null)
            {
                BannedItems = DefaultValues.BannedItems;
                _needReSave = true;
            }
            if (FirstPrimaryWeaponSlotId == null)
            {
                FirstPrimaryWeaponSlotId = DefaultValues.FirstPrimaryWeaponSlotId;
                _needReSave = true;
            }
            if (HeadwearSlotId == null)
            {
                HeadwearSlotId = DefaultValues.HeadwearSlotId;
                _needReSave = true;
            }
            if (TacticalVestSlotId == null)
            {
                TacticalVestSlotId = DefaultValues.TacticalVestSlotId;
                _needReSave = true;
            }
            if (SecuredContainerSlotId == null)
            {
                SecuredContainerSlotId = DefaultValues.SecuredContainerSlotId;
                _needReSave = true;
            }
            if (BackpackSlotId == null)
            {
                BackpackSlotId = DefaultValues.BackpackSlotId;
                _needReSave = true;
            }
            if (EarpieceSlotId == null)
            {
                EarpieceSlotId = DefaultValues.EarpieceSlotId;
                _needReSave = true;
            }
            if (FaceCoverSlotId == null)
            {
                FaceCoverSlotId = DefaultValues.FaceCoverSlotId;
                _needReSave = true;
            }
            if (EyewearSlotId == null)
            {
                EyewearSlotId = DefaultValues.EyewearSlotId;
                _needReSave = true;
            }
            if (ArmorVestSlotId == null)
            {
                ArmorVestSlotId = DefaultValues.ArmorVestSlotId;
                _needReSave = true;
            }
            if (SecondPrimaryWeaponSlotId == null)
            {
                SecondPrimaryWeaponSlotId = DefaultValues.SecondPrimaryWeaponSlotId;
                _needReSave = true;
            }
            if (HolsterSlotId == null)
            {
                HolsterSlotId = DefaultValues.HolsterSlotId;
                _needReSave = true;
            }
            if (ScabbardSlotId == null)
            {
                ScabbardSlotId = DefaultValues.ScabbardSlotId;
                _needReSave = true;
            }
            if (ArmBandSlotId == null)
            {
                ArmBandSlotId = DefaultValues.ArmBandSlotId;
                _needReSave = true;
            }
            if (CheckUpdates == null)
            {
                CheckUpdates = DefaultValues.CheckUpdates;
                _needReSave = true;
            }
            if (BearDogtagTpl == null)
            {
                BearDogtagTpl = DefaultValues.BearDogtagTpl;
                _needReSave = true;
            }
            if (EndlessDevBackpackId == null)
            {
                EndlessDevBackpackId = DefaultValues.EndlessDevBackpackId;
                _needReSave = true;
            }
            if (FenceTraderId == null)
            {
                FenceTraderId = DefaultValues.FenceTraderId;
                _needReSave = true;
            }
            if (SkipMigrationTags == null)
            {
                SkipMigrationTags = [];
                _needReSave = true;
            }
            if (MannequinInventoryTpl == null)
            {
                MannequinInventoryTpl = DefaultValues.MannequinInventoryTpl;
                _needReSave = true;
            }
            if (HideoutAreaEquipmentPresetsType == 0)
            {
                HideoutAreaEquipmentPresetsType = DefaultValues.HideoutAreaEquipmentPresetsType;
                _needReSave = true;
            }
            return _needReSave;
        }

        private void CreateDefault()
        {
            ColorScheme = DefaultValues.ColorScheme;
            Language = "ch";
            ServerDirectory = DefaultValues.DefaultServerDirectory;
            DirsList = DefaultValues.GetDefaultDirsList(ServerDirectory);
            FilesList = DefaultValues.GetDefaultFilesList(ServerDirectory);
            CheckUpdates = DefaultValues.CheckUpdates;
            UsingModHelper = false;
            AutoAddMissingMasterings = false;
            AutoAddMissingScavSkills = false;
            PocketsContainerTpl = DefaultValues.PocketsContainerTpl;
            CommonSkillMaxValue = DefaultValues.CommonSkillMaxValue;
            PocketsSlotId = DefaultValues.PocketsSlotId;
            FirstPrimaryWeaponSlotId = DefaultValues.FirstPrimaryWeaponSlotId;
            HeadwearSlotId = DefaultValues.HeadwearSlotId;
            TacticalVestSlotId = DefaultValues.TacticalVestSlotId;
            SecuredContainerSlotId = DefaultValues.SecuredContainerSlotId;
            BackpackSlotId = DefaultValues.BackpackSlotId;
            EarpieceSlotId = DefaultValues.EarpieceSlotId;
            FaceCoverSlotId = DefaultValues.FaceCoverSlotId;
            EyewearSlotId = DefaultValues.EyewearSlotId;
            ArmorVestSlotId = DefaultValues.ArmorVestSlotId;
            SecondPrimaryWeaponSlotId = DefaultValues.SecondPrimaryWeaponSlotId;
            HolsterSlotId = DefaultValues.HolsterSlotId;
            ScabbardSlotId = DefaultValues.ScabbardSlotId;
            ArmBandSlotId = DefaultValues.ArmBandSlotId;
            MoneysDollarsTpl = DefaultValues.MoneysDollarsTpl;
            MoneysEurosTpl = DefaultValues.MoneysEurosTpl;
            MoneysRublesTpl = DefaultValues.MoneysRublesTpl;
            BannedItems = DefaultValues.BannedItems;
            IssuesAction = DefaultValues.DefaultIssuesAction;
            BearDogtagTpl = DefaultValues.BearDogtagTpl;
            EndlessDevBackpackId = DefaultValues.EndlessDevBackpackId;
            FenceTraderId = DefaultValues.FenceTraderId;
            SkipMigrationTags = [];
            MannequinInventoryTpl = DefaultValues.MannequinInventoryTpl;
            HideoutAreaEquipmentPresetsType = DefaultValues.HideoutAreaEquipmentPresetsType;
            Logger.Log($"Default configuration file created");
            Save();
        }
    }
}
