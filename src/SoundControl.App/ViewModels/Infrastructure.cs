using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SoundControl.App.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public static class CollectionSync
{
    /// <summary>
    /// Deja <paramref name="target"/> con los mismos elementos y orden que <paramref name="source"/>,
    /// reutilizando los view models existentes para que los controles no se reinicien en cada cambio.
    /// </summary>
    public static void Sync<TViewModel, TSource>(
        ObservableCollection<TViewModel> target,
        IReadOnlyList<TSource> source,
        Func<TSource, string> sourceKey,
        Func<TViewModel, string> viewModelKey,
        Func<TSource, TViewModel> create,
        Action<TViewModel, TSource> update)
    {
        var keys = source.Select(sourceKey).ToHashSet(StringComparer.Ordinal);
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!keys.Contains(viewModelKey(target[i])))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            var key = sourceKey(source[i]);
            var existing = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (viewModelKey(target[j]) == key)
                {
                    existing = j;
                    break;
                }
            }

            TViewModel viewModel;
            if (existing < 0)
            {
                viewModel = create(source[i]);
                target.Insert(i, viewModel);
            }
            else
            {
                viewModel = target[existing];
                if (existing != i)
                {
                    target.Move(existing, i);
                }
            }

            update(viewModel, source[i]);
        }
    }
}
