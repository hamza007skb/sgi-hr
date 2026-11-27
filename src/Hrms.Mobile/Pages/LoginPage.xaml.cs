using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public partial class LoginPage : AppPage
{
    private readonly Session _session;
    private readonly ApiClient _api;
    private readonly PushService _push;
    private bool _checked;

    public LoginPage(Session session, ApiClient api, PushService push)
    {
        InitializeComponent();
        (_session, _api, _push) = (session, api, push);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Server.Text = _session.ServerUrl;
        // Most launches restore a saved session and never show the form: the logo and progress bar
        // cover it until they move on to Today.
        if (!_checked)
        {
            _checked = true;
            _ = SweepAsync(StartupBar, () => Startup.IsVisible);
            await _session.LoadAsync();
            if (_session.IsSignedIn)
            {
                await Shell.Current.GoToAsync("//main/home");
                await _push.TryOpenPendingAsync(); // a notification tap that launched the app
                Startup.IsVisible = false; // so the form shows if they sign out later
                return;
            }
        }
        Startup.IsVisible = false;
        Email.Text ??= _session.Me?.Email;
    }

    /// <summary>A progress bar sweeping across while something runs that can't say how far along it is.</summary>
    private static async Task SweepAsync(ProgressBar bar, Func<bool> running)
    {
        while (running())
        {
            bar.Progress = 0;
            await bar.ProgressTo(1, 900, Easing.CubicInOut);
        }
    }

    private async void OnSignIn(object? sender, EventArgs e)
    {
        ErrorLabel.IsVisible = false;
        if (string.IsNullOrWhiteSpace(Email.Text) || string.IsNullOrEmpty(Password.Text))
        {
            ShowError("Enter your email and password.");
            return;
        }
        if (ChangePanel.IsVisible)
        {
            if (string.IsNullOrEmpty(NewPassword.Text) || NewPassword.Text.Length < 8) { ShowError("Choose a new password of at least 8 characters."); return; }
            if (NewPassword.Text != ConfirmPassword.Text) { ShowError("The two new passwords don't match."); return; }
            if (NewPassword.Text == Password.Text) { ShowError("Choose a password different from the one you were sent."); return; }
        }
        _session.ServerUrl = Server.Text ?? "";
        SignInButton.IsEnabled = false;
        Loading = true;
        _ = SweepAsync(SignInBar, () => Loading);
        try
        {
            if (ChangePanel.IsVisible)
            {
                // From here on the new password is the password, whatever happens next (e.g. a two-step code).
                var chosen = NewPassword.Text!;
                await _api.ChangePasswordAsync(Email.Text, Password.Text, chosen);
                Password.Text = chosen;
                ShowChangePanel(false);
            }
            else await _api.LoginAsync(Email.Text, Password.Text, CodePanel.IsVisible ? Code.Text : null);
            Password.Text = "";
            Code.Text = "";
            CodePanel.IsVisible = false;
            await Shell.Current.GoToAsync("//main/home");
            await _push.TryOpenPendingAsync();
            _ = _push.RegisterAsync(); // asks for notification permission now, while the person is looking
        }
        catch (ApiException ex) when (ex.Code == Hrms.Core.Contracts.ApiErrorCodes.PasswordChangeRequired)
        {
            // Signing in with a password an administrator chose: ask for their own before going on.
            ShowChangePanel(true);
            NewPassword.Focus();
        }
        catch (ApiException ex) when (ex.TwoFactorRequired)
        {
            // The password was right: show the code box and ask again, keeping what was typed.
            var first = !CodePanel.IsVisible;
            CodePanel.IsVisible = true;
            if (!first) ShowError(ex.Message);
            Code.Text = "";
            Code.Focus();
        }
        catch (ApiException ex) { ShowError(ex.Message); }
        finally
        {
            Loading = false;
            SignInButton.IsEnabled = true;
        }
    }

    private void ShowChangePanel(bool show)
    {
        ChangePanel.IsVisible = show;
        (NewPassword.Text, ConfirmPassword.Text) = ("", "");
        SignInButton.Text = show ? "Save password and sign in" : "Sign in";
        if (show) ErrorLabel.IsVisible = false;
    }

    private async void OnForgotPassword(object? sender, TappedEventArgs e)
    {
        var email = await DisplayPromptAsync("Forgot your password?", "Enter the email you sign in with. We'll send a link to choose a new password.",
            "Send link", "Cancel", "you@company.com", keyboard: Keyboard.Email, initialValue: Email.Text ?? "");
        if (string.IsNullOrWhiteSpace(email)) return;
        _session.ServerUrl = Server.Text ?? "";
        Loading = true;
        try { await DisplayAlertAsync("Check your email", await _api.ForgotPasswordAsync(email), "OK"); }
        catch (ApiException ex) { await DisplayAlertAsync("Couldn't send the link", ex.Message, "OK"); }
        finally { Loading = false; }
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorLabel.IsVisible = true;
    }
}
