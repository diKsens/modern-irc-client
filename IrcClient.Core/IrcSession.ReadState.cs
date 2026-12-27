namespace IrcClient.Core;

/// <summary>
/// Gemeinsamer Lesestand über das ZNC-Modul "modernirc" (Ordner znc/). Fehlt es, passiert nichts.
/// Der Bouncer setzt die Zeiten selbst, die Uhren der Geräte müssen nicht übereinstimmen.
/// </summary>
public sealed partial class IrcSession
{
    private const string ReadModule = "*modernirc";
    /// <summary>Unter diesem Namen meldet sich ZNC bei der Aushandlung.</summary>
    private const string ZncName = "irc.znc.in";
    /// <summary>Ein Bouncer, der dieselben Befehle wie das Modul selbst versteht.</summary>
    private const string CompatibleBouncer = "modern-irc-bouncer";

    private bool _isZnc, _isOwnBouncer, _hasReadModule;
    /// <summary>Die Uhr des Bouncers minus die eigene.</summary>
    private TimeSpan _clockOffset;
    /// <summary>Die letzte Zeile, die je Fenster als gelesen gemeldet wurde.</summary>
    private readonly Dictionary<Conversation, ChatLine> _reported = [];
    private readonly Dictionary<Conversation, DateTime> _reportedAt = [];
    private readonly HashSet<Conversation> _waiting = [];

    /// <summary>Höchstens so oft wird ein Fenster gemeldet. In Tests kürzer.</summary>
    internal TimeSpan ReportPause { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Auf einem anderen Gerät wurde ein Chat bis zu dieser Zeit gelesen.</summary>
    public event Action<string, DateTime>? ReadElsewhere;

    private void ResetReadState()
    {
        _isZnc = _isOwnBouncer = _hasReadModule = false;
        ResetRelay();
        ResetAdmin();
        _clockOffset = TimeSpan.Zero;
        _reported.Clear();
        _reportedAt.Clear();
        ResetArchive();
    }

    private void GreetReadModule()
    {
        if (_isZnc) Post($"PRIVMSG {ReadModule} :HELLO {(_isOwnBouncer ? 2 : 1)}");
    }

    /// <returns>Ob die Nachricht zum Modul gehört und nicht angezeigt wird.</returns>
    private bool OnReadModule(IrcMessage m)
    {
        if (!_isZnc) return false;
        // Manche Versionen reichen Befehle an das Modul auch an die anderen Geräte weiter.
        if (Features.Same(m[0], ReadModule)) return true;
        // Ohne das Modul antwortet ZNC mit einer Fehlermeldung, die niemanden interessiert.
        if (m.Nick == "*status") return !_hasReadModule && m.Last.Contains(ReadModule[1..], StringComparison.OrdinalIgnoreCase);
        if (m.Nick != ReadModule) return false;

        var words = m.Last.Split(' ');
        // Ab Stufe 2 führt das Modul ein Archiv.
        if (words is ["HELLO", var level])
        {
            var version = int.TryParse(level, out var v) ? v : 1;
            (_hasReadModule, HasArchive, _canLoadOlder) = (true, version >= 2, version >= 3);
        }
        else if (words is ["HIT" or "END", ..]) OnArchiveReply(m.Last);
        else if (words is ["RELAY", ..] or ["TUNNEL" or "SYNC", "ON"]) OnRelay(m.Last);
        else if (words is ["ADMIN", ..]) OnAdminReply(m.Last);
        else if (words is ["READ", var time, var target] && long.TryParse(time, out var ms) && ms is > 0 and < 32503680000000) OnReadElsewhere(target, DateTimeOffset.FromUnixTimeMilliseconds(ms));
        // Alles andere sind Antworten auf Befehle, die der Nutzer selbst eingegeben hat.
        else return false;
        return true;
    }

    private void OnReadElsewhere(string target, DateTimeOffset bouncerTime)
    {
        var until = bouncerTime.LocalDateTime;
        // Nachgelieferte Zeilen tragen die Zeit des Bouncers, alle anderen die eigene.
        Find(target)?.MarkRead(line => line.Time <= (line.IsReplayed ? until : until - _clockOffset));
        ReadElsewhere?.Invoke(target, until);
    }

    /// <summary>Der Nutzer sieht diesen Chat gerade. Die anderen Geräte erfahren davon, wenn etwas Neues dabei ist.</summary>
    public async void ReportRead(Conversation conversation)
    {
        if (!(_hasReadModule || Has(ReadMarker)) || !_registered || conversation.Kind is not (ConversationKind.Channel or ConversationKind.Query) || !_waiting.Add(conversation)) return;
        try
        {
            var wait = _reportedAt.GetValueOrDefault(conversation) + ReportPause - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, _stop.Token);
                // Ist inzwischen Ungelesenes da, schaut der Nutzer nicht mehr hin.
                if (conversation.Unread > 0 || !_registered) return;
            }
            var last = conversation.Lines.LastOrDefault(l => l.Kind is LineKind.Message or LineKind.Action or LineKind.Notice);
            if (last is null || _reported.GetValueOrDefault(conversation) == last) return;
            _reported[conversation] = last;
            _reportedAt[conversation] = DateTime.UtcNow;
            if (!ReportMarker(conversation, last)) Post($"PRIVMSG {ReadModule} :READ {conversation.Name}");
        }
        catch (OperationCanceledException) { }
        finally { _waiting.Remove(conversation); }
    }
}
