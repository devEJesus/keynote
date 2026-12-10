using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Runs commands for the mouse's side buttons (Back / Forward), like in a browser.
/// Usage: <c>behaviors:MouseNavigation.BackCommand="{Binding GoBackCommand}"</c> on a window.
/// </summary>
public static class MouseNavigation
{
    public static readonly AttachedProperty<ICommand?> BackCommandProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("BackCommand", typeof(MouseNavigation));

    public static readonly AttachedProperty<ICommand?> ForwardCommandProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("ForwardCommand", typeof(MouseNavigation));

    public static ICommand? GetBackCommand(Control control) => control.GetValue(BackCommandProperty);
    public static void SetBackCommand(Control control, ICommand? value) => control.SetValue(BackCommandProperty, value);
    public static ICommand? GetForwardCommand(Control control) => control.GetValue(ForwardCommandProperty);
    public static void SetForwardCommand(Control control, ICommand? value) => control.SetValue(ForwardCommandProperty, value);

    // Whether the pointer handler is already on a control (both properties share one handler)
    private static readonly AttachedProperty<bool> IsAttachedProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsAttached", typeof(MouseNavigation));

    static MouseNavigation()
    {
        BackCommandProperty.Changed.AddClassHandler<Control>((control, _) => Attach(control));
        ForwardCommandProperty.Changed.AddClassHandler<Control>((control, _) => Attach(control));
    }

    private static void Attach(Control control)
    {
        if (control.GetValue(IsAttachedProperty))
            return;

        control.SetValue(IsAttachedProperty, true);
        // Tunnel + handledEventsToo: it still works when the click lands on a TextBox, which handles presses
        control.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control)
            return;

        var properties = e.GetCurrentPoint(control).Properties;
        var command = properties.IsXButton1Pressed ? GetBackCommand(control)
            : properties.IsXButton2Pressed ? GetForwardCommand(control)
            : null;

        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }
    }
}
