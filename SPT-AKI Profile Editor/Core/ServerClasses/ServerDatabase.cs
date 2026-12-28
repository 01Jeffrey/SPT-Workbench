using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.ServerClasses.Hideout;
using System;
using System.Collections.Generic;
using System.IO;

namespace SPT_AKI_Profile_Editor.Core.ServerClasses
{
    public class ServerDatabase : BindableEntity
    {
        private Dictionary<string, string> heads;
        private Dictionary<string, string> voices;
        private Dictionary<string, string> localesGlobal;
        private ServerGlobals serverGlobals;
        private Dictionary<string, TraderBase> traderInfos;
        private Dictionary<string, QuestData> questsData;
        private List<HideoutAreaInfo> hideoutAreaInfos;
        private Dictionary<string, TarkovItem> itemsDB;
        private Dictionary<string, string> pockets;
        private List<TraderSuit> traderSuits;
        private HashSet<string> globalCustomizationIds;
        private Handbook handbook;
        private HandbookHelper handbookHelper;

        public Dictionary<string, string> Heads
        {
            get => heads;
            set
            {
                heads = value;
                OnPropertyChanged(nameof(Heads));
            }
        }

        public Dictionary<string, string> Voices
        {
            get => voices;
            set
            {
                voices = value;
                OnPropertyChanged(nameof(Voices));
            }
        }

        public Dictionary<string, string> LocalesGlobal
        {
            get => localesGlobal;
            set
            {
                localesGlobal = value;
                OnPropertyChanged(nameof(LocalesGlobal));
            }
        }

        public ServerGlobals ServerGlobals
        {
            get => serverGlobals;
            set
            {
                serverGlobals = value;
                OnPropertyChanged(nameof(ServerGlobals));
            }
        }

        public Dictionary<string, TraderBase> TraderInfos
        {
            get => traderInfos;
            set
            {
                traderInfos = value;
                OnPropertyChanged(nameof(TraderInfos));
            }
        }

        public Dictionary<string, QuestData> QuestsData
        {
            get => questsData;
            set
            {
                questsData = value;
                OnPropertyChanged(nameof(QuestsData));
            }
        }

        public List<HideoutAreaInfo> HideoutAreaInfos
        {
            get => hideoutAreaInfos;
            set
            {
                hideoutAreaInfos = value;
                OnPropertyChanged(nameof(HideoutAreaInfos));
            }
        }

        public Dictionary<string, TarkovItem> ItemsDB
        {
            get => itemsDB;
            set
            {
                itemsDB = value;
                OnPropertyChanged(nameof(ItemsDB));
            }
        }

        public Dictionary<string, string> Pockets
        {
            get => pockets;
            set
            {
                pockets = value;
                OnPropertyChanged(nameof(Pockets));
            }
        }

        public List<TraderSuit> TraderSuits
        {
            get => traderSuits;
            set
            {
                traderSuits = value;
                OnPropertyChanged(nameof(TraderSuits));
            }
        }

        public Handbook Handbook
        {
            get => handbook;
            set
            {
                handbook = value;
                OnPropertyChanged(nameof(Handbook));
            }
        }

        public HandbookHelper HandbookHelper
        {
            get => handbookHelper;
            set
            {
                handbookHelper = value;
                OnPropertyChanged(nameof(HandbookHelper));
            }
        }

        public HideoutProduction[] HideoutProduction { get; set; }

        public bool GlobalCustomizationsLoaded => globalCustomizationIds != null;
        internal IReadOnlySet<string> GlobalSuitIds { get; private set; } = new HashSet<string>();
        internal IReadOnlySet<string> GlobalCustomizationIds => globalCustomizationIds
            ?? throw new InvalidDataException("无法读取全局外观授权，请检查 customisationStorage.json 并重新加载数据库。");

        // Replace both indexes together on every database load, including after a server switch.
        internal void LoadGlobalCustomizations(string path)
        {
            var ids = new HashSet<string>();
            var suits = new HashSet<string>();
            try
            {
                foreach (var entry in JArray.Parse(File.ReadAllText(path)))
                {
                    if (entry is not JObject grant || grant["id"]?.Type != JTokenType.String ||
                        grant["type"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)grant["id"]) ||
                        string.IsNullOrWhiteSpace((string)grant["type"]))
                        throw new InvalidDataException("无效的全局外观授权。");

                    string id = (string)grant["id"];
                    ids.Add(id);
                    if ((string)grant["type"] == "suite") suits.Add(id);
                }
                globalCustomizationIds = ids;
                GlobalSuitIds = suits;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                globalCustomizationIds = null;
                GlobalSuitIds = new HashSet<string>();
                Logger.Log($"ServerDatabase global customizations ({path}) loading error: {ex.Message}");
            }
            OnPropertyChanged(nameof(GlobalCustomizationsLoaded));
        }

        public void AcquireAllClothing()
        {
            foreach (var suit in TraderSuits)
                suit.Boughted = true;
        }
    }
}
