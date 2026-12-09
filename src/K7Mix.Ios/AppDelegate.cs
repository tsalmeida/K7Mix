using AVFoundation;
using Foundation;
using UIKit;

namespace K7Mix.Ios;

[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
    public override UIWindow? Window { get; set; }

    private TapeListController? _list;

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSession.CategoryPlayback, out NSError? _);
        session.SetActive(true, out NSError? _);

        _list = new TapeListController();
        Window = new UIWindow(UIScreen.MainScreen.Bounds)
        {
            RootViewController = new UINavigationController(_list),
        };
        Window.MakeKeyAndVisible();
        return true;
    }

    /// <summary>"Open in K7 Mix" from Files, Mail or AirDrop.</summary>
    public override bool OpenUrl(UIApplication application, NSUrl url, NSDictionary options)
    {
        try { Library.Add(url); } catch { return false; }
        _list?.Reload();
        return true;
    }
}
