using SoundControl.App.ViewModels;
using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.App.Services;

/// <summary>
/// Une los atajos guardados con lo que hacen, y cambia de perfil solo al abrir o cerrar las apps
/// que lo activan. Muestra un aviso breve en pantalla con el resultado.
/// </summary>
public sealed class ShortcutController : IDisposable
{
    private const double VolumeStep = 5;

    private readonly AudioEngine _engine;
    private readonly RulesService _rules;
    private readonly ChangeFeed _feed;
    private readonly MixerViewModel _mixer;
    private readonly HotkeyService _hotkeys = new();
    private readonly ProfileAutoSwitch _autoSwitch = new();
    private readonly OsdWindow _osd = new();

    public ShortcutController(AudioEngine engine, RulesService rules, ChangeFeed feed, MixerViewModel mixer)
    {
        _engine = engine;
        _rules = rules;
        _feed = feed;
        _mixer = mixer;

        _rules.Changed += (_, _) => RegisterHotkeys();
        _rules.ProfileActivated += (_, e) =>
        {
            if (!e.Automatic)
            {
                _autoSwitch.Reset();
            }
        };
        _engine.StateChanged += (_, state) => CheckAutoProfiles(state);
        Controls.HotkeyBox.CapturingChanged += OnCapturingChanged;
        RegisterHotkeys();
    }

    public void Dispose()
    {
        Controls.HotkeyBox.CapturingChanged -= OnCapturingChanged;
        _hotkeys.Dispose();
        _osd.Close();
    }

    private bool _suspended;

    private void OnCapturingChanged(object? sender, bool capturing)
    {
        _suspended = capturing;
        if (capturing)
        {
            _hotkeys.Suspend();
        }
        else
        {
            RegisterHotkeys();
        }
    }

    private void RegisterHotkeys()
    {
        if (_suspended)
        {
            return;
        }

        var bindings = new List<HotkeyBinding>();
        void Add(string? hotkey, string description, Action action, bool repeat = false)
        {
            if (hotkey is not null)
            {
                bindings.Add(new HotkeyBinding(hotkey, description, action, repeat));
            }
        }

        foreach (var profile in _rules.Profiles)
        {
            var id = profile.Id;
            Add(profile.Hotkey, $"activar el perfil \"{profile.Name}\"", () => ActivateProfile(id));
        }

        var global = _rules.Hotkeys;
        Add(global.ToggleRules, "pausar o activar las reglas", ToggleRules);
        Add(global.ForegroundVolumeUp, "subir la app en primer plano", () => AdjustForeground(VolumeStep), repeat: true);
        Add(global.ForegroundVolumeDown, "bajar la app en primer plano", () => AdjustForeground(-VolumeStep), repeat: true);
        Add(global.ForegroundMute, "silenciar la app en primer plano", MuteForeground);
        Add(global.NextOutput, "cambiar a la siguiente salida", NextOutput);

        foreach (var app in _rules.AllAppHotkeys)
        {
            var key = app.AppKey;
            Add(app.VolumeUp, $"subir {app.DisplayName}", () => AdjustApp(key, VolumeStep), repeat: true);
            Add(app.VolumeDown, $"bajar {app.DisplayName}", () => AdjustApp(key, -VolumeStep), repeat: true);
            Add(app.Mute, $"silenciar {app.DisplayName}", () => MuteApp(key));
        }

        if (_hotkeys.Register(bindings) is { Count: > 0 } failed)
        {
            foreach (var binding in failed)
            {
                _feed.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Warning,
                    Detail: $"El atajo {Hotkey.Parse(binding.Hotkey)?.Display ?? binding.Hotkey} para {binding.Description} no se pudo registrar: otra app ya lo usa. Elige otro."));
            }
        }
    }

    private void ActivateProfile(string profileId)
    {
        _rules.ActivateProfile(profileId);
        if (_rules.ActiveProfile is { } profile)
        {
            _osd.ShowMessage("Perfil: " + profile.Name, Rules(profile));
        }
    }

    private void ToggleRules()
    {
        _rules.RulesEnabled = !_rules.RulesEnabled;
        _osd.ShowMessage(_rules.RulesEnabled ? "Reglas activas" : "Reglas en pausa");
    }

    private void AdjustForeground(double delta)
    {
        if (ForegroundApp.CurrentAppKey() is not { } key || _mixer.AdjustApp(key, delta) is not { } result)
        {
            _osd.ShowMessage("Sin audio", "la ventana activa no tiene sonido");
            return;
        }

        ShowVolume(result);
    }

    private void MuteForeground()
    {
        if (ForegroundApp.CurrentAppKey() is not { } key || _mixer.ToggleAppMute(key) is not { } result)
        {
            _osd.ShowMessage("Sin audio", "la ventana activa no tiene sonido");
            return;
        }

        ShowVolume(result);
    }

    private void AdjustApp(string appKey, double delta)
    {
        if (_mixer.AdjustApp(appKey, delta) is { } result)
        {
            ShowVolume(result);
        }
        else
        {
            _osd.ShowMessage(AppName(appKey), "no está sonando");
        }
    }

    private void MuteApp(string appKey)
    {
        if (_mixer.ToggleAppMute(appKey) is { } result)
        {
            ShowVolume(result);
        }
        else
        {
            _osd.ShowMessage(AppName(appKey), "no está sonando");
        }
    }

    private void NextOutput()
    {
        if (_mixer.SwitchToNextOutput() is { } device)
        {
            _osd.ShowMessage("Salida: " + device.Name);
        }
    }

    private void ShowVolume(AppVolumeResult result) =>
        _osd.ShowMessage(result.Name, result.IsMuted ? "silenciado" : $"{result.Volume:0}%{(result.IsLocked ? " · bloqueado" : string.Empty)}", result.IsMuted ? 0 : result.Volume);

    private string AppName(string appKey) =>
        _rules.HotkeysForApp(appKey)?.DisplayName ?? appKey;

    private void CheckAutoProfiles(AudioSystemState state)
    {
        if (!_rules.RulesEnabled)
        {
            return;
        }

        var running = state.Outputs.SelectMany(d => d.Apps).Where(a => !a.IsSystemSounds).Select(a => a.Key).Distinct().ToList();
        if (_autoSwitch.Update(running, _rules.Profiles, _rules.ActiveProfile?.Id) is not { } profileId
            || _rules.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile)
        {
            return;
        }

        var opened = profile.TriggerApps.FirstOrDefault(t => running.Contains(t.AppKey, StringComparer.OrdinalIgnoreCase));
        var reason = opened is not null ? $"se abrió {opened.DisplayName}" : "se cerró la app que lo había activado";
        _rules.ActivateProfile(profileId, automatic: true, reason);
        _osd.ShowMessage("Perfil: " + profile.Name, reason);
    }

    private static string Rules(ProfileSettings profile) =>
        profile.RuleCount switch
        {
            0 => "sin reglas",
            1 => "1 regla",
            var n => $"{n} reglas",
        };
}
