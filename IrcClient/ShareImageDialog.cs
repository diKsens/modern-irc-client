using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace IrcClient;

/// <summary>Zeigt Bild und Server, bevor etwas ins Netz geht, und lädt dann hoch.</summary>
public sealed class ShareImageDialog : ContentDialog
{
    private static readonly Uploader Uploader = new();

    private readonly UploadServer _server;
    private readonly CleanImage _image;
    private readonly CancellationTokenSource _cancel = new();
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Image _picture = new() { MaxHeight = 300, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
    private bool _isRunning;

    public ShareImageDialog(UploadServer server, CleanImage image, Conversation target)
    {
        _server = server;
        _image = image;
        Title = T("Bild an {0} senden?", target.Name.TrimStart('='));
        PrimaryButtonText = T("Senden");
        SecondaryButtonText = T("Nur Link einfügen");
        CloseButtonText = T("Abbrechen");
        DefaultButton = ContentDialogButton.Primary;

        var panel = new StackPanel
        {
            Spacing = 10, Width = 440,
            Children =
            {
                _picture,
                Text(T("{0}, geht an {1}. Jeder mit dem Link kann das Bild ansehen. Aufnahmeort, Kameradaten und Dateiname sind entfernt.", Ui.Size(image.Data.Length), server.Host)),
            },
        };
        if (!server.IsEncrypted) panel.Children.Add(Text(T("Achtung: Die Verbindung zu diesem Server ist nicht verschlüsselt. Nutze das nur im eigenen Netz.")));
        if (target.Encryption != EncryptionState.Off) panel.Children.Add(Text(T("Achtung: Verschlüsselt ist nur der Link im Chat, nicht das Bild auf dem Server.")));
        panel.Children.Add(_progress);
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel };

        PrimaryButtonClick += (_, e) => Start(e, sends: true);
        SecondaryButtonClick += (_, e) => Start(e, sends: false);
        Closed += (_, _) => _cancel.Cancel();
        Opened += (_, _) => ShowPicture();
    }

    /// <summary>Das hochgeladene Bild, null nach einem Abbruch.</summary>
    public Uploaded? Result { get; private set; }
    /// <summary>Ob der Link gleich gesendet oder nur eingefügt wird.</summary>
    public bool SendsLink { get; private set; }

    private async void ShowPicture()
    {
        try
        {
            var bitmap = new BitmapImage();
            using var stream = new MemoryStream(_image.Data);
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            _picture.Source = bitmap;
        }
        catch (Exception ex) // Je nach Plattform kommen beim Entpacken andere Fehler.
        {
            Show(T("Das Bild lässt sich nicht anzeigen ({0}).", ex.Message));
        }
    }

    private async void Start(ContentDialogButtonClickEventArgs e, bool sends)
    {
        e.Cancel = true; // Offen bleiben, bis das Bild oben ist.
        if (_isRunning) return;
        SetRunning(true);
        Show(T("Das Bild wird hochgeladen …"));
        try
        {
            var result = await Uploader.UploadAsync(_server, _image, _cancel.Token);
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
        IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = !running;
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
