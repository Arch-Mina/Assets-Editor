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
            if (isPageLoaded && !IsOutfitsMenuOpened())
                InternalUpdateThingPreview();
            else if (isPageLoaded)
                ForceSliderChange();
        }

        private void UpdateBlendOptions()
        {
            bool outfit = IsOutfitsMenuOpened();
            bool mask = !outfit && IsModern && A_FlagTopLayerIsBlendLayer.IsChecked == true;
            BlendOptions.Visibility = outfit || mask ? Visibility.Visible : Visibility.Collapsed;
            ObjectBlendPreview.Visibility = ShowBlendMask.Visibility = mask ? Visibility.Visible : Visibility.Collapsed;
            ObjectBlendPreview.IsEnabled = ShowBlendMask.IsEnabled = mask && PreviewLayer.Maximum > 1;
            bool colored = ObjectBlendPreview.IsEnabled && ObjectBlendPreview.IsChecked == true;
            SprAllLayers.IsEnabled = PreviewLayer.Maximum > 1 && !colored;
            PreviewLayer.IsEnabled = SprAllLayers.IsEnabled && SprAllLayers.IsChecked != true;
        }

        private void ShowBlendMask_Click(object sender, RoutedEventArgs e)
        {
            ObjectBlendPreview.IsChecked = false;
            SprAllLayers.IsChecked = false;
            PreviewLayer.Value = PreviewLayer.Maximum;
        }

        private void PreviewLayersChanged(object sender, RoutedEventArgs e)
        {
            UpdateBlendOptions();
            InternalUpdateThingPreview();
        }

        private bool IsObjectBlendActive => !IsOutfitsMenuOpened() && ObjectBlendPreview.IsEnabled &&
            ObjectBlendPreview.IsChecked == true;

        private bool IsLayerPreviewActive => IsOutfitsMenuOpened()
            ? SprBlendLayers.IsEnabled && SprBlendLayers.IsChecked == true
            : IsObjectBlendActive || SprAllLayers.IsEnabled && SprAllLayers.IsChecked == true;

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
            int previous = (int)SprFramesSlider.Value;
            SprFramesSlider.Value = 0;
            isUpdatingFrame = false;
            HighlightFrame(previous, 0);
            InternalUpdateThingPreview();
        }

        private void InternalUpdateThingPreview()
        {
            if (!isObjectLoaded)
                return;

            var group = CurrentObjectAppearance.FrameGroup[CurrentGroupIndex];
            var info = group.SpriteInfo;
            var animation = info.Animation;
            UpdateAnimationPreviewAvailability(animation);
            int frame = (int)SprFramesSlider.Value;

            var grid = SpriteViewerGrid;
            grid.Children.Clear();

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
                previewColumns = columns;
                previewRows = rows;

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
                        if (IsObjectBlendActive)
                        {
                            image = ComposeObjectBlend(info, Index, patternY, layers);
                        }
                        else if (!outfit && combined)
                        {
                            var images = new BitmapSource[layers];
                            for (int i = 0; i < layers; i++)
                            {
                                uint id = info.SpriteId[Index(i, patternY)];
                                if (!tiles.TryGetValue(id, out var tile))
                                    tiles[id] = tile = PreviewTile(id);
                                images[i] = tile;
                            }
                            image = ComposeLayers(images);
                        }
                        else if (outfit && (blend || firstAddon < addon))
                        {
                            image = ComposeOutfitTile(info, Index, layer, firstAddon, addon, blend, ReverseAddonOrder(direction));
                        }
                        else if (!tiles.TryGetValue(spriteId, out image))
                        {
                            image = PreviewTile(spriteId);
                            tiles.Add(spriteId, image);
                        }
                        AddPreviewTile(image, spriteId, index);
                    }
                }
            }
            catch (Exception exception)
            {
                MainWindow.Log($"Unable to view appearance id {CurrentObjectAppearance.Id}. {exception.Message}");
            }
            DrawBounds();
        }

        private BitmapSource PreviewTile(uint id) => id == EmptyDraftSlot
            ? EmptyDraftImage : Utils.ToPreviewSource(GetPreviewSpriteStream(id));

        private bool ReverseAddonOrder(int direction) => IsModern && (direction switch
        {
            0 => A_FlagReverseAddonNorth.IsChecked == true,
            1 => A_FlagReverseAddonEast.IsChecked == true,
            2 => A_FlagReverseAddonSouth.IsChecked == true,
            3 => A_FlagReverseAddonWest.IsChecked == true,
            _ => false
        });

        private static int AddonAt(int position, int lastAddon, bool reverse) =>
            reverse && position > 0 ? lastAddon + 1 - position : position;

        private void ColorizePreview(System.Drawing.Bitmap mask, System.Drawing.Bitmap bitmap, bool preserveAlpha = false)
        {
            Utils.ColorizeOutfit(mask, bitmap, SprLayerHeadPicker.SelectedColor ?? Colors.Gray,
                SprLayerBodyPicker.SelectedColor ?? Colors.Gray, SprLayerLegsPicker.SelectedColor ?? Colors.Gray,
                SprLayerFeetPicker.SelectedColor ?? Colors.Gray, preserveAlpha);
        }

        private BitmapSource ComposeObjectBlend(SpriteInfo info, Func<int, int, int> index, int pattern, int layers)
        {
            uint maskId = info.SpriteId[index(layers - 1, pattern)];
            using var mask = maskId == EmptyDraftSlot ? null : new System.Drawing.Bitmap(GetPreviewSpriteStream(maskId));
            if (mask == null)
            {
                var images = new BitmapSource[layers - 1];
                for (int i = 0; i < images.Length; i++)
                    images[i] = PreviewTile(info.SpriteId[index(i, pattern)]);
                return ComposeLayers(images);
            }
            using var bitmap = new System.Drawing.Bitmap(mask.Width, mask.Height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                for (int i = 0; i < layers - 1; i++)
                {
                    uint id = info.SpriteId[index(i, pattern)];
                    if (id == EmptyDraftSlot) continue;
                    using var layer = new System.Drawing.Bitmap(GetPreviewSpriteStream(id));
                    graphics.DrawImageUnscaled(layer, bitmap.Width - layer.Width, bitmap.Height - layer.Height);
                }
            }
            ColorizePreview(mask, bitmap, preserveAlpha: true);
            return Utils.ToPreviewSource(bitmap);
        }

        private BitmapSource ComposeOutfitTile(SpriteInfo info, Func<int, int, int> index, int layer,
            int firstAddon, int lastAddon, bool blend, bool reverse)
        {
            System.Drawing.Bitmap GetLayer(int addon)
            {
                uint id = info.SpriteId[index(layer, addon)];
                if (id == EmptyDraftSlot) return new System.Drawing.Bitmap(32, 32);
                var bitmap = new System.Drawing.Bitmap(GetPreviewSpriteStream(id));
                if (blend && info.SpriteId[index(1, addon)] != EmptyDraftSlot)
                {
                    using var mask = new System.Drawing.Bitmap(GetPreviewSpriteStream(info.SpriteId[index(1, addon)]));
                    ColorizePreview(mask, bitmap);
                }
                return bitmap;
            }

            using var preview = GetLayer(firstAddon);
            using (var graphics = System.Drawing.Graphics.FromImage(preview))
            {
                for (int position = firstAddon + 1; position <= lastAddon; position++)
                {
                    int addon = AddonAt(position, lastAddon, reverse);
                    using var overlay = GetLayer(addon);
                    graphics.DrawImageUnscaled(overlay, 0, 0);
                }
            }
            return Utils.ToPreviewSource(preview);
        }

        private static readonly BitmapSource EmptyDraftImage = CreateEmptyDraftImage();

        private static BitmapSource CreateEmptyDraftImage()
        {
            var image = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, new byte[32 * 32 * 4], 128);
            image.Freeze();
            return image;
        }

        private int previewColumns;
        private int previewRows;

        private void AddPreviewTile(BitmapSource image, uint spriteId, int index)
        {
            var control = new Image
            {
                Width = IsLegacy ? 32 : image.PixelWidth,
                Height = IsLegacy ? 32 : image.PixelHeight,
                AllowDrop = !IsLayerPreviewActive,
                ToolTip = spriteId == EmptyDraftSlot ? "Drop a sprite here" : spriteId.ToString(),
                Tag = index,
                Source = image
            };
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
            if (!isObjectLoaded || IsLayerPreviewActive || sender is not Image target || !target.IsHitTestVisible)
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
            RefreshFrameList();
            InternalUpdateThingPreview();
            e.Handled = true;
        }
    }
}
