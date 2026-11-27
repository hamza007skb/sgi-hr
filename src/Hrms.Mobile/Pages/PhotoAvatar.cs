using Hrms.Mobile.Services;
using Microsoft.Maui.Controls.Shapes;

namespace Hrms.Mobile.Pages;

/// <summary>
/// The employee's round photo (initials when there's none), with a camera badge: tapping it
/// changes the photo. Follows <see cref="ProfilePhoto"/>, so Home and More always agree.
/// </summary>
public class PhotoAvatar : ContentView
{
    private readonly ProfilePhoto _photo;
    private readonly Border _circle;
    private readonly Label _initials;
    private readonly Image _image;

    public PhotoAvatar(ProfilePhoto photo, double size)
    {
        _photo = photo;
        _initials = new Label { FontSize = size * 0.36, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#3730A3"), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        _image = new Image { Aspect = Aspect.AspectFill, WidthRequest = size, HeightRequest = size, IsVisible = false };
        _circle = new Border
        {
            BackgroundColor = Color.FromArgb("#E0E7FF"), StrokeThickness = 0, StrokeShape = new Ellipse(), WidthRequest = size, HeightRequest = size,
            Content = new Grid { Children = { _initials, _image } }
        };
        var badge = new Border
        {
            BackgroundColor = Colors.White, Stroke = Color.FromArgb("#E2E8F0"), StrokeThickness = 1, StrokeShape = new Ellipse(),
            WidthRequest = 24, HeightRequest = 24, Padding = 4, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, -3, -3),
            Content = new Image { Source = "ic_camera.png" }
        };
        Content = new Grid { WidthRequest = size, HeightRequest = size, VerticalOptions = LayoutOptions.Start, Children = { _circle, badge } };
        SemanticProperties.SetDescription(this, "Profile photo. Tap to change it.");
        AutomationId = "profilephoto";

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { if (OwnerPage() is { } p) await _photo.ChangeAsync(p); };
        GestureRecognizers.Add(tap);

        // Only listens while on screen, so a page that's gone isn't kept alive by the service.
        Loaded += (_, _) => { _photo.Changed += OnChanged; Show(); _ = _photo.RefreshAsync(); };
        Unloaded += (_, _) => _photo.Changed -= OnChanged;
    }

    public string? FullName
    {
        set => _initials.Text = string.Concat((value ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    private void OnChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(Show);

    private void Show()
    {
        var bytes = _photo.Bytes;
        _image.Source = bytes is null ? null : ImageSource.FromStream(() => new MemoryStream(bytes));
        _image.IsVisible = bytes is not null;
        _initials.IsVisible = bytes is null;
    }

    private Page? OwnerPage()
    {
        Element? e = this;
        while (e is not null and not Microsoft.Maui.Controls.Page) e = e.Parent;
        return e as Microsoft.Maui.Controls.Page;
    }
}
