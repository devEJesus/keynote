using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views;

public partial class SidebarView : UserControl
{
    public SidebarView()
    {
        InitializeComponent();

        // Tapped, not selection changed: clicking the page that's already selected must also show it
        AddHandler(TappedEvent, (_, e) =>
        {
            if (e.Source is Visual source && source.FindAncestorOfType<TreeViewItem>(includeSelf: true) is not null
                && DataContext is SidebarViewModel sidebar)
                sidebar.OnPageClicked();
        });
    }
}
