using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Tibia.Protobuf.Appearances;
using Assets_Editor.Collection;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private void ConfigureLegacyFlags()
        {
            void ShowFlag(FrameworkElement element, string flag)
            {
                element.Visibility = loadedVersion.HasFlag(flag) ? Visibility.Visible : Visibility.Collapsed;
            }

            ShowFlag((FrameworkElement)A_FlagGround.Parent, "Ground");
            ShowFlag(A_FlagClip, "Clip");
            ShowFlag(A_FlagTop, "Top");
            ShowFlag(A_FlagBottom, "Bottom");
            ShowFlag((FrameworkElement)A_FlagContainer.Parent, "Container");
            ShowFlag(A_FlagCumulative, "Stackable");
            ShowFlag((FrameworkElement)A_FlagUsable.Parent, "Usable");
            ShowFlag((FrameworkElement)A_FlagForceuse.Parent, "ForceUse");
            ShowFlag((FrameworkElement)A_FlagMultiuse.Parent, "Multiuse");
            if (!loadedVersion.HasFlag("Usable") && !loadedVersion.HasFlag("ForceUse") && !loadedVersion.HasFlag("Multiuse") &&
                !loadedVersion.HasFlag("HelpInfo") && !loadedVersion.HasFlag("DefaultAction") && !loadedVersion.HasFlag("Lookthrough"))
                InteractionGroup.Visibility = Visibility.Collapsed;
            ShowFlag((FrameworkElement)A_FlagWrite.Parent, "Writeable");
            ShowFlag((FrameworkElement)A_FlagWriteOnce.Parent, "WriteableOnce");
            ShowFlag((FrameworkElement)A_FlagLiquidpool.Parent, "LiquidPool");
            ShowFlag((FrameworkElement)A_FlagLiquidcontainer.Parent, "LiquidContainer");
            ContainerGroup.Visibility = loadedVersion.HasFlag("Container") ||
                loadedVersion.HasFlag("LiquidPool") || loadedVersion.HasFlag("LiquidContainer")
                ? Visibility.Visible : Visibility.Collapsed;
            ShowFlag((FrameworkElement)A_FlagUnpass.Parent, "Impassable");
            ShowFlag((FrameworkElement)A_FlagUnmove.Parent, "Unmovable");
            ShowFlag((FrameworkElement)A_FlagUnsight.Parent, "BlocksSight");
            ShowFlag((FrameworkElement)A_FlagAvoid.Parent, "BlocksPathfinding");
            ShowFlag(NoMoveAnimationRow, "NoMovementAnimation");
            ShowFlag(A_FlagTake, "Pickupable");
            ShowFlag(A_FlagHang, "Hangable");
            ShowFlag((FrameworkElement)A_FlagHookSouth.Parent, "HooksSouth");
            ShowFlag((FrameworkElement)A_FlagHookEast.Parent, "HooksEast");
            if (!loadedVersion.HasFlag("HooksSouth") && !loadedVersion.HasFlag("HooksEast"))
                LegacyHookRow.Visibility = Visibility.Collapsed;
            ShowFlag(A_FlagRotate, "Rotateable");
            ShowFlag((FrameworkElement)A_FlagLight.Parent, "LightSource");
            ShowFlag(DontHideRow, "AlwaysSeen");
            ShowFlag((FrameworkElement)A_FlagTranslucent.Parent, "Translucent");
            ShowFlag(HeightRow, "Elevated");
            ShowFlag(ShowElevation, "Elevated");
            ShowFlag(LyingObjectRow, "LyingObject");
            ShowFlag(AnimateAlwaysRow, "AlwaysAnimated");
            ShowFlag((FrameworkElement)A_FlagAutomap.Parent, "MinimapColor");
            ShowFlag(FullGroundRow, "FullTile");
            ShowFlag((FrameworkElement)A_FlagLenshelp.Parent, "HelpInfo");
            ShowFlag((FrameworkElement)A_FlagIgnoreLook.Parent, "Lookthrough");
            ShowFlag((FrameworkElement)A_FlagClothes.Parent, "Clothes");
            ShowFlag((FrameworkElement)A_FlagDefaultAction.Parent, "DefaultAction");
            ShowFlag(MarketGroup, "Market");
            ShowFlag(FillObjectIds, "Market");
            FillObjectIds.Content = "Auto-fill Market IDs";
            FillObjectIds.ToolTip = "Enable Market and copy the current object ID to Trade As and Show As.";
            MarketProfessionLabel.Content = "Profession:";
            MarketLevelLabel.Content = "Min level:";
            ShowFlag(A_FlagWrap, "Wrappable");
            ShowFlag(A_FlagUnwrap, "UnWrappable");
            ShowFlag(TopEffectRow, "TopEffect");
            ShowFlag(LegacyShowCharges, "ShowCharges");

            ShowFlag(OtClientFlagsTab, "WingsOffset");
            ShowFlag((FrameworkElement)A_FlagShift.Parent, "Displaced");
            var shiftVersion = loadedVersion.GetFlagInfo("Displaced")?.Version;
            A_StandardShiftCoords.Visibility = shiftVersion is 2 or 3 ? Visibility.Visible : Visibility.Collapsed;
            A_ExtendedShiftCoords.Visibility = shiftVersion == 3 ? Visibility.Visible : Visibility.Collapsed;
            A_SprPaternZ.IsEnabled = loadedVersion.UsePatternZ;
            LegacyMarketProfession.SelectedIndex = 0;
            if (MainWindow.GetCurrentPreset()?.FrameDurations == false)
            {
                SpriteAnimationGroup.Visibility = Visibility.Collapsed;
            }
        }

        internal MemoryStream GetPreviewSpriteStream(uint spriteId)
        {
            if (IsModern)
                return MainWindow.getSpriteStream((int)spriteId);

            try
            {
                return MainWindow.MainSprStorage.getSpriteStream(spriteId);
            }
            catch (Exception)
            {
                // Missing or unreadable legacy sprite ids must not abort Compare.
                return null;
            }
        }

        private void OpenLegacyCompileDialog()
        {
            C_Transparent.IsChecked = MainWindow.GetCurrentPreset()?.Transparent == true;
            LegacyCompileDialog.IsOpen = true;
            LegacyCompileBox.IsEnabled = true;
        }

        private async void CompileClient(object sender, RoutedEventArgs e)
        {
            await CompileLegacyClient(Path.Combine(MainWindow._assetsPath, A_CompileName.Text + ".dat"),
                Path.Combine(MainWindow._assetsPath, A_CompileName.Text + ".spr"));
        }

        private async System.Threading.Tasks.Task<bool> CompileLegacyClient(string datfile, string sprfile)
        {
            string otfile = Path.ChangeExtension(datfile, ".otfi");
            string stagedDat = null;
            int revision = projectRevision;
            LegacyCompileBox.IsEnabled = false;
            LoadProgress.Value = 0;

            try
            {
                if (File.Exists(datfile))
                {
                    using var fileStream = new FileStream(datfile, FileMode.Open, FileAccess.Write, FileShare.None);
                }

                stagedDat = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(datfile))!, Path.GetRandomFileName());
                if (!LegacyAppearance.WriteLegacyDat(stagedDat, MainWindow.DatSignature, MainWindow.appearances, MainWindow.GetCurrentLoadedVersion()))
                    return false;

                var progress = new Progress<int>(percent => LoadProgress.Value = percent);
                bool transparency = C_Transparent.IsChecked == true;
                var preset = MainWindow.GetCurrentPreset();
                await Sprite.CompileSpritesAsync(sprfile, MainWindow.MainSprStorage, transparency, MainWindow.SprSignature, progress, preset?.Extended ?? true);
                File.Move(stagedDat, datfile, overwrite: true);
                stagedDat = null;

                if (preset != null)
                {
                    try
                    {
                        Utils.WritePresetToOtfi(otfile, in preset, datfile, sprfile, transparency);
                    }
                    catch (Exception exception)
                    {
                        MainWindow.Log(exception.ToString(), "Warning");
                    }
                }

                compiledRevision = revision;
                LegacyCompileDialog.IsOpen = false;
                return true;
            }
            catch (Exception exception)
            {
                ErrorManager.ShowError(exception.Message);
                MainWindow.Log(exception.ToString(), "Error");
                return false;
            }
            finally
            {
                LegacyCompileBox.IsEnabled = true;
                if (stagedDat != null)
                {
                    try
                    {
                        File.Delete(stagedDat);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        MainWindow.Log(exception.ToString(), "Warning");
                    }
                }
            }
        }

        private void ImportSprite_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("import sprites", objects: false);
            OpenFileDialog openFileDialog = new() {
                ClientGuid = Globals.GUID_LegacyDatEditor2,
                Filter = "Bitmap Image (.bmp)|*.bmp|Gif Image (.gif)|*.gif|JPEG Image (.jpeg)|*.jpeg|Png Image (.png)|*.png",
                Multiselect = true
            };
            int imported = 0;
            if (openFileDialog.ShowDialog() == true)
            {
                string[] selectedFiles = openFileDialog.FileNames;
                foreach (string filePath in selectedFiles)
                {
                    using (System.Drawing.Image originalImage = System.Drawing.Image.FromFile(filePath))
                    {
                        System.Drawing.Color magentaColor = System.Drawing.Color.Magenta;

                        int cropsX = originalImage.Width / 32;
                        int cropsY = originalImage.Height / 32;

                        for (int i = 0; i < cropsY; i++)
                        {
                            for (int j = 0; j < cropsX; j++)
                            {
                                System.Drawing.Rectangle cropRect = new System.Drawing.Rectangle(j * 32, i * 32, 32, 32);
                                using (System.Drawing.Bitmap croppedBitmap = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                                {
                                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(croppedBitmap))
                                    {
                                        g.Clear(System.Drawing.Color.Transparent);
                                        ImageAttributes imageAttributes = new ImageAttributes();
                                        imageAttributes.SetColorKey(magentaColor, magentaColor);

                                        g.DrawImage(
                                            originalImage,
                                            new System.Drawing.Rectangle(0, 0, 32, 32),
                                            cropRect.X, cropRect.Y, cropRect.Width, cropRect.Height,
                                            System.Drawing.GraphicsUnit.Pixel,
                                            imageAttributes
                                        );
                                    }

                                    MemoryStream imgMemory = new MemoryStream();
                                    croppedBitmap.Save(imgMemory, ImageFormat.Png);
                                    imgMemory.Position = 0;

                                    int sprId = MainWindow.SprLists.Count;
                                    SetSprite(sprId, imgMemory);

                                    MainWindow.AllSprList.Add(new ShowList() { Id = (uint)sprId });
                                    CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();

                                    imported++;
                                }
                            }
                        }
                    }
                }

                if (imported > 0)
                {
                    StatusBar.ShowMessage($"Successfully imported {imported} image(s).");
                }
                else
                {
                    StatusBar.ShowMessage("No images imported.");
                }
            }
        }

        private void DeleteSprite_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("delete sprite", objects: false);
            ShowList data = (ShowList)SprListView.SelectedItem;
            if (data != null && data.Id != 0 && data.Image != null)
            {
                if(data.Id < MainWindow.SprLists.Count - 1)
                {
                    var blank = new MemoryStream();
                    using System.Drawing.Bitmap emptyBitmap = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    emptyBitmap.Save(blank, ImageFormat.Png);
                    SetSprite((int)data.Id, blank);

                    CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                    StatusBar.ShowMessage($"Sprite successfully removed.");
                }
                else
                {
                    bool delete = true;
                    List<IEnumerable<FrameGroup>> frameGroupCollections = new List<IEnumerable<FrameGroup>>
                    {
                        MainWindow.appearances.Outfit.SelectMany(outfit => outfit.FrameGroup),
                        MainWindow.appearances.Object.SelectMany(obj => obj.FrameGroup),
                        MainWindow.appearances.Effect.SelectMany(effect => effect.FrameGroup),
                        MainWindow.appearances.Missile.SelectMany(missile => missile.FrameGroup),

                    };

                    foreach (var frameGroup in frameGroupCollections.SelectMany(collection => collection))
                    {
                        if (frameGroup.SpriteInfo.SpriteId.Contains(data.Id))
                        {
                            delete = false;
                        }
                    }
                    if (delete)
                    {
                        projectEdit!.TrackSprite((int)data.Id);
                        if (MainWindow.SprLists.TryRemove((int)data.Id, out _))
                        {

                            MainWindow.AllSprList.RemoveAt((int)data.Id);
                            CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                            StatusBar.ShowMessage($"Sprite successfully removed.");
                        }
                        else
                            StatusBar.ShowMessage($"Unable to delete sprite.");
                    }
                    else
                    {
                        StatusBar.ShowMessage($"Unable to delete sprite. The sprite is currently in use by one or more objects");
                    }
                }

            }
        }

        private void ReplaceSprite_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("replace sprite", objects: false);
            OpenFileDialog openFileDialog = new() {
                Filter = "Bitmap Image (.bmp)|*.bmp|Gif Image (.gif)|*.gif|JPEG Image (.jpeg)|*.jpeg|Png Image (.png)|*.png",
                ClientGuid = Globals.GUID_LegacyDatEditor3
            };
            if (openFileDialog.ShowDialog() == true)
            {
                using (System.Drawing.Image originalImage = System.Drawing.Image.FromFile(openFileDialog.FileName))
                {
                    System.Drawing.Color magentaColor = System.Drawing.Color.Magenta;
                    System.Drawing.Rectangle cropRect = new System.Drawing.Rectangle(0, 0, 32, 32);
                    using (System.Drawing.Bitmap croppedBitmap = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(croppedBitmap))
                        {
                            g.Clear(System.Drawing.Color.Transparent);
                            ImageAttributes imageAttributes = new ImageAttributes();
                            imageAttributes.SetColorKey(magentaColor, magentaColor);

                            g.DrawImage(
                                originalImage,
                                new System.Drawing.Rectangle(0, 0, 32, 32),
                                cropRect.X, cropRect.Y, cropRect.Width, cropRect.Height,
                                System.Drawing.GraphicsUnit.Pixel,
                                imageAttributes
                            );
                        }

                        MemoryStream imgMemory = new MemoryStream();
                        croppedBitmap.Save(imgMemory, ImageFormat.Png);
                        imgMemory.Position = 0;

                        int sprId = SprListView.SelectedIndex;
                        if (sprId <= 0)
                            return;
                        SetSprite(sprId, imgMemory);

                        CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                    }
                }
                StatusBar.ShowMessage($"Sprite successfully replaced.");
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            ImportManager importerManager = new ImportManager(this);
            importerManager.Owner = this;
            importerManager.Show();
        }

        private void ObjListView_Drop(object sender, DragEventArgs e)
        {
            ClearCollectionDropHighlight();
            ClearImportDropHighlight();
            PendingCollectionReplace = null;
            PendingImportReplace = null;

            if (e.Data.GetDataPresent(typeof(ImportObjectDragPayload)))
            {
                var container = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
                if (container?.DataContext is not ShowList dropRow)
                    return;

                ObjListView.SelectedItem = dropRow;
                StageImportManagerReplace(
                    e,
                    e.Data.GetData(typeof(ImportObjectDragPayload)) as ImportObjectDragPayload,
                    dropRow,
                    ObjectMenu.SelectedIndex);
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(typeof(CollectionDragPayload)))
            {
                if (!IsModern)
                {
                    StatusBar.ShowMessage("Collection replace needs a modern assets client.");
                    e.Handled = true;
                    return;
                }

                var container = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
                if (container?.DataContext is not ShowList dropRow)
                    return;

                ObjListView.SelectedItem = dropRow;
                StageCollectionReplace(
                    e,
                    e.Data.GetData(typeof(CollectionDragPayload)) as CollectionDragPayload,
                    dropRow,
                    ObjectMenu.SelectedIndex);
                e.Handled = true;
                return;
            }

            if (!e.Data.GetDataPresent(typeof(ShowList)))
                return;

            var showContainer = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
            if (showContainer?.DataContext is not ShowList item)
                return;

            showContainer.Opacity = 1;
            ObjListView.SelectedItem = item;
            ReplaceObjectAppearance = FindAppearance(item.Id);
            e.Handled = true;
        }

        private void ObjListView_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(ImportObjectDragPayload)))
            {
                e.Effects = DragDropEffects.Link;
                e.Handled = true;
                ListViewItem hover = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
                if (_importDropHighlightItem != hover)
                {
                    ClearImportDropHighlight();
                    _importDropHighlightItem = hover;
                    if (_importDropHighlightItem != null)
                        _importDropHighlightItem.Opacity = 0.5;
                }
                return;
            }

            if (e.Data.GetDataPresent(typeof(CollectionDragPayload)))
            {
                e.Effects = IsModern ? DragDropEffects.Link : DragDropEffects.None;
                e.Handled = true;
                if (!IsModern)
                    return;
                ListViewItem hover = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
                if (_collectionDropHighlightItem != hover)
                {
                    ClearCollectionDropHighlight();
                    _collectionDropHighlightItem = hover;
                    if (_collectionDropHighlightItem != null)
                        _collectionDropHighlightItem.Opacity = 0.5;
                }
                return;
            }

            if (!e.Data.GetDataPresent(typeof(ShowList)))
                return;

            ListViewItem listViewItem = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
            if (listViewItem != null)
            {
                listViewItem.Opacity = 0.5;
            }
        }

        private void ObjListView_DragLeave(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(ImportObjectDragPayload)))
            {
                ClearImportDropHighlight();
                return;
            }

            if (e.Data.GetDataPresent(typeof(CollectionDragPayload)))
            {
                ClearCollectionDropHighlight();
                return;
            }

            if (!e.Data.GetDataPresent(typeof(ShowList)))
                return;

            ListViewItem listViewItem = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
            if (listViewItem != null)
            {
                listViewItem.Opacity = 1;
            }
        }
    }
}
