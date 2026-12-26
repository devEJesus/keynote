using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Blocks are shown as plain TextBlocks; only the block being edited gets a TextBox (much cheaper rows on long
/// pages). A click on the shown text starts editing with the caret where the click was; a click on a link
/// opens it (Ctrl+click too). Hovering a page link shows a preview of the page.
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
            {
                textBlock.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble);
                textBlock.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble);
                textBlock.AddHandler(InputElement.PointerExitedEvent, OnPointerExited, RoutingStrategies.Bubble);
            }
        });
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock textBlock || GetHandler(textBlock) is not { } handler
            || !e.GetCurrentPoint(textBlock).Properties.IsLeftButtonPressed)
            return;

        var shownIndex = ShownIndexAt(textBlock, e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || OnLink(textBlock, e, handler))
            handler.OpenLinkAtShown(shownIndex);
        else
            handler.BeginEditAtShown(shownIndex);

        e.Handled = true;
    }

    // Where in the shown text the pointer is (the text area starts inside the padding)
    private static int ShownIndexAt(TextBlock textBlock, PointerEventArgs e)
    {
        var point = e.GetPosition(textBlock) - new Point(textBlock.Padding.Left, textBlock.Padding.Top);
        var hit = textBlock.TextLayout.HitTestPoint(point);
        return hit.TextPosition + (hit.IsTrailing ? 1 : 0);
    }

    // On the link's characters themselves (not past the end of a line that ends with a link)
    private static bool OnLink(TextBlock textBlock, PointerEventArgs e, IEditOnClickHandler handler)
    {
        var point = e.GetPosition(textBlock) - new Point(textBlock.Padding.Left, textBlock.Padding.Top);
        var hit = textBlock.TextLayout.HitTestPoint(point);
        return hit.IsInside && handler.HasLinkAtShown(hit.TextPosition);
    }

    // ---------- Hover: a hand over links, a preview card over page links ----------

    private static Guid? _previewed;

    private static void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not TextBlock textBlock || GetHandler(textBlock) is not { } handler)
            return;

        var onLink = OnLink(textBlock, e, handler);
        textBlock.Cursor = onLink ? new Cursor(StandardCursorType.Hand) : null;

        var page = onLink ? handler.PageLinkAtShown(ShownIndexAt(textBlock, e)) : null;
        if (page == _previewed)
            return;

        _previewed = page;
        ToolTip.SetIsOpen(textBlock, false);
        ToolTip.SetTip(textBlock, null);
        if (page is { } id)
            _ = ShowPreviewAsync(textBlock, handler, id);
    }

    private static void OnPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is not TextBlock textBlock)
            return;

        _previewed = null;
        textBlock.Cursor = null;
        ToolTip.SetIsOpen(textBlock, false);
        ToolTip.SetTip(textBlock, null);
    }

    private static async Task ShowPreviewAsync(TextBlock textBlock, IEditOnClickHandler handler, Guid pageId)
    {
        if (await handler.PreviewPageAsync(pageId) is not { } preview || _previewed != pageId)
            return; // gone, or the pointer moved on meanwhile

        ToolTip.SetTip(textBlock, PreviewCard(preview));
        ToolTip.SetShowDelay(textBlock, 350);
        ToolTip.SetIsOpen(textBlock, true);
    }

    private static Control PreviewCard(PagePreview preview)
    {
        var title = new TextBlock
        {
            Text = preview.Icon is { } icon ? $"{icon}  {preview.Title}" : preview.Title,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            FontSize = 14,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var snippet = new TextBlock
        {
            Text = preview.Snippet,
            FontSize = 12,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MaxLines = 4,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 0)
        };
        snippet.Bind(TextBlock.ForegroundProperty, snippet.GetResourceObservable("TextFillColorSecondaryBrush"));
        return new StackPanel { Width = 280, Children = { title, snippet }, Classes = { "pagePreview" } };
    }
}
