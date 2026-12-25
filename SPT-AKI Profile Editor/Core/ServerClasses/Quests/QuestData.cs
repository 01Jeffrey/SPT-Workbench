using Newtonsoft.Json;
using SPT_AKI_Profile_Editor.Core.Enums;
using System.Collections.Generic;

namespace SPT_AKI_Profile_Editor.Core.ServerClasses
{
    public class QuestData
    {
        [JsonProperty("_id")]
        public string Id { get; set; }

        [JsonProperty("traderId")]
        public string TraderId { get; set; }

        [JsonProperty("isStoryQuest")]
        public bool IsStoryQuest { get; set; }

        [JsonProperty("notDisplayedQuest")]
        public bool Hidden { get; set; }

        [JsonProperty("type")]
        public string Objective { get; set; }

        [JsonProperty("name")]
        public string NameKey { get; set; }

        [JsonIgnore]
        public string DisplayTitle { get; internal set; }

        [JsonIgnore]
        public bool IsStoryStep { get; internal set; }

        [JsonIgnore]
        public bool IsInternal => Hidden || IsStoryStep;

        [JsonProperty("conditions")]
        public QuestConditions Conditions { get; set; }

        public class QuestConditions
        {
            public List<QuestCondition> AvailableForStart { get; set; }

            public List<FinishCondition> AvailableForFinish { get; set; }

            public class FinishCondition
            {
                public string ConditionType { get; set; }
                // Only quest references are strings. Other objective types can hold arrays.
                public object Target { get; set; }
            }

            public class QuestCondition
            {
                [JsonConverter(typeof(SafeEnumConverter<QuestConditionType>))]
                [JsonProperty("conditionType")]
                public QuestConditionType Type { get; set; }

                [JsonProperty("compareMethod")]
                public string CompareMethod { get; set; }

                [JsonProperty("target")]
                public string Target { get; set; }

                [JsonProperty("value")]
                public float RequiredValue { get; set; }

                [JsonProperty("status")]
                public QuestStatus[] RequiredStatuses { get; set; }

                public bool CheckRequiredValue(float currentValue)
                {
                    return CompareMethod switch
                    {
                        ">=" => currentValue >= RequiredValue,
                        ">" => currentValue > RequiredValue,
                        "<=" => currentValue <= RequiredValue,
                        "<" => currentValue < RequiredValue,
                        "!=" => currentValue != RequiredValue,
                        "==" => currentValue == RequiredValue,
                        _ => true,
                    };
                }

                public int GetNearestValue()
                {
                    // Levels are discrete. Trader reputation uses GetNearestFloatValue instead.
                    return CompareMethod switch
                    {
                        ">=" => (int)System.Math.Ceiling(RequiredValue),
                        ">" or "!=" => (int)System.Math.Floor(RequiredValue) + 1,
                        "<=" => (int)System.Math.Floor(RequiredValue),
                        "<" => (int)System.Math.Ceiling(RequiredValue) - 1,
                        _ => (int)RequiredValue,
                    };
                }

                public float GetNearestFloatValue()
                {
                    return CompareMethod switch
                    {
                        ">=" => RequiredValue,
                        ">" => RequiredValue + 0.01f,
                        "<=" => RequiredValue,
                        "<" => RequiredValue - 0.01f,
                        "!=" => RequiredValue + 0.01f,
                        "==" => RequiredValue,
                        _ => RequiredValue,
                    };
                }
            }
        }
    }
}
