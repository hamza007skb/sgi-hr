using System.Security.Claims;
using Hrms.Core.Contracts;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>The app hands over its Firebase token after signing in, and takes it back when signing out.</summary>
[ApiController]
[Route("api/v1/devices")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[IgnoreAntiforgeryToken]
public class DevicesApiController(HrmsDbContext db, TimeProvider time) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Register(RegisterDeviceRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var token = request.Token?.Trim();
        if (userId is null || string.IsNullOrEmpty(token) || token.Length > 400) return BadRequest(new ApiError("Missing or invalid device token."));
        var now = time.GetUtcNow().UtcDateTime;
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.Token == token);
        if (device is null) db.PushDevices.Add(device = new PushDevice { Token = token, CreatedAtUtc = now });
        // A phone signed in as someone else now gets that person's notifications, not the last one's.
        device.UserId = userId;
        device.Platform = string.IsNullOrWhiteSpace(request.Platform) ? "android" : request.Platform.Trim().ToLowerInvariant()[..Math.Min(request.Platform.Trim().Length, 20)];
        device.DeviceName = string.IsNullOrWhiteSpace(request.DeviceName) ? null : request.DeviceName.Trim()[..Math.Min(request.DeviceName.Trim().Length, 100)];
        device.LastSeenAtUtc = now;
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Signing out: this phone stops getting the login's notifications.</summary>
    [HttpPost("remove")]
    public async Task<IActionResult> Remove(UnregisterDeviceRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        await db.PushDevices.Where(d => d.Token == request.Token && d.UserId == userId).ExecuteDeleteAsync();
        return NoContent();
    }
}
