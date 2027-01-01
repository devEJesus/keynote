using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Sends the editor keys of a block's TextBox to its ViewModel.
/// Usage: <c>behaviors:BlockKeyboard.Handler="{Binding}"</c> (the block ViewModel).
/// This class only translates keys and reads the caret position; what each key does is decided
/// in the ViewModel, where it can be tested without a UI.
/// </summary>
public static class BlockKeyboard
{
    public static readonly AttachedProperty<IBlockKeyHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<TextBox, IBlockKeyHandler?>("Handler", typeof(BlockKeyboard));

    public static IBlockKeyHandler? GetHandler(TextBox textBox) => textBox.GetValue(HandlerProperty);
    public static void SetHandler(TextBox textBox, IBlockKeyHandler? value) => textBox.SetValue(HandlerProperty, value);

    static BlockKeyboard()
    {
        HandlerProperty.Changed.AddClassHandler<TextBox>((textBox, args) =>
        {
            // Subscribe once. When a recycled TextBox gets another block, only the property value changes;
            // the handlers read the current value on every event.
            if (args.OldValue is null && args.NewValue is not null)
            {
                // Tunnel: we see the key before the TextBox does, so we can stop it (e.g. Enter adding a line break)
                textBox.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
                textBox.LostFocus += OnLostFocus;
                textBox.GotFocus += OnGotFocus;
            }
            else if (args.NewValue is null)
            {
                textBox.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
                textBox.LostFocus -= OnLostFocus;
                textBox.GotFocus -= OnGotFocus;
            }
        });
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox textBox || GetHandler(textBox) is not { } handler)
            return;

        BlockKey? key = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter, KeyModifiers.None) => BlockKey.Enter,
            (Key.Back, KeyModifiers.None) => BlockKey.Backspace,
            (Key.Up, KeyModifiers.None) => BlockKey.Up,
            (Key.Down, KeyModifiers.None) => BlockKey.Down,
            (Key.Escape, _) => BlockKey.Escape,
            (Key.Up, KeyModifiers.Alt) => BlockKey.MoveUp,
            (Key.Down, KeyModifiers.Alt) => BlockKey.MoveDown,
            (Key.Z, KeyModifiers.Control) => BlockKey.Undo,
            (Key.Y, KeyModifiers.Control) => BlockKey.Redo,
            (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => BlockKey.Redo,
            (Key.Tab, KeyModifiers.None) => BlockKey.Indent,
            (Key.Tab, KeyModifiers.Shift) => BlockKey.Outdent,
            (Key.B, KeyModifiers.Control) => BlockKey.Bold,
            (Key.I, KeyModifiers.Control) => BlockKey.Italic,
            (Key.E, KeyModifiers.Control) => BlockKey.InlineCode,
            (Key.X, KeyModifiers.Control | KeyModifiers.Shift) => BlockKey.Strike,
            (Key.U, KeyModifiers.Control) => BlockKey.Underline,
            (Key.V, KeyModifiers.Control) => BlockKey.Paste,
            (Key.Insert, KeyModifiers.Shift) => BlockKey.Paste,
            (Key.Up, KeyModifiers.Shift) => BlockKey.SelectUp,
            (Key.Down, KeyModifiers.Shift) => BlockKey.SelectDown,
            _ => null
        };

        if (key is not null && handler.OnKey(key.Value, GetCaret(textBox)))
            e.Handled = true;
    }

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox textBox)
            GetHandler(textBox)?.OnFocused();
    }

    /// <summary>How often a focused TextBox was taken off the screen (for performance tests).</summary>
    internal static int RowRebuilds;

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox || GetHandler(textBox) is not { } handler)
            return;

        // Lost because it was removed from the screen, not because the user went elsewhere: the list's
        // virtualization can rebuild rows when one changes height (e.g. a line wraps while typing).
        // The item is still there, in a new TextBox: give it the focus back.
        if (!textBox.IsAttachedToVisualTree())
        {
            RowRebuilds++;
            var (start, end) = (textBox.SelectionStart, textBox.SelectionEnd);
            Dispatcher.UIThread.Post(() => handler.RestoreFocus(start, end), DispatcherPriority.Input);
        }
        else
        {
            handler.OnFocusLost(); // the user went elsewhere
        }
    }

    private static BlockCaret GetCaret(TextBox textBox)
    {
        var caret = textBox.CaretIndex;
        var start = Math.Min(textBox.SelectionStart, textBox.SelectionEnd);
        var end = Math.Max(textBox.SelectionStart, textBox.SelectionEnd);
        var hasSelection = start != end;

        // Which visual line the caret is on (wrapped text has several), from the TextBox's text layout
        var layout = textBox.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault()?.TextLayout;
        if (layout is null)
            return new BlockCaret(caret, hasSelection, OnFirstLine: true, OnLastLine: true, start, end);

        var line = layout.GetLineIndexFromCharacterIndex(caret, trailingEdge: false);
        return new BlockCaret(caret, hasSelection,
            OnFirstLine: line == 0,
            OnLastLine: line == layout.TextLines.Count - 1,
            start, end);
    }
}
