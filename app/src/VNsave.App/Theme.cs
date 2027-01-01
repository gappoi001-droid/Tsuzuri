using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace VNsave.App;

// Every colour of the window, under the key it has in the XAML. Text on Wall, Page and Raised keeps a contrast of 4.5 or more,
// except Faint, which is for lines and marks only.
public sealed record Theme(bool IsDark, Color Wall, Color WallHover, Color Page, Color Raised, Color Ink, Color Muted, Color Faint,
    Color Line, Color Ok, Color Warn, Color Bad, Color Scrim)
{
    public static readonly Theme Dark = new(true, Hex("#1D1C24"), Hex("#24232D"), Hex("#2A2933"), Hex("#33323E"), Hex("#ECEAF1"), Hex("#A5A2B2"), Hex("#6F6C7D"),
        Hex("#3D3B49"), Hex("#6FC79A"), Hex("#F3C433"), Hex("#FF8A78"), Hex("#EE0E0D12"));
    public static readonly Theme Light = new(false, Hex("#D9DAE3"), Hex("#E3E4EB"), Hex("#F5F5F9"), Hex("#E9E9F0"), Hex("#22202B"), Hex("#5A5768"), Hex("#8B889A"),
        Hex("#D3D3DE"), Hex("#1A7A4C"), Hex("#7A5900"), Hex("#B23020"), Hex("#EB262432"));

    public static Theme Current { get; private set; } = Dark;

    // The file that earlier versions use too, so the choice carries over.
    private static string PreferencePath(string root) => Path.Combine(root, "theme.txt");

    public static void Load(string root)
    {
        bool dark;
        try { dark = File.ReadAllText(PreferencePath(root)).Trim() == "dark"; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0; }
        Current = dark ? Dark : Light;
    }

    public static void Toggle(string root)
    {
        Current = Current.IsDark ? Light : Dark;
        try { File.WriteAllText(PreferencePath(root), Current.IsDark ? "dark" : "light"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Apply(ResourceDictionary resources)
    {
        foreach (var (key, color) in new[] { ("Wall", Wall), ("WallHover", WallHover), ("Page", Page), ("Raised", Raised), ("Ink", Ink), ("Muted", Muted),
            ("Faint", Faint), ("Line", Line), ("Ok", Ok), ("Warn", Warn), ("Bad", Bad), ("Scrim", Scrim) })
            resources[key] = Brush(color);
    }

    public static SolidColorBrush Brush(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
    private static Color Hex(string value) => (Color)ColorConverter.ConvertFromString(value);
}
