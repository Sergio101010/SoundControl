using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SoundControl.App.Behaviors;

/// <summary>
/// Menús desplegables usables con teclado: al abrirlos con el teclado el foco entra en ellos,
/// Esc los cierra y el foco vuelve al botón que los abrió (si no, se perdería en la nada).
/// </summary>
public static class PopupKeyboard
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(PopupKeyboard), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true)
        {
            return;
        }

        popup.Opened += OnOpened;
        popup.Closed += OnClosed;
        popup.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnOpened(object? sender, EventArgs e)
    {
        var popup = (Popup)sender!;
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice || popup.Child is not UIElement child)
        {
            return;
        }

        popup.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            child.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    private static void OnClosed(object? sender, EventArgs e)
    {
        var popup = (Popup)sender!;
        if (popup.Child?.IsKeyboardFocusWithin == true || Keyboard.FocusedElement is null)
        {
            ReturnFocus(popup);
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        var popup = (Popup)sender;
        popup.IsOpen = false;
        ReturnFocus(popup);
        e.Handled = true;
    }

    private static void ReturnFocus(Popup popup)
    {
        if (popup.PlacementTarget is IInputElement { Focusable: true } target)
        {
            Keyboard.Focus(target);
        }
    }
}
