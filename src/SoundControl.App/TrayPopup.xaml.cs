using System.Windows;
using System.Windows.Controls;

namespace SoundControl.App;

public partial class TrayPopup : UserControl
{
    public TrayPopup() => InitializeComponent();

    /// <summary>El usuario pidió abrir la ventana completa.</summary>
    public event EventHandler? OpenRequested;

    private void Open_Click(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, EventArgs.Empty);
}
