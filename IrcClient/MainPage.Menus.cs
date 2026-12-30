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

/// <summary>Kontextmenüs und was sie auslösen.</summary>
public sealed partial class MainPage
{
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
