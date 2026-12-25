using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace IrcClient;

/// <summary>Emojis nach Kategorien, mit Suche und zuletzt benutzten.</summary>
public sealed partial class EmojiPicker : UserControl
{
    private const int MaxHits = 120;

    private IReadOnlyList<string> _recent = [];
    private List<Emoji> _shown = [];

    public EmojiPicker()
    {
        InitializeComponent();
        AddGroup("🕒", T("Zuletzt benutzt"), ShowRecent);
        foreach (var (id, name, icon) in Emojis.Groups) AddGroup(icon, name, () => Fill(name, Emojis.All.Where(e => e.Group == id)));
    }

    public event Action<Emoji>? Picked;

    public void Prepare(IReadOnlyList<string> recent)
    {
        _recent = recent;
        SearchBox.Text = "";
        ShowDefault();
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void AddGroup(string icon, string name, Action show)
    {
        var button = new Button { Content = new TextBlock { Text = icon, FontSize = 16, FontFamily = Ui.EmojiFont }, Width = 34, Height = 34, Padding = new(0), BorderThickness = new(0), Background = Ui.ItemBackground(false) };
        ToolTipService.SetToolTip(button, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            SearchBox.Text = "";
            show();
            SearchBox.Focus(FocusState.Programmatic);
        };
        GroupsPanel.Children.Add(button);
    }

    private void ShowDefault()
    {
        if (_recent.Count > 0) ShowRecent();
        else Fill(Emojis.Groups[0].Name, Emojis.All.Where(e => e.Group == Emojis.Groups[0].Id));
    }

    private void ShowRecent() => Fill(_recent.Count > 0 ? T("Zuletzt benutzt") : T("Noch keine Emojis benutzt"),
        _recent.Select(r => Emojis.All.FirstOrDefault(e => e.Text == r)).OfType<Emoji>());

    private void Fill(string title, IEnumerable<Emoji> emojis)
    {
        GroupTitle.Text = title;
        // Windows zeigt statt Länderflaggen nur Buchstaben.
        _shown = [.. emojis.Where(e => !e.IsCountryFlag || !OperatingSystem.IsWindows())];
        EmojiList.ItemsSource = _shown;
        Scroller.ChangeView(null, 0, null, true);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        if (query.Length > 0) Search(query);
        else if (GroupTitle.Text == T("Treffer") || GroupTitle.Text == T("Nichts gefunden")) ShowDefault();
    }

    private void Search(string query)
    {
        Fill(T("Treffer"), Emojis.Search(query).Take(MaxHits));
        if (_shown.Count == 0) GroupTitle.Text = T("Nichts gefunden");
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        if (e.Key != VirtualKey.Enter || query.Length == 0) return;
        e.Handled = true;
        Search(query); // Die Änderung am Text kommt eventuell erst nach der Taste an.
        if (_shown.Count > 0) Picked?.Invoke(_shown[0]);
    }

    private void OnEmojiClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Emoji emoji }) Picked?.Invoke(emoji);
    }
}
