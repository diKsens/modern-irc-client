using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;

var process = Process.Start(new ProcessStartInfo(Path.GetFullPath(args[0])) { UseShellExecute = false })!;
using var automation = new UIA3Automation();
try
{
    Thread.Sleep(10000);
    var app = FlaUI.Core.Application.Attach(process);
    var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(20))!;
    Dump(window, 0);
}
finally { process.Kill(); }

static void Dump(AutomationElement element, int depth)
{
    var p = element.Properties;
    Console.WriteLine($"{new string(' ', depth * 2)}{p.ControlType.ValueOrDefault} name='{p.Name.ValueOrDefault}' id='{p.AutomationId.ValueOrDefault}' class='{p.ClassName.ValueOrDefault}' {element.BoundingRectangle}");
    foreach (var child in element.FindAllChildren()) Dump(child, depth + 1);
}
