using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>Zeigt die Sicherheitsnummer eines verschlüsselten Chats zum Vergleichen.</summary>
public sealed class SafetyDialog : ContentDialog, ISmallDialog
{
    public SafetyDialog(string nick, string number, KeyTrust trust)
    {
        Title = T("Ist das wirklich {0}?", nick);
        PrimaryButtonText = T("Stimmt überein");
        if (trust == KeyTrust.Changed) SecondaryButtonText = T("Ohne Vergleich weiter");
        CloseButtonText = T("Schließen");
        DefaultButton = ContentDialogButton.Close;

        var groups = number.Split(' ');
        var rows = Enumerable.Range(0, 3).Select(i => string.Join("  ", groups.Skip(i * 4).Take(4)));
        Content = new StackPanel
        {
            Spacing = 12, MaxWidth = 420,
            Children =
            {
                Text((trust == KeyTrust.Changed ? T("Der Schlüssel von {0} ist ein anderer als beim letzten Mal. ", nick) : "")
                    + T("Vergleiche diese Nummer mit {0}, am besten am Telefon oder persönlich, nicht hier im Chat. Sehen beide dieselbe, liest niemand mit.", nick)),
                new TextBlock
                {
                    Text = string.Join('\n', rows), FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"), FontSize = 20, LineHeight = 30,
                    IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Center,
                },
                Text(trust == KeyTrust.Verified ? T("Du hast diese Nummer schon verglichen.") : T("Der Client merkt sich das und warnt, wenn sich der Schlüssel ändert.")),
            },
        };
        PrimaryButtonClick += (_, _) => IsVerified = true;
        SecondaryButtonClick += (_, _) => IsVerified = false;

        static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    }

    /// <summary>Ob verglichen wurde, null, wenn der Dialog nur geschlossen wurde.</summary>
    public bool? IsVerified { get; private set; }
}
