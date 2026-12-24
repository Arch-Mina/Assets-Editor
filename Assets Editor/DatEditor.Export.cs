using Google.Protobuf;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Tibia.Protobuf.Appearances;
using FolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private Appearances exportObjects = new();
        private uint exportSprCounter = 0;
        private Google.Protobuf.Collections.RepeatedField<Appearance> ExportGroup => ObjectMenu.SelectedIndex switch
        {
            0 => exportObjects.Outfit,
            1 => exportObjects.Object,
            2 => exportObjects.Effect,
            3 => exportObjects.Missile,
            _ => throw new InvalidOperationException()
        };

        private void AddExportObject_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var selected = ObjListView.SelectedItems.Cast<ShowList>().ToList();
            if (selected.Count == 0)
                return;

            ObjListViewSelectedIndex.Value = (int)selected.Last().Id;
            var group = ExportGroup;
            foreach (var item in selected)
            {
                var existing = group.FirstOrDefault(appearance => appearance.Id == item.Id);
                if (existing != null)
                {
                    group.Remove(existing);
                }
                else
                {
                    var appearance = FindAppearance(item.Id).Clone();
                    foreach (var frame in appearance.FrameGroup)
                    {
                        var ids = frame.SpriteInfo.SpriteId;
                        for (int i = 0; i < ids.Count; i++)
                        {
                            var stream = MainWindow.getSpriteStream((int)ids[i]);
                            appearance.SpriteData.Add(ByteString.CopyFrom(stream.ToArray()));
                            ids[i] = exportSprCounter++;
                        }
                    }
                    group.Add(appearance);
                }
                item.Exported = existing == null;
                AnimateSelectedListItem(item);
            }
            AddExportObjectCounter.Badge = exportObjects.Outfit.Count + exportObjects.Object.Count +
                exportObjects.Effect.Count + exportObjects.Missile.Count;
        }

        private void ExportObject_PreviewMouseLeftButtonDown(object sender, RoutedEventArgs e)
        {
            if (IsLegacy)
            {
                var selected = ObjListView.SelectedItems.Cast<ShowList>().Select(item => FindAppearance(item.Id)).ToList();
                if (selected.Count > 0 && ObdDecoder.Export(selected))
                    StatusBar.MessageQueue?.Enqueue("Successfully exported objects.");
                return;
            }

            if (int.Parse(AddExportObjectCounter.Badge.ToString() ?? "0") == 0)
            {
                StatusBar.MessageQueue?.Enqueue($"Export list is empty.", null, null, null, false, true, TimeSpan.FromSeconds(2));
                return;
            }

            FolderBrowserDialog exportPath = new() {
                ClientGuid = Globals.GUID_DatEditor4
            };
            if (exportPath.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string fullPath = Path.Combine(exportPath.SelectedPath, "Appearances.aec");
                using var output = File.Create(fullPath);
                exportObjects.WriteTo(output);
                ClearExportList();
                StatusBar.MessageQueue?.Enqueue($"Successfully exported objects.", null, null, null, false, true, TimeSpan.FromSeconds(2));
            }
        }

        private void AddExportObject_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            ClearExportList();
        }

        private void ClearExportList()
        {
            AddExportObjectCounter.Badge = 0;
            exportSprCounter = 0;
            exportObjects = new Appearances();
            thumbnails.Clear();
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
        }
    }
}
