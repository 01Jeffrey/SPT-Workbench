using Newtonsoft.Json;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.ServerClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core.ProfileClasses
{
    public sealed class FlexibleInt64Converter : JsonConverter<long>
    {
        public override long ReadJson(JsonReader reader, Type objectType, long existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return 0;
            if (reader.TokenType == JsonToken.Integer) return Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture);
            if (reader.TokenType == JsonToken.Float) return (long)Math.Round(Convert.ToDouble(reader.Value, CultureInfo.InvariantCulture));
            if (reader.TokenType == JsonToken.String && double.TryParse(reader.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                return (long)Math.Round(d);
            return 0;
        }

        public override void WriteJson(JsonWriter writer, long value, JsonSerializer serializer)
            => writer.WriteValue(value);
    }

    public class CharacterQuest : BindableEntity
    {
        private QuestType type;
        private string qid;
        private long startTime;
        private QuestStatus status;

        [JsonProperty("qid")]
        public string Qid
        {
            get => qid;
            set
            {
                qid = value;
                OnPropertyChanged(nameof(Qid));
            }
        }

        [JsonProperty("startTime")]
        [JsonConverter(typeof(FlexibleInt64Converter))]
        public long StartTime
        {
            get => startTime;
            set
            {
                startTime = value;
                OnPropertyChanged(nameof(StartTime));
            }
        }

        [JsonConverter(typeof(SafeEnumConverter<QuestStatus>))]
        [JsonProperty("status")]
        public QuestStatus Status
        {
            get => status;
            set
            {
                var newStatus = value;
                if (!Type.GetAvailableStatuses().Contains(newStatus))
                    newStatus = GetNewStatus(newStatus);
                status = newStatus;
                StatusTimers ??= [];
                if (!StatusTimers.ContainsKey(newStatus))
                    StatusTimers.Add(newStatus, ExtMethods.GetTimestamp);
                AppData.Profile?.Characters?.Pmc?.SetupCraftForQuest(QuestQid, newStatus == QuestStatus.Success);
                OnPropertyChanged(nameof(Status));
            }
        }

        [JsonProperty("statusTimers")]
        public Dictionary<QuestStatus, double> StatusTimers { get; set; }

        [JsonIgnore]
        public string LocalizedTraderName
            => QuestLabels.Trader(QuestTrader);

        [JsonIgnore]
        public string LocalizedQuestName
        {
            get
            {
                if (QuestData?.DisplayTitle != null) return QuestData.DisplayTitle;
                var title = AppData.ServerDatabase.LocalesGlobal?.GetValueOrDefault(QuestQid.QuestName());
                if (!string.IsNullOrWhiteSpace(title)) return title;
                if (Type != QuestType.Standart && !string.IsNullOrWhiteSpace(QuestQid) && QuestQid != Qid)
                    return QuestQid;
                var suffix = Qid?.Length > 6 ? Qid[^6..] : Qid;
                return AppData.AppLocalization.GetLocalizedString("quest_ui_unknown") + " · " + suffix;
            }
        }

        [JsonIgnore]
        public bool IsInternal => QuestData?.IsInternal == true;

        [JsonIgnore]
        public QuestType Type
        {
            get => type;
            set
            {
                type = value;
                OnPropertyChanged(nameof(Type));
            }
        }

        [JsonIgnore]
        public string LocalizedQuestType => QuestData switch
        {
            { Hidden: true } => AppData.AppLocalization.GetLocalizedString("quest_ui_hidden"),
            { IsStoryStep: true } => AppData.AppLocalization.GetLocalizedString("quest_ui_steps"),
            { IsStoryQuest: true } => AppData.AppLocalization.GetLocalizedString("quest_ui_story"),
            _ => Type.LocalizedName()
        };

        [JsonIgnore]
        public string QuestTrader { get; set; } = "unknown";

        [JsonIgnore]
        public QuestData QuestData { get; set; }

        [JsonIgnore]
        public string QuestQid { get; set; } = "unknown";

        [JsonIgnore]
        public bool IsModdedQuest => Type switch
        {
            QuestType.Standart => !AppData.ServerDatabase.QuestsData.ContainsKey(Qid),
            _ => !AppData.ServerDatabase.LocalesGlobal.ContainsKey(QuestTrader.Nickname()),
        };

        private QuestStatus GetNewStatus(QuestStatus newStatus)
        {
            var suitableStatuses = Type.GetAvailableStatuses().Where(x => StatusIsSuitable(newStatus, x));
            newStatus = suitableStatuses.Any() ? suitableStatuses.First() : status;
            return newStatus;

            bool StatusIsSuitable(QuestStatus newStatus, QuestStatus x) => newStatus < status ? x > newStatus : x < newStatus;
        }
    }
}
