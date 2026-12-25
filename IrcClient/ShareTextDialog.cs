using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>Zeigt Text und Server, bevor etwas ins Netz geht, und lädt dann hoch.</summary>
public sealed class ShareTextDialog : ContentDialog
{
    private static readonly Uploader Uploader = new();

    private readonly UploadServer _server;
    private readonly CancellationTokenSource _cancel = new();
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 220, IsSpellCheckEnabled = false, VerticalContentAlignment = VerticalAlignment.Top,
        FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
    };
    private readonly ComboBox _format = new() { Header = T("Anzeigen als"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private bool _isRunning;

    public ShareTextDialog(UploadServer server, string text, Conversation target)
    {
        _server = server;
        Title = T("Text als Link an {0} senden?", target.Name.TrimStart('='));
        PrimaryButtonText = T("Senden");
        SecondaryButtonText = T("Nur Link einfügen");
        CloseButtonText = T("Abbrechen");
        DefaultButton = ContentDialogButton.None; // Enter fügt eine neue Zeile ein.

        _text.Text = text;
        _format.ItemsSource = TextFormat.All.Select(f => f.Name).ToList();
        _format.SelectedIndex = 0;
        var panel = new StackPanel
        {
            Spacing = 10, Width = 440,
            Children = { _text, _format, Text(T("Geht an {0}. Jeder mit dem Link kann den Text lesen, also keine Passwörter oder Schlüssel.", server.Host)) },
        };
        if (!server.IsEncrypted) panel.Children.Add(Text(T("Achtung: Die Verbindung zu diesem Server ist nicht verschlüsselt. Nutze das nur im eigenen Netz.")));
        if (target.Encryption != EncryptionState.Off) panel.Children.Add(Text(T("Achtung: Verschlüsselt ist nur der Link im Chat, nicht der Text auf dem Server.")));
        panel.Children.Add(_progress);
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel };

        PrimaryButtonClick += (_, e) => Start(e, sends: true);
        SecondaryButtonClick += (_, e) => Start(e, sends: false);
        Closed += (_, _) => _cancel.Cancel();
        Opened += (_, _) => _text.Focus(FocusState.Programmatic);
    }

    /// <summary>Der hochgeladene Text, null nach einem Abbruch.</summary>
    public Uploaded? Result { get; private set; }
    /// <summary>Ob der Link gleich gesendet oder nur eingefügt wird.</summary>
    public bool SendsLink { get; private set; }

    private async void Start(ContentDialogButtonClickEventArgs e, bool sends)
    {
        e.Cancel = true; // Offen bleiben, bis der Text oben ist.
        if (_isRunning) return;
        if (string.IsNullOrWhiteSpace(_text.Text))
        {
            Show(T("Gib zuerst einen Text ein."));
            return;
        }
        SetRunning(true);
        Show(T("Der Text wird hochgeladen …"));
        try
        {
            var result = await Uploader.UploadTextAsync(_server, _text.Text, TextFormat.All[Math.Max(0, _format.SelectedIndex)], _cancel.Token);
            (Result, SendsLink) = (result, sends);
            Hide();
        }
        catch (IOException ex) { Show(ex.Message); }
        catch (OperationCanceledException) { }
        finally { SetRunning(false); }
    }

    private void SetRunning(bool running)
    {
        _isRunning = running;
        IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = _text.IsEnabled = !running;
        _progress.Visibility = Ui.Show(running);
    }

    private void Show(string text)
    {
        _status.Text = text;
        _status.Visibility = Visibility.Visible;
        _status.StartBringIntoView();
    }

    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
