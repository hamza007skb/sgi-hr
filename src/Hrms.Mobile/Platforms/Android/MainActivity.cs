using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Plugin.Firebase.CloudMessaging;

namespace Hrms.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
// Matches the click_action the server puts on every notification (PushSender.ClickAction). Without
// it Android finds no activity for the action and drops the tap; the notification still dismisses,
// so it looks as if the app opened and lost track of it.
[IntentFilter(new[] { ClickAction }, Categories = new[] { Intent.CategoryDefault })]
public class MainActivity : MauiAppCompatActivity
{
    public const string ClickAction = "HRMS_OPEN";

    // Both are needed so a tap raises NotificationTapped: OnCreate when the tap started the app,
    // OnNewIntent when it was already running in the background.
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        HandOver(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandOver(intent);
    }

    private static void HandOver(Intent? intent)
    {
        try { FirebaseCloudMessagingImplementation.OnNewIntent(intent); }
        catch (Exception) { /* Firebase isn't set up in this build */ }
    }
}
