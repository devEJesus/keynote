using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NetNote.Views;

public partial class ChoiceDialog : Window
{
    public ChoiceDialog()
    {
        InitializeComponent();
    }

    // Closing a window with a result is a View-only job: the button's Tag holds the answer's index
    private void OnChoiceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
            Close((int?)index);
    }

    // Esc, like closing with the X, is no answer (null; not 0, which would be the first choice)
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Close((int?)null);
            e.Handled = true;
        }
    }
}
