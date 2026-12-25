using Uno.UI.Hosting;
using Velopack;

namespace IrcClient;

internal class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Muss vor allem anderen laufen: Der Installer startet den Client kurz für Einrichtung und Updates.
        VelopackApp.Build().Run();

        App.InitializeLogging();
        Texts.Use(AppSettings.ReadLanguage());

        var host = UnoPlatformHostBuilder.Create()
            .App(() => new App())
            .UseX11()
            .UseLinuxFrameBuffer()
            .UseMacOS()
            .UseWin32()
            .Build();

        host.Run();
    }
}
