namespace IrcClient.Core;

/// <summary>Wie das Kommen und Gehen in Channels angezeigt wird.</summary>
public enum JoinPartMode { Summary, All, Hide }

/// <summary>Fasst aufeinanderfolgende Meldungen über Kommen und Gehen in einer Zeile zusammen.</summary>
internal sealed class PresenceSummary
{
    /// <summary>Danach beginnt eine neue Zeile, damit Uhrzeit und Liste brauchbar bleiben.</summary>
    private const int MaxEvents = 200;
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);
    private const int NamedPeople = 3;

    private readonly record struct Person(string Nick, bool WasPresent, bool IsPresent);

    private readonly DateTime _start = DateTime.Now;
    private readonly List<string> _details = [];
    private readonly List<string> _order = [];
    private readonly Dictionary<string, Person> _people = [];

    public bool IsFull => _details.Count >= MaxEvents || DateTime.Now - _start > MaxAge || _start.Date != DateTime.Today;

    /// <param name="key">Der Nick in der Schreibweise, die der Server zum Vergleichen nutzt.</param>
    public void Add(string key, string nick, bool joined, string text)
    {
        _details.Add($"{DateTime.Now:HH:mm} {text}");
        if (_people.TryGetValue(key, out var person)) _people[key] = person with { Nick = nick, IsPresent = joined };
        else
        {
            _order.Add(key);
            _people[key] = new(nick, !joined, joined);
        }
    }

    public string Details => string.Join('\n', _details);

    public override string ToString()
    {
        var people = _order.Select(k => _people[k]).ToList();
        return string.Join(" · ", new[]
        {
            Part(people.Where(p => p is { WasPresent: false, IsPresent: true }), T("beigetreten")),
            Part(people.Where(p => p is { WasPresent: true, IsPresent: false }), T("gegangen")),
            Part(people.Where(p => p is { WasPresent: true, IsPresent: true }), T("neu verbunden")),
            Part(people.Where(p => p is { WasPresent: false, IsPresent: false }), T("kurz da")),
        }.Where(p => p.Length > 0));
    }

    private static string Part(IEnumerable<Person> people, string what)
    {
        var nicks = people.Select(p => p.Nick).ToList();
        return nicks.Count switch
        {
            0 => "",
            <= NamedPeople => $"{string.Join(", ", nicks)} {what}",
            _ => $"{nicks.Count} {what}",
        };
    }
}
