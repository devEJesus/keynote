using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Reports text selected in a block's TextBox (and where it starts on screen), so the block can show its
/// formatting toolbar above it. Usage: <c>behaviors:SelectionToolbar.Handler="{Binding}"</c>.
/// </summary>
public static class SelectionToolbar
{
    public static readonly AttachedProperty<BlockViewModel?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<TextBox, BlockViewModel?>("Handler", typeof(SelectionToolbar));

    public static BlockViewModel? GetHandler(TextBox box) => box.GetValue(HandlerProperty);
    public static void SetHandler(TextBox box, BlockViewModel? value) => box.SetValue(HandlerProperty, value);

    static SelectionToolbar()
    {
        HandlerProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.PropertyChanged -= OnPropertyChanged;
            if (e.NewValue is not null)
                box.PropertyChanged += OnPropertyChanged;
        });
    }

    private static void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.SelectionStartProperty && e.Property != TextBox.SelectionEndProperty)
            return;
        if (sender is not TextBox { IsFocused: true } box || GetHandler(box) is not { } block)
            return;

        var start = Math.Min(box.SelectionStart, box.SelectionEnd);
        var end = Math.Max(box.SelectionStart, box.SelectionEnd);
        if (start == end)
        {
            block.OnTextSelected(null, 0);
            return;
        }

        // Where the selection starts, from the left of the block's text
        var layout = box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault()?.TextLayout;
        var x = layout is null ? 0 : layout.HitTestTextPosition(start).X + box.Padding.Left;
        block.OnTextSelected((start, end), x);
    }
}
