using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Attached properties for a TextBox used as an inline editor (e.g. renaming a page in the tree).
/// Usage in XAML:
/// <code>
/// &lt;TextBox behaviors:InlineEdit.IsActive="{Binding IsEditing}"
///          behaviors:InlineEdit.CommitCommand="{Binding CommitRenameCommand}" /&gt;
/// </code>
/// Focus is a View concern (a ViewModel can't focus a control), so it lives here instead of in a ViewModel.
/// </summary>
public static class InlineEdit
{
    /// <summary>When this becomes true, the TextBox gets focus and selects all its text.</summary>
    public static readonly AttachedProperty<bool> IsActiveProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsActive", typeof(InlineEdit));

    /// <summary>Executed when the TextBox loses focus (clicking elsewhere saves the edit).</summary>
    public static readonly AttachedProperty<ICommand?> CommitCommandProperty =
        AvaloniaProperty.RegisterAttached<TextBox, ICommand?>("CommitCommand", typeof(InlineEdit));

    public static bool GetIsActive(TextBox textBox) => textBox.GetValue(IsActiveProperty);
    public static void SetIsActive(TextBox textBox, bool value) => textBox.SetValue(IsActiveProperty, value);

    public static ICommand? GetCommitCommand(TextBox textBox) => textBox.GetValue(CommitCommandProperty);
    public static void SetCommitCommand(TextBox textBox, ICommand? value) => textBox.SetValue(CommitCommandProperty, value);

    static InlineEdit()
    {
        IsActiveProperty.Changed.AddClassHandler<TextBox>((textBox, _) =>
        {
            if (GetIsActive(textBox))
                FocusLater(textBox);
        });

        CommitCommandProperty.Changed.AddClassHandler<TextBox>((textBox, args) =>
        {
            // Subscribe once, when the command is first set
            if (args.OldValue is null && args.NewValue is not null)
                textBox.LostFocus += OnLostFocus;
            else if (args.NewValue is null)
                textBox.LostFocus -= OnLostFocus;
        });
    }

    private static void FocusLater(TextBox textBox)
    {
        // Wait until pending work is done: the TextBox may not be visible / in the tree yet,
        // and a context menu that was just clicked may still be giving focus back to the tree.
        Dispatcher.UIThread.Post(() =>
        {
            if (!GetIsActive(textBox))
                return;

            textBox.Focus();
            textBox.SelectAll();
        }, DispatcherPriority.Background);
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox || !GetIsActive(textBox))
            return;

        var command = GetCommitCommand(textBox);
        if (command?.CanExecute(null) == true)
            command.Execute(null);
    }
}
