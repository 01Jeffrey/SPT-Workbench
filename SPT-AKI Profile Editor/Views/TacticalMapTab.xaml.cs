using SkiaSharp;
using SPT_AKI_Profile_Editor.Core;
using Svg.Skia;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class TacticalMapTab : UserControl
    {
        private sealed record LevelOption(int Level, string Label);

        private readonly Dictionary<string, BitmapSource> renderCache = [];
        private List<TacticalMapInfo> maps = [];
        private TacticalMapInfo currentMap;
        private int currentLevel;
        private double canvasW = 1600, canvasH = 900;
        private bool hasFittedViewport;
        private bool dragging;
        private Point dragStart;
        private double startTx, startTy;

        public TacticalMapTab()
        {
            InitializeComponent();
        }

        private void TacticalMapTab_Loaded(object sender, RoutedEventArgs e)
        {
            if (maps.Count > 0) return;
            maps = TacticalMapCatalog.LoadAll();
            MapSelector.ItemsSource = maps;
            if (maps.Count > 0)
                MapSelector.SelectedIndex = 0;
            else
                MapInfoText.Text = "未找到 Maps 地图资源目录。";
        }

        private void MapSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MapSelector.SelectedItem is not TacticalMapInfo map) return;
            currentMap = map;
            var levels = map.Levels.Select(lv =>
            {
                var names = map.Layers.Where(l => l.Level == lv).Select(l => l.DisplayName).Distinct();
                return new LevelOption(lv, $"L{lv} · {string.Join("/", names)}");
            }).ToList();
            LevelSelector.ItemsSource = levels;
            LevelSelector.SelectedItem = levels.FirstOrDefault(x => x.Level == map.DefaultLevel) ?? levels.FirstOrDefault();
        }

        private void LevelSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (currentMap == null || LevelSelector.SelectedItem is not LevelOption opt) return;
            currentLevel = opt.Level;
            RenderCurrentMap();
        }

        private void RenderCurrentMap()
        {
            if (currentMap == null) return;
            string cacheKey = $"{currentMap.Id}:{currentLevel}";
            if (!renderCache.TryGetValue(cacheKey, out var bmp))
            {
                bmp = BuildLayeredBitmap(currentMap, currentLevel);
                if (bmp != null) renderCache[cacheKey] = bmp;
            }
            if (bmp == null) return;
            MapImage.Source = bmp;
            canvasW = bmp.PixelWidth;
            canvasH = bmp.PixelHeight;
            MapImage.Width = canvasW;
            MapImage.Height = canvasH;
            OverlayCanvas.Width = canvasW;
            OverlayCanvas.Height = canvasH;
            MapHost.Width = canvasW;
            MapHost.Height = canvasH;
            RebuildOverlays();
            FitToViewport();
            MapInfoText.Text = $"{currentMap.DisplayName} · 当前楼层 L{currentLevel} · 地标 {currentMap.Labels.Count} / 点位 {currentMap.Markers.Count}（滚轮缩放，左键拖拽）";
        }

        private static SKRect ReadSvgViewBox(string svgPath, SKRect fallback)
        {
            try
            {
                string head = File.ReadAllText(svgPath);
                if (head.Length > 2000) head = head[..2000];
                var m = Regex.Match(head, @"viewBox\s*=\s*""([^""]+)""");
                if (m.Success)
                {
                    var parts = m.Groups[1].Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 4
                        && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                        && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float w)
                        && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float h)
                        && w > 0 && h > 0)
                        return new SKRect(x, y, x + w, y + h);
                }
            }
            catch { }
            return fallback;
        }

        private static BitmapSource BuildLayeredBitmap(TacticalMapInfo map, int selectedLevel)
        {
            var layers = map.Layers.Where(l => l.Level <= selectedLevel).OrderBy(l => l.Level).ToList();
            if (layers.Count == 0) layers = map.Layers;
            var svgs = new List<(MapLayerInfo Layer, SKSvg Svg, SKRect ViewBox)>();
            float refW = 0, refH = 0;
            try
            {
                foreach (var layer in layers)
                {
                    var svg = new SKSvg();
                    if (svg.Load(layer.SvgPath) != null && svg.Picture != null)
                    {
                        var vb = ReadSvgViewBox(layer.SvgPath, svg.Picture.CullRect);
                        if (vb.Width > refW) refW = vb.Width;
                        if (vb.Height > refH) refH = vb.Height;
                        svgs.Add((layer, svg, vb));
                    }
                    else svg.Dispose();
                }
                if (svgs.Count == 0 || refW <= 0 || refH <= 0) return null;

                const float maxSide = 2200f;
                float scale = Math.Min(maxSide / refW, maxSide / refH);
                int pxW = Math.Max(64, (int)Math.Ceiling(refW * scale));
                int pxH = Math.Max(64, (int)Math.Ceiling(refH * scale));

                var info = new SKImageInfo(pxW, pxH, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surface = SKSurface.Create(info);
                var canvas = surface.Canvas;
                canvas.Clear(new SKColor(18, 24, 34));

                foreach (var (layer, svg, vb) in svgs)
                {
                    if (vb.Width <= 0 || vb.Height <= 0) continue;
                    byte alpha = layer.Level == selectedLevel ? (byte)255 : (byte)85;
                    using var paint = new SKPaint { Color = new SKColor(255, 255, 255, alpha), IsAntialias = true };
                    canvas.Save();
                    canvas.Scale(pxW / vb.Width, pxH / vb.Height);
                    canvas.Translate(-vb.Left, -vb.Top);
                    canvas.DrawPicture(svg.Picture, paint);
                    canvas.Restore();
                }

                using var img = surface.Snapshot();
                using var pix = img.PeekPixels();
                var wb = new WriteableBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32, null);
                wb.WritePixels(new Int32Rect(0, 0, pxW, pxH), pix.GetPixels(), pix.RowBytes * pxH, pix.RowBytes);
                wb.Freeze();
                return wb;
            }
            finally
            {
                foreach (var (_, svg, _) in svgs) svg.Dispose();
            }
        }

        private void OverlayToggle_Changed(object sender, RoutedEventArgs e) => RebuildOverlays();

        private void MarkerFilterBox_TextChanged(object sender, TextChangedEventArgs e) => RebuildOverlays();

        private void RebuildOverlays()
        {
            if (OverlayCanvas == null || currentMap?.Bounds == null) return;
            OverlayCanvas.Children.Clear();
            string filter = MarkerFilterBox.Text?.Trim();
            bool hasFilter = !string.IsNullOrEmpty(filter);

            if (ShowLabelsCheck.IsChecked == true)
            {
                foreach (var lb in currentMap.Labels)
                {
                    string txt = TacticalMapCatalog.Translate(lb.Text);
                    if (string.IsNullOrWhiteSpace(txt) || (hasFilter && !txt.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    AddTag(lb.X, lb.Y, txt, "#CC162337", "#F2F6FC", 15, FontWeights.SemiBold);
                }
            }
            if (ShowMarkersCheck.IsChecked == true)
            {
                foreach (var mk in currentMap.Markers)
                {
                    string txt = TacticalMapCatalog.Translate(mk.Text, mk.AssociatedItemId);
                    if (string.IsNullOrWhiteSpace(txt) || (hasFilter && !txt.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    bool isDoor = string.Equals(mk.Category, "LockedDoor", StringComparison.OrdinalIgnoreCase);
                    AddTag(mk.X, mk.Y, (isDoor ? "🔑 " : "● ") + txt, isDoor ? "#D93B2A0C" : "#CC1B3A2C", isDoor ? "#FFE082" : "#A7F3D0", 13, FontWeights.Normal);
                }
            }
        }

        private void AddTag(double gx, double gy, string text, string bgHex, string fgHex, double fontSize, FontWeight weight)
        {
            var (u, v) = TacticalMapCatalog.ProjectPoint(currentMap.Bounds, currentMap.CoordinateRotation, gx, gy);
            if (u < -0.05 || u > 1.05 || v < -0.05 || v > 1.05) return;
            var border = new Border
            {
                Background = (SolidColorBrush)new BrushConverter().ConvertFromString(bgHex)!,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 2, 5, 2),
                Child = new TextBlock
                {
                    Text = text,
                    Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(fgHex)!,
                    FontSize = fontSize,
                    FontWeight = weight
                }
            };
            Canvas.SetLeft(border, u * canvasW);
            Canvas.SetTop(border, v * canvasH);
            OverlayCanvas.Children.Add(border);
        }

        private void ResetView_Click(object sender, RoutedEventArgs e) => FitToViewport();

        private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (currentMap != null && (!hasFittedViewport || e.PreviousSize.Width < 10))
                FitToViewport();
        }

        private void FitToViewport()
        {
            if (Viewport.ActualWidth <= 10 || Viewport.ActualHeight <= 10) return;
            hasFittedViewport = true;
            double vw = Viewport.ActualWidth;
            double vh = Viewport.ActualHeight;
            double s = Math.Min(vw / canvasW, vh / canvasH) * 0.96;
            s = Math.Clamp(s, 0.15, 4.0);
            MapScale.ScaleX = s;
            MapScale.ScaleY = s;
            MapTranslate.X = (vw - canvasW * s) / 2.0;
            MapTranslate.Y = (vh - canvasH * s) / 2.0;
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.18 : 1.0 / 1.18;
            double oldScale = MapScale.ScaleX;
            double newScale = Math.Clamp(oldScale * factor, 0.15, 6.0);
            var pos = e.GetPosition(Viewport);
            MapTranslate.X = pos.X - (pos.X - MapTranslate.X) * (newScale / oldScale);
            MapTranslate.Y = pos.Y - (pos.Y - MapTranslate.Y) * (newScale / oldScale);
            MapScale.ScaleX = newScale;
            MapScale.ScaleY = newScale;
            e.Handled = true;
        }

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            dragging = true;
            dragStart = e.GetPosition(Viewport);
            startTx = MapTranslate.X;
            startTy = MapTranslate.Y;
            Viewport.CaptureMouse();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            var cur = e.GetPosition(Viewport);
            MapTranslate.X = startTx + (cur.X - dragStart.X);
            MapTranslate.Y = startTy + (cur.Y - dragStart.Y);
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            dragging = false;
            Viewport.ReleaseMouseCapture();
        }
    }
}
