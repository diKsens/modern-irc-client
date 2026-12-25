using System.Globalization;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>
/// Reaktionen gehen nie in den Channel, sondern als NOTICE an die angesprochene Person. Der Text ist in jedem Client lesbar, dieser
/// hier zeigt ihn unter der Nachricht an. Wer nachweislich diesen Client nutzt, bekommt stattdessen CTCP, auch als Zuschauer.
/// Erkannt wird er an CTCP VERSION oder daran, dass er selbst eine Antwort oder Reaktion geschickt hat.
/// </summary>
public sealed partial class IrcSession
{
    private const string ReactionCommand = "REACTION";
    /// <summary>Viele Server bremsen, wer in kurzer Zeit viele Empfänger anschreibt.</summary>
    private const int MaxReactionTargets = 5;
    /// <summary>Klassische Clients zeigen jede VERSION-Anfrage an, deshalb nur wenige auf einmal und jeden Nick höchstens einmal.</summary>
    private const int MaxLookups = 3;
    private static readonly TimeSpan RecentlyActive = TimeSpan.FromMinutes(10);

    /// <summary>Wartezeit auf Antworten zu CTCP VERSION.</summary>
    internal TimeSpan LookupWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>false heißt: gefragt, aber anderer Client oder keine Antwort. Unbekannte fehlen.</summary>
    private readonly Dictionary<string, bool> _usesThisClient = [];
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

            var known = others.Where(UsesThisClient).OrderByDescending(n => Features.Same(n, line.Nick)).Take(MaxReactionTargets).ToList();
            foreach (var target in known) await SendReactionAsync(target);
            // Der Text kommt bei jedem Client an. Nur zum Zurücknehmen muss man wissen, womit die Person ihn liest.
            var asText = isPresent && !UsesThisClient(line.Nick);
            if (asText && add && _sentAsText.Add((line, emoji)))
                await SendAsync($"NOTICE {line.Nick} :{(isQuery ? "" : $"[{conversation.Name}] ")}{emoji} → \"{quote}\"");

            var unknown = Candidates().Where(n => !_usesThisClient.ContainsKey(Features.Fold(n))).Take(Math.Min(MaxLookups, MaxReactionTargets - known.Count)).ToList();
            await LookupAsync(unknown);
            var found = unknown.Where(UsesThisClient).ToList();
            // Während der Abfrage kann die Reaktion schon wieder geändert worden sein.
            if (HasReacted(line, emoji, Nick) == add)
                foreach (var target in found) await SendReactionAsync(target);

            if (add && known.Count + found.Count == 0 && !asText)
            {
                line.SetReaction(emoji, Nick, false);
                conversation.AddInfo(IsMe(line.Nick) ? T("Hier nutzt gerade niemand sonst diesen Client, die Reaktion würde keiner sehen.") : T("{0} ist nicht mehr da und würde die Reaktion nicht sehen.", line.Nick));
            }

            Task SendReactionAsync(string target) =>
                SendAsync($"NOTICE {target} :\x01{ReactionCommand} {(isQuery ? "*" : conversation.Name)} {(add ? '+' : '-')}{emoji} {line.Nick} \"{quote}\"\x01");

            // Zuerst wer die Nachricht geschrieben hat, falls er etwas zurücknehmen muss, dann wer zuletzt im Gespräch war.
            IEnumerable<string> Candidates()
            {
                if (asText && !add) yield return line.Nick;
                if (isQuery && IsMe(line.Nick)) yield return conversation.Name;
                if (isQuery) yield break;
                var active = conversation.Lines.Reverse().TakeWhile(l => DateTime.Now - l.Time < RecentlyActive).Where(l => l.Kind is LineKind.Message or LineKind.Action)
                    .Select(l => Features.Fold(l.Nick)).Distinct().Where(n => !Features.Same(n, line.Nick)).ToList();
                foreach (var nick in active)
                    if (others.FirstOrDefault(n => Features.Same(n, nick)) is { } present) yield return present;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            conversation.AddError(T("Die Reaktion wurde nicht gesendet: {0}", ex.Message));
        }
    }

    private bool HasReacted(ChatLine line, string emoji, string nick) => line.Reactions.Any(r => r.Emoji == emoji && r.Nicks.Any(n => Features.Same(n, nick)));

    private bool UsesThisClient(string nick) => _usesThisClient.GetValueOrDefault(Features.Fold(nick));

    /// <summary>Fragt einzelne Nicks nach ihrem Client. Danach gelten sie als bekannt, auch wenn sie nicht antworten.</summary>
    private async Task LookupAsync(IReadOnlyList<string> nicks)
    {
        if (nicks.Count == 0) return;
        var pending = new List<Task>();
        foreach (var nick in nicks)
        {
            var key = Features.Fold(nick);
            _usesThisClient[key] = false;
            _lookups[key] = new();
            pending.Add(_lookups[key].Task);
        }
        foreach (var nick in nicks) await SendCtcpAsync(nick, "VERSION");
        await Task.WhenAny(Task.WhenAll(pending), Task.Delay(LookupWait, _stop.Token));
        foreach (var nick in nicks) _lookups.Remove(Features.Fold(nick));
    }

    /// <returns>Ob die Antwort zu einer eigenen Abfrage gehört und nicht angezeigt werden soll.</returns>
    private bool OnVersionReply(string nick, string version)
    {
        var key = Features.Fold(nick);
        _usesThisClient[key] = version.StartsWith(Version, StringComparison.Ordinal);
        if (!_lookups.Remove(key, out var pending)) return false;
        pending.TrySetResult();
        return true;
    }

    /// <summary>
    /// Hinter demselben Nick kann jetzt ein anderer Client stecken. Wer schon einmal vergeblich gefragt wurde, bleibt ungefragt,
    /// damit klassische Clients nicht nach jedem Verbindungsabbruch wieder eine Zeile bekommen.
    /// </summary>
    private void ForgetClient(string nick)
    {
        if (UsesThisClient(nick)) _usesThisClient.Remove(Features.Fold(nick));
    }

    private void ForgetClients()
    {
        foreach (var nick in _usesThisClient.Where(p => p.Value).Select(p => p.Key).ToList()) _usesThisClient.Remove(nick);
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
        _usesThisClient[Features.Fold(nick)] = true;
        line.SetReaction(m.Groups["emoji"].Value, nick, true);
        return true;
    }

    private void OnReaction(string nick, string argument, bool isEncrypted)
    {
        if (!ShowReplies || ReactionPattern().Match(argument) is not { Success: true } m || !IsSingleEmoji(m.Groups["emoji"].Value)) return;
        _usesThisClient[Features.Fold(nick)] = true;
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
