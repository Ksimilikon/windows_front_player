using DreamPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Data;

namespace DreamPlayer.Views;

internal static class Appearance
{
    internal static readonly (string Key, string Default)[] Colors =
    [
        ("DpBg", "#000000"), ("DpSurface", "#0C0C0C"), ("DpSurface2", "#161616"),
        ("DpBorder", "#232323"), ("DpText", "#E9E9E9"), ("DpTextMuted", "#8B8B8B"),
        ("DpAccent", "#1ED760"), ("DpWarning", "#F5C400"), ("DpError", "#FF4D4F"),
    ];

    internal static FontFamily BodyFont => new(AppSettings.Current.SystemFont
        ? "Segoe UI" : "ms-appx:///Assets/Fonts/TerminusTTF.ttf#Terminus (TTF)");

    internal static Binding FontBinding(double size) => new()
    {
        Source = FontSettings.Current,
        Path = new PropertyPath(nameof(FontSettings.Scale)),
        Converter = FontSettings.Current,
        ConverterParameter = size,
    };

    internal static void Apply()
    {
        const string pixelFont = "ms-appx:///Assets/Fonts/TerminusTTF.ttf#Terminus (TTF)";
        var resources = Application.Current.Resources;
        FontSettings.Source = (FontSettings)resources["DpFontSettings"];
        FontSettings.Current.Scale = AppSettings.Current.FontScale;
        resources["DpBodyFont"] = BodyFont;
        resources["ContentControlThemeFontFamily"] = BodyFont;
        resources["DpMono"] = new FontFamily(AppSettings.Current.SystemFont ? "Consolas" : pixelFont);
        ApplyColors();
    }

    internal static string ThemeDirectory => Path.Combine(App.ConfigDir, "themes");

    internal static string[] ThemeNames()
    {
        try
        {
            Directory.CreateDirectory(ThemeDirectory);
            return Directory.EnumerateFiles(ThemeDirectory, "*.theme")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CoreLog.Warn("theme", e.Message);
            return [];
        }
    }

    internal static IReadOnlyDictionary<string, string> ThemeColors()
    {
        string[] tokens = ["bg", "surface", "surface_alt", "border", "text", "muted", "accent", "warning", "error"];
        var values = new Dictionary<string, string>();
        var name = AppSettings.Current.Theme;
        if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name)
            return values;
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(ThemeDirectory, name + ".theme")))
            {
                var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (pair.Length != 2)
                    continue;
                var index = Array.IndexOf(tokens, pair[0]);
                if (index >= 0 && Ui.ParseColor(pair[1]) is not null)
                    values[Colors[index].Key] = pair[1];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CoreLog.Warn("theme", e.Message);
        }
        return values;
    }

    internal static string PaletteValue(string key, string fallback, IReadOnlyDictionary<string, string> theme) =>
        AppSettings.Current.Palette.GetValueOrDefault(key, theme.GetValueOrDefault(key, fallback));

    internal static void ApplyColors()
    {
        var theme = ThemeColors();
        foreach (var (key, fallback) in Colors)
            if (Ui.ParseColor(PaletteValue(key, fallback, theme)) is { } color &&
                Ui.Res(key) is SolidColorBrush brush)
                brush.Color = color;
    }
}
