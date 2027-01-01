namespace HutaoLauncher.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>WCAG 相对亮度，0 到 1。</summary>
    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    private static double Linear(byte x) => x / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    public static Rgb? Parse(string? text)
        => text is ['#', ..] && text.Length == 7 && int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var x)
            ? new Rgb((byte)(x >> 16), (byte)(x >> 8), (byte)x) : null;
}

/// <summary>从背景图得到的主题色，色阶的用途与 Windows 的主题色相同。</summary>
/// <param name="Light2">深色主题的按钮，上面是黑字。</param>
/// <param name="Dark1">浅色主题的按钮，上面是白字。</param>
public sealed record AccentPalette(Rgb Base, Rgb Light1, Rgb Light2, Rgb Light3, Rgb Dark1, Rgb Dark2, Rgb Dark3)
{
    private const int Bins = 36;
    /// <summary>有颜色的部分不到这个比例时，不算有主色。</summary>
    private const double MinWeight = 0.01;

    /// <summary>找出图片里占比最大的色相；黑白或几乎没有颜色时返回 null。</summary>
    /// <param name="bgra">每个像素 4 字节，缩小后的图片即可。</param>
    public static Rgb? Pick(ReadOnlySpan<byte> bgra)
    {
        Span<double> weights = stackalloc double[Bins];
        Span<double> hues = stackalloc double[Bins];
        Span<double> saturations = stackalloc double[Bins];
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (hue, saturation, lightness) = ToHsl(new Rgb(bgra[i + 2], bgra[i + 1], bgra[i]));
            // 鲜艳的颜色更有代表性；太亮、太暗的部分看不出颜色
            var weight = saturation * (1 - Math.Abs(2 * lightness - 1));
            if (weight < 0.1)
                continue;
            var bin = Math.Min((int)(hue * Bins), Bins - 1);
            weights[bin] += weight;
            hues[bin] += hue * weight;
            saturations[bin] += saturation * weight;
        }
        // 主色可能落在两格之间，所以连同相邻的两格一起比较
        var best = 0;
        var bestWeight = 0.0;
        for (var i = 0; i < Bins; i++)
        {
            var sum = weights[(i + Bins - 1) % Bins] + weights[i] + weights[(i + 1) % Bins];
            if (sum <= bestWeight)
                continue;
            (best, bestWeight) = (i, sum);
        }
        if (bestWeight <= 0 || bestWeight < MinWeight * (bgra.Length / 4))
            return null;
        double h = 0, s = 0;
        for (var d = -1; d <= 1; d++)
        {
            var i = (best + d + Bins) % Bins;
            // 红色在 0 和 1 两端，换算到同一侧再平均
            h += hues[i] + weights[i] * (best + d < 0 ? -1 : best + d >= Bins ? 1 : 0);
            s += saturations[i];
        }
        return FromHsl((h / bestWeight + 1) % 1, Math.Clamp(s / bestWeight, 0.35, 0.85), 0.5);
    }

    /// <summary>每一级按固定的亮度生成，任何色相上的文字都看得清。</summary>
    public static AccentPalette Create(Rgb color)
    {
        var (hue, saturation, _) = ToHsl(color);
        return new AccentPalette(At(0.21), At(0.35), At(0.48), At(0.66), At(0.13), At(0.08), At(0.035));

        Rgb At(double luminance)
        {
            double low = 0, high = 1;
            for (var i = 0; i < 16; i++)
            {
                var middle = (low + high) / 2;
                if (FromHsl(hue, saturation, middle).Luminance < luminance)
                    low = middle;
                else
                    high = middle;
            }
            return FromHsl(hue, saturation, low);
        }
    }

    private static (double Hue, double Saturation, double Lightness) ToHsl(Rgb x)
    {
        double r = x.R / 255.0, g = x.G / 255.0, b = x.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var delta = max - Math.Min(r, Math.Min(g, b));
        var lightness = max - delta / 2;
        if (delta == 0)
            return (0, 0, lightness);
        var hue = max == r ? (g - b) / delta : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
        return ((hue / 6 + 1) % 1, delta / (1 - Math.Abs(2 * lightness - 1)), lightness);
    }

    private static Rgb FromHsl(double hue, double saturation, double lightness)
    {
        return new Rgb(Channel(0), Channel(8), Channel(4));

        byte Channel(int n)
        {
            var k = (n + hue * 12) % 12;
            var x = lightness - saturation * Math.Min(lightness, 1 - lightness) * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1)));
            return (byte)Math.Round(Math.Clamp(x, 0, 1) * 255);
        }
    }
}
