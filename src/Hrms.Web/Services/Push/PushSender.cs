using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Google.Apis.Auth.OAuth2;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Push;

/// <summary>
/// A notification for some logins' phones, sent with <see cref="CompanyId"/>'s own Firebase key.
/// <see cref="Route"/> says which screen a tap opens.
/// </summary>
public record PushNote(int CompanyId, IReadOnlyCollection<string> UserIds, string Title, string Body, string Route);

/// <summary>Where the app goes when a notification is tapped; the app knows the same names.</summary>
public static class PushRoutes
{
    public const string Approvals = "approvals", Leave = "leave", Attendance = "attendance", Payslips = "payslips";
    public const string Performance = "performance", Team = "team", Expenses = "expenses";
    /// <summary>One appraisal's form, opened at the step the person is on.</summary>
    public static string Appraisal(int id) => $"appraisal/{id}";
    public static string Peer(int id) => $"peer/{id}";
}

/// <summary>
/// Notifications waiting to go out. Callers only enqueue, so a slow or unreachable Firebase never
/// delays the action that caused the notification; <see cref="PushDispatcher"/> sends them.
/// Held in memory: a notification lost to a restart is acceptable, unlike an email.
/// </summary>
public sealed class PushQueue
{
    private readonly Channel<PushNote> _channel = Channel.CreateBounded<PushNote>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Enqueue(PushNote note)
    {
        if (note.UserIds.Count > 0) _channel.Writer.TryWrite(note);
    }

    public IAsyncEnumerable<PushNote> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);

    /// <summary>The next waiting notification, without waiting; for tests and diagnostics.</summary>
    public bool TryDequeue(out PushNote? note) => _channel.Reader.TryRead(out note);
}

/// <summary>What Firebase said when the settings page checked the key.</summary>
public record PushCheck(bool Ok, string Message);

/// <summary>
/// Sends through Firebase Cloud Messaging's HTTP v1 API, authenticating with the company's own
/// service-account key saved under Platform → Push notifications, never another company's. Inert for
/// a company whose push is off or that has no key.
/// Same approach as the SGI Helpdesk app, where it is proven in production.
/// </summary>
public sealed class PushSender(IServiceScopeFactory scopes, IDataProtectionProvider protection, IHttpClientFactory httpFactory, ILogger<PushSender> log)
{
    public const string AndroidChannelId = "hrms_updates";
    /// <summary>Matches the intent filter on the app's MainActivity, so a tap opens the app.</summary>
    public const string ClickAction = "HRMS_OPEN";
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";

    private sealed record ServiceAccount(string? type, string? project_id, string? client_email, string? private_key);
    private sealed record Loaded(bool Enabled, string? ProjectId, ServiceAccountCredential? Credential, string? Problem);

    /// <summary>Each company's key, read once.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Loaded> _loaded = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IDataProtector Protector => protection.CreateProtector("Hrms.PushSettings.ServiceAccount");

    /// <summary>Forget the cached keys; the settings page calls this on save.</summary>
    public void Changed() => _loaded.Clear();

    /// <summary>Reads a pasted or uploaded key file; the error says what's wrong with it, for the settings page.</summary>
    public static (string? ProjectId, string? ClientEmail, string? Error) Describe(string json)
    {
        try
        {
            var a = JsonSerializer.Deserialize<ServiceAccount>(json);
            if (a?.type != "service_account" || string.IsNullOrWhiteSpace(a.private_key) || string.IsNullOrWhiteSpace(a.client_email))
                return (null, null, "That isn't a Firebase service-account key. Download it from Firebase console → Project settings → Service accounts → Generate new private key. (google-services.json is a different file: it goes in the app.)");
            return (a.project_id, a.client_email, null);
        }
        catch (JsonException) { return (null, null, "That file isn't valid JSON."); }
    }

    /// <summary>Gets an access token from Google: proves the key, the project and the server clock are all right.</summary>
    public async Task<PushCheck> CheckAsync(int companyId, CancellationToken ct = default)
    {
        var loaded = await LoadAsync(companyId, ct);
        if (loaded.Problem is not null) return new(false, loaded.Problem);
        try
        {
            await loaded.Credential!.GetAccessTokenForRequestAsync(cancellationToken: ct);
            return new(true, $"Firebase accepted the key for project {loaded.ProjectId}.");
        }
        catch (Exception ex)
        {
            var inner = ex;
            while (inner.InnerException is not null) inner = inner.InnerException;
            // Google refuses tokens from a server whose clock is more than 5 minutes out ("invalid_grant").
            return new(false, inner.Message + (inner.Message.Contains("invalid_grant") || inner.Message.Contains("short-lived")
                ? " This usually means the server's clock is wrong: correct it (w32tm /resync) and try again." : ""));
        }
    }

    /// <summary>Sends one notification to each token with the company's key. Returns the tokens Firebase says are dead (app uninstalled, token rotated).</summary>
    public async Task<IReadOnlyList<string>> SendAsync(int companyId, IReadOnlyCollection<string> tokens, string title, string body, string route, CancellationToken ct = default)
    {
        if (tokens.Count == 0) return [];
        var loaded = await LoadAsync(companyId, ct);
        if (!loaded.Enabled || loaded.Credential is null)
        {
            log.LogDebug("Push is off for company {Company} ({Problem}); not sending '{Title}'.", companyId, loaded.Problem ?? "switched off", title);
            return [];
        }
        string accessToken;
        try { accessToken = await loaded.Credential.GetAccessTokenForRequestAsync(cancellationToken: ct); }
        catch (Exception ex) { log.LogError(ex, "Couldn't get a Firebase access token; notifications not sent."); return []; }

        var http = httpFactory.CreateClient();
        var dead = new List<string>();
        foreach (var token in tokens)
        {
            var payload = new
            {
                message = new
                {
                    token,
                    notification = new { title, body },
                    data = new { route },
                    android = new { priority = "high", notification = new { channel_id = AndroidChannelId, click_action = ClickAction } },
                }
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{loaded.ProjectId}/messages:send") { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            try
            {
                using var response = await http.SendAsync(request, ct);
                if (response.IsSuccessStatusCode) continue;
                var text = await response.Content.ReadAsStringAsync(ct);
                // UNREGISTERED / 404: the app was uninstalled or the token replaced; the device record goes.
                if (response.StatusCode == HttpStatusCode.NotFound || text.Contains("UNREGISTERED") || text.Contains("INVALID_ARGUMENT")) dead.Add(token);
                log.LogWarning("Firebase refused a notification for {Token}: {Status} {Body}", Redact(token), (int)response.StatusCode, text.Length > 300 ? text[..300] : text);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Sending a notification to {Token} failed.", Redact(token)); }
        }
        return dead;
    }

    private async Task<Loaded> LoadAsync(int companyId, CancellationToken ct)
    {
        if (_loaded.TryGetValue(companyId, out var cached)) return cached;
        await _gate.WaitAsync(ct);
        try
        {
            if (_loaded.TryGetValue(companyId, out var again)) return again;
            PushSettingsRecord? saved;
            using (var scope = scopes.CreateScope())
            await using (var db = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null)))
                saved = await db.PushSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
            return _loaded[companyId] = Build(saved);
        }
        finally { _gate.Release(); }
    }

    private Loaded Build(PushSettingsRecord? saved)
    {
        if (saved is null) return new(false, null, null, "Push notifications aren't set up for this company.");
        if (string.IsNullOrEmpty(saved.ProtectedSecret)) return new(saved.Enabled, saved.ProjectId, null, "No Firebase key has been saved yet.");
        string json;
        try { json = Protector.Unprotect(saved.ProtectedSecret); }
        catch (CryptographicException) { return new(saved.Enabled, saved.ProjectId, null, "The saved Firebase key can't be read on this server any more. Upload it again."); }
        var account = JsonSerializer.Deserialize<ServiceAccount>(json)!;
        var credential = new ServiceAccountCredential(new ServiceAccountCredential.Initializer(account.client_email!)
        {
            ProjectId = account.project_id, Scopes = [Scope]
        }.FromPrivateKey(account.private_key!));
        return new(saved.Enabled, account.project_id, credential, saved.Enabled ? null : "Push notifications are switched off.");
    }

    /// <summary>A device token is a credential; never log a whole one.</summary>
    private static string Redact(string token) => token.Length <= 12 ? "…" : $"{token[..6]}…{token[^4..]}";
}

/// <summary>Sends queued notifications to every phone of each login, and forgets phones Firebase no longer knows.</summary>
public sealed class PushDispatcher(PushQueue queue, PushSender sender, IServiceScopeFactory scopes, ILogger<PushDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var note in queue.ReadAllAsync(stoppingToken))
        {
            try { await SendAsync(note, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Sending notification '{Title}' failed.", note.Title); }
        }
    }

    public async Task<int> SendAsync(PushNote note, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await using var db = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));
        var ids = note.UserIds.Distinct().ToList();
        // Only active logins, and only the company's own: its key never reaches another company's phones.
        var tokens = await db.PushDevices.Where(d => ids.Contains(d.UserId) && d.User!.IsActive && d.User.CompanyId == note.CompanyId)
            .Select(d => d.Token).ToListAsync(ct);
        if (tokens.Count == 0) return 0;
        var dead = await sender.SendAsync(note.CompanyId, tokens, note.Title, note.Body, note.Route, ct);
        if (dead.Count > 0) await db.PushDevices.Where(d => dead.Contains(d.Token)).ExecuteDeleteAsync(ct);
        return tokens.Count - dead.Count;
    }
}
