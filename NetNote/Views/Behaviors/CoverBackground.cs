using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using NetNote.Core.Models;
using NetNote.Settings;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Paints a Border with a page's cover when that is a gradient (a picture cover is shown by an Image over it). The brush comes from
/// the theme's resources, so it follows light/dark and the calm/vivid setting.
/// Usage: <c>behaviors:CoverBackground.Value="{Binding Page.Cover}"</c>.
/// </summary>
public static class CoverBackground
{
    public static readonly AttachedProperty<string?> ValueProperty =
        AvaloniaProperty.RegisterAttached<Border, string?>("Value", typeof(CoverBackground));

    public static string? GetValue(Border border) => border.GetValue(ValueProperty);
    public static void SetValue(Border border, string? value) => border.SetValue(ValueProperty, value);

    static CoverBackground()
    {
        ValueProperty.Changed.AddClassHandler<Border>((border, e) =>
        {
            if (Covers.PresetOf(e.NewValue as string) is { } preset)
                border.Bind(Border.BackgroundProperty, border.GetResourceObservable(CoverBrushes.Key(preset.Name)));
            else
                border.ClearValue(Border.BackgroundProperty);
        });
    }
}
