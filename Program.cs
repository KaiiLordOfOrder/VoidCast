using System;
using Avalonia;
using Velopack;

namespace StreamerHub;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first so Velopack can apply updates & manage desktop shortcuts
        VelopackApp.Build().Run();

        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
