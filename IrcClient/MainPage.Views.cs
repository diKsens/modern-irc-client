using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using IrcClient.Scripting;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI.Core;

namespace IrcClient;

/// <summary>Welcher Chat wo zu sehen ist: aktive Ansicht, geteilte Ansicht und eigene Fenster.</summary>
public sealed partial class MainPage
{
    // ---- Aktuelles Fenster ----

    private void OnConversationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarRow { Chat: var conversation } }) return;
        if (Ui.IsDown(VirtualKey.Control)) OpenBeside(conversation);
        else Show(conversation);
    }

    /// <summary>Wechselt zum nächsten Chat, der nicht schon anderswo zu sehen ist.</summary>
    public void ShowNeighbour(ChatView view, int step)
    {
        if (view.Conversation is not { } current) return;
        var order = _sidebarOrder; // So, wie die Chatliste sie zeigt.
        for (var i = 1; i < order.Count; i++)
        {
            var next = order[((order.IndexOf(current) + step * i) % order.Count + order.Count) % order.Count];
            if (next.IsVisible) continue;
            Show(next, view);
            return;
        }
    }

    /// <summary>Der nächste Chat ab dieser Stelle nach oben, der noch nirgends zu sehen ist.</summary>
    private Conversation? FirstHidden(int index) =>
        _conversations.Take(Math.Max(0, index + 1)).Reverse().Concat(_conversations.Skip(Math.Max(0, index + 1))).FirstOrDefault(c => !c.IsVisible);

    /// <summary>Zeigt einen Chat in der aktiven Ansicht. Ist er schon irgendwo offen, wechselt nur der Fokus dorthin.</summary>
    private void Show(Conversation? conversation, ChatView? target = null)
    {
        if (conversation is not null && AllViews.FirstOrDefault(v => v.Conversation == conversation) is { } open)
        {
            if (_windows.FirstOrDefault(w => w.View == open) is { } window) window.Activate();
            else Activate(open);
            open.FocusInput();
            return;
        }
        var view = target ?? _active;
        view.Show(conversation);
        if (_windows.Any(w => w.View == view)) return;
        Activate(view);
        if (conversation is not null) view.FocusInput();
        UpdateActive();
    }

    private void Activate(ChatView view)
    {
        SetActiveConversation(view.Conversation);
        if (view == _active || !_views.Contains(view)) return;
        _active = view;
        UpdateActive();
    }

    /// <summary>Hierhin gehen Antworten auf Befehle wie /whois.</summary>
    private void SetActiveConversation(Conversation? conversation)
    {
        foreach (var session in _sessions) session.ActiveConversation = session == conversation?.Session ? conversation : null;
    }

    private void UpdateActive()
    {
        SetActiveConversation(Current);
        foreach (var conversation in _conversations) conversation.IsSelected = conversation == Current;
        foreach (var view in _views) view.SetEmphasis(_views.Count == 1 || view == _active);
        UpdateUsers();
        UpdateHeader();
        UpdateFriends();
    }

    // ---- Geteilte Ansicht und eigene Fenster ----

    private void OpenBeside(Conversation conversation)
    {
        if (_views.Count >= MaxPanes)
        {
            Show(conversation);
            return;
        }
        if (!Release(conversation)) return;
        var view = CreateView();
        view.HeaderEnd = MakeButtons(("\uE8A7", T("In eigenes Fenster verschieben"), () => OpenWindow(view.Conversation!)), ("\uE711", T("Ansicht schließen"), () => CloseView(view)));
        view.HasDivider = true;
        _views.Add(view);
        Panes.Children.Add(view);
        ArrangePanes();
        Show(conversation, view);
    }

    private void OpenWindow(Conversation conversation)
    {
        if (!Release(conversation)) return;
        var view = CreateView();
        var window = new ChatWindow(view, _theme);
        view.HeaderEnd = MakeButtons(("\uE90C", T("Zurück ins Hauptfenster"), () =>
        {
            window.Close();
            OpenBeside(conversation);
        }));
        _windows.Add(window);
        window.Closed += (_, _) =>
        {
            view.Close();
            _windows.Remove(window);
        };
        view.Show(conversation);
        window.Activate();
        view.FocusInput();
    }

    private ChatView CreateView()
    {
        var view = new ChatView { Host = this, IsWindowActive = IsWindowActive };
        view.Focused += Activate;
        view.ApplyShortcuts();
        view.Rebuild();
        return view;
    }

    /// <summary>Nimmt den Chat aus seiner bisherigen Ansicht. Die Hauptansicht zeigt dann einen anderen.</summary>
    private bool Release(Conversation conversation)
    {
        if (AllViews.FirstOrDefault(v => v.Conversation == conversation) is not { } view) return true;
        if (view != MainView)
        {
            CloseView(view);
            return true;
        }
        if (FirstHidden(_conversations.IndexOf(conversation) - 1) is not { } other) return false; // Es gibt nur diesen einen Chat.
        Show(other, MainView);
        return true;
    }

    private void CloseView(ChatView view)
    {
        if (_windows.FirstOrDefault(w => w.View == view) is { } window)
        {
            window.Close();
            return;
        }
        if (!_views.Remove(view)) return;
        Panes.Children.Remove(view);
        view.Close();
        ArrangePanes();
        if (_active == view) _active = MainView;
        UpdateActive();
        _active.FocusInput();
    }

    private void ArrangePanes()
    {
        Panes.ColumnDefinitions.Clear();
        for (var i = 0; i < _views.Count; i++)
        {
            Panes.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(_views[i], i);
        }
    }

    private static StackPanel MakeButtons(params (string Glyph, string Text, Action Run)[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (glyph, text, run) in buttons)
        {
            var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButton"] };
            ToolTipService.SetToolTip(button, text);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
            button.Click += (_, _) => run();
            panel.Children.Add(button);
        }
        return panel;
    }
}
