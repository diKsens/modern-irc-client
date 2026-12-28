using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace IrcClient;

/// <summary>Was eine Chat-Ansicht vom Hauptfenster braucht.</summary>
public interface IChatHost
{
    AppSettings Settings { get; }
    SavedLines Bookmarks { get; }
    UploadServers UploadServers { get; }
    IReadOnlyList<Conversation> Conversations { get; }
    bool IsDialogOpen { get; }
    Task ShowDialogAsync(ContentDialog dialog, XamlRoot root);
    void ShowNeighbour(ChatView view, int step);
    /// <summary>Der Nutzer hat diesen Chat vor sich.</summary>
    void Seen(Conversation conversation);
    void ManageChannel(Conversation channel);
}

/// <summary>Ein Chat mit Kopfzeile, Verlauf und Eingabefeld. Mehrere davon stehen nebeneinander oder in eigenen Fenstern.</summary>
public sealed partial class ChatView : UserControl
{
    private const int LinesWithoutAsking = 5;

    private readonly InputHistory _history = new();

    /// <summary>Angefangenes im Eingabefeld, das beim Chat bleibt, auch wenn ihn eine andere Ansicht zeigt.</summary>
    private sealed record Draft(string Text, int Caret, ChatLine? ReplyTo);
    private static readonly ConditionalWeakTable<Conversation, Draft> Drafts = [];
    private Conversation? _current;
    private bool _followEnd = true;
    private double _lastOffset;
    /// <summary>So nah am Anfang wird Älteres geholt.</summary>
    private const double LoadOlderAt = 200;
    private bool _blockLineBreak;
    private ChatLine? _hovered; // Zeile, zu der die Aktionen gehören.
    private ChatLine? _replyTo;
    private SuggestionList? _suggestions;
    private bool _pickedSuggestion; // Mit den Pfeiltasten gewählt, dann übernimmt Enter immer.
    private string? _quietText; // Vom Client gesetzter Text, zu dem es keine Vorschläge gibt.

    public ChatView()
    {
        InitializeComponent();
        EmojiView.Picked += OnEmojiPicked;
        ReactionView.Picked += OnReactionPicked;
        ReactionBar.Clicked += React;
        FormatMenu.Opening += (_, _) => FormatMenu.Items[^2].IsEnabled = CanShare;
        GotFocus += (_, _) => Focused?.Invoke(this);
        // Auch wenn der ScrollViewer das Rad schon für sich verbucht hat.
        ChatArea.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnChatWheel), true);
        // Auch ein Klick auf freie Fläche wählt die Ansicht aus.
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Focused?.Invoke(this)), handledEventsToo: true);
    }

    /// <summary>Der Nutzer arbeitet jetzt in dieser Ansicht.</summary>
    public event Action<ChatView>? Focused;

    /// <summary>Muss vor der ersten Nutzung gesetzt sein.</summary>
    public IChatHost Host { get; set; } = null!;
    public Conversation? Conversation => _current;
    /// <summary>Ob das Fenster mit dieser Ansicht im Vordergrund ist.</summary>
    public bool IsWindowActive
    {
        get;
        set
        {
            field = value;
            if (value && _current is not null) Host?.Seen(_current);
        }
    } = true;

    /// <summary>Knöpfe vor und nach dem Titel.</summary>
    public object? HeaderStart { get => StartPresenter.Content; set => StartPresenter.Content = value; }
    public object? HeaderEnd { get => EndPresenter.Content; set => EndPresenter.Content = value; }
    /// <summary>Platz zwischen Verlauf und Eingabefeld.</summary>
    public object? Extra { get => ExtraPresenter.Content; set => ExtraPresenter.Content = value; }

    /// <summary>Trennlinie zur Ansicht links daneben.</summary>
    public bool HasDivider { set => Layout.BorderThickness = new(value ? 1 : 0, 0, 0, 0); }

    internal ScrollViewer Scroller => ChatScroller;
    internal ItemsRepeater List => ChatList;

    /// <summary>Nimmt die Ansicht außer Betrieb, sonst hielten sie statische Ereignisse am Leben.</summary>
    public void Close()
    {
        Show(null);
        ReactionBar.Clicked -= React;
    }

    public void FocusInput() => InputBox.Focus(FocusState.Programmatic);

    /// <summary>Hebt die Ansicht hervor, in der gerade gearbeitet wird.</summary>
    public void SetEmphasis(bool active) => TitlePanel.Opacity = active ? 1 : 0.55;

    public void Show(Conversation? conversation)
    {
        if (conversation == _current) return;
        if (_current is not null)
        {
            _current.PropertyChanged -= OnCurrentChanged;
            _current.Session.PropertyChanged -= OnCurrentChanged;
            _current.IsVisible = false;
            _current.ClearUnreadMarker();
            Drafts.AddOrUpdate(_current, new(InputBox.Text, InputBox.SelectionStart, _replyTo));
        }
        _current = conversation;
        RestoreDraft();
        HideActions();

        _followEnd = true;
        _lastOffset = 0;
        ChatList.ItemsSource = conversation?.Lines;
        InputBox.IsEnabled = conversation is not null;
        if (conversation is not null)
        {
            conversation.PropertyChanged += OnCurrentChanged;
            conversation.Session.PropertyChanged += OnCurrentChanged;
            conversation.IsVisible = true;
            conversation.MarkRead();
            if (IsWindowActive) Host.Seen(conversation);
        }
        UpdateHeader();
        UpdateTyping();
        DispatcherQueue.TryEnqueue(ScrollToEnd);
    }

    /// <summary>Jeder Chat hat sein eigenes Eingabefeld, sonst ginge Angefangenes leicht an den falschen.</summary>
    private void RestoreDraft()
    {
        var draft = _current is not null && Drafts.TryGetValue(_current, out var kept) ? kept : null;
        _history.Leave();
        HideSuggestions();
        if (InputBox.Text != (draft?.Text ?? "")) SetInput(draft?.Text ?? "");
        InputBox.SelectionStart = draft?.Caret ?? 0;
        SetReply(draft?.ReplyTo);
    }

    /// <summary>Baut sichtbare Zeilen neu auf, nachdem sich Ansicht oder Vorschau geändert haben.</summary>
    public void Rebuild()
    {
        ChatList.ItemsSource = null;
        ChatList.ItemTemplate = (DataTemplate)Resources[Host.Settings.CompactChat ? "CompactRow" : "ModernRow"];
        ChatList.ItemsSource = _current?.Lines;
    }

    /// <summary>Scrollt zu einer Zeile des gezeigten Chats und lässt sie aufblinken.</summary>
    public void Reveal(ChatLine line) => DispatcherQueue.TryEnqueue(() =>
    {
        var index = _current?.Lines.IndexOf(line) ?? -1;
        if (index < 0) return;
        _followEnd = false;
        var row = ChatList.GetOrCreateElement(index);
        ChatList.UpdateLayout();
        row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.4, AnimationDesired = false });
        Flash(row);
    });

    private void OnCurrentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Conversation.Typing)) UpdateTyping();
        else UpdateHeader();
    }

    private void UpdateTyping()
    {
        var nicks = _current?.Typing ?? [];
        TypingText.Visibility = Ui.Show(nicks.Count > 0);
        TypingText.Text = nicks.Count switch
        {
            0 => "",
            1 => T("{0} schreibt …", nicks[0]),
            <= 3 => T("{0} schreiben …", string.Join(", ", nicks)),
            _ => T("Mehrere schreiben …"),
        };
    }

    private void UpdateSecurity()
    {
        var state = _current is { Kind: ConversationKind.Query } ? _current.Encryption : EncryptionState.Off;
        EncryptButton.Visibility = Ui.Show(_current is { Kind: ConversationKind.Query } && state == EncryptionState.Off);
        SecurePane.Visibility = Ui.Show(state != EncryptionState.Off);
        if (state == EncryptionState.Off) return;

        var name = _current!.Name;
        var (glyph, text, yes, no) = state switch
        {
            EncryptionState.Checking => ("\uE785", T("Prüfe, ob {0} diesen Client nutzt …", name), "", T("Abbrechen")),
            EncryptionState.Offered => ("\uE785", T("Warte, bis {0} der Verschlüsselung zustimmt. Solange wird nichts gesendet.", name), "", T("Abbrechen")),
            EncryptionState.Confirming => ("\uE785", T("Verschlüsselung wird aufgebaut …"), "", T("Abbrechen")),
            EncryptionState.Incoming => ("\uE785", _current.IsGuarded ? T("{0} fragt die Verschlüsselung neu an. Bis du entscheidest, wird nichts gesendet.", name) : T("{0} möchte verschlüsselt schreiben.", name), T("Annehmen"), T("Ablehnen")),
            EncryptionState.Ended => ("\uE7BA", T("Nicht mehr verschlüsselt. Es wird nichts gesendet, bis du entscheidest."), T("Neu verschlüsseln"), T("Unverschlüsselt weiter")),
            _ when _current.Trust == KeyTrust.Changed => ("\uE7BA", T("Achtung: Der Schlüssel von {0} hat sich geändert. Prüfe zuerst, ob das wirklich {1} ist.", name, name), T("Prüfen"), T("Beenden")),
            _ when _current.Trust == KeyTrust.Verified => ("\uE72E", T("Verschlüsselt, {0} ist überprüft.", name), T("Nummer zeigen"), T("Beenden")),
            _ => ("\uE72E", T("Verschlüsselt. Ob das wirklich {0} ist, hast du noch nicht überprüft.", name), T("Überprüfen"), T("Beenden")),
        };
        SecureIcon.Glyph = glyph;
        SecureText.Text = text;
        SecureYes.Content = yes;
        SecureYes.Visibility = Ui.Show(yes.Length > 0);
        SecureNo.Content = no;
    }

    private async void OnEncryptClick(object sender, RoutedEventArgs e)
    {
        if (_current is not { } current) return;
        InputBox.Focus(FocusState.Programmatic);
        await current.Session.StartEncryptionAsync(current);
    }

    private async void OnSecureYes(object sender, RoutedEventArgs e)
    {
        if (_current is not { } current) return;
        switch (current.Encryption)
        {
            case EncryptionState.Incoming: await current.Session.AcceptEncryptionAsync(current); break;
            case EncryptionState.Ended: await current.Session.StartEncryptionAsync(current); break;
            case EncryptionState.On:
                var number = current.Session.SafetyNumber(current);
                var dialog = new SafetyDialog(current.Name, number, current.Trust);
                await Host.ShowDialogAsync(dialog, XamlRoot!);
                // Während der Dialog offen war, kann eine andere Verbindung entstanden sein.
                if (dialog.IsVerified is { } verified && current.Session.SafetyNumber(current) == number) current.Session.TrustKey(current, verified);
                break;
        }
        InputBox.Focus(FocusState.Programmatic);
    }

    private void OnManageClick(object sender, RoutedEventArgs e)
    {
        if (_current is { } current) Host.ManageChannel(current);
    }

    private async void OnSecureNo(object sender, RoutedEventArgs e)
    {
        if (_current is not { } current) return;
        await current.Session.StopEncryptionAsync(current);
        InputBox.Focus(FocusState.Programmatic);
    }

    public void UpdateHeader()
    {
        UpdateShareButton();
        UpdateSecurity();
        ManageButton.Visibility = Ui.Show(_current is { Kind: ConversationKind.Channel, IsJoined: true });
        if (_current is not null && _replyTo is { } reply && !_current.MayQuote(reply)) SetReply(null);
        InputBox.PlaceholderText = _current is null or { Kind: ConversationKind.Status } ? T("Befehl, z. B. /join #channel") : T("Nachricht an {0}", _current.Name.TrimStart('='));
        if (_current is not { } current)
        {
            TitleText.Text = "";
            ChatText.SetTopic(TopicText, "");
            return;
        }

        var modes = current.Modes.Length > 1 ? $"  [{current.Modes}]" : "";
        TitleText.Text = $"{current.Name}{modes}";
        ChatText.SetTopic(TopicText, current.Kind == ConversationKind.Channel && current.IsJoined ? current.Topic : current.Session.State switch
        {
            _ when current.Kind == ConversationKind.DccChat => T("Direktchat ohne Server, nicht verschlüsselt"),
            SessionState.Connected when current.Kind == ConversationKind.Channel => T("Nicht im Channel"),
            _ when current.Kind == ConversationKind.Query && Ui.Note(current.Name) is { Length: > 0 } note => T("Notiz: {0}", note.ReplaceLineEndings(" ")),
            SessionState.Connected => T("Verbunden als {0}", current.Session.Nick),
            SessionState.Connecting => T("Verbinde …"),
            _ => T("Nicht verbunden"),
        });
    }

    private void ShowActions(object sender)
    {
        if (ReactionFlyout.IsOpen || RetractFlyout.IsOpen) return; // Die Auswahl gehört zur bisherigen Zeile.
        if (sender is not FrameworkElement { DataContext: ChatLine line } row || !Embedded.CanAnswer(line)
            || _current is null or { Kind: ConversationKind.Status })
        {
            HideActions();
            return;
        }
        _hovered = line;
        ReactButton.Visibility = Ui.Show(_current.Session.CanReact(_current, line));
        ReplyButton.Visibility = Ui.Show(Host.Settings.ShowReplies && _current.MayQuote(line));
        RetractButton.Visibility = Ui.Show(_current.Session.CanRetract(_current, line));
        UpdateBookmarkIcon();
        var top = row.TransformToVisual(ChatArea).TransformPoint(new()).Y;
        ActionsPane.Margin = new(0, Math.Clamp(top - 14, 0, Math.Max(0, ChatArea.ActualHeight - 40)), 18, 0);
        ActionsPane.Visibility = Visibility.Visible;
    }

    private async void OnRetractClick(object sender, RoutedEventArgs e)
    {
        var line = _hovered;
        RetractFlyout.Hide();
        if (_current is { } current && line is not null) await current.Session.RetractAsync(current, line);
    }

    private void HideActions()
    {
        if (ReactionFlyout.IsOpen || RetractFlyout.IsOpen) return;
        _hovered = null;
        ActionsPane.Visibility = Visibility.Collapsed;
    }

    private void OnChatAreaExited(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(ChatArea).Position;
        if (point.X <= 0 || point.Y <= 0 || point.X >= ChatArea.ActualWidth || point.Y >= ChatArea.ActualHeight) HideActions();
    }

    private void UpdateBookmarkIcon() =>
        BookmarkIcon.Glyph = _current is { } current && _hovered is { } line && Host.Bookmarks.Items.Contains(SavedLine.From(current, line)) ? "\uE735" : "\uE734";

    private async void OnBookmarkClick(object sender, RoutedEventArgs e)
    {
        if (_current is not { } current || _hovered is not { } line) return;
        var saved = SavedLine.From(current, line);
        if (line.IsEncrypted && !Host.Settings.LogEncrypted && !Host.Bookmarks.Items.Contains(saved) && !await ConfirmBookmarkAsync()) return;
        if ((Host.Bookmarks.Items.Contains(saved) ? Host.Bookmarks.Remove(saved) : Host.Bookmarks.Add(saved)) is { } error) current.AddError(T("Das Lesezeichen wurde nicht gespeichert: {0}", error));
        UpdateBookmarkIcon();
    }

    private async Task<bool> ConfirmBookmarkAsync()
    {
        if (Host.IsDialogOpen) return false;
        var confirmed = false;
        var dialog = new ContentDialog
        {
            Title = T("Verschlüsselte Nachricht merken?"), PrimaryButtonText = T("Merken"), CloseButtonText = T("Abbrechen"), DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock { Text = T("Das Lesezeichen liegt lesbar auf deinem Rechner und kommt auch in Sicherungen."), TextWrapping = TextWrapping.Wrap },
        };
        dialog.PrimaryButtonClick += (_, _) => confirmed = true;
        await Host.ShowDialogAsync(dialog, XamlRoot!);
        return confirmed;
    }

    private void OnLineTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ChatLine line }) line.ToggleDetails();
    }

    private void OnReplyClick(object sender, RoutedEventArgs e)
    {
        if (_hovered is not { } line) return;
        SetReply(line);
        InputBox.Focus(FocusState.Programmatic);
    }

    private void SetReply(ChatLine? line)
    {
        _replyTo = line;
        ReplyPane.Visibility = Ui.Show(line is not null);
        if (line is not null) ReplyLabel.Text = T("Antwort an {0}: {1}", line.Nick, IrcText.Strip(line.Body));
    }

    private void OnCancelReply(object sender, RoutedEventArgs e)
    {
        SetReply(null);
        InputBox.Focus(FocusState.Programmatic);
    }

    private void OnReplyTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ChatLine { Reply: { } reply } line } && _current?.FindQuoted(reply.Nick, reply.Quote, line) is { } original) Reveal(original);
    }

    private void OnReactionOpened(object? sender, object e) => ReactionView.Prepare(Host.Settings.RecentEmojis);

    private void OnReactionPicked(Emoji emoji)
    {
        var line = _hovered;
        ReactionFlyout.Hide();
        if (line is null) return;
        Remember(emoji);
        React(line, emoji.Text);
        InputBox.Focus(FocusState.Programmatic);
        BlockLineBreak();
    }

    private async void React(ChatLine line, string emoji)
    {
        if (_current is { } current && current.Lines.Contains(line)) await current.Session.ReactAsync(current, line, emoji);
    }

    private static void Flash(UIElement row)
    {
        var animation = new DoubleAnimation { From = 0.2, To = 1, Duration = TimeSpan.FromMilliseconds(350), RepeatBehavior = new RepeatBehavior(3) };
        Storyboard.SetTarget(animation, row);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var story = new Storyboard { Children = { animation } };
        story.Completed += (_, _) => story.Stop(); // Die Zeile wird später für andere Nachrichten wiederverwendet.
        story.Begin();
    }

    // Bei Folgenachrichten erscheint die Uhrzeit erst unter der Maus.
    private void OnRowEntered(object sender, PointerRoutedEventArgs e)
    {
        ShowRowTime(sender, 0.55);
        ShowActions(sender);
    }

    private void OnCompactRowEntered(object sender, PointerRoutedEventArgs e) => ShowActions(sender);

    private void OnRowExited(object sender, PointerRoutedEventArgs e) => ShowRowTime(sender, 0);

    private static void ShowRowTime(object sender, double opacity)
    {
        if (sender is Grid { DataContext: ChatLine line } row && Ui.IsMessage(line)) row.Children[0].Opacity = opacity;
    }

    // Nur mitscrollen, solange der Nutzer unten ist. Die Höhe ungesehener Zeilen ist geschätzt und ändert
    // sich beim Scrollen, deshalb zählt die Richtung und nicht nur der Abstand zum Ende.
    private void OnChatViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        var offset = ChatScroller.VerticalOffset;
        if (offset != _lastOffset) HideActions(); // Die Zeile unter der Maus ist jetzt eine andere.
        if (ChatScroller.ScrollableHeight - offset <= 1) _followEnd = true;
        else if (offset < _lastOffset) _followEnd = false;
        if (offset < _lastOffset && offset <= LoadOlderAt) LoadOlder();
        _lastOffset = offset;
    }

    /// <summary>Ein kurzer Verlauf lässt sich nicht scrollen, dann zählt das Mausrad.</summary>
    private void OnChatWheel(object sender, PointerRoutedEventArgs e)
    {
        if (ChatScroller.VerticalOffset <= LoadOlderAt && e.GetCurrentPoint(ChatScroller).Properties.MouseWheelDelta > 0) LoadOlder();
    }

    /// <summary>Holt Älteres aus dem Archiv des Bouncers, die gezeigte Zeile bleibt dabei stehen.</summary>
    private async void LoadOlder()
    {
        if (_current is not { } current || !current.Session.HasOlder(current)) return;
        var top = current.Lines.FirstOrDefault();
        var added = await current.Session.LoadOlderAsync(current);
        if (added == 0 || top is null || _current != current) return;
        var index = current.Lines.IndexOf(top);
        if (index < 0) return;
        _followEnd = false;
        var row = ChatList.GetOrCreateElement(index);
        ChatList.UpdateLayout();
        row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
    }

    private void OnChatSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_followEnd) ScrollToEnd();
    }

    private void ScrollToEnd() => ChatScroller.ChangeView(null, ChatScroller.ScrollableHeight, null, true);

    private async void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_current is not { } current) return;
        var control = Ui.IsDown(VirtualKey.Control);

        if (e.Key != VirtualKey.Tab) _history.ResetCompletion();
        if (e.Key == VirtualKey.Enter && !Ui.IsDown(VirtualKey.Shift)) BlockLineBreak();
        if (HandleSuggestionKey(e.Key))
        {
            e.Handled = true;
            return;
        }
        if (!Ui.IsModifier(e.Key) && await RunShortcutAsync(e, current)) return;
        switch (e.Key)
        {
            case VirtualKey.Enter when Ui.IsDown(VirtualKey.Shift): break; // Fügt einen Zeilenumbruch ein.
            case VirtualKey.Enter:
                e.Handled = true;
                var text = IrcText.FromInput(InputBox.Text);
                if (string.IsNullOrWhiteSpace(text)) break;
                var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length;
                if (lines > LinesWithoutAsking)
                {
                    var choice = await ConfirmLinesAsync(lines, current, CanShare && !text.StartsWith('/'));
                    if (choice == LinesChoice.Share) await ShareTextAsync();
                    if (choice != LinesChoice.Send) break;
                    if (_current != current) break; // Der Text steht noch bei seinem Chat.
                }
                InputBox.Text = "";
                _history.Add(text);
                _followEnd = true;
                var replyTo = _replyTo;
                var message = text;
                if (replyTo is not null && current.MayQuote(replyTo) && (!text.StartsWith('/') || text.StartsWith("//")))
                {
                    message = Embedded.FormatReply(replyTo, (text.StartsWith("//") ? text[1..] : text).TrimStart());
                    SetReply(null);
                }
                if (await current.Session.ExecuteAsync(current, message)) break;
                // Nicht gesendet: Der Text geht an seinen Chat zurück, auch wenn inzwischen ein anderer offen ist.
                if (_current != current)
                {
                    if (!Drafts.TryGetValue(current, out var kept) || kept.Text.Length == 0)
                        Drafts.AddOrUpdate(current, new(IrcText.ToInput(text), text.Length, message != text ? replyTo : null));
                }
                else if (InputBox.Text.Length == 0)
                {
                    SetInput(text);
                    if (message != text) SetReply(replyTo);
                }
                break;
            case VirtualKey.Tab:
                e.Handled = true;
                var recent = current.Lines.Reverse().Where(l => l.Nick.Length > 0).Take(200).Select(l => l.Nick);
                var (completed, caret) = _history.Complete(InputBox.Text, InputBox.SelectionStart, recent.Concat(current.Users.Select(u => u.Nick)),
                    Host.Conversations.Where(c => c.Kind == ConversationKind.Channel).Select(c => c.Name));
                InputBox.Text = completed;
                InputBox.SelectionStart = caret;
                break;
            // In mehrzeiligem Text bewegen die Pfeile erst die Einfügemarke.
            case VirtualKey.Up when !Ui.IsDown(VirtualKey.Menu) && InputBox.Text.AsSpan(0, InputBox.SelectionStart).IndexOfAny('\r', '\n') < 0:
                e.Handled = true;
                SetInput(_history.Previous(IrcText.FromInput(InputBox.Text)));
                break;
            case VirtualKey.Down when !Ui.IsDown(VirtualKey.Menu) && InputBox.Text.AsSpan(InputBox.SelectionStart).IndexOfAny('\r', '\n') < 0:
                e.Handled = true;
                SetInput(_history.Next());
                break;
            case >= VirtualKey.F1 and <= VirtualKey.F12 when current.Session.Script.FindAlias(e.Key.ToString()) is not null:
                e.Handled = true;
                await current.Session.ExecuteAsync(current, $"/{e.Key}");
                break;
            case VirtualKey.Escape when _replyTo is not null: e.Handled = true; SetReply(null); break;
            case VirtualKey.V when control && CanShare && ClipboardImage.IsAvailable(): e.Handled = true; await ShareClipboardAsync(current); break;
        }
    }

    /// <summary>Eigene und eingestellte Kürzel, die im Eingabefeld wirken.</summary>
    /// <returns>Die Taste ist damit erledigt.</returns>
    private async Task<bool> RunShortcutAsync(KeyRoutedEventArgs e, Conversation current)
    {
        var keys = Host.Settings.Keys;
        var chord = Ui.Chord(e.Key);
        if (keys.FindCommand(chord) is { } command)
        {
            e.Handled = true;
            await current.Session.ExecuteAsync(current, command);
            return true;
        }
        if (keys.FindAction(chord) is not { Scope: ShortcutScope.Chat } action) return false;
        e.Handled = true;
        switch (action.Id)
        {
            case KeyBindings.PreviousChat: Host.ShowNeighbour(this, -1); break;
            case KeyBindings.NextChat: Host.ShowNeighbour(this, 1); break;
            case KeyBindings.Emoji: EmojiFlyout.ShowAt(EmojiButton); break;
            case KeyBindings.ShareText when CanShare: await ShareTextAsync(); break;
            case KeyBindings.Bold: Insert(IrcText.Bold.ToString()); break;
            case KeyBindings.Italic: Insert(IrcText.Italic.ToString()); break;
            case KeyBindings.Underline: Insert(IrcText.Underline.ToString()); break;
            case KeyBindings.Color: Insert(IrcText.Color.ToString()); break;
            case KeyBindings.EndFormat: Insert(IrcText.Reset.ToString()); break;
        }
        return true;
    }

    private enum LinesChoice { Cancel, Send, Share }

    private async Task<LinesChoice> ConfirmLinesAsync(int lines, Conversation target, bool mayShare)
    {
        if (Host.IsDialogOpen) return LinesChoice.Cancel;
        var choice = LinesChoice.Cancel;
        var dialog = new ContentDialog
        {
            Title = T("{0} Zeilen an {1} senden?", lines, target.Name), PrimaryButtonText = T("Senden"), CloseButtonText = T("Abbrechen"), DefaultButton = ContentDialogButton.Primary,
            Content = new TextBlock { Text = T("Jede Zeile wird eine eigene Nachricht. In vielen Channels gilt das als Spam."), TextWrapping = TextWrapping.Wrap },
        };
        if (mayShare) dialog.SecondaryButtonText = T("Als Link …");
        dialog.PrimaryButtonClick += (_, _) => choice = LinesChoice.Send;
        dialog.SecondaryButtonClick += (_, _) => choice = LinesChoice.Share;
        await Host.ShowDialogAsync(dialog, XamlRoot!);
        InputBox.Focus(FocusState.Programmatic);
        return _current == target ? choice : LinesChoice.Cancel;
    }

    // Uno fügt den Umbruch auch dann ein, wenn Enter schon verarbeitet ist.
    private void BlockLineBreak()
    {
        _blockLineBreak = true;
        DispatcherQueue.TryEnqueue(() => _blockLineBreak = false);
    }

    private void OnBeforeInputChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs e)
    {
        if (!_blockLineBreak || e.NewText.Length != sender.Text.Length - sender.SelectionLength + 1) return;
        e.Cancel = e.NewText.Count(c => c is '\r' or '\n') > sender.Text.Count(c => c is '\r' or '\n');
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e)
    {
        // Eingefügte Steuerzeichen werden zu Symbolen. Die Änderung meldet sich dann ein zweites Mal.
        var shown = IrcText.ToInput(InputBox.Text);
        if (shown != InputBox.Text)
        {
            var position = InputBox.SelectionStart;
            InputBox.Text = shown;
            InputBox.SelectionStart = position;
            return;
        }
        UpdateFormatPreview();
        var quiet = InputBox.Text == _quietText;
        _quietText = null;
        // Ein vom Client gesetzter Text, etwa der Entwurf beim Chatwechsel, ist kein Tippen.
        if (!quiet && InputBox.FocusState != FocusState.Unfocused && _current is { } typed) typed.Session.NotifyTyping(typed, InputBox.Text);
        _suggestions = quiet || !Host.Settings.Suggestions || _current is not { } current ? null : SuggestionList.For(InputBox.Text, InputBox.SelectionStart,
            () => current.Lines.Reverse().Where(l => l.Nick.Length > 0 && l.Kind is LineKind.Message or LineKind.Action).Take(200).Select(l => l.Nick)
                .Where(n => current.Kind != ConversationKind.Channel || current.Users.Any(u => u.Nick == n)).Concat(current.Users.Select(u => u.Nick))
                .Where(n => !current.Session.Features.Same(n, current.Session.Nick)),
            () => Host.Conversations.Where(c => c.Kind == ConversationKind.Channel && c.Session == current.Session).Select(c => c.Name),
            () => current.Session.Script.AliasNames);
        _pickedSuggestion = false;
        SuggestionsPane.Visibility = Ui.Show(_suggestions is not null);
        SuggestionsView.ItemsSource = _suggestions?.Items;
        SuggestionsView.UpdateLayout(); // Sonst bekommt der erste Eintrag beim Auswählen nicht die passende Textfarbe.
        SuggestionsView.SelectedIndex = _suggestions is null ? -1 : 0;
    }

    private bool HandleSuggestionKey(VirtualKey key)
    {
        if (_suggestions is not { } list || Ui.IsDown(VirtualKey.Shift) || Ui.IsDown(VirtualKey.Control) || Ui.IsDown(VirtualKey.Menu)) return false;
        switch (key)
        {
            case VirtualKey.Up or VirtualKey.Down:
                var step = key == VirtualKey.Up ? -1 : 1;
                SuggestionsView.SelectedIndex = (SuggestionsView.SelectedIndex + step + list.Items.Count) % list.Items.Count;
                _pickedSuggestion = true;
                return true;
            case VirtualKey.Tab:
            case VirtualKey.Enter when list.AcceptsEnter || _pickedSuggestion:
                Accept(list.Items[Math.Max(0, SuggestionsView.SelectedIndex)]);
                return true;
            case VirtualKey.Escape:
                HideSuggestions();
                return true;
            default: return false;
        }
    }

    private void OnSuggestionClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Suggestion item) Accept(item);
    }

    private void Accept(Suggestion item)
    {
        if (_suggestions is not { } list) return;
        var (text, caret) = list.Apply(InputBox.Text, item);
        HideSuggestions();
        _quietText = text;
        InputBox.Text = text;
        InputBox.SelectionStart = caret;
        InputBox.Focus(FocusState.Programmatic);
    }

    private void HideSuggestions()
    {
        _suggestions = null;
        SuggestionsPane.Visibility = Visibility.Collapsed;
    }

    private void OnEmojiOpened(object? sender, object e) => EmojiView.Prepare(Host.Settings.RecentEmojis);

    private void OnEmojiPicked(Emoji emoji)
    {
        EmojiFlyout.Hide();
        if (!InputBox.IsEnabled) return;
        Insert(emoji.Text);
        BlockLineBreak(); // Enter in der Emoji-Suche landet sonst noch im Eingabefeld.
        Remember(emoji);
    }

    private void Remember(Emoji emoji)
    {
        Host.Settings.RecentEmojis = [emoji.Text, .. Host.Settings.RecentEmojis.Where(r => r != emoji.Text).Take(39)];
        Host.Settings.Save();
    }

    /// <summary>Zeigt über dem Feld, wie die Nachricht mit Fett, Farbe usw. ankommt.</summary>
    private void UpdateFormatPreview()
    {
        var raw = IrcText.FromInput(InputBox.Text);
        // Befehle und mehrere Zeilen erscheinen nicht so im Chat, wie sie dastehen.
        var show = !raw.Contains('\r') && !raw.Contains('\n') && !raw.StartsWith('/') && IrcText.Strip(raw) is var plain && plain != raw && plain.Length > 0;
        ChatText.SetTopic(FormatPreview, show ? raw : "");
        FormatPreviewPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetInput(string text)
    {
        HideSuggestions();
        _quietText = IrcText.ToInput(text);
        InputBox.Text = _quietText;
        InputBox.SelectionStart = text.Length;
    }

    private void Insert(string text)
    {
        text = IrcText.ToInput(text);
        var caret = InputBox.SelectionStart;
        InputBox.Text = InputBox.Text.Remove(caret, InputBox.SelectionLength).Insert(caret, text);
        InputBox.SelectionStart = caret + text.Length;
        InputBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Menüpunkte zeigen die eingestellten Kürzel, deshalb nach jeder Änderung neu.</summary>
    public void ApplyShortcuts() => BuildFormatMenu();

    private void BuildFormatMenu()
    {
        var keys = Host.Settings.Keys;
        FormatMenu.Items.Clear();
        Ui.AddItem(FormatMenu, keys.Hint(T("Fett"), KeyBindings.Bold), () => Insert(IrcText.Bold.ToString()));
        Ui.AddItem(FormatMenu, keys.Hint(T("Kursiv"), KeyBindings.Italic), () => Insert(IrcText.Italic.ToString()));
        Ui.AddItem(FormatMenu, keys.Hint(T("Unterstrichen"), KeyBindings.Underline), () => Insert(IrcText.Underline.ToString()));
        Ui.AddItem(FormatMenu, keys.Hint(T("Format beenden"), KeyBindings.EndFormat), () => Insert(IrcText.Reset.ToString()));
        var colors = new MenuFlyoutSubItem { Text = keys.Hint(T("Farbe"), KeyBindings.Color) };
        string[] names = [T("Weiß"), T("Schwarz"), T("Dunkelblau"), T("Grün"), T("Rot"), T("Braun"), T("Lila"), T("Orange"), T("Gelb"), T("Hellgrün"), T("Türkis"), T("Cyan"), T("Blau"), T("Pink"), T("Grau"), T("Hellgrau")];
        for (var i = 0; i < names.Length; i++)
        {
            var code = $"{IrcText.Color}{i:00}";
            var item = new MenuFlyoutItem { Text = $"{i:00} {names[i]}" };
            item.Click += (_, _) => Insert(code);
            colors.Items.Add(item);
        }
        FormatMenu.Items.Add(colors);
        Ui.AddItem(FormatMenu, T("Text als Link teilen …"), async () => await ShareTextAsync());
        Ui.AddItem(FormatMenu, T("Meine Uploads …"), async () =>
        {
            if (!Host.IsDialogOpen) await Host.ShowDialogAsync(new MyUploadsDialog(Host.UploadServers), XamlRoot!);
        });
        // Im Statusfenster oder abgeschaltet gibt es nichts zu teilen.
    }
}
