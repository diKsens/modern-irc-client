using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace IrcClient.Core;

/// <summary>Überschrift in der Nutzerliste.</summary>
public sealed record UserHeading(string Title, int Count);

/// <summary>
/// Die Nutzerliste eines Channels mit Überschriften für Operatoren, Voice und die Übrigen.
/// Folgt der nach Rang sortierten Liste Änderung für Änderung, damit die Ansicht bei großen Channels nicht neu aufbaut.
/// </summary>
public sealed class UserGroups : ObservableCollection<object>, IDisposable
{
    private const int Operators = 0, Voiced = 1, Others = 2;
    private readonly ObservableCollection<ChannelUser> _source;
    /// <summary>Die Gruppe jedes Nutzers, in der Reihenfolge der Quelle.</summary>
    private readonly List<int> _groups = [];
    private readonly int[] _counts = new int[3];

    public UserGroups(ObservableCollection<ChannelUser> source)
    {
        _source = source;
        source.CollectionChanged += OnChanged;
        Rebuild();
    }

    public void Dispose() => _source.CollectionChanged -= OnChanged;

    private static int Group(ChannelUser user) => user.Modes.Length == 0 ? Others : user.Modes[0] == 'v' ? Voiced : Operators;

    private static UserHeading Heading(int group, int count) => new(group switch { Operators => T("Operatoren"), Voiced => "Voice", _ => T("Übrige") }, count);

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems is { Count: 1 } && Fits(e.NewStartingIndex, Group((ChannelUser)e.NewItems[0]!), inserted: true):
                Add(e.NewStartingIndex, (ChannelUser)e.NewItems[0]!);
                break;
            case NotifyCollectionChangedAction.Remove when e.OldItems is { Count: 1 }:
                Remove(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Replace when e.NewItems is { Count: 1 } && Group((ChannelUser)e.NewItems[0]!) == _groups[e.NewStartingIndex]:
                this[Position(e.NewStartingIndex, _groups[e.NewStartingIndex])] = e.NewItems[0]!;
                break;
            default:
                Rebuild();
                break;
        }
    }

    /// <summary>Ob die Gruppen an dieser Stelle aufsteigend bleiben.</summary>
    private bool Fits(int index, int group, bool inserted) =>
        (index == 0 || _groups[index - 1] <= group) && (index >= _groups.Count || group <= _groups[index]);

    /// <summary>Stelle des Nutzers hinter den Überschriften bis zu seiner eigenen.</summary>
    private int Position(int index, int group)
    {
        var headings = 0;
        for (var g = 0; g <= group; g++)
            if (_counts[g] > 0) headings++;
        return index + headings;
    }

    /// <summary>Stelle der Überschrift einer Gruppe, ob es sie schon gibt oder nicht.</summary>
    private int HeadingPosition(int group)
    {
        var position = 0;
        for (var g = 0; g < group; g++)
            if (_counts[g] > 0) position += _counts[g] + 1;
        return position;
    }

    private void Add(int index, ChannelUser user)
    {
        var group = Group(user);
        var heading = HeadingPosition(group);
        _groups.Insert(index, group);
        if (++_counts[group] == 1) Insert(heading, Heading(group, 1));
        else this[heading] = Heading(group, _counts[group]);
        Insert(Position(index, group), user);
    }

    private void Remove(int index)
    {
        var group = _groups[index];
        var heading = HeadingPosition(group);
        RemoveAt(Position(index, group));
        _groups.RemoveAt(index);
        if (--_counts[group] == 0) RemoveAt(heading);
        else this[heading] = Heading(group, _counts[group]);
    }

    private void Rebuild()
    {
        Clear();
        _groups.Clear();
        Array.Clear(_counts);
        foreach (var user in _source)
        {
            var group = Group(user);
            _groups.Add(group);
            _counts[group]++;
        }
        var index = 0;
        for (var group = 0; group < _counts.Length; group++)
        {
            if (_counts[group] == 0) continue;
            Add(Heading(group, _counts[group]));
            for (var i = 0; i < _counts[group]; i++) Add(_source[index++]);
        }
    }
}
