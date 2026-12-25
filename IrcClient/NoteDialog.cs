namespace IrcClient;

/// <summary>Eine private Notiz zu einem Nick. Sie bleibt auf diesem Rechner.</summary>
public sealed class NoteDialog : ContentDialog
{
    private readonly TextBox _text;

    public NoteDialog(string nick, string note)
    {
        Title = T("Notiz zu {0}", nick);
        PrimaryButtonText = T("Speichern");
        CloseButtonText = T("Abbrechen");
        DefaultButton = ContentDialogButton.None; // Enter fügt eine neue Zeile ein.
        _text = new TextBox { Text = note, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 1000, Width = 380, Height = 130, PlaceholderText = T("Nur für dich sichtbar") };
        Content = _text;
        PrimaryButtonClick += (_, _) => Note = _text.Text.Trim().ReplaceLineEndings("\n");
        Opened += (_, _) => _text.Focus(FocusState.Programmatic);
    }

    /// <summary>Der neue Text, leer zum Löschen, null beim Abbrechen.</summary>
    public string? Note { get; private set; }
}
