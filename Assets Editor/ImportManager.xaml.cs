using Assets_Editor.Editor.Import;
using Microsoft.Win32;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Assets_Editor
{
    public partial class ImportManager : Window
    {
        private readonly DatEditor _editor;
        private readonly ImportManagerViewModel _vm;
        private bool _objRefreshScheduled;
        private bool _sprRefreshScheduled;
        private bool _diffRefreshScheduled;

        public ImportManager(DatEditor editor)
        {
            InitializeComponent();
            _editor = editor;
            _vm = new ImportManagerViewModel(editor);
            DataContext = _vm;
            Closed += ImportManager_Closed;
        }

        private void ImportManager_Closed(object sender, System.EventArgs e)
        {
            Closed -= ImportManager_Closed;
            _vm.Dispose();
        }

        private async void OpenClient_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                ClientGuid = Globals.GUID_ImportManager1,
            };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return;

            OpenClient.IsEnabled = false;
            try
            {
                if (await _vm.LoadClientAsync(dialog.SelectedPath))
                {
                    ScheduleRefresh(SprListView, ref _sprRefreshScheduled, UpdateSprThumbs);
                    ScheduleRefresh(ObjListView, ref _objRefreshScheduled, UpdateObjThumbs);
                }
            }
            finally
            {
                OpenClient.IsEnabled = true;
            }
        }

        private void ObjectMenuChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ObjListViewSelectedIndex != null)
                ObjListViewSelectedIndex.Minimum = ObjectMenu.SelectedIndex == 1 ? 100 : (_editor.IsModern ? 0 : 1);
            ScheduleRefresh(ObjListView, ref _objRefreshScheduled, UpdateObjThumbs);
        }

        private void ObjListView_Loaded(object sender, RoutedEventArgs e) =>
            ScheduleRefresh(ObjListView, ref _objRefreshScheduled, UpdateObjThumbs);

        private void ObjListView_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                ScheduleRefresh(ObjListView, ref _objRefreshScheduled, UpdateObjThumbs);
        }

        private void ObjListView_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateObjThumbs();

        private void ObjListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ObjListView.SelectedItem is ShowList row)
                ObjListViewSelectedIndex.Value = (int)row.Id;
        }

        private void ObjListViewSelectedIndex_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (!ObjListView.IsLoaded || e.NewValue == null) return;
            foreach (ShowList item in ObjListView.Items)
            {
                if (item.Id == (int)e.NewValue)
                {
                    ObjListView.SelectedItem = item;
                    ObjListView.ScrollIntoView(item);
                    break;
                }
            }
        }

        private void ObjectImport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var selected = ObjListView.SelectedItems.Cast<ShowList>().ToList();
            if (selected.Count == 0) return;
            _vm.ImportObjects(selected);
        }

        private void SprListView_Loaded(object sender, RoutedEventArgs e) =>
            ScheduleRefresh(SprListView, ref _sprRefreshScheduled, UpdateSprThumbs);

        private void SprListView_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                ScheduleRefresh(SprListView, ref _sprRefreshScheduled, UpdateSprThumbs);
        }

        private void SprListView_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateSprThumbs();

        private void SprListViewSelectedIndex_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (!SprListView.IsLoaded || e.NewValue == null) return;
            int index = (int)e.NewValue;
            if (index >= 0 && index < SprListView.Items.Count)
            {
                SprListView.SelectedIndex = index;
                SprListView.ScrollIntoView(SprListView.Items[index]);
            }
        }

        private void ImportSpr_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var selected = SprListView.SelectedItems.Cast<ShowList>().ToList();
            if (selected.Count == 0) return;
            _vm.ImportSpriteRows(selected);
        }

        private void ImportObject_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "OBD Files (*.obd)|*.obd",
                ClientGuid = Globals.GUID_ImportManager2,
            };
            if (dialog.ShowDialog() != true) return;
            OBDImage.Source = _vm.ImportObdFile(dialog.FileName, _vm.ImportOnSelect);
        }

        private async void CheckDiffItems_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button) button.IsEnabled = false;
            try
            {
                await _vm.CheckDiffAsync();
                ScheduleRefresh(ItemListView, ref _diffRefreshScheduled, UpdateDiffThumbs);
            }
            catch (Exception ex)
            {
                _vm.StatusMessage = "Compare failed: " + ex.Message;
            }
            finally
            {
                if (sender is Button button2) button2.IsEnabled = true;
            }
        }

        private void ApplySelectedDiffs_Click(object sender, RoutedEventArgs e) =>
            _vm.ApplySelectedDiffs(ItemListView.SelectedItems.Cast<DiffRowViewModel>().ToList());

        private void ImportAllNew_Click(object sender, RoutedEventArgs e) => _vm.ImportAllNew();
        private void ReplaceAllChanged_Click(object sender, RoutedEventArgs e) => _vm.ReplaceAllChanged();

        private void ItemListView_Loaded(object sender, RoutedEventArgs e) =>
            ScheduleRefresh(ItemListView, ref _diffRefreshScheduled, UpdateDiffThumbs);

        private void ItemListView_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                ScheduleRefresh(ItemListView, ref _diffRefreshScheduled, UpdateDiffThumbs);
        }

        private void ItemListView_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateDiffThumbs();

        private void ItemListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AppearanceDiff diff = _vm.DiffAt(ItemListView.SelectedIndex);
            if (diff == null) return;
            _vm.SelectedAppearanceInfo = _vm.DescribeDiff(diff);
            if (ObjectMenu.SelectedIndex != diff.MenuIndex)
                _vm.SelectedCategoryIndex = diff.MenuIndex;
            ObjListViewSelectedIndex.Value = (int)diff.Id;
            if (diff.Main != null)
                _editor.NavigateObjectListTo(diff.MenuIndex, diff.Id);
        }

        private void ObjListView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (ObjListView.SelectedItems.Count <= 1) return;
            ModifierKeys mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) != 0 || (mods & ModifierKeys.Shift) != 0) return;

            var result = VisualTreeHelper.HitTest(ObjListView, e.GetPosition(ObjListView));
            if (result == null) return;
            ListViewItem item = Utils.FindAncestorOrSelf<ListViewItem>(result.VisualHit);
            if (item?.DataContext is ShowList hit && ObjListView.SelectedItems.Contains(hit))
                e.Handled = true;
        }

        private void ObjListView_Drag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;

            var result = VisualTreeHelper.HitTest(ObjListView, e.GetPosition(ObjListView));
            if (result == null) return;
            ListViewItem item = Utils.FindAncestorOrSelf<ListViewItem>(result.VisualHit);
            if (item?.DataContext is not ShowList data) return;

            _editor.PendingImportReplace = null;
            var selected = ObjListView.SelectedItems.Cast<ShowList>().ToList();
            var sourceIndices = selected.Count > 1 && selected.Contains(data)
                ? selected.Select(row => ObjListView.Items.IndexOf(row)).Where(index => index >= 0).OrderBy(index => index).ToList()
                : [ObjListView.Items.IndexOf(data)];
            if (sourceIndices.Count == 0 || sourceIndices[0] < 0) return;

            var payload = new ImportObjectDragPayload
            {
                CategoryIndex = ObjectMenu.SelectedIndex,
                SourceIndices = sourceIndices,
            };
            var dataObject = new DataObject();
            dataObject.SetData(payload);
            DragDrop.DoDragDrop(ObjListView, dataObject, DragDropEffects.Link);

            _editor.ClearImportDropHighlight();
            PendingImportReplace op = _editor.PendingImportReplace;
            _editor.PendingImportReplace = null;
            if (op != null)
                _vm.ApplyPendingImportReplace(op);
        }

        private static void ScheduleRefresh(ListView list, ref bool flag, System.Action refresh)
        {
            if (list == null || flag) return;
            flag = true;
            list.Dispatcher.BeginInvoke(refresh, DispatcherPriority.ContextIdle);
        }

        private void UpdateObjThumbs()
        {
            _objRefreshScheduled = false;
            if (!_vm.HasSession) return;
            for (int i = 0; i < ObjListView.Items.Count; i++)
            {
                if (ObjListView.Items[i] is not ShowList row) continue;
                if (ObjListView.ItemContainerGenerator.ContainerFromIndex(i) != null)
                {
                    row.Image = _vm.RenderAppearanceThumbnail(_vm.ObjectAppearanceAt(i), fromImport: true, ObjectMenu.SelectedIndex);
                }
                else
                {
                    row.StopAnimation();
                    row.Image = null;
                }
            }
        }

        private void UpdateSprThumbs()
        {
            _sprRefreshScheduled = false;
            if (!_vm.HasSession) return;
            for (int i = 0; i < SprListView.Items.Count; i++)
            {
                if (SprListView.Items[i] is not ShowList row) continue;
                if (SprListView.ItemContainerGenerator.ContainerFromIndex(i) != null && _vm.ImportHasSpriteId(row.Id))
                {
                    try
                    {
                        row.Image = Utils.BitmapToBitmapImage(_vm.ImportSpriteStream(row.Id));
                    }
                    catch
                    {
                        row.Image = null;
                    }
                }
                else
                    row.Image = null;
            }
        }

        private void UpdateDiffThumbs()
        {
            _diffRefreshScheduled = false;
            for (int i = 0; i < ItemListView.Items.Count; i++)
            {
                if (ItemListView.Items[i] is not DiffRowViewModel row) continue;
                if (ItemListView.ItemContainerGenerator.ContainerFromIndex(i) != null)
                    _vm.RenderDiffThumbnails(row);
                else
                {
                    row.ImportThumb = null;
                    row.MainThumb = null;
                }
            }
        }
    }
}
