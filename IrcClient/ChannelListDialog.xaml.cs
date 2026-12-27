namespace IrcClient;

public sealed partial class ChannelListDialog : ContentDialog, ITallDialog
{
    private readonly IrcSession _session;
    private bool _complete;

    public ChannelListDialog(IrcSession session)
    {
        _session = session;
        InitializeComponent();
        CountText.Text = T("Liste wird geladen …");
        session.ChannelListChanged += OnListChanged;
        PrimaryButtonClick += (_, _) => ChannelToJoin = SelectedChannel;
        Closed += (_, _) => session.ChannelListChanged -= OnListChanged;
    }

    /// <summary>Der bestätigte Channel oder null, wenn der Dialog nur geschlossen wurde.</summary>
    public string? ChannelToJoin { get; private set; }

    private string? SelectedChannel => (ChannelsView.SelectedItem as ChannelListEntry)?.Name;

    private void OnListChanged(bool complete)
    {
        _complete = complete;
        if (complete) Show();
        else CountText.Text = T("Liste wird geladen … {0} Channels", _session.ChannelList.Count);
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_complete) Show();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => IsPrimaryButtonEnabled = SelectedChannel is not null;

    private void OnDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (SelectedChannel is not { } channel) return;
        ChannelToJoin = channel;
        Hide();
    }

    private void Show()
    {
        var filter = FilterBox.Text.Trim();
        var matches = _session.ChannelList
            .Where(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || c.Topic.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.Users).ToList();
        ChannelsView.ItemsSource = matches;
        CountText.Text = T("{0} von {1} Channels", matches.Count, _session.ChannelList.Count);
    }
}
