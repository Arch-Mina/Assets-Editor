using System;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    /// <summary>
    /// Interaction logic for DatEditor.xaml
    /// </summary>
    public partial class DatEditor : Window
    {
        private readonly VersionInfo? loadedVersion;
        public bool IsModern => loadedVersion == null;
        private bool IsLegacy => !IsModern;

        public Appearance CurrentObjectAppearance;
        internal Appearance ReplaceObjectAppearance;
        public AppearanceFlags CurrentFlags;
        private bool isPageLoaded;
        private bool isObjectLoaded;

        protected override void OnClosed(EventArgs e)
        {
            thumbnails.Clear();
            spriteThumbnails.Clear();
            StopAnimationPreview();
            base.OnClosed(e);
            if (returnToStart && Application.Current.MainWindow is MainWindow start)
                start.ReturnToStart();
            else
                Application.Current.Shutdown();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            isPageLoaded = true;
            RefreshSpriteThumbnails();
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
        }

        public DatEditor(Appearances appearances, VersionInfo? version = null)
        {
            loadedVersion = version;
            InitializeComponent();
            ConfigureView();
            TrackPropertyChanges();
            animationPreviewTimer.Tick += AnimationPreviewTimer_Tick;
            if (IsModern)
            {
                C_LegacyProfile.ItemsSource = LegacyAssetExportProfiles.All;
                C_LegacyProfile.DisplayMemberPath = nameof(LegacyAssetExportProfile.DisplayName);
                C_LegacyProfile.SelectedValuePath = nameof(LegacyAssetExportProfile.Id);
                C_LegacyProfile.SelectedItem = LegacyAssetExportProfiles.Get("cip860-extended");
                UpdateLegacyProfileDescription();
                UpdateLegacyOutputPathState();
            }

            // set current theme
            DarkModeToggle.IsChecked = MainWindow.IsDarkModeSet();

            A_FlagAutomapColorPicker.AvailableColors.Clear();
            for (int x = 0; x <= 215; x++)
            {
                Color myRgbColor = Utils.Get8Bit(x);
                A_FlagAutomapColorPicker.AvailableColors.Add(new Xceed.Wpf.Toolkit.ColorItem(System.Windows.Media.Color.FromRgb(myRgbColor.R, myRgbColor.G, myRgbColor.B), x.ToString()));
            }
            ObservableCollection<Xceed.Wpf.Toolkit.ColorItem> outfitColors = new ObservableCollection<Xceed.Wpf.Toolkit.ColorItem>();
            for (int x = 0; x <= 132; x++)
            {
                System.Drawing.Color myRgbColor = Utils.GetOutfitColor(x);
                outfitColors.Add(new Xceed.Wpf.Toolkit.ColorItem(System.Windows.Media.Color.FromRgb(myRgbColor.R, myRgbColor.G, myRgbColor.B), x.ToString()));
            }
            SprLayerHeadPicker.AvailableColors = outfitColors;
            SprLayerBodyPicker.AvailableColors = outfitColors;
            SprLayerLegsPicker.AvailableColors = outfitColors;
            SprLayerFeetPicker.AvailableColors = outfitColors;
            foreach (var outfit in appearances.Outfit)
            {
                ThingsOutfit.Add(new ShowList() { Id = outfit.Id });
            }
            foreach (var item in appearances.Object)
            {
                ThingsItem.Add(new ShowList() { Id = item.Id });
            }
            foreach (var effect in appearances.Effect)
            {
                ThingsEffect.Add(new ShowList() { Id = effect.Id });
            }
            foreach (var missile in appearances.Missile)
            {
                ThingsMissile.Add(new ShowList() { Id = missile.Id });
            }
            SprListView.ItemsSource = MainWindow.AllSprList;
            UpdateShowList(ObjectMenu.SelectedIndex);
            InitializePanes();
        }

        private void ConfigureView()
        {
            var modern = IsModern ? Visibility.Visible : Visibility.Collapsed;
            var legacy = IsLegacy ? Visibility.Visible : Visibility.Collapsed;
            ImportAssetsMenu.Visibility = ExportLegacyMenu.Visibility = ExportImagesMenu.Visibility = modern;
            ImportLegacyMenu.Visibility = OtbMenu.Visibility = ExitMenu.Visibility = legacy;
            ImportObject.Visibility = AddExportObjectCounter.Visibility = modern;
            OpenSpriteManager.Visibility = modern;
            if (IsLegacy)
                SprListView.ClearValue(ItemsControl.ItemContainerStyleProperty);
            ImportSprite.Visibility = DeleteSprite.Visibility = ReplaceSprite.Visibility = legacy;
            IdRow.Visibility = TransparencyRow.Visibility = ModernHookRow.Visibility = modern;
            ReverseAddons.Visibility = ModernFlags.Visibility = modern;
            LegacyHookRow.Visibility = LegacyShowCharges.Visibility = A_FlagWingsCoords.Visibility = legacy;
            A_FlagMarketProfession.Visibility = modern;
            LegacyMarketProfession.Visibility = legacy;
            A_ExtendedShiftCoords.Visibility = Visibility.Collapsed;
            LegacyDimensions.Visibility = legacy;
            ModernDimensions.Visibility = BoundingBoxes.Visibility = modern;
            SprRandomPhase.Visibility = LoopTypeRow.Visibility = SprApplyForAll.Visibility = modern;
            SprListView.SelectionMode = IsLegacy ? SelectionMode.Single : SelectionMode.Extended;
            ObjListView.AllowDrop = IsLegacy;
            ExportObject.ToolTip = IsLegacy ? "Export OBD" : "Export Objects";
            if (IsLegacy)
                ConfigureLegacyFlags();
        }

        private void DarkModeToggle_Checked(object sender, RoutedEventArgs e)
        {
            MainWindow.SetCurrentTheme(DarkModeToggle.IsChecked ?? false);
        }

        private void Exit_Click(object sender, RoutedEventArgs e) => Close();
        private void NumberValidationTextBox(object sender, TextCompositionEventArgs e)
        {
            Regex regex = new Regex("[^0-9]+");
            e.Handled = regex.IsMatch(e.Text);
        }

        private void SearchItem_Click(object sender, RoutedEventArgs e)
        {
            SearchWindow searchWindow = new(this, IsLegacy);
            searchWindow.Owner = this;
            searchWindow.Show();
        }

        private void OTBEditor_Click(object sender, RoutedEventArgs e)
        {
            OTBEditor oTBEditor = new(this, IsLegacy);
            oTBEditor.Owner = this;
            oTBEditor.Show();
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            AboutWindow aboutWindow = new AboutWindow();
            aboutWindow.Owner = this;
            aboutWindow.Show();
        }

        private void ShowLogger(object sender, RoutedEventArgs e)
        {
            MainWindow.logView.Show();
        }

        private void OpenLuaWindow_Click(object sender, RoutedEventArgs e) {
            LuaWindow luaWindow = new();
            luaWindow.Owner = this;
            luaWindow.Show();
        }

        private void ResetZoom_Click(object sender, RoutedEventArgs e) {
            ZoomSlider.Value = 1;
        }
    }
}
