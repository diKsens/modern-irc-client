namespace IrcClient;

/// <summary>Die Reaktionen unter einer Nachricht. Ein Klick setzt dieselbe oder nimmt die eigene zurück.</summary>
public sealed class ReactionBar : StackPanel
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(ChatLine), typeof(ReactionBar), new PropertyMetadata(null));

    public static readonly DependencyProperty ReactionsProperty = DependencyProperty.Register(
        nameof(Reactions), typeof(object), typeof(ReactionBar), new PropertyMetadata(null, (d, _) => ((ReactionBar)d).Update()));

    public ReactionBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        Visibility = Visibility.Collapsed;
    }

    public static event Action<ChatLine, string>? Clicked;

    public ChatLine? Line { get => (ChatLine?)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    /// <summary>Die Liste der Reaktionen. Als object, weil x:Bind mit generischen Schnittstellen hier nicht umgehen kann.</summary>
    public object? Reactions { get => GetValue(ReactionsProperty); set => SetValue(ReactionsProperty, value); }

    private void Update()
    {
        Children.Clear(); // Zeilen werden beim Scrollen wiederverwendet.
        var reactions = Reactions as IReadOnlyList<Reaction> ?? [];
        Visibility = Ui.Show(reactions.Count > 0);
        foreach (var reaction in reactions)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            content.Children.Add(new TextBlock { Text = reaction.Emoji, FontFamily = Ui.EmojiFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = reaction.Nicks.Count.ToString(), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = content, Padding = new(7, 2, 7, 2), CornerRadius = new(10), MinHeight = 0, Margin = new(0, 3, 0, 2) };
            var nicks = string.Join(", ", reaction.Nicks);
            ToolTipService.SetToolTip(button, nicks);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, T("{0} von {1}", reaction.Emoji, nicks));
            button.Click += (_, _) =>
            {
                if (Line is { } line) Clicked?.Invoke(line, reaction.Emoji);
            };
            Children.Add(button);
        }
    }
}
