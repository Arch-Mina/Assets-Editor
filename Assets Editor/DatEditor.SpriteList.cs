using Microsoft.Win32;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private readonly ObjectThumbnails thumbnails = new();
        private readonly ObjectThumbnails spriteThumbnails = new();
        private void SprListView_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            RefreshSpriteThumbnails();
        }

        private void RefreshSpriteThumbnails()
        {
            if (!isPageLoaded)
                return;

            spriteThumbnails.Refresh(SprListView, item =>
            {
                uint id = item.Id;
                if (!MainWindow.SprLists.ContainsKey((int)id))
                    return;

                bool scaleInView = ScaleInView(SprListView);
                spriteThumbnails.Load(item, 1, _ => ReadSpriteThumbnail(id, scaleInView));
            });
        }

        private void SprListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SprListViewSelectedIndex != null && e.OriginalSource == SprListView)
                SprListViewSelectedIndex.Value = SprListView.SelectedIndex >= 0 ? SprListView.SelectedIndex : null;
        }

        private void SprListViewSelectedIndex_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            // A selection change also updates the bound field. Only navigate on an ID edit.
            if (!SprListView.IsLoaded || e.NewValue is not int index || index == SprListView.SelectedIndex)
                return;

            SprListView.SelectedIndex = index;
            if (SprListView.SelectedItem != null)
                SprListView.ScrollIntoView(SprListView.SelectedItem);
        }

        private void OpenSpriteManager_Click(object sender, RoutedEventArgs e)
        {
            SprEditor sprEditor = new SprEditor(this);
            SprEditor.CustomSheetsList.Clear();
            sprEditor.Owner = this;
            sprEditor.Show();
        }

        private void SpriteExport_Click(object sender, RoutedEventArgs e)
        {
            List<ShowList> selectedItems = SprListView.SelectedItems.Cast<ShowList>().ToList();
            if (selectedItems.Any())
            {
                SaveFileDialog saveFileDialog = new()
                {
                    Filter = "Bitmap Image (.bmp)|*.bmp|Gif Image (.gif)|*.gif|JPEG Image (.jpeg)|*.jpeg|Png Image (.png)|*.png",
                    FileName = " ",
                    ClientGuid = IsLegacy ? Globals.GUID_LegacyDatEditor1 : Globals.GUID_DatEditor2
                };
                if (saveFileDialog.ShowDialog() == true)
                {
                    foreach (var item in selectedItems)
                    {
                        if (item.Image != null)
                        {
                            using var image = System.Drawing.Image.FromStream(GetPreviewSpriteStream(item.Id));
                            using var targetImg = new System.Drawing.Bitmap(image.Width, image.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(targetImg);
                            if (saveFileDialog.FilterIndex != 4)
                                g.Clear(System.Drawing.Color.FromArgb(255, 255, 0, 255));
                            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            g.DrawImage(image, new System.Drawing.Rectangle(0, 0, targetImg.Width, targetImg.Height), new System.Drawing.Rectangle(0, 0, targetImg.Width, targetImg.Height), System.Drawing.GraphicsUnit.Pixel);
                            g.Dispose();
                            string directoryPath = Path.GetDirectoryName(saveFileDialog.FileName);
                            switch (saveFileDialog.FilterIndex)
                            {
                                case 1:
                                    targetImg.Save(directoryPath + "\\" + item.Id.ToString() + ".bmp", System.Drawing.Imaging.ImageFormat.Bmp);
                                    break;
                                case 2:
                                    targetImg.Save(directoryPath + "\\" + item.Id.ToString() + ".gif", System.Drawing.Imaging.ImageFormat.Gif);
                                    break;
                                case 3:
                                    targetImg.Save(directoryPath + "\\" + item.Id.ToString() + ".jpg", System.Drawing.Imaging.ImageFormat.Jpeg);
                                    break;
                                case 4:
                                    targetImg.Save(directoryPath + "\\" + item.Id.ToString() + ".png", System.Drawing.Imaging.ImageFormat.Png);
                                    break;
                            }

                        }
                    }
                }
            }
        }

        private void EditSprite(ShowList showList)
        {

            SprEditor sprEditor = new SprEditor(this);
            SprEditor.CustomSheetsList.Clear();
            sprEditor.Owner = this;
            sprEditor.Show();
            sprEditor.OpenForSpriteId((int)showList.Id);
        }

        private void SpriteListHelp_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            const string message =
                "You can drag and drop a single or multiple sprites at once onto a Texture. \n" +
                "Normal dragging - treats sprites as elements of the current frame. \n" +
                "Ctrl dragging - treats sprites as a sequence of frames.";
            ErrorManager.ShowInfo(message);
        }
    }
}
