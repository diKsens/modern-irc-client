namespace IrcClient.Core;

/// <summary>
/// Nachgelieferte Nachrichten eines Bouncers wie ZNC oder soju. Ihre Zeit kommt über IRCv3 server-time, neben SASL die einzige Ausnahme von RFC 2812.
/// Sie werden angezeigt, lösen aber nichts aus: keine Skripte, keine CTCP-Antworten, kein Schutz vor Flooding.
/// </summary>
public sealed partial class IrcSession
{
    private const string TimeCapability = "server-time";
    private const int ComparedLines = 500;
    /// <summary>So weit darf die Uhr des Rechners vorgehen, solange der Server seine eigene nicht genannt hat.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(2);
    /// <summary>So weit dürfen die Zeiten derselben Nachricht auseinanderliegen.</summary>
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(5);

    /// <summary>Was älter ist, wurde vor dieser Verbindung gesendet.</summary>
    private DateTimeOffset _liveSince;
    private bool _hasServerClock;
    private readonly HashSet<string> _missedSecrets = [];

    private void ResetPlayback()
    {
        _liveSince = DateTimeOffset.UtcNow - ClockTolerance;
        _hasServerClock = false;
        _missedSecrets.Clear();
        ResetReadState();
    }

    /// <summary>Die erste Zeit, die der Server beim Anmelden nennt, ist seine aktuelle.</summary>
    private void ReadServerClock(IrcMessage m)
    {
        if (_hasServerClock || m.Time is not { } now) return;
        _liveSince = now - SameMoment;
        _clockOffset = now - DateTimeOffset.UtcNow;
        _hasServerClock = true;
    }

    private bool IsReplayed(IrcMessage m) => m.Time < _liveSince;

    /// <summary>ZNC kann seinen Puffer mehrmals liefern. Was schon dasteht, erscheint nicht doppelt.</summary>
    private static bool IsShown(Conversation conversation, ChatLine line) => conversation.Lines.Reverse().Take(ComparedLines)
        .Any(l => l.Nick == line.Nick && l.Text == line.Text && (l.Time - line.Time).Duration() <= SameMoment);

    /// <summary>CTCP aus der Zeit ohne Verbindung. Nur Reaktionen wirken noch, alles andere ist überholt.</summary>
    private void OnReplayedCtcp(string nick, string command, string argument, bool isNotice, bool isChannel)
    {
        if (isChannel || IsMe(nick)) return;
        if (command == ReactionCommand && isNotice) OnReaction(nick, argument, isEncrypted: false);
        // Der Schlüssel von damals ist weg, lesen lässt sich das nicht mehr.
        else if (command == SecureCommand && argument.StartsWith("DATA ", StringComparison.Ordinal) && _missedSecrets.Add(Features.Fold(nick)))
            (Find(nick) ?? Create(ConversationKind.Query, nick)).AddError(T("{0} hat verschlüsselt geschrieben, während du nicht verbunden warst. Diese Nachrichten lassen sich nicht lesen.", nick));
    }
}
