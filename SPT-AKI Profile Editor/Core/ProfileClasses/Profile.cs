using Newtonsoft.Json;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    public class Profile : BindableEntity
    {
        [JsonIgnore]
        public List<ModdedEntity> ModdedEntitiesForRemoving = [];

        private List<PendingMailItem> pendingMails = [];

        [JsonIgnore]
        public List<PendingMailItem> PendingMails
        {
            get => pendingMails;
            private set
            {
                pendingMails = value ?? [];
                OnPropertyChanged(nameof(PendingMails));
            }
        }

        private ProfileCharacters characters;
        private UserBuilds userBuilds;
        private int profileHash = 0;
        private CustomisationUnlock[] customisationUnlocks;

        [JsonProperty("characters")]
        public ProfileCharacters Characters
        {
            get => characters;
            set
            {
                characters = value;
                OnPropertyChanged(nameof(Characters));
                OnPropertyChanged(nameof(IsProfileEmpty));
            }
        }

        [JsonProperty("customisationUnlocks")]
        public CustomisationUnlock[] CustomisationUnlocks
        {
            get => customisationUnlocks;
            set
            {
                customisationUnlocks = value;
                OnPropertyChanged(nameof(CustomisationUnlocks));
            }
        }

        [JsonProperty("userbuilds")]
        public UserBuilds UserBuilds
        {
            get => userBuilds;
            set
            {
                userBuilds = value;
                OnPropertyChanged(nameof(UserBuilds));
            }
        }

        [JsonIgnore]
        public bool IsProfileEmpty => Characters?.Pmc?.Info == null;

        [JsonIgnore]
        public int ProfileHash => profileHash;

        internal string LoadedText { get; private set; }
        internal string LoadedPath { get; private set; }
        internal PrestigeEditor Prestige { get; private set; }
        internal TimeProvider Clock { get; set; } = TimeProvider.System;
        private RewardContext rewards;
        internal RewardContext Rewards => rewards ??= new RewardContext(this);
        internal TimeSpan? NextMailExpiry() => rewards?.NextMailExpiry();

        internal PrestigeEditor OpenPrestige() => Prestige ??= new PrestigeEditor(this,
            PrestigeTier.Load(ServerInstallation.Current(), AppData.ServerDatabase));

        public void Load(string path)
        {
            string fileText = File.ReadAllText(path);
            Profile profile = JsonConvert.DeserializeObject<Profile>(fileText);
            profile.Characters.Pmc.SetupHideoutProductions();
            profileHash = JsonConvert.SerializeObject(profile).ToString().GetHashCode();
            if (profile.Characters?.Pmc?.Quests != null)
                profile.Characters.Pmc.UpdateQuestsData();
            if (NeedToAddMissingScavCommonSkills())
            {
                profile.Characters.Scav.Skills.Common = [.. profile.Characters.Pmc.Skills.Common.Select(x => new CharacterSkill { Id = x.Id, Progress = 0 })];
            }
            if (NeedToAddMissingMasteringsSkills())
            {
                AddMissingMasteringSkills(profile.Characters.Pmc.Skills);
                AddMissingMasteringSkills(profile.Characters.Scav.Skills);
            }
            AddMisingHeadToServerDatabase(profile.Characters?.Pmc);
            AddMisingHeadToServerDatabase(profile.Characters?.Scav);
            ModdedEntitiesForRemoving.Clear();
            PendingMails = [];
            Characters = profile.Characters;
            CustomisationUnlocks = profile.customisationUnlocks;
            UserBuilds = profile.UserBuilds;
            LoadedPath = Path.GetFullPath(path);
            LoadedText = fileText;
            rewards = null;
            Prestige = null;
            OnPropertyChanged(nameof(LoadedText));

            static void AddMisingHeadToServerDatabase(Character character)
            {
                if (!string.IsNullOrEmpty(character?.Customization?.Head)
                && !AppData.ServerDatabase.Heads.Any(x => x.Key == character.Customization.Head))
                {
                    var existHeads = new Dictionary<string, string>(AppData.ServerDatabase.Heads)
                    {
                        { character.Customization.Head, character.Customization.Head }
                    };
                    AppData.ServerDatabase.Heads = existHeads;
                }
            }

            static void AddMissingMasteringSkills(CharacterSkills characterSkills)
            {
                if (characterSkills.Mastering.Length != AppData.ServerDatabase.ServerGlobals.Config.Mastering.Length)
                {
                    characterSkills.Mastering =
                    [
                        .. characterSkills.Mastering,
                        .. AppData.ServerDatabase.ServerGlobals.Config.Mastering
                            .Where(x => !characterSkills.Mastering.Any(y => y.Id == x.Name))
                            .Select(x => new CharacterSkill { Id = x.Name, Progress = 0 }),
                    ];
                }
            }

            bool NeedToAddMissingScavCommonSkills() => AppData.AppSettings.AutoAddMissingScavSkills
                && profile.Characters?.Pmc?.Skills?.Common != null
                && profile.Characters?.Scav?.Skills?.Common != null
                && profile.Characters.Scav.Skills.Common.Length == 0;

            bool NeedToAddMissingMasteringsSkills() => AppData.AppSettings.AutoAddMissingMasterings
                && profile.Characters?.Pmc?.Skills?.Mastering != null
                && profile.Characters?.Scav?.Skills?.Mastering != null;
        }

        public List<SaveException> Save(string targetPath, string savePath = null)
            => new ProfileSaver(this, AppData.AppSettings, AppData.ServerDatabase).Save(targetPath, savePath);

        public bool IsProfileChanged()
            => ModdedEntitiesForRemoving.Count != 0 ||
               Prestige?.Changed == true ||
               PendingMails.Count != 0 ||
               (ProfileHash != 0 && ProfileHash != JsonConvert.SerializeObject(this).GetHashCode());

        internal void EnsureUnchanged(string path, string source)
        {
            if (LoadedText != null && (source != LoadedText ||
                !string.Equals(LoadedPath, Path.GetFullPath(path), System.StringComparison.OrdinalIgnoreCase)))
                throw new IOException("存档已更换或已被其他程序修改。请重新载入后再操作。");
        }
    }
}
