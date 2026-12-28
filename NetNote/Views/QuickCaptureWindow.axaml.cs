using Avalonia.Controls;
using Avalonia.Input;
using NetNote.ViewModels;

namespace NetNote.Views;

public partial class QuickCaptureWindow : Window
{
    public QuickCaptureWindow()
    {
        InitializeComponent();

        Opened += (_, _) => NoteText.Focus();

        // Clicking elsewhere puts an empty box away, like a launcher. With text in it the box stays: nothing typed is lost, and
        // nothing is added to the journal that wasn't asked for (Enter adds it, Esc throws it away)
        Deactivated += (_, _) =>
        {
            if (DataContext is QuickCaptureViewModel { Text: var text } && string.IsNullOrWhiteSpace(text))
                Close();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && DataContext is QuickCaptureViewModel model)
        {
            model.CancelCommand.Execute(null);
            e.Handled = true;
        }
    }
}
