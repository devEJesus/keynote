using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Blocks are shown as plain TextBlocks; only the block being edited gets a TextBox (much cheaper rows on long
/// pages). A click on the shown text starts editing with the caret where the click was; Ctrl+click opens a link.
/// Usage: <c>behaviors:EditOnClick.Handler="{Binding}"</c> on the TextBlock that shows the block.
/// </summary>
public static class EditOnClick
{
    public static readonly AttachedProperty<IEditOnClickHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, IEditOnClickHandler?>("Handler", typeof(EditOnClick));

    public static IEditOnClickHandler? GetHandler(TextBlock textBlock) => textBlock.GetValue(HandlerProperty);
    public static void SetHandler(TextBlock textBlock, IEditOnClickHandler? value) => textBlock.SetValue(HandlerProperty, value);

    static EditOnClick()
    {
        HandlerProperty.Changed.AddClassHandler<TextBlock>((textBlock, args) =>
        {
            if (args.OldValue is null && args.NewValue is not null)
                textBlock.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble);
        });
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock textBlock || GetHandler(textBlock) is not { } handler
            || !e.GetCurrentPoint(textBlock).Properties.IsLeftButtonPressed)
            return;

        // Where in the shown text the click was (the text area starts inside the padding)
        var point = e.GetPosition(textBlock) - new Point(textBlock.Padding.Left, textBlock.Padding.Top);
        var hit = textBlock.TextLayout.HitTestPoint(point);
        var shownIndex = hit.TextPosition + (hit.IsTrailing ? 1 : 0);

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            handler.OpenLinkAtShown(shownIndex);
        else
            handler.BeginEditAtShown(shownIndex);

        e.Handled = true;
    }
}
