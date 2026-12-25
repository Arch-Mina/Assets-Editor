using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private void Randomize_Click(object sender, RoutedEventArgs e)
        {
            Random rnd = new Random();
            SprLayerHeadPicker.SelectedColor = SprLayerHeadPicker.AvailableColors[rnd.Next(0, SprLayerHeadPicker.AvailableColors.Count)].Color;
            SprLayerBodyPicker.SelectedColor = SprLayerBodyPicker.AvailableColors[rnd.Next(0, SprLayerBodyPicker.AvailableColors.Count)].Color;
            SprLayerLegsPicker.SelectedColor = SprLayerLegsPicker.AvailableColors[rnd.Next(0, SprLayerLegsPicker.AvailableColors.Count)].Color;
            SprLayerFeetPicker.SelectedColor = SprLayerFeetPicker.AvailableColors[rnd.Next(0, SprLayerFeetPicker.AvailableColors.Count)].Color;
        }

        private void OutfitXml(object sender, RoutedEventArgs e)
        {
            int typeValue = (int)CurrentObjectAppearance.Id;
            int headValue = 0;
            int bodyValue = 0;
            int legsValue = 0;
            int feetValue = 0;
            int corpseValue = 0;

            foreach (var color in SprLayerHeadPicker.AvailableColors)
            {
                if (color.Color.Value.ToString() == SprLayerHeadPicker.SelectedColor.ToString())
                    headValue = int.Parse(color.Name);
                if (color.Color.Value.ToString() == SprLayerBodyPicker.SelectedColor.ToString())
                    bodyValue = int.Parse(color.Name);
                if (color.Color.Value.ToString() == SprLayerLegsPicker.SelectedColor.ToString())
                    legsValue = int.Parse(color.Name);
                if (color.Color.Value.ToString() == SprLayerFeetPicker.SelectedColor.ToString())
                    feetValue = int.Parse(color.Name);
            }

            string xml = $"<look type=\"{typeValue}\" head=\"{headValue}\" body=\"{bodyValue}\" legs=\"{legsValue}\" feet=\"{feetValue}\" corpse=\"{corpseValue}\"/>";

            Dispatcher.Invoke(() => {
                ClipboardManager.CopyText(xml, "xml", StatusBar);
            });
        }

        private bool IsOutfitsMenuOpened()
        {
            return ObjectMenu.SelectedIndex == 0;
        }

        private void SprOutfitChanged(object sender, RoutedEventArgs e)
        {
            ForceSliderChange();
        }

        private void SprLayerPicker_SelectedColorChanged(object sender, RoutedPropertyChangedEventArgs<Color?> e)
        {
            if (isPageLoaded)
                ForceSliderChange();
        }

        private void PreviewLayersChanged(object sender, RoutedEventArgs e)
        {
            PreviewLayer.IsEnabled = SprAllLayers.IsEnabled && SprAllLayers.IsChecked != true;
            InternalUpdateThingPreview();
        }

        private bool IsLayerPreviewActive => IsOutfitsMenuOpened()
            ? SprBlendLayers.IsEnabled && SprBlendLayers.IsChecked == true
            : SprAllLayers.IsEnabled && SprAllLayers.IsChecked == true;

        private bool IsTexturePreviewActive => ShowTextureGrid.IsChecked == true || TextureRepeat.SelectedIndex > 0;

        private void TexturePreviewChanged(object sender, RoutedEventArgs e)
        {
            if (TextureDimensions == null)
                return;

            bool editable = !IsTexturePreviewActive;
            TextureDimensions.IsEnabled = BoundingBoxes.IsEnabled = editable;
            SpriteAnimationGroup.IsEnabled = SpriteFrameAnimationGroup.IsEnabled = editable;
            SpriteViewerGrid.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            if (!isObjectLoaded)
                return;

            UpdateFlattenAvailability();
            foreach (Image tile in SpriteViewerGrid.Children)
                tile.AllowDrop = editable && !IsLayerPreviewActive;
            DrawBounds();
        }

        private void PreviewIndexChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            InternalUpdateThingPreview();
        }

        private void SprMount_Click(object sender, RoutedEventArgs e)
        {
            InternalUpdateThingPreview();
        }

        private void SprBlendLayer_Click(object sender, RoutedEventArgs e)
        {
            InternalUpdateThingPreview();
        }

        private void SprAddonSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            InternalUpdateThingPreview();
        }

        private void ForceSliderChange()
        {
            if (!isObjectLoaded)
                return;

            isUpdatingFrame = true;
            SprFramesSlider.Value = 0;
            isUpdatingFrame = false;
            InternalUpdateThingPreview();
        }

        private void InternalUpdateThingPreview()
        {
            if (!isObjectLoaded)
                return;

            var group = CurrentObjectAppearance.FrameGroup[(int)SprGroupSlider.Value];
            var info = group.SpriteInfo;
            var animation = info.Animation;
            UpdateAnimationPreviewAvailability(animation);
            int frame = (int)SprFramesSlider.Value;
            updatingPhaseControls = true;
            try
            {
                if (animation != null && frame < animation.SpritePhase.Count)
                {
                    SprPhaseMin.Value = (int)animation.SpritePhase[frame].DurationMin;
                    SprPhaseMax.Value = (int)animation.SpritePhase[frame].DurationMax;
                }
                else
                    SprPhaseMin.Value = SprPhaseMax.Value = 0;
            }
            finally
            {
                updatingPhaseControls = false;
            }

            var grid = SpriteViewerGrid;
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();

            try
            {
                bool outfit = IsOutfitsMenuOpened();
                int tileColumns = IsLegacy ? (int)info.PatternWidth : 1;
                int tileRows = IsLegacy ? (int)info.PatternHeight : 1;
                int patternsX = (int)(IsLegacy ? info.PatternX : info.PatternWidth);
                int patternsY = (int)(IsLegacy ? info.PatternY : info.PatternHeight);
                int layers = (int)(IsLegacy ? info.PatternLayers : info.Layers);
                int depth = (int)(IsLegacy ? info.PatternZ : info.PatternDepth);
                int mount = outfit ? (SprMount.IsChecked == true ? depth - 1 : 0) : (PreviewFloor.Value ?? 1) - 1;
                bool combined = IsLayerPreviewActive;
                bool blend = outfit && combined;
                int layer = combined ? 0 : outfit ? (SprBlendLayer.IsChecked == true ? layers - 1 : 0) : (PreviewLayer.Value ?? 1) - 1;
                int direction = Math.Clamp(CurrentSprDir, 0, patternsX - 1);
                int addon = Math.Clamp((int)SprAddonSlider.Value, 0, patternsY - 1);
                int firstAddon = SprCombineAddons.IsChecked == true ? 0 : addon;

                int columns = tileColumns * (outfit ? 1 : patternsX);
                int rows = tileRows * (outfit ? 1 : patternsY);
                for (int row = 0; row < rows; row++)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int column = 0; column < columns; column++)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var tiles = new Dictionary<uint, BitmapSource>();
                for (int row = 0; row < rows; row++)
                {
                    for (int column = 0; column < columns; column++)
                    {
                        // Legacy stores tiles from the bottom right corner of each pattern.
                        int tileX = tileColumns - 1 - column % tileColumns;
                        int tileY = tileRows - 1 - row % tileRows;
                        int patternX = outfit ? direction : column / tileColumns;
                        int patternY = outfit ? firstAddon : row / tileRows;
                        int Index(int layerIndex, int pattern)
                        {
                            return IsLegacy
                                ? LegacyAppearance.GetSpriteIndex(group, tileX, tileY, layerIndex, patternX, pattern, mount, frame)
                                : GetSpriteIndex(group, layerIndex, patternX, pattern, mount, frame);
                        }

                        int index = Index(layer, patternY);
                        uint spriteId = info.SpriteId[index];
                        BitmapSource image;
                        if (!outfit && combined)
                        {
                            var images = new BitmapSource[layers];
                            for (int i = 0; i < layers; i++)
                            {
                                uint id = info.SpriteId[Index(i, patternY)];
                                if (!tiles.TryGetValue(id, out var tile))
                                    tiles[id] = tile = Utils.ToPreviewSource(GetPreviewSpriteStream(id));
                                images[i] = tile;
                            }
                            image = ComposeLayers(images);
                        }
                        else if (outfit && (blend || firstAddon < addon))
                        {
                            image = ComposeOutfitTile(info, Index, layer, firstAddon, addon, blend);
                        }
                        else if (!tiles.TryGetValue(spriteId, out image))
                        {
                            image = Utils.ToPreviewSource(GetPreviewSpriteStream(spriteId));
                            tiles.Add(spriteId, image);
                        }
                        SetImageInGrid(row, column, image, spriteId, index);
                    }
                }
            }
            catch (Exception exception)
            {
                MainWindow.Log($"Unable to view appearance id {CurrentObjectAppearance.Id}. {exception.Message}");
            }
            DrawBounds();
        }

        private BitmapSource ComposeOutfitTile(SpriteInfo info, Func<int, int, int> index, int layer, int firstAddon, int lastAddon, bool blend)
        {
            System.Drawing.Bitmap GetLayer(int addon)
            {
                var bitmap = new System.Drawing.Bitmap(GetPreviewSpriteStream(info.SpriteId[index(layer, addon)]));
                if (blend)
                {
                    using var mask = new System.Drawing.Bitmap(GetPreviewSpriteStream(info.SpriteId[index(1, addon)]));
                    Utils.ColorizeOutfit(mask, bitmap, SprLayerHeadPicker.SelectedColor.Value,
                        SprLayerBodyPicker.SelectedColor.Value, SprLayerLegsPicker.SelectedColor.Value,
                        SprLayerFeetPicker.SelectedColor.Value);
                }
                return bitmap;
            }

            using var preview = GetLayer(firstAddon);
            using (var graphics = System.Drawing.Graphics.FromImage(preview))
            {
                for (int addon = firstAddon + 1; addon <= lastAddon; addon++)
                {
                    using var overlay = GetLayer(addon);
                    graphics.DrawImageUnscaled(overlay, 0, 0);
                }
            }
            return Utils.ToPreviewSource(preview);
        }

        private void SetImageInGrid(int row, int column, BitmapSource image, uint spriteId, int index)
        {
            var control = new Image
            {
                Width = IsLegacy ? 32 : image.PixelWidth,
                Height = IsLegacy ? 32 : image.PixelHeight,
                AllowDrop = !IsLayerPreviewActive && !IsTexturePreviewActive,
                ToolTip = spriteId.ToString(),
                Tag = index,
                Source = image
            };
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            control.MouseLeftButtonDown += Img_PreviewMouseLeftButtonDown;
            control.Drop += Spr_Drop;
            SpriteViewerGrid.Children.Add(control);
        }

        private void Img_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is Image image && int.TryParse((string)image.ToolTip, out int id))
            {
                SprListView.SelectedIndex = id;
                if (SprListView.SelectedItem != null)
                    SprListView.ScrollIntoView(SprListView.SelectedItem);
            }
        }

        private void Spr_Drop(object sender, DragEventArgs e)
        {
            if (!isObjectLoaded || IsLayerPreviewActive || IsTexturePreviewActive || sender is not Image target)
                return;

            var ids = CurrentSpriteInfo.SpriteId;
            if (IsLegacy)
            {
                if (e.Data.GetData(typeof(ShowList)) is not ShowList tile)
                    return;
                ids[(int)target.Tag] = tile.Id;
            }
            else
            {
                if (e.Data.GetData(typeof(List<ShowList>)) is not List<ShowList> sprites)
                    return;

                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    int stride = (int)(CurrentSpriteInfo.Layers * CurrentSpriteInfo.PatternWidth *
                        CurrentSpriteInfo.PatternHeight * CurrentSpriteInfo.PatternDepth);
                    int index = (int)target.Tag;
                    foreach (var sprite in sprites)
                    {
                        if (index >= ids.Count)
                            break;
                        ids[index] = sprite.Id;
                        index += stride;
                    }
                }
                else
                {
                    var cells = SpriteViewerGrid.Children;
                    int start = cells.IndexOf(target);
                    for (int i = 0; i < sprites.Count && start + i < cells.Count; i++)
                        ids[(int)((Image)cells[start + i]).Tag] = sprites[i].Id;
                }
            }
            RecordDraft();
            InternalUpdateThingPreview();
            e.Handled = true;
        }
    }
}
