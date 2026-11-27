using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hrms.Core.Contracts;

namespace Hrms.Mobile.Services;

public sealed class ApiException(string message, HttpStatusCode? status = null, bool twoFactorRequired = false, string? code = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
    /// <summary>Password accepted; the server wants the authenticator code next.</summary>
    public bool TwoFactorRequired { get; } = twoFactorRequired;
    /// <summary>A reason the app acts on, from <see cref="ApiErrorCodes"/>.</summary>
    public string? Code { get; } = code;
}

/// <summary>
/// Thin wrapper over the server's /api/v1. Every failure becomes an <see cref="ApiException"/>
/// carrying a sentence fit to show the user. An expired access token is renewed with the refresh
/// token, quietly; only when that is refused (password changed, login switched off, signed out
/// elsewhere) is the user signed out and <see cref="SessionExpired"/> raised. Being offline never
/// signs anyone out. Every GET's answer is kept in <see cref="ApiCache"/>, so screens can show the
/// last one at once (<see cref="CachedAsync"/>); saving any change marks those answers out of date.
/// </summary>
public class ApiClient(Session session, ApiCache cache)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // Compressed answers: JSON shrinks several times over, which matters on a mobile connection.
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(25) };

    public event EventHandler? SessionExpired;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private static string DeviceName => $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();

    public async Task<LoginResponse> LoginAsync(string email, string password, string? code = null)
    {
        var request = new LoginRequest(email.Trim(), password, string.IsNullOrWhiteSpace(code) ? null : code.Trim(), StaySignedIn: true, DeviceName);
        var login = await ReadAsync<LoginResponse>(await SendAsync(HttpMethod.Post, "auth/login", request, authenticated: false));
        cache.Clear(); // possibly someone else on this phone
        await session.SignInAsync(login);
        return login;
    }

    /// <summary>Replaces a password an administrator chose with the user's own, and signs in.</summary>
    public async Task<LoginResponse> ChangePasswordAsync(string email, string currentPassword, string newPassword)
    {
        var login = await ReadAsync<LoginResponse>(await SendAsync(HttpMethod.Post, "auth/change-password",
            new ChangePasswordRequest(email.Trim(), currentPassword, newPassword, DeviceName), authenticated: false));
        cache.Clear();
        await session.SignInAsync(login);
        return login;
    }

    /// <summary>Asks for a reset link by email; the answer is the same whether or not the address has an account.</summary>
    public async Task<string> ForgotPasswordAsync(string email) =>
        (await ReadAsync<MessageResponse>(await SendAsync(HttpMethod.Post, "auth/forgot-password", new ForgotPasswordRequest(email.Trim()), authenticated: false))).Message;

    /// <summary>Signs out here and ends this phone's session on the server, so its refresh token is useless.</summary>
    public async Task SignOutAsync()
    {
        var refresh = session.RefreshToken;
        session.SignOut();
        cache.Clear();
        if (refresh is null) return;
        try { await SendAsync(HttpMethod.Post, "auth/logout", new RefreshRequest(refresh), authenticated: false); }
        catch (ApiException) { /* offline: the session expires on its own */ }
    }

    /// <summary>Hands this phone's Firebase token to the server, for the signed-in person's notifications.</summary>
    public async Task RegisterDeviceAsync(string token) =>
        await SendAsync(HttpMethod.Post, "devices", new RegisterDeviceRequest(token, DeviceInfo.Current.Platform.ToString().ToLowerInvariant(), DeviceName));

    /// <summary>Best effort: offline, the server forgets the token when Firebase reports it dead.</summary>
    public async Task TryUnregisterDeviceAsync(string token)
    {
        try { await SendAsync(HttpMethod.Post, "devices/remove", new UnregisterDeviceRequest(token)); }
        catch (ApiException) { }
    }

    /// <summary>Swaps the refresh token for a new access token. One at a time: screens often ask for data together.</summary>
    private async Task RefreshAsync(string? staleToken)
    {
        await _refreshGate.WaitAsync();
        try
        {
            if (session.Token != staleToken && session.HasValidToken) return; // another request already renewed it
            if (session.RefreshToken is not { } refresh) throw Expired();
            HttpResponseMessage response;
            try { response = await SendAsync(HttpMethod.Post, "auth/refresh", new RefreshRequest(refresh), authenticated: false); }
            catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized) { throw Expired(); }
            await session.SignInAsync(await ReadAsync<LoginResponse>(response));
        }
        finally { _refreshGate.Release(); }
    }

    private ApiException Expired()
    {
        session.SignOut();
        cache.Clear();
        SessionExpired?.Invoke(this, EventArgs.Empty);
        return new ApiException("Your session has ended. Please sign in again.", HttpStatusCode.Unauthorized);
    }

    public async Task<T> GetAsync<T>(string path) => (await FetchAsync<T>(path)).Value;

    /// <summary>Asks the server, keeps the answer in the cache, and returns it with its text (to tell whether anything changed).</summary>
    public async Task<(T Value, string Json)> FetchAsync<T>(string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null);
        var json = await response.Content.ReadAsStringAsync();
        var value = Parse<T>(json);
        cache.Put(CacheKey(path), json);
        return (value, json);
    }

    /// <summary>The last answer to this GET, with its text and age; null when there is none (or it no longer reads).</summary>
    public async Task<(T Value, string Json, TimeSpan Age)?> CachedAsync<T>(string path)
    {
        if (await cache.GetAsync(CacheKey(path)) is not var (json, age)) return null;
        try { return (Parse<T>(json), json, age); }
        catch (ApiException) { return null; }
    }

    /// <summary>
    /// Keeps an answer that came some other way (a punch returns the new day) as the last answer to
    /// this GET, so the screen opens on it next time instead of on what it showed before the change.
    /// </summary>
    public void Remember<T>(string path, T value) => cache.Put(CacheKey(path), JsonSerializer.Serialize(value, Json));

    private string CacheKey(string path) => $"{session.ServerUrl}|{session.Me?.Email}|{path}";

    private static T Parse<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, Json)!; }
        catch (JsonException) { throw new ApiException("The server sent a reply the app doesn't understand. Is the app up to date?"); }
    }

    public async Task<T> PostAsync<T>(string path, object? body) => await ReadAsync<T>(await SendAsync(HttpMethod.Post, path, body));

    public async Task PostAsync(string path, object? body) => await SendAsync(HttpMethod.Post, path, body);

    /// <summary>A file the server sends (a payslip PDF): its bytes and the name it suggests. Never cached.</summary>
    public async Task<(byte[] Bytes, string? FileName)> DownloadAsync(string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return (await response.Content.ReadAsByteArrayAsync(), name);
    }

    /// <summary>
    /// Punches are special: the server answers a refusal (outside the geofence, mock location…)
    /// with 422 and a full <see cref="PunchResponse"/>, which the screen shows rather than an error.
    /// </summary>
    public async Task<PunchResponse> PunchAsync(PunchRequest request)
    {
        var response = await SendAsync(HttpMethod.Post, "attendance/punch", request, allow: [HttpStatusCode.UnprocessableEntity]);
        return await ReadAsync<PunchResponse>(response);
    }

    /// <summary>Sends a file as a multipart form with one field (the profile photo).</summary>
    public async Task UploadAsync(string path, string field, byte[] bytes, string fileName, string contentType) =>
        await SendAsync(HttpMethod.Post, path, new FileUpload(field, bytes, fileName, contentType));

    public async Task DeleteAsync(string path) => await SendAsync(HttpMethod.Delete, path, null);

    /// <summary>A file to send. Kept as bytes, so the request can be built again if it has to be retried with a renewed token.</summary>
    private sealed record FileUpload(string Field, byte[] Bytes, string FileName, string ContentType)
    {
        public HttpContent ToContent()
        {
            var file = new ByteArrayContent(Bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(ContentType);
            return new MultipartFormDataContent { { file, Field, FileName } };
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, bool authenticated = true, HttpStatusCode[]? allow = null, bool retried = false)
    {
        if (authenticated && !session.HasValidToken && session.RefreshToken is not null) await RefreshAsync(session.Token);
        var sentToken = session.Token;
        if (!Uri.TryCreate($"{session.ServerUrl}/api/v1/{path}", UriKind.Absolute, out var uri))
            throw new ApiException("The server address isn't valid. Check it on the sign-in screen.");
        using var request = new HttpRequestMessage(method, uri);
        if (body is FileUpload upload) request.Content = upload.ToContent();
        else if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        if (authenticated && session.Token is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response;
        try { response = await Http.SendAsync(request); }
        catch (TaskCanceledException) { throw new ApiException("The server took too long to answer. Check your connection and try again."); }
        catch (HttpRequestException) { throw new ApiException(Connectivity.Current.NetworkAccess == NetworkAccess.Internet
            ? "Couldn't reach the server. It may be down, or the address may be wrong."
            : "You're offline. Connect to the internet and try again."); }

        if (response.IsSuccessStatusCode || allow?.Contains(response.StatusCode) == true)
        {
            // A saved change (leave applied, a punch, a review) can change what any screen shows.
            // Opening a payslip is a POST only to carry the date of birth; it changes nothing.
            if (method != HttpMethod.Get && authenticated && !path.StartsWith("devices") && !path.StartsWith("payslips/")) cache.MarkAllStale();
            return response;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized && authenticated)
        {
            // Refused before its time (server restarted with a new key, clock skew): renew once and try again.
            if (!retried && session.RefreshToken is not null)
            {
                await RefreshAsync(sentToken);
                return await SendAsync(method, path, body, authenticated, allow, retried: true);
            }
            throw Expired();
        }
        var (message, twoFactor, code) = await ErrorAsync(response);
        throw new ApiException(message, response.StatusCode, twoFactor, code);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.NoContent) return default!;
        try { return (await response.Content.ReadFromJsonAsync<T>(Json))!; }
        catch (JsonException) { throw new ApiException("The server sent a reply the app doesn't understand. Is the app up to date?"); }
    }

    private static async Task<(string Message, bool TwoFactorRequired, string? Code)> ErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>(Json);
            if (!string.IsNullOrWhiteSpace(error?.Error)) return (error.Error, error.TwoFactorRequired, error.Code);
        }
        catch (JsonException) { }
        return (response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "You don't have access to that.",
            HttpStatusCode.NotFound => "Not found.",
            >= HttpStatusCode.InternalServerError => "The server had a problem. Try again in a moment.",
            _ => $"Request failed ({(int)response.StatusCode})."
        }, false, null);
    }
}
