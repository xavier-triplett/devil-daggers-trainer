using System;
using System.IO.Packaging;
using System.Windows.Media;

namespace DevilDaggersTrainer;

// The two click-through windows draw on separate threads. Share only immutable resources.
internal static class Hud
{
    public static readonly Typeface Pixel = new(
        new FontFamily(PackUriHelper.Create(new Uri("application:///")), "/Devil Daggers Trainer;component/embedded/#Pit Serif"),
        System.Windows.FontStyles.Normal, System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);

    public static readonly Brush Silver = Solid("#e1e2e4"), Gold = Solid("#ffd26a"), Red = Solid("#ff5d48"),
        Muted = Solid("#b6b1ac"), Shadow = Solid("#e0000000");

    public static Brush Solid(string color)
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public static Brush Shaded(string light, string dark)
    {
        LinearGradientBrush brush = new((Color)ColorConverter.ConvertFromString(light),
            (Color)ColorConverter.ConvertFromString(dark), 90);
        brush.Freeze();
        return brush;
    }
}
