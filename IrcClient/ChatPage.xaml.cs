namespace IrcClient;

/// <summary>Inhalt eines Chatfensters. Als XAML, weil nur dort der Hintergrund dem gewählten Theme folgt.</summary>
public sealed partial class ChatPage : Page
{
    public ChatPage(params UIElement[] layers)
    {
        InitializeComponent();
        foreach (var layer in layers) Stage.Children.Add(layer);
    }
}
