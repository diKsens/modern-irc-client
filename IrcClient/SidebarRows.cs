namespace IrcClient;

/// <summary>Ein Chat in der Chatliste. In einem Ordner steht sein Netz dabei.</summary>
public sealed record SidebarRow(Conversation Chat, string Network, Thickness Margin);

/// <summary>Überschrift eines Abschnitts in der Ordneransicht.</summary>
public sealed class SidebarHeader(ChatSection<Conversation> section, string title, bool collapsed) : Observable
{
    private int _unread;
    private bool _hasMention;

    public ChatSection<Conversation> Section { get; } = section;
    public string Title { get; } = title;
    public bool Collapsed { get; } = collapsed;
    /// <summary>Pfeil zum Auf- und Zuklappen, beim Rest gibt es nichts zu klappen.</summary>
    public string Glyph => Section.Kind == ChatSectionKind.Rest ? "" : Collapsed ? "\uE76C" : "\uE70D";

    /// <summary>Neues aus zugeklappten Chats. Aufgeklappt zeigt es jeder Chat selbst.</summary>
    public int Unread { get => _unread; private set => Set(ref _unread, value); }
    public bool HasMention { get => _hasMention; private set => Set(ref _hasMention, value); }

    public void Update()
    {
        if (!Collapsed) return;
        var loud = Section.Chats.Where(c => c.Attention != AttentionLevel.Muted).ToList();
        HasMention = loud.Any(c => c.HasMention);
        Unread = loud.Sum(c => c.Unread);
    }
}

/// <summary>Ein Hinweis, solange es weder Ordner noch Angeheftetes gibt.</summary>
public sealed record SidebarHint(string Text);

public sealed class SidebarTemplates : DataTemplateSelector
{
    public DataTemplate? Chat { get; set; }
    public DataTemplate? Header { get; set; }
    public DataTemplate? Hint { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        SidebarRow => Chat,
        SidebarHeader => Header,
        _ => Hint,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
