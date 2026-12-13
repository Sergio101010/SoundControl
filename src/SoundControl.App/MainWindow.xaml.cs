using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using SoundControl.App.ViewModels;

namespace SoundControl.App;

public partial class MainWindow : Window
{
    private readonly MixerViewModel _viewModel;
    private readonly string _logDirectory;

    public MainWindow(MixerViewModel viewModel, string logDirectory)
    {
        _viewModel = viewModel;
        _logDirectory = logDirectory;
        InitializeComponent();
        DataContext = _viewModel;
    }

    /// <summary>Cuando es false, cerrar la ventana solo la oculta y la app sigue en la bandeja.</summary>
    public bool AllowClose { get; set; }

    /// <summary>Se cerró la ventana con la X y la app siguió en la bandeja.</summary>
    public event EventHandler? HiddenToTray;

    /// <summary>Muestra la ventana al frente, aunque estuviera oculta o minimizada.</summary>
    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }


    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SettingsPopup_Opened(object sender, EventArgs e) => _viewModel.RefreshStartWithWindows();

    private void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.IsChecked = false;
        var dialog = new SaveFileDialog
        {
            Title = "Exportar configuración de SoundControl",
            FileName = $"soundcontrol-config-{DateTime.Now:yyyyMMdd}.json",
            Filter = "Configuración (*.json)|*.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) == true)
        {
            Try(() => _viewModel.ExportSettings(dialog.FileName), "No se pudo exportar");
        }
    }

    private void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.IsChecked = false;
        var dialog = new OpenFileDialog
        {
            Title = "Importar configuración de SoundControl",
            Filter = "Configuración (*.json)|*.json|Todos los archivos (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var answer = MessageBox.Show(this,
            "Tus reglas, perfiles, atajos y ajustes actuales se reemplazarán por los del archivo.\n\nAntes se guardará una copia de los actuales junto a config.json.",
            "Importar configuración", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            Try(() => _viewModel.ImportSettings(dialog.FileName), "No se pudo importar");
        }
    }

    private void RestoreDefaults_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.IsChecked = false;
        var answer = MessageBox.Show(this,
            "Se borrarán tus reglas, perfiles, atajos, dispositivos fijados y salidas por app, y los ajustes volverán a los de fábrica.\n\nAntes se guardará una copia de la configuración actual junto a config.json.",
            "Restaurar valores por defecto", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            Try(_viewModel.RestoreDefaults, "No se pudo restaurar");
        }
    }

    private void Try(Action action, string failure)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"{failure}: {ex.Message}", "SoundControl", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var lines = _viewModel.VisibleEventLines();
        if (lines.Count == 0)
        {
            MessageBox.Show(this, "No hay cambios que exportar con el filtro actual.", "SoundControl", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Exportar registro de cambios",
            FileName = $"soundcontrol-cambios-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "Texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "No se pudo guardar el archivo: " + ex.Message, "SoundControl", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_logDirectory}\"") { UseShellExecute = true });


}
