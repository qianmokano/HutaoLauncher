using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace HutaoLauncher.Setup;

/// <summary>WinUI 3 的配色，跟随系统的深浅色和强调色。</summary>
internal static class Theme
{
    public static bool IsDark { get; } = Read(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") is 0;

    public static void Apply(ResourceDictionary resources)
    {
        void Set(string name, Color light, Color dark)
        {
            var brush = new SolidColorBrush(IsDark ? dark : light);
            brush.Freeze();
            resources[name] = brush;
        }

        // 系统提供 8 个由浅到深的强调色，WinUI 在浅色主题用第 5 个，深色主题用第 2 个
        var palette = Read(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette") as byte[];
        Color Accent(int index, uint fallback) => palette is { Length: 32 }
            ? Color.FromRgb(palette[index * 4], palette[index * 4 + 1], palette[index * 4 + 2])
            : Argb(fallback);

        Set("Accent", Accent(4, 0xFF005FB8), Accent(1, 0xFF60CDFF));
        Set("OnAccent", Colors.White, Colors.Black);
        Set("Window", Argb(0xFFF3F3F3), Argb(0xFF202020));
        Set("Text", Argb(0xE4000000), Argb(0xFFFFFFFF));
        Set("TextSecondary", Argb(0x9E000000), Argb(0xC5FFFFFF));
        Set("Control", Argb(0xB3FFFFFF), Argb(0x0FFFFFFF));
        Set("ControlHover", Argb(0x80F9F9F9), Argb(0x15FFFFFF));
        Set("ControlPressed", Argb(0x4DF9F9F9), Argb(0x08FFFFFF));
        Set("ControlHoverSubtle", Argb(0x0F000000), Argb(0x14FFFFFF));
        Set("ControlBorder", Argb(0x1F000000), Argb(0x18FFFFFF));
        Set("StrongBorder", Argb(0x72000000), Argb(0x8BFFFFFF));
        Set("CardFill", Argb(0xB3FFFFFF), Argb(0x0DFFFFFF));
        Set("CardBorder", Argb(0x0F000000), Argb(0x19000000));
        Set("Footer", Argb(0x08000000), Argb(0x20000000));
        Set("ErrorFill", Argb(0xFFFDE7E9), Argb(0xFF442726));
        Set("ErrorIcon", Argb(0xFFC42B1C), Argb(0xFFFF99A4));
    }

    private static Color Argb(uint x) => Color.FromArgb((byte)(x >> 24), (byte)(x >> 16), (byte)(x >> 8), (byte)x);

    private static object? Read(string key, string name)
    {
        using var x = Registry.CurrentUser.OpenSubKey(key);
        return x?.GetValue(name);
    }
}
