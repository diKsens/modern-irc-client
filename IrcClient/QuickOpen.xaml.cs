using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace IrcClient;

/// <param name="Run">Aktion beim Auswählen, null für Zeilen, die nur zum Lesen da sind.</param>
public sealed record QuickItem(string Glyph, string Title, string Detail, Action? Run, bool Wraps = false, SavedLine? Saved = null)
{
    public Windows.UI.Text.FontWeight Weight => Saved is { Unread: > 0 } ? FontWeights.SemiBold : FontWeights.Normal;

    public TextWrapping Wrapping => Wraps ? TextWrapping.Wrap : TextWrapping.NoWrap;
}

public enum QuickMode { Jump, History, Inbox, Bookmarks }

/// <summary>Strg+K springt zu Chats, Nutzern und Befehlen, Strg+F durchsucht den Verlauf. Zeigt auch Posteingang und Lesezeichen.</summary>
public sealed partial class QuickOpen : UserControl
{
    private const int MaxHits = 100;

    private CancellationTokenSource? _search;
    private List<QuickItem>? _hits; // Trefferliste, solange der Zusammenhang eines Treffers zu sehen ist.
    private int _hitIndex;
    private string _hitHint = "";
    private QuickMode _mode;
    private bool _direct; // Ohne Trefferliste geöffnet, Esc schließt dann.

    public QuickOpen()
    {
        InitializeComponent();
        DialogSize.Follow(this, Panel);
    }

    public event Action? Closed;

    /// <summary>Liefert die Einträge für den Schnellzugriff.</summary>
    public Func<string, IEnumerable<QuickItem>> Find { get; set; } = _ => [];
    public Func<string, int, CancellationToken, Task<List<HistoryHit>>> Search { get; set; } = (_, _, _) => Task.FromResult(new List<HistoryHit>());
    /// <summary>Liefert den Posteingang oder die Lesezeichen.</summary>
    public Func<QuickMode, SavedLines> Saved { get; set; } = _ => new(null, 0);
    /// <summary>Sucht zu einer gemerkten Zeile die Stelle im offenen Chat oder im Log.</summary>
    public Func<SavedLine, Task<HistoryHit>> Locate { get; set; } = l => Task.FromResult(new HistoryHit(l.Network, l.Window, l.Time, l.Text));
    /// <summary>Ein Eintrag des Posteingangs wurde geöffnet.</summary>
    public Action<SavedLine> Read { get; set; } = _ => { };
    public Action ReadAll { get; set; } = () => { };
    /// <summary>Zeigt eine Zeile, die noch in einem offenen Chat steht.</summary>
    public Action<Conversation, ChatLine> Jump { get; set; } = (_, _) => { };

    public bool IsOpen => Visibility == Visibility.Visible;

    public void Open(QuickMode mode, string query = "")
    {
        _mode = mode;
        _hits = null;
        _direct = false;
        Tabs.Visibility = Ui.Show(mode is QuickMode.Inbox or QuickMode.Bookmarks);
        InboxTab.IsChecked = mode == QuickMode.Inbox;
        BookmarksTab.IsChecked = mode == QuickMode.Bookmarks;
        ReadButton.Visibility = ClearButton.Visibility = Ui.Show(mode == QuickMode.Inbox);
        QueryBox.PlaceholderText = mode switch
        {
            QuickMode.History => T("Im gesamten Verlauf suchen"), QuickMode.Inbox => T("Posteingang filtern"), QuickMode.Bookmarks => T("Lesezeichen filtern"),
            _ => T("Channel, Nutzer oder Befehl"),
        };
        QueryBox.Text = query;
        QueryBox.SelectionStart = query.Length;
        Visibility = Visibility.Visible;
        QueryBox.Focus(FocusState.Programmatic);
        Refresh();
    }

    /// <summary>Zeigt eine Nachricht: im offenen Chat, sonst mit ihrer Umgebung aus dem Log.</summary>
    public void Show(HistoryHit hit)
    {
        Open(QuickMode.History);
        _direct = true;
        Select(hit);
    }

    public void Close()
    {
        if (!IsOpen) return;
        _search?.Cancel();
        Visibility = Visibility.Collapsed;
        ResultsView.ItemsSource = null;
        Closed?.Invoke();
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsOpen) return;
        _hits = null;
        Refresh();
    }

    private async void Refresh()
    {
        _search?.Cancel();
        var query = QueryBox.Text.Trim();
        if (_mode is QuickMode.Inbox or QuickMode.Bookmarks)
        {
            FillSaved(query);
            return;
        }
        if (_mode == QuickMode.Jump)
        {
            Fill([.. Find(query)], 0, "");
            if (query.Length > 0 && ResultsView.Items.Count == 0) HintText.Text = T("Nichts gefunden.");
            HintText.Visibility = Ui.Show(HintText.Text.Length > 0);
            return;
        }

        if (query.Length < 2)
        {
            Fill([], 0, T("Durchsucht offene Chats, gespeicherte Logs und das Archiv deines Bouncers. Mehrere Wörter müssen alle vorkommen."));
            return;
        }
        var cancel = _search = new CancellationTokenSource();
        try
        {
            await Task.Delay(200, cancel.Token); // Nicht bei jedem Buchstaben suchen.
            HintText.Text = T("Suche läuft …");
            var hits = await Search(query, MaxHits, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Fill([.. hits.Select(h => new QuickItem("\uE8BD", Shorten(h.Text, words[0]), h.Archive is null ? $"{h.Window} · {When(h.Time)}" : $"{h.Window} · {When(h.Time)} · {T("Archiv")}", () => Select(h), Wraps: true))], 0,
                hits.Count switch { 0 => T("Nichts gefunden."), MaxHits => T("Die neuesten {0} Treffer", MaxHits), 1 => T("1 Treffer"), _ => T("{0} Treffer", hits.Count) });
        }
        catch (OperationCanceledException) { }
    }

    private void FillSaved(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var saved = Saved(_mode).Items.Where(l => words.All(w => l.Text.Contains(w, StringComparison.OrdinalIgnoreCase) || l.Window.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Fill([.. saved.Select(SavedItem)], 0,
            saved.Count > 0 ? T("Enter springt zur Nachricht, Entf nimmt sie aus der Liste.")
            : query.Length > 0 ? T("Nichts gefunden.")
            : _mode == QuickMode.Bookmarks ? T("Noch keine Lesezeichen. Fahr mit der Maus über eine Nachricht und klick auf den Stern.") : T("Noch nichts im Posteingang. Hier landen Erwähnungen und private Nachrichten."));
    }

    private QuickItem SavedItem(SavedLine line)
    {
        var glyph = _mode == QuickMode.Bookmarks ? "\uE735" : line.IsPrivate ? "\uE77B" : "\uE8BD";
        var detail = $"{line.Window} · {line.Network} · {When(line.Time)}";
        if (line.Unread > 0) detail = $"{N(line.Unread, "1 neu", "{0} neu")} · {detail}";
        return new(glyph, line.Text.Length > 0 ? line.Text : T("Verschlüsselte Nachricht"), detail, () => Select(line), Wraps: true, Saved: line);
    }

    private async void Select(SavedLine line)
    {
        try
        {
            var hit = await Locate(line);
            if (_mode == QuickMode.Inbox) Read(line);
            if (hit is { Line: null, Path: null }) HintText.Text = T("Der Verlauf rund um diese Nachricht ist nicht mehr gespeichert.");
            else Select(hit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { HintText.Text = T("Das Log lässt sich nicht lesen: {0}", ex.Message); }
    }

    private void OnInboxTab(object sender, RoutedEventArgs e) => Open(QuickMode.Inbox, QueryBox.Text);

    private void OnReadAll(object sender, RoutedEventArgs e)
    {
        ReadAll();
        _hits = null;
        Refresh();
    }

    private void OnBookmarksTab(object sender, RoutedEventArgs e) => Open(QuickMode.Bookmarks, QueryBox.Text);

    private void OnClear(object sender, RoutedEventArgs e)
    {
        Saved(_mode).Clear();
        Refresh();
    }

    private bool RemoveSelected()
    {
        if (_hits is not null || ResultsView.SelectedItem is not QuickItem { Saved: { } line }) return false;
        var index = ResultsView.SelectedIndex;
        Saved(_mode).Remove(line);
        Refresh();
        ResultsView.SelectedIndex = Math.Min(index, ResultsView.Items.Count - 1);
        return true;
    }

    private void Fill(List<QuickItem> items, int selected, string hint)
    {
        ResultsView.ItemsSource = items;
        ResultsView.SelectedIndex = items.Count > 0 ? selected : -1;
        HintText.Text = hint;
        HintText.Visibility = Ui.Show(hint.Length > 0);
    }

    private async void Select(HistoryHit hit)
    {
        if (hit is { Conversation: { } conversation, Line: { } line } && conversation.Lines.Contains(line))
        {
            Close();
            Jump(conversation, line);
            return;
        }
        List<HistoryHit> context;
        try { context = await HistorySearch.ContextAsync(hit); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HintText.Text = T("Das Log lässt sich nicht lesen: {0}", ex.Message);
            return;
        }
        if (!IsOpen) return;
        if (!_direct) (_hits, _hitIndex, _hitHint) = ((List<QuickItem>)ResultsView.ItemsSource, ResultsView.SelectedIndex, HintText.Text);
        var index = Math.Max(0, context.FindIndex(c => c.Row == hit.Row));
        Fill([.. context.Select(c => new QuickItem("", c.Text, c.Time.ToString("HH:mm"), null, Wraps: true))], index,
            _direct ? T("{0} in {1}, {2}", hit.Window, hit.Network, When(hit.Time))
            : T("{0} in {1}, {2}. Esc führt zurück zu den Treffern.", hit.Window, hit.Network, When(hit.Time)));
        // Etwas weiter scrollen, damit auch die Zeilen nach dem Treffer zu sehen sind.
        DispatcherQueue.TryEnqueue(() => ResultsView.ScrollIntoView(ResultsView.Items[Math.Min(index + 5, ResultsView.Items.Count - 1)]));
    }

    private static string When(DateTime time) => time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString(T("dd.MM.yyyy HH:mm"));

    /// <summary>Lange Nachrichten beginnen kurz vor dem Treffer, sonst wäre er abgeschnitten.</summary>
    private static string Shorten(string text, string word)
    {
        var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        return at > 120 ? $"{text[..text.IndexOf(' ')]} … {text[(at - 60)..]}" : text;
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not QuickItem item) return;
        ResultsView.SelectedItem = item;
        Run(item);
    }

    private void Run(QuickItem? item)
    {
        if (item?.Run is not { } run) return;
        if (_mode == QuickMode.Jump) Close();
        run();
    }

    private void OnShadeTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource == Shade) Close();
    }

    /// <summary>Mit denselben Kürzeln wie im Hauptfenster wechselt die Ansicht.</summary>
    public KeyBindings Shortcuts { get; set; } = new();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!Ui.IsModifier(e.Key) && Shortcuts.FindAction(Ui.Chord(e.Key))?.Id is KeyBindings.Jump or KeyBindings.History)
        {
            Open(Shortcuts.FindAction(Ui.Chord(e.Key))!.Id == KeyBindings.Jump ? QuickMode.Jump : QuickMode.History, QueryBox.Text);
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case VirtualKey.Escape when _hits is { } hits:
                _hits = null;
                Fill(hits, _hitIndex, _hitHint);
                DispatcherQueue.TryEnqueue(() => ResultsView.ScrollIntoView(ResultsView.SelectedItem));
                break;
            case VirtualKey.Escape: Close(); break;
            case VirtualKey.Enter: Run(ResultsView.SelectedItem as QuickItem); break;
            case VirtualKey.Down: Move(1); break;
            case VirtualKey.Up: Move(-1); break;
            // Im Suchtext löscht Entf weiter Buchstaben.
            case VirtualKey.Delete when QueryBox.SelectionStart == QueryBox.Text.Length && QueryBox.SelectionLength == 0 && RemoveSelected(): break;
            case VirtualKey.PageDown: Move(8); break;
            case VirtualKey.PageUp: Move(-8); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Move(int step)
    {
        if (ResultsView.Items.Count == 0) return;
        ResultsView.SelectedIndex = Math.Clamp(ResultsView.SelectedIndex + step, 0, ResultsView.Items.Count - 1);
        ResultsView.ScrollIntoView(ResultsView.SelectedItem);
    }
}
