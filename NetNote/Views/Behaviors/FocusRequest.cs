using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Lets a ViewModel ask for a TextBox to be focused with the caret at a given position.
/// Usage: <c>behaviors:FocusRequest.Caret="{Binding FocusCaret, Mode=TwoWay}"</c>.
/// The ViewModel sets a caret position (int.MaxValue = end of text, <see cref="SelectAll"/> = select everything);
/// this behavior focuses the TextBox,
/// places the caret, and sets the value back to null, so a recycled container never steals focus later.
/// </summary>
public static class FocusRequest
{
    /// <summary>Caret value meaning "select all the text" (e.g. a new page's default title, to type over it).</summary>
    public const int SelectAll = -1;

    public static readonly AttachedProperty<int?> CaretProperty =
        AvaloniaProperty.RegisterAttached<TextBox, int?>("Caret", typeof(FocusRequest));

    /// <summary>Like Caret, but selects a range (e.g. the text a formatting shortcut just wrapped).</summary>
    public static readonly AttachedProperty<TextSelection?> SelectionProperty =
        AvaloniaProperty.RegisterAttached<TextBox, TextSelection?>("Selection", typeof(FocusRequest));

    public static TextSelection? GetSelection(TextBox textBox) => textBox.GetValue(SelectionProperty);
    public static void SetSelection(TextBox textBox, TextSelection? value) => textBox.SetValue(SelectionProperty, value);

    public static int? GetCaret(TextBox textBox) => textBox.GetValue(CaretProperty);
    public static void SetCaret(TextBox textBox, int? value) => textBox.SetValue(CaretProperty, value);

    /// <summary>Set to true to give a (non-text) control the keyboard focus, e.g. the block list while blocks are selected.</summary>
    public static readonly AttachedProperty<bool> NowProperty =
        AvaloniaProperty.RegisterAttached<InputElement, bool>("Now", typeof(FocusRequest));

    public static bool GetNow(InputElement element) => element.GetValue(NowProperty);
    public static void SetNow(InputElement element, bool value) => element.SetValue(NowProperty, value);

    static FocusRequest()
    {
        NowProperty.Changed.AddClassHandler<InputElement>((element, _) =>
        {
            if (!GetNow(element))
                return;

            Dispatcher.UIThread.Post(() =>
            {
                element.Focus();
                SetNow(element, false);
            }, DispatcherPriority.Background);
        });

        SelectionProperty.Changed.AddClassHandler<TextBox>((textBox, _) =>
        {
            if (GetSelection(textBox) is null)
                return;

            // After the new text has reached the TextBox (it comes through the Text binding)
            Dispatcher.UIThread.Post(() =>
            {
                if (GetSelection(textBox) is not { } selection)
                    return;

                var length = textBox.Text?.Length ?? 0;
                textBox.Focus();
                textBox.SelectionStart = Math.Clamp(selection.Start, 0, length);
                textBox.SelectionEnd = Math.Clamp(selection.End, 0, length);
                SetSelection(textBox, null);
            }, DispatcherPriority.Background);
        });

        CaretProperty.Changed.AddClassHandler<TextBox>((textBox, _) =>
        {
            if (GetCaret(textBox) is null)
                return;

            // Wait until layout is done: a just-added block may not be in the visual tree yet
            Dispatcher.UIThread.Post(() =>
            {
                if (GetCaret(textBox) is not { } caret)
                    return;

                textBox.Focus();
                if (caret == SelectAll)
                {
                    textBox.SelectAll();
                }
                else
                {
                    var position = Math.Clamp(caret, 0, textBox.Text?.Length ?? 0);
                    textBox.SelectionStart = position;
                    textBox.SelectionEnd = position;
                    textBox.CaretIndex = position;
                }

                SetCaret(textBox, null); // flows back to the ViewModel (two-way binding)
            }, DispatcherPriority.Background);
        });
    }
}
