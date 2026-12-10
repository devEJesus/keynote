using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Ctrl+click in a TextBox opens the link under the click.
/// Usage: <c>behaviors:LinkClick.Handler="{Binding}"</c>. The click has already moved the caret there,
/// so the handler gets the caret position and finds the link itself.
/// </summary>
public static class LinkClick
{
    public static readonly AttachedProperty<ILinkHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<TextBox, ILinkHandler?>("Handler", typeof(LinkClick));

    public static ILinkHandler? GetHandler(TextBox textBox) => textBox.GetValue(HandlerProperty);
    public static void SetHandler(TextBox textBox, ILinkHandler? value) => textBox.SetValue(HandlerProperty, value);

    static LinkClick()
    {
        HandlerProperty.Changed.AddClassHandler<TextBox>((textBox, args) =>
        {
            if (args.OldValue is null && args.NewValue is not null)
                textBox.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        });
    }

    private static void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is TextBox textBox && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.InitialPressMouseButton == MouseButton.Left)
            GetHandler(textBox)?.OpenLinkAt(textBox.CaretIndex);
    }
}
