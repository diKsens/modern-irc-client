namespace IrcClient;

/// <summary>Fragt nach dem Namen eines Ordners.</summary>
public sealed class FolderNameDialog : ContentDialog, ISmallDialog
{
    public FolderNameDialog(string title, string name)
    {
        Title = title;
        PrimaryButtonText = T("Speichern");
        CloseButtonText = T("Abbrechen");
        DefaultButton = ContentDialogButton.Primary;
        var text = new TextBox { Text = name, MaxLength = ChatFolders.MaxNameLength, Width = 320, PlaceholderText = T("z. B. Arbeit oder Spiele") };
        Content = text;
        PrimaryButtonClick += (_, _) => Result = text.Text;
        Opened += (_, _) =>
        {
            text.Focus(FocusState.Programmatic);
            text.SelectAll();
        };
    }

    /// <summary>Der eingegebene Name, null beim Abbrechen.</summary>
    public string? Result { get; private set; }
}
