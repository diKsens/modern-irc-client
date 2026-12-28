using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using IrcClient.Scripting;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI.Core;

namespace IrcClient;

public sealed partial class MainPage : Page, IChatHost
{
    private const double SidebarWidth = 230, UsersWidth = 200;
    private const int MaxPanes = 4;

    private readonly ObservableCollection<Conversation> _conversations = [];
    private readonly List<IrcSession> _sessions = [];
    private readonly ObservableCollection<DccTransfer> _transfers = [];
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly Dictionary<IrcSession, (NetworkSettings Network, IrcSessionOptions Options)> _networks = [];
    private readonly Notifier _notifier = new();
    private readonly Updater _updater;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly ScriptManager _scripts;
    private readonly ChatLog _log = new(AppSettings.LogFolder);
    private readonly SavedLines _bookmarks = new(AppSettings.BookmarksPath, 2000);
    private readonly Inbox _inbox;
    private SecureIdentity? _identity;
    private readonly List<ChatView> _views = []; // Die Hauptansicht zuerst, dann die daneben.
    private readonly List<ChatWindow> _windows = [];
    private ChatView _active;
    private ObservableCollection<ChannelUser>? _users;
    private UserGroups? _userGroups;
    private Conversation? _observed; // Der Chat, dessen Nutzerliste zu sehen ist.
    private bool _dialogOpen;
    private bool _quitting;
    private ElementTheme _theme; // Dialoge übernehmen es nicht von selbst.

    public MainPage()
    {
        InitializeComponent();
        MainView.Host = this;
        MainView.Focused += Activate;
        _views.Add(_active = MainView);
        MainView.ApplyShortcuts();
        MainView.Rebuild();
        // Wer keine Logs will, soll auch im Posteingang keine finden.
        _inbox = new Inbox(new SavedLines(_settings.Logging ? AppSettings.MentionsPath : null, 300));
        _inbox.Lines.Changed += UpdateInboxBadge;
        UpdateInboxBadge();
        Ui.FindNote = nick => Current is { Session: { } session } && _networks.TryGetValue(session, out var entry) ? entry.Network.Notes.GetValueOrDefault(session.Features.Fold(nick), "") : "";
        _conversations.CollectionChanged += OnSidebarChatsChanged;
        TransfersView.ItemsSource = _transfers;
        _transfers.CollectionChanged += (_, _) => TransfersPane.Visibility = _transfers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        try { _updater = new Updater(_settings.UpdateSource); }
        catch (Exception) { _updater = new Updater(""); } // Unbrauchbare Quelle in den Einstellungen.
        _updater.Ready += () => DispatcherQueue.TryEnqueue(() =>
        {
            UpdateText.Text = T("Version {0} ist bereit.", _updater.ReadyVersion);
            UpdatePane.Visibility = Visibility.Visible;
        });
        _updateTimer.Tick += async (_, _) =>
        {
            if (_settings.AutoUpdate) await _updater.CheckAsync();
        };
        PreviewView.OpenRequested += (sender, preview) =>
        {
            if (preview.Kind == PreviewKind.Text) _ = ShowDialogAsync(TextViews.Dialog(preview), sender.XamlRoot!);
            else if (sender.XamlRoot == XamlRoot) Overlay.Open(preview);
        };
        Overlay.Closed += () =>
        {
            if (Gallery.IsOpen) Gallery.FocusView();
            else _active.FocusInput();
        };
        Gallery.ShowMedia = Overlay.Open;
        Gallery.Jump = hit =>
        {
            Gallery.Close();
            Quick.Show(hit);
        };
        Gallery.Closed += () => _active.FocusInput();
        Quick.Closed += () => _active.FocusInput();
        Quick.Find = FindQuick;
        Quick.Search = SearchHistory;
        Quick.Jump = JumpTo;
        Quick.Saved = mode => mode == QuickMode.Bookmarks ? _bookmarks : _inbox.Lines;
        Quick.Read = _inbox.MarkRead;
        Quick.ReadAll = _inbox.MarkAllRead;
        Quick.Locate = LocateAsync;
        Sidebar.Visibility = Ui.Show(!_settings.HideSidebar);
        _scripts = new ScriptManager(AppSettings.ScriptFolder, SynchronizationContext.Current!, () => Current);
        Loaded += OnLoaded;
        // Bei „Wie das System“ wechselt Windows auch während der Laufzeit zwischen Hell und Dunkel.
        ActualThemeChanged += (_, _) => ChatText.UseBackground(ActualTheme == ElementTheme.Dark);
    }

    /// <summary>Ob das Fenster im Vordergrund ist. Sonst wird auch für den offenen Chat benachrichtigt.</summary>
    public bool IsWindowActive
    {
        get;
        set
        {
            field = value;
            foreach (var view in _views) view.IsWindowActive = value;
        }
    } = true;

    public AppSettings Settings => _settings;
    public SavedLines Bookmarks => _bookmarks;
    public UploadServers UploadServers { get; } = new(AppSettings.UploadServerFolder);
    public IReadOnlyList<Conversation> Conversations => _conversations;
    public bool IsDialogOpen => _dialogOpen;

    /// <summary>Der Chat in der Ansicht, in der gerade gearbeitet wird.</summary>
    private Conversation? Current => _active.Conversation;
    private IEnumerable<ChatView> AllViews => _views.Concat(_windows.Select(w => w.View));

    public async void QuitAll()
    {
        if (_quitting) return;
        _updater.InstallAfterExit(restart: false);
        await QuitAllAsync();
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        ((Button)sender).IsEnabled = false;
        await QuitAllAsync();
        _updater.InstallAfterExit(restart: true);
        Application.Current.Exit();
    }

    private async Task QuitAllAsync()
    {
        _quitting = true;
        _updateTimer.Stop();
        Overlay.Close();
        _notifier.Dispose();
        _scripts.Dispose();
        foreach (var window in _windows.ToList()) window.Close();
        await Task.WhenAll(_sessions.Select(s => s.QuitAsync()));
        await _log.DisposeAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        ApplySettings();
        if (Environment.GetCommandLineArgs().Contains("--bench"))
        {
            var session = AddSession(new NetworkSettings(), new IrcSessionOptions("bench", 6697, true, "bench"));
            await ScrollBenchmark.RunAsync(MainView.Scroller, MainView.List, session.Status.Lines);
            Console.WriteLine($"BENCH benachrichtigung: {_notifier.Show("Test", "Nachricht", sound: true)}");
            _notifier.Dispose();
            Application.Current.Exit();
            return;
        }

        _scripts.Load(_settings.DisabledScripts);
        _log.Failed += message => DispatcherQueue.TryEnqueue(() =>
            _sessions.FirstOrDefault()?.Status.Lines.Add(new(LineKind.Error, "", T("Logs können nicht gespeichert werden: {0}", message))));

        _updateTimer.Start();
        if (_settings.AutoUpdate) _ = _updater.CheckAsync();

        var automatic = _settings.Networks.Where(n => n.AutoConnect).ToList();
        foreach (var network in automatic) ConnectSaved(network);
        if (_settings.RestoreMessage is { } message)
            await ShowAsync(new ContentDialog { Title = T("Sicherung"), Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, CloseButtonText = "OK" });
        if (PreviewView.Whitelist.Error is { Length: > 0 } problem)
            await ShowAsync(new ContentDialog { Title = T("Whitelist der Vorschau"), Content = new TextBlock { Text = T("Die Datei {0} ist nicht lesbar, deshalb lädt keine Vorschau von selbst. {1}", PreviewView.Whitelist.Path, problem), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, CloseButtonText = "OK" });
        if (ProblemLog.TakeNewCrash(AppSettings.Folder)) await ShowProblemReportAsync(afterCrash: true);
        if (automatic.Count > 0) return;
        if (_settings.IsFirstStart) await ShowWelcomeAsync();
        else await ShowConnectDialogAsync();
    }

    // ---- Verbindungen und Einstellungen ----

    private async Task ShowWelcomeAsync()
    {
        var dialog = new WelcomeDialog(_settings);
        await ShowAsync(dialog);
        if (dialog.Result is not { } network)
        {
            if (dialog.WantsDetails) await ShowConnectDialogAsync();
            return;
        }
        Connect(network, network.ToOptions());
        if (network.Channels.Length > 0 || _sessions.LastOrDefault() is not { } session) return;

        // Ohne Channel stünde der Neuling vor einem leeren Fenster.
        session.PropertyChanged += ShowListOnce;
        async void ShowListOnce(object? sender, PropertyChangedEventArgs e)
        {
            if (session.State != SessionState.Connected) return;
            session.PropertyChanged -= ShowListOnce;
            await ShowChannelListAsync(session);
        }
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e) => await ShowConnectDialogAsync();

    private async Task ShowConnectDialogAsync()
    {
        var dialog = new ConnectDialog(_settings);
        await ShowAsync(dialog);

        // Der Dialog ersetzt die Einträge durch bearbeitete Kopien, laufende Sitzungen sollen sie weiter pflegen.
        foreach (var (session, (old, options)) in _networks.ToList())
            if (_settings.Networks.Where(n => n.Host == old.Host && n.Port == old.Port && NetworkSettings.BouncerLogin(n.Account) == NetworkSettings.BouncerLogin(old.Account))
                    .OrderByDescending(n => n.Name == old.Name).FirstOrDefault() is { } current)
            {
                _networks[session] = (current, options);
                session.UpdateRules(current.Account, current.Rules ?? []);
            }

        if (dialog.Result is { } result) Connect(result.Network, result.Options);
    }

    private async void ConnectSaved(NetworkSettings network)
    {
        var (options, problem) = await network.LoadOptionsAsync();
        // Der Schlüsselbund kann erst nach seinem Passwort fragen. Inzwischen kann der Nutzer das Netz geändert oder selbst verbunden haben.
        if (!_settings.Networks.Contains(network)) return;
        Connect(network, options);
        if (problem is not null) _sessions.FirstOrDefault(s => _networks[s].Network == network)?.Status.AddError(problem);
    }

    private async void Connect(NetworkSettings network, IrcSessionOptions options)
    {
        var login = NetworkSettings.BouncerLogin(options.Account, options.ServerPassword);
        var existing = _sessions.FirstOrDefault(s => _networks[s] is var (n, o) && n.Host == network.Host && n.Port == network.Port
            && NetworkSettings.BouncerLogin(o.Account, o.ServerPassword) == login);
        if (existing is { State: not SessionState.Disconnected })
        {
            Show(existing.Status);
            _networks[existing] = (network, options);
            existing.UpdateRules(options.Account, options.Rules);
            if (string.IsNullOrEmpty(options.AccountPassword)) return;
            try { await existing.LogInAsync(options.AccountPassword); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or OperationCanceledException) { existing.Status.AddError(ex.Message); }
            return;
        }
        if (existing is not null) await RemoveSessionAsync(existing);
        await AddSession(network, options).RunAsync();
    }

    private async void OnScriptsClick(object sender, RoutedEventArgs e) => await ShowAsync(new ScriptsDialog(_scripts, _settings));

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        SettingsDialog dialog = null!;
        dialog = new SettingsDialog(_settings, _updater, name =>
        {
            ApplyTheme(name);
            dialog?.RequestedTheme = _theme;
        });
        await ShowAsync(dialog);
        ApplySettings();
        SyncSettings();
        if (dialog.WantsShortcuts)
        {
            await ShowAsync(new ShortcutsDialog(_settings));
            ApplyShortcuts();
        }
        if (dialog.WantsThemeEditor) await EditThemeAsync();
        if (dialog.WantsUploadServers) await ShowAsync(new UploadServersDialog(UploadServers, _settings));
        if (dialog.WantsWhitelist)
        {
            await ShowAsync(new WhitelistDialog(PreviewView.Whitelist));
            ApplySettings();
        }
        if (dialog.WantsMyUploads) await ShowAsync(new MyUploadsDialog(UploadServers));
        if (dialog.WantsProblemReport) await ShowProblemReportAsync();
        if (!dialog.WantsBackup) return;
        var backup = new BackupDialog();
        await ShowAsync(backup);
        if (!backup.WantsExit) return;
        await QuitAllAsync();
        Application.Current.Exit();
    }

    private void ApplySettings()
    {
        ApplyTheme(_settings.ThemeName ?? ThemeManager.System);
        foreach (var session in _sessions) Configure(session);
        PreviewView.ViaBouncer = _settings.PreviewViaBouncer;
        var mode = _settings.ShowPreviews ? _settings.Previews : PreviewMode.Off;
        var look = (_settings.CompactChat, mode, new PreviewChoice(_settings.PreviewImages, _settings.PreviewVideos, _settings.PreviewLinks), PreviewView.Whitelist.Current, _settings.PreviewTexts);
        foreach (var view in AllViews) view.UpdateShareButton();
        ApplyShortcuts();
        if (look == _look) return;
        _look = look;
        (_, PreviewView.Mode, PreviewView.Kinds, _, PreviewView.ShowTexts) = look;
        foreach (var view in AllViews) view.Rebuild();
    }

    private (bool Compact, PreviewMode Mode, PreviewChoice Kinds, PreviewWhitelist Whitelist, bool Texts) _look;

    private async Task EditThemeAsync()
    {
        ThemeEditorDialog editor = null!;
        editor = new ThemeEditorDialog(_settings.ThemeName ?? ThemeManager.System, ActualTheme == ElementTheme.Dark, theme =>
        {
            ApplyTheme(theme.Name, theme);
            editor?.RequestedTheme = _theme;
        });
        await ShowAsync(editor);
        if (editor.SavedName is { } name)
        {
            _settings.ThemeName = name;
            _settings.Save();
        }
        ApplySettings();
    }

    private void ApplyTheme(string name, ColorTheme? preview = null)
    {
        if (XamlRoot?.Content is not FrameworkElement root) return;
        IEnumerable<FrameworkElement> roots = [root, .. _windows.Select(w => w.Root)];
        if (preview is null) ThemeManager.Apply(name, roots);
        else ThemeManager.Apply(preview, name, roots);
        _theme = root.RequestedTheme;
    }

    private void Configure(IrcSession session)
    {
        session.JoinParts = _settings.JoinParts;
        session.Keywords = Attention.ParseKeywords(_settings.Keywords);
        session.ShowReplies = _settings.ShowReplies;
        session.ShowTyping = _settings.ShowTyping;
        session.SendTyping = _settings.SendTyping;
        session.StrictTransport = AppSettings.StrictTransport;
        session.AcceptSecureOffers = _settings.SecureOffers;
        session.Dcc = _settings.ToDccOptions();
    }

    private void OnLineAdded(Conversation conversation, ChatLine line)
    {
        if (conversation.Kind == ConversationKind.Status) return;
        if (_settings.Logging && (!line.IsEncrypted || _settings.LogEncrypted)) _log.Write(conversation.Session.Status.Name, conversation.Name, line);

        var isVisible = AllViews.Any(v => v.IsWindowActive && v.Conversation == conversation);
        _inbox.Add(conversation, line, isVisible || conversation.Attention == AttentionLevel.Muted, _settings.LogEncrypted);
        if (isVisible && !line.IsReplayed && line.Kind is LineKind.Message or LineKind.Action or LineKind.Notice) conversation.Session.ReportRead(conversation);
        if (isVisible || line.IsReplayed || !Attention.ShouldNotify(conversation, line)) return;
        Notify(conversation.Kind == ConversationKind.Channel ? T("{0} in {1}", line.Nick, conversation.Name) : line.Nick, line.IsEncrypted ? T("Verschlüsselte Nachricht") : IrcText.Strip(line.Text));
    }

    private void Notify(string title, string text, bool isMessage = true)
    {
        if (_settings.Notifications && !_settings.IsQuietNow) _notifier.Show(title, text, _settings.Sound, isMessage);
    }

    private void UpdateFriends()
    {
        var session = Current?.Session;
        FriendsPane.Visibility = session is { Friends.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        FriendsTitle.Text = T("Freunde ({0} von {1} online)", session?.OnlineFriends.Count, session?.Friends.Count);
        FriendsView.ItemsSource = session?.OnlineFriends.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void OnFriendClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is string nick) Current?.Session.OpenQuery(nick);
    }

    private Task ShowAsync(ContentDialog dialog) => ShowDialogAsync(dialog, XamlRoot!);

    public async Task ShowDialogAsync(ContentDialog dialog, XamlRoot root)
    {
        if (_dialogOpen) return; // Es darf nur ein Dialog offen sein.
        _dialogOpen = true;
        dialog.XamlRoot = root;
        dialog.RequestedTheme = _theme;
        // Abgeleitete Dialoge bekommen in Uno sonst ein altes Aussehen mit hellem Hintergrund.
        if (Application.Current.Resources.TryGetValue("DefaultContentDialogStyle", out var style)) dialog.Style ??= style as Style;
        var release = DialogSize.Apply(dialog, root);
        try { await dialog.ShowAsync(); }
        finally
        {
            release();
            _dialogOpen = false;
        }
    }

    /// <summary>Stellt eine Frage, sobald kein anderer Dialog offen ist. Der Abbruch über <paramref name="ct"/> zählt als Nein.</summary>
    private async Task<bool> AskAsync(string title, string text, string yes, CancellationToken ct)
    {
        while (_dialogOpen && !_quitting && !ct.IsCancellationRequested) await Task.Delay(200);
        if (_quitting || ct.IsCancellationRequested) return false;
        var confirmed = false;
        var dialog = new ContentDialog
        {
            Title = title, PrimaryButtonText = yes, CloseButtonText = T("Ablehnen"), DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        };
        dialog.PrimaryButtonClick += (_, _) => confirmed = true;
        using var cancel = ct.Register(() => DispatcherQueue.TryEnqueue(dialog.Hide));
        await ShowAsync(dialog);
        return confirmed && !ct.IsCancellationRequested;
    }

    private IrcSession AddSession(NetworkSettings network, IrcSessionOptions options)
    {
        var session = new IrcSession(options);
        Configure(session);
        _sessions.Add(session);
        PreviewView.Sessions = [.. _sessions];
        _networks[session] = (network, options);
        session.LineAdded += OnLineAdded;
        session.ReadElsewhere += (window, until) => _inbox.MarkRead(session, window, until);
        session.Renamed += _inbox.Rename;
        session.FindGuard = name => _networks.TryGetValue(session, out var entry) ? entry.Network.Guards.GetValueOrDefault(session.Features.Fold(name)) : null;
        try { session.Identity = _identity ??= SecureIdentity.Load(AppSettings.KeyPath); }
        catch (IOException ex) { session.Status.AddError(T("Verschlüsselte Chats gehen nicht: {0}", ex.Message)); }
        session.ConfirmScriptFile = (nick, file) => AskAsync(T("Ein Skript will eine Datei senden"), T("{0}\n\nEmpfänger: {1}. Erlaube das nur, wenn du es gerade selbst ausgelöst hast.", file, nick), T("Senden"), default);
        session.SyncOffered += SyncSettings;
        session.ConfirmDccPeer = (transfer, address, ct) => AskAsync(T("Ist das {0}?", transfer.Nick),
            T("{0} meldet sich für {1}. Ob die Adresse zu {2} gehört, lässt sich nicht erkennen. Frag im Zweifel nach.", address, (transfer.IsChat ? T("den Direktchat") : transfer.FileName), transfer.Nick), T("Verbinden"), ct);
        session.SecureOffered += query =>
        {
            if (!AllViews.Any(v => v.IsWindowActive && v.Conversation == query)) Notify(query.Name, T("möchte verschlüsselt schreiben"));
        };
        _scripts.Attach(session);
        session.FriendsChanged += () =>
        {
            if (_networks.TryGetValue(session, out var entry) && !entry.Network.Friends.SequenceEqual(session.Friends))
            {
                entry.Network.Friends = [.. session.Friends];
                _settings.Save();
            }
            UpdateFriends();
        };
        session.FriendPresenceChanged += (nick, online) =>
        {
            if (online) Notify(nick, T("ist jetzt online in {0}", session.Status.Name), isMessage: false);
        };
        session.Transfers.CollectionChanged += (_, e) =>
        {
            foreach (DccTransfer added in e.NewItems ?? Array.Empty<DccTransfer>())
            {
                _transfers.Add(added);
                // Eigene Übertragungen gleich zeigen. Bei fremden Angeboten würde das Scrollen Fehlklicks auslösen.
                if (!added.IsIncoming) DispatcherQueue.TryEnqueue(() => TransfersPane.ChangeView(null, double.MaxValue, null));
            }
            foreach (DccTransfer removed in e.OldItems ?? Array.Empty<DccTransfer>()) _transfers.Remove(removed);
        };
        session.DccOffered += transfer =>
        {
            if (!IsWindowActive) Notify(transfer.Nick, transfer.IsChat ? T("möchte einen Direktchat") : T("möchte dir {0} senden", transfer.FileName));
        };
        session.ActivationRequested += c => Show(c);
        session.ChannelListRequested += async filter => await ShowChannelListAsync(session, filter);
        session.PropertyChanged += (_, _) => UpdateHeader();
        session.Conversations.CollectionChanged += (_, e) => OnSessionConversationsChanged(session, e);
        _conversations.Add(session.Status);
        Show(session.Status);
        return session;
    }

    private void OnSessionConversationsChanged(IrcSession session, NotifyCollectionChangedEventArgs e)
    {
        foreach (Conversation removed in e.OldItems ?? Array.Empty<Conversation>())
        {
            var index = _conversations.IndexOf(removed);
            _conversations.RemoveAt(index);
            foreach (var view in AllViews.Where(v => v.Conversation == removed).ToList())
            {
                if (view == MainView) Show(FirstHidden(index - 1), view);
                else CloseView(view);
            }
        }
        foreach (Conversation added in e.NewItems ?? Array.Empty<Conversation>())
        {
            var last = _conversations.Last(c => c.Session == session);
            _conversations.Insert(_conversations.IndexOf(last) + 1, added);
            added.Attention = _networks[session].Network.Attention.GetValueOrDefault(session.Features.Fold(added.Name));
        }
    }

    private async Task RemoveSessionAsync(IrcSession session)
    {
        await session.QuitAsync();
        _sessions.Remove(session);
        PreviewView.Sessions = [.. _sessions];
        _networks.Remove(session);
        _scripts.Detach(session);
        foreach (var transfer in session.Transfers) _transfers.Remove(transfer);
        foreach (var view in AllViews.Where(v => v != MainView && v.Conversation?.Session == session).ToList()) CloseView(view);
        if (MainView.Conversation?.Session == session) Show(_conversations.FirstOrDefault(c => c.Session != session && !c.IsVisible), MainView);
        foreach (var conversation in _conversations.Where(c => c.Session == session).ToList()) _conversations.Remove(conversation);
    }

    private async void OnListClick(object sender, RoutedEventArgs e)
    {
        if (Current is { Session: { State: SessionState.Connected } session }) await ShowChannelListAsync(session);
    }

    private async Task ShowChannelListAsync(IrcSession session, string filter = "")
    {
        if (_dialogOpen) return;
        var dialog = new ChannelListDialog(session);
        try { await session.RequestChannelListAsync(filter); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            session.Status.AddError(ex.Message);
            return;
        }
        await ShowAsync(dialog);
        if (dialog.ChannelToJoin is { } channel)
            await session.ExecuteAsync(session.Status, $"/join {channel}");
    }

    // ---- Aktuelles Fenster ----

    private void OnConversationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarRow { Chat: var conversation } }) return;
        if (Ui.IsDown(VirtualKey.Control)) OpenBeside(conversation);
        else Show(conversation);
    }

    /// <summary>Wechselt zum nächsten Chat, der nicht schon anderswo zu sehen ist.</summary>
    public void ShowNeighbour(ChatView view, int step)
    {
        if (view.Conversation is not { } current) return;
        var order = _sidebarOrder; // So, wie die Chatliste sie zeigt.
        for (var i = 1; i < order.Count; i++)
        {
            var next = order[((order.IndexOf(current) + step * i) % order.Count + order.Count) % order.Count];
            if (next.IsVisible) continue;
            Show(next, view);
            return;
        }
    }

    /// <summary>Der nächste Chat ab dieser Stelle nach oben, der noch nirgends zu sehen ist.</summary>
    private Conversation? FirstHidden(int index) =>
        _conversations.Take(Math.Max(0, index + 1)).Reverse().Concat(_conversations.Skip(Math.Max(0, index + 1))).FirstOrDefault(c => !c.IsVisible);

    /// <summary>Zeigt einen Chat in der aktiven Ansicht. Ist er schon irgendwo offen, wechselt nur der Fokus dorthin.</summary>
    private void Show(Conversation? conversation, ChatView? target = null)
    {
        if (conversation is not null && AllViews.FirstOrDefault(v => v.Conversation == conversation) is { } open)
        {
            if (_windows.FirstOrDefault(w => w.View == open) is { } window) window.Activate();
            else Activate(open);
            open.FocusInput();
            return;
        }
        var view = target ?? _active;
        view.Show(conversation);
        if (_windows.Any(w => w.View == view)) return;
        Activate(view);
        if (conversation is not null) view.FocusInput();
        UpdateActive();
    }

    private void Activate(ChatView view)
    {
        SetActiveConversation(view.Conversation);
        if (view == _active || !_views.Contains(view)) return;
        _active = view;
        UpdateActive();
    }

    /// <summary>Hierhin gehen Antworten auf Befehle wie /whois.</summary>
    private void SetActiveConversation(Conversation? conversation)
    {
        foreach (var session in _sessions) session.ActiveConversation = session == conversation?.Session ? conversation : null;
    }

    private void UpdateActive()
    {
        SetActiveConversation(Current);
        foreach (var conversation in _conversations) conversation.IsSelected = conversation == Current;
        foreach (var view in _views) view.SetEmphasis(_views.Count == 1 || view == _active);
        UpdateUsers();
        UpdateHeader();
        UpdateFriends();
    }

    // ---- Geteilte Ansicht und eigene Fenster ----

    private void OpenBeside(Conversation conversation)
    {
        if (_views.Count >= MaxPanes)
        {
            Show(conversation);
            return;
        }
        if (!Release(conversation)) return;
        var view = CreateView();
        view.HeaderEnd = MakeButtons(("\uE8A7", T("In eigenes Fenster verschieben"), () => OpenWindow(view.Conversation!)), ("\uE711", T("Ansicht schließen"), () => CloseView(view)));
        view.HasDivider = true;
        _views.Add(view);
        Panes.Children.Add(view);
        ArrangePanes();
        Show(conversation, view);
    }

    private void OpenWindow(Conversation conversation)
    {
        if (!Release(conversation)) return;
        var view = CreateView();
        var window = new ChatWindow(view, _theme);
        view.HeaderEnd = MakeButtons(("\uE90C", T("Zurück ins Hauptfenster"), () =>
        {
            window.Close();
            OpenBeside(conversation);
        }));
        _windows.Add(window);
        window.Closed += (_, _) =>
        {
            view.Close();
            _windows.Remove(window);
        };
        view.Show(conversation);
        window.Activate();
        view.FocusInput();
    }

    private ChatView CreateView()
    {
        var view = new ChatView { Host = this, IsWindowActive = IsWindowActive };
        view.Focused += Activate;
        view.ApplyShortcuts();
        view.Rebuild();
        return view;
    }

    /// <summary>Nimmt den Chat aus seiner bisherigen Ansicht. Die Hauptansicht zeigt dann einen anderen.</summary>
    private bool Release(Conversation conversation)
    {
        if (AllViews.FirstOrDefault(v => v.Conversation == conversation) is not { } view) return true;
        if (view != MainView)
        {
            CloseView(view);
            return true;
        }
        if (FirstHidden(_conversations.IndexOf(conversation) - 1) is not { } other) return false; // Es gibt nur diesen einen Chat.
        Show(other, MainView);
        return true;
    }

    private void CloseView(ChatView view)
    {
        if (_windows.FirstOrDefault(w => w.View == view) is { } window)
        {
            window.Close();
            return;
        }
        if (!_views.Remove(view)) return;
        Panes.Children.Remove(view);
        view.Close();
        ArrangePanes();
        if (_active == view) _active = MainView;
        UpdateActive();
        _active.FocusInput();
    }

    private void ArrangePanes()
    {
        Panes.ColumnDefinitions.Clear();
        for (var i = 0; i < _views.Count; i++)
        {
            Panes.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(_views[i], i);
        }
    }

    private static StackPanel MakeButtons(params (string Glyph, string Text, Action Run)[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (glyph, text, run) in buttons)
        {
            var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButton"] };
            ToolTipService.SetToolTip(button, text);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
            button.Click += (_, _) => run();
            panel.Children.Add(button);
        }
        return panel;
    }

    // ---- Posteingang ----

    private void OnInboxClick(object sender, RoutedEventArgs e) => Quick.Open(QuickMode.Inbox);

    public void Seen(Conversation conversation)
    {
        _inbox?.MarkRead(conversation);
        conversation.Session.ReportRead(conversation);
    }

    private void UpdateInboxBadge()
    {
        var unread = _inbox.Unread;
        InboxBadge.Visibility = Ui.Show(unread > 0);
        InboxCount.Text = unread > 99 ? "99+" : unread.ToString();
    }

    private Task<HistoryHit> LocateAsync(SavedLine saved)
    {
        foreach (var conversation in _conversations.Where(c => c.Name == saved.Window && c.Session.Status.Name == saved.Network))
            if (conversation.Lines.FirstOrDefault(l => l.Time == (saved.First ?? saved.Time)) is { } line)
                return Task.FromResult(new HistoryHit(saved.Network, saved.Window, saved.Time, saved.Text, conversation, line));
        return HistorySearch.LocateAsync(AppSettings.LogFolder, saved);
    }

    // ---- Schnellzugriff und Suche ----

    private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Ui.IsModifier(e.Key) || _dialogOpen || Quick.IsOpen || Gallery.IsOpen || Overlay.Visibility == Visibility.Visible) return;
        var keys = _settings.Keys;
        var chord = Ui.Chord(e.Key);
        // Eigene Befehle und Kürzel fürs Eingabefeld verarbeitet die Chat-Ansicht.
        if (keys.FindCommand(chord) is not null || keys.FindAction(chord) is not { Scope: ShortcutScope.App } action) return;
        e.Handled = true;
        switch (action.Id)
        {
            case KeyBindings.Jump: Quick.Open(QuickMode.Jump); break;
            case KeyBindings.History: Quick.Open(QuickMode.History); break;
            case KeyBindings.Inbox: OnInboxClick(this, new()); break;
            case KeyBindings.Bookmarks: Quick.Open(QuickMode.Bookmarks); break;
            case KeyBindings.Connect: OnConnectClick(this, new()); break;
            case KeyBindings.ChannelList when ListButton.IsEnabled: OnListClick(this, new()); break;
            case KeyBindings.Settings: OnSettingsClick(this, new()); break;
            case KeyBindings.Scripts: OnScriptsClick(this, new()); break;
            case KeyBindings.Sidebar: OnToggleSidebar(this, new()); break;
            case KeyBindings.Users when UsersButton.Visibility == Visibility.Visible: OnToggleUsers(this, new()); break;
            case KeyBindings.Gallery: OnGalleryClick(this, new()); break;
        }
    }

    /// <summary>Hinweise und Menüs zeigen die eingestellten Kürzel.</summary>
    private void ApplyShortcuts()
    {
        var keys = _settings.Keys;
        var quick = $"{keys.Hint(T("Schnellzugriff"), KeyBindings.Jump)}, {keys.Hint(T("Verlauf durchsuchen"), KeyBindings.History)}";
        ToolTipService.SetToolTip(QuickButton, quick);
        Quick.Shortcuts = keys;
        foreach (var view in AllViews) view.ApplyShortcuts();
    }

    private void OnQuickClick(object sender, RoutedEventArgs e) => Quick.Open(QuickMode.Jump);

    private IEnumerable<QuickItem> FindQuick(string query)
    {
        var session = Current?.Session;
        var found = new List<(int Score, QuickItem Item)>();
        void Add(int score, QuickItem item)
        {
            if (score > 0) found.Add((score, item));
        }

        if (!query.StartsWith('/'))
        {
            foreach (var chat in _conversations.Where(c => c != Current || query.Length > 0))
            {
                var glyph = chat.Kind switch { ConversationKind.Status => "\uE774", ConversationKind.Channel => "\uE8F2", _ => "\uE77B" };
                var detail = chat.Unread > 0 ? T("{0} neu", chat.Unread) : chat.Kind == ConversationKind.Status ? T("Netz") : chat.Session.Status.Name;
                var score = QuickFind.Score(query, chat.Name);
                // Ohne Eingabe stehen Chats mit neuen Nachrichten oben.
                Add(score == 0 ? 0 : score + 3 + (query.Length > 0 ? 0 : chat.HasMention ? 2 : chat.Unread > 0 ? 1 : 0), new(glyph, chat.Name, detail, () => Show(chat)));
            }
        }
        if (query.Length > 0 && !query.StartsWith('/') && session is not null)
        {
            var users = _conversations.Where(c => c.Session == session && c.Kind == ConversationKind.Channel)
                .SelectMany(c => c.Users.Select(u => (u.Nick, Channel: c.Name))).DistinctBy(u => session.Features.Fold(u.Nick))
                .Select(u => (Score: QuickFind.Score(query, u.Nick), u.Nick, u.Channel)).Where(u => u.Score > 0)
                .OrderByDescending(u => u.Score).ThenBy(u => u.Nick, StringComparer.OrdinalIgnoreCase).Take(8);
            foreach (var (score, nick, channel) in users) Add(score + 2, new("\uE77B", nick, T("Nutzer in {0}", channel), () => session.OpenQuery(nick)));

            if (session.State == SessionState.Connected && session.Features.IsChannel(query) && query.Length > 1 && !query.Contains(' ')
                && !_conversations.Any(c => c.Session == session && session.Features.Same(c.Name, query)))
                Add(1, new("\uE710", T("{0} betreten", query), session.Status.Name, async () => await session.ExecuteAsync(session.Status, $"/join {query}")));
        }

        foreach (var (title, glyph, run) in new (string, string, Action)[]
        {
            (T("Mit einem Netz verbinden"), "\uE774", () => OnConnectClick(this, new())),
            (T("Channels des Netzes durchsuchen"), "\uE8FD", () => OnListClick(this, new())),
            (T("Posteingang"), "\uEA8F", () => OnInboxClick(this, new())),
            (T("Lesezeichen"), "\uE734", () => Quick.Open(QuickMode.Bookmarks)),
            (T("Einstellungen"), "\uE713", () => OnSettingsClick(this, new())),
            (T("Skripte"), "\uE943", () => OnScriptsClick(this, new())),
            (T("Tastenkürzel"), "\uE765", async () =>
            {
                await ShowAsync(new ShortcutsDialog(_settings));
                ApplyShortcuts();
            }),
        }) if (!query.StartsWith('/')) Add(QuickFind.Score(query, title), new(glyph, title, "", run));

        if (Current is { Kind: ConversationKind.Channel } shown && !query.StartsWith('/'))
            Add(QuickFind.Score(query, T("Medienübersicht")), new("\uEB9F", T("Medienübersicht"), shown.Name, () => OpenGallery(shown)));

        if (query.Length > 0 && session is not null)
        {
            var name = query.TrimStart('/');
            foreach (var command in QuickFind.Commands)
            {
                // Beschreibungen zählen weniger als Befehlsnamen und erst ab drei Buchstaben.
                var score = Math.Max(QuickFind.Score(name, command.Name), name.Length >= 3 && QuickFind.Score(name, command.Description) is var d and >= 40 ? d / 2 : 0);
                Add(score, new("\uE756", $"/{command.Name} {command.Usage}".TrimEnd(), command.Description, () => _active.SetInput(command.Usage.Length > 0 ? $"/{command.Name} " : $"/{command.Name}")));
            }
        }

        var items = found.OrderByDescending(f => f.Score).Select(f => f.Item).Take(40);
        return query.StartsWith('/') ? items : items.Append(new("\uE721", query.Length > 0 ? T("Im Verlauf nach „{0}“ suchen", query) : T("Im Verlauf suchen"), _settings.Keys.Chord(KeyBindings.History)?.Display ?? "", () => Quick.Open(QuickMode.History, query)));
    }

    private Task<List<HistoryHit>> SearchHistory(string query, int limit, CancellationToken cancel)
    {
        var open = _conversations.Where(c => c.Kind != ConversationKind.Status).Select(c => (c, c.Session.Status.Name, c.Name, c.Lines.ToArray())).ToList();
        var local = Task.Run(() => HistorySearch.RunAsync(AppSettings.LogFolder, open, query, limit, cancel), cancel);
        var sessions = _conversations.Where(c => c.Kind == ConversationKind.Status).Select(c => c.Session).ToList();
        return HistorySearch.WithArchivesAsync(local, sessions, query, limit, cancel);
    }

    private void JumpTo(Conversation conversation, ChatLine line)
    {
        Show(conversation);
        AllViews.First(v => v.Conversation == conversation).Reveal(line);
    }

    // ---- Medienübersicht ----

    private void OnGalleryClick(object sender, RoutedEventArgs e)
    {
        if (Current is { Kind: ConversationKind.Channel } channel) OpenGallery(channel);
    }

    private void OpenGallery(Conversation channel)
    {
        Quick.Close();
        Gallery.Open(channel, _settings.Logging);
    }

    // ---- Seitenleisten ----

    private void OnToggleSidebar(object sender, RoutedEventArgs e)
    {
        _settings.HideSidebar = !_settings.HideSidebar;
        _settings.Save();
        Slide(Sidebar, SidebarWidth, !_settings.HideSidebar);
    }

    private void OnToggleUsers(object sender, RoutedEventArgs e)
    {
        _settings.HideUsers = !_settings.HideUsers;
        _settings.Save();
        Slide(UsersPane, UsersWidth, !_settings.HideUsers);
    }

    private static void Slide(FrameworkElement pane, double width, bool show)
    {
        pane.Visibility = Visibility.Visible;
        var animation = new DoubleAnimation
        {
            From = show ? 0 : width, To = show ? width : 0, Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(animation, pane);
        Storyboard.SetTargetProperty(animation, "Width");
        var story = new Storyboard { Children = { animation } };
        story.Completed += (_, _) =>
        {
            story.Stop();
            pane.Width = width;
            pane.Visibility = Ui.Show(show);
        };
        story.Begin();
    }

    private void OnCurrentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Conversation.Users)) UpdateUsers();
    }

    private void UpdateUsers()
    {
        if (_observed != Current)
        {
            _observed?.PropertyChanged -= OnCurrentChanged;
            _observed = Current;
            _observed?.PropertyChanged += OnCurrentChanged;
        }
        if (_users is not null) _users.CollectionChanged -= OnUsersChanged;
        _users = Current?.Kind == ConversationKind.Channel ? Current.Users : null;
        if (_users is not null) _users.CollectionChanged += OnUsersChanged;
        _userGroups?.Dispose();
        _userGroups = _users is null ? null : new(_users);
        UsersView.ItemsSource = _userGroups;
        UsersButton.Visibility = Ui.Show(_users is not null);
        GalleryButton.Visibility = Ui.Show(_users is not null);
        UsersPane.Visibility = Ui.Show(_users is not null && !_settings.HideUsers);
        OnUsersChanged(null, null);
    }

    private void OnUsersChanged(object? sender, NotifyCollectionChangedEventArgs? e) => UserCountText.Text = N(_users?.Count ?? 0, "1 Nutzer", "{0} Nutzer");

    private void UpdateHeader()
    {
        MeAvatar.Visibility = Ui.Show(Current is not null);
        MeName.Text = Current?.Session.Nick ?? "";
        MeState.Text = Current?.Session.State switch { SessionState.Connected => T("Verbunden"), SessionState.Connecting => T("Verbinde …"), null => "", _ => T("Nicht verbunden") };
        MeInitial.Text = Ui.Initial(MeName.Text);
        MeAvatar.Background = Ui.NickBrush(MeName.Text);
        MeInitial.Foreground = Ui.InkBrush(MeName.Text);
        ListButton.IsEnabled = Current?.Session.State == SessionState.Connected;
    }

    // ---- Kontextmenüs ----

    private void OnConversationRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarRow { Chat: var conversation } } element) return;
        e.Handled = true;
        var session = conversation.Session;
        var menu = new MenuFlyout();
        if (!_views.Skip(1).Any(v => v.Conversation == conversation) && _conversations.Count > 1) Ui.AddItem(menu, T("Daneben öffnen (Strg+Klick)"), () => OpenBeside(conversation));
        if (!_windows.Any(w => w.View.Conversation == conversation) && _conversations.Count > 1) Ui.AddItem(menu, T("In eigenem Fenster öffnen"), () => OpenWindow(conversation));
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        AddFolderItems(menu, conversation);
        switch (conversation.Kind)
        {
            case ConversationKind.Status:
                if (session.HasBouncerAdmin) Ui.AddItem(menu, T("Bouncer verwalten …"), () => ManageBouncer(session));
                if (session.State == SessionState.Connected) Ui.AddItem(menu, session.IsQuakeNet ? T("Konto und Channels bei Q …") : T("NickServ und ChanServ …"), () => ManageServices(session));
                if (session.State == SessionState.Disconnected && _networks[session] is var (network, options))
                    Ui.AddItem(menu, T("Neu verbinden"), () => Connect(network, options));
                else Ui.AddItem(menu, T("Trennen"), async () => await session.QuitAsync());
                Ui.AddItem(menu, T("Trennen und entfernen"), async () => await RemoveSessionAsync(session));
                break;
            case ConversationKind.Channel:
                if (!conversation.IsJoined) Ui.AddItem(menu, T("Beitreten"), async () => await session.ExecuteAsync(conversation, $"/join {conversation.Name}"));
                AddAttentionItems(menu, conversation);
                if (conversation.IsJoined) Ui.AddItem(menu, T("Channel verwalten …"), () => ManageChannel(conversation));
                if (session.State == SessionState.Connected) Ui.AddItem(menu, session.IsQuakeNet ? T("Channel bei Q …") : T("Channel bei ChanServ …"), () => ManageServices(session, conversation.Name));
                Ui.AddItem(menu, T("Verlauf leeren"), conversation.Clear);
                Ui.AddItem(menu, T("Channel verlassen"), async () => await session.ExecuteAsync(conversation, "/close"));
                AddScriptItems(menu, MenuKind.Channel, conversation, "");
                break;
            case ConversationKind.DccChat:
                Ui.AddItem(menu, T("Verlauf leeren"), conversation.Clear);
                Ui.AddItem(menu, T("Schließen"), async () => await session.CloseAsync(conversation));
                break;
            default:
                AddAttentionItems(menu, conversation);
                Ui.AddItem(menu, T("Notiz …"), () => EditNote(session, conversation.Name));
                AddDccItems(menu, conversation, conversation.Name);
                Ui.AddItem(menu, T("Whois"), async () => await session.ExecuteAsync(conversation, $"/whois {conversation.Name}"));
                Ui.AddItem(menu, T("Verlauf leeren"), conversation.Clear);
                Ui.AddItem(menu, T("Schließen"), async () => await session.ExecuteAsync(conversation, "/close"));
                AddScriptItems(menu, MenuKind.Query, conversation, conversation.Name);
                break;
        }
        menu.ShowAt(element, e.GetPosition(element));
    }

    private void OnUserDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ChannelUser user }) Current?.Session.OpenQuery(user.Nick);
    }

    private void OnUserRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ChannelUser user } element || Current is not { } channel) return;
        e.Handled = true;
        var menu = new MenuFlyout();
        Ui.AddItem(menu, T("Privater Chat"), () => channel.Session.OpenQuery(user.Nick));
        Ui.AddItem(menu, T("Notiz …"), () => EditNote(channel.Session, user.Nick));
        AddDccItems(menu, channel, user.Nick);
        Command(menu, T("Whois"), "whois");
        Command(menu, T("Ping"), "ping");
        Command(menu, T("Version abfragen"), "ctcp", "VERSION");
        Command(menu, T("Slap!"), "slap");
        Command(menu, channel.Session.IsFriend(user.Nick) ? T("Von Freunden entfernen") : T("Zu Freunden hinzufügen"), "notify");
        Command(menu, T("Ignorieren"), "ignore");
        menu.Items.Add(new MenuFlyoutSeparator());
        var control = new MenuFlyoutSubItem { Text = T("Operator") };
        foreach (var (text, command) in new[] { (T("Op geben"), "op"), (T("Op nehmen"), "deop"), (T("Voice geben"), "voice"), (T("Voice nehmen"), "devoice"), (T("Kick"), "kick"), (T("Bann"), "ban") })
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) => await channel.Session.ExecuteAsync(channel, $"/{command} {user.Nick}");
            control.Items.Add(item);
        }
        menu.Items.Add(control);
        AddScriptItems(menu, MenuKind.Nicklist, channel, user.Nick);
        menu.ShowAt(element, e.GetPosition(element));

        void Command(MenuFlyout target, string text, string command, string argument = "") =>
            Ui.AddItem(target, text, async () => await channel.Session.ExecuteAsync(channel, $"/{command} {user.Nick} {argument}".TrimEnd()));
    }

    private void AddAttentionItems(MenuFlyout menu, Conversation conversation)
    {
        var choices = new MenuFlyoutSubItem { Text = T("Benachrichtigen") };
        foreach (var (text, level) in conversation.Kind == ConversationKind.Channel
            ? new[] { (T("Bei Erwähnungen"), AttentionLevel.Normal), (T("Bei jeder Nachricht"), AttentionLevel.All), (T("Stumm"), AttentionLevel.Muted) }
            : [(T("Bei jeder Nachricht"), AttentionLevel.Normal), (T("Stumm"), AttentionLevel.Muted)])
        {
            var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = conversation.Attention == level };
            item.Click += (_, _) =>
            {
                conversation.Attention = level;
                if (level == AttentionLevel.Muted) Seen(conversation);
                var levels = _networks[conversation.Session].Network.Attention;
                var key = conversation.Session.Features.Fold(conversation.Name);
                if (level == AttentionLevel.Normal) levels.Remove(key);
                else levels[key] = level;
                _settings.Save();
            };
            choices.Items.Add(item);
        }
        menu.Items.Add(choices);
    }

    public async void ManageChannel(Conversation channel)
    {
        if (!_networks.TryGetValue(channel.Session, out var entry)) return;
        var key = channel.Session.Features.Fold(channel.Name);
        var dialog = new ModerationDialog(channel, entry.Network.Guards.GetValueOrDefault(key) ?? new());
        await ShowAsync(dialog);
        if (dialog.WantsServices)
        {
            ManageServices(channel.Session, channel.Name);
            return;
        }
        if (dialog.Guard is not { } guard || !_networks.TryGetValue(channel.Session, out entry)) return;
        entry.Network.Guards[key] = guard;
        _settings.Save();
    }

    /// <param name="channel">Mit Channel öffnet sich gleich dessen Seite.</param>
    private async void ManageServices(IrcSession session, string? channel = null) => await ShowAsync(new ServicesDialog(session, channel,
        channel ?? (Current is { Kind: ConversationKind.Channel } current && current.Session == session ? current.Name : ""),
        password => RememberPasswordAsync(session, password)));

    /// <summary>Trägt ein geändertes Kontopasswort im Client nach.</summary>
    /// <returns>Was damit geschehen ist.</returns>
    private async Task<string> RememberPasswordAsync(IrcSession session, string password)
    {
        session.ChangeAccountPassword(password);
        if (!_networks.TryGetValue(session, out var entry)) return "";
        _networks[session] = (entry.Network, entry.Options with { AccountPassword = password });
        if (entry.Network.PasswordId is not { Length: > 0 } id) return T("Der Client nutzt das neue Passwort bis zum Beenden. Gib es beim nächsten Start im Verbindungsdialog ein.");
        try
        {
            await Task.Run(() => (SavedPasswords.Load(id) with { Account = password }).Save(id));
            return T("Das neue Passwort ist gespeichert.");
        }
        catch (IOException ex) { return ex.Message; }
    }

    private async void ManageBouncer(IrcSession session)
    {
        if (!_networks.TryGetValue(session, out var entry)) return;
        var (network, options) = entry;
        var login = NetworkSettings.BouncerLogin(options.Account);
        // Neue Einträge gehen nur, wenn dieser sich mit Zertifikat anmeldet, wie nach dem Koppeln. Sonst fehlte ihnen das Passwort.
        Action<string, string>? add = login.Length == 0 || !network.UseCertificate ? null : (name, nick) =>
        {
            var copy = network.Copy();
            copy.Name = $"{name} ({network.Host})";
            copy.Nick = nick;
            copy.Account = $"{login.Split('/')[0]}/{name}";
            (copy.Channels, copy.PasswordId, copy.Friends, copy.Attention, copy.Notes, copy.Guards) = ("", "", [], [], [], []);
            if (_settings.Networks.Any(n => n.Host == copy.Host && n.Port == copy.Port && NetworkSettings.BouncerLogin(n.Account) == NetworkSettings.BouncerLogin(copy.Account))) return;
            _settings.Networks.Add(copy);
            _settings.Save();
            Connect(copy, copy.ToOptions(accountPassword: options.AccountPassword));
        };
        var suffix = login.Length > 0 ? login[(login.IndexOf('/') + 1)..] : null;
        Action<string, string?>? move = login.Length == 0 ? null : (name, newName) =>
            MoveBouncerEntries(network.Host, network.Port, login.Split('/')[0], name, newName);
        // Ein Eintrag ohne Netz im Konto (nach dem Koppeln vor dem ersten Netz) bekommt es dazu.
        Action<string, string>? first = login.Length > 0 ? null : (name, nick) => EnterFirstNetwork(session, name, nick);
        await ShowAsync(new BouncerDialog(session, suffix, add, move, first));
    }

    private async void EnterFirstNetwork(IrcSession session, string name, string nick)
    {
        if (!_networks.TryGetValue(session, out var connected)) return;
        var (network, options) = connected;
        var account = options.Account;
        bool Matches(NetworkSettings n) => n.Host == network.Host && n.Port == network.Port && n.Account == network.Account;
        await RemoveSessionAsync(session);
        var entry = _settings.Networks.FirstOrDefault(Matches) ?? network;
        // Meldet sich der Eintrag mit einem Serverpasswort an, findet der Bouncer das einzige Netz auch so.
        if (account.Length > 0)
        {
            if (entry.Name == $"Bouncer ({entry.Host})") entry.Name = $"{name} ({entry.Host})";
            (entry.Account, entry.Nick) = ($"{account}/{name}", nick);
            _settings.Save();
        }
        Connect(entry, entry.ToOptions(options.ServerPassword, options.AccountPassword));
    }

    /// <summary>Ein Netz wurde beim Bouncer umbenannt oder entfernt: Einträge und Verbindungen im Client ziehen nach.</summary>
    private async void MoveBouncerEntries(string host, int port, string user, string name, string? newName)
    {
        var login = $"{user}/{name}".ToLowerInvariant();
        bool Matches(NetworkSettings n) => n.Host == host && n.Port == port && NetworkSettings.BouncerLogin(n.Account) == login;

        var entries = _settings.Networks.Where(Matches).ToList();
        var connected = _networks.Where(s => Matches(s.Value.Network)).ToList();
        foreach (var (session, _) in connected) await RemoveSessionAsync(session);
        foreach (var entry in entries)
        {
            if (newName is null) _settings.Networks.Remove(entry);
            else
            {
                entry.Account = $"{user}/{newName}";
                if (entry.Name.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase)) entry.Name = newName + entry.Name[name.Length..];
            }
        }
        _settings.Save();
        if (newName is null) return;
        foreach (var (_, (entry, options)) in connected)
            Connect(entry, entry.ToOptions(options.ServerPassword, options.AccountPassword) with { Account = $"{user}/{newName}" });
    }

    private async void EditNote(IrcSession session, string nick)
    {
        if (!_networks.TryGetValue(session, out var entry)) return;
        var key = session.Features.Fold(nick);
        var dialog = new NoteDialog(nick, entry.Network.Notes.GetValueOrDefault(key, ""));
        await ShowAsync(dialog);
        if (dialog.Note is not { } note || !_networks.TryGetValue(session, out entry)) return;
        if (note.Length == 0) entry.Network.Notes.Remove(key);
        else entry.Network.Notes[key] = note;
        _settings.Save();
        UsersView.ItemsSource = null; // Zeichnet die Notizsymbole neu.
        UsersView.ItemsSource = _userGroups;
        foreach (var view in AllViews) view.UpdateHeader();
    }

    private void AddDccItems(MenuFlyout menu, Conversation window, string nick)
    {
        Ui.AddItem(menu, T("Datei senden …"), () => PickAndSend(window, nick));
        Ui.AddItem(menu, T("Direktchat (DCC)"), async () => await window.Session.ExecuteAsync(window, $"/!dcc chat {nick}"));
    }

    private async void PickAndSend(Conversation window, string nick)
    {
        try
        {
            if (await Ui.PickFileAsync("*") is { } path) await window.Session.ExecuteAsync(window, $"/!dcc send {nick} {path}");
        }
        catch (Exception ex) // Je nach Linux-Desktop fehlt der Dateidialog, und der Fehlertyp ist nicht festgelegt.
        {
            window.Lines.Add(new(LineKind.Error, "", T("Der Dateidialog lässt sich nicht öffnen ({0}). Nutze stattdessen: /dcc send {1} Pfad", ex.Message, nick)));
        }
    }

    private async void OnTransferAccept(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DccTransfer transfer }) await transfer.AcceptAsync();
    }

    private void OnTransferCancel(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DccTransfer transfer }) return;
        if (transfer.State is DccState.Offered or DccState.Waiting or DccState.Running) transfer.Cancel();
        else transfer.Session.Transfers.Remove(transfer);
    }

    private void OnTransferFolder(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DccTransfer transfer }) Ui.OpenFolder(Path.GetDirectoryName(transfer.Path)!);
    }

    private void AddScriptItems(MenuFlyout menu, MenuKind kind, Conversation window, string nick)
    {
        var items = _scripts.MenuItems(kind).ToList();
        if (items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var (title, run) in items)
        {
            if (title == "-") menu.Items.Add(new MenuFlyoutSeparator());
            else Ui.AddItem(menu, title, () => run(window, nick));
        }
    }
}
