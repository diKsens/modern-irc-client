using System.Text.Json;
using IrcClient.Core;
using Microsoft.UI.Xaml;

namespace IrcClient;

/// <summary>Gleicht Einstellungen über den eigenen Bouncer ab, wenn der Nutzer das will.</summary>
public sealed partial class MainPage
{
    private const string FoldersItem = "ordner", ShortcutsItem = "kuerzel";

    private sealed record SyncedShortcuts(Dictionary<string, string> Keys, List<CommandShortcut> Commands);

    private readonly DispatcherTimer _syncTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private bool _syncing;

    private async void SyncSettings()
    {
        if (!_syncTimer.IsEnabled)
        {
            _syncTimer.Tick += (_, _) => SyncSettings();
            _syncTimer.Start();
        }
        if (_syncing || !_settings.SyncViaBouncer || _sessions.FirstOrDefault(s => s.OffersSync) is not { } bouncer) return;
        _syncing = true;
        try
        {
            var extra = new Dictionary<string, byte[]>
            {
                [FoldersItem] = JsonSerializer.SerializeToUtf8Bytes(_settings.Folders),
                [ShortcutsItem] = JsonSerializer.SerializeToUtf8Bytes(new SyncedShortcuts(_settings.Shortcuts, _settings.CommandShortcuts)),
            };
            var changed = await new SettingsSync(AppSettings.Folder).RunAsync(extra, request => bouncer.ExchangeSyncAsync(request));
            if (changed.Count == 0) return;
            if (changed.TryGetValue(FoldersItem, out var folders) && JsonSerializer.Deserialize<ChatFolders>(folders) is { } chats) _settings.Folders = chats;
            if (changed.TryGetValue(ShortcutsItem, out var shortcuts) && JsonSerializer.Deserialize<SyncedShortcuts>(shortcuts) is { Keys: { } keys, Commands: { } commands })
                (_settings.Shortcuts, _settings.CommandShortcuts) = (keys, commands);
            if (changed.ContainsKey("lesezeichen.json")) _bookmarks.Reload();
            _settings.Save();
            ApplySettings();
            RebuildSidebar();
        }
        // Ein Abgleich darf nie stören, beim nächsten Mal wird es wieder versucht.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            bouncer.Status.AddError(Core.Texts.T("Der Abgleich ist fehlgeschlagen.") + " " + ex.Message);
        }
        finally { _syncing = false; }
    }
}
