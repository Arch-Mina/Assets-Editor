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
            ShowFlag(A_FlagContainer, "Container");
            ShowFlag(A_FlagCumulative, "Stackable");
            ShowFlag(A_FlagUsable, "Usable");
            ShowFlag(A_FlagForceuse, "Forceuse");
            ShowFlag(A_FlagMultiuse, "Multiuse");
            ShowFlag((FrameworkElement)A_FlagWrite.Parent, "Writeable");
            ShowFlag((FrameworkElement)A_FlagWriteOnce.Parent, "WriteableOnce");
            ShowFlag(A_FlagLiquidpool, "LiquidPool");
            ShowFlag(A_FlagLiquidcontainer, "LiquidContainer");
            ShowFlag(A_FlagUnpass, "Impassable");
            ShowFlag(A_FlagUnmove, "Unmovable");
            ShowFlag(A_FlagUnsight, "BlocksSight");
            ShowFlag(A_FlagAvoid, "BlocksPathfinding");
            ShowFlag(A_FlagNoMoveAnimation, "NoMovementAnimation");
            ShowFlag(A_FlagTake, "Pickupable");
            ShowFlag(A_FlagHang, "Hangable");
            ShowFlag(A_FlagHookSouth, "HooksSouth");
            ShowFlag(A_FlagHookEast, "HooksEast");
            if (!loadedVersion.HasFlag("HooksSouth") && !loadedVersion.HasFlag("HooksEast"))
                LegacyHookRow.Visibility = Visibility.Collapsed;
            ShowFlag(A_FlagRotate, "Rotateable");
            ShowFlag((FrameworkElement)A_FlagLight.Parent, "LightSource");
            ShowFlag(A_FlagDontHide, "AlwaysSeen");
            ShowFlag(A_FlagTranslucent, "Translucent");
            ShowFlag((FrameworkElement)A_FlagHeight.Parent, "Elevated");
            ShowFlag(A_FlagLyingObject, "LyingObject");
            ShowFlag(A_FlagAnimateAlways, "AlwaysAnimated");
            ShowFlag((FrameworkElement)A_FlagAutomap.Parent, "MinimapColor");
            ShowFlag(A_FlagFullGround, "FullTile");
            ShowFlag((FrameworkElement)A_FlagLenshelp.Parent, "HelpInfo");
            ShowFlag(A_FlagIgnoreLook, "Lookthrough");
            ShowFlag((FrameworkElement)A_FlagClothes.Parent, "Clothes");
            ShowFlag((FrameworkElement)A_FlagDefaultAction.Parent, "DefaultAction");
            ShowFlag((FrameworkElement)A_FlagMarket.Parent, "Market");
            ShowFlag((FrameworkElement)A_FlagMarketTrade.Parent, "Market");
            ShowFlag((FrameworkElement)LegacyMarketProfession.Parent, "Market");
            ShowFlag((FrameworkElement)A_FlagName.Parent, "Market");
            ShowFlag((FrameworkElement)A_FlagDescription.Parent, "Market");
            ShowFlag(A_FlagWrap, "Wrappable");
            ShowFlag(A_FlagUnwrap, "UnWrappable");
            ShowFlag(A_FlagTopeffect, "TopEffect");
            ShowFlag(LegacyShowCharges, "ShowCharges");

            ShowFlag(A_FlagWingsCoords, "WingsOffset");
            ShowFlag((FrameworkElement)A_FlagShift.Parent, "Displaced");
            var shiftVersion = loadedVersion.GetFlagInfo("Displaced")?.Version;
            A_StandardShiftCoords.Visibility = shiftVersion is 2 or 3 ? Visibility.Visible : Visibility.Collapsed;
            A_ExtendedShiftCoords.Visibility = shiftVersion == 3 ? Visibility.Visible : Visibility.Collapsed;
            A_SprPaternZ.IsEnabled = loadedVersion.UsePatternZ;
            LegacyMarketProfession.SelectedIndex = 0;
            if (MainWindow.GetCurrentPreset()?.FrameDurations == false)
            {
                SpriteAnimationGroup.Visibility = Visibility.Collapsed;
                SpriteFrameAnimationGroup.Visibility = Visibility.Collapsed;
            }
        }

        private MemoryStream GetPreviewSpriteStream(uint spriteId)
        {
            if (IsModern)
                return MainWindow.getSpriteStream((int)spriteId);

            return MainWindow.MainSprStorage.getSpriteStream(spriteId);
        }

        private void OpenLegacyCompileDialog()
        {
            C_Transparent.IsChecked = MainWindow.GetCurrentPreset()?.Transparent == true;
            LegacyCompileDialog.IsOpen = true;
            LegacyCompileBox.IsEnabled = true;
        }

        private async void CompileClient(object sender, RoutedEventArgs e)
        {
            string datfile = MainWindow._assetsPath + A_CompileName.Text + ".dat";
            string sprfile = MainWindow._assetsPath + A_CompileName.Text + ".spr";
            string otfile = MainWindow._assetsPath + A_CompileName.Text + ".otfi";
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
                    return;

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
            }
            catch (Exception exception)
            {
                ErrorManager.ShowError(exception.Message);
                MainWindow.Log(exception.ToString(), "Error");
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

        private void ImportSprite_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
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
                                    MainWindow.SprLists[sprId] = imgMemory;
                                    MarkProjectChanged();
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
                    StatusBar.MessageQueue?.Enqueue($"Successfully imported {imported} image(s).", null, null, null, false, true, TimeSpan.FromSeconds(2));
                }
                else
                {
                    StatusBar.MessageQueue?.Enqueue("No images imported.", null, null, null, false, true, TimeSpan.FromSeconds(2));
                }
            }
        }

        private void DeleteSprite_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            ShowList data = (ShowList)SprListView.SelectedItem;
            if (data != null && data.Image != null)
            {
                if(data.Id < MainWindow.SprLists.Count - 1)
                {
                    MainWindow.SprLists[(int)data.Id].Position = 0;
                    using System.Drawing.Bitmap emptyBitmap = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    emptyBitmap.Save(MainWindow.SprLists[(int)data.Id], ImageFormat.Png);
                    MarkProjectChanged();
                    CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                    StatusBar.MessageQueue?.Enqueue($"Sprite successfully removed.", null, null, null, false, true, TimeSpan.FromSeconds(2));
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
                        if (MainWindow.SprLists.TryRemove((int)data.Id, out MemoryStream removedStream))
                        {
                            MarkProjectChanged();
                            removedStream.Dispose();
                            MainWindow.AllSprList.RemoveAt((int)data.Id);
                            CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                            StatusBar.MessageQueue?.Enqueue($"Sprite successfully removed.", null, null, null, false, true, TimeSpan.FromSeconds(2));
                        }
                        else
                            StatusBar.MessageQueue?.Enqueue($"Unable to delete sprite.", null, null, null, false, true, TimeSpan.FromSeconds(2));
                    }
                    else
                    {
                        StatusBar.MessageQueue?.Enqueue($"Unable to delete sprite. The sprite is currently in use by one or more objects", null, null, null, false, true, TimeSpan.FromSeconds(2));
                    }
                }

            }
        }

        private void ReplaceSprite_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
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
                        MainWindow.SprLists[sprId] = imgMemory;
                        MarkProjectChanged();
                        CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
                    }
                }
                StatusBar.MessageQueue?.Enqueue($"Sprite successfully replaced.", null, null, null, false, true, TimeSpan.FromSeconds(2));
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
            if (!e.Data.GetDataPresent(typeof(ShowList)))
                return;

            var container = Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject);
            if (container?.DataContext is not ShowList item)
                return;

            container.Opacity = 1;
            ObjListView.SelectedItem = item;
            ReplaceObjectAppearance = FindAppearance(item.Id);
            e.Handled = true;
        }

        private void ObjListView_DragOver(object sender, DragEventArgs e)
        {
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
