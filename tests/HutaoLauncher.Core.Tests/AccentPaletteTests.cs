namespace HutaoLauncher.Core.Tests;

public sealed class AccentPaletteTests
{
    private static byte[] Image(params (Rgb Color, int Count)[] parts)
        => [.. parts.SelectMany(x => Enumerable.Repeat(new[] { x.Color.B, x.Color.G, x.Color.R, (byte)255 }, x.Count)).SelectMany(x => x)];

    [Fact]
    public void Picks_dominant_color_and_ignores_gray()
    {
        var picked = AccentPalette.Pick(Image((new(250, 250, 250), 500), (new(20, 20, 20), 500), (new(40, 80, 200), 200), (new(220, 120, 40), 60)))!.Value;
        Assert.True(picked.B > picked.G && picked.G > picked.R);
    }

    [Fact]
    public void Averages_red_on_both_ends_of_the_hue_circle()
    {
        var picked = AccentPalette.Pick(Image((new(220, 30, 40), 100), (new(220, 40, 30), 100)))!.Value;
        Assert.True(picked.R > 2 * picked.G && picked.R > 2 * picked.B);
    }

    [Fact]
    public void Has_no_color_when_image_is_gray_or_empty()
    {
        Assert.Null(AccentPalette.Pick([]));
        Assert.Null(AccentPalette.Pick(Image((new(128, 128, 128), 100), (new(255, 255, 255), 100))));
        Assert.Null(AccentPalette.Pick(Image((new(128, 128, 128), 1000), (new(200, 40, 40), 2))));
    }

    [Theory]
    [InlineData("#FF0000")]
    [InlineData("#FFEE00")]
    [InlineData("#00FF40")]
    [InlineData("#2040FF")]
    [InlineData("#C020D0")]
    public void Text_is_readable_on_every_hue(string color)
    {
        var x = AccentPalette.Create(Rgb.Parse(color)!.Value);
        // 深色主题按钮上是黑字，浅色主题按钮上是白字
        Assert.True((x.Light2.Luminance + 0.05) / 0.05 >= 7);
        Assert.True(1.05 / (x.Dark1.Luminance + 0.05) >= 4.5);
        Rgb[] shades = [x.Dark3, x.Dark2, x.Dark1, x.Base, x.Light1, x.Light2, x.Light3];
        Assert.Equal(shades.OrderBy(s => s.Luminance), shades);
    }

    [Fact]
    public void Color_text_round_trips()
    {
        Assert.Equal(new Rgb(1, 171, 255), Rgb.Parse(new Rgb(1, 171, 255).ToString()));
        foreach (var text in new[] { null, "", "#12345", "#GGGGGG", "1234567" })
            Assert.Null(Rgb.Parse(text));
    }
}
