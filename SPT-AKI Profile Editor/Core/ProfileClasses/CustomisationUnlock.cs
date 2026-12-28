using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    public class CustomisationUnlock(string id)
    {
        private const string suiteType = "suite";
        private const string unlockedInGameSource = "unlockedInGame";

        [JsonProperty("id")]
        public string Id { get; set; } = id;

        [JsonProperty("source")]
        public string Source { get; set; } = unlockedInGameSource;

        [JsonProperty("type")]
        public string Type { get; set; } = suiteType;

        [JsonExtensionData]
        private IDictionary<string, JToken> AdditionalData { get; set; }

        [JsonIgnore]
        public bool IsSuitUnlock => Type == suiteType;

        [JsonIgnore]
        public bool IsManualSuitUnlock => IsSuitUnlock && Source == unlockedInGameSource;

        // SPT ProfileHelper.AddHideoutCustomisationUnlock maps customization template parents to storage types.
        internal static string TypeFromParent(string parent) => parent switch
        {
            "67373f170eca6e03ab0d5391" => "floor",
            "67373f1e5a5ee73f2a081baf" => "wall",
            "673b3f595bf6b605c90fcdc2" => "ceiling",
            "67373f330eca6e03ab0d5394" => "shootingRangeMark",
            "675ff48ce8d2356707079617" => "mannequinPose",
            "6751848eba5968fd800a01d6" => "gesture",
            "6746fafabafff8500804880e" => "dogTag",
            "67584ea0ff58ff0e7909e435" => "environment",
            "5fc100cf95572123ae738483" => "voice",
            "5cd944ca1388ce03a44dc2a4" or "5cd944d01388ce000a659df9" => suiteType,
            "5cc085e214c02e000c6bea67" => "head",
            _ => null
        };
    }
}
