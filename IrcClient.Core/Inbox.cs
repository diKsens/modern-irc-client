namespace IrcClient.Core;

/// <summary>Erwähnungen, private Nachrichten und verpasste Topic-Wechsel aus allen Netzen. Jede Erwähnung steht einzeln, jeder private Chat einmal mit der neuesten Nachricht.</summary>
public sealed class Inbox(SavedLines lines)
{
    /// <summary>So weit dürfen die Zeiten derselben Nachricht auseinanderliegen.</summary>
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(5);

    public SavedLines Lines => lines;

    public int Unread => lines.Items.Sum(l => l.Unread);

    /// <param name="seen">Der Nutzer sieht die Zeile gerade oder will von diesem Chat nichts wissen.</param>
    /// <param name="keepEncrypted">Ob der Text verschlüsselter Nachrichten gespeichert werden darf.</param>
    public void Add(Conversation conversation, ChatLine line, bool seen, bool keepEncrypted)
    {
        var isPrivate = conversation.Kind is ConversationKind.Query or ConversationKind.DccChat;
        // Notizen an den privaten Chat kommen meist von Diensten und gehören nicht hierher.
        // Topic-Wechsel zählen nur, wenn sie verpasst wurden.
        if (!(line.IsTopic && line.IsReplayed))
        {
            if (line.Kind is not (LineKind.Message or LineKind.Action) && !(line.IsMention && line.Kind == LineKind.Notice)) return;
            if (!(isPrivate || line.IsMention) || conversation.Session.Features.Same(line.Nick, conversation.Session.Nick)) return;
        }

        var entry = SavedLine.From(conversation, line) with { IsPrivate = isPrivate, IsEncrypted = line.IsEncrypted, Unread = seen ? 0 : 1, First = seen ? null : line.Time };
        if (line.IsEncrypted && !keepEncrypted) entry = entry with { Text = "" };
        // Ein Bouncer kann liefern, was schon beim letzten Mal hier stand.
        if (line.IsReplayed && lines.Items.Any(l => IsFrom(l, conversation) && l.IsPrivate == isPrivate
                && (l.Text == entry.Text && (l.Time - entry.Time).Duration() <= SameMoment || isPrivate && l.Time - entry.Time > SameMoment))) return;
        if (isPrivate && lines.Items.FirstOrDefault(l => l.IsPrivate && IsFrom(l, conversation)) is { } old)
        {
            if (!seen) entry = entry with { Unread = old.Unread + 1, First = old.First ?? line.Time };
            lines.Remove(old);
        }
        lines.Add(entry);
    }

    public void MarkRead(Conversation conversation) => lines.Update(l => IsFrom(l, conversation) ? Read(l) : l);

    /// <summary>Auf einem anderen Gerät gelesen. Einträge mit neueren Nachrichten bleiben ungelesen.</summary>
    public void MarkRead(IrcSession session, string window, DateTime until) => lines.Update(l =>
        l.Network == session.Status.Name && session.Features.Same(l.Window, window) && l.Time <= until ? Read(l) : l);

    public void MarkRead(SavedLine line) => lines.Update(l => l == line ? Read(l) : l);

    public void MarkAllRead() => lines.Update(Read);

    /// <summary>Der Gesprächspartner heißt jetzt anders.</summary>
    public void Rename(Conversation conversation, string oldName) => lines.Update(l =>
        l.IsPrivate && l.Network == conversation.Session.Status.Name && conversation.Session.Features.Same(l.Window, oldName) ? l with { Window = conversation.Name } : l);

    private static SavedLine Read(SavedLine line) => line with { Unread = 0, First = null };

    private static bool IsFrom(SavedLine line, Conversation conversation) =>
        line.Network == conversation.Session.Status.Name && conversation.Session.Features.Same(line.Window, conversation.Name);
}
