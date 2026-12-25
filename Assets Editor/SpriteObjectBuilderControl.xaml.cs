using Google.Protobuf;
using MaterialDesignThemes.Wpf;
using SixLabors.ImageSharp.Formats.Png;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class SpriteObjectBuilderControl : UserControl, INotifyPropertyChanged
    {
        public sealed class FrameData
        {
            public int FrameIndex { get; set; }
            public FrameGroup FrameGroup { get; set; }
            public int Direction { get; set; }
            public int Layer { get; set; }
            public int Addon { get; set; }
            public int Mount { get; set; }
            public Grid SpriteGrid { get; set; }
        }

        public sealed class AppearanceObject
        {
            public AppearanceObject()
            {
                FrameDataList = new List<FrameData>();
                SpriteImageData = new Dictionary<uint, BitmapImage>();
            }

            public Appearance Appearance { get; set; }
            public List<FrameData> FrameDataList { get; set; }
            public Dictionary<uint, BitmapImage> SpriteImageData { get; set; }
            public int ObjWidth { get; set; }
            public int ObjHeight { get; set; }

            public BitmapImage GetSpriteImage(uint spriteId) =>
                SpriteImageData.TryGetValue(spriteId, out BitmapImage image) ? image : null;

            public void SetSpriteImage(uint spriteId, BitmapImage image) => SpriteImageData[spriteId] = image;
        }

        private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tiff", ".tif" };

        private DatEditor _host;
        private int CurrentSprDir;
        private Appearances exportObjects = new();
        private uint exportSprCounter;
        private DispatcherTimer animationTimer;
        private List<FrameData> animationFrames;
        private List<BitmapSource> animationBitmaps;
        private int currentAnimationFrame;
        private bool isAnimationPlaying;
        private double animationSpeed = 1.0;
        private bool isLooping = true;
        private bool isApngMode;
        private bool _animationUpdatePending;
        private SnackbarMessageQueue _messageQueue = new(TimeSpan.FromSeconds(2));

        public SpriteObjectBuilderControl()
        {
            InitializeComponent();
            DataContext = this;
            InitializeAnimation();
            UpdateExportControls();
            Unloaded += SpriteObjectBuilderControl_Unloaded;
        }

        public AppearanceObject CurrentAppearanceObject { get; set; }

        public SnackbarMessageQueue MessageQueue
        {
            get => _messageQueue;
            set
            {
                _messageQueue = value;
                OnPropertyChanged(nameof(MessageQueue));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public void SetHost(DatEditor host) => _host = host;

        private void SpriteObjectBuilderControl_Unloaded(object sender, RoutedEventArgs e)
        {
            animationTimer?.Stop();
            if (animationTimer != null)
                animationTimer.Tick -= AnimationTimer_Tick;
            animationTimer = null;
            if (AnimationPreviewImage != null)
                AnimationPreviewImage.Source = null;
            animationBitmaps?.Clear();
            animationFrames = null;
        }

        private void InitializeAnimation()
        {
            // Normal priority — DispatcherTimer's default is Background, which gets
            // starved under any dispatcher load and produces visible frame jitter.
            animationTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(300) };
            animationTimer.Tick += AnimationTimer_Tick;
            animationFrames = new List<FrameData>();
        }

        private void ShowNotification(string message) =>
            MessageQueue.Enqueue(message, "CLOSE", _ => { }, null, false, true, TimeSpan.FromSeconds(2));

        private void CreateTemplate_Click(object sender, RoutedEventArgs e)
        {
            int objWidth = O_ObjectWidth.Value ?? 1;
            int objHeight = O_ObjectHeight.Value ?? 1;
            if (!isApngMode && !IsLegalObjectTileCount(objWidth, objHeight))
            {
                ShowNotification("Object width and height must be 1, 2, 3, 4, 6, or 12 tiles.");
                return;
            }

            CurrentAppearanceObject = new AppearanceObject
            {
                Appearance = new Appearance { Flags = new AppearanceFlags() },
                ObjWidth = objWidth,
                ObjHeight = objHeight,
            };

            int sprCount;
            int totalSprCount = 0;
            int frames;
            switch (OptionsComboBox.SelectedIndex)
            {
                case 0:
                    CurrentAppearanceObject.Appearance.AppearanceType = APPEARANCE_TYPE.AppearanceOutfit;
                    int direction = 4;
                    int groupCount = O_OutfitMoveFrame.Value > 0 ? 2 : 1;
                    int layerCount = O_OutfitLayers.IsChecked == true ? 2 : 1;
                    int mountCount = O_OutfitMounts.IsChecked == true ? 2 : 1;
                    int addonCount = O_OutfitAddon0.IsChecked == true ? 1 :
                        O_OutfitAddon1.IsChecked == true ? 2 :
                        O_OutfitAddon2.IsChecked == true ? 3 : 1;

                    for (int i = 0; i < groupCount; i++)
                    {
                        var frameGroup = new FrameGroup
                        {
                            SpriteInfo = new SpriteInfo(),
                            FixedFrameGroup = i == 0 ? FIXED_FRAME_GROUP.OutfitIdle : FIXED_FRAME_GROUP.OutfitMoving,
                        };
                        frames = i == 0 ? O_OutfitIdleFrame.Value ?? 1 : O_OutfitMoveFrame.Value ?? 0;
                        sprCount = frames * direction * layerCount * mountCount * addonCount;
                        frameGroup.SpriteInfo.Layers = (uint)layerCount;
                        frameGroup.SpriteInfo.PatternWidth = (uint)direction;
                        frameGroup.SpriteInfo.PatternHeight = (uint)addonCount;
                        frameGroup.SpriteInfo.PatternDepth = (uint)mountCount;
                        for (int s = 0; s < sprCount; s++)
                            frameGroup.SpriteInfo.SpriteId.Add((uint)(totalSprCount + s));
                        AddAnimation(frameGroup, frames, ANIMATION_ANIMATION_MODE.AnimationAsynchronized, ANIMATION_LOOP_TYPE.Infinite);
                        CurrentAppearanceObject.Appearance.FrameGroup.Add(frameGroup);
                        totalSprCount += sprCount;
                    }
                    break;

                case 1:
                    CurrentAppearanceObject.Appearance.AppearanceType = APPEARANCE_TYPE.AppearanceObject;
                    CreatePatternFrameGroup(ItemPatternWidth.Value ?? 1, ItemPatternHeight.Value ?? 1, ItemPatternDepth.Value ?? 1, O_ItemFrame.Value ?? 1, false, ref totalSprCount);
                    break;

                case 2:
                    CurrentAppearanceObject.Appearance.AppearanceType = APPEARANCE_TYPE.AppearanceEffect;
                    int effectLayers = O_EffectLayers.IsChecked == true ? 2 : 1;
                    CreatePatternFrameGroup(EffectPatternWidth.Value ?? 1, EffectPatternHeight.Value ?? 1, 1, O_EffectFrame.Value ?? 1, true, ref totalSprCount, effectLayers);
                    break;

                case 3:
                    CurrentAppearanceObject.Appearance.AppearanceType = APPEARANCE_TYPE.AppearanceMissile;
                    var missileFrameGroup = new FrameGroup
                    {
                        SpriteInfo = new SpriteInfo { Layers = 1, PatternWidth = 3, PatternHeight = 3, PatternDepth = 1 },
                        FixedFrameGroup = FIXED_FRAME_GROUP.ObjectInitial,
                    };
                    for (int s = 0; s < 9; s++)
                        missileFrameGroup.SpriteInfo.SpriteId.Add((uint)s);
                    CurrentAppearanceObject.Appearance.FrameGroup.Add(missileFrameGroup);
                    totalSprCount += 9;
                    break;

                case 4:
                    CurrentAppearanceObject.Appearance.AppearanceType = APPEARANCE_TYPE.AppearanceEffect;
                    int apngFrames = O_ApngFrame.Value ?? 1;
                    var apngFrameGroup = new FrameGroup
                    {
                        SpriteInfo = new SpriteInfo { Layers = 1, PatternWidth = 1, PatternHeight = 1, PatternDepth = 1 },
                        FixedFrameGroup = FIXED_FRAME_GROUP.ObjectInitial,
                    };
                    for (int s = 0; s < apngFrames; s++)
                        apngFrameGroup.SpriteInfo.SpriteId.Add((uint)s);
                    AddAnimation(apngFrameGroup, apngFrames, ANIMATION_ANIMATION_MODE.AnimationAsynchronized, ANIMATION_LOOP_TYPE.Counted, 1, (uint)(ApngFrameDelay.Value ?? 100));
                    CurrentAppearanceObject.Appearance.FrameGroup.Add(apngFrameGroup);
                    totalSprCount += apngFrames;
                    break;
            }

            MainWindow.Log(CurrentAppearanceObject.Appearance.ToString());
            SetViewerOptions();
            UpdateTimeline();
            ShowNotification($"Template created! Sprites: {totalSprCount}");
        }

        private void CreatePatternFrameGroup(int width, int height, int depth, int frames, bool effectMode, ref int totalSprCount, int layers = 1)
        {
            layers = Math.Max(1, layers);
            var frameGroup = new FrameGroup
            {
                SpriteInfo = new SpriteInfo
                {
                    Layers = (uint)layers,
                    PatternWidth = (uint)width,
                    PatternHeight = (uint)height,
                    PatternDepth = (uint)depth,
                },
                FixedFrameGroup = FIXED_FRAME_GROUP.ObjectInitial,
            };

            int sprCount = frames * width * height * depth * layers;
            for (int s = 0; s < sprCount; s++)
                frameGroup.SpriteInfo.SpriteId.Add((uint)s);

            AddAnimation(
                frameGroup,
                frames,
                effectMode ? ANIMATION_ANIMATION_MODE.AnimationAsynchronized : ANIMATION_ANIMATION_MODE.AnimationSynchronized,
                effectMode ? ANIMATION_LOOP_TYPE.Counted : ANIMATION_LOOP_TYPE.Infinite,
                effectMode ? 1u : 0u);

            CurrentAppearanceObject.Appearance.FrameGroup.Add(frameGroup);
            totalSprCount += sprCount;
        }

        private static void AddAnimation(FrameGroup frameGroup, int frames, ANIMATION_ANIMATION_MODE mode, ANIMATION_LOOP_TYPE loopType, uint loopCount = 0, uint delayMs = 300)
        {
            if (frames <= 1)
                return;

            var spriteAnimation = new SpriteAnimation
            {
                AnimationMode = mode,
                LoopType = loopType,
                LoopCount = loopCount,
            };
            for (int s = 0; s < frames; s++)
                spriteAnimation.SpritePhase.Add(new SpritePhase { DurationMin = delayMs, DurationMax = delayMs });
            frameGroup.SpriteInfo.Animation = spriteAnimation;
        }

        private void SetViewerOptions()
        {
            V_GroupSlider.Maximum = CurrentAppearanceObject.Appearance.FrameGroup.Count - 1;
            V_GroupSlider.Value = 0;
            V_AddonSlider.Value = 0;
            V_Mount.IsChecked = false;
            V_Layer.IsChecked = false;
            CurrentSprDir = 0;
            DirectionNorth.IsChecked = true;

            bool outfit = CurrentAppearanceObject.Appearance.AppearanceType == APPEARANCE_TYPE.AppearanceOutfit;
            V_AddonSlider.IsEnabled = outfit;
            DirectionNorth.IsEnabled = outfit;
            DirectionEast.IsEnabled = outfit;
            DirectionSouth.IsEnabled = outfit;
            DirectionWest.IsEnabled = outfit;
            V_Layer.IsEnabled = CurrentAppearanceObject.Appearance.FrameGroup[0].SpriteInfo.Layers > 1;
            V_AddonSlider.Maximum = outfit && CurrentAppearanceObject.Appearance.FrameGroup[0].SpriteInfo.PatternHeight > 0
                ? CurrentAppearanceObject.Appearance.FrameGroup[0].SpriteInfo.PatternHeight - 1
                : 0;
            V_Mount.IsEnabled = CurrentAppearanceObject.Appearance.FrameGroup[0].SpriteInfo.PatternDepth > 1;
        }

        private void OptionsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            isApngMode = OptionsComboBox?.SelectedIndex == 4;
            UpdateExportControls();
        }

        private void UpdateExportControls()
        {
            bool enableAppearanceExport = !isApngMode;
            if (ExportObject != null)
                ExportObject.IsEnabled = enableAppearanceExport;
            if (AddExportObject != null)
                AddExportObject.IsEnabled = enableAppearanceExport;
            if (AddExportObjectCounter != null)
                AddExportObjectCounter.IsEnabled = enableAppearanceExport;
            if (ExportApng != null)
            {
                ExportApng.Visibility = isApngMode ? Visibility.Visible : Visibility.Collapsed;
                ApngPanel.Visibility = isApngMode ? Visibility.Visible : Visibility.Collapsed;
                ApngFrameDelayCheck.Visibility = isApngMode ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void UpdateTimeline()
        {
            if (CurrentAppearanceObject?.Appearance?.FrameGroup?.Count > 0)
            {
                if (CurrentAppearanceObject.FrameDataList == null || CurrentAppearanceObject.FrameDataList.Count == 0)
                    CreateTimelineData();

                var filteredData = FilterFrameDataForDisplay();
                foreach (var frameData in filteredData)
                {
                    frameData.SpriteGrid?.Children.Clear();
                    frameData.SpriteGrid?.RowDefinitions.Clear();
                    frameData.SpriteGrid?.ColumnDefinitions.Clear();
                    frameData.SpriteGrid = CreateSpriteGrid(frameData.FrameGroup, frameData.FrameIndex, frameData.Direction, frameData.Layer, frameData.Addon, frameData.Mount);
                }

                TimelineFrames.ItemsSource = filteredData;
                UpdateAnimationFrames();
            }
            else
            {
                TimelineFrames.ItemsSource = new List<FrameData>();
                animationFrames = new List<FrameData>();
            }
        }

        private void CreateTimelineData()
        {
            var frameDataList = new List<FrameData>();
            if (CurrentAppearanceObject.Appearance?.FrameGroup?.Count == 0)
            {
                CurrentAppearanceObject.FrameDataList = frameDataList;
                return;
            }

            foreach (var frameGroup in CurrentAppearanceObject.Appearance.FrameGroup)
            {
                var spriteInfo = frameGroup.SpriteInfo;
                int frameCount = spriteInfo.Animation?.SpritePhase.Count ?? 1;
                if (frameCount < 1)
                    frameCount = 1;

                if (CurrentAppearanceObject.Appearance.AppearanceType == APPEARANCE_TYPE.AppearanceOutfit)
                {
                    int maxDirections = Math.Max(1, (int)spriteInfo.PatternWidth);
                    int maxAddons = Math.Max(1, (int)spriteInfo.PatternHeight);
                    int maxLayers = Math.Max(1, (int)spriteInfo.Layers);
                    int maxMounts = Math.Max(1, (int)spriteInfo.PatternDepth);

                    for (int direction = 0; direction < maxDirections; direction++)
                    for (int addon = 0; addon < maxAddons; addon++)
                    for (int layer = 0; layer < maxLayers; layer++)
                    for (int mount = 0; mount < maxMounts; mount++)
                    for (int frame = 0; frame < frameCount; frame++)
                        frameDataList.Add(new FrameData
                        {
                            FrameIndex = frame,
                            FrameGroup = frameGroup,
                            Direction = direction,
                            Layer = layer,
                            Addon = addon,
                            Mount = mount,
                            SpriteGrid = CreateSpriteGrid(frameGroup, frame, direction, layer, addon, mount),
                        });
                }
                else
                {
                    int maxLayers = Math.Max(1, (int)spriteInfo.Layers);
                    int maxPatternDepth = Math.Max(1, (int)spriteInfo.PatternDepth);
                    for (int layer = 0; layer < maxLayers; layer++)
                    for (int depth = 0; depth < maxPatternDepth; depth++)
                    for (int frame = 0; frame < frameCount; frame++)
                        frameDataList.Add(new FrameData
                        {
                            FrameIndex = frame,
                            FrameGroup = frameGroup,
                            Direction = 0,
                            Layer = layer,
                            Addon = 0,
                            Mount = depth,
                            SpriteGrid = CreateSpriteGrid(frameGroup, frame, 0, layer, 0, depth),
                        });
                }
            }

            CurrentAppearanceObject.FrameDataList = frameDataList;
        }

        private List<FrameData> FilterFrameDataForDisplay()
        {
            if (CurrentAppearanceObject?.FrameDataList == null)
                return new List<FrameData>();

            int selectedDirection = GetSelectedDirection();
            int selectedGroup = GetSelectedGroup();
            int selectedLayer = GetSelectedViewerLayer();
            int selectedAddon = GetSelectedViewerAddon();
            int selectedMount = GetSelectedViewerMount();
            var filteredData = new List<FrameData>();

            foreach (var frameData in CurrentAppearanceObject.FrameDataList)
            {
                int frameGroupIndex = CurrentAppearanceObject.Appearance.FrameGroup.IndexOf(frameData.FrameGroup);
                if (selectedGroup >= 0 && frameGroupIndex != selectedGroup)
                    continue;

                if (CurrentAppearanceObject.Appearance.AppearanceType == APPEARANCE_TYPE.AppearanceOutfit)
                {
                    if (frameData.Direction != selectedDirection || frameData.Layer != selectedLayer || frameData.Addon != selectedAddon || frameData.Mount != selectedMount)
                        continue;
                }
                else if (frameData.Direction != selectedDirection || frameData.Layer != selectedLayer || frameData.Addon != selectedAddon || frameData.Mount != selectedMount)
                    continue;

                filteredData.Add(frameData);
            }

            return filteredData;
        }

        private Grid CreateSpriteGrid(FrameGroup frameGroup, int frameIndex, int direction, int layer, int addon, int mount)
        {
            var grid = new Grid { ShowGridLines = true };
            var spriteInfo = frameGroup.SpriteInfo;
            int gridWidth;
            int gridHeight;

            if (CurrentAppearanceObject.Appearance.AppearanceType == APPEARANCE_TYPE.AppearanceOutfit)
            {
                gridWidth = 1;
                gridHeight = 1;
            }
            else
            {
                gridWidth = (int)spriteInfo.PatternHeight;
                gridHeight = (int)spriteInfo.PatternWidth;
            }

            byte spriteSize = GetSpriteSize();
            int cellWidth = !isApngMode ? spriteSize * CurrentAppearanceObject.ObjWidth : O_ObjectWidth?.Value ?? spriteSize;
            int cellHeight = !isApngMode ? spriteSize * CurrentAppearanceObject.ObjHeight : O_ObjectHeight?.Value ?? spriteSize;
            for (int i = 0; i < gridWidth; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(cellHeight) });
            for (int i = 0; i < gridHeight; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cellWidth) });

            if (CurrentAppearanceObject.Appearance.AppearanceType == APPEARANCE_TYPE.AppearanceOutfit)
                PopulateOutfitGrid(grid, frameGroup, frameIndex, direction, layer, addon, mount, gridWidth, gridHeight);
            else
                PopulateItemGrid(grid, frameGroup, frameIndex, layer, mount, gridWidth, gridHeight);

            return grid;
        }

        private void PopulateOutfitGrid(Grid grid, FrameGroup frameGroup, int frameIndex, int direction, int layer, int addon, int mount, int gridWidth, int gridHeight)
        {
            var spriteInfo = frameGroup.SpriteInfo;
            int index = GetModernSpriteIndex(frameGroup, layer, Math.Min(direction, (int)spriteInfo.PatternWidth - 1), Math.Min(addon, (int)spriteInfo.PatternHeight - 1), mount, frameIndex);
            if (index < spriteInfo.SpriteId.Count)
                CreateSpriteImageInGrid(grid, gridWidth, gridHeight, 1, (int)spriteInfo.SpriteId[index], index, frameGroup);
        }

        private void PopulateItemGrid(Grid grid, FrameGroup frameGroup, int frameIndex, int layer, int mount, int gridWidth, int gridHeight)
        {
            var spriteInfo = frameGroup.SpriteInfo;
            int counter = 1;
            for (int ph = 0; ph < spriteInfo.PatternHeight; ph++)
            {
                for (int pw = 0; pw < spriteInfo.PatternWidth; pw++)
                {
                    int index = GetModernSpriteIndex(frameGroup, layer, pw, ph, mount, frameIndex);
                    if (index < spriteInfo.SpriteId.Count)
                    {
                        CreateSpriteImageInGrid(grid, gridWidth, gridHeight, counter, (int)spriteInfo.SpriteId[index], index, frameGroup);
                        counter++;
                    }
                }
            }
        }

        private void CreateSpriteImageInGrid(Grid grid, int gridWidth, int gridHeight, int position, int spriteId, int index, FrameGroup frameGroup)
        {
            int row = (position - 1) / gridHeight;
            int col = (position - 1) % gridHeight;
            if (row >= grid.RowDefinitions.Count || col >= grid.ColumnDefinitions.Count)
                return;

            byte spriteSize = GetSpriteSize();
            int spriteWidth = !isApngMode ? spriteSize * CurrentAppearanceObject.ObjWidth : O_ObjectWidth?.Value ?? spriteSize;
            int spriteHeight = !isApngMode ? spriteSize * CurrentAppearanceObject.ObjHeight : O_ObjectHeight?.Value ?? spriteSize;
            BitmapImage imageSource = CurrentAppearanceObject?.SpriteImageData != null &&
                CurrentAppearanceObject.SpriteImageData.ContainsKey((uint)spriteId)
                    ? CurrentAppearanceObject.SpriteImageData[(uint)spriteId]
                    : CreatePlaceholderImage(spriteWidth, spriteHeight);

            var image = new Image
            {
                Width = spriteWidth,
                Height = spriteHeight,
                Source = imageSource,
                Stretch = Stretch.Uniform,
                Tag = index,
                ToolTip = spriteId.ToString(),
                AllowDrop = true,
                DataContext = new SpriteSlotContext { FrameGroup = frameGroup, Index = index, Position = position, Row = row, Col = col },
            };
            image.Drop += SpriteImage_Drop;
            image.DragOver += SpriteImage_DragOver;
            image.DragEnter += SpriteImage_DragEnter;
            image.DragLeave += SpriteImage_DragLeave;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Grid.SetRow(image, row);
            Grid.SetColumn(image, col);
            grid.Children.Add(image);
        }

        private int GetModernSpriteIndex(FrameGroup frameGroup, int layer, int patternX, int patternY, int patternZ, int frames)
        {
            var spriteInfo = frameGroup.SpriteInfo;
            int index = 0;
            if (spriteInfo.Animation != null && frames < spriteInfo.Animation.SpritePhase.Count)
                index = frames;
            index = index * (int)spriteInfo.PatternDepth + patternZ;
            index = index * (int)spriteInfo.PatternHeight + patternY;
            index = index * (int)spriteInfo.PatternWidth + patternX;
            index = index * (int)spriteInfo.Layers + layer;
            return Math.Min(index, (int)spriteInfo.SpriteId.Count - 1);
        }

        private int GetSelectedDirection()
        {
            if (DirectionNorth.IsChecked == true) CurrentSprDir = 0;
            else if (DirectionEast.IsChecked == true) CurrentSprDir = 1;
            else if (DirectionSouth.IsChecked == true) CurrentSprDir = 2;
            else if (DirectionWest.IsChecked == true) CurrentSprDir = 3;
            return CurrentSprDir;
        }

        private int GetSelectedGroup() => (int)V_GroupSlider.Value;
        private int GetSelectedViewerLayer() => V_Layer?.IsChecked == true ? 1 : 0;
        private int GetSelectedViewerAddon() => (int)V_AddonSlider.Value;
        private int GetSelectedViewerMount() => V_Mount?.IsChecked == true ? 1 : 0;

        private void ViewerFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (CurrentAppearanceObject?.Appearance != null)
                UpdateTimeline();
        }

        private void ViewerSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (CurrentAppearanceObject?.Appearance != null)
                UpdateTimeline();
        }

        private void SpriteImage_DragEnter(object sender, DragEventArgs e)
        {
            if (HasSpriteDropData(e))
            {
                e.Effects = DragDropEffects.Copy;
                if (sender is Image image)
                    image.Opacity = 0.7;
            }
            else
                e.Effects = DragDropEffects.None;
        }

        private void SpriteImage_DragOver(object sender, DragEventArgs e) =>
            e.Effects = HasSpriteDropData(e) ? DragDropEffects.Copy : DragDropEffects.None;

        private void SpriteImage_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Image image)
                image.Opacity = 1.0;
        }

        private void SpriteImage_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (sender is not Image image || image.DataContext is not SpriteSlotContext frameData)
                    return;

                SpriteItem spriteItem = GetFirstSpriteItem(e);
                if (spriteItem?.Image?.Source == null)
                    return;

                if (!ValidateSpriteSize(spriteItem, image))
                {
                    ShowNotification("Sprite size doesn't match the expected size for this slot.");
                    return;
                }

                HandleModernSpriteDrop(frameData.FrameGroup, frameData.Index);
                image.Source = spriteItem.Image.Source;
                image.ToolTip = $"Sprite ID: {frameData.Index}";
                var bitmapImage = ConvertImageSourceToBitmapImage(spriteItem.Image.Source);
                if (bitmapImage != null)
                    CurrentAppearanceObject.SetSpriteImage((uint)frameData.Index, bitmapImage);

                ShowNotification($"Sprite dropped successfully at position {frameData.Position}!");
            }
            catch (OutOfMemoryException ex)
            {
                ShowNotification($"Out of memory error: {ex.Message}. Try using smaller sprites or restart the application.");
            }
            catch (Exception ex)
            {
                ShowNotification($"Error dropping sprite: {ex.Message}");
            }
            finally
            {
                if (sender is Image image)
                    image.Opacity = 1.0;
            }
        }

        private static bool ValidateSpriteSize(SpriteItem spriteItem, Image targetImage) =>
            Math.Abs(spriteItem.Width - targetImage.Width) < 1 && Math.Abs(spriteItem.Height - targetImage.Height) < 1;

        private static void HandleModernSpriteDrop(FrameGroup frameGroup, int targetIndex)
        {
            if (targetIndex < frameGroup.SpriteInfo.SpriteId.Count)
                frameGroup.SpriteInfo.SpriteId[targetIndex] = (uint)targetIndex;
        }

        private void SpritesheetDrop_DragEnter(object sender, DragEventArgs e)
        {
            if (HasBulkDropData(e))
            {
                e.Effects = DragDropEffects.Copy;
                if (sender is Border border)
                {
                    border.Background = new SolidColorBrush(Colors.LightBlue);
                    border.Opacity = 0.7;
                }
            }
            else
                e.Effects = DragDropEffects.None;

            e.Handled = true;
        }

        private void SpritesheetDrop_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = HasBulkDropData(e) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void SpritesheetDrop_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                border.Background = (Brush)FindResource("MaterialDesignCardBackground");
                border.Opacity = 1.0;
            }

            e.Handled = true;
        }

        private void SpritesheetDrop_Drop(object sender, DragEventArgs e)
        {
            if (sender is Border border)
            {
                border.Background = (Brush)FindResource("MaterialDesignCardBackground");
                border.Opacity = 1.0;
            }

            try
            {
                List<SpriteItem> itemsList = GetSpriteItems(e);
                if (itemsList.Count > 1)
                {
                    EnsureApngTemplateFromDrop(itemsList);
                    HandleSpritesheetFromSprites(itemsList);
                    return;
                }

                if (itemsList.Count == 1)
                {
                    EnsureApngTemplateFromDrop(itemsList[0]);
                    HandleSpritesheetFromSprite(itemsList[0]);
                    return;
                }

                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                {
                    var imagePaths = paths.Where(IsImageFilePath).ToArray();
                    if (imagePaths.Length == 0)
                    {
                        ShowNotification("No image files (e.g. .png, .jpg) in the drop. Drag image files or sprites from the list.");
                        return;
                    }

                    var fileItems = imagePaths.Select(CreateSpriteItemFromFile).Where(item => item != null).ToList();
                    if (fileItems.Count > 1)
                    {
                        EnsureApngTemplateFromDrop(fileItems);
                        HandleSpritesheetFromSprites(fileItems);
                    }
                    else if (fileItems.Count == 1)
                    {
                        EnsureApngTemplateFromDrop(fileItems[0]);
                        HandleSpritesheetFromSprite(fileItems[0]);
                    }
                    else
                        ShowNotification("Could not load any images from the dropped files.");
                    return;
                }

                ShowNotification("Please drag a sprite from the sprite list or image files from Windows Explorer");
            }
            catch (Exception ex)
            {
                ShowNotification($"Error processing spritesheet: {ex.Message}");
            }

            e.Handled = true;
        }

        private void EnsureApngTemplateFromDrop(SpriteItem singleItem)
        {
            if (!isApngMode)
                return;

            if (HasTemplate())
                return;

            var (frameCount, frameWidth, frameHeight) = InferApngDimensionsFromSpritesheet((int)singleItem.Width, (int)singleItem.Height);
            CreateApngTemplateFromDrop(frameCount, frameWidth, frameHeight);
        }

        private void EnsureApngTemplateFromDrop(List<SpriteItem> itemsList)
        {
            if (!isApngMode || itemsList == null || itemsList.Count == 0)
                return;

            if (HasTemplate())
                return;

            var first = itemsList[0];
            CreateApngTemplateFromDrop(itemsList.Count, (int)first.Width, (int)first.Height);
        }

        private void CreateApngTemplateFromDrop(int frameCount, int frameWidth, int frameHeight)
        {
            O_ObjectWidth.Value = frameWidth;
            O_ObjectHeight.Value = frameHeight;
            O_ApngFrame.Value = frameCount;
            CurrentAppearanceObject = new AppearanceObject
            {
                Appearance = new Appearance { Flags = new AppearanceFlags(), AppearanceType = APPEARANCE_TYPE.AppearanceEffect },
                ObjWidth = frameWidth,
                ObjHeight = frameHeight,
            };

            var apngFrameGroup = new FrameGroup
            {
                SpriteInfo = new SpriteInfo { Layers = 1, PatternWidth = 1, PatternHeight = 1, PatternDepth = 1 },
                FixedFrameGroup = FIXED_FRAME_GROUP.ObjectInitial,
            };
            for (int s = 0; s < frameCount; s++)
                apngFrameGroup.SpriteInfo.SpriteId.Add((uint)s);
            AddAnimation(apngFrameGroup, frameCount, ANIMATION_ANIMATION_MODE.AnimationAsynchronized, ANIMATION_LOOP_TYPE.Counted, 1, (uint)(ApngFrameDelay.Value ?? 100));
            CurrentAppearanceObject.Appearance.FrameGroup.Add(apngFrameGroup);
            SetViewerOptions();
            UpdateTimeline();
            ShowNotification($"APNG template created: {frameCount} frames, {frameWidth}x{frameHeight}");
        }

        private static (int frameCount, int frameWidth, int frameHeight) InferApngDimensionsFromSpritesheet(int sheetWidth, int sheetHeight)
        {
            int defaultFrameSize = Sprite.DefaultSize;
            int frameCount = (sheetWidth / defaultFrameSize) * (sheetHeight / defaultFrameSize);
            return frameCount <= 0 ? (1, sheetWidth, sheetHeight) : (frameCount, defaultFrameSize, defaultFrameSize);
        }

        private int CalculateTemplateSpriteCount(FrameGroup frameGroup)
        {
            if (frameGroup?.SpriteInfo == null)
                return 0;

            var spriteInfo = frameGroup.SpriteInfo;
            int patternFrames = spriteInfo.Animation?.SpritePhase.Count ?? 1;
            if (patternFrames < 1)
                patternFrames = 1;

            return (int)(spriteInfo.PatternWidth * spriteInfo.PatternHeight * spriteInfo.Layers * spriteInfo.PatternDepth) * patternFrames;
        }

        private void HandleSpritesheetFromSprite(SpriteItem spriteItem)
        {
            try
            {
                if (!HasTemplate())
                {
                    ShowNotification("Please create a template first before dropping a spritesheet.");
                    return;
                }

                int spritesheetWidth = (int)spriteItem.Width;
                int spritesheetHeight = (int)spriteItem.Height;
                int spriteWidth = GetExpectedSpriteWidth();
                int spriteHeight = GetExpectedSpriteHeight();
                int spritesPerRow = spritesheetWidth / spriteWidth;
                int spritesPerColumn = spritesheetHeight / spriteHeight;
                int totalSpritesInSheet = spritesPerRow * spritesPerColumn;
                int maxSpritesNeeded = GetMaxSpritesNeeded();

                if (spritesPerRow == 0 || spritesPerColumn == 0)
                {
                    ShowNotification($"Spritesheet dimensions ({spritesheetWidth}x{spritesheetHeight}) are too small for sprite size ({spriteWidth}x{spriteHeight}).");
                    return;
                }

                int skipCount = Math.Max(0, Math.Min(O_DropSkip.Value ?? 0, totalSpritesInSheet - 1));
                string resetMode = O_DropReset.IsChecked == true ? "Reset and replace" : "Continue after existing";
                var result = MessageBox.Show(
                    $"Spritesheet: {spritesheetWidth}x{spritesheetHeight}\n" +
                    $"Sprite size: {spriteWidth}x{spriteHeight}\n" +
                    $"Sprites in sheet: {totalSpritesInSheet} ({spritesPerRow}x{spritesPerColumn})\n" +
                    DescribeImportTarget(maxSpritesNeeded) +
                    $"Skip count: {skipCount}\n" +
                    $"Mode: {resetMode}\n\n" +
                    $"This will slice the spritesheet and fill the timeline. Continue?",
                    "Confirm Spritesheet Import",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    ShowNotification("Spritesheet import cancelled.");
                    return;
                }

                using var spritesheetBitmap = ConvertImageSourceToBitmap(spriteItem.Image.Source);
                if (spritesheetBitmap == null)
                {
                    ShowNotification("Failed to convert sprite to bitmap for slicing.");
                    return;
                }

                ResetIfRequested();
                int currentSpriteId = GetStartSpriteIndex();
                int currentSprite = 0;
                int spritesProcessed = 0;
                int importLimit = GetImportLimit(maxSpritesNeeded, currentSpriteId);
                for (int row = 0; row < spritesPerColumn; row++)
                {
                    for (int col = 0; col < spritesPerRow; col++)
                    {
                        if (spritesProcessed >= importLimit)
                            break;

                        if (currentSprite < skipCount)
                        {
                            currentSprite++;
                            continue;
                        }

                        try
                        {
                            var sourceRect = new System.Drawing.Rectangle(
                                col * spriteWidth,
                                row * spriteHeight,
                                spriteWidth,
                                spriteHeight);

                            using var spriteBitmap = spritesheetBitmap.Clone(sourceRect, spritesheetBitmap.PixelFormat);
                            var spriteBitmapImage = ConvertBitmapToBitmapImage(spriteBitmap);
                            if (spriteBitmapImage != null)
                            {
                                StoreImportedSprite(currentSpriteId, spriteBitmapImage);
                                spritesProcessed++;
                                currentSpriteId++;
                            }
                        }
                        catch (Exception ex)
                        {
                            MainWindow.Log($"Error processing sprite at ({row}, {col}): {ex.Message}");
                        }

                        currentSprite++;
                    }

                    if (spritesProcessed >= importLimit)
                        break;
                }

                CurrentAppearanceObject.FrameDataList?.Clear();
                UpdateTimeline();
                ShowNotification($"Successfully imported {spritesProcessed} sprites from spritesheet!");
            }
            catch (OutOfMemoryException ex)
            {
                ShowNotification($"Out of memory error: {ex.Message}. Please try with a smaller spritesheet.");
            }
            catch (Exception ex)
            {
                ShowNotification($"Error processing spritesheet: {ex.Message}");
            }
        }

        private void HandleSpritesheetFromSprites(List<SpriteItem> spriteItems)
        {
            try
            {
                if (spriteItems == null || spriteItems.Count == 0)
                {
                    ShowNotification("No sprites to import.");
                    return;
                }

                if (!HasTemplate())
                {
                    ShowNotification("Please create a template first before dropping sprites.");
                    return;
                }

                int spriteWidth = GetExpectedSpriteWidth();
                int spriteHeight = GetExpectedSpriteHeight();
                int maxSpritesNeeded = GetMaxSpritesNeeded();
                int skipCount = Math.Max(0, Math.Min(O_DropSkip.Value ?? 0, spriteItems.Count - 1));
                string resetMode = O_DropReset.IsChecked == true ? "Reset and replace" : "Continue after existing";
                var result = MessageBox.Show(
                    $"Sprites selected: {spriteItems.Count}\n" +
                    $"Sprite size: {spriteWidth}x{spriteHeight}\n" +
                    DescribeImportTarget(maxSpritesNeeded) +
                    $"Skip count: {skipCount}\n" +
                    $"Mode: {resetMode}\n\n" +
                    $"This will fill the timeline in selection order. Continue?",
                    "Confirm Sprite Import",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    ShowNotification("Sprite import cancelled.");
                    return;
                }

                ResetIfRequested();
                int currentSpriteId = GetStartSpriteIndex();
                int currentSprite = 0;
                int spritesProcessed = 0;
                int spritesSkipped = 0;
                int importLimit = GetImportLimit(maxSpritesNeeded, currentSpriteId);
                foreach (var spriteItem in spriteItems)
                {
                    if (spritesProcessed >= importLimit)
                        break;

                    if (currentSprite < skipCount)
                    {
                        currentSprite++;
                        continue;
                    }

                    if (spriteItem?.Image?.Source == null ||
                        Math.Abs(spriteItem.Width - spriteWidth) > 0.01 ||
                        Math.Abs(spriteItem.Height - spriteHeight) > 0.01)
                    {
                        spritesSkipped++;
                        currentSprite++;
                        continue;
                    }

                    var spriteBitmapImage = ConvertImageSourceToBitmapImage(spriteItem.Image.Source);
                    if (spriteBitmapImage == null)
                    {
                        spritesSkipped++;
                        currentSprite++;
                        continue;
                    }

                    StoreImportedSprite(currentSpriteId, spriteBitmapImage);
                    spritesProcessed++;
                    currentSpriteId++;
                    currentSprite++;
                }

                CurrentAppearanceObject.FrameDataList?.Clear();
                UpdateTimeline();
                ShowNotification(spritesSkipped > 0
                    ? $"Imported {spritesProcessed} sprites. Skipped {spritesSkipped} due to size/data mismatch."
                    : $"Successfully imported {spritesProcessed} sprites.");
            }
            catch (Exception ex)
            {
                ShowNotification($"Error processing sprites: {ex.Message}");
            }
        }

        private bool HasTemplate() =>
            CurrentAppearanceObject?.Appearance?.FrameGroup != null &&
            CurrentAppearanceObject.FrameDataList != null &&
            CurrentAppearanceObject.FrameDataList.Count > 0;

        private int GetMaxSpritesNeeded()
        {
            int maxSpritesNeeded = 0;
            foreach (var frameGroup in CurrentAppearanceObject.Appearance.FrameGroup)
            {
                if (frameGroup?.SpriteInfo?.SpriteId == null)
                    continue;

                maxSpritesNeeded += O_DropReset.IsChecked != true
                    ? CalculateTemplateSpriteCount(frameGroup)
                    : frameGroup.SpriteInfo.SpriteId.Count;
            }

            return maxSpritesNeeded;
        }

        private int GetExpectedSpriteWidth() =>
            !isApngMode ? CurrentAppearanceObject.ObjWidth * GetSpriteSize() : O_ObjectWidth?.Value ?? GetSpriteSize();

        private int GetExpectedSpriteHeight() =>
            !isApngMode ? CurrentAppearanceObject.ObjHeight * GetSpriteSize() : O_ObjectHeight?.Value ?? GetSpriteSize();

        private void ResetIfRequested()
        {
            if (O_DropReset.IsChecked != true)
                return;

            CurrentAppearanceObject.SpriteImageData?.Clear();
            bool keepLayerSlots = TryGetEffectLayerImport(out _, out _);
            foreach (var frameGroup in CurrentAppearanceObject.Appearance.FrameGroup)
            {
                var spriteIds = frameGroup.SpriteInfo?.SpriteId;
                if (spriteIds == null)
                    continue;

                if (!keepLayerSlots)
                {
                    spriteIds.Clear();
                    continue;
                }

                int count = CalculateTemplateSpriteCount(frameGroup);
                spriteIds.Clear();
                for (int i = 0; i < count; i++)
                    spriteIds.Add((uint)i);
            }
        }

        private int GetStartSpriteIndex()
        {
            if (O_DropReset.IsChecked == true || CurrentAppearanceObject.SpriteImageData == null || CurrentAppearanceObject.SpriteImageData.Count == 0)
                return 0;

            if (!TryGetEffectLayerImport(out _, out int layerSlots))
                return CurrentAppearanceObject.SpriteImageData.Count;

            int filled = 0;
            while (filled < layerSlots && CurrentAppearanceObject.SpriteImageData.ContainsKey((uint)MapImportIndex(filled)))
                filled++;
            return filled;
        }

        private int GetImportLimit(int maxSpritesNeeded, int startIndex)
        {
            if (isApngMode)
                return maxSpritesNeeded;
            if (TryGetEffectLayerImport(out _, out int layerSlots))
                return Math.Max(0, layerSlots - startIndex);
            return int.MaxValue;
        }

        private string DescribeImportTarget(int maxSpritesNeeded)
        {
            if (!TryGetEffectLayerImport(out int layer, out int layerSlots))
                return $"Sprites needed: {maxSpritesNeeded}\n";

            int remaining = O_DropReset.IsChecked == true ? layerSlots : Math.Max(0, layerSlots - GetStartSpriteIndex());
            string which = layer == 0 ? "back" : "front";
            return $"Layer: {which}\nSprites for this layer: {remaining}\n";
        }

        /// <summary>
        /// Effect layers are the fastest sprite index. A dropped sheet fills the layer
        /// currently shown in the viewer, in frame order, instead of interleaving layers.
        /// </summary>
        private bool TryGetEffectLayerImport(out int layer, out int layerSlots)
        {
            layer = 0;
            layerSlots = 0;
            if (isApngMode || CurrentAppearanceObject?.Appearance?.AppearanceType != APPEARANCE_TYPE.AppearanceEffect)
                return false;
            if (CurrentAppearanceObject.Appearance.FrameGroup.Count == 0)
                return false;

            var info = CurrentAppearanceObject.Appearance.FrameGroup[GetSelectedGroup()].SpriteInfo;
            if (info == null || info.Layers <= 1)
                return false;

            layer = Math.Clamp(GetSelectedViewerLayer(), 0, (int)info.Layers - 1);
            int frames = info.Animation?.SpritePhase.Count ?? 1;
            if (frames < 1)
                frames = 1;
            layerSlots = frames
                * Math.Max(1, (int)info.PatternWidth)
                * Math.Max(1, (int)info.PatternHeight)
                * Math.Max(1, (int)info.PatternDepth);
            return true;
        }

        private int MapImportIndex(int ordinal)
        {
            if (!TryGetEffectLayerImport(out int layer, out _))
                return ordinal;

            var info = CurrentAppearanceObject.Appearance.FrameGroup[GetSelectedGroup()].SpriteInfo;
            int layers = Math.Max(1, (int)info.Layers);
            int width = Math.Max(1, (int)info.PatternWidth);
            int height = Math.Max(1, (int)info.PatternHeight);
            int depth = Math.Max(1, (int)info.PatternDepth);
            int perFrame = depth * height * width;
            int frame = ordinal / perFrame;
            int rem = ordinal % perFrame;
            int z = rem / (height * width);
            rem %= height * width;
            int y = rem / width;
            int x = rem % width;
            return (((frame * depth + z) * height + y) * width + x) * layers + layer;
        }

        private void StoreImportedSprite(int spriteId, BitmapImage image)
        {
            int storageIndex = MapImportIndex(spriteId);
            var spriteIdList = CurrentAppearanceObject.Appearance.FrameGroup[GetSelectedGroup()].SpriteInfo.SpriteId;
            while (spriteIdList.Count <= storageIndex)
                spriteIdList.Add((uint)spriteIdList.Count);
            int actualSpriteId = (int)spriteIdList[storageIndex];
            CurrentAppearanceObject.SetSpriteImage((uint)actualSpriteId, image);
            spriteIdList[storageIndex] = (uint)storageIndex;
        }

        private void AddExportObject_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (isApngMode)
                return;

            if (CurrentAppearanceObject?.Appearance == null)
            {
                ShowNotification("Create a template before adding an object to the export list.");
                return;
            }

            if (CurrentAppearanceObject.Appearance.Id == 1)
            {
                ShowNotification("This object is already in the export list.");
                return;
            }

            if (_host != null && !_host.IsModern)
            {
                ShowNotification("AEC import into the open project needs a modern client.");
                return;
            }

            Appearance appearance = CurrentAppearanceObject.Appearance.Clone();
            foreach (var frameGroup in appearance.FrameGroup)
            {
                if (frameGroup.SpriteInfo != null)
                    frameGroup.SpriteInfo.BoundingSquare = (uint)Math.Max(GetExpectedSpriteWidth(), GetExpectedSpriteHeight());
            }
            switch (appearance.AppearanceType)
            {
                case APPEARANCE_TYPE.AppearanceOutfit:
                    exportObjects.Outfit.Add(appearance);
                    break;
                case APPEARANCE_TYPE.AppearanceObject:
                    exportObjects.Object.Add(appearance);
                    break;
                case APPEARANCE_TYPE.AppearanceEffect:
                    exportObjects.Effect.Add(appearance);
                    break;
                case APPEARANCE_TYPE.AppearanceMissile:
                    exportObjects.Missile.Add(appearance);
                    break;
            }

            AddExportObjectCounter.Badge = int.Parse(AddExportObjectCounter.Badge.ToString() ?? "0") + 1;
            CurrentAppearanceObject.Appearance.Id = 1;
            for (int i = 0; i < appearance.FrameGroup.Count; i++)
            {
                for (int s = 0; s < appearance.FrameGroup[i].SpriteInfo.SpriteId.Count; s++)
                {
                    var spriteIdList = CurrentAppearanceObject.Appearance.FrameGroup[i].SpriteInfo.SpriteId;
                    int actualSpriteId = (int)spriteIdList[s];
                    BitmapImage img = CurrentAppearanceObject.GetSpriteImage((uint)actualSpriteId) ??
                        CreatePlaceholderImage(GetExpectedSpriteWidth(), GetExpectedSpriteHeight());
                    ByteString sprData = ByteString.CopyFrom(ConvertBitmapToMemoryStream(img).ToArray());
                    appearance.SpriteData.Add(sprData);
                    appearance.FrameGroup[i].SpriteInfo.SpriteId[s] = exportSprCounter++;
                }
            }

            ShowNotification("Object added to export list.");
        }

        private void ExportObject_PreviewMouseLeftButtonDown(object sender, RoutedEventArgs e)
        {
            if (isApngMode)
                return;

            if (int.Parse(AddExportObjectCounter.Badge.ToString() ?? "0") == 0)
            {
                ShowNotification("Add at least one object before exporting .aec.");
                return;
            }

            var exportPath = new System.Windows.Forms.SaveFileDialog
            {
                Filter = "Appearance Collection Files (*.aec)|*.aec|All Files (*.*)|*.*",
                DefaultExt = "aec",
                FileName = $"Appearances-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.aec",
            };

            if (exportPath.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                using var output = File.Create(exportPath.FileName);
                exportObjects.WriteTo(output);
                AddExportObjectCounter.Badge = 0;
                exportSprCounter = 0;
                exportObjects = new Appearances();
                if (CurrentAppearanceObject?.Appearance != null)
                    CurrentAppearanceObject.Appearance.Id = 0;
                ShowNotification("Appearance collection exported successfully.");
            }
        }

        private void AddExportObject_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (CurrentAppearanceObject?.Appearance != null)
                CurrentAppearanceObject.Appearance.Id = 0;
            AddExportObjectCounter.Badge = 0;
            exportSprCounter = 0;
            exportObjects = new Appearances();
            ShowNotification("Export list cleared.");
        }

        private void ExportApng_PreviewMouseLeftButtonDown(object sender, RoutedEventArgs e)
        {
            if (!isApngMode)
                return;

            UpdateAnimationFrames();
            if (animationFrames == null || animationFrames.Count == 0)
            {
                ShowNotification("No frames to export.");
                return;
            }

            var exportPath = new System.Windows.Forms.SaveFileDialog
            {
                Filter = "APNG Files (*.png)|*.png|All Files (*.*)|*.*",
                DefaultExt = "png",
                FileName = $"Animation-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png",
            };

            if (exportPath.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return;

            uint delayMs = (uint)Math.Max(1, Math.Round(GetPreviewFrameIntervalMs()));
            var frameDelay = new SixLabors.ImageSharp.Rational(delayMs, 1000);
            var firstBitmap = ConvertSpriteGridToBitmap(animationFrames[0].SpriteGrid);
            if (firstBitmap == null)
            {
                ShowNotification("Failed to render APNG frame.");
                return;
            }

            using var baseImage = ImageSharpConverter.FromBitmapSource(firstBitmap);
            using var apng = baseImage.Clone();
            var pngMetadata = SixLabors.ImageSharp.MetadataExtensions.GetPngMetadata(apng.Metadata);
            pngMetadata.AnimateRootFrame = true;
            pngMetadata.RepeatCount = isLooping ? 0u : 1u;
            SixLabors.ImageSharp.MetadataExtensions.GetPngMetadata(apng.Frames.RootFrame.Metadata).FrameDelay = frameDelay;

            for (int i = 1; i < animationFrames.Count; i++)
            {
                var frameBitmap = ConvertSpriteGridToBitmap(animationFrames[i].SpriteGrid);
                if (frameBitmap == null)
                    continue;
                using var frameImage = ImageSharpConverter.FromBitmapSource(frameBitmap);
                var addedFrame = apng.Frames.AddFrame(frameImage.Frames.RootFrame);
                SixLabors.ImageSharp.MetadataExtensions.GetPngMetadata(addedFrame.Metadata).FrameDelay = frameDelay;
            }

            using var output = File.Create(exportPath.FileName);
            apng.Save(output, new PngEncoder());
            ShowNotification("APNG exported successfully.");
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (isAnimationPlaying)
                PauseAnimation();
            else
                PlayAnimation();
        }

        private void StopButton_Click(object sender, RoutedEventArgs e) => StopAnimation();

        private void AnimationSpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (AnimationSpeedSlider != null)
            {
                animationSpeed = AnimationSpeedSlider.Value;
                UpdateAnimationTimer();
            }
        }

        private void ApngFrameDelay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (isApngMode && ApngFrameDelayCheck?.IsChecked == true)
                UpdateAnimationTimer();
        }

        private void ApngFrameDelayCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (isApngMode)
                UpdateAnimationTimer();
        }

        private void LoopAnimationCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (LoopAnimationCheckBox != null)
                isLooping = LoopAnimationCheckBox.IsChecked == true;
        }

        private void AnimationTimer_Tick(object sender, EventArgs e)
        {
            if (animationFrames == null || animationFrames.Count == 0)
            {
                StopAnimation();
                return;
            }

            currentAnimationFrame++;
            if (currentAnimationFrame >= animationFrames.Count)
            {
                if (isLooping)
                    currentAnimationFrame = 0;
                else
                {
                    StopAnimation();
                    return;
                }
            }

            if (!_animationUpdatePending)
            {
                _animationUpdatePending = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _animationUpdatePending = false;
                    if (isAnimationPlaying)
                        UpdateAnimationDisplay();
                }), DispatcherPriority.Render);
            }
        }

        private void PlayAnimation()
        {
            if (animationFrames == null || animationFrames.Count == 0)
                UpdateAnimationFrames();
            if (animationFrames.Count == 0)
            {
                AnimationStatusText.Text = "No frames to animate";
                return;
            }

            isAnimationPlaying = true;
            PlayPauseIcon.Kind = PackIconKind.Pause;
            AnimationStatusText.Text = "";
            UpdateAnimationTimer();
            animationTimer.Start();
        }

        private void PauseAnimation()
        {
            isAnimationPlaying = false;
            PlayPauseIcon.Kind = PackIconKind.Play;
            AnimationStatusText.Text = "Paused";
            animationTimer.Stop();
        }

        private void StopAnimation()
        {
            isAnimationPlaying = false;
            currentAnimationFrame = 0;
            PlayPauseIcon.Kind = PackIconKind.Play;
            AnimationStatusText.Text = "Stopped";
            animationTimer.Stop();
            if (AnimationPreviewImage != null)
                AnimationPreviewImage.Source = null;
            animationBitmaps?.Clear();
            UpdateAnimationDisplay();
        }

        private void UpdateAnimationFrames()
        {
            animationFrames = TimelineFrames.ItemsSource is List<FrameData> filteredFrames
                ? new List<FrameData>(filteredFrames)
                : new List<FrameData>();
            animationBitmaps?.Clear();
            animationBitmaps = new List<BitmapSource>();
            foreach (var frame in animationFrames)
                animationBitmaps.Add(frame?.SpriteGrid != null ? RenderPreviewBitmap(frame) : null);
            currentAnimationFrame = 0;
            UpdateFrameCounter();
        }

        private void UpdateAnimationDisplay()
        {
            if (animationFrames == null || animationFrames.Count == 0)
            {
                AnimationPreviewImage.Source = null;
                AnimationStatusText.Text = "No Animation";
                return;
            }

            if (currentAnimationFrame >= animationFrames.Count)
                return;

            var currentFrame = animationFrames[currentAnimationFrame];
            BitmapSource bitmap = animationBitmaps != null && currentAnimationFrame < animationBitmaps.Count
                ? animationBitmaps[currentAnimationFrame]
                : null;
            if (bitmap == null && currentFrame?.SpriteGrid != null)
            {
                bitmap = RenderPreviewBitmap(currentFrame);
                if (animationBitmaps != null && currentAnimationFrame < animationBitmaps.Count)
                    animationBitmaps[currentAnimationFrame] = bitmap;
            }
            if (bitmap != null)
                AnimationPreviewImage.Source = bitmap;
            if (currentAnimationFrame % 2 == 0 || currentAnimationFrame == animationFrames.Count - 1)
                UpdateFrameCounter();
        }

        private BitmapSource RenderPreviewBitmap(FrameData frame)
        {
            if (frame?.SpriteGrid == null)
                return null;

            var spriteInfo = frame.FrameGroup?.SpriteInfo;
            int layers = Math.Max(1, (int)(spriteInfo?.Layers ?? 1));
            if (isApngMode || layers <= 1 || CurrentAppearanceObject?.Appearance?.AppearanceType != APPEARANCE_TYPE.AppearanceEffect)
                return ConvertSpriteGridToBitmap(frame.SpriteGrid);

            BitmapSource composite = null;
            for (int layer = 0; layer < layers; layer++)
            {
                Grid grid = CreateSpriteGrid(frame.FrameGroup, frame.FrameIndex, frame.Direction, layer, frame.Addon, frame.Mount);
                grid.ShowGridLines = false;
                BitmapSource bmp = ConvertSpriteGridToBitmap(grid);
                if (bmp == null)
                    continue;
                composite = composite == null ? bmp : CompositeBitmaps(composite, bmp);
            }

            return composite;
        }

        private static BitmapSource CompositeBitmaps(BitmapSource bottom, BitmapSource top)
        {
            int width = Math.Max(bottom.PixelWidth, top.PixelWidth);
            int height = Math.Max(bottom.PixelHeight, top.PixelHeight);
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawImage(bottom, new Rect(0, 0, bottom.PixelWidth, bottom.PixelHeight));
                dc.DrawImage(top, new Rect(0, 0, top.PixelWidth, top.PixelHeight));
            }

            var renderTarget = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            renderTarget.Render(visual);
            renderTarget.Freeze();
            return renderTarget;
        }

        private BitmapSource ConvertSpriteGridToBitmap(Grid spriteGrid)
        {
            try
            {
                int fallback = GetSpriteSize();
                double totalWidth = spriteGrid.ColumnDefinitions.Sum(colDef => colDef.Width.IsAbsolute ? colDef.Width.Value : fallback);
                double totalHeight = spriteGrid.RowDefinitions.Sum(rowDef => rowDef.Height.IsAbsolute ? rowDef.Height.Value : fallback);
                if (totalWidth <= 0) totalWidth = fallback;
                if (totalHeight <= 0) totalHeight = fallback;

                int width = (int)Math.Ceiling(totalWidth);
                int height = (int)Math.Ceiling(totalHeight);
                var renderTarget = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                spriteGrid.Measure(new Size(width, height));
                spriteGrid.Arrange(new Rect(0, 0, width, height));
                renderTarget.Render(spriteGrid);
                renderTarget.Freeze();
                return renderTarget;
            }
            catch (Exception ex)
            {
                MainWindow.Log($"Error converting sprite grid to bitmap: {ex.Message}");
                return null;
            }
        }

        private void UpdateAnimationTimer()
        {
            if (animationTimer != null)
                animationTimer.Interval = TimeSpan.FromMilliseconds(GetPreviewFrameIntervalMs());
        }

        private double GetPreviewFrameIntervalMs()
        {
            if (isApngMode && ApngFrameDelayCheck?.IsChecked == true)
                return Math.Max(1, ApngFrameDelay?.Value ?? 100);
            return 300.0 / Math.Max(0.5, animationSpeed);
        }

        private void UpdateFrameCounter()
        {
            if (FrameCounterText != null)
                FrameCounterText.Text = $"Frame: {currentAnimationFrame + 1}/{animationFrames.Count}";
        }

        private bool HasSpriteDropData(DragEventArgs e) =>
            e.Data.GetDataPresent("SpriteItem") || e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat);

        private bool HasBulkDropData(DragEventArgs e)
        {
            if (e.Data.GetDataPresent("SpriteItem") ||
                e.Data.GetDataPresent("SpriteItems") ||
                e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat))
            {
                return true;
            }

            return e.Data.GetDataPresent(DataFormats.FileDrop) &&
                e.Data.GetData(DataFormats.FileDrop) is string[] paths &&
                HasAnyImageFile(paths);
        }

        private SpriteItem GetFirstSpriteItem(DragEventArgs e) => GetSpriteItems(e).FirstOrDefault();

        private List<SpriteItem> GetSpriteItems(DragEventArgs e)
        {
            if (e.Data.GetDataPresent("SpriteItems") &&
                e.Data.GetData("SpriteItems") is IEnumerable<SpriteItem> spriteItems)
            {
                return spriteItems.Where(item => item?.Image?.Source != null).ToList();
            }

            if (e.Data.GetDataPresent("SpriteItem") &&
                e.Data.GetData("SpriteItem") is SpriteItem spriteItem &&
                spriteItem.Image?.Source != null)
            {
                return new List<SpriteItem> { spriteItem };
            }

            if (e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat) &&
                e.Data.GetData(SpriteStudioDragDrop.DataFormat) is SpriteDragData dragData &&
                dragData.Image is BitmapSource image)
            {
                return new List<SpriteItem> { CreateSpriteItemFromBitmap(image, dragData.DisplayName ?? dragData.ProjectSpriteId?.ToString() ?? "sprite") };
            }

            return new List<SpriteItem>();
        }

        private static SpriteItem CreateSpriteItemFromBitmap(BitmapSource bitmap, string name) =>
            new SpriteItem
            {
                Image = new Image { Source = bitmap },
                Source = bitmap,
                Width = bitmap.PixelWidth,
                Height = bitmap.PixelHeight,
                Name = name,
            };

        private static bool IsImageFilePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            string ext = Path.GetExtension(path)?.ToLowerInvariant();
            return ImageExtensions.Contains(ext);
        }

        private static bool HasAnyImageFile(string[] paths) => paths != null && paths.Any(IsImageFilePath);

        private static BitmapImage LoadBitmapImageFromFile(string filePath)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private static SpriteItem CreateSpriteItemFromFile(string filePath)
        {
            var bitmap = LoadBitmapImageFromFile(filePath);
            if (bitmap == null)
                return null;
            return new SpriteItem
            {
                Image = new Image { Source = bitmap },
                Source = bitmap,
                Width = bitmap.PixelWidth,
                Height = bitmap.PixelHeight,
                Name = Path.GetFileName(filePath),
            };
        }

        private System.Drawing.Bitmap ConvertImageSourceToBitmap(ImageSource imageSource)
        {
            try
            {
                if (imageSource is not BitmapSource bitmapSource)
                    return null;
                var stream = new MemoryStream();
                try
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmapSource));
                    encoder.Save(stream);
                    stream.Position = 0;
                    return new System.Drawing.Bitmap(stream);
                }
                finally
                {
                    stream.Dispose();
                }
            }
            catch (Exception ex)
            {
                MainWindow.Log($"Error converting ImageSource to Bitmap: {ex.Message}");
                return null;
            }
        }

        private BitmapImage ConvertImageSourceToBitmapImage(ImageSource imageSource)
        {
            try
            {
                if (imageSource is not BitmapSource bitmapSource)
                    return null;
                using var stream = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmapSource));
                encoder.Save(stream);
                stream.Position = 0;
                var bitmapImage = new BitmapImage();
                bitmapImage.BeginInit();
                bitmapImage.StreamSource = stream;
                bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                bitmapImage.EndInit();
                bitmapImage.Freeze();
                return bitmapImage;
            }
            catch (Exception ex)
            {
                MainWindow.Log($"Error converting ImageSource to BitmapImage: {ex.Message}");
                return null;
            }
        }

        private BitmapImage ConvertBitmapToBitmapImage(System.Drawing.Bitmap bitmap)
        {
            try
            {
                using var memory = new MemoryStream();
                bitmap.Save(memory, System.Drawing.Imaging.ImageFormat.Png);
                memory.Position = 0;
                var bitmapImage = new BitmapImage();
                bitmapImage.BeginInit();
                bitmapImage.StreamSource = memory;
                bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                bitmapImage.EndInit();
                bitmapImage.Freeze();
                return bitmapImage;
            }
            catch
            {
                return null;
            }
        }

        public static MemoryStream ConvertBitmapToMemoryStream(BitmapImage bitmapImage)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmapImage));
            var memoryStream = new MemoryStream();
            encoder.Save(memoryStream);
            memoryStream.Position = 0;
            return memoryStream;
        }

        private BitmapImage CreatePlaceholderImage(int width, int height)
        {
            var renderTargetBitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            renderTargetBitmap.Render(new DrawingVisual());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(renderTargetBitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            stream.Position = 0;
            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.StreamSource = stream;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.EndInit();
            bitmapImage.Freeze();
            return bitmapImage;
        }

        private static bool IsLegalObjectTileCount(int width, int height)
        {
            int pixelWidth = width * Sprite.DefaultSize;
            int pixelHeight = height * Sprite.DefaultSize;
            return DatEditor.SpriteSizes.Any(size => size.Width == pixelWidth && size.Height == pixelHeight);
        }

        private byte GetSpriteSize() => Sprite.DefaultSize;

        protected virtual void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private sealed class SpriteSlotContext
        {
            public FrameGroup FrameGroup { get; init; }
            public int Index { get; init; }
            public int Position { get; init; }
            public int Row { get; init; }
            public int Col { get; init; }
        }
    }
}
