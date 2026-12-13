using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SoundControl.App.Behaviors;

/// <summary>
/// Mueve un slider con la rueda del mouse. Se activa desde un estilo:
/// <c>&lt;Setter Property="behaviors:SliderWheel.Step" Value="2" /&gt;</c>.
/// </summary>
public static class SliderWheel
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.RegisterAttached(
        "Step", typeof(double), typeof(SliderWheel), new PropertyMetadata(0d, OnStepChanged));

    public static double GetStep(DependencyObject element) => (double)element.GetValue(StepProperty);

    public static void SetStep(DependencyObject element, double value) => element.SetValue(StepProperty, value);

    private static void OnStepChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Slider slider)
        {
            return;
        }

        slider.PreviewMouseWheel -= OnPreviewMouseWheel;
        if ((double)e.NewValue > 0)
        {
            slider.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var slider = (Slider)sender;
        if (!slider.IsEnabled)
        {
            return;
        }

        var step = GetStep(slider);
        slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? step : -step), slider.Minimum, slider.Maximum);
        e.Handled = true;
    }
}
