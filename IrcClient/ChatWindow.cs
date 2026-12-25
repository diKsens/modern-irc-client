namespace IrcClient;

/// <summary>Ein einzelner Chat in einem eigenen Fenster.</summary>
public sealed class ChatWindow
{
    private readonly Window _window = new();
    private readonly MediaOverlay _overlay = new();
    private bool _isClosed;

    public ChatWindow(ChatView view, ElementTheme theme)
    {
        View = view;
        Root = new ChatPage(view, _overlay) { RequestedTheme = theme };
        _overlay.Closed += view.FocusInput;
        PreviewView.OpenRequested += OnOpenRequested;
        _window.Content = Root;
        _window.Activated += (_, e) => view.IsWindowActive = e.WindowActivationState != WindowActivationState.Deactivated;
        _window.Closed += (_, _) =>
        {
            _isClosed = true;
            PreviewView.OpenRequested -= OnOpenRequested;
            Closed?.Invoke(this, EventArgs.Empty);
        };
        _window.AppWindow.Resize(new() { Width = 720, Height = 560 });
    }

    public event EventHandler? Closed;

    public ChatView View { get; }
    public FrameworkElement Root { get; }

    public void Activate()
    {
        _window.Title = $"{View.Conversation?.Name} – Modern IRC Client";
        _window.Activate();
    }

    public void Close()
    {
        if (!_isClosed) _window.Close();
    }

    private void OnOpenRequested(PreviewView sender, Preview preview)
    {
        if (sender.XamlRoot == Root.XamlRoot) _overlay.Open(preview);
    }
}
