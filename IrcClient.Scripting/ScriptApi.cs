using IrcClient.Core;
using Jint.Native;

namespace IrcClient.Scripting;

/// <summary>
/// Das Objekt "irc" in den Skripten. Die Methoden laufen im Thread des Skripts und reichen Aktionen an den UI-Thread weiter.
/// Die Namen sind klein geschrieben, weil sie so in JavaScript und Python erscheinen.
/// </summary>
public class ScriptApi
{
    private const int MaxMessages = 30;
    private static readonly TimeSpan MessageWindow = TimeSpan.FromMinutes(1);

    private protected readonly ScriptHost _host;
    private readonly Queue<DateTime> _sent = new();

    internal ScriptApi(ScriptHost host) => _host = host;

    public string me => Read(c => c.Session.Nick) ?? "";

    public string network => Read(c => c.Session.Status.Name) ?? "";

    public string channel => Read(c => c.Kind == ConversationKind.Channel ? c.Name : "") ?? "";

    public string[] channels() =>
        Read(c => c.Session.Conversations.Where(w => w is { Kind: ConversationKind.Channel, IsJoined: true }).Select(w => w.Name).ToArray()) ?? [];

    public string[] users(string channel) =>
        Read(c => c.Session.Conversations.FirstOrDefault(w => w.Kind == ConversationKind.Channel && c.Session.Features.Same(w.Name, channel))
            ?.Users.Select(u => u.Nick).ToArray()) ?? [];

    public void msg(string target, string text)
    {
        // Leerzeichen im Ziel würden Teile des Ziels zur Nachricht machen.
        if (target.Length == 0 || target.Contains(' ')) throw new ArgumentException(T("Das Ziel muss ein Nick oder Channel sein."));
        Send($"/!msg {target} {OneLine(text)}");
    }

    public void notice(string target, string text)
    {
        if (target.Length == 0 || target.Contains(' ')) throw new ArgumentException(T("Das Ziel muss ein Nick oder Channel sein."));
        Send($"/!notice {target} {OneLine(text)}");
    }

    /// <summary>Antwortet im Fenster des Ereignisses.</summary>
    public void reply(string text) => Send($"/!say {OneLine(text)}");

    /// <summary>Führt eine Zeile aus, als hätte der Nutzer sie eingegeben, z. B. "/join #test".</summary>
    public void exec(string line) => Send(line.StartsWith('/') ? OneLine(line) : "/" + OneLine(line));

    public void echo(object? text)
    {
        var line = text?.ToString() ?? "";
        _host.Post(c => c.AddInfo(line));
    }

    private void Send(string line)
    {
        // Schützt vor Skripten, die sich gegenseitig ohne Ende antworten.
        var now = DateTime.UtcNow;
        while (_sent.TryPeek(out var oldest) && now - oldest > MessageWindow) _sent.Dequeue();
        if (_sent.Count >= MaxMessages) throw new InvalidOperationException(T("Mehr als {0} Befehle pro Minute sind nicht erlaubt.", MaxMessages));
        _sent.Enqueue(now);
        _host.Post(c => _ = c.Session.ExecuteAsync(c, line, fromScript: true));
    }

    private T? Read<T>(Func<Conversation, T> read) => _host.Read(read);

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}

/// <summary>Das Ereignis, das Skriptfunktionen in JavaScript und Python erhalten.</summary>
public sealed class ScriptEventArgs(ScriptApi api, string nick, string channel, string text)
{
    public string nick { get; } = nick;
    public string channel { get; } = channel;
    public string text { get; } = text;
    public string[] args { get; } = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public void reply(string message) => api.reply(message);
}

/// <summary>Jint reicht Funktionen nur bei Parametern vom Typ JsValue unverändert durch.</summary>
public sealed class JavaScriptApi : ScriptApi
{
    internal JavaScriptApi(ScriptHost host) : base(host) { }

    public void command(string name, JsValue callback) => _host.AddCommand(name, Function(callback));
    public void on(string kind, JsValue callback) => _host.AddHandler(kind, Function(callback));
    public void menu(string kind, string title, JsValue callback) => _host.AddMenu(kind, title, Function(callback));

    private static JsValue Function(JsValue value) =>
        value is Jint.Native.Function.Function ? value : throw new ArgumentException(T("Das letzte Argument muss eine Funktion sein."));
}

/// <summary>Öffentlich, weil IronPython nur Mitglieder öffentlicher Typen findet.</summary>
public sealed class PythonApi : ScriptApi
{
    internal PythonApi(ScriptHost host) : base(host) { }

    public void command(string name, object callback) => _host.AddCommand(name, callback);
    public void on(string kind, object callback) => _host.AddHandler(kind, callback);
    public void menu(string kind, string title, object callback) => _host.AddMenu(kind, title, callback);
}
