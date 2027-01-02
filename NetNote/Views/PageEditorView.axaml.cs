using Avalonia;
using Avalonia.Controls;

namespace NetNote.Views;

public partial class PageEditorView : UserControl
{
    public PageEditorView()
    {
        InitializeComponent();

        // The view is reused from page to page: a page opens at its top, not where the last one was scrolled to
        PageScroller.Offset = default;
        DataContextChanged += (_, _) => PageScroller.Offset = default;
    }
}
