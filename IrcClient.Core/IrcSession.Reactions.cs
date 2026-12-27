using System.Globalization;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>
/// Kann das Netz IRCv3 message-tags, geht eine Reaktion als TAGMSG an den Channel: IRCv3-Clients zeigen sie unter der Nachricht,
/// klassische sehen nichts. Die angesprochene Person bekommt zusätzlich die NOTICE, solange nicht bekannt ist, dass sie Tags liest.
/// Ohne message-tags gehen Reaktionen nie in den Channel, sondern als NOTICE an die angesprochene Person. Der Text ist in jedem Client lesbar, dieser
/// hier zeigt ihn unter der Nachricht an. Wer nachweislich diesen Client nutzt, bekommt stattdessen CTCP, auch als Zuschauer.
/// Erkannt wird er daran, dass er selbst eine Antwort oder Reaktion geschickt hat, oder an der Antwort auf ein CTCP VERSION, das der
/// Nutzer selbst auslöst. Eine Reaktion fragt niemanden ab.
/// </summary>
public sealed partial class IrcSession
{
    private const string ReactionCommand = "REACTION";
    /// <summary>Viele Server bremsen, wer in kurzer Zeit viele Empfänger anschreibt.</summary>
    private const int MaxReactionTargets = 5;

    /// <summary>Wartezeit auf Antworten zu CTCP VERSION.</summary>
    internal TimeSpan LookupWait { get; init; } = TimeSpan.FromSeconds(10);

    private readonly HashSet<string> _usesThisClient = [];
    private readonly Dictionary<string, TaskCompletionSource> _lookups = [];
    /// <summary>Was schon als Text verschickt wurde. An- und Abwählen soll in klassischen Clients keine Zeilen erzeugen.</summary>
    private readonly HashSet<(ChatLine, string)> _sentAsText = [];

    // Beispiel: [#channel] 👍 → "Guten Morgen", in privaten Chats ohne Channel
    [GeneratedRegex("^(\\[(?<window>[^ ]+)\\] )?(?<emoji>[^ ]{1,30}) → \"(?<quote>[^\"]+)\"$")]
    private static partial Regex ReadableReactionPattern();

    // Beispiel: #channel +👍 anna "Guten Morgen", in privaten Chats * statt des Channels
    [GeneratedRegex("^(?<window>[^ ]+) (?<sign>[+-])(?<emoji>[^ ]{1,30}) (?<nick>[^ \"]+) \"(?<quote>[^\"]+)\"$")]
    private static partial Regex ReactionPattern();

    public bool CanReact(Conversation conversation, ChatLine line) => ShowReplies && _registered && Embedded.CanAnswer(line) && conversation.MayQuote(line)
        && (!conversation.IsGuarded || conversation.Encryption == EncryptionState.On)
        && conversation is { Kind: ConversationKind.Channel, IsJoined: true } or { Kind: ConversationKind.Query };

    /// <summary>Setzt die eigene Reaktion oder nimmt sie zurück, wenn sie schon da ist.</summary>
    public async Task ReactAsync(Conversation conversation, ChatLine line, string emoji)
    {
        if (!CanReact(conversation, line) || !IsSingleEmoji(emoji)) return;
        try
        {
            var add = !HasReacted(line, emoji, Nick);
            line.SetReaction(emoji, Nick, add);

            var isQuery = conversation.Kind == ConversationKind.Query;
            var others = isQuery ? [conversation.Name] : conversation.Users.Select(u => u.Nick).Where(n => !IsMe(n)).ToList();
            var isPresent = others.Any(n => Features.Same(n, line.Nick));
            var quote = Embedded.Quote(line.Text);

            if (conversation.IsGuarded)
            {
                await SendSealedAsync(conversation, SecureReaction, $"* {(add ? '+' : '-')}{emoji} {line.Nick} \"{quote}\"");
                return;
            }

            if (CanTagReaction(line))
            {
                await SendTaggedReactionAsync(conversation, line, emoji, add);
                if (add && isPresent && !_readsTags.Contains(Features.Fold(line.Nick)) && _sentAsText.Add((line, emoji)))
                    await SendTextReactionAsync();
                return;
            }

            var known = others.Where(UsesThisClient).OrderByDescending(n => Features.Same(n, line.Nick)).Take(MaxReactionTargets).ToList();
            foreach (var target in known) await SendReactionAsync(target);
            // Der Text kommt bei jedem Client an, deshalb muss vorher niemand gefragt werden.
            var asText = isPresent && !UsesThisClient(line.Nick);
            if (asText && add && _sentAsText.Add((line, emoji))) await SendTextReactionAsync();

            if (add && known.Count == 0 && !asText)
            {
                line.SetReaction(emoji, Nick, false);
                conversation.AddInfo(IsMe(line.Nick) ? T("Hier ist noch niemand als Nutzer dieses Clients bekannt, die Reaktion würde keiner sehen.") : T("{0} ist nicht mehr da und würde die Reaktion nicht sehen.", line.Nick));
            }

            Task SendTextReactionAsync() => SendAsync($"NOTICE {line.Nick} :{(isQuery ? "" : $"[{conversation.Name}] ")}{emoji} → \"{quote}\"");

            Task SendReactionAsync(string target) =>
                SendAsync($"NOTICE {target} :\x01{ReactionCommand} {(isQuery ? "*" : conversation.Name)} {(add ? '+' : '-')}{emoji} {line.Nick} \"{quote}\"\x01");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            conversation.AddError(T("Die Reaktion wurde nicht gesendet: {0}", ex.Message));
        }
    }

    private bool HasReacted(ChatLine line, string emoji, string nick) => line.Reactions.Any(r => r.Emoji == emoji && r.Nicks.Any(n => Features.Same(n, nick)));

    private bool UsesThisClient(string nick) => _usesThisClient.Contains(Features.Fold(nick));

    /// <summary>Fragt eine Person nach ihrem Client. Nur auf ausdrücklichen Wunsch, denn klassische Clients zeigen die Anfrage an.</summary>
    private async Task LookupAsync(string nick)
    {
        var key = Features.Fold(nick);
        var pending = _lookups[key] = new();
        await SendCtcpAsync(nick, "VERSION");
        await Task.WhenAny(pending.Task, Task.Delay(LookupWait, _stop.Token));
        _lookups.Remove(key);
    }

    /// <returns>Ob die Antwort zu einer eigenen Abfrage gehört und nicht angezeigt werden soll.</returns>
    private bool OnVersionReply(string nick, string version)
    {
        var key = Features.Fold(nick);
        if (version.StartsWith(Version, StringComparison.Ordinal)) _usesThisClient.Add(key);
        else _usesThisClient.Remove(key);
        if (!_lookups.Remove(key, out var pending)) return false;
        pending.TrySetResult();
        return true;
    }

    /// <summary>Hinter demselben Nick kann jetzt ein anderer Client stecken.</summary>
    private void ForgetClient(string nick) => _usesThisClient.Remove(Features.Fold(nick));

    private void ForgetClients()
    {
        _usesThisClient.Clear();
        foreach (var pending in _lookups.Values) pending.TrySetResult();
        _lookups.Clear();
    }

    /// <summary>Eine Reaktion auf eine eigene Nachricht, die als lesbarer Text kam.</summary>
    /// <returns>Ob sie unter der Nachricht steht und keine eigene Zeile braucht.</returns>
    private bool OnReadableReaction(string nick, string text)
    {
        if (!ShowReplies || ReadableReactionPattern().Match(text) is not { Success: true } m || !IsSingleEmoji(m.Groups["emoji"].Value)) return false;
        var conversation = Find(m.Groups["window"] is { Success: true } window ? window.Value : nick);
        if (conversation is null || (conversation.Kind == ConversationKind.Channel && conversation.FindUser(nick) is null)) return false;
        if (conversation.IsGuarded) return false; // Erscheint als Notice mit Warnung.
        if (conversation.FindQuoted(Nick, m.Groups["quote"].Value) is not { } line) return false;
        _usesThisClient.Add(Features.Fold(nick));
        line.SetReaction(m.Groups["emoji"].Value, nick, true);
        return true;
    }

    private void OnReaction(string nick, string argument, bool isEncrypted)
    {
        if (!ShowReplies || ReactionPattern().Match(argument) is not { Success: true } m || !IsSingleEmoji(m.Groups["emoji"].Value)) return;
        _usesThisClient.Add(Features.Fold(nick));
        var window = m.Groups["window"].Value;
        var conversation = Find(window == "*" ? nick : window);
        // Nur wer selbst im Channel ist, darf dort reagieren.
        if (conversation is null || (conversation.Kind == ConversationKind.Channel && conversation.FindUser(nick) is null)) return;
        if (conversation.IsGuarded && !isEncrypted) return; // Könnte auch vom Server stammen.
        conversation.FindQuoted(m.Groups["nick"].Value, m.Groups["quote"].Value)?.SetReaction(m.Groups["emoji"].Value, nick, m.Groups["sign"].Value == "+");
    }

    private static bool IsSingleEmoji(string text) => text.Length > 0 && StringInfo.GetNextTextElementLength(text) == text.Length
        && (Emojis.Separate(text).All(p => p.IsEmoji) || Emojis.All.Any(e => e.Text == text));
}
