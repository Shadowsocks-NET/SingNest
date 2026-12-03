using Avalonia.Media;
using Microsoft.Win32;

namespace SingboxGui.UiKit;

/// <summary>随主题切换的静态调色板。切换主题后重建界面即可应用。</summary>
public static class Palette
{
    public static bool IsDark { get; private set; }

    public static IBrush Bg { get; private set; } = null!;
    public static IBrush SidebarBg { get; private set; } = null!;
    public static IBrush CardBg { get; private set; } = null!;
    public static IBrush CardBorder { get; private set; } = null!;
    public static IBrush TextPrimary { get; private set; } = null!;
    public static IBrush TextSecondary { get; private set; } = null!;
    public static IBrush TextMuted { get; private set; } = null!;
    public static IBrush HoverBg { get; private set; } = null!;
    public static IBrush PressedBg { get; private set; } = null!;
    public static IBrush Accent { get; private set; } = null!;
    public static IBrush AccentHover { get; private set; } = null!;
    public static IBrush AccentPressed { get; private set; } = null!;
    public static IBrush AccentSoft { get; private set; } = null!;
    public static IBrush Success { get; private set; } = null!;
    public static IBrush SuccessSoft { get; private set; } = null!;
    public static IBrush Danger { get; private set; } = null!;
    public static IBrush DangerSoft { get; private set; } = null!;
    public static IBrush Warning { get; private set; } = null!;
    public static IBrush WarningSoft { get; private set; } = null!;
    public static IBrush Transparent { get; } = Brushes.Transparent;
    public static IBrush White { get; } = Brushes.White;

    public static Color AccentColor => IsDark ? Color.Parse("#5B78FF") : Color.Parse("#4C6FFF");

    public static void Refresh(string theme)
    {
        IsDark = theme switch
        {
            "dark" => true,
            "light" => false,
            _ => IsSystemDark()
        };

        if (IsDark)
        {
            Bg = Brush("#121317");
            SidebarBg = Brush("#0D0E12");
            CardBg = Brush("#1A1C22");
            CardBorder = Brush("#2A2D36");
            TextPrimary = Brush("#F4F5F7");
            TextSecondary = Brush("#A9AEBB");
            TextMuted = Brush("#757A87");
            HoverBg = Brush("#22252D");
            PressedBg = Brush("#2A2E38");
            Accent = Brush("#5B78FF");
            AccentHover = Brush("#6D87FF");
            AccentPressed = Brush("#4A66E0");
            AccentSoft = Brush("#1D2440");
            Success = Brush("#35C48A");
            SuccessSoft = Brush("#11291F");
            Danger = Brush("#FF6B72");
            DangerSoft = Brush("#2A1518");
            Warning = Brush("#F0A93B");
            WarningSoft = Brush("#2A2113");
        }
        else
        {
            Bg = Brush("#F4F5F7");
            SidebarBg = Brush("#FFFFFF");
            CardBg = Brush("#FFFFFF");
            CardBorder = Brush("#E8EAEF");
            TextPrimary = Brush("#17181C");
            TextSecondary = Brush("#5C6170");
            TextMuted = Brush("#8B90A0");
            HoverBg = Brush("#F3F4F7");
            PressedBg = Brush("#ECEEF3");
            Accent = Brush("#4C6FFF");
            AccentHover = Brush("#3D5CE5");
            AccentPressed = Brush("#3350CC");
            AccentSoft = Brush("#EEF2FF");
            Success = Brush("#1F9D63");
            SuccessSoft = Brush("#E8F7EF");
            Danger = Brush("#D93B45");
            DangerSoft = Brush("#FDECEE");
            Warning = Brush("#C77A00");
            WarningSoft = Brush("#FFF4E0");
        }
    }

    public static bool IsSystemDark()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    public static LinearGradientBrush AccentGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative)
        };
        brush.GradientStops.Add(new GradientStop(Color.Parse("#6D8BFF"), 0));
        brush.GradientStops.Add(new GradientStop(Color.Parse("#4C6FFF"), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.Parse("#7A5CFF"), 1));
        return brush;
    }

    public static BoxShadows CardShadow => IsDark
        ? BoxShadows.Parse("0 1 2 0 #20000000")
        : BoxShadows.Parse("0 1 3 0 #0D000000");
}
