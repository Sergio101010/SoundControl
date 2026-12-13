using SoundControl.Core.Config;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using SoundControl.App.ViewModels;

namespace SoundControl.App.Services;

/// <summary>
/// El icono de la bandeja: clic izquierdo abre el mini mezclador, clic derecho el menú.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly TaskbarIcon _icon;
    private Popup? _popup;

    public TrayService(MixerViewModel viewModel)
    {
        var content = new TrayPopup { DataContext = viewModel };
        content.OpenRequested += (_, _) =>
        {
            _icon?.CloseTrayPopup();
            OpenRequested?.Invoke(this, EventArgs.Empty);
        };

        _icon = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/SoundControl;component/Assets/SoundControl.ico")),
            ToolTipText = "SoundControl",
            TrayPopup = content,
            PopupActivation = PopupActivationMode.LeftClick,
            MenuActivation = PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
            ContextMenu = BuildMenu(viewModel),
            DataContext = viewModel,
        };
        _icon.SetBinding(TaskbarIcon.ToolTipTextProperty, new Binding(nameof(MixerViewModel.TrayToolTip)) { Source = viewModel });
        _icon.TrayPopupOpen += (_, _) => HookPopup();
        _icon.ForceCreate(enablesEfficiencyMode: false);
    }

    /// <summary>El usuario pidió la ventana completa.</summary>
    public event EventHandler? OpenRequested;

    /// <summary>El usuario eligió "Salir".</summary>
    public event EventHandler? ExitRequested;

    /// <summary>El mini mezclador se abrió o se cerró.</summary>
    public event EventHandler? PopupVisibilityChanged;

    public bool IsPopupOpen => _popup?.IsOpen == true;

    public void ShowNotification(string title, string message) =>
        _icon.ShowNotification(title, message, NotificationIcon.Info);

    public void Dispose() => _icon.Dispose();

    private void HookPopup()
    {
        if (_popup is not null || _icon.TrayPopupResolved is not { } popup)
        {
            return;
        }

        _popup = popup;
        popup.Opened += (_, _) => PopupVisibilityChanged?.Invoke(this, EventArgs.Empty);
        popup.Closed += (_, _) => PopupVisibilityChanged?.Invoke(this, EventArgs.Empty);
        PopupVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private ContextMenu BuildMenu(MixerViewModel viewModel)
    {
        var app = Application.Current;
        var itemStyle = (Style)app.FindResource("DarkMenuItem");
        var separatorStyle = (Style)app.FindResource("DarkMenuSeparator");

        MenuItem Item(string header, Action? click = null)
        {
            var item = new MenuItem { Header = header, Style = itemStyle };
            if (click is not null)
            {
                item.Click += (_, _) => click();
            }

            return item;
        }

        MenuItem Toggle(string header, string property)
        {
            var item = Item(header);
            item.IsCheckable = true;
            item.SetBinding(MenuItem.IsCheckedProperty, new Binding(property) { Source = viewModel, Mode = BindingMode.TwoWay });
            return item;
        }

        var open = Item("Abrir SoundControl", () => OpenRequested?.Invoke(this, EventArgs.Empty));
        open.FontWeight = FontWeights.SemiBold;

        var menu = new ContextMenu { Style = (Style)app.FindResource("DarkContextMenu"), DataContext = viewModel };
        menu.Items.Add(open);
        menu.Items.Add(new Separator { Style = separatorStyle });
        var profileItems = new List<object>();
        var profilesAnchor = new Separator { Style = separatorStyle };
        menu.Items.Add(profilesAnchor);
        menu.Items.Add(Toggle("Reglas activas", nameof(MixerViewModel.RulesEnabled)));
        menu.Items.Add(Toggle("Iniciar con Windows", nameof(MixerViewModel.StartWithWindows)));
        menu.Items.Add(new Separator { Style = separatorStyle });
        menu.Items.Add(Item("Salir", () => ExitRequested?.Invoke(this, EventArgs.Empty)));

        // El estado del inicio con Windows vive en el registro: se relee al abrir el menú.
        menu.Opened += (_, _) =>
        {
            viewModel.RefreshStartWithWindows();

            // Los perfiles cambian: se rehacen al abrir el menú, justo antes de "Reglas activas".
            foreach (var item in profileItems)
            {
                menu.Items.Remove(item);
            }

            profileItems.Clear();
            var index = menu.Items.IndexOf(profilesAnchor);
            foreach (var profile in viewModel.Profiles)
            {
                var item = Item("Perfil: " + profile.Name, () => profile.ActivateCommand.Execute(null));
                item.IsChecked = profile.IsActive;
                if (Hotkey.Parse(profile.Hotkey) is { } hotkey)
                {
                    item.Header = $"Perfil: {profile.Name}   ({hotkey.Display})";
                }

                menu.Items.Insert(index++, item);
                profileItems.Add(item);
            }
        };
        return menu;
    }
}
