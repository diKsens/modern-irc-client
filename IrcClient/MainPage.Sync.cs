using System.Text.Json;
using IrcClient.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IrcClient;

/// <summary>Gleicht Einstellungen über den eigenen Bouncer ab, wenn der Nutzer das will.</summary>
public sealed partial class MainPage
{
    private const string FoldersItem = "ordner", ShortcutsItem = SyncReview.Shortcuts;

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
            var changed = await new SettingsSync(AppSettings.Folder).RunAsync(extra, request => bouncer.ExchangeSyncAsync(request), ConfirmSyncAsync);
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

    /// <returns>Null, wenn nicht gefragt werden konnte, dann kommt die Frage beim nächsten Abgleich wieder.</returns>
    private async Task<bool?> ConfirmSyncAsync(IReadOnlyList<string> additions)
    {
        while (_dialogOpen && !_quitting) await Task.Delay(200);
        if (_quitting) return null;
        bool? answer = null;
        var text = T("Über den Bouncer kommen neue Befehle auf Tasten oder neue Seiten für die Vorschau. Übernimm sie nur, wenn du sie selbst auf einem anderen Gerät angelegt hast.")
            + "\n\n" + string.Join('\n', additions);
        var dialog = new ContentDialog
        {
            Title = T("Neues aus dem Abgleich"), PrimaryButtonText = T("Übernehmen"),
            SecondaryButtonText = T("Meinen Stand behalten"), CloseButtonText = T("Später"),
            DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer { MaxHeight = 320, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } },
        };
        dialog.PrimaryButtonClick += (_, _) => answer = true;
        dialog.SecondaryButtonClick += (_, _) => answer = false;
        await ShowAsync(dialog);
        return answer;
    }
}
