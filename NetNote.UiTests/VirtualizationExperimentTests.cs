using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NetNote.UiTests;

/// <summary>
/// Experiment (NETNOTE_PERF=1 only): does a row growing far down a virtualized list make the panel rebuild
/// its rows, depending on how the list sits in the ScrollViewer?
/// </summary>
public class VirtualizationExperimentTests
{
    public sealed class Row : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private string _text = "";
        public string Text { get => _text; set => SetProperty(ref _text, value); }
    }

    [AvaloniaTheory]
    [InlineData("nested", 0.0, false)]
    [InlineData("nested", 0.0, true)]
    [InlineData("measured", 0.0, false)]
    [InlineData("measured", 0.0, true)]
    public void GrowingRow(string layout, double cacheLength, bool scrollLikeAUser)
    {
        if (Environment.GetEnvironmentVariable("NETNOTE_PERF") != "1")
            return;

        var rows = new ObservableCollection<Row>(Enumerable.Range(0, 300).Select(i => new Row { Text = $"Row {i}" }));
        var panel = layout == "measured"
            ? new FuncTemplate<Panel?>(() => new NetNote.Views.Controls.MeasuredStackPanel())
            : new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { CacheLength = cacheLength });
        var items = new ItemsControl
        {
            ItemsSource = rows,
            ItemsPanel = panel,
            ItemTemplate = new FuncDataTemplate<Row>((_, _) =>
                new TextBox { TextWrapping = Avalonia.Media.TextWrapping.Wrap, [!TextBox.TextProperty] = new Binding("Text") })
        };
        var scroll = new ScrollViewer
        {
            Content = layout != "direct"
                ? new StackPanel { Children = { new TextBlock { Text = "Title" }, items, new TextBlock { Text = "Footer" } } }
                : items
        };
        var window = new Window { Width = 600, Height = 500, Content = scroll };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        if (scrollLikeAUser)
        {
            // Wheel-like: small steps down until row 150 is on screen
            while (!window.GetVisualDescendants().OfType<TextBox>().Any(t => t.DataContext == rows[150]))
            {
                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + 120);
                Dispatcher.UIThread.RunJobs();
            }
        }
        else
        {
            items.ScrollIntoView(150);
            Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs();
        }

        var target = rows[150];
        TextBox? Box() => window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.DataContext == target && t.IsEffectivelyVisible);
        var box = Box()!;
        var result = "row kept";
        for (var i = 0; i < 100; i++)
        {
            target.Text += " grows";
            Dispatcher.UIThread.RunJobs();
            if (box.IsAttachedToVisualTree())
                continue;

            result = Box() is { } again ? $"row rebuilt at step {i}" : $"page jumped at step {i} (the row is off screen)";
            if (Box() is not { } next)
                break;
            box = next;
        }

        TestContext.Current.SendDiagnosticMessage($"PERF layout={layout} userScroll={scrollLikeAUser}: {result}");
        if (layout == "measured")
            Assert.Equal("row kept", result); // our panel must keep the row in place
        window.Close();
    }
}
