using Microsoft.UI.Xaml.Markup;

namespace IrcClient;

/// <summary>Übersetzt Texte in XAML: <c>{local:T Text='Speichern'}</c>.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public string Text { get; set; } = "";

    protected override object ProvideValue() => T(Text);
}
