using System.Collections.Concurrent;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time.Zk;

public record PullResult(bool Ok, string Message, int Read = 0, int Added = 0, int Kept = 0);

/// <summary>
/// Reads a "pull" device (one that can't push) over the network and records its punches the same
/// way pushed ones are: matched on biometric ID, the rest kept for linking. The device's log is
/// read whole each time and never cleared; records already taken are skipped.
/// </summary>
public class DevicePuller(DbContextOptions<HrmsDbContext> options, TimeProvider time, ILogger<DevicePuller> log)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    /// <summary>A device takes one connection at a time, so reads of the same device never overlap.</summary>
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> Gates = new();

    public async Task<PullResult> PullAsync(int deviceId, CancellationToken ct = default)
    {
        var gate = Gates.GetOrAdd(deviceId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) return new(false, "This device is being read right now. Try again in a moment.");
        try { return await PullOnceAsync(deviceId, ct); }
        finally { gate.Release(); }
    }

    /// <summary>Connects and reports what the device says about itself, without reading punches.</summary>
    public static async Task<(ZkDeviceInfo? Info, string? Error)> TestAsync(string ip, int port, int commKey, CancellationToken ct = default)
    {
        try
        {
            await using var zk = await ZkClient.ConnectAsync(ip, port, commKey, Timeout, ct);
            return (await zk.GetInfoAsync(ct), null);
        }
        catch (ZkException ex) { return (null, ex.Message); }
    }

    private async Task<PullResult> PullOnceAsync(int deviceId, CancellationToken ct)
    {
        BiometricDevice? device;
        await using (var platform = new HrmsDbContext(options, new FixedTenantContext(null)))
            device = await platform.BiometricDevices.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId, ct);
        if (device is null) return new(false, "Device not found.");
        if (device.Connection != DeviceConnection.Pull || string.IsNullOrWhiteSpace(device.IpAddress)) return new(false, "This device sends its punches itself; there is nothing to read.");
        if (!device.IsActive) return new(false, "This device is switched off in HRMS.");

        await using var db = new HrmsDbContext(options, new FixedTenantContext(device.CompanyId));
        var company = await db.Companies.SingleAsync(c => c.Id == device.CompanyId, ct);
        var clock = new CompanyClock(company, time);
        var now = time.GetUtcNow().UtcDateTime;

        List<ZkAttendance> records;
        List<ZkUser> users;
        try
        {
            await using var zk = await ZkClient.ConnectAsync(device.IpAddress, device.Port, device.CommKey, Timeout, ct);
            // Names are only a hint for linking unknown user numbers; a device that won't give them still works.
            try { users = await zk.GetUsersAsync(ct); }
            catch (ZkException ex) { log.LogWarning("Device {Name}: couldn't read its user list: {Error}", device.Name, ex.Message); users = []; }
            records = await zk.GetAttendanceAsync(ct);
        }
        catch (ZkException ex)
        {
            log.LogWarning("Device {Name} ({Ip}:{Port}) couldn't be read: {Error}", device.Name, device.IpAddress, device.Port, ex.Message);
            await db.BiometricDevices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.LastError, ex.Message.Length > 500 ? ex.Message[..500] : ex.Message).SetProperty(d => d.LastErrorUtc, now), ct);
            return new(false, ex.Message);
        }

        // Records from the chosen start date, and from a day before the newest one already taken
        // (a little overlap in case the device clock was moved back); duplicates are skipped anyway.
        var since = device.PullFrom?.ToDateTime(TimeOnly.MinValue) ?? DateTime.MinValue;
        if (device.LastPulledPunchUtc is { } last && clock.ToLocal(last).AddDays(-1) > since) since = clock.ToLocal(last).AddDays(-1);
        // A device whose users never press the In/Out keys records everything as "check-in"; that says nothing.
        var usesStates = records.Any(r => r.Punch != 0);
        var names = users.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.First().Name);
        var wanted = records.Where(r => r.LocalTime != DateTime.MinValue && r.LocalTime >= since && r.UserId.Length is > 0 and <= 50)
            .Select(r => new DevicePunch(r.UserId, r.LocalTime, usesStates ? DeviceDirection.From(r.Punch) : PunchDirection.Unknown, names.GetValueOrDefault(r.UserId)))
            .ToList();

        var (added, kept) = await new PunchService(db, new AttendanceProcessor(db, time), time).RecordDevicePunchesAsync(device, wanted, ct);
        var newest = records.Where(r => r.LocalTime != DateTime.MinValue).Select(r => (DateTime?)r.LocalTime).Max();
        await db.BiometricDevices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.LastSeenUtc, now)
            .SetProperty(d => d.LastSeenIp, device.IpAddress)
            .SetProperty(d => d.LastError, (string?)null)
            .SetProperty(d => d.LastErrorUtc, (DateTime?)null)
            .SetProperty(d => d.LastPulledPunchUtc, newest is { } n ? clock.ToUtc(n) : device.LastPulledPunchUtc)
            .SetProperty(d => d.LastPunchUtc, added + kept > 0 ? now : device.LastPunchUtc), ct);
        if (added + kept > 0) log.LogInformation("Device {Name}: {Read} records read, {Added} new punches, {Kept} kept for unknown user numbers.", device.Name, records.Count, added, kept);

        var message = $"{records.Count} records on the device; {added} new punch{(added == 1 ? "" : "es")} recorded"
            + (kept > 0 ? $", {kept} kept for user numbers no employee has yet" : "") + ".";
        return new(true, message, records.Count, added, kept);
    }
}

/// <summary>Reads every active pull device on a timer, so their punches arrive without anyone asking.</summary>
public class DevicePullJob(IServiceScopeFactory scopes, ILogger<DevicePullJob> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); // let startup and migrations finish
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Reading attendance devices failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        List<int> devices;
        await using (var platform = new HrmsDbContext(options, new FixedTenantContext(null)))
            devices = await platform.BiometricDevices.IgnoreQueryFilters()
                .Where(d => d.IsActive && d.Connection == DeviceConnection.Pull && d.IpAddress != null
                            && platform.Companies.Any(c => c.Id == d.CompanyId && c.IsActive))
                .Select(d => d.Id).ToListAsync(ct);
        var puller = scope.ServiceProvider.GetRequiredService<DevicePuller>();
        foreach (var id in devices)
        {
            try { await puller.PullAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Reading device {DeviceId} failed.", id); }
        }
    }
}
