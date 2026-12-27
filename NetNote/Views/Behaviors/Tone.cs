using Avalonia;
using Avalonia.Controls;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Gives an element the class of a colour tone by name ("blue" → <c>tone-blue</c>), so styles can colour it from the
/// theme's tone resources and it follows light/dark and the calm/vivid setting.
/// Usage: <c>behaviors:Tone.Name="{Binding Tone}"</c>.
/// </summary>
public static class Tone
{
    public static readonly AttachedProperty<string?> NameProperty =
        AvaloniaProperty.RegisterAttached<StyledElement, string?>("Name", typeof(Tone));

    public static string? GetName(StyledElement element) => element.GetValue(NameProperty);
    public static void SetName(StyledElement element, string? value) => element.SetValue(NameProperty, value);

    static Tone()
    {
        NameProperty.Changed.AddClassHandler<StyledElement>((element, e) =>
        {
            if (e.OldValue is string old && old.Length > 0)
                element.Classes.Remove("tone-" + old.ToLowerInvariant());
            if (e.NewValue is string name && name.Length > 0)
                element.Classes.Add("tone-" + name.ToLowerInvariant());
        });
    }
}
