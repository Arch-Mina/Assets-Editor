using System;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Assets_Editor.Audio;
using Assets_Editor.StaticAssets;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class ItemGroupPreviewWindow : Window
{
    private readonly DatEditor editor;
    private readonly ItemGroupScene scene;
    private readonly Outfit outfit = new()
    {
        Colors = new OutfitColors { Head = 78, Body = 68, Legs = 58, Feet = 76 },
        Addons = 0
    };

    internal ItemGroupPreviewWindow(SoundWindow owner, DatEditor editor)
    {
        InitializeComponent();
        Owner = owner;
        PlaybackIcon.SetBinding(MaterialDesignThemes.Wpf.PackIcon.KindProperty, new Binding("Kind")
        {
            Source = owner.FindName("PlayIcon"),
            Mode = BindingMode.OneWay
        });
        this.editor = editor;
        Count.SetBinding(Xceed.Wpf.Toolkit.IntegerUpDown.ValueProperty, new Binding("Value")
        {
            Source = owner.FindName("VisibleItems"),
            Mode = BindingMode.TwoWay
        });
        for (int i = 0; i < 216; i++)
            LightColor.AvailableColors.Add(new Xceed.Wpf.Toolkit.ColorItem(Utils.Get8Bit(i), i.ToString()));
        scene = new ItemGroupScene();
        SceneImage.Source = scene.Image;
        var available = MainWindow.appearances.Outfit.Where(a => a.FrameGroup.FirstOrDefault()?.SpriteInfo?.SpriteId.Count > 0);
        SetOutfit(available.FirstOrDefault(a => a.Id == 1) ?? available.OrderBy(a => a.Id).FirstOrDefault());
    }

    private void TogglePlayback(object sender, RoutedEventArgs e) => ((SoundWindow)Owner).ToggleScenePlayback();

    private void StopPlayback(object sender, RoutedEventArgs e) => ((SoundWindow)Owner).StopScenePlayback();

    private void SelectOutfit(object sender, RoutedEventArgs e)
    {
        var picker = new BestiaryOutfitPicker(this, editor, outfit, outfitsOnly: true);
        if (picker.ShowDialog() == true)
            SetOutfit(MainWindow.appearances.Outfit.FirstOrDefault(a => a.Id == picker.SelectedId));
    }

    private void SetOutfit(Appearance appearance)
    {
        if (appearance == null) outfit.ClearLookType();
        else outfit.LookType = appearance.Id;
        ChooseOutfit.Content = appearance == null ? "No outfit" : $"Outfit {appearance.Id}";
        ChooseOutfit.IsEnabled = appearance != null;
        Lighting.IsEnabled = appearance != null;
        Render(() =>
        {
            scene.SetPlayer(editor, appearance, outfit);
            UpdateLighting();
        });
    }

    internal void UpdateItems(ItemAmbience group, uint count) => Render(() =>
    {
        Title = $"Item group {group.Id} · Preview";
        scene.Place(group.ItemIds, (int)count);
        UpdateLighting();
    });

    internal void Animate()
    {
        if (WindowState != WindowState.Minimized && scene.Animate())
            Render(() => scene.Draw(editor));
    }

    private void LightingChanged(object sender, RoutedEventArgs e)
    {
        if (scene != null) Render(UpdateLighting);
    }

    private void UpdateLighting()
    {
        scene.SetLight(Daylight.Value, PlayerLight.Value ?? 0, LightColor.SelectedColor ?? Colors.White);
        scene.Draw(editor);
    }

    private void Render(Action draw)
    {
        try
        {
            draw();
            Error.Text = "";
        }
        catch (Exception ex) { Error.Text = ex.Message; }
    }
}
