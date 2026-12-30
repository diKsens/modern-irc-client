using IrcClient.WindowsTest;

// Aufruf: <IrcClient.exe> <Ordner mit den gebauten Testservern> <Ordner für Protokoll und Bildschirmfotos>
var (client, built, output) = (Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModernIrcClient");
// Der Test richtet den Client neu ein. Auf einem Rechner mit echten Einstellungen darf er nie laufen.
if (Environment.GetEnvironmentVariable("CI") is null) { Console.Error.WriteLine("Nur im Build ausführen."); return 2; }
if (Directory.Exists(data)) Directory.Delete(data, true);

var work = Path.Combine(Path.GetTempPath(), "modern-irc-test-" + Guid.NewGuid().ToString("N"));
using var servers = new Servers(built, work, output);
using var app = new App(client);
using var scenario = new Scenario(app, servers, data, output);
var failed = scenario.Run();
return failed == 0 ? 0 : 1;
