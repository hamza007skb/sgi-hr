using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Maui.Graphics.Platform;

namespace Hrms.Mobile.Services;

/// <summary>
/// The signed-in employee's profile photo, shown on Home and More. A copy is kept on the phone so
/// it shows at once, and offline; it's checked against the server now and then, since HR can
/// change it too. Changed by taking a picture with the camera or choosing one from the gallery.
/// </summary>
public class ProfilePhoto(Session session, ApiClient api)
{
    private const string Path = "me/photo";
    /// <summary>Plenty for an avatar, and small enough to send quickly on a mobile connection.</summary>
    private const int MaxSide = 800;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(2);

    private string? _owner;
    private DateTime _checkedUtc;

    /// <summary>The picture, or null when there's none (initials are shown).</summary>
    public byte[]? Bytes { get; private set; }

    public event EventHandler? Changed;

    private string Owner => $"{session.ServerUrl}|{session.Me?.Email}";

    private string FilePath => System.IO.Path.Combine(FileSystem.AppDataDirectory,
        "photo-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Owner)))[..16]);

    /// <summary>Shows the copy on the phone, then asks the server (at most every couple of minutes).</summary>
    public async Task RefreshAsync(bool force = false)
    {
        if (!session.IsSignedIn) return;
        if (_owner != Owner)
        {
            // First time, or someone else has signed in since.
            _owner = Owner;
            _checkedUtc = default;
            Set(File.Exists(FilePath) ? await File.ReadAllBytesAsync(FilePath) : null, save: false);
        }
        if (!force && DateTime.UtcNow - _checkedUtc < CheckEvery) return;
        _checkedUtc = DateTime.UtcNow;
        try { Set((await api.DownloadAsync(Path)).Bytes); }
        catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound) { Set(null); }
        catch (ApiException) { _checkedUtc = default; /* offline: keep what we have, try again next time */ }
    }

    /// <summary>Asks how: camera, gallery or remove. Then sends the picture and shows it.</summary>
    public async Task ChangeAsync(Page page)
    {
        const string camera = "Take a photo", gallery = "Choose from gallery", remove = "Remove photo";
        var choices = Bytes is null ? new[] { camera, gallery } : new[] { camera, gallery, remove };
        var choice = await page.DisplayActionSheetAsync("Profile photo", "Cancel", null, choices);
        try
        {
            switch (choice)
            {
                case camera: await SendAsync(page, fromCamera: true); break;
                case gallery: await SendAsync(page, fromCamera: false); break;
                case remove:
                    if (!await page.DisplayAlertAsync("Remove photo", "Remove your photo? Your initials are shown instead.", "Remove", "Cancel")) return;
                    await api.DeleteAsync(Path);
                    Set(null);
                    break;
            }
        }
        catch (ApiException ex) { await page.DisplayAlertAsync("Profile photo", ex.Message, "OK"); }
        catch (PermissionException) { await page.DisplayAlertAsync("Profile photo", "The app isn't allowed to use the camera. Allow it in the phone's settings, under Apps → SGI HRMS → Permissions.", "OK"); }
        catch (FeatureNotSupportedException) { await page.DisplayAlertAsync("Profile photo", "This phone can't do that. Choose a picture from the gallery instead.", "OK"); }
        catch (Exception) { await page.DisplayAlertAsync("Profile photo", "That picture couldn't be used. Try another one.", "OK"); }
    }

    private async Task SendAsync(Page page, bool fromCamera)
    {
        // Shrunk and turned the right way up by the picker, as the server keeps it as it is.
        var options = new MediaPickerOptions
        {
            Title = "Profile photo", SelectionLimit = 1, MaximumWidth = MaxSide, MaximumHeight = MaxSide, CompressionQuality = 85, RotateImage = true
        };
        FileResult? file;
        if (fromCamera)
        {
            if (!MediaPicker.Default.IsCaptureSupported) throw new FeatureNotSupportedException();
            if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted) throw new PermissionException("camera");
            file = await MediaPicker.Default.CapturePhotoAsync(options);
        }
        else file = (await MediaPicker.Default.PickPhotosAsync(options)).FirstOrDefault();
        if (file is null) return; // cancelled

        byte[] bytes;
        await using (var stream = await file.OpenReadAsync())
        using (var memory = new MemoryStream())
        {
            await stream.CopyToAsync(memory);
            bytes = memory.ToArray();
        }
        // The server takes JPG, PNG and WEBP. Anything else (HEIC from some cameras), or a picture
        // the picker didn't shrink, is redrawn here as a JPEG.
        var (ext, type) = Kind(bytes);
        if (ext is null || bytes.Length > 2 * 1024 * 1024)
        {
            using var image = PlatformImage.FromStream(new MemoryStream(bytes));
            var small = image.Width > MaxSide || image.Height > MaxSide ? image.Downsize(MaxSide, disposeOriginal: false) : image;
            try
            {
                using var output = new MemoryStream();
                await small.SaveAsync(output, ImageFormat.Jpeg, 0.85f);
                (bytes, ext, type) = (output.ToArray(), ".jpg", "image/jpeg");
            }
            finally { if (!ReferenceEquals(small, image)) small.Dispose(); }
        }

        page.IsBusy = true;
        try { await api.UploadAsync(Path, "photo", bytes, "photo" + ext, type!); }
        finally { page.IsBusy = false; }
        _checkedUtc = DateTime.UtcNow;
        Set(bytes);
    }

    /// <summary>What the picture really is, from its first bytes.</summary>
    private static (string? Ext, string? Type) Kind(byte[] b) => b switch
    {
        [0xFF, 0xD8, 0xFF, ..] => (".jpg", "image/jpeg"),
        [0x89, 0x50, 0x4E, 0x47, ..] => (".png", "image/png"),
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => (".webp", "image/webp"),
        _ => (null, null)
    };

    private void Set(byte[]? bytes, bool save = true)
    {
        if (Bytes is null ? bytes is null : bytes is not null && Bytes.AsSpan().SequenceEqual(bytes)) return;
        Bytes = bytes;
        if (save)
        {
            try
            {
                if (bytes is null) File.Delete(FilePath);
                else File.WriteAllBytes(FilePath, bytes);
            }
            catch (IOException) { /* only a copy */ }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
