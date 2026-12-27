namespace IrcClient.Core;

/// <summary>
/// Nachrichten zurückziehen nach draft/message-redaction. Der Server reicht das nur an Clients weiter, die es verstehen,
/// klassische Clients bekommen keine Zeile. Bei ihnen bleibt die Nachricht stehen.
/// </summary>
public sealed partial class IrcSession
{
    private const string Redaction = "draft/message-redaction";

    /// <summary>Eigene Nachrichten, als Operator auch fremde. Ob es erlaubt ist, entscheidet am Ende der Server.</summary>
    public bool CanRetract(Conversation conversation, ChatLine line) => _registered && Has(Redaction) && line.MessageId is not null && !line.IsEncrypted
        && line.Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice
        && conversation is { Kind: ConversationKind.Channel, IsJoined: true } or { Kind: ConversationKind.Query }
        && (IsMe(line.Nick) || (conversation.Kind == ConversationKind.Channel && IsOperator(conversation)));

    public async Task RetractAsync(Conversation conversation, ChatLine line)
    {
        if (!CanRetract(conversation, line)) return;
        try { await SendAsync($"REDACT {conversation.Name} {line.MessageId}"); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            conversation.AddError(T("Die Nachricht wurde nicht zurückgezogen: {0}", ex.Message));
        }
    }

    /// <summary>"REDACT ziel msgid [grund]".</summary>
    private void OnRedact(IrcMessage m)
    {
        if (m.Nick is not { } nick || _ignored.Any(i => Features.Same(i, nick))) return;
        var target = m[0].TrimStart([.. Features.PrefixSymbols]);
        var window = Find(Features.IsChannel(target) || IsMe(nick) ? target : nick);
        if (window is null || FindMessage(window, m[1]) is not { } line) return;

        var reason = m.Parameters.Count > 2 && m[2].Length > 0 ? $" ({IrcText.Strip(m[2])})" : "";
        var notice = Features.Same(nick, line.Nick)
            ? T("{0} hat eine Nachricht zurückgezogen{1}", nick, reason)
            : T("{0} hat eine Nachricht von {1} entfernt{2}", nick, line.Nick, reason);
        // Im Verlauf des Servers steht die Nachricht vielleicht noch im selben BATCH.
        var pending = _collecting?.Lines.FindIndex(l => l.Line == line) ?? -1;
        if (pending >= 0) _collecting!.Lines[pending] = (window, Conversation.Retraction(line, notice));
        else window.Retract(line, notice);
    }
}
