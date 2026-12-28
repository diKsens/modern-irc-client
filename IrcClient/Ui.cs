using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Text;

namespace IrcClient;

/// <summary>Kleine Umrechnungen für x:Bind.</summary>
public static class Ui
{
    private static readonly Brush Transparent = new SolidColorBrush(Colors.Transparent);
    private static readonly Brush Neutral = new SolidColorBrush(ColorHelper.FromArgb(255, 0x80, 0x80, 0x80));
    private static readonly Brush Alert = new SolidColorBrush(ColorHelper.FromArgb(255, 0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush Mention = new(ThemeManager.ToColor(0xFFB000, 0x16));
    private static readonly SolidColorBrush MentionEdge = new(ThemeManager.ToColor(0xFFB000));

    /// <summary>Liegt über dem Grund der Seitenleisten, weil Uno deren Pinsel in hellen Themes nicht umfärbt.</summary>
    public static SolidColorBrush PanelTint { get; } = new(Colors.Transparent);

    /// <summary>Ausdrücklich gesetzt, weil sonst je nach Rechner eine einfarbige Ersatzschrift gewinnt.</summary>
    public static FontFamily EmojiFont { get; } = new(OperatingSystem.IsWindows() ? "Segoe UI Emoji" : "Noto Color Emoji");

    public static void UseTheme(ColorTheme? theme)
    {
        Mention.Color = ThemeManager.ToColor(theme?.Mention ?? 0xFFB000, 0x16);
        MentionEdge.Color = ThemeManager.ToColor(theme?.Mention ?? 0xFFB000);
        PanelTint.Color = theme is null ? Colors.Transparent : ThemeManager.ToColor(theme.Panel);
    }

    // ---- Modernes Layout ----

    private static readonly SolidColorBrush Selected = new(ColorHelper.FromArgb(0x38, 0x80, 0x80, 0x80));

    /// <summary>Feine Trennlinie zwischen Ansichten.</summary>
    public static Brush LineBrush { get; } = new SolidColorBrush(ColorHelper.FromArgb(0x40, 0x80, 0x80, 0x80));

    /// <summary>Grund der kleinen Schilder für Ränge in der Nutzerliste.</summary>
    public static Brush ChipBrush { get; } = new SolidColorBrush(ColorHelper.FromArgb(0x30, 0x80, 0x80, 0x80));

    public static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    public static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    /// <summary>Die gedrückte Taste mit den gerade gehaltenen Zusatztasten.</summary>
    public static KeyChord Chord(VirtualKey key) => new(IsDown(VirtualKey.Control), IsDown(VirtualKey.Menu), IsDown(VirtualKey.Shift), key.ToString());

    public static void AddItem(MenuFlyout menu, string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowText(string text) => Show(text.Length > 0);

    /// <summary>Zusammenfassungen klappen beim Klick auf, statt Text auszuwählen.</summary>
    public static bool IsSelectable(ChatLine line) => !line.HasDetails;

    public static Visibility IsReply(ChatLine line) => Show(line.Reply is not null);

    public static string ReplyText(ChatLine line) => line.Reply is { } reply ? $"↩ {reply.Nick}  {reply.Quote}" : "";

    public static bool HasHeader(ChatLine line) => line is { StartsGroup: true, Kind: LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice };

    public static Visibility Header(ChatLine line) => Show(HasHeader(line));

    /// <summary>Zeit in der linken Spalte: bei Meldungen immer, bei Folgenachrichten erst unter der Maus.</summary>
    public static double SideTimeOpacity(ChatLine line) => IsMessage(line) ? 0 : 0.55;

    public static Visibility SideTime(ChatLine line) => Show(!HasHeader(line));

    public static bool IsMessage(ChatLine line) => line.Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice;

    public static Thickness RowPadding(ChatLine line) => HasHeader(line) ? new(8, 8, 16, 2) : new(8, 1, 16, 2);

    public static string HeaderTime(ChatLine line) => line.Kind == LineKind.Notice ? T("{0} · Notice", Time(line.Time)) : Time(line.Time);

    public static string Day(DateTime time) => time.Date == DateTime.Today ? T("Heute") : time.ToString(T("dddd, d. MMMM yyyy"), Texts.Culture);

    /// <summary>Der erste Buchstabe oder die erste Ziffer, damit [erik] und _erik ein E bekommen.</summary>
    public static string Initial(string nick) => nick.FirstOrDefault(char.IsLetterOrDigit) is var c and not '\0' ? char.ToUpperInvariant(c).ToString() : "?";

    public static Brush InkBrush(string nick) => ChatText.InkBrush(nick);

    public static Brush ItemBackground(bool selected) => selected ? Selected : Transparent;

    public static Visibility IsPerson(ConversationKind kind) => Show(kind is ConversationKind.Query or ConversationKind.DccChat);

    public static Visibility IsNotPerson(ConversationKind kind) => Show(kind is ConversationKind.Status or ConversationKind.Channel);

    public static string ItemIcon(ConversationKind kind, string name) => kind == ConversationKind.Channel ? name[..1] : "";

    public static Visibility IsServer(ConversationKind kind) => Show(kind == ConversationKind.Status);

    public static string ItemName(ConversationKind kind, string name) => kind is ConversationKind.Channel or ConversationKind.DccChat && name.Length > 1 ? name[1..] : name;

    // Fenster von DCC-Chats heißen =nick, die Person behält trotzdem ihre Farbe.
    public static Brush PersonBrush(string name) => ChatText.NickBrush(name.TrimStart('='));

    public static Brush PersonInk(string name) => ChatText.InkBrush(name.TrimStart('='));

    public static Brush AlertBrush => Alert;

    public static string Time(DateTime time) => time.ToString("HH:mm");

    public static string LineNick(ChatLine line) => line.Kind switch
    {
        LineKind.Event => "→",
        LineKind.Info or LineKind.Error => "•",
        LineKind.Notice => $"-{line.Nick}-",
        LineKind.Action => $"* {line.Nick}",
        _ => line.Nick,
    };

    public static Brush LineNickBrush(ChatLine line) => line.Nick.Length > 0 ? ChatText.NickBrush(line.Nick) : Neutral;

    public static Brush LineBackground(ChatLine line) => line.IsMention ? Mention : Transparent;

    /// <summary>Farbstrich am linken Rand einer Erwähnung.</summary>
    public static Brush MentionBrush => MentionEdge;

    public static Visibility IsMention(ChatLine line) => Show(line.IsMention);

    public static Brush NickBrush(string nick) => ChatText.NickBrush(nick);

    public static Thickness Indent(ConversationKind kind) => kind == ConversationKind.Status ? new(0) : new(8, 0, 0, 0);

    public static FontWeight NameWeight(ConversationKind kind, int unread, AttentionLevel attention) =>
        kind == ConversationKind.Status || (unread > 0 && attention != AttentionLevel.Muted) ? FontWeights.SemiBold : FontWeights.Normal;

    public static double NameOpacity(ConversationKind kind, bool joined) => kind != ConversationKind.Channel || joined ? 1 : 0.5;

    public static Visibility BadgeVisibility(int unread, AttentionLevel attention) => Show(unread > 0 && attention != AttentionLevel.Muted);

    public static Visibility HasUnread(int unread) => Show(unread > 0);

    public static Visibility IsMuted(AttentionLevel attention) => Show(attention == AttentionLevel.Muted);

    /// <summary>Liefert die private Notiz zu einem Nick im gerade offenen Netz.</summary>
    public static Func<string, string> FindNote { get; set; } = _ => "";

    public static string Note(string nick) => FindNote(nick);

    public static double UserOpacity(bool isAway) => isAway ? 0.5 : 1;

    /// <summary>Konto und Abwesenheit, sonst kein Hinweis.</summary>
    public static string? UserTip(ChannelUser user)
    {
        var parts = new List<string>();
        if (user.Account is { } account) parts.Add(T("Angemeldet als {0}", account));
        if (user.IsAway) parts.Add(T("Abwesend"));
        return parts.Count > 0 ? string.Join('\n', parts) : null;
    }

    public static Visibility HasNote(string nick) => Show(Note(nick).Length > 0);

    public static string BadgeText(int unread) => unread > 99 ? "99+" : unread.ToString();

    public static Brush BadgeBrush(bool mention) => mention ? Alert : Neutral;

    // ---- Übertragungen ----

    public static string TransferTitle(DccTransfer t) => t.IsChat
        ? t.IsIncoming ? T("{0} möchte einen Direktchat", t.Nick) : T("Direktchat mit {0}", t.Nick)
        : $"{t.FileName} ({Size(t.Size)}) {(t.IsIncoming ? "von" : "an")} {t.Nick}";

    public static string TransferStatus(DccTransfer t, DccState state, long position, string status) => state switch
    {
        DccState.Offered when t.IsChat => T("Die Gegenseite erfährt beim Annehmen deine IP-Adresse."),
        DccState.Offered when IsProgram(t.FileName) => T("Vorsicht, das ist ein Programm. Nimm es nur von Leuten an, denen du vertraust."),
        DccState.Offered => T("Die Gegenseite erfährt beim Annehmen deine IP-Adresse."),
        DccState.Running when !t.IsChat => T("{0} von {1}", Size(position), Size(t.Size)),
        _ => status,
    };

    public static double Percent(long position, long size) => size > 0 ? 100.0 * position / size : 0;

    public static Visibility ShowProgress(DccTransfer t, DccState state) => state == DccState.Running && !t.IsChat ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowAccept(DccState state) => state == DccState.Offered ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowFolder(DccTransfer t, DccState state) =>
        state == DccState.Done && t is { IsIncoming: true, IsChat: false } ? Visibility.Visible : Visibility.Collapsed;

    public static string CancelText(DccState state) => state switch
    {
        DccState.Offered => T("Ablehnen"),
        DccState.Waiting or DccState.Running => T("Abbrechen"),
        _ => T("Ausblenden"),
    };

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => T("{0} Byte", bytes),
        < 1024 * 1024 => $"{bytes / 1024.0:F0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:F1} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:F2} GB",
    };

    private static bool IsProgram(string name) => Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".msi" or ".msix" or ".bat" or ".cmd" or ".com" or ".scr" or ".pif"
        or ".ps1" or ".vbs" or ".vbe" or ".js" or ".jse" or ".wsf" or ".hta" or ".lnk" or ".reg" or ".jar" or ".sh" or ".run" or ".desktop" or ".appimage" or ".deb" or ".rpm" or ".iso" or ".img";

    /// <summary>Lässt den Nutzer eine Datei auswählen. Auf manchen Linux-Desktops fehlt der Dialog, dann gibt es eine Ausnahme.</summary>
    /// <param name="types">Endungen mit Punkt oder * für alle.</param>
    public static async Task<string?> PickFileAsync(params string[] types)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { CommitButtonText = T("Öffnen") };
        foreach (var type in types) picker.FileTypeFilter.Add(type);
        if (Application.Current is App { MainWindow: { } main }) WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(main));
        return (await picker.PickSingleFileAsync())?.Path;
    }

    /// <summary>Öffnet einen Ordner im Dateimanager und legt ihn bei Bedarf an.</summary>
    public static bool OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }
}
