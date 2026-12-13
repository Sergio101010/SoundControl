using System.Collections.ObjectModel;
using System.Windows.Input;
using SoundControl.App.Services;
using SoundControl.Core.Config;

namespace SoundControl.App.ViewModels;

/// <summary>Una app que suena ahora, para elegirla como disparador de un perfil.</summary>
public sealed record AppChoice(string Key, string Name);

/// <summary>Resultado de subir, bajar o silenciar una app con un atajo.</summary>
public sealed record AppVolumeResult(string Name, double Volume, bool IsMuted, bool IsLocked);

/// <summary>Una app que se puede elegir para activar un perfil.</summary>
public sealed class TriggerOptionViewModel(string name, Action add)
{
    public string Name { get; } = name;

    public ICommand AddCommand { get; } = new RelayCommand(add);
}

public sealed class TriggerViewModel(string name, Action remove)
{
    public string Name { get; } = name;

    public ICommand RemoveCommand { get; } = new RelayCommand(remove);
}

public sealed class ProfileViewModel : ObservableObject
{
    private readonly RulesService _rules;
    private string _name = string.Empty;
    private bool _isActive;
    private string? _hotkey;
    private string _summary = string.Empty;
    private bool _canRemove;
    private IReadOnlyList<TriggerOptionViewModel> _triggerOptions = [];
    private IReadOnlyList<AppChoice> _running = [];
    private IReadOnlyList<string> _triggerKeys = [];

    public ProfileViewModel(RulesService rules, string id)
    {
        _rules = rules;
        Id = id;
        ActivateCommand = new RelayCommand(() => _rules.ActivateProfile(Id));
        RemoveCommand = new RelayCommand(() => _rules.RemoveProfile(Id));
    }

    public string Id { get; }

    public ICommand ActivateCommand { get; }

    public ICommand RemoveCommand { get; }

    public ObservableCollection<TriggerViewModel> Triggers { get; } = [];

    public string Name
    {
        get => _name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && Set(ref _name, value.Trim()))
            {
                _rules.RenameProfile(Id, _name);
            }
        }
    }

    public bool IsActive { get => _isActive; private set => Set(ref _isActive, value); }

    public bool CanRemove { get => _canRemove; private set => Set(ref _canRemove, value); }

    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public string? Hotkey
    {
        get => _hotkey;
        set
        {
            if (Set(ref _hotkey, value))
            {
                _rules.SetProfileHotkey(Id, value);
            }
        }
    }

    /// <summary>Apps que suenan ahora y todavía no activan este perfil.</summary>
    public IReadOnlyList<TriggerOptionViewModel> TriggerOptions
    {
        get => _triggerOptions;
        private set => Set(ref _triggerOptions, value);
    }

    public bool HasTriggerOptions => _triggerOptions.Count > 0;

    public void SetRunningApps(IReadOnlyList<AppChoice> running)
    {
        _running = running;
        RefreshTriggerOptions();
    }

    private void RefreshTriggerOptions()
    {
        var taken = new HashSet<string>(_triggerKeys, StringComparer.OrdinalIgnoreCase);
        TriggerOptions = _running
            .Where(a => !taken.Contains(a.Key))
            .Select(a => new TriggerOptionViewModel(a.Name, () => _rules.AddProfileTrigger(Id, new AppTrigger(a.Key, a.Name))))
            .ToList();
        OnPropertyChanged(nameof(HasTriggerOptions));
    }

    public void Update(ProfileSettings profile, bool isActive, bool canRemove)
    {
        Set(ref _name, profile.Name, nameof(Name));
        Set(ref _hotkey, profile.Hotkey, nameof(Hotkey));
        IsActive = isActive;
        CanRemove = canRemove;

        var parts = new List<string>
        {
            profile.RuleCount switch { 0 => "sin reglas", 1 => "1 regla", var n => $"{n} reglas" },
        };
        if (profile.TriggerApps.Count > 0)
        {
            parts.Add("se activa al abrir " + string.Join(" o ", profile.TriggerApps.Select(t => t.DisplayName)));
        }

        Summary = string.Join(" · ", parts);

        var triggers = profile.TriggerApps.Select(t => (t.AppKey, t.DisplayName)).ToList();
        if (!triggers.Select(t => t.AppKey).SequenceEqual(_triggerKeys))
        {
            _triggerKeys = triggers.Select(t => t.AppKey).ToList();
            RefreshTriggerOptions();
        }

        if (!triggers.Select(t => t.DisplayName).SequenceEqual(Triggers.Select(t => t.Name)))
        {
            Triggers.Clear();
            foreach (var (key, name) in triggers)
            {
                Triggers.Add(new TriggerViewModel(name, () => _rules.RemoveProfileTrigger(Id, key)));
            }
        }
    }
}

/// <summary>Una salida para elegir en el menú de una app.</summary>
public sealed class OutputOptionViewModel(string name, string glyph, bool isSelected, Action select)
{
    public string Name { get; } = name;

    public string Glyph { get; } = glyph;

    public bool IsSelected { get; } = isSelected;

    public ICommand SelectCommand { get; } = new RelayCommand(select);
}
