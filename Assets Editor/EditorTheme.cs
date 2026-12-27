using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

internal enum ThemeColor
{
    Primary, Secondary, Window, Surface, Toolbar, Text, Muted, Divider, Selection, Error, Warning, Success, Waveform, TrackBorder
}

internal sealed class EditorTheme(string name, bool dark, bool builtIn = false)
{
    public string Name { get; set; } = name;
    public bool IsBuiltIn { get; } = builtIn;
    public bool Dark { get; set; } = dark;
    private readonly Dictionary<ThemeColor, Color> colors = [];
    private static readonly Dictionary<string, ThemeColor> Roles =
        Enum.GetValues<ThemeColor>().ToDictionary(role => role.ToString(), StringComparer.OrdinalIgnoreCase);

    // Keep defaults in sync with App.xaml. Always start from a clean base, even during preview.
    private static readonly Color Primary = Color.FromRgb(103, 58, 183);
    private static readonly Color Secondary = Color.FromRgb(174, 234, 0);
    private static readonly ITheme LightDefaults = Theme.Create(Theme.Light, Primary, Secondary);
    private static readonly ITheme DarkDefaults = Theme.Create(Theme.Dark, Primary, Secondary);

    private Color Default(ThemeColor role)
    {
        var theme = Dark ? DarkDefaults : LightDefaults;
        return role switch
        {
            ThemeColor.Primary => Primary,
            ThemeColor.Secondary => Secondary,
            ThemeColor.Window => theme.Paper,
            ThemeColor.Surface => theme.CardBackground,
            ThemeColor.Toolbar => theme.ToolBarBackground,
            ThemeColor.Text => theme.Body,
            ThemeColor.Muted => theme.BodyLight,
            ThemeColor.Divider => theme.Divider,
            ThemeColor.Selection => theme.Selection,
            ThemeColor.Error => theme.ValidationError,
            ThemeColor.Waveform => Colors.LightSeaGreen,
            ThemeColor.TrackBorder => Colors.Teal,
            ThemeColor.Warning => Dark ? Colors.Orange : Color.FromRgb(170, 83, 0),
            ThemeColor.Success => Dark ? Colors.LightGreen : Color.FromRgb(36, 115, 52),
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }

    public Color Get(ThemeColor role) => colors.GetValueOrDefault(role, Default(role));

    public void Set(ThemeColor role, Color? color)
    {
        if (color == null || color == Default(role)) colors.Remove(role);
        else colors[role] = color.Value;
    }

    public JObject ToJson()
    {
        var json = new JObject { ["name"] = Name, ["base"] = Dark ? "Dark" : "Light" };
        var overrides = new JObject();
        foreach (var (role, color) in colors)
            if (color != Default(role))
                overrides[role.ToString()] = color.A == 255
                    ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
                    : color.ToString(CultureInfo.InvariantCulture);
        if (overrides.HasValues) json["colors"] = overrides;
        return json;
    }

    public static EditorTheme FromJson(JObject json, string fallbackName, out int skipped, bool builtIn = false)
    {
        string? ReadString(string key) => json.GetValue(key, StringComparison.OrdinalIgnoreCase)
            is JValue { Value: string text } ? text.Trim() : null;

        var name = ReadString("name");
        var theme = new EditorTheme(string.IsNullOrWhiteSpace(name) ? fallbackName : name,
            string.Equals(ReadString("base"), "Dark", StringComparison.OrdinalIgnoreCase), builtIn);
        skipped = 0;
        var entries = json.GetValue("colors", StringComparison.OrdinalIgnoreCase);
        if (entries is JObject palette)
        {
            foreach (var property in palette.Properties())
            {
                // A removed role, a changed type or a bad color only invalidates that entry.
                if (Roles.TryGetValue(property.Name, out var role)
                    && property.Value is JValue { Value: string hex } && hex.Length is 7 or 9
                    && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture, out uint value))
                {
                    theme.Set(role, Color.FromArgb(hex.Length == 7 ? (byte)255 : (byte)(value >> 24),
                        (byte)(value >> 16), (byte)(value >> 8), (byte)value));
                }
                else skipped++;
            }
        }
        else if (entries != null) skipped++;
        return theme;
    }

    public static bool IsDark { get; private set; }
    public static event Action<bool>? BaseChanged;

    public void Apply()
    {
        var theme = Theme.Create(Dark ? Theme.Dark : Theme.Light, Get(ThemeColor.Primary), Get(ThemeColor.Secondary));
        theme.Paper = Get(ThemeColor.Window);
        theme.CardBackground = Get(ThemeColor.Surface);
        if (theme.CardBackground != Default(ThemeColor.Surface)) theme.Background = theme.CardBackground;
        theme.ToolBarBackground = Get(ThemeColor.Toolbar);
        theme.Body = Get(ThemeColor.Text);
        theme.BodyLight = Get(ThemeColor.Muted);
        theme.Divider = Get(ThemeColor.Divider);
        theme.Selection = Get(ThemeColor.Selection);
        theme.ValidationError = Get(ThemeColor.Error);
        if (theme.BodyLight != Default(ThemeColor.Muted))
            theme.ColumnHeader = theme.CheckBoxOff = theme.TextBoxBorder = theme.BodyLight;
        new PaletteHelper().SetTheme(theme);

        void Brush(string key, Color color, byte? opacity = null)
        {
            if (opacity.HasValue) color.A = opacity.Value;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }

        void TrackPen(string key, ThemeColor role, double thickness)
        {
            var pen = new Pen(new SolidColorBrush(Get(role)), thickness);
            pen.Freeze();
            Application.Current.Resources[key] = pen;
        }

        TrackPen("EditorWaveformPen", ThemeColor.Waveform, 1.5);
        TrackPen("EditorTrackBorderPen", ThemeColor.TrackBorder, 1);
        var accent = Dark ? theme.PrimaryLight.Color : theme.PrimaryMid.Color;
        Brush("EditorAccent", accent);
        Brush("EditorSuccess", Get(ThemeColor.Success));
        Brush("EditorWarning", Get(ThemeColor.Warning));
        Brush("EditorSuccessTint", Get(ThemeColor.Success), 28);
        Brush("EditorWarningTint", Get(ThemeColor.Warning), 28);
        Brush("EditorErrorTint", theme.ValidationError, 28);
        Brush("EditorAccentTint", accent, 48);
        // Keep RGB labels recognizable on both backgrounds, independent of status colors.
        Brush("EditorRedChannel", Dark ? Colors.LightCoral : Color.FromRgb(204, 0, 0));
        Brush("EditorGreenChannel", Dark ? Colors.LightGreen : Color.FromRgb(0, 102, 0));
        Brush("EditorBlueChannel", Dark ? Colors.LightSkyBlue : Color.FromRgb(0, 68, 170));
        if (IsDark != Dark)
        {
            IsDark = Dark;
            BaseChanged?.Invoke(Dark);
        }
    }
}

internal sealed class ThemeLibrary
{
    private static readonly JArray Presets = LoadPresets();

    private static JArray LoadPresets()
    {
        using var stream = typeof(ThemeLibrary).Assembly.GetManifestResourceStream("BuiltInThemes.json");
        using var reader = new StreamReader(stream);
        return JArray.Parse(reader.ReadToEnd());
    }

    public List<EditorTheme> Themes { get; } = [new("Light", false, true), new("Dark", true, true)];
    public EditorTheme Selected { get; }

    public ThemeLibrary(MainWindow.Settings settings)
    {
        foreach (var preset in Presets.OfType<JObject>())
            Themes.Add(EditorTheme.FromJson(preset, "Preset", out _, builtIn: true));

        if (settings.CustomThemes is JArray saved)
        {
            foreach (var json in saved.OfType<JObject>())
            {
                var theme = EditorTheme.FromJson(json, "Custom", out _);
                // Match before Add disambiguates names introduced by a newer release.
                if (Matches(theme.Name, settings.ActiveTheme)) Selected = theme;
                Add(theme);
            }
        }
        Selected ??= Themes.FirstOrDefault(t => Matches(t.Name, settings.ActiveTheme))
            ?? Themes[settings.DarkMode ? 1 : 0];
    }

    public static bool Matches(string name, string? other) =>
        string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    public void Add(EditorTheme theme)
    {
        var name = theme.Name;
        for (int i = 2; Themes.Any(t => Matches(t.Name, theme.Name)); i++)
            theme.Name = $"{name} ({i})";
        Themes.Add(theme);
    }

    public void Save(MainWindow.Settings settings, EditorTheme active)
    {
        settings.ActiveTheme = active.Name;
        settings.DarkMode = active.Dark;
        settings.CustomThemes = new JArray(Themes.Where(t => !t.IsBuiltIn).Select(t => t.ToJson()));
    }
}
