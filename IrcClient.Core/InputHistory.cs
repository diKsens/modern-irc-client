namespace IrcClient.Core;

/// <summary>Eingabeverlauf mit Pfeiltasten und Vervollständigung mit Tab.</summary>
public sealed class InputHistory
{
    private const int MaxEntries = 200;

    private readonly List<string> _entries = [];
    private int _position;
    private string _draft = "";

    private List<string>? _matches;
    private int _match;
    private int _start;
    private int _length;

    public void Add(string text)
    {
        if (_entries.Count == 0 || _entries[^1] != text) _entries.Add(text);
        if (_entries.Count > MaxEntries) _entries.RemoveAt(0);
        _position = _entries.Count;
        _draft = "";
    }

    /// <summary>Das Eingabefeld gehört jetzt zu einem anderen Chat: Geblätterte Stelle und gemerkter Text gelten nicht mehr.</summary>
    public void Leave()
    {
        _position = _entries.Count;
        _draft = "";
        _matches = null;
    }

    public string Previous(string current)
    {
        if (_position == _entries.Count) _draft = current;
        if (_position > 0) _position--;
        return _position < _entries.Count ? _entries[_position] : _draft;
    }

    public string Next()
    {
        if (_position < _entries.Count) _position++;
        return _position < _entries.Count ? _entries[_position] : _draft;
    }

    public void ResetCompletion() => _matches = null;

    /// <summary>Ergänzt das Wort vor der Einfügemarke. Wiederholtes Aufrufen wechselt durch die Treffer.</summary>
    public (string Text, int Caret) Complete(string text, int caret, IEnumerable<string> nicks, IEnumerable<string> channels)
    {
        if (_matches is null)
        {
            _start = caret == 0 ? 0 : text.LastIndexOf(' ', caret - 1) + 1;
            _length = caret - _start;
            if (_length == 0) return (text, caret);
            var word = text.Substring(_start, _length);
            _matches = nicks.Concat(channels).Where(n => n.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _match = -1;
        }
        if (_matches.Count == 0) return (text, caret);

        _match = (_match + 1) % _matches.Count;
        var insert = _matches[_match] + (_start == 0 && !"#&+!".Contains(_matches[_match][0]) ? ": " : " ");
        text = text.Remove(_start, _length).Insert(_start, insert);
        _length = insert.Length;
        return (text, _start + _length);
    }
}
