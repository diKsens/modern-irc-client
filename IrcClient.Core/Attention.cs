using System.Globalization;

namespace IrcClient.Core;

/// <summary>Worüber ein Fenster benachrichtigt. Private Chats melden sich auch bei <see cref="Normal"/> immer.</summary>
public enum AttentionLevel { Normal, All, Muted }

/// <summary>Regeln dafür, was die Aufmerksamkeit des Nutzers verdient.</summary>
public static class Attention
{
    /// <summary>Zerlegt die Eingabe aus den Einstellungen. Stichwörter dürfen aus mehreren Wörtern bestehen.</summary>
    public static IReadOnlyList<string> ParseKeywords(string text) =>
        [.. text.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    public static bool ShouldNotify(Conversation conversation, ChatLine line)
    {
        if (conversation.Kind == ConversationKind.Status || conversation.Attention == AttentionLevel.Muted || conversation.Session.Features.Same(line.Nick, conversation.Session.Nick)) return false;
        var isMessage = line.Kind is LineKind.Message or LineKind.Action or LineKind.Notice;
        var isPrivate = conversation.Kind is ConversationKind.Query or ConversationKind.DccChat;
        return line.IsMention || (isMessage && (isPrivate || conversation.Attention == AttentionLevel.All));
    }

    public static bool TryParseTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Ob die Uhrzeit in der Ruhezeit liegt, die auch über Mitternacht gehen darf. Gleiche Zeiten bedeuten den ganzen Tag.</summary>
    public static bool IsQuiet(TimeOnly now, TimeOnly from, TimeOnly to) => from == to || now.IsBetween(from, to);
}
