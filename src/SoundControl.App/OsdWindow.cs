using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SoundControl.App;

/// <summary>
/// Aviso breve arriba de la pantalla al usar un atajo ("Fortnite 45%", "Perfil: Juego").
/// No roba el foco ni recibe clics: se puede usar en medio de una partida en ventana sin bordes.
/// </summary>
public sealed class OsdWindow : Window
{
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { FontSize = 13, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _levelTrack = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border _level = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer _hideTimer;

    public OsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        SetResourceReference(ForegroundProperty, "TextBrush");
        _levelTrack.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
        _level.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _levelTrack.Child = _level;

        var header = new DockPanel();
        DockPanel.SetDock(_detail, Dock.Right);
        header.Children.Add(_detail);
        header.Children.Add(_title);

        var panel = new StackPanel();
        panel.Children.Add(header);
        panel.Children.Add(_levelTrack);

        var frame = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 12, 18, 12),
            Margin = new Thickness(12),
            Width = 300,
            Child = panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.5 },
        };
        frame.SetResourceReference(Border.BackgroundProperty, "OsdBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "PopupBorderBrush");
        Content = frame;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) =>
            {
                if (!_hideTimer.IsEnabled)
                {
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, fade);
        };
    }

    /// <summary>Muestra el aviso. <paramref name="level"/> entre 0 y 100 dibuja una barra de volumen.</summary>
    public void ShowMessage(string title, string detail = "", double? level = null)
    {
        _title.Text = title;
        _detail.Text = detail;
        _levelTrack.Visibility = level is null ? Visibility.Collapsed : Visibility.Visible;
        _level.Width = Math.Clamp(level ?? 0, 0, 100) / 100 * 264;

        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + 40;

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int GwlExStyle = -20;
        const int WsExTransparent = 0x20;
        const int WsExToolWindow = 0x80;
        const int WsExNoActivate = 0x08000000;
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
