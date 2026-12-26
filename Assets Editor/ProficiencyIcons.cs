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
    private static readonly Dictionary<(string File, int Frame), CroppedBitmap> Icons = new();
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
        if (Icons.TryGetValue((file, frame), out var icon))
            return icon;
        icon = new CroppedBitmap(Sheet(file), new Int32Rect(frame * 32, 0, 32, 32));
        icon.Freeze();
        Icons.Add((file, frame), icon);
        return icon;
    }

    private static string Name(Option[] options, int id)
    {
        var option = options.FirstOrDefault(entry => entry.Id == id);
        return string.IsNullOrEmpty(option?.Name) ? "(unknown)" : option.Name;
    }

    internal static string Label(JObject perk)
    {
        int type = perk.Value<int>("Type");
        if (type < 0 || type >= PerkNames.Length)
            return "(unknown)";

        string skill = Name(Skills, perk.Value<int>("SkillId"));
        string element = Name(Elements, perk.Value<int>("ElementId"));
        decimal value = perk.Value<decimal?>("Value") ?? 0;
        string amount = type is <= 4 or >= 18 and <= 22 or 24
            ? $"{value:+0.##;-0.##;0}" : $"{value * 100:+0.##;-0.##;0}%";
        return type switch
        {
            3 => $"{skill} {amount}",
            4 => $"{Name(Elements, perk.Value<int>("DamageType"))} Magic Level {amount}",
            5 => SpellLabel(perk, amount, value),
            6 => $"Damage vs {perk.Value<string>("BestiaryName") ?? "(unknown)"} {amount}",
            9 => $"{element} critical chance {amount}",
            13 => $"{element} critical damage {amount}",
            22 => $"Perfect shot at range {perk["Range"]} {amount}",
            25 => $"Auto attack damage from {skill} {amount}",
            26 => $"Spell damage from {skill} {amount}",
            27 => $"Spell healing from {skill} {amount}",
            31 => $"{element} pierce {amount}",
            32 => $"{element} homing missile {perk.Value<decimal>("Probability") * 100:0.##}% chance",
            _ => $"{PerkNames[type]} {amount}"
        };
    }

    private static string SpellLabel(JObject perk, string amount, decimal value)
    {
        string spell = Name(Spells, perk.Value<int>("SpellId"));
        int type = perk.Value<int>("AugmentType");
        if (type == 6)
            return $"{spell} cooldown {value:+0.##;-0.##;0}s";
        string effect = type == 5 ? "Additional targets" : Name(Augments, type);
        return $"{spell} {effect} {amount}";
    }

    internal static Grid Preview(JObject perk)
    {
        var content = new StackPanel();
        var tile = new Grid { Width = 38, Height = 38 };
        tile.Children.Add(new Image { Source = Sheet("border-weaponmasterytreeicons-inactive") });
        tile.Children.Add(new Image { Source = Icon(perk), Width = 32, Height = 32 });
        content.Children.Add(tile);
        content.Children.Add(new TextBlock
        {
            Text = Label(perk),
            Margin = new Thickness(5, 4, 5, 0),
            Foreground = Brushes.White,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 120
        });
        var preview = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0, 6, 0, 6) };
        preview.Children.Add(content);
        return preview;
    }
}
