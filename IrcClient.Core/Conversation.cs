using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IrcClient.Core;

public enum ConversationKind { Status, Channel, Query, DccChat }

public enum LineKind { Message, OwnMessage, Action, Notice, Event, Info, Error }

public sealed class ChatLine(LineKind kind, string nick, string text, bool isMention = false) : Observable
{
    private const int MaxReactions = 20;

    private bool _isFirstUnread;
    private IReadOnlyList<Reaction> _reactions = [];
    private string _text = text;
    private readonly string _initialText = text;
    private bool _showsDetails;

    public DateTime Time { get; init; } = DateTime.Now;
    public LineKind Kind { get; } = kind;
    public string Nick { get; } = nick;
    /// <summary>Ändert sich nur bei der Zusammenfassung von Kommen und Gehen.</summary>
    public string Text { get => _text; private set => Set(ref _text, value); }
    public bool IsMention { get; } = isMention;
    /// <summary>Kam Ende-zu-Ende-verschlüsselt an oder wurde so gesendet.</summary>
    public bool IsEncrypted { get; init; }

    /// <summary>Vom Bouncer nachgeliefert, deshalb ohne Benachrichtigung.</summary>
    public bool IsReplayed { get; init; }

    /// <summary>Jemand hat das Topic geändert.</summary>
    public bool IsTopic { get; init; }

    internal PresenceSummary? Presence { get; init; }

    /// <summary>Wechselt bei einer Zusammenfassung zwischen Kurzform und allen Einzelheiten.</summary>
    public void ToggleDetails()
    {
        if (Presence is null && Retracted is null) return;
        _showsDetails = !_showsDetails;
        if (Presence is not null) UpdatePresence();
        else Text = _showsDetails ? $"{_initialText}: <{Retracted!.Nick}> {Retracted.Text}" : _initialText;
    }

    public bool HasDetails => Presence is not null || Retracted is not null;

    /// <summary>Bei einer zurückgezogenen Nachricht das Original. Es erscheint erst, wenn der Nutzer die Zeile anklickt.</summary>
    internal ChatLine? Retracted { get; init; }

    internal void UpdatePresence() => Text = _showsDetails ? Presence!.Details : Presence!.ToString();

    /// <summary>Die IRCv3 message-ids der Nachricht, sonst null.</summary>
    public string? MessageId { get; internal set; }
    /// <summary>Die Zeit der Nachricht nach der Uhr des Servers, sonst null.</summary>
    public DateTimeOffset? ServerTime { get; internal set; }
    /// <summary>Der Absender hat sich als Bot gekennzeichnet (IRCv3 bot-mode).</summary>
    public bool IsBot { get; init; }

    /// <summary>Gesetzt, wenn die Nachricht eine erkannte Antwort ist.</summary>
    public ReplyInfo? Reply { get; internal set; }
    /// <summary>Der Text ohne das Zitat einer Antwort.</summary>
    public string Body => Reply?.Body ?? Text;
    public IReadOnlyList<Reaction> Reactions { get => _reactions; private set => Set(ref _reactions, value); }

    internal void SetReaction(string emoji, string nick, bool on)
    {
        var updated = _reactions.Select(r => r.Emoji == emoji ? r with { Nicks = [.. r.Nicks.Where(n => !n.Equals(nick, StringComparison.OrdinalIgnoreCase))] } : r).ToList();
        var index = updated.FindIndex(r => r.Emoji == emoji);
        if (on && index >= 0) updated[index] = updated[index] with { Nicks = [.. updated[index].Nicks, nick] };
        else if (on && updated.Count < MaxReactions) updated.Add(new(emoji, [nick]));
        Reactions = [.. updated.Where(r => r.Nicks.Count > 0)];
    }

    /// <summary>Beginnt eine neue Gruppe. Direkt folgende Nachrichten derselben Person gehören dazu.</summary>
    public bool StartsGroup { get; internal set; } = true;
    /// <summary>Erste Zeile eines neuen Tages.</summary>
    public bool StartsDay { get; internal set; }
    public bool IsFirstUnread { get => _isFirstUnread; internal set => Set(ref _isFirstUnread, value); }
}

/// <param name="Modes">Rangmodi des Nutzers in absteigendem Rang, z. B. "ov".</param>
/// <param name="Symbol">Symbol des höchsten Rangs, z. B. "@", sonst leer.</param>
public sealed record ChannelUser(string Nick, string Modes, string Symbol)
{
    public string DisplayName => Symbol + Nick;
    /// <summary>Laut away-notify gerade abwesend.</summary>
    public bool IsAway { get; init; }
    /// <summary>Name des Benutzerkontos, null wenn unbekannt oder nicht angemeldet.</summary>
    public string? Account { get; init; }
}

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Ein Fenster im Client: Serverstatus, Channel oder privater Chat.</summary>
public sealed class Conversation(IrcSession session, ConversationKind kind, string name) : Observable
{
    internal const int MaxLines = 20_000;
    private const int SearchedLines = 1000;
    private static readonly TimeSpan GroupGap = TimeSpan.FromMinutes(5);

    private string _name = name;
    private string _topic = "";
    private string _modes = "";
    private bool _isJoined;
    private int _unread;
    private bool _hasMention;
    private bool _isSelected;
    private EncryptionState _encryption;
    private KeyTrust _trust;
    private AttentionLevel _attention;
    private ChatLine? _unreadMarker;
    private ObservableCollection<ChannelUser> _users = [];

    public IrcSession Session { get; } = session;
    public ConversationKind Kind { get; } = kind;
    public ObservableCollection<ChatLine> Lines { get; } = [];

    public string Name { get => _name; internal set => Set(ref _name, value); }
    public string Topic { get => _topic; internal set => Set(ref _topic, value); }
    public string Modes { get => _modes; internal set => Set(ref _modes, value); }
    public bool IsJoined { get => _isJoined; internal set => Set(ref _isJoined, value); }
    public int Unread { get => _unread; private set => Set(ref _unread, value); }
    /// <summary>Ob der Verlauf gerade irgendwo zu sehen ist, auch neben anderen oder in einem eigenen Fenster.</summary>
    public bool IsVisible { get; set; }
    private bool IsRead => IsVisible || Session.ActiveConversation == this;
    /// <summary>Ob die Chatliste dieses Fenster hervorhebt.</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public AttentionLevel Attention
    {
        get => _attention;
        set
        {
            Set(ref _attention, value);
            if (value == AttentionLevel.Muted) HasMention = false;
        }
    }
    public bool HasMention { get => _hasMention; private set => Set(ref _hasMention, value); }

    /// <summary>Sortiert nach Rang und Name. Wird nach NAMES als Ganzes ersetzt.</summary>
    public ObservableCollection<ChannelUser> Users { get => _users; internal set => Set(ref _users, value); }

    public EncryptionState Encryption
    {
        get => _encryption;
        internal set
        {
            // Ein fremdes Angebot ändert nichts daran, ob der Nutzer selbst Verschlüsselung wollte.
            if (value == EncryptionState.Off) IsGuarded = false;
            else if (value != EncryptionState.Incoming) IsGuarded = true;
            Set(ref _encryption, value);
        }
    }
    /// <summary>Wie weit der Schlüssel der Gegenseite geprüft ist, gilt nur bei <see cref="EncryptionState.On"/>.</summary>
    public KeyTrust Trust { get => _trust; internal set => Set(ref _trust, value); }
    /// <summary>Der Nutzer will hier verschlüsselt schreiben. Unverschlüsselt geht dann nichts raus, bis er es ausdrücklich erlaubt.</summary>
    public bool IsGuarded { get; private set; }
    internal bool HasEncryption => Encryption is not (EncryptionState.Off or EncryptionState.Ended);
    internal SecureChannel? Channel { get; set; }

    /// <summary>Ob Antworten und Reaktionen die Zeile zitieren dürfen, ohne etwas Verschlüsseltes offenzulegen.</summary>
    public bool MayQuote(ChatLine line) => !line.IsEncrypted || Encryption == EncryptionState.On;

    internal string? Key { get; set; }
    /// <summary>Die offene Verbindung eines DCC-Chats, sonst null.</summary>
    internal DccChat? Chat { get; set; }
    internal List<ChannelUser>? PendingNames { get; set; }

    public void MarkRead()
    {
        Unread = 0;
        HasMention = false;
    }

    /// <summary>Markiert als gelesen, was woanders schon gesehen wurde.</summary>
    internal void MarkRead(Func<ChatLine, bool> seen)
    {
        if (Unread == 0 && !HasMention) return;
        var unread = Lines.Reverse().Where(l => l.Kind is LineKind.Message or LineKind.Action or LineKind.Notice).Take(Unread).Where(l => !seen(l)).ToList();
        Unread = unread.Count;
        if (Unread == 0) ClearUnreadMarker();
        HasMention = HasMention && unread.Any(l => l.IsMention || Kind is ConversationKind.Query or ConversationKind.DccChat);
    }

    /// <summary>Entfernt die Trennlinie vor den neuen Nachrichten, sobald der Nutzer sie gesehen hat.</summary>
    public void ClearUnreadMarker()
    {
        _unreadMarker?.IsFirstUnread = false;
        _unreadMarker = null;
    }

    public void Clear() => Lines.Clear();

    public void AddInfo(string text) => Add(new(LineKind.Info, "", text));

    public void AddError(string text) => Add(new(LineKind.Error, "", text));

    /// <summary>Die Nachricht, auf die sich eine Antwort bezieht, sonst null.</summary>
    /// <param name="before">Nur Zeilen vor dieser, null für alle.</param>
    public ChatLine? FindQuoted(string nick, string quote, ChatLine? before = null)
    {
        var last = before is null ? Lines.Count : Lines.IndexOf(before);
        for (var i = last - 1; i >= Math.Max(0, last - SearchedLines); i--)
            if (Lines[i].Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action && Session.Features.Same(Lines[i].Nick, nick) && Embedded.Quote(Lines[i].Text) == quote)
                return Lines[i];
        return null;
    }

    /// <summary>Hält fest, wer kommt oder geht. Aufeinanderfolgende Meldungen teilen sich eine Zeile, im Log steht jede einzeln.</summary>
    internal void AddPresence(string nick, bool joined, string text)
    {
        var last = Lines.Count > 0 ? Lines[^1] : null;
        var isNew = last?.Presence is not { IsFull: false };
        var line = isNew ? new ChatLine(LineKind.Event, "", "") { Presence = new() } : last!;
        line.Presence!.Add(Session.Features.Fold(nick), nick, joined, text);
        line.UpdatePresence();
        if (isNew) Append(line);
        Session.RaiseLineAdded(this, new(LineKind.Event, "", text));
    }

    internal void Add(ChatLine line)
    {
        if (Session.Collect(this, line)) return;
        Append(line);
        Session.RaiseLineAdded(this, line);
    }

    private void Append(ChatLine line, bool byTime = false)
    {
        if (Session.ShowReplies && line.Kind is LineKind.Message or LineKind.OwnMessage) line.Reply = Embedded.ParseReply(line.Text) ?? line.Reply;

        var isMessage = line.Kind is LineKind.Message or LineKind.Action or LineKind.Notice;
        var isUnread = isMessage && !IsRead;
        if (isUnread && Unread == 0)
        {
            ClearUnreadMarker();
            _unreadMarker = line;
            line.IsFirstUnread = true;
        }
        // Ein Bouncer liefert eigene und fremde Nachrichten getrennt, sie werden nach ihrer Zeit einsortiert.
        var index = Lines.Count;
        while (line.IsReplayed && index > 0 && (byTime || Lines[index - 1].IsReplayed) && Lines[index - 1].Time > line.Time) index--;
        var previous = index > 0 ? Lines[index - 1] : null;
        Group(line, previous);

        Lines.Insert(index, line);
        if (index < Lines.Count - 1) Regroup(index + 1);
        if (Lines.Count > MaxLines) Lines.RemoveAt(0);
        if (IsRead) return;

        if (isUnread) Unread++;
        if (Attention == AttentionLevel.Muted) return;
        if (line.IsMention || (isMessage && Kind is (ConversationKind.Query or ConversationKind.DccChat))) HasMention = true;
    }

    /// <summary>Sortiert Zeilen aus dem Verlauf des Servers nach ihrer Zeit ein. Was schon dasteht, bleibt einmal.</summary>
    /// <param name="older">Beim Zurückblättern: weder ungelesen noch gemeldet.</param>
    internal List<ChatLine> Merge(IReadOnlyList<ChatLine> lines, bool older)
    {
        var known = Lines.Where(l => l.MessageId is not null).Select(l => l.MessageId!).ToHashSet();
        var added = lines.Where(l => (l.MessageId is null || known.Add(l.MessageId)) && !IrcSession.IsShown(this, l)).OrderBy(l => l.Time).ToList();
        if (older && added.Count > 0 && (Lines.Count == 0 || added[^1].Time <= Lines[0].Time)) Prepend(added);
        else
            foreach (var line in added)
            {
                if (Session.ShowReplies && line.Kind is LineKind.Message or LineKind.OwnMessage) line.Reply = Embedded.ParseReply(line.Text) ?? line.Reply;
                Append(line, byTime: true);
            }
        return added;
    }

    /// <summary>Nach einer Änderung davor braucht die Zeile vielleicht einen anderen Kopf, dafür muss die Ansicht sie neu aufbauen.</summary>
    private void Regroup(int index)
    {
        var line = Lines[index];
        Lines.RemoveAt(index);
        Group(line, index > 0 ? Lines[index - 1] : null);
        Lines.Insert(index, line);
    }

    /// <summary>Ältere Zeilen an den Anfang, die ältesten zuerst. Weder ungelesen noch gemeldet.</summary>
    internal void Prepend(IReadOnlyList<ChatLine> older)
    {
        if (older.Count == 0) return;
        for (var i = 0; i < older.Count; i++)
        {
            var line = older[i];
            if (Session.ShowReplies && line.Kind is LineKind.Message or LineKind.OwnMessage) line.Reply = Embedded.ParseReply(line.Text) ?? line.Reply;
            Group(line, i > 0 ? older[i - 1] : null);
            Lines.Insert(i, line);
        }
        if (Lines.Count == older.Count) return;
        // Die bisher erste Zeile bekommt vielleicht eine Tageslinie, dafür muss die Ansicht sie neu aufbauen.
        var first = Lines[older.Count];
        Lines.RemoveAt(older.Count);
        Group(first, older[^1]);
        Lines.Insert(older.Count, first);
    }

    private static void Group(ChatLine line, ChatLine? previous)
    {
        line.StartsDay = previous is not null && previous.Time.Date != line.Time.Date;
        line.StartsGroup = line.StartsDay || line.IsFirstUnread || line.Reply is not null || previous is null || previous.Kind != line.Kind || previous.Nick != line.Nick || previous.IsEncrypted != line.IsEncrypted
            || line.Kind is not (LineKind.Message or LineKind.OwnMessage or LineKind.Notice) || line.Time - previous.Time > GroupGap;
    }

    /// <summary>Ändert Angaben zu einem Nutzer, ohne ihn umzusortieren.</summary>
    internal void UpdateUser(string nick, Func<ChannelUser, ChannelUser> change)
    {
        if (FindUser(nick) is not { } user) return;
        var changed = change(user);
        if (changed != user) Users[Users.IndexOf(user)] = changed;
    }

    private IReadOnlyList<string> _typing = [];
    /// <summary>Wer laut IRCv3 typing gerade schreibt.</summary>
    public IReadOnlyList<string> Typing { get => _typing; internal set => Set(ref _typing, value); }

    /// <summary>Ersetzt eine Nachricht durch den Hinweis, dass sie zurückgezogen wurde, samt Vorschau und Reaktionen.</summary>
    internal void Retract(ChatLine line, string notice)
    {
        var index = Lines.IndexOf(line);
        if (index < 0) return;
        var replacement = Retraction(line, notice);
        Group(replacement, index > 0 ? Lines[index - 1] : null);
        replacement.IsFirstUnread = line.IsFirstUnread;
        if (_unreadMarker == line) _unreadMarker = replacement;
        Lines[index] = replacement;
        // Die nächste Zeile braucht jetzt vielleicht wieder einen eigenen Kopf.
        if (index + 1 < Lines.Count) Regroup(index + 1);
    }

    internal static ChatLine Retraction(ChatLine line, string notice) =>
        new(LineKind.Event, "", notice) { Time = line.Time, MessageId = line.MessageId, ServerTime = line.ServerTime, IsReplayed = line.IsReplayed, Retracted = line };

    internal ChannelUser? FindUser(string nick) => IndexOfUser(nick) is var i and >= 0 ? Users[i] : null;

    /// <summary>
    /// Die Liste ist nach Rang und Name sortiert, deshalb reicht je Rang eine Halbierungssuche.
    /// Alles der Reihe nach zu durchsuchen friert die Oberfläche bei Netsplits in großen Channels ein.
    /// </summary>
    private int IndexOfUser(string nick)
    {
        var modes = Session.Features.PrefixModes;
        // Zuerst die ohne Rang, das sind die meisten.
        for (var rank = modes.Length; rank >= 0; rank--)
        {
            var wanted = new ChannelUser(nick, rank == modes.Length ? "" : modes[rank].ToString(), "");
            var index = Position(wanted);
            if (index < Users.Count && Session.Features.Same(Users[index].Nick, nick)) return index;
        }
        return -1;
    }

    /// <summary>Die erste Stelle, an der der Nutzer stehen kann.</summary>
    private int Position(ChannelUser user)
    {
        var low = 0;
        var high = Users.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Session.CompareUsers(Users[middle], user) < 0) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    internal void PutUser(ChannelUser user)
    {
        RemoveUser(user.Nick);
        Users.Insert(Position(user), user);
    }

    internal bool RemoveUser(string nick)
    {
        var index = IndexOfUser(nick);
        if (index < 0) return false;
        Users.RemoveAt(index);
        return true;
    }
}
