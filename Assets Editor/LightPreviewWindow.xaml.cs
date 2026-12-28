using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor;

public sealed record LightFavorite(int Level, int ColorId)
{
    [Newtonsoft.Json.JsonIgnore]
    public SolidColorBrush Swatch
    {
        get
        {
            var color = Utils.Get8Bit(ColorId);
            color.A = 255;
            return new SolidColorBrush(color);
        }
    }

    [Newtonsoft.Json.JsonIgnore]
    public string Label => $"{ColorId} | level {Level}";
}

public partial class DatEditor
{
    private void EditLight_Click(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded) return;
        var dialog = new LightPreviewWindow(this, GetLightPreviewSprite());
        if (dialog.ShowDialog() != true) return;

        updatingDependentFlags = true;
        try
        {
            A_FlagLight.IsChecked = true;
            A_FlagLightBrightness.Value = dialog.Level.Value;
            A_FlagLightColor.Value = dialog.ColorId.Value;
        }
        finally
        {
            updatingDependentFlags = false;
        }
        RecordDraft("light");
    }

    private BitmapSource GetLightPreviewSprite()
    {
        // Use the first pattern of the current frame without grid or bounds overlays.
        int columns = IsLegacy ? (int)CurrentSpriteInfo.PatternWidth : 1;
        int rows = IsLegacy ? (int)CurrentSpriteInfo.PatternHeight : 1;
        if (previewColumns < columns || SpriteViewerGrid.Children.Count < previewColumns * rows)
            return EmptyDraftImage;
        var first = (BitmapSource)((Image)SpriteViewerGrid.Children[0]).Source;
        if (columns == 1 && rows == 1) return first;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                var tile = (Image)SpriteViewerGrid.Children[y * previewColumns + x];
                context.DrawImage(tile.Source, new Rect(x * 32, y * 32, 32, 32));
            }
        }
        var bitmap = new RenderTargetBitmap(columns * 32, rows * 32, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }
}

public partial class LightPreviewWindow : Window
{
    private readonly ItemGroupScene scene = new();
    private readonly DatEditor editor;
    private readonly ObservableCollection<LightFavorite> favorites;

    internal LightPreviewWindow(DatEditor owner, BitmapSource sprite)
    {
        InitializeComponent();
        Owner = owner;
        Palette.AvailableColors = owner.A_FlagLightColorPicker.AvailableColors;
        Level.Value = owner.A_FlagLightBrightness.Value;
        ColorId.Value = owner.A_FlagLightColor.Value;
        bool shifted = owner.A_FlagShift.IsChecked == true;
        scene.SetCenterSprite(sprite, shifted ? owner.A_FlagShiftX.Value ?? 0 : 0,
            shifted ? owner.A_FlagShiftY.Value ?? 0 : 0);
        SceneImage.Source = scene.Image;
        MainWindow.SettingsList.LightFavorites ??= [];
        favorites = MainWindow.SettingsList.LightFavorites;
        for (int i = favorites.Count - 1; i >= 0; i--)
            if (favorites[i] is not { Level: >= 0 and <= 10, ColorId: >= 0 and <= 215 })
                favorites.RemoveAt(i);
        Favorites.ItemsSource = favorites;
        editor = owner;
        UpdateLighting();
    }

    private void PaletteChanged(object sender, RoutedPropertyChangedEventArgs<Color?> e)
    {
        if (e.NewValue is not Color color) return;
        ColorId.Value = color.R / 51 * 36 + color.G / 51 * 6 + color.B / 51;
    }

    private void LightingChanged(object sender, RoutedEventArgs e)
    {
        if (editor != null) UpdateLighting();
    }

    private void UpdateLighting()
    {
        ApplyButton.IsEnabled = Level.Value.HasValue && ColorId.Value.HasValue;
        AddFavorite.IsEnabled = ApplyButton.IsEnabled && !favorites.Contains(new LightFavorite(Level.Value.Value, ColorId.Value.Value));
        if (!ApplyButton.IsEnabled) return;
        var color = Palette.AvailableColors[ColorId.Value.Value].Color.Value;
        Palette.SelectedColor = color;
        scene.SetLight(Daylight.Value, Level.Value.Value, color);
        scene.Draw(editor);
    }

    private void FavoriteSelected(object sender, SelectionChangedEventArgs e)
    {
        RemoveFavorite.IsEnabled = Favorites.SelectedItem is LightFavorite;
        if (Favorites.SelectedItem is not LightFavorite favorite) return;
        Level.Value = favorite.Level;
        ColorId.Value = favorite.ColorId;
    }

    private void AddFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (!AddFavorite.IsEnabled) return;
        var favorite = new LightFavorite(Level.Value.Value, ColorId.Value.Value);
        favorites.Add(favorite);
        if (!SaveFavorites())
            favorites.Remove(favorite);
        else
            Favorites.SelectedItem = favorite;
        UpdateLighting();
    }

    private void RemoveFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (Favorites.SelectedItem is not LightFavorite favorite) return;
        int index = Favorites.SelectedIndex;
        favorites.RemoveAt(index);
        if (!SaveFavorites())
        {
            favorites.Insert(index, favorite);
            Favorites.SelectedItem = favorite;
        }
        UpdateLighting();
    }

    private bool SaveFavorites()
    {
        MainWindow.SettingsList.LightFavorites = favorites;
        return MainWindow.TrySaveEditorSettings();
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
