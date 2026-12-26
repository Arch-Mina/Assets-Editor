using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using static Assets_Editor.ProficiencyClientData;

namespace Assets_Editor;

internal static class ProficiencyIcons
{
    private static readonly Dictionary<string, BitmapImage> Sheets = new();
    internal static ImageSource Star => Sheet("icon-star-tiny-gold");

    private static BitmapImage Sheet(string name)
    {
        if (!Sheets.TryGetValue(name, out var image))
        {
            image = new BitmapImage(new Uri($"pack://application:,,,/Assets Editor;component/Resources/Proficiency/{name}.png"));
            image.Freeze();
            Sheets.Add(name, image);
        }
        return image;
    }

    private static int Frame(Option[] options, int id) =>
        options.FirstOrDefault(option => option.Id == id)?.Frame ?? -1;

    private static int MagicBoostFrame(int id) => id switch
    {
        8 => 0,
        64 => 1,
        16 => 2,
        32 => 3,
        256 => 4,
        128 => 5,
        1048576 => 6,
        _ => -1
    };

    private static ImageSource? Icon(JObject perk)
    {
        int type = perk.Value<int>("Type");
        int element = Frame(Elements, perk.Value<int>("ElementId"));
        int skill = Frame(Skills, perk.Value<int>("SkillId"));
        int spell = perk.Value<int>("SpellId");
        var (sheet, frame) = type switch
        {
            3 => ("offensiveBonusSkill", skill),
            4 => ("specializedMagicLevel", MagicBoostFrame(perk.Value<int>("DamageType"))),
            5 => ("spell-icons-32x32", Frame(Spells, spell)),
            6 => ("damagaAgainstBestiary", Bestiary.FirstOrDefault(b => b.Name == perk.Value<string>("BestiaryName"))?.Frame ?? -1),
            9 => ("criticalHitChanceElement", element),
            13 => ("criticalExtraDamageElement", element),
            25 or 33 => ("gainExtraDamageAutoAttack", type == 33 ? 8 : skill),
            26 or 34 => ("gainExtraDamageSpells", type == 34 ? 8 : skill),
            27 or 35 => ("gainExtraHealingSpells", type == 35 ? 8 : skill),
            31 => ("elementalPiercing", element),
            32 => ("homingMissile", element),
            _ => ("", Array.IndexOf(MainTypes, type))
        };
        if (frame < 0)
            return null;
        string file = sheet switch
        {
            "" => "icons-weaponmastery",
            "specializedMagicLevel" => "icon-weaponsmastery-specializedMagicLevel",
            "spell-icons-32x32" => sheet,
            _ => "icons-weaponmastery-" + sheet
        };
        var icon = new CroppedBitmap(Sheet(file), new Int32Rect(frame * 32, 0, 32, 32));
        icon.Freeze();
        return icon;
    }

    internal static string Description(JObject perk) =>
        string.Join("\n", perk.Properties().Select(p => $"{p.Name}  {p.Value}"));

    internal static ImageSource Border(bool selected) =>
        Sheet(selected ? "border-weaponmasterytreeicons-active" : "border-weaponmasterytreeicons-inactive");

    internal static FrameworkElement Preview(JObject perk, Image border)
    {
        int type = perk.Value<int>("Type");
        string label = type >= 0 && type < PerkNames.Length ? PerkNames[type] : $"Type {type}";
        var content = new StackPanel();
        var tile = new Grid { Width = 38, Height = 38 };
        tile.Children.Add(border);
        tile.Children.Add(new Image { Source = Icon(perk), Width = 32, Height = 32 });
        content.Children.Add(tile);
        content.Children.Add(new TextBlock
        {
            Text = $"{label} {perk["Value"] ?? perk["Probability"]}",
            Foreground = Brushes.White,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 100
        });
        return content;
    }
}
