using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Lets a ViewModel ask for a TextBox to be focused with the caret at a given position.
/// Usage: <c>behaviors:FocusRequest.Caret="{Binding FocusCaret, Mode=TwoWay}"</c>.
/// The ViewModel sets a caret position (int.MaxValue = end of text); this behavior focuses the TextBox,
/// places the caret, and sets the value back to null, so a recycled container never steals focus later.
/// </summary>
public static class FocusRequest
{
    public static readonly AttachedProperty<int?> CaretProperty =
        AvaloniaProperty.RegisterAttached<TextBox, int?>("Caret", typeof(FocusRequest));

    public static int? GetCaret(TextBox textBox) => textBox.GetValue(CaretProperty);
    public static void SetCaret(TextBox textBox, int? value) => textBox.SetValue(CaretProperty, value);

    static FocusRequest()
    {
        CaretProperty.Changed.AddClassHandler<TextBox>((textBox, _) =>
        {
            if (GetCaret(textBox) is null)
                return;

            // Wait until layout is done: a just-added block may not be in the visual tree yet
            Dispatcher.UIThread.Post(() =>
            {
                if (GetCaret(textBox) is not { } caret)
                    return;

                var position = Math.Clamp(caret, 0, textBox.Text?.Length ?? 0);
                textBox.Focus();
                textBox.SelectionStart = position;
                textBox.SelectionEnd = position;
                textBox.CaretIndex = position;

                SetCaret(textBox, null); // flows back to the ViewModel (two-way binding)
            }, DispatcherPriority.Background);
        });
    }
}
