namespace IrcClient.Core;

/// <summary>
/// Alles, was IRCv3 an eine Nachricht hängt oder zusätzlich schickt: message-tags, echo-message, Antworten, Reaktionen, Tipp-Anzeige,
/// Konten, Abwesenheit, Hostwechsel und Standard-Antworten. Nichts davon erzeugt in klassischen Clients zusätzliche Zeilen.
/// </summary>
public sealed partial class IrcSession
{
    private const string ReplyTag = "+reply", TypingTag = "+typing", ReactTag = "+draft/react", UnreactTag = "+draft/unreact";
    private const string WhoToken = "152";
    private const int MaxPendingEchoes = 200;
    private static readonly TimeSpan TypingRepeat = TimeSpan.FromSeconds(3);

    private sealed record PendingEcho(string Label, string Target, string Text);

    private readonly List<PendingEcho> _echoes = [];
    private readonly HashSet<string> _openWho = [];
    private readonly Dictionary<(Conversation, string), (CancellationTokenSource Expiry, string Nick)> _typing = [];
    private long _labels;
    /// <summary>Wer schon selbst Client-Tags geschickt hat, sieht auch Reaktionen als Tag.</summary>
    private readonly HashSet<string> _readsTags = [];
    private (Conversation? Window, DateTime At) _typingSent;

    /// <summary>Zeigt, wer gerade schreibt.</summary>
    public bool ShowTyping { get; set; } = true;
    /// <summary>Teilt anderen mit, dass man gerade schreibt. Aus, bis der Nutzer es einschaltet.</summary>
    public bool SendTyping { get; set; }

    private void ResetTagged()
    {
        _echoes.Clear();
        _readsTags.Clear();
        _openWho.Clear();
        _typingSent = default;
        foreach (var (window, _) in _typing.Keys.ToList()) window.Typing = [];
        foreach (var entry in _typing.Values) entry.Expiry.Cancel();
        _typing.Clear();
    }

    /// <summary>Merkt sich eigene Nachrichten, die der Server mit echo-message zurückschicken wird.</summary>
    private string ExpectEcho(string line)
    {
        if (!Has("echo-message")) return line;
        var tags = "";
        var rest = line;
        if (line.StartsWith('@') && line.IndexOf(' ') is var space && space > 0)
        {
            tags = line[1..space];
            rest = line[(space + 1)..];
        }
        if (IrcMessage.Parse(rest) is not { Command: "PRIVMSG" or "NOTICE" } m || m.Parameters.Count < 2) return line;
        var label = "";
        if (Has("labeled-response"))
        {
            label = "m" + ++_labels;
            tags = tags.Length > 0 ? $"label={label};{tags}" : $"label={label}";
        }
        _echoes.Add(new(label, m[0], m[1]));
        if (_echoes.Count > MaxPendingEchoes) _echoes.RemoveAt(0);
        return tags.Length > 0 ? $"@{tags} {rest}" : rest;
    }

    /// <returns>Ob die Zeile nur das Echo einer Nachricht ist, die schon im Verlauf steht.</returns>
    private bool TakeEcho(IrcMessage m)
    {
        if (!Has("echo-message") || !IsMe(m.Nick)) return false;
        var label = m.Tag("label");
        var index = label is not null
            ? _echoes.FindIndex(e => e.Label == label)
            : _echoes.FindIndex(e => Features.Same(e.Target, m[0]) && e.Text == m.Last);
        if (index < 0) return false;
        _echoes.RemoveAt(index);

        if (m.Tag("msgid") is { Length: > 0 } id && Find(m[0]) is { } window)
        {
            var text = m.Last.StartsWith("\x01" + "ACTION ", StringComparison.Ordinal) ? m.Last[8..].TrimEnd('\x01') : m.Last;
            var line = window.Lines.Reverse().Take(ComparedLines).FirstOrDefault(l => l.MessageId is null && IsMe(l.Nick) && l.Text == text);
            if (line is not null) (line.MessageId, line.ServerTime) = (id, m.Time);
        }
        return true;
    }

    /// <summary>Hängt an eine Antwort das Tag, mit dem IRCv3-Clients sie zuordnen. Das Zitat im Text bleibt für alle anderen.</summary>
    private string ReplyPrefix(Conversation conversation, string text)
    {
        if (!Has("message-tags") || !Features.AllowsClientTag(ReplyTag[1..]) || Embedded.ParseReply(text) is not { } reply) return "";
        return conversation.FindQuoted(reply.Nick, reply.Quote)?.MessageId is { } id ? $"@{ReplyTag}={IrcMessage.EscapeTag(id)} " : "";
    }

    private ReplyInfo? TaggedReply(Conversation conversation, IrcMessage m, string content)
    {
        if (m.Tags.Keys.Any(k => k.StartsWith('+')) && m.Nick is { } sender) _readsTags.Add(Features.Fold(sender));
        if (!ShowReplies || m.Tag(ReplyTag) is not { Length: > 0 } id) return null;
        var quoted = FindMessage(conversation, id);
        return quoted is null || !conversation.MayQuote(quoted) ? null : new(quoted.Nick, Embedded.Quote(quoted.Text), content);
    }

    private ChatLine? FindMessage(Conversation conversation, string id) =>
        conversation.Lines.Reverse().FirstOrDefault(l => l.MessageId == id)
        ?? _collecting?.Lines.LastOrDefault(l => l.Window == conversation && l.Line.MessageId == id).Line;

    private void OnTagMessage(IrcMessage m)
    {
        if (m.Nick is not { } nick || _ignored.Any(i => Features.Same(i, nick)) || IsReplayed(m)) return;
        var target = m[0].TrimStart([.. Features.PrefixSymbols]);
        var isChannel = Features.IsChannel(target);
        var window = Find(isChannel || IsMe(nick) ? target : nick);
        // Nur wer selbst im Channel ist, darf dort reagieren oder als schreibend erscheinen.
        if (window is null || (isChannel && window.FindUser(nick) is null)) return;

        if (m.Tag(TypingTag) is { } typing && !IsMe(nick)) SetTyping(window, nick, typing);

        if (m.Tags.Keys.Any(k => k.StartsWith('+'))) _readsTags.Add(Features.Fold(nick));
        var added = m.Tag(ReactTag);
        var emoji = added ?? m.Tag(UnreactTag);
        // Ein verschlüsselter Chat nimmt nichts an, was unverschlüsselt und damit vielleicht vom Server kommt.
        if (!ShowReplies || window.IsGuarded || emoji is null || !IsSingleEmoji(emoji) || m.Tag(ReplyTag) is not { } id) return;
        FindMessage(window, id)?.SetReaction(emoji, nick, added is not null);
    }

    /// <summary>Ob eine Reaktion auf diese Zeile als Tag gehen kann, das nur IRCv3-Clients sehen.</summary>
    private bool CanTagReaction(ChatLine line) => Has("message-tags") && line.MessageId is not null && Features.AllowsClientTag(ReactTag[1..]);

    private Task SendTaggedReactionAsync(Conversation conversation, ChatLine line, string emoji, bool add) =>
        SendAsync($"@{ReplyTag}={IrcMessage.EscapeTag(line.MessageId!)};{(add ? ReactTag : UnreactTag)}={IrcMessage.EscapeTag(emoji)} TAGMSG {conversation.Name}");

    private void SetTyping(Conversation window, string nick, string state)
    {
        var key = (window, Features.Fold(nick));
        if (_typing.Remove(key, out var old)) old.Expiry.Cancel();
        var duration = state switch { "active" => TimeSpan.FromSeconds(6), "paused" => TimeSpan.FromSeconds(30), _ => TimeSpan.Zero };
        if (duration > TimeSpan.Zero && ShowTyping)
        {
            var expiry = new CancellationTokenSource();
            _typing[key] = (expiry, nick);
            _ = ExpireTypingAsync(window, nick, duration, expiry.Token);
        }
        UpdateTyping(window);
    }

    private async Task ExpireTypingAsync(Conversation window, string nick, TimeSpan duration, CancellationToken ct)
    {
        try { await Task.Delay(duration, ct); }
        catch (OperationCanceledException) { return; }
        SetTyping(window, nick, "done");
    }

    private void UpdateTyping(Conversation window)
    {
        var nicks = _typing.Where(t => t.Key.Item1 == window).Select(t => t.Value.Nick).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!nicks.SequenceEqual(window.Typing)) window.Typing = nicks;
    }

    private void StopTyping(string nick)
    {
        foreach (var (window, folded) in _typing.Keys.Where(k => k.Item2 == Features.Fold(nick)).ToList()) SetTyping(window, folded, "done");
    }

    /// <summary>Meldet, was gerade im Eingabefeld steht. Gesendet wird nur, wenn der Nutzer die Tipp-Anzeige eingeschaltet hat.</summary>
    public void NotifyTyping(Conversation conversation, string input)
    {
        if (!SendTyping || !_registered || !Has("message-tags") || !Features.AllowsClientTag(TypingTag[1..]) || conversation.IsGuarded) return;
        if (conversation is not ({ Kind: ConversationKind.Channel, IsJoined: true } or { Kind: ConversationKind.Query })) return;
        if (conversation.Kind == ConversationKind.Query && IsService(conversation.Name)) return;
        // Befehle gehen niemanden etwas an.
        if (input.StartsWith('/') && !input.StartsWith("//")) return;

        if (input.Length == 0)
        {
            if (_typingSent.Window != conversation) return;
            _typingSent = default;
            Post($"@{TypingTag}=done TAGMSG {conversation.Name}");
        }
        else if (_typingSent.Window != conversation || DateTime.UtcNow - _typingSent.At >= TypingRepeat)
        {
            _typingSent = (conversation, DateTime.UtcNow);
            Post($"@{TypingTag}=active TAGMSG {conversation.Name}");
        }
    }

    private void UpdateEverywhere(string nick, Func<ChannelUser, ChannelUser> change)
    {
        foreach (var conversation in Conversations.Where(c => c.Kind == ConversationKind.Channel)) conversation.UpdateUser(nick, change);
    }

    private static string? AccountOrNull(string account) => account is "" or "*" or "0" ? null : account;

    private void OnAccount(string nick, string account) => UpdateEverywhere(nick, u => u with { Account = AccountOrNull(account) });

    private void OnAway(IrcMessage m) => UpdateEverywhere(m.Nick ?? "", u => u with { IsAway = m.Last.Length > 0 });

    private void OnChangedHost(IrcMessage m)
    {
        // Die eigene Länge zählt bei jeder Nachricht mit.
        if (IsMe(m.Nick)) _hostMask = $"{m.Nick}!{m[0]}@{m[1]}";
    }

    private void OnInvite(IrcMessage m)
    {
        if (IsMe(m[0])) Info(Active, T("{0} lädt dich nach {1} ein. Beitreten mit /join {2}", m.Nick, m.Last, m.Last));
        else if (Find(m.Last) is { } channel) Event(channel, T("{0} hat {1} eingeladen", m.Nick, m[0]));
    }

    /// <summary>FAIL, WARN und NOTE: Befehl, Kennung, Angaben und am Ende ein lesbarer Text.</summary>
    private void OnStandardReply(IrcMessage m)
    {
        var window = m.Parameters.Skip(2).SkipLast(1).Select(Find).FirstOrDefault(c => c is not null) ?? (_registered ? Active : Status);
        var text = m[0] == "*" ? m.Last : $"{m[0]}: {m.Last}";
        if (m.Command == "FAIL") window.AddError(text);
        else Info(window, text);
    }

    /// <summary>Fragt für einen neu betretenen Channel Abwesenheit und Konten ab, away-notify meldet danach nur Änderungen.</summary>
    private void AskWho(string channel)
    {
        if (!Has("away-notify") || !Features.HasWhoX) return;
        _openWho.Add(Features.Fold(channel));
        Post($"WHO {channel} %tcnfa,{WhoToken}");
    }

    /// <returns>Ob die Zeile zur eigenen Abfrage gehört.</returns>
    private bool OnOwnWho(IrcMessage m)
    {
        if (m.Command == "354" && m[1] == WhoToken)
        {
            Find(m[2])?.UpdateUser(m[3], u => u with { IsAway = m[4].StartsWith('G'), Account = AccountOrNull(m[5]) });
            return true;
        }
        return m.Command == "315" && _openWho.Remove(Features.Fold(m[1]));
    }
}
