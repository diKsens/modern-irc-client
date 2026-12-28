namespace IrcClient;

public sealed class UserTemplates : DataTemplateSelector
{
    public DataTemplate? User { get; set; }
    public DataTemplate? Heading { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is UserHeading ? Heading : User;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
