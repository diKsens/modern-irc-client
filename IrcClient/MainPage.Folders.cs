using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml.Input;

namespace IrcClient;

/// <summary>Die Chatliste: nach Netzen oder in Ordnern.</summary>
public sealed partial class MainPage
{
    private readonly Dictionary<Conversation, ChatRef> _chatRefs = [];
    private readonly HashSet<Conversation> _watched = [];
    private List<SidebarHeader> _headers = [];
    private List<Conversation> _sidebarOrder = []; // Auch die zugeklappten, für das Weiterschalten.

    private ChatFolders Folders => _settings.Folders;

    /// <summary>null für den Serverstatus, der bleibt bei seinem Netz.</summary>
    private ChatRef? RefOf(Conversation chat) => chat.Kind != ConversationKind.Status && _networks.TryGetValue(chat.Session, out var entry)
        ? ChatRef.Of(entry.Network.Host, entry.Network.Port, chat.Session.Features.Fold(chat.Name)) : null;

    private void OnSidebarChatsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var removed in _watched.Where(c => !_conversations.Contains(c)).ToList())
        {
            removed.PropertyChanged -= OnSidebarChatChanged;
            _watched.Remove(removed);
            _chatRefs.Remove(removed);
        }
        foreach (var added in _conversations.Where(_watched.Add))
        {
            added.PropertyChanged += OnSidebarChatChanged;
            if (RefOf(added) is { } key) _chatRefs[added] = key;
        }
        RebuildSidebarSoon();
    }

    private bool _sidebarPending;

    /// <summary>Kommen viele Chats auf einmal, etwa vom Bouncer, wird die Liste nur einmal neu gebaut.</summary>
    private void RebuildSidebarSoon()
    {
        if (_sidebarPending) return;
        _sidebarPending = DispatcherQueue.TryEnqueue(() =>
        {
            _sidebarPending = false;
            RebuildSidebar();
        });
    }

    private void OnSidebarChatChanged(object? sender, PropertyChangedEventArgs e)
    {
        var chat = (Conversation)sender!;
        if (e.PropertyName is nameof(Conversation.Unread) or nameof(Conversation.HasMention) or nameof(Conversation.Attention))
        {
            foreach (var header in _headers) header.Update();
        }
        else if (e.PropertyName == nameof(Conversation.Name) && _chatRefs.TryGetValue(chat, out var old) && RefOf(chat) is { } now)
        {
            _chatRefs[chat] = now;
            if (Folders.Renamed(old, now)) _settings.Save();
            if (Folders.Enabled) RebuildSidebar();
        }
    }

    private void RebuildSidebar()
    {
        foreach (var chat in _conversations)
            if (RefOf(chat) is { } key) _chatRefs[chat] = key;

        var items = new List<object>();
        _headers = [];
        if (!Folders.Enabled)
        {
            _sidebarOrder = [.. _conversations];
            items.AddRange(_conversations.Select(c => new SidebarRow(c, "", Ui.Indent(c.Kind))));
        }
        else
        {
            var sections = Folders.Arrange<Conversation>(_conversations, RefOf);
            _sidebarOrder = [.. sections.SelectMany(s => s.Chats)];
            var isEmpty = Folders.Pinned.Count == 0 && Folders.Folders.Count == 0;
            foreach (var section in sections)
            {
                var (title, collapsed) = section.Kind switch
                {
                    ChatSectionKind.Pinned => (T("Angeheftet"), Folders.PinnedCollapsed),
                    ChatSectionKind.Folder => (section.Folder!.Name, section.Folder.Collapsed),
                    _ => (T("Übrige Chats"), false),
                };
                if (section.Kind != ChatSectionKind.Rest || (!isEmpty && section.Chats.Count > 0))
                {
                    var header = new SidebarHeader(section, title, collapsed);
                    header.Update();
                    _headers.Add(header);
                    items.Add(header);
                }
                if (collapsed) continue;
                items.AddRange(section.Chats.Select(c => section.Kind == ChatSectionKind.Rest
                    ? new SidebarRow(c, "", Ui.Indent(c.Kind))
                    : new SidebarRow(c, _sessions.Count > 1 && _networks.TryGetValue(c.Session, out var entry) ? entry.Network.Name : "", new(8, 0, 0, 0))));
            }
            if (isEmpty) items.Add(new SidebarHint(T("Rechtsklick auf einen Chat, um ihn anzuheften oder in einen Ordner zu legen.")));
        }
        ConversationsView.ItemsSource = items;
    }

    private void SaveFolders()
    {
        _settings.Save();
        RebuildSidebar();
    }

    // ---- Ansicht wählen ----

    private void OnSidebarViewClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        foreach (var (text, folders) in new[] { (T("Nach Netzen"), false), (T("In Ordnern"), true) })
        {
            var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = Folders.Enabled == folders };
            item.Click += (_, _) =>
            {
                Folders.Enabled = folders;
                SaveFolders();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Ui.AddItem(menu, T("Neuer Ordner …"), () => NewFolder(null));
        menu.ShowAt((FrameworkElement)sender);
    }

    private async void NewFolder(ChatRef? chat)
    {
        var dialog = new FolderNameDialog(T("Neuer Ordner"), "");
        await ShowAsync(dialog);
        if (dialog.Result is not { } name || Folders.Add(name) is not { } folder) return;
        if (chat is not null) Folders.Put(chat, folder);
        folder.Collapsed = false;
        Folders.Enabled = true; // Sonst wäre der neue Ordner nirgends zu sehen.
        SaveFolders();
    }

    private async void RenameFolder(ChatFolder folder)
    {
        var dialog = new FolderNameDialog(T("Ordner umbenennen"), folder.Name);
        await ShowAsync(dialog);
        if (dialog.Result is { } name && Folders.Rename(folder, name)) SaveFolders();
    }

    // ---- Menüs ----

    /// <summary>Anheften, Einordnen und Verschieben im Rechtsklickmenü eines Chats.</summary>
    private void AddFolderItems(MenuFlyout menu, Conversation chat)
    {
        if (!Folders.Enabled || RefOf(chat) is not { } key) return;
        if (menu.Items.Count > 0 && menu.Items[^1] is not MenuFlyoutSeparator) menu.Items.Add(new MenuFlyoutSeparator());
        var pinned = Folders.IsPinned(key);
        var current = Folders.FolderOf(key);
        Ui.AddItem(menu, pinned ? T("Nicht mehr anheften") : T("Anheften"), () =>
        {
            Folders.TogglePin(key);
            SaveFolders();
        });

        var move = new MenuFlyoutSubItem { Text = T("In Ordner") };
        foreach (var folder in Folders.Folders)
        {
            var item = new ToggleMenuFlyoutItem { Text = folder.Name, IsChecked = folder == current };
            item.Click += (_, _) =>
            {
                Folders.Put(key, folder == current ? null : folder);
                SaveFolders();
            };
            move.Items.Add(item);
        }
        if (Folders.Folders.Count > 0) move.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = T("Neuer Ordner …") };
        create.Click += (_, _) => NewFolder(key);
        move.Items.Add(create);
        menu.Items.Add(move);

        // Verschoben wird dort, wo der Chat gerade steht. Die Netzliste behält ihre Reihenfolge.
        if ((pinned ? Folders.Pinned : current?.Chats) is { } list)
        {
            var open = _chatRefs.Values.ToHashSet();
            foreach (var (text, step) in new[] { (T("Nach oben"), -1), (T("Nach unten"), 1) })
                Ui.AddItem(menu, text, () =>
                {
                    ChatFolders.Move(list, key, step, c => open.Contains(c) && (pinned || !Folders.IsPinned(c)));
                    SaveFolders();
                });
        }
        menu.Items.Add(new MenuFlyoutSeparator());
    }

    private void OnSidebarHeaderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarHeader { Section: var section } }) return;
        if (section.Folder is { } folder) folder.Collapsed = !folder.Collapsed;
        else if (section.Kind == ChatSectionKind.Pinned) Folders.PinnedCollapsed = !Folders.PinnedCollapsed;
        else return;
        SaveFolders();
    }

    private void OnSidebarHeaderRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarHeader { Section: var section } } element || section.Kind == ChatSectionKind.Rest) return;
        e.Handled = true;
        var menu = new MenuFlyout();
        var folder = section.Folder;
        Ui.AddItem(menu, T("Nach Name sortieren"), () =>
        {
            ChatFolders.SortByName(folder?.Chats ?? Folders.Pinned);
            SaveFolders();
        });
        if (folder is not null)
        {
            Ui.AddItem(menu, T("Nach oben"), () =>
            {
                Folders.Move(folder, -1);
                SaveFolders();
            });
            Ui.AddItem(menu, T("Nach unten"), () =>
            {
                Folders.Move(folder, 1);
                SaveFolders();
            });
            Ui.AddItem(menu, T("Umbenennen …"), () => RenameFolder(folder));
            Ui.AddItem(menu, T("Ordner löschen"), () =>
            {
                Folders.Folders.Remove(folder);
                SaveFolders();
            });
        }
        menu.ShowAt(element, e.GetPosition(element));
    }
}
