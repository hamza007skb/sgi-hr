using Android.App;
using Android.OS;
using Android.Runtime;

namespace Hrms.Mobile;

[Application]
public class MainApplication : MauiApplication
{
	/// <summary>
	/// Must match PushSender.AndroidChannelId on the server: Android 8+ silently drops a
	/// notification naming a channel that doesn't exist, which looks exactly like push being broken.
	/// </summary>
	public const string UpdatesChannelId = "hrms_updates";

	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	public override void OnCreate()
	{
		base.OnCreate();
		// While the app is open, the plugin builds the notification itself; without a channel Android
		// drops it ("No Channel found ... channelId=null"). Closed, Firebase uses the server's channel_id.
		try
		{
			Plugin.Firebase.CloudMessaging.FirebaseCloudMessagingImplementation.ChannelId = UpdatesChannelId;
			Plugin.Firebase.CloudMessaging.FirebaseCloudMessagingImplementation.SmallIconRef = Resource.Drawable.ic_notification;
		}
		catch (Exception) { /* Firebase isn't set up in this build */ }
		// Here rather than on first notification: one can arrive before the app has ever been opened.
		if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
		var channel = new NotificationChannel(UpdatesChannelId, "HR updates", NotificationImportance.High)
		{
			Description = "Leave and attendance decisions, requests waiting for your approval, and payslips ready.",
		};
		channel.EnableVibration(true);
		channel.SetShowBadge(true);
		((NotificationManager?)GetSystemService(NotificationService))?.CreateNotificationChannel(channel);
	}
}
