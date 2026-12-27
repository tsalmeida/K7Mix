using Avalonia;
using Avalonia.Media;

namespace K7Mix;

internal static class Program
{
    /// <summary>Files that later launches were asked to open. Null only in the designer.</summary>
    public static HandOver? HandOver { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        AppLog.Initialize();
        if (BoxCommand.Run(args) is { } done) return done;

        // Full, because the window that opens it may be in another folder.
        var file = args.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        if (file is not null) file = Path.GetFullPath(file);
        if (!SingleInstance.TryAcquire(file))
            return 0;

        HandOver = new HandOver();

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
            HandOver.Dispose();
            SingleInstance.Release();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new FontManagerOptions { DefaultFamilyName = "avares://K7Mix/Assets/Fonts#Roboto" })
            .LogToTrace();
}
