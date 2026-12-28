using Newtonsoft.Json;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ServerClasses
{
    public class TraderSuit : BindableEntity
    {
        [JsonProperty("_id")]
        public string Id { get; set; }

        [JsonProperty("suiteId")]
        public string SuiteId { get; set; }

        [JsonIgnore]
        public string LocalizedName =>
            AppData.ServerDatabase.LocalesGlobal.ContainsKey(SuiteId.Name()) ? AppData.ServerDatabase.LocalesGlobal[SuiteId.Name()] : SuiteId;

        [JsonIgnore]
        public bool CanEdit => AppData.ServerDatabase.GlobalCustomizationsLoaded &&
            !AppData.ServerDatabase.GlobalSuitIds.Contains(SuiteId);

        [JsonIgnore]
        public bool Boughted
        {
            get => AppData.ServerDatabase.GlobalSuitIds.Contains(SuiteId) ||
                AppData.Profile?.CustomisationUnlocks?.Any(x => x.Id == SuiteId) == true;
            set
            {
                if (!CanEdit || AppData.Profile?.CustomisationUnlocks == null)
                    return;
                if (value)
                {
                    if (!Boughted)
                        AppData.Profile.CustomisationUnlocks = [.. AppData.Profile.CustomisationUnlocks, new CustomisationUnlock(SuiteId)];
                }
                else
                {
                    if (AppData.Profile.CustomisationUnlocks.Any(x => x.IsSuitUnlock && x.Id == SuiteId))
                        AppData.Profile.CustomisationUnlocks = [.. AppData.Profile.CustomisationUnlocks.Where(x => !x.IsSuitUnlock || x.Id != SuiteId)];
                }
                OnPropertyChanged(nameof(Boughted));
            }
        }
    }
}
