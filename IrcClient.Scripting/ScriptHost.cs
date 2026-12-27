using System.Collections.Concurrent;
using IrcClient.Core;

namespace IrcClient.Scripting;

/// <summary>
/// Führt ein Skript in einem eigenen Thread aus. Hängt das Skript, bleibt der Client bedienbar.
/// </summary>
public sealed class ScriptHost : IDisposable
{
    private const int MaxQueue = 500;
    private static readonly TimeSpan AbortGrace = TimeSpan.FromSeconds(3);

    private readonly SynchronizationContext _ui;
    private readonly Func<Conversation?> _current;
    private readonly Action<Conversation?, string> _report;
    private readonly TimeSpan _limit;
    private readonly BlockingCollection<Action> _work = new(MaxQueue);
    private readonly ConcurrentDictionary<string, object> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<(ScriptEvent Kind, object Callback)> _handlers = new();
    private readonly ConcurrentQueue<(MenuKind Kind, string Title, object Callback)> _menu = new();

    private IScriptEngine? _engine;
    private int _pendingPosts;
    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopped;

    /// <param name="ui">Kontext, in dem die Sitzungen laufen.</param>
    /// <param name="current">Liefert im UI-Thread das sichtbare Fenster.</param>
    /// <param name="report">Zeigt Fehler an, wird im UI-Thread aufgerufen.</param>
    internal ScriptHost(string name, string source, SynchronizationContext ui, Func<Conversation?> current,
        Action<Conversation?, string> report, TimeSpan limit)
    {
        Name = name;
        _ui = ui;
        _current = current;
        _report = report;
        _limit = limit;
        Api = new ScriptApi(this);

        Enqueue(null, () =>
        {
            _engine = Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".js" => new JavaScriptEngine(this),
                ".py" => new PythonEngine(this),
                _ => throw new NotSupportedException(T("Unbekannte Skriptsprache.")),
            };
            Guard(() => _engine.Load(source));
            _loaded.TrySetResult();
        });
        new Thread(Work) { IsBackground = true, Name = T("Skript {0}", name) }.Start();
    }

    public string Name { get; }

    /// <summary>Fertig, sobald das Skript seine Befehle und Ereignisse angemeldet hat.</summary>
    internal Task Loaded => _loaded.Task;

    /// <summary>Der letzte Fehler oder null.</summary>
    public string? Error { get; private set; }

    internal ScriptApi Api { get; }

    // Das Fenster, zu dem das laufende Ereignis gehört, sonst null. Nur im Thread des Skripts verwendet.
    private Conversation? _context;

    public IEnumerable<string> MenuTitles(MenuKind kind) => _menu.Where(m => m.Kind == kind).Select(m => m.Title);

    public bool RunCommand(Conversation window, string name, string arguments)
    {
        if (!_commands.TryGetValue(name, out var callback)) return false;
        Call(window, callback, window.Kind == ConversationKind.Query ? window.Name : window.Session.Nick, arguments);
        return true;
    }

    public void RunMenu(Conversation window, MenuKind kind, string title, string nick)
    {
        foreach (var item in _menu.Where(m => m.Kind == kind && m.Title == title)) Call(window, item.Callback, nick, nick);
    }

    public void RaiseEvent(ScriptEvent kind, Conversation window, string nick, string text)
    {
        foreach (var handler in _handlers.Where(h => h.Kind == kind)) Call(window, handler.Callback, nick, text);
    }

    private void Call(Conversation window, object callback, string nick, string text)
    {
        var channel = window.Kind == ConversationKind.Channel ? window.Name : "";
        Enqueue(window, () =>
        {
            if (_engine is { } engine) Guard(() => engine.Invoke(callback, new ScriptEventArgs(Api, nick, channel, text)));
        });
    }

    private void Enqueue(Conversation? window, Action action)
    {
        if (_stopped || _work.IsAddingCompleted) return;
        // Kommt das Skript nicht hinterher, gehen Ereignisse verloren, statt den Speicher zu füllen.
        _work.TryAdd(() =>
        {
            _context = window;
            try { action(); }
            catch (Exception ex) { Report(window, ex is TimeoutException ? T("Abgebrochen, weil das Skript länger als {0:0} Sekunden lief.", _limit.TotalSeconds) : _engine?.Describe(ex) ?? ex.Message); }
            finally { _context = null; }
        });
    }

    private void Work()
    {
        foreach (var action in _work.GetConsumingEnumerable())
        {
            if (_stopped) return;
            action();
        }
    }

    /// <summary>Bricht den Aufruf nach dem Zeitlimit ab. Reagiert die Sprache darauf nicht, wird das Skript stillgelegt.</summary>
    private void Guard(Action action)
    {
        var aborted = false;
        using var timer = new Timer(_ =>
        {
            if (!aborted)
            {
                aborted = true;
                _engine?.Abort();
                return;
            }
            if (_stopped) return;
            _stopped = true;
            Report(null, T("Das Skript hängt und wurde abgeschaltet."));
        }, null, _limit, AbortGrace);

        try { action(); }
        catch (Exception) when (aborted) { throw new TimeoutException(); }
    }

    private void Report(Conversation? window, string message)
    {
        Error = message;
        _ui.Post(_ => _report(window, $"{Name}: {message}"), null);
    }

    // ---- Aufrufe aus dem Skript ----

    internal void AddCommand(string name, object callback)
    {
        name = name.TrimStart('/');
        if (name.Length == 0 || name.Contains(' ')) throw new ArgumentException(T("Der Befehl braucht einen Namen ohne Leerzeichen."));
        _commands[name] = callback;
    }

    internal void AddHandler(string kind, object callback) => _handlers.Enqueue((Parse<ScriptEvent>(kind), callback));

    internal void AddMenu(string kind, string title, object callback) => _menu.Enqueue((Parse<MenuKind>(kind), title, callback));

    private static T Parse<T>(string name) where T : struct, Enum =>
        !int.TryParse(name, out _) && Enum.TryParse<T>(name, true, out var value)
            ? value
            : throw new ArgumentException(Texts.T("\"{0}\" gibt es nicht. Möglich sind {1}.", name, string.Join(", ", Enum.GetNames<T>()).ToLowerInvariant()));

    internal void Post(Action<Conversation> action)
    {
        var window = _context;
        if (_stopped) return;
        if (Interlocked.Increment(ref _pendingPosts) > MaxQueue)
        {
            Interlocked.Decrement(ref _pendingPosts);
            throw new InvalidOperationException(T("Das Skript macht zu viel auf einmal."));
        }
        _ui.Post(_ =>
        {
            Interlocked.Decrement(ref _pendingPosts);
            if (!_stopped && (window ?? _current()) is { } target) action(target);
        }, null);
    }

    internal T? Read<T>(Func<Conversation, T> read)
    {
        var window = _context;
        var result = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(_ =>
        {
            try { result.SetResult((window ?? _current()) is { } target ? read(target) : default); }
            catch (Exception ex) { result.SetException(ex); }
        }, null);
        return result.Task.Wait(TimeSpan.FromSeconds(2)) ? result.Task.Result : default;
    }

    public void Dispose()
    {
        _stopped = true;
        _work.CompleteAdding();
        _engine?.Abort();
    }
}
