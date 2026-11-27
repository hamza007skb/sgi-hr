using Hrms.Web.Data;
using Hrms.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// The signed-in employee's own profile photo, for the app: shown on Home and More, and changed
/// there from the gallery or the camera. The same photo HR sees and sets on the web.
/// </summary>
[Route("api/v1/me/photo")]
public class ProfileApiController(HrmsDbContext db, FileStorage storage, EmployeePhotos photos) : EmployeeApiController
{
    /// <summary>The picture itself; 404 when there's none (the app shows initials).</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var path = await db.AllEmployees.Where(e => e.Id == Me).Select(e => e.PhotoPath).FirstOrDefaultAsync();
        if (path is null || storage.Open(path) is not { } stream) return Fail("You haven't added a photo.", 404);
        Response.Headers.CacheControl = "no-cache"; // the app keeps its own copy; HR may change it at any time
        return File(stream, CompanySettingsController.ContentTypeFor(path));
    }

    /// <summary>Replaces the photo: a multipart form with one file, <c>photo</c> (JPG, PNG or WEBP).</summary>
    [HttpPost]
    [RequestSizeLimit(FileStorage.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? photo)
    {
        var e = await db.AllEmployees.SingleAsync(x => x.Id == Me);
        return await photos.SetAsync(e, photo) is { } problem ? Fail(problem) : NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Remove()
    {
        await photos.RemoveAsync(await db.AllEmployees.SingleAsync(x => x.Id == Me));
        return NoContent();
    }
}
