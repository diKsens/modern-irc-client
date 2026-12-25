namespace IrcClient.Core;

public sealed partial class IrcSession
{
    private const int MaxAliasDepth = 10;
    private const int MaxEventsPerWindow = 5;
    private static readonly TimeSpan EventWindow = TimeSpan.FromSeconds(10);

    private readonly Queue<DateTime> _recentEvents = new();
    private bool _eventLimitReported;

    public Script Script { get; set; } = Script.Empty;

    /// <summary>Ereignisse für Skripte in anderen Sprachen: Art, Fenster, Nick, Text.</summary>
    public event Action<ScriptEvent, Conversation, string, string>? ScriptEventRaised;

    /// <summary>Befehle aus Skripten in anderen Sprachen. Liefert true, wenn es den Befehl dort gibt.</summary>
    public Func<Conversation, string, string, bool>? ExternalCommand { get; set; }

    /// <summary>Fragt den Nutzer, ob ein Skript die Datei (zweite Angabe) an den Nick schicken darf. Ohne Antwortmöglichkeit wird nichts gesendet.</summary>
    public Func<string, string, Task<bool>>? ConfirmScriptFile { get; set; }

    /// <summary>Führt Skriptbefehle aus, z. B. aus einem Popup-Menü oder von einer Funktionstaste.</summary>
    public Task RunScriptAsync(Conversation conversation, IReadOnlyList<string> commands, string nick, string arguments) =>
        RunScriptAsync(conversation, commands, nick, arguments, []);

    private async Task RunScriptAsync(Conversation conversation, IReadOnlyList<string> commands, string nick, string arguments, IReadOnlyList<string> aliases)
    {
        var context = new ScriptContext(Nick, Status.Name, conversation.Kind == ConversationKind.Channel ? conversation.Name : "", nick, arguments);
        try
        {
            foreach (var command in commands) await RunCommandAsync(conversation, Script.Expand(command, context), fromScript: true, aliases);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or OperationCanceledException)
        {
            conversation.Add(new(LineKind.Error, "", T("Skript: {0}", ex.Message)));
        }
    }

    private async Task<bool> TryRunAliasAsync(Conversation here, string name, string arguments, IReadOnlyList<string> running)
    {
        // Innerhalb eines Alias meint derselbe Name den eingebauten Befehl, so lassen sich Befehle erweitern.
        if (Script.FindAlias(name) is not { } commands || running.Contains(name, StringComparer.OrdinalIgnoreCase))
            return ExternalCommand?.Invoke(here, name, arguments) == true;
        if (running.Count >= MaxAliasDepth) throw new InvalidOperationException(T("Die Aliase rufen sich zu oft gegenseitig auf."));
        await RunScriptAsync(here, commands, here.Kind == ConversationKind.Query ? here.Name : "", arguments, [.. running, name]);
        return true;
    }

    private void RaiseScriptEvent(ScriptEvent kind, Conversation conversation, string nick, string text)
    {
        ScriptEventRaised?.Invoke(kind, conversation, nick, text);
        var target = conversation.Kind == ConversationKind.Channel ? conversation.Name : null;
        foreach (var commands in Script.FindHandlers(kind, text, target, Features))
        {
            // Zwei Clients mit automatischen Antworten würden sich sonst endlos unterhalten.
            var now = DateTime.UtcNow;
            while (_recentEvents.TryPeek(out var oldest) && now - oldest > EventWindow) _recentEvents.Dequeue();
            if (_recentEvents.Count >= MaxEventsPerWindow)
            {
                if (!_eventLimitReported) Info(Status, T("Skripte pausieren kurz, weil zu viele Ereignisse auf einmal kamen."));
                _eventLimitReported = true;
                return;
            }
            _eventLimitReported = false;
            _recentEvents.Enqueue(now);
            _ = RunScriptAsync(conversation, commands, nick, text);
        }
    }
}
