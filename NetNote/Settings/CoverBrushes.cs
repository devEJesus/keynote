using Avalonia;
using Avalonia.Media;
using NetNote.Core.Models;

namespace NetNote.Settings;

/// <summary>The gradient of each cover preset, as theme resources (so they follow light/dark and the calm/vivid setting).</summary>
public static class CoverBrushes
{
    public static string Key(string presetName) => "Cover" + char.ToUpperInvariant(presetName[0]) + presetName[1..] + "Brush";

    public static IEnumerable<(string Key, IBrush Brush)> Build(ContentStyle style, bool dark)
    {
        var tones = ContentTones.Build(style, dark);
        foreach (var preset in Covers.Presets)
        {
            yield return (Key(preset.Name), new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(tones[ContentTones.Key(preset.From, "Strong")], 0),
                    new GradientStop(tones[ContentTones.Key(preset.To, "Strong")], 1)
                ]
            });
        }
    }
}
