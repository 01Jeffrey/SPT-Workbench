using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SPT_AKI_Profile_Editor.Core
{
    public sealed record MapBounds2D(double MinX, double MinY, double MaxX, double MaxY);

    public sealed record MapLayerInfo(string Name, string DisplayName, int Level, string SvgPath, MapBounds2D Bounds);

    public sealed record MapMarkerInfo(string Text, string Category, double X, double Y, double Z, string AssociatedItemId);

    public sealed class TacticalMapInfo
    {
        public string Id { get; init; }
        public string DisplayName { get; init; }
        public string Author { get; init; }
        public double CoordinateRotation { get; init; }
        public int DefaultLevel { get; init; }
        public MapBounds2D Bounds { get; init; }
        public List<MapLayerInfo> Layers { get; } = [];
        public List<MapMarkerInfo> Labels { get; } = [];
        public List<MapMarkerInfo> Markers { get; } = [];
        public List<int> Levels => Layers.Select(l => l.Level).Distinct().OrderBy(x => x).ToList();
    }

    public static class TacticalMapCatalog
    {
        private static readonly Dictionary<string, string> LayerNameZh = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Underground"] = "地下层", ["Basement"] = "地下室", ["Bunkers"] = "地下堡垒",
            ["Technical"] = "技术层", ["Ground"] = "地面层", ["Main"] = "主层",
            ["First"] = "一层", ["Second"] = "二层", ["Third"] = "三层",
            ["Fourth"] = "四层", ["Fifth"] = "五层"
        };

        private static Dictionary<string, string> zhDict;

        public static string MapsRoot => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Maps");

        public static string Translate(string text, string associatedItemId = null)
        {
            if (!string.IsNullOrWhiteSpace(associatedItemId) && AppData.ServerDatabase?.ItemsDB != null
                && AppData.ServerDatabase.ItemsDB.TryGetValue(associatedItemId, out var item)
                && !string.IsNullOrWhiteSpace(item?.LocalizedName))
                return item.LocalizedName;

            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            if (zhDict != null && zhDict.TryGetValue(text, out string zh) && !string.IsNullOrWhiteSpace(zh))
                return zh;
            foreach (var (k, v) in LayerNameZh)
                if (text.Contains(k, StringComparison.OrdinalIgnoreCase)) return v;
            return text;
        }

        public static List<TacticalMapInfo> LoadAll()
        {
            string root = MapsRoot;
            var list = new List<TacticalMapInfo>();
            if (!Directory.Exists(root)) return list;

            string zhPath = Path.Combine(root, "Chinese.json");
            if (zhDict == null && File.Exists(zhPath))
            {
                try { zhDict = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(zhPath, Encoding.UTF8)); }
                catch { zhDict = []; }
            }

            foreach (string file in Directory.GetFiles(root, "*.jsonc", SearchOption.AllDirectories).OrderBy(x => x))
            {
                try
                {
                    var obj = JObject.Parse(File.ReadAllText(file, Encoding.UTF8), new JsonLoadSettings { CommentHandling = CommentHandling.Ignore });
                    string rawName = (string)obj["DisplayName"] ?? Path.GetFileNameWithoutExtension(file);
                    var map = new TacticalMapInfo
                    {
                        Id = Path.GetFileNameWithoutExtension(file),
                        DisplayName = Translate(rawName),
                        Author = (string)obj["Author"] ?? string.Empty,
                        CoordinateRotation = (double?)obj["CoordinateRotation"] ?? 0,
                        DefaultLevel = (int?)obj["DefaultLevel"] ?? 0,
                        Bounds = ParseBounds(obj["Bounds"])
                    };
                    if (obj["Layers"] is JObject layers)
                    {
                        foreach (var prop in layers.Properties())
                        {
                            if (prop.Value is not JObject lobj) continue;
                            string imgRel = ((string)lobj["ImagePath"] ?? string.Empty).Replace('/', Path.DirectorySeparatorChar);
                            if (imgRel.StartsWith("Maps" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                imgRel = imgRel[5..];
                            string fullSvg = Path.Combine(root, imgRel);
                            if (!File.Exists(fullSvg)) continue;
                            int level = (int?)lobj["Level"] ?? 0;
                            map.Layers.Add(new MapLayerInfo(prop.Name, Translate(prop.Name), level, fullSvg, ParseBounds(lobj["ImageBounds"]) ?? map.Bounds));
                        }
                    }
                    ParseMarkers(obj["Labels"] as JArray, "Label", map.Labels);
                    ParseMarkers(obj["StaticMarkers"] as JArray, "Marker", map.Markers);
                    if (map.Layers.Count > 0) list.Add(map);
                }
                catch { }
            }
            return list;
        }

        private static MapBounds2D ParseBounds(JToken tok) => tok?["Min"] == null || tok["Max"] == null ? null
            : new((double)tok["Min"]["x"], (double)tok["Min"]["y"], (double)tok["Max"]["x"], (double)tok["Max"]["y"]);

        private static void ParseMarkers(JArray arr, string defaultCat, List<MapMarkerInfo> target)
        {
            if (arr == null) return;
            foreach (var item in arr.OfType<JObject>())
            {
                if (item["Position"] is not JObject pos) continue;
                target.Add(new MapMarkerInfo(
                    (string)item["Text"] ?? string.Empty,
                    (string)item["Category"] ?? defaultCat,
                    (double?)pos["x"] ?? 0,
                    (double?)pos["y"] ?? 0,
                    (double?)pos["z"] ?? 0,
                    (string)item["AssociatedItemId"]));
            }
        }

        public static (double U, double V) ProjectPoint(MapBounds2D bounds, double deg, double x, double y)
        {
            double w = bounds.MaxX - bounds.MinX;
            double h = bounds.MaxY - bounds.MinY;
            double midX = (bounds.MinX + bounds.MaxX) / 2.0;
            double midY = (bounds.MinY + bounds.MaxY) / 2.0;
            double rad = deg * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double dx = x - midX, dy = y - midY;
            double rx = dx * cos - dy * sin;
            double ry = dx * sin + dy * cos;
            double rotW = Math.Abs(h * sin) + Math.Abs(w * cos);
            double rotH = Math.Abs(h * cos) + Math.Abs(w * sin);
            return ((rx + rotW / 2.0) / rotW, (rotH / 2.0 - ry) / rotH);
        }
    }
}
