using Avalonia;
using Avalonia.Media;

namespace K7Mix;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppLog.Initialize();
        if (BoxCommand.Run(args) is { } done) return done;

        if (!SingleInstance.TryAcquire())
            return 0;

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            AppLog.Info("K7 Mix closed normally");
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Error("K7 Mix could not start", ex);
            throw;
        }
        finally
        {
            SingleInstance.Release();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new FontManagerOptions { DefaultFamilyName = "avares://K7Mix/Assets/Fonts#Roboto" })
            .LogToTrace();
}
