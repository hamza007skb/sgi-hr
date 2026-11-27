using System.Globalization;
using System.Text;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Hrms.Web.Services.Time.Zk;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// ZKTeco "ADMS" / push-protocol endpoint. Terminals are configured with this server's address
/// and call in on their own: a GET to fetch options, POSTs carrying attendance logs, and a
/// periodic GET asking for commands. The device identifies itself only by its serial number
/// (<c>SN</c>), which is how the owning company is found.
///
/// Devices are strict about replies: plain text, and "OK" for anything we don't act on, or they
/// retry the same data forever.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
[RawBody]
[Route("iclock")]
public class IclockController(
    DbContextOptions<HrmsDbContext> options,
    TimeProvider time,
    ILogger<IclockController> log) : ControllerBase
{
    [HttpGet("cdata"), HttpGet("cdata.aspx")]
    public async Task<IActionResult> Handshake([FromQuery(Name = "SN")] string? sn)
    {
        var device = await FindDeviceAsync(sn);
        if (device is null) return Text("OK");

        // ATTLOGStamp=None asks the device to send its whole log the first time; duplicates are dropped on our side.
        return Text($"""
            GET OPTION FROM: {sn}
            ATTLOGStamp=None
            OPERLOGStamp=9999
            ATTPHOTOStamp=None
            ErrorDelay=60
            Delay=30
            TransTimes=00:00;14:05
            TransInterval=1
            TransFlag=TransData AttLog
            Realtime=1
            Encrypt=None
            """.Replace("\r\n", "\n"));
    }

    [HttpPost("cdata"), HttpPost("cdata.aspx")]
    public async Task<IActionResult> Upload([FromQuery(Name = "SN")] string? sn, [FromQuery] string? table)
    {
        var device = await FindDeviceAsync(sn);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        if (device is null || !string.Equals(table, "ATTLOG", StringComparison.OrdinalIgnoreCase)) return Text("OK");

        await using var db = new HrmsDbContext(options, new FixedTenantContext(device.CompanyId));
        var records = new List<DevicePunch>();
        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            // PIN \t yyyy-MM-dd HH:mm:ss \t status \t verify \t workcode ...
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            if (!DateTime.TryParseExact(parts[1], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) continue;
            var pin = parts[0].Trim();
            if (pin.Length == 0 || pin.Length > 50) continue;
            // The device clock is assumed to be set to the company's local time.
            records.Add(new DevicePunch(pin, local, parts.Length > 2 ? DeviceDirection.From(parts[2].Trim()) : PunchDirection.Unknown));
        }

        var (added, kept) = await new PunchService(db, new AttendanceProcessor(db, time), time).RecordDevicePunchesAsync(device, records);
        if (records.Count > 0)
            await db.BiometricDevices.Where(d => d.Id == device.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.LastPunchUtc, time.GetUtcNow().UtcDateTime));
        if (kept > 0)
            log.LogWarning("Device {Serial} sent punches for user numbers no employee has; {Kept} kept until they are assigned.", sn, kept);
        log.LogInformation("Device {Serial}: {Lines} log lines, {Added} new punches.", sn, lines.Length, added);

        // Acknowledge every line, including skipped ones, or the device re-sends them indefinitely.
        return Text($"OK: {lines.Length}");
    }

    [HttpGet("getrequest"), HttpGet("getrequest.aspx")]
    public async Task<IActionResult> GetRequest([FromQuery(Name = "SN")] string? sn)
    {
        await FindDeviceAsync(sn);
        return Text("OK");
    }

    [HttpPost("devicecmd"), HttpPost("devicecmd.aspx")]
    public IActionResult DeviceCommand() => Text("OK");

    /// <summary>Finds an active device by serial and records the contact. Null means "ignore this caller".</summary>
    private async Task<Core.Entities.BiometricDevice?> FindDeviceAsync(string? sn)
    {
        if (string.IsNullOrWhiteSpace(sn)) return null;
        await using var platform = new HrmsDbContext(options, new FixedTenantContext(null));
        var device = await platform.BiometricDevices.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.SerialNumber == sn);
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (device is null)
        {
            log.LogWarning("Unregistered biometric device {Serial} called in from {Ip}.", sn, ip);
            return null;
        }
        await platform.BiometricDevices.IgnoreQueryFilters().Where(d => d.Id == device.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenUtc, time.GetUtcNow().UtcDateTime).SetProperty(d => d.LastSeenIp, ip));

        if (!device.IsActive) return null;
        if (!string.IsNullOrWhiteSpace(device.AllowedIpAddress) && device.AllowedIpAddress.Trim() != ip)
        {
            log.LogWarning("Device {Serial} called from {Ip}, but it is restricted to {Allowed}. Data ignored.", sn, ip, device.AllowedIpAddress);
            return null;
        }
        return device;
    }

    private ContentResult Text(string body) => Content(body, "text/plain", Encoding.UTF8);
}

/// <summary>
/// Some terminals label their raw log as form-encoded. MVC's form value provider would then read
/// (and consume) the body during model binding, leaving nothing for the action. Removing the
/// form providers keeps the body intact; these actions bind only from the query string.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RawBodyAttribute : Attribute, Microsoft.AspNetCore.Mvc.Filters.IResourceFilter
{
    public void OnResourceExecuting(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        factories.RemoveType<FormValueProviderFactory>();
        factories.RemoveType<FormFileValueProviderFactory>();
        factories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutedContext context) { }
}
