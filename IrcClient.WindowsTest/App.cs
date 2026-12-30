using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace IrcClient.WindowsTest;

/// <summary>Der laufende Client, bedient wie mit Maus und Tastatur. Gefunden wird über den sichtbaren Namen oder x:Name.</summary>
internal sealed class App : IDisposable
{
    private readonly UIA3Automation _automation = new();
    private readonly string _path;
    private Process? _process;
    private AutomationElement? _window;

    public App(string path) => _path = path;

    public AutomationElement Window => _window ?? throw new InvalidOperationException("Der Client läuft nicht.");
    public bool IsRunning => _process is { HasExited: false };

    public void Start()
    {
        _process = Process.Start(new ProcessStartInfo(_path) { UseShellExecute = false })!;
        Wait.Until("das Fenster des Clients erscheint", () =>
        {
            _process.Refresh();
            return _process.MainWindowHandle != IntPtr.Zero;
        }, 60);
        _window = _automation.FromHandle(_process.MainWindowHandle);
        // Auf dem kleinen Bildschirm des Build-Rechners liegt sonst ein Teil der Knöpfe außerhalb.
        _window.Patterns.Window.PatternOrDefault?.SetWindowVisualState(WindowVisualState.Maximized);
        _window.SetForeground();
        Wait.Until("die Oberfläche ist aufgebaut", () => TryFind("InputBox") is not null, 60);
    }

    /// <summary>Schließt wie über das X, damit der Client speichert und sich abmeldet.</summary>
    public void Close()
    {
        if (!IsRunning) return;
        _process!.CloseMainWindow();
        if (!_process.WaitForExit(20000)) throw new TimeoutException("Der Client beendet sich nicht.");
        _window = null;
    }

    public void Kill()
    {
        if (IsRunning) _process!.Kill(entireProcessTree: true);
        _window = null;
    }

    // ---- Finden ----

    public AutomationElement? TryFind(string nameOrId, ControlType? type = null)
    {
        var all = Window.FindAllDescendants(c => c.ByName(nameOrId).Or(c.ByAutomationId(nameOrId)));
        var fitting = type is null ? all : all.Where(e => e.Properties.ControlType.ValueOrDefault == type).ToArray();
        // Gleiche Namen gibt es auch in verdeckten Teilen, sichtbare gehen vor.
        return fitting.FirstOrDefault(e => !e.BoundingRectangle.IsEmpty) ?? fitting.FirstOrDefault();
    }

    public AutomationElement Find(string nameOrId, ControlType? type = null, int seconds = 20)
    {
        AutomationElement? found = null;
        Wait.Until($"„{nameOrId}“ ist da", () => (found = TryFind(nameOrId, type)) is not null, seconds);
        return found!;
    }

    public void Gone(string nameOrId, ControlType? type = null) =>
        Wait.Until($"„{nameOrId}“ ist weg", () => TryFind(nameOrId, type) is not { } e || e.BoundingRectangle.IsEmpty);

    /// <summary>Alles, was gerade an Text im Fenster steht.</summary>
    public string Text()
    {
        var text = new StringBuilder();
        foreach (var element in Window.FindAllDescendants())
        {
            text.AppendLine(element.Properties.Name.ValueOrDefault);
            if (element.Patterns.Value.PatternOrDefault is { } value) text.AppendLine(value.Value.ValueOrDefault);
        }
        return text.ToString();
    }

    public void Sees(string part, int seconds = 20) => Wait.Until($"„{part}“ steht im Fenster", () => Text().Contains(part, StringComparison.Ordinal), seconds);

    // ---- Bedienen ----

    public void Click(string nameOrId, ControlType? type = null) => Click(Find(nameOrId, type));

    public void Click(AutomationElement element)
    {
        Wait.Until($"„{element.Properties.Name.ValueOrDefault}“ ist bedienbar", () => element.IsEnabled);
        element.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        if (element.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
        else if (element.Patterns.SelectionItem.PatternOrDefault is { } item) item.Select();
        else if (element.Patterns.Toggle.PatternOrDefault is { } toggle) toggle.Toggle();
        else element.Click();
        Thread.Sleep(300);
    }

    /// <summary>Tippt wie ein Mensch, damit auch alles anspringt, was auf Tasten hört.</summary>
    public void Type(string nameOrId, string text) => Type(Find(nameOrId, ControlType.Edit), text);

    public void Type(AutomationElement box, string text)
    {
        box.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        box.Focus();
        Thread.Sleep(150);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Press(VirtualKeyShort.DELETE);
        Keyboard.Release(VirtualKeyShort.DELETE);
        Keyboard.Type(text);
        Thread.Sleep(300);
    }

    public void Press(VirtualKeyShort key)
    {
        Keyboard.Press(key);
        Keyboard.Release(key);
        Thread.Sleep(300);
    }

    /// <summary>Schreibt eine Nachricht in den offenen Chat.</summary>
    public void Send(string text)
    {
        Type("InputBox", text);
        Press(VirtualKeyShort.ENTER);
    }

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, nuint extra);

    /// <summary>
    /// Führt die Maus auf eine Stelle. Das Versetzen allein meldet der Oberfläche nichts, erst eine Bewegung wie vom Gerät.
    /// </summary>
    public void Hover(int x, int y)
    {
        const uint Move = 0x0001;
        Mouse.Position = new(x - 40, y);
        Thread.Sleep(100);
        for (var i = 0; i < 20; i++)
        {
            Mouse.Position = new(x - 40 + i * 2, y);
            mouse_event(Move, 1, 0, 0, 0);
            Thread.Sleep(20);
        }
        Thread.Sleep(600);
    }

    public void RightClick(AutomationElement element)
    {
        element.RightClick();
        Thread.Sleep(500);
    }

    /// <summary>Schließt, was von einem fehlgeschlagenen Schritt noch offen ist.</summary>
    public void CloseDialogs()
    {
        for (var i = 0; i < 4 && IsRunning; i++)
        {
            var close = TryFind("CloseButton", ControlType.Button);
            if (close is null || close.BoundingRectangle.IsEmpty) break;
            Click(close);
        }
        Press(VirtualKeyShort.ESCAPE);
    }

    // ---- Für die Fehlersuche ----

    public void Snapshot(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        using (var picture = Capture.Screen())
        {
            picture.ToFile(Path.Combine(folder, name + ".png"));
        }
        if (!IsRunning || _window is null) return;
        var tree = new StringBuilder();
        Dump(_window, 0, tree);
        File.WriteAllText(Path.Combine(folder, name + ".txt"), tree.ToString());
    }

    private static void Dump(AutomationElement element, int depth, StringBuilder into)
    {
        var p = element.Properties;
        into.AppendLine($"{new string(' ', depth * 2)}{p.ControlType.ValueOrDefault} name='{p.Name.ValueOrDefault}' id='{p.AutomationId.ValueOrDefault}' {element.BoundingRectangle}");
        foreach (var child in element.FindAllChildren()) Dump(child, depth + 1, into);
    }

    public void Dispose()
    {
        Kill();
        _automation.Dispose();
    }
}
