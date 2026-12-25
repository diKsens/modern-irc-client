namespace IrcClient;

// Bilder und lange Texte teilen: hochladen und nur den Link senden.
public sealed partial class ChatView
{
    private bool CanShare => Host.Settings.ShareUploads && _current is { Kind: not ConversationKind.Status };

    public void UpdateShareButton() => ShareButton.Visibility = Ui.Show(CanShare);

    private async void OnShareImage(object sender, RoutedEventArgs e)
    {
        if (_current is not { } current || Host.IsDialogOpen || !await HasServerAsync(current, forText: false)) return;
        string? path;
        try { path = await Ui.PickFileAsync(".png", ".jpg", ".jpeg", ".gif", ".webp"); }
        catch (Exception ex) // Je nach Linux-Desktop fehlt der Dateidialog, und der Fehlertyp ist nicht festgelegt.
        {
            current.AddError(T("Der Dateidialog lässt sich nicht öffnen ({0}). Kopiere das Bild und füge es mit Strg+V ein.", ex.Message));
            return;
        }
        if (path is not null) await ShareImageAsync(current, () => ClipboardImage.ReadFileAsync(path));
    }

    private async Task ShareClipboardAsync(Conversation target)
    {
        if (!Host.IsDialogOpen && await HasServerAsync(target, forText: false)) await ShareImageAsync(target, ClipboardImage.ReadAsync);
    }

    private (string Id, UploadServer Server)? FindServer(bool forText) =>
        Host.UploadServers.Find(forText ? Host.Settings.TextServer : Host.Settings.ImageServer, forText);

    /// <summary>Beim ersten Mal muss der Nutzer einen Server einrichten.</summary>
    private async Task<bool> HasServerAsync(Conversation target, bool forText)
    {
        if (FindServer(forText) is null) await Host.ShowDialogAsync(new UploadServersDialog(Host.UploadServers, Host.Settings), XamlRoot!);
        return _current == target && FindServer(forText) is not null;
    }

    private async Task ShareImageAsync(Conversation target, Func<Task<byte[]>> read)
    {
        CleanImage image;
        try
        {
            var data = await read();
            image = await Task.Run(() => CleanImage.From(data));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            target.AddError(T("Das Bild lässt sich nicht teilen: {0}", ex.Message));
            return;
        }
        if (Host.IsDialogOpen || FindServer(forText: false) is not { Server: var server }) return;

        var dialog = new ShareImageDialog(server, image, target);
        await Host.ShowDialogAsync(dialog, XamlRoot!);
        InputBox.Focus(FocusState.Programmatic);
        if (dialog.Result is { } uploaded) await SendLinkAsync(target, server, uploaded, dialog.SendsLink);
    }

    /// <summary>Öffnet den Dialog für Texte mit dem, was im Eingabefeld steht.</summary>
    private async Task ShareTextAsync()
    {
        if (_current is not { } target || !CanShare || Host.IsDialogOpen || !await HasServerAsync(target, forText: true)) return;
        if (FindServer(forText: true) is not { Server: var server }) return;

        var original = IrcText.FromInput(InputBox.Text);
        var dialog = new ShareTextDialog(server, original, target);
        await Host.ShowDialogAsync(dialog, XamlRoot!);
        InputBox.Focus(FocusState.Programmatic);
        if (dialog.Result is not { } uploaded) return;
        // Der Text ist jetzt auf dem Server, im Eingabefeld hat er nichts mehr zu suchen.
        if (_current == target && IrcText.FromInput(InputBox.Text) == original)
        {
            SetInput("");
            if (original.Length > 0) _history.Add(original);
        }
        await SendLinkAsync(target, server, uploaded, dialog.SendsLink);
    }

    private async Task SendLinkAsync(Conversation target, UploadServer server, Uploaded uploaded, bool send)
    {
        Host.UploadServers.Remember(new(DateTime.Now, server.Name, uploaded.Link, uploaded.DeleteLink));
        if (send)
        {
            var reply = _current == target ? _replyTo : null;
            var message = reply is not null && target.MayQuote(reply) ? Embedded.FormatReply(reply, uploaded.Link) : uploaded.Link;
            if (message != uploaded.Link) SetReply(null);
            _followEnd = true;
            if (await target.Session.ExecuteAsync(target, message)) return;
        }
        // Der Link soll nicht verloren gehen, wenn er nicht gesendet wurde.
        if (_current != target) target.AddError(T("Der Link wurde nicht gesendet: {0}", uploaded.Link));
        else Insert((InputBox.SelectionStart > 0 && !char.IsWhiteSpace(InputBox.Text[InputBox.SelectionStart - 1]) ? " " : "") + uploaded.Link);
    }
}
