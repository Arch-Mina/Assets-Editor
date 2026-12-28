using System;
using System.Collections.ObjectModel;
using System.Linq;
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
            hoverTimer.Stop();
            thumbnails.Clear();
            frameThumbnails.Clear();
            spriteThumbnails.Clear();
            StopAnimationPreview();
            elevationPreviewTimer.Stop();
            base.OnClosed(e);
            if (returnToStart && Application.Current.MainWindow is MainWindow start)
                start.ReturnToStart();
            else
                Application.Current.Shutdown();
        }

        private static readonly Geometry MixedFlagGeometry = Geometry.Parse(
            "F0 M5,3 H19 A2,2 0 0 1 21,5 V19 A2,2 0 0 1 19,21 H5 A2,2 0 0 1 3,19 V5 A2,2 0 0 1 5,3 Z M8,8 H16 V16 H8 Z");

        internal void UpdateFlagCheckBox(object sender, RoutedEventArgs e)
        {
            var check = (CheckBox)sender;
            if (check.Template?.FindName("Graphic", check) is not System.Windows.Shapes.Path graphic ||
                VisualTreeHelper.GetParent(graphic) is not Canvas canvas)
                return;

            var square = canvas.Children.OfType<System.Windows.Shapes.Path>()
                .FirstOrDefault(path => path.Data == MixedFlagGeometry);
            if (check.IsChecked != null)
            {
                if (square != null)
                    canvas.Children.Remove(square);
                graphic.Visibility = Visibility.Visible;
                return;
            }

            if (square == null)
            {
                square = new System.Windows.Shapes.Path { Data = MixedFlagGeometry, IsHitTestVisible = false };
                square.SetBinding(System.Windows.Shapes.Path.FillProperty,
                    new System.Windows.Data.Binding("Fill") { Source = graphic });
                canvas.Children.Add(square);
            }
            graphic.Visibility = Visibility.Hidden;
        }

        private void ObjectSaveCounter_Loaded(object sender, RoutedEventArgs e)
        {
            if (ObjectSaveCounter.Template.FindName("PART_BadgeContainer", ObjectSaveCounter) is FrameworkElement badge)
                badge.RenderTransform = new TranslateTransform(-5, 5);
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
            InitializeHistory();
            TrackPropertyChanges();
            animationPreviewTimer.Tick += AnimationPreviewTimer_Tick;
            elevationPreviewTimer.Tick += (_, _) => StopTemporaryElevationPreview();
            if (IsModern)
            {
                C_LegacyProfile.ItemsSource = LegacyAssetExportProfiles.All;
                C_LegacyProfile.DisplayMemberPath = nameof(LegacyAssetExportProfile.DisplayName);
                C_LegacyProfile.SelectedValuePath = nameof(LegacyAssetExportProfile.Id);
                C_LegacyProfile.SelectedItem = LegacyAssetExportProfiles.Get("cip860-extended");
                UpdateLegacyProfileDescription();
                UpdateLegacyOutputPathState();
            }

            A_FlagAutomapColorPicker.AvailableColors.Clear();
            for (int x = 0; x <= 215; x++)
            {
                Color myRgbColor = Utils.Get8Bit(x);
                A_FlagAutomapColorPicker.AvailableColors.Add(new Xceed.Wpf.Toolkit.ColorItem(System.Windows.Media.Color.FromRgb(myRgbColor.R, myRgbColor.G, myRgbColor.B), x.ToString()));
            }
            A_FlagLightColorPicker.AvailableColors = A_FlagAutomapColorPicker.AvailableColors;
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
            for (int category = 0; category < 4; category++)
            {
                var (group, items) = GroupAt(category);
                FillObjectGaps(category);
                foreach (var appearance in group)
                    items.Add(new ShowList { Id = appearance.Id });
            }
            SprListView.ItemsSource = MainWindow.AllSprList;
            UpdateShowList(ObjectMenu.SelectedIndex);
            InitializePanes();
        }

        private void ConfigureView()
        {
            var modern = IsModern ? Visibility.Visible : Visibility.Collapsed;
            var legacy = IsLegacy ? Visibility.Visible : Visibility.Collapsed;
            ImportAssetsMenu.Visibility = ExportLegacyMenu.Visibility = ExportImagesMenu.Visibility = AssetsCollectionMenu.Visibility = modern;
            SpecialMeaningMenu.Visibility = modern;
            BestiaryMenu.Visibility = modern;
            SoundMenu.Visibility = modern;
            EditorMenuSeparator.Visibility = modern;
            ImportManagerMenu.Visibility = Visibility.Visible;
            OtbMenu.Visibility = ExitMenu.Visibility = legacy;
            ImportObject.Visibility = AddExportObjectCounter.Visibility = modern;
            OpenSpriteManager.Visibility = modern;
            ImportSprite.Visibility = DeleteSprite.Visibility = ReplaceSprite.Visibility = legacy;
            ModernOtClientFlags.Visibility = ModernHookRow.Visibility = modern;
            ReverseAddons.Visibility = ModernFlags.Visibility = modern;
            CorpseFlags.Visibility = modern;
            ModernItemFlags.Visibility = ModernEquipmentFlags.Visibility = modern;
            A_FlagReportable.Visibility = modern;
            A_FlagDecoItemKit.Visibility = A_FlagShowOffSocket.Visibility = modern;
            LegacyHookRow.Visibility = LegacyShowCharges.Visibility = legacy;
            A_FlagMarketProfession.Visibility = modern;
            MarketRequirements.Visibility = modern;
            LegacyMarketProfession.Visibility = legacy;
            A_ExtendedShiftCoords.Visibility = Visibility.Collapsed;
            LegacyDimensions.Visibility = legacy;
            OpaqueRow.Visibility = modern;
            A_SprBounding.Maximum = IsLegacy ? byte.MaxValue : SprSheetWidth;
            SprRandomPhase.Visibility = LoopTypeRow.Visibility = SprApplyForAll.Visibility = modern;
            ConfigureAssetList(ObjListView);
            ConfigureAssetList(SprListView);
            ExportObject.ToolTip = IsLegacy ? "Export OBD" : "Export Objects";
            if (IsLegacy)
                ConfigureLegacyFlags();
        }

        private void Themes_Click(object sender, RoutedEventArgs e) =>
            new ThemeManagerWindow { Owner = this }.ShowDialog();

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

        private void ResetBackground_Click(object sender, RoutedEventArgs e)
        {
            SprBackgroundPicker.SelectedColor = Colors.Gray;
        }

        private void ResetZoom_Click(object sender, RoutedEventArgs e) {
            ZoomSlider.Value = 1;
        }
    }
}
