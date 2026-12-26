using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private void SpriteStudio_Click(object sender, RoutedEventArgs e)
        {
            var window = new SpriteStudioWindow(this) { Owner = this };
            window.Show();
        }

        internal bool ImportUnsavedStudioWork()
        {
            foreach (var studio in OwnedWindows.OfType<SpriteStudioWindow>().ToArray())
            {
                if (!studio.ImportUnsavedCanvasWork())
                    return false;
            }
            return true;
        }

        internal void RefreshSpriteStudioViews()
        {
            CollectionViewSource.GetDefaultView(SprListView.ItemsSource)?.Refresh();
            RefreshSpriteThumbnails();
            RefreshAssetThumbnails();
            if (isObjectLoaded)
                RefreshFrameList();
            foreach (var sheetEditor in OwnedWindows.OfType<SprEditor>())
                sheetEditor.RefreshSheetList();
            foreach (var studio in OwnedWindows.OfType<SpriteStudioWindow>())
                studio.ReloadProjectSprites();
        }

        internal IReadOnlyList<uint> ImportStudioSprites(IReadOnlyList<MemoryStream> streams)
        {
            if (streams == null || streams.Count == 0)
                return [];

            using var edit = JoinOrBeginProjectEdit("import studio sprites", objects: false);
            importSprCounter = MainWindow.AllSprList.Count;
            importSprIdList.Clear();
            var catalogList = CreateImportSpriteSheets(streams.ToList());
            foreach (var catalog in catalogList)
                MainWindow.catalog.Add(catalog);

            var ids = new List<uint>(streams.Count);
            for (int i = 0; i < streams.Count; i++)
            {
                if (!importSprIdList.TryGetValue((uint)i, out uint spriteId))
                    throw new InvalidDataException($"Sprite {i} could not be packed into a sheet.");
                ids.Add(spriteId);
            }

            RefreshSpriteStudioViews();
            return ids;
        }
    }
}
